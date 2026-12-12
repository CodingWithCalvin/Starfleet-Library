using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml;

namespace StarfleetLibrary.Core;

public sealed class CatalogWorkbookRow
{
    private readonly IReadOnlyDictionary<string, string> values;
    private readonly CatalogReferenceData references;
    public int Number { get; }
    public Guid? EditionId { get; }
    public Guid? WorkId { get; }
    public long? Version { get; }
    public EditionMetadata Metadata { get; } = new();
    public bool HasFormat => values.ContainsKey("format");
    public string? Error { get; }

    internal CatalogWorkbookRow(int number, Dictionary<string, string> values, string? isbnError, CatalogReferenceData references)
    {
        Number = number;
        this.values = values;
        this.references = references;
        try
        {
            if (isbnError is not null) throw new FormatException(isbnError);
            EditionId = Identifier("editionid", "Edition ID");
            WorkId = Identifier("workid", "Work ID");
            if (values.TryGetValue("version", out var version))
                Version = long.TryParse(version, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n > 0
                    ? n : throw new FormatException("Version must be a positive whole number.");
            Metadata = ApplyTo(null);
        }
        catch (FormatException e) { Error = e.Message; }
    }

    private Guid? Identifier(string key, string label)
    {
        if (!values.TryGetValue(key, out var value)) return null;
        return Guid.TryParse(value, out var id) && id != Guid.Empty ? id : throw new FormatException($"Enter a valid {label}.");
    }

    private int? Integer(string key, string label, int? fallback)
    {
        if (!values.TryGetValue(key, out var value)) return fallback;
        return int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var n)
            ? n : throw new FormatException($"{label} must be a nonnegative whole number.");
    }

    private T Choice<T>(string key, T fallback, Func<T, string>? label = null, Func<T, string>? alias = null) where T : struct, Enum
    {
        if (!values.TryGetValue(key, out var value)) return fallback;
        var match = SpreadsheetReader.Key(value);
        if (typeof(T) == typeof(BookFormat)) match = match switch { "softcover" => "paperback", "hardback" => "hardcover", _ => match };
        foreach (var option in Enum.GetValues<T>())
            if (SpreadsheetReader.Key(option.ToString()) == match || label != null && SpreadsheetReader.Key(label(option)) == match ||
                alias != null && SpreadsheetReader.Key(alias(option)) == match) return option;
        throw new FormatException($"Unknown {key} value '{value}'.");
    }

    private bool? Flag(string key, string label, bool? fallback)
    {
        if (!values.TryGetValue(key, out var raw)) return fallback;
        return raw.Trim().ToLowerInvariant() switch
        {
            "yes" or "true" or "1" => true,
            "no" or "false" or "0" => false,
            _ => throw new FormatException($"Enter Yes or No for {label}.")
        };
    }

    private TrekSeries Series(TrekSeries fallback)
    {
        if (!values.TryGetValue("series", out var value)) return fallback;
        var key = SpreadsheetReader.Key(value);
        var matches = references.Series.Where(s => SpreadsheetReader.Key(s.Code) == key || SpreadsheetReader.Key(s.Name) == key).ToArray();
        if (matches.Length == 1) return (TrekSeries)matches[0].Id;
        if (matches.Length > 1) throw new FormatException($"Several series match '{value}'. Enter the series code.");
        // Older workbooks can use a stable numeric ID or an original enum name.
        if (Enum.TryParse<TrekSeries>(value, true, out var id) && references.FindSeries(id) != null) return id;
        throw new FormatException($"Unknown series value '{value}'.");
    }

    // Empty cells retain approved values when a contributor shares only part of an edition.
    public EditionMetadata ApplyTo(EditionMetadata? existing)
    {
        var b = existing ?? new EditionMetadata();
        var kind = Choice("kind", b.Kind);
        var publicationType = Choice("publicationtype", existing == null && kind == BookKind.Comic ? PublicationType.Comic : b.PublicationType);
        if (existing == null && !values.ContainsKey("kind") && publicationType == PublicationType.Comic) kind = BookKind.Comic;
        var authors = values.GetValueOrDefault("authors", b.Authors);
        var arc = b.StoryArcId;
        if (values.TryGetValue("storyarcid", out var suppliedArc))
            arc = SpreadsheetReader.Key(suppliedArc) is "none" or "auto" or "nostoryarc" ? "none"
                : references.Arcs.FirstOrDefault(a => a.Name.Equals(suppliedArc, StringComparison.OrdinalIgnoreCase)
                    || a.Id.Equals(suppliedArc, StringComparison.OrdinalIgnoreCase))?.Id ?? suppliedArc;
        return b with
        {
            Title = values.GetValueOrDefault("title", b.Title), Authors = authors,
            AuthorIds = CatalogAuthors.Standardize(authors) == CatalogAuthors.Standardize(b.Authors) ? b.AuthorIds : null,
            Isbn = values.GetValueOrDefault("isbn", b.Isbn), Publisher = values.GetValueOrDefault("publisher", b.Publisher),
            PublisherIdentifier = values.GetValueOrDefault("publisheridentifier", b.PublisherIdentifier),
            PublicationYear = values.GetValueOrDefault("publicationyear", b.PublicationYear),
            Edition = values.GetValueOrDefault("edition", b.Edition), Format = Choice("format", b.Format),
            Kind = kind, PublicationType = publicationType,
            IsYoungAdult = Flag("youngadult", "Young adult", b.IsYoungAdult),
            IsRelaunch = Flag("relaunch", "Relaunch", b.IsRelaunch),
            Series = Series(b.Series),
            BookNumber = values.GetValueOrDefault("booknumber", b.BookNumber),
            StoryArcId = arc, StoryArcPart = Integer("storyarcpart", "Story arc part", arc == b.StoryArcId ? b.StoryArcPart : null),
            PageCount = Integer("pagecount", "Page count", b.PageCount) ?? 0,
            CoverAssetId = values.GetValueOrDefault("coverassetid") ?? b.CoverAssetId,
            OfficialSourceUrl = values.GetValueOrDefault("officialsourceurl") ?? b.OfficialSourceUrl,
            EligibilityNotes = values.GetValueOrDefault("eligibilitynotes") ?? b.EligibilityNotes
        };
    }
}

/// <summary>Public edition metadata and identifiers for exchanging the shared catalog.</summary>
public static class CatalogWorkbook
{
    private static string? FlagText(bool? value) => value switch { true => "Yes", false => "No", null => null };
    private sealed record Column(string Header, int Width, Func<CatalogEdition, string?> Value);
    private static Column[] Columns(CatalogReferenceData references) =>
    [
        new("Title", 44, e => e.Metadata.Title), new("Authors", 32, e => e.Metadata.Authors),
        new("ISBN", 20, e => e.Metadata.Isbn), new("Format", 16, e => e.Metadata.Format.DisplayName()),
        new("Publisher", 28, e => e.Metadata.Publisher), new("Publisher identifier", 25, e => e.Metadata.PublisherIdentifier),
        new("Series", 28, e => references.FindSeries(e.Metadata.Series)?.Name ?? ((int)e.Metadata.Series).ToString(CultureInfo.InvariantCulture)), new("Book number", 15, e => e.Metadata.BookNumber),
        new("Kind", 14, e => e.Metadata.Kind.ToString()),
        new("Publication type", 26, e => e.Metadata.PublicationType switch
        {
            PublicationType.TechnicalManual => "Technical manual", PublicationType.OtherLicensedPublication => "Other licensed publication",
            PublicationType.EpisodeNovelization => "Episode novelization",
            PublicationType.FilmNovelization => "Film novelization",
            PublicationType.OriginalNovel => "Original novel",
            PublicationType.ShortStoryCollection => "Short story collection",
            PublicationType.ShortStory => "Short story",
            _ => e.Metadata.PublicationType.ToString()
        }),
        new("Young adult", 16, e => FlagText(e.Metadata.IsYoungAdult)),
        new("Relaunch", 14, e => FlagText(e.Metadata.IsRelaunch)),
        new("Publication year", 18, e => e.Metadata.PublicationYear), new("Edition", 24, e => e.Metadata.Edition),
        new("Story arc ID", 26, e => e.Metadata.StoryArcId),
        new("Story arc part", 16, e => e.Metadata.StoryArcPart?.ToString(CultureInfo.InvariantCulture)),
        new("Page count", 15, e => e.Metadata.PageCount.ToString(CultureInfo.InvariantCulture)),
        new("Official source URL", 48, e => e.Metadata.OfficialSourceUrl), new("Eligibility notes", 48, e => e.Metadata.EligibilityNotes),
        new("Cover asset ID", 28, e => e.Metadata.CoverAssetId), new("Edition ID", 39, e => e.Id.ToString()),
        new("Work ID", 39, e => e.WorkId.ToString()), new("Version", 12, e => e.Version.ToString(CultureInfo.InvariantCulture))
    ];

    public static Task<IReadOnlyList<CatalogWorkbookRow>> ReadAsync(Stream input, CancellationToken ct = default, CatalogReferenceData? references = null) =>
        SpreadsheetReader.ReadSheetAsync(input, sheet => ParseSheet(sheet, references ?? CatalogReferenceData.Seed), ct);

    private static IReadOnlyList<CatalogWorkbookRow> ParseSheet(IEnumerable<(int, Dictionary<int, SpreadsheetReader.Cell>)> sheet, CatalogReferenceData references)
    {
        var rows = new List<CatalogWorkbookRow>();
        var recognized = Columns(references).Select(c => SpreadsheetReader.Key(c.Header)).ToHashSet();
        Dictionary<string, int>? headers = null;
        foreach (var (number, cells) in sheet)
        {
            if (headers == null)
            {
                headers = new();
                foreach (var (index, cell) in cells)
                {
                    var key = SpreadsheetReader.Key(cell.Value) switch
                    {
                        "author" or "authornames" => "authors", "booktitle" => "title",
                        "storyarc" => "storyarcid", "issueidentifier" => "publisheridentifier", var name => name
                    };
                    if ((recognized.Contains(key) || key is "isbn10" or "isbn13") && !headers.TryAdd(key, index))
                        throw new InvalidDataException($"Row {number}: Duplicate '{cell.Value}' column.");
                }
                if (!headers.ContainsKey("editionid") && !headers.ContainsKey("publisheridentifier") &&
                    !headers.Keys.Any(k => k is "isbn" or "isbn13" or "isbn10"))
                    throw new InvalidDataException("Include ISBN, Publisher identifier, or Edition ID to identify catalog editions.");
                continue;
            }
            var values = headers.Where(h => cells.ContainsKey(h.Value)).ToDictionary(h => h.Key, h => cells[h.Value].Value);
            string? error = null;
            try
            {
                var isbn = SpreadsheetReader.ReadIsbn(key => headers.TryGetValue(key, out var index) && cells.TryGetValue(index, out var c) ? c : new("", false), number);
                if (isbn.Length > 0) values["isbn"] = IsbnUtility.Canonical(isbn)!;
            }
            catch (InvalidDataException e) { error = e.Message; }
            rows.Add(new CatalogWorkbookRow(number, values, error, references));
        }
        if (headers == null) throw new InvalidDataException("The first worksheet needs catalog column headings.");
        return rows;
    }

    private const string Sheet = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private const string Rel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private const string PackageRel = "http://schemas.openxmlformats.org/package/2006/relationships";

    // Excel uses _xHHHH_ in text cells for control characters and for literal sequences of that form.
    private static string ExcelText(string value)
    {
        var text = new StringBuilder(value.Length);
        for (var i = 0; i < value.Length; i++)
        {
            var c = value[i];
            var literalEscape = c == '_' && value.Length - i >= 7 && value[i + 1] == 'x' && value[i + 6] == '_' &&
                ushort.TryParse(value.AsSpan(i + 2, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out _);
            if (literalEscape || !XmlConvert.IsXmlChar(c) && !char.IsSurrogate(c))
                text.Append(FormattableString.Invariant($"_x{(int)c:X4}_"));
            else text.Append(c);
        }
        return text.ToString();
    }

    public static byte[] Write(IEnumerable<CatalogEdition> editions, CatalogReferenceData? references = null)
    {
        var columns = Columns(references ?? CatalogReferenceData.Seed);
        using var output = new MemoryStream();
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, true))
        {
            void Part(string path, string xml)
            {
                using var writer = new StreamWriter(zip.CreateEntry(path).Open(), new UTF8Encoding(false));
                writer.Write(xml);
            }
            Part("[Content_Types].xml", """
                <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/><Override PartName="/xl/worksheets/catalog.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/><Override PartName="/xl/styles.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml"/></Types>
                """);
            Part("_rels/.rels", $"""<Relationships xmlns="{PackageRel}"><Relationship Id="doc" Type="{Rel}/officeDocument" Target="xl/workbook.xml"/></Relationships>""");
            Part("xl/workbook.xml", $"""<workbook xmlns="{Sheet}" xmlns:r="{Rel}"><sheets><sheet name="Book catalog" sheetId="1" r:id="sheet"/></sheets></workbook>""");
            Part("xl/_rels/workbook.xml.rels", $"""<Relationships xmlns="{PackageRel}"><Relationship Id="sheet" Type="{Rel}/worksheet" Target="worksheets/catalog.xml"/><Relationship Id="style" Type="{Rel}/styles" Target="styles.xml"/></Relationships>""");
            Part("xl/styles.xml", $"""
                <styleSheet xmlns="{Sheet}">
                  <fonts count="2"><font><sz val="11"/><name val="Calibri"/></font><font><b/><color rgb="FFFFFFFF"/><sz val="11"/><name val="Calibri"/></font></fonts>
                  <fills count="3"><fill><patternFill patternType="none"/></fill><fill><patternFill patternType="gray125"/></fill><fill><patternFill patternType="solid"><fgColor rgb="FF24364A"/><bgColor indexed="64"/></patternFill></fill></fills>
                  <borders count="1"><border/></borders><cellStyleXfs count="1"><xf numFmtId="0" fontId="0" fillId="0" borderId="0"/></cellStyleXfs>
                  <cellXfs count="3"><xf numFmtId="0" fontId="0" fillId="0" borderId="0" xfId="0"/><xf numFmtId="49" fontId="0" fillId="0" borderId="0" xfId="0" applyNumberFormat="1"/><xf numFmtId="49" fontId="1" fillId="2" borderId="0" xfId="0" applyNumberFormat="1" applyFont="1" applyFill="1"/></cellXfs>
                  <cellStyles count="1"><cellStyle name="Normal" xfId="0" builtinId="0"/></cellStyles>
                </styleSheet>
                """);
            using var part = zip.CreateEntry("xl/worksheets/catalog.xml").Open();
            using var xml = XmlWriter.Create(part, new XmlWriterSettings { Encoding = new UTF8Encoding(false), NewLineHandling = NewLineHandling.Entitize });
            xml.WriteStartElement("worksheet", Sheet);
            xml.WriteRaw("""<sheetViews><sheetView workbookViewId="0"><pane ySplit="1" topLeftCell="A2" activePane="bottomLeft" state="frozen"/></sheetView></sheetViews>""");
            xml.WriteStartElement("cols", Sheet);
            for (var i = 0; i < columns.Length; i++)
                xml.WriteRaw(FormattableString.Invariant($"<col min=\"{i + 1}\" max=\"{i + 1}\" width=\"{columns[i].Width}\" customWidth=\"1\" style=\"1\"/>"));
            xml.WriteEndElement();
            xml.WriteStartElement("sheetData", Sheet);
            int row = 1;
            void WriteRow(CatalogEdition? edition)
            {
                xml.WriteStartElement("row", Sheet);
                xml.WriteAttributeString("r", row.ToString(CultureInfo.InvariantCulture));
                for (var i = 0; i < columns.Length; i++)
                {
                    var value = edition == null ? columns[i].Header : columns[i].Value(edition);
                    if (string.IsNullOrEmpty(value)) continue;
                    xml.WriteStartElement("c", Sheet);
                    xml.WriteAttributeString("r", FormattableString.Invariant($"{(char)('A' + i)}{row}"));
                    xml.WriteAttributeString("t", "inlineStr");
                    xml.WriteAttributeString("s", edition == null ? "2" : "1");
                    xml.WriteStartElement("is", Sheet);
                    xml.WriteElementString("t", Sheet, ExcelText(value));
                    xml.WriteEndElement();
                    xml.WriteEndElement();
                }
                xml.WriteEndElement();
                row++;
            }
            WriteRow(null);
            foreach (var edition in editions) WriteRow(edition);
            xml.WriteEndElement();
            xml.WriteStartElement("autoFilter", Sheet);
            xml.WriteAttributeString("ref", FormattableString.Invariant($"A1:{(char)('A' + columns.Length - 1)}{row - 1}"));
            xml.WriteEndElement();
            xml.WriteEndElement();
        }
        return output.ToArray();
    }
}
