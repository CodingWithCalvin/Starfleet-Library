using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace StarfleetLibrary.Core;

public sealed record SpreadsheetRow(int RowNumber, Guid SourceId, string Isbn, string Title, string Authors,
    BookFormat? Format, BookKind? Kind, OwnershipStatus Ownership, string Notes);

/// <summary>Reads plain values on the first worksheet of an .xlsx package. All parts stay in memory.</summary>
public static class SpreadsheetReader
{
    public const int MaximumBytes = 5 * 1024 * 1024;
    public const int MaximumRows = 5000;
    private const int MaximumExpandedBytes = 32 * 1024 * 1024;
    private const string Transitional = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private const string Strict = "http://purl.oclc.org/ooxml/spreadsheetml/main";
    private const string WorkbookType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml";
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    private static async Task<byte[]> ReadWorkbookAsync(Stream input, CancellationToken ct)
    {
        using var contents = new MemoryStream();
        var buffer = new byte[65536];
        int read;
        while ((read = await input.ReadAsync(buffer, ct)) > 0)
        {
            if (contents.Length + read > MaximumBytes)
                throw new InvalidDataException("Choose an .xlsx workbook no larger than 5 MB.");
            contents.Write(buffer, 0, read);
        }
        return contents.ToArray();
    }

    public static Task<IReadOnlyList<SpreadsheetRow>> ReadAsync(Stream input, CancellationToken ct = default) =>
        ReadSheetAsync(input, ParseSheet, ct);

    internal static async Task<T> ReadSheetAsync<T>(Stream input, Func<IEnumerable<(int, Dictionary<int, Cell>)>, T> parse, CancellationToken ct)
    {
        var bytes = await ReadWorkbookAsync(input, ct);
        if (!bytes.AsSpan().StartsWith("PK\x03\x04"u8))
            throw new InvalidDataException("Choose an unencrypted Excel .xlsx workbook.");
        try
        {
            using var zip = new ZipArchive(new MemoryStream(bytes, writable: false));
            if (zip.Entries.Count > 1024 || zip.Entries.Any(entry => entry.Length > MaximumExpandedBytes) ||
                zip.Entries.Sum(entry => entry.Length) > MaximumExpandedBytes ||
                zip.Entries.DistinctBy(entry => entry.FullName, StringComparer.OrdinalIgnoreCase).Count() != zip.Entries.Count)
                throw new InvalidDataException("The workbook contains duplicate parts or exceeds the expanded workbook limits.");

            var types = XmlPart(zip, "[Content_Types].xml");
            if (types.Descendants().Any(e => e.Attribute("ContentType")?.Value.Contains("macro", StringComparison.OrdinalIgnoreCase) == true ||
                    e.Attribute("ContentType")?.Value.Contains("vba", StringComparison.OrdinalIgnoreCase) == true))
                throw new InvalidDataException("Save a plain .xlsx workbook without macros.");
            var office = XmlPart(zip, "_rels/.rels").Descendants().FirstOrDefault(e => IsRelation(e, "officeDocument"))
                ?? throw new InvalidDataException("Choose a valid .xlsx workbook.");
            var workbookName = Target("", office);
            var declarations = types.Root!.Elements();
            var overrideType = declarations.FirstOrDefault(e => e.Name.LocalName == "Override" && e.Attribute("PartName")?.Value == "/" + workbookName);
            var extension = Path.GetExtension(workbookName).TrimStart('.');
            var effectiveType = overrideType ?? declarations.FirstOrDefault(e => e.Name.LocalName == "Default" &&
                string.Equals(e.Attribute("Extension")?.Value, extension, StringComparison.OrdinalIgnoreCase));
            if (effectiveType?.Attribute("ContentType")?.Value != WorkbookType)
                throw new InvalidDataException("Choose an Excel .xlsx workbook.");
            var workbook = XmlPart(zip, workbookName);
            var ns = workbook.Root?.Name.NamespaceName;
            if (ns is not (Transitional or Strict)) throw new InvalidDataException("Unrecognized Excel workbook format.");
            var sheet = workbook.Root!.Element(XName.Get("sheets", ns))?.Elements(XName.Get("sheet", ns)).FirstOrDefault();
            var sheetId = sheet?.Attributes().FirstOrDefault(a => a.Name.LocalName == "id")?.Value;
            var slash = workbookName.LastIndexOf('/') + 1;
            var directory = workbookName[..slash];
            var relations = XmlPart(zip, directory + "_rels/" + workbookName[slash..] + ".rels").Root!.Elements().ToList();
            var first = relations.FirstOrDefault(e => sheetId != null && e.Attribute("Id")?.Value == sheetId && IsRelation(e, "worksheet"))
                ?? throw new InvalidDataException("The first sheet must be a worksheet containing your book list.");
            var strings = new List<string>();
            if (relations.FirstOrDefault(e => IsRelation(e, "sharedStrings")) is { } shared)
            {
                using var reader = OpenXml(zip, Target(directory, shared));
                while (reader.Read())
                    if (IsElement(reader, "si", ns))
                    {
                        ct.ThrowIfCancellationRequested();
                        if (strings.Count >= 250000) throw new InvalidDataException("The workbook contains too many text values.");
                        strings.Add(RichText(reader, ns));
                    }
            }
            using var worksheet = OpenXml(zip, Target(directory, first));
            return parse(Rows(worksheet, ns, strings, ct));
        }
        catch (XmlException e) { throw new InvalidDataException("The workbook contains invalid or oversized XML.", e); }
    }

    private static bool IsRelation(XElement e, string type) =>
        e.Name.LocalName == "Relationship" && e.Attribute("Type")?.Value is string value &&
        (value == "http://schemas.openxmlformats.org/officeDocument/2006/relationships/" + type ||
         value == "http://purl.oclc.org/ooxml/officeDocument/relationships/" + type);

    private static string Target(string directory, XElement relation)
    {
        var target = relation.Attribute("Target")?.Value ?? "";
        if (string.Equals(relation.Attribute("TargetMode")?.Value, "External", StringComparison.OrdinalIgnoreCase) ||
            target.Length == 0 || target.Contains(':') || target.Contains('\\') || target.StartsWith("//", StringComparison.Ordinal))
            throw new InvalidDataException("The workbook contains an unsupported external part reference.");
        // Normalize OPC relative targets inside the archive. Never access the filesystem or network.
        var segments = new List<string>();
        foreach (var segment in (target.StartsWith('/') ? target[1..] : directory + target).Split('/'))
        {
            if (segment == ".." && segments.Count > 0) segments.RemoveAt(segments.Count - 1);
            else if (segment == ".." || segment.Length == 0) throw new InvalidDataException("The workbook has an invalid part reference.");
            else if (segment != ".") segments.Add(segment);
        }
        return string.Join('/', segments);
    }

    private static XDocument XmlPart(ZipArchive zip, string name)
    {
        using var xml = OpenXml(zip, name, 512 * 1024);
        return XDocument.Load(xml);
    }

    private static XmlReader OpenXml(ZipArchive zip, string name, int limit = MaximumExpandedBytes)
    {
        var entry = zip.GetEntry(name) ?? throw new InvalidDataException("The workbook is missing a required Excel part.");
        if (entry.Length > limit) throw new InvalidDataException("A workbook part exceeds the size limit.");
        return XmlReader.Create(entry.Open(), new XmlReaderSettings
        {
            CloseInput = true, XmlResolver = null, DtdProcessing = DtdProcessing.Prohibit, MaxCharactersInDocument = limit
        });
    }

    private static bool IsElement(XmlReader reader, string name, string ns) =>
        reader.NodeType == XmlNodeType.Element && reader.LocalName == name && reader.NamespaceURI == ns;

    private static string RichText(XmlReader element, string ns)
    {
        using var reader = element.ReadSubtree();
        var text = new StringBuilder();
        int phoneticDepth = -1;
        while (reader.Read())
        {
            if (IsElement(reader, "rPh", ns) && !reader.IsEmptyElement) phoneticDepth = reader.Depth;
            if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == phoneticDepth) phoneticDepth = -1;
            if (phoneticDepth < 0 && IsElement(reader, "t", ns)) text.Append(reader.ReadString());
            if (text.Length > 32767) throw new InvalidDataException("An Excel cell exceeds 32,767 characters.");
        }
        return XmlConvert.DecodeName(text.ToString());
    }

    internal readonly record struct Cell(string Value, bool Numeric);

    private static IReadOnlyList<SpreadsheetRow> ParseSheet(IEnumerable<(int, Dictionary<int, Cell>)> sheet)
    {
        var rows = new List<SpreadsheetRow>();
        Dictionary<string, int>? columns = null;
        var occurrences = new Dictionary<string, int>(StringComparer.Ordinal);
        var ids = new HashSet<Guid>();
        foreach (var (row, cells) in sheet)
        {
            if (columns is null) { columns = Headers(cells, row); continue; }
            var book = ParseRow(cells, columns, row, occurrences);
            if (!ids.Add(book.SourceId)) throw Error(row, "Copy IDs must be unique within a workbook.");
            rows.Add(book);
        }
        if (rows.Count == 0) throw new InvalidDataException("The first worksheet needs a header row and at least one book.");
        return rows;
    }

    private static IEnumerable<(int, Dictionary<int, Cell>)> Rows(XmlReader sheet, string ns, List<string> strings, CancellationToken ct)
    {
        int previousRow = 0, count = 0;
        int dataDepth = -1;
        while (sheet.Read())
        {
            if (IsElement(sheet, "sheetData", ns) && !sheet.IsEmptyElement) dataDepth = sheet.Depth;
            if (sheet.NodeType == XmlNodeType.EndElement && sheet.Depth == dataDepth) dataDepth = -1;
            if (dataDepth < 0 || sheet.Depth != dataDepth + 1 || !IsElement(sheet, "row", ns)) continue;
            ct.ThrowIfCancellationRequested();
            var row = previousRow + 1;
            if (sheet.GetAttribute("r") is string number && !int.TryParse(number, NumberStyles.None, Invariant, out row) ||
                row <= previousRow || row > 1048576) throw new InvalidDataException("Invalid Excel row numbering.");
            previousRow = row;
            var cells = Cells(sheet, ns, strings, row);
            if (cells.Count == 0) continue;
            if (++count > MaximumRows + 1) throw new InvalidDataException("Import at most 5,000 books per workbook.");
            yield return (row, cells);
        }
    }

    private static Dictionary<int, Cell> Cells(XmlReader element, string ns, List<string> strings, int row)
    {
        var cells = new Dictionary<int, Cell>();
        using var reader = element.ReadSubtree();
        var column = 0;
        while (reader.Read())
        {
            if (reader.Depth != 1 || !IsElement(reader, "c", ns)) continue;
            var index = column + 1;
            if (reader.GetAttribute("r") is { } address)
            {
                index = 0;
                int i = 0;
                while (i < address.Length && char.IsAsciiLetterUpper(address[i]) && i < 3)
                    index = index * 26 + address[i++] - 'A' + 1;
                if (index == 0 || !int.TryParse(address.AsSpan(i), NumberStyles.None, Invariant, out var addressRow) || addressRow != row)
                    throw Error(row, "Invalid Excel cell address.");
            }
            if (index <= column || index > 16384) throw Error(row, "Invalid Excel column order.");
            column = index;
            var type = reader.GetAttribute("t") ?? "n";
            var value = "";
            using var cell = reader.ReadSubtree();
            while (cell.Read())
            {
                if (IsElement(cell, "f", ns)) throw Error(row, "Replace formulas with their values before importing.");
                if (IsElement(cell, "is", ns)) value = RichText(cell, ns);
                if (IsElement(cell, "v", ns)) value = cell.ReadString();
            }
            if (type == "s")
            {
                if (!int.TryParse(value, NumberStyles.None, Invariant, out int id) || id >= strings.Count)
                    throw Error(row, "Invalid shared text reference.");
                value = strings[id];
            }
            if (type == "e") throw Error(row, "Replace the Excel error with a value before importing.");
            value = value.Trim();
            if (value.Length == 0) continue;
            if (value.Length > 32767 || cells.Count >= 256) throw Error(row, "The row exceeds the import size limits.");
            cells.Add(column, new(value, type == "n"));
        }
        return cells;
    }

    internal static string Key(string value) => string.Concat(value.Where(char.IsLetterOrDigit)).ToLowerInvariant();
    private static InvalidDataException Error(int row, string detail) => new($"Row {row}: {detail}");

    private static Dictionary<string, int> Headers(Dictionary<int, Cell> cells, int row)
    {
        var columns = new Dictionary<string, int>();
        foreach (var (column, cell) in cells)
        {
            string? key = Key(cell.Value) switch
            {
                "isbn" => "isbn", "isbn10" => "isbn10", "isbn13" => "isbn13",
                "title" or "booktitle" => "title", "author" or "authors" or "authorname" or "authornames" => "authors",
                "format" or "bookformat" => "format", "kind" or "bookkind" => "kind",
                "ownership" or "ownershipstatus" => "ownership", "notes" or "personalnotes" => "notes",
                "sourceid" or "copyid" => "id", _ => null
            };
            if (key != null && !columns.TryAdd(key, column)) throw Error(row, $"Duplicate '{cell.Value}' column.");
        }
        if (!columns.Keys.Any(k => k.StartsWith("isbn", StringComparison.Ordinal)) &&
            !(columns.ContainsKey("title") && columns.ContainsKey("authors")))
            throw Error(row, "Use an ISBN column, or include both Title and Author columns.");
        return columns;
    }

    internal static string ReadIsbn(Func<string, Cell> get, int row)
    {
        string isbn = "";
        foreach (var field in new[] { "isbn13", "isbn", "isbn10" })
        {
            var cell = get(field);
            if (cell.Value.Length == 0) continue;
            var value = IsbnUtility.Normalize(cell.Value);
            if (cell.Numeric || cell.Value.Contains('E', StringComparison.OrdinalIgnoreCase))
            {
                if (cell.Value.Length > 28 || !decimal.TryParse(cell.Value, NumberStyles.Float, Invariant, out var number) ||
                    number <= 0 || number != decimal.Truncate(number))
                    throw Error(row, "The numeric ISBN must contain the complete ISBN digits.");
                value = number.ToString("0", Invariant);
                // Excel drops leading zeroes from numeric ISBN-10 cells. An integral value cannot encode an X.
                if (value.Length < 10 && field != "isbn13") value = value.PadLeft(10, '0');
            }
            if (!IsbnUtility.IsValid(value) || value.All(c => c == '0') ||
                (field == "isbn13" && value.Length != 13) || (field == "isbn10" && value.Length != 10))
                throw Error(row, "The ISBN is invalid. Check all digits and store ISBNs as text to preserve leading zeroes and X.");
            if (isbn.Length > 0 && IsbnUtility.Canonical(value) != IsbnUtility.Canonical(isbn))
                throw Error(row, "The supplied ISBN columns identify different editions.");
            if (isbn.Length == 0 || value.Length == 13) isbn = value;
        }
        return isbn;
    }

    private static SpreadsheetRow ParseRow(Dictionary<int, Cell> cells, Dictionary<string, int> columns, int row,
        Dictionary<string, int> occurrences)
    {
        Cell Get(string key) => columns.TryGetValue(key, out int index) && cells.TryGetValue(index, out var cell) ? cell : new("", false);
        var isbn = ReadIsbn(Get, row);
        var title = Get("title").Value;
        var authors = Get("authors").Value;
        var notes = Get("notes").Value;
        if (isbn.Length == 0 && (title.Length == 0 || authors.Length == 0)) throw Error(row, "Supply an ISBN or both Title and Author.");
        if (title.Length > 500 || authors.Length > 1000 || notes.Length > 20000)
            throw Error(row, "Title, authors or notes exceed their respective 500, 1,000 or 20,000 character limits.");
        BookFormat? format = Key(Get("format").Value) switch
        {
            "" when Get("format").Value.Length == 0 => null, "paperback" or "softcover" => BookFormat.Paperback,
            "hardcover" or "hardback" => BookFormat.Hardcover, "ebook" => BookFormat.Ebook, "audiobook" => BookFormat.Audiobook,
            _ => throw Error(row, "Choose Paperback, Hardcover, Ebook or Audiobook, or leave Format blank.")
        };
        BookKind? kind = Key(Get("kind").Value) switch
        {
            "" when Get("kind").Value.Length == 0 => null, "book" => BookKind.Book, "comic" or "comics" => BookKind.Comic,
            _ => throw Error(row, "Choose Book or Comic, or leave Kind blank.")
        };
        var ownership = Key(Get("ownership").Value) switch
        {
            "" when Get("ownership").Value.Length == 0 => OwnershipStatus.Owned, "owned" => OwnershipStatus.Owned,
            "wishlist" => OwnershipStatus.Wishlist, _ => throw Error(row, "Choose Owned or Wishlist.")
        };
        Guid id;
        if (Get("id").Value is { Length: > 0 } explicitId)
        {
            if (!Guid.TryParse(explicitId, out id) || id == Guid.Empty) throw Error(row, "Use a valid, nonempty UUID for Copy ID.");
        }
        else
        {
            // Use XML-illegal control separators so user strings cannot collide across field boundaries.
            var identity = string.Join('\u001f', "starfleet-library:xlsx:1", IsbnUtility.Canonical(isbn) ?? "",
                isbn.Length == 0 ? title.ToUpperInvariant() : "", isbn.Length == 0 ? authors.ToUpperInvariant() : "",
                format?.ToString() ?? "", kind?.ToString() ?? "");
            var occurrence = occurrences.GetValueOrDefault(identity);
            occurrences[identity] = occurrence + 1;
            var hash = SHA256.HashData(Encoding.UTF8.GetBytes(identity + "\u001f" + occurrence.ToString(Invariant)));
            id = new Guid(hash.AsSpan(0, 16));
        }
        return new(row, id, isbn, title, authors, format, kind, ownership, notes);
    }
}
