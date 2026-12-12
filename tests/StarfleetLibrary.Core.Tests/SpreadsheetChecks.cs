using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using StarfleetLibrary.Core;

internal static class SpreadsheetChecks
{
    private const string Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private const string Relations = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private const string PackageRels = "http://schemas.openxmlformats.org/package/2006/relationships";
    private const string Type = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml";

    private static string Row(params string[] cells) => "<row>" + string.Concat(cells) + "</row>";
    private static string Text(string value) => $"<c t=\"inlineStr\"><is><t>{value}</t></is></c>";
    private static string Number(string value) => $"<c><v>{value}</v></c>";

    private static MemoryStream Workbook(string rows, string strings = "", string type = Type, string target = "../worksheets/list.xml",
        string extraRelation = "", string worksheetPrefix = "")
    {
        var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            void Part(string name, string value)
            {
                using var writer = new StreamWriter(archive.CreateEntry(name).Open(), new UTF8Encoding(false));
                writer.Write(value);
            }
            Part("[Content_Types].xml", $"<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"><Override PartName=\"/xl/custom/workbook.xml\" ContentType=\"{type}\"/></Types>");
            Part("_rels/.rels", $"<Relationships xmlns=\"{PackageRels}\"><Relationship Id=\"office\" Type=\"{Relations}/officeDocument\" Target=\"xl/custom/workbook.xml\"/></Relationships>");
            Part("xl/custom/workbook.xml", $"<workbook xmlns=\"{Main}\" xmlns:r=\"{Relations}\"><sheets><sheet name=\"Library\" sheetId=\"9\" r:id=\"chosen\"/></sheets></workbook>");
            Part("xl/custom/_rels/workbook.xml.rels", $"<Relationships xmlns=\"{PackageRels}\"><Relationship Id=\"chosen\" Type=\"{Relations}/worksheet\" Target=\"{target}\" {extraRelation}/><Relationship Id=\"text\" Type=\"{Relations}/sharedStrings\" Target=\"/xl/strings.xml\"/></Relationships>");
            Part("xl/worksheets/list.xml", $"{worksheetPrefix}<worksheet xmlns=\"{Main}\"><sheetData>{rows}</sheetData></worksheet>");
            Part("xl/strings.xml", $"<sst xmlns=\"{Main}\">{strings}</sst>");
        }
        stream.Position = 0;
        return stream;
    }

    public static async Task Values()
    {
        var header = Row("<c t=\"s\"><v>0</v></c>", Text("Book Title"), Text("Author(s)"), Text("Book Format"),
            Text("Kind"), Text("Ownership Status"), Text("Personal notes"), Text("Copy ID"));
        const string original = "bb17547d-8b6a-44b0-909b-f9e1251ebcc2";
        var sparse = $"<row r=\"5\"><c r=\"B5\" t=\"inlineStr\"><is><r><t>Deep </t></r><r><t>Space</t></r><rPh sb=\"0\" eb=\"2\"><t>phonetic guide</t></rPh></is></c>" +
            $"<c r=\"C5\" t=\"s\"><v>1</v></c>{Text("e-book")}{Text("comic")}{Text("wish list")}{Text("private &amp; personal")}{Text(original)}</row>";
        var strings = "<si><r><t>IS</t></r><r><t>BN</t></r></si><si><t>Author, One</t></si>";
        var duplicates = Row(Text("0-8044-2957-X")) + Row(Text("080442957x"));
        using var file = Workbook(Row() + header + duplicates + sparse + Row(Number("9.781441247100E+12")) +
            Row(Text("9.781441247100e12")) + Row(Number("671652419")), strings);
        var result = await SpreadsheetReader.ReadAsync(file);
        // Check the test fixture itself explicitly, then assert no inferred edition metadata or fake title was added.
        if (result.Count != 6 || result[0].Isbn != "080442957X" || result[0].Title.Length != 0 ||
            result[0].Format.HasValue || result[0].Kind.HasValue || result[0].Ownership != OwnershipStatus.Owned ||
            result[0].SourceId == result[1].SourceId) throw new Exception("ISBN text or duplicate identities changed.");
        var third = result[2];
        if (third.RowNumber != 5 || third.Title != "Deep Space" || third.Authors != "Author, One" ||
            third.Format != BookFormat.Ebook || third.Kind != BookKind.Comic || third.Ownership != OwnershipStatus.Wishlist ||
            third.Notes != "private & personal" || third.SourceId != Guid.Parse(original))
            throw new Exception("Sparse Excel row lost data or exposed a phonetic guide.");
        if (result[3].Isbn != "9781441247100" || result[4].Isbn != result[3].Isbn || result[5].Isbn != "0671652419")
            throw new Exception("Numeric or scientific ISBN changed.");
        using var second = Workbook(header + Row(Number("9781441247100")) + duplicates, strings);
        var again = await SpreadsheetReader.ReadAsync(second);
        if (again[0].SourceId != result[3].SourceId || again[1].SourceId != result[0].SourceId || again[2].SourceId != result[1].SourceId)
            throw new Exception("Reordering unrelated rows changed the generated copy IDs.");
        using var paired = Workbook(Row(Text("ISBN-10"), Text("ISBN_13")) + Row(Text("0671652419"), Number("9780671652418")));
        var pair = (await SpreadsheetReader.ReadAsync(paired)).Single();
        if (pair.Isbn != "9780671652418") throw new Exception("Equivalent ISBN-10/13 columns were not recognized.");
    }

    public static async Task Invalid()
    {
        async Task Reject(Stream input, string contains)
        {
            using (input)
            {
                try { await SpreadsheetReader.ReadAsync(input); }
                catch (InvalidDataException error) when (error.Message.Contains(contains, StringComparison.OrdinalIgnoreCase)) { return; }
            }
            throw new Exception("Expected a workbook error mentioning " + contains);
        }
        var header = Row(Text("ISBN"));
        await Reject(new MemoryStream("CSV"u8.ToArray()), ".xlsx");
        await Reject(new MemoryStream(new byte[SpreadsheetReader.MaximumBytes + 1]), "5 MB");
        await Reject(Workbook(header, type: "application/vnd.ms-excel.sheet.macroEnabled.main+xml"), "macro");
        await Reject(Workbook(header, target: "https://example.org/sheet", extraRelation: "TargetMode=\"External\""), "external");
        await Reject(Workbook(header, worksheetPrefix: "<!DOCTYPE worksheet [<!ENTITY foo 'value'>]>"), "XML");
        await Reject(Workbook(header + Row("<c><f>1+1</f><v>2</v></c>")), "Row 2: Replace formulas");
        await Reject(Workbook(header + Row("<c t=\"s\"><v>1</v></c>")), "Row 2: Invalid shared");
        await Reject(Workbook(header + Row("<c t=\"s\"><v>-1</v></c>")), "Row 2: Invalid shared");
        await Reject(Workbook(header + Row(Number("-9780671652418"))), "numeric ISBN");
        await Reject(Workbook(header + Row(Text("0000000000"))), "ISBN is invalid");
        await Reject(Workbook(Row(Text("ISBN10"), Text("ISBN13")) + Row(Text("0671652419"), Text("9781441247100"))), "different editions");
        await Reject(Workbook(Row(Text("ISBN"), Text("Format")) + Row(Text("0671652419"), Text("print"))), "Row 2: Choose");
        await Reject(Workbook(Row(Text("ISBN"), Text("Notes")) + "<row r=\"98\"><c r=\"B98\" t=\"inlineStr\"><is><t>only a note</t></is></c></row>"), "Row 98: Supply");
        await Reject(Workbook(Row(Text("Title"), Text("Authors"), Text("Author"))), "Duplicate");
        await Reject(Workbook(Row(Text("Notes"))), "ISBN column");
        var repeatedId = Row(Text("0671652419"), Text("0fab6bd1-c050-4c7b-8b56-f2c7d8f4c91f"));
        await Reject(Workbook(Row(Text("ISBN"), Text("Source ID")) + repeatedId + repeatedId), "Row 3: Copy IDs");
        await Reject(Workbook(header + string.Concat(Enumerable.Repeat(Row(Text("0671652419")), SpreadsheetReader.MaximumRows + 1))), "5,000");
    }

    public static async Task Catalog()
    {
        var book = new EditionMetadata
        {
            Title = "=Star Trek <Test> & Friends", Authors = "Renée Example", Publisher = "Test Press",
            Isbn = "9780671652418", PublisherIdentifier = "TNG-42", Series = TrekSeries.NextGeneration,
            Kind = BookKind.Comic, PublicationType = PublicationType.Comic, Format = BookFormat.Ebook,
            StoryArcId = "none", PublicationYear = "2026", Edition = "Anniversary", PageCount = 270, BookNumber = "42",
            OfficialSourceUrl = "https://example.org/books/42", CoverAssetId = new string('a', 64), EligibilityNotes = "Notes\vwith _x0041_ & 🖖."
        };
        var edition = new CatalogEdition(Guid.NewGuid(), Guid.NewGuid(), 12, book);
        using var exported = new MemoryStream(CatalogWorkbook.Write([edition]));
        var row = (await CatalogWorkbook.ReadAsync(exported)).Single();
        if (row.Error != null || row.Metadata != book || row.EditionId != edition.Id || row.WorkId != edition.WorkId ||
            row.Version != 12 || !row.HasFormat || row.Number != 2)
            throw new Exception("Export/import changed catalog metadata or interpreted a title as a formula.");

        var adaptation = book with { Kind = BookKind.Book, PublicationType = PublicationType.FilmNovelization,
            IsYoungAdult = true, IsRelaunch = false };
        var next = adaptation with { PublicationType = PublicationType.OriginalNovel, IsYoungAdult = false, IsRelaunch = true };
        EditionMetadata[] types = [adaptation, next, next with { PublicationType = PublicationType.Novella },
            next with { PublicationType = PublicationType.ShortStoryCollection }, next with { PublicationType = PublicationType.ShortStory }];
        using var classified = new MemoryStream(CatalogWorkbook.Write(types.Select(m => edition with { Metadata = m }).ToArray()));
        var classifiedRows = await CatalogWorkbook.ReadAsync(classified);
        for (var i = 0; i < types.Length; i++) Check.Equal(types[i], classifiedRows[i].Metadata);
        var olderClient = next with { IsRelaunch = null };
        Check.True(olderClient.Normalize(next).IsRelaunch == true);
        Check.True((olderClient with { PublicationType = PublicationType.Guide }).Normalize(next).IsRelaunch == false);
        using var flags = Workbook(Row(Text("ISBN"), Text("Young adult"), Text("Relaunch"), Text("Publication type")) +
            Row(Text(book.Isbn), Text("No")) + Row(Text(book.Isbn), Text("maybe")) +
            Row(Text(book.Isbn), Text("Yes"), Text("No"), Text("Episode novelization")));
        var edited = await CatalogWorkbook.ReadAsync(flags);
        Check.Equal(adaptation with { IsYoungAdult = false }, edited[0].ApplyTo(adaptation));
        Check.Equal(next, edited[0].ApplyTo(next));
        Check.True(edited[1].Error != null);
        Check.Equal(adaptation with { PublicationType = PublicationType.EpisodeNovelization }, edited[2].ApplyTo(adaptation));
        Check.Equal("isRelaunch", (next with { PublicationType = PublicationType.Guide }).Validate()?.Field);
        Check.Equal("publicationType", (next with { PublicationType = (PublicationType)99 }).Validate()?.Field);
        using var template = new MemoryStream(CatalogWorkbook.Write([]));
        if ((await CatalogWorkbook.ReadAsync(template)).Count != 0) throw new Exception("Template contains edition records.");
        using var input = Workbook(Row(Text("ISBN-10"), Text("Series"), Text("Author"), Text("Page count")) +
            Row(Number("671652419"), Text("DS9"), Text("A. Author"), Text("301")) +
            Row(Text("1234")) + Row(Number("671652419"), Text("unrecognized series")));
        var contribution = await CatalogWorkbook.ReadAsync(input);
        var changed = contribution[0].ApplyTo(book);
        if (changed != (book with { Series = TrekSeries.DeepSpaceNine, Authors = "A. Author", PageCount = 301 }) ||
            contribution[0].HasFormat || contribution[1] is not { Number: 3, Error: not null } ||
            contribution[2] is not { Number: 4, Error: not null })
            throw new Exception("A partial or invalid contributor row was applied incorrectly.");

        using var arcs = Workbook(Row(Text("ISBN"), Text("Story arc"), Text("Story arc part")) +
            Row(Text(book.Isbn)) + Row(Text(book.Isbn), Text("The Left Hand of Destiny")) +
            Row(Text(book.Isbn), Text("No story arc")) + Row(Text(book.Isbn), Text("none"), Text("1")));
        var arcRows = await CatalogWorkbook.ReadAsync(arcs);
        var assigned = book with { StoryArcId = "destiny", StoryArcPart = 2 };
        Check.Equal(assigned, arcRows[0].ApplyTo(assigned));
        Check.Equal(assigned with { StoryArcId = "the-left-hand-of-destiny", StoryArcPart = null }, arcRows[1].ApplyTo(assigned));
        Check.Equal(book, arcRows[2].ApplyTo(assigned));
        Check.True(arcRows[3].ApplyTo(assigned).ValidationError != null);
        var directory = new CatalogReferenceData([new(42, "New catalog series", "NEW")],
            [new("new-arc", "New catalog arc", [(TrekSeries)42], [new(1, "New part", [], [])], [], [], [])]);
        using var customWorkbook = Workbook(Row(Text("ISBN"), Text("Series"), Text("Story arc"), Text("Story arc part")) +
            Row(Text(book.Isbn), Text("NEW"), Text("New catalog arc"), Text("1")));
        var custom = (await CatalogWorkbook.ReadAsync(customWorkbook, references: directory)).Single();
        Check.True(custom.Error is null);
        var customEdition = custom.ApplyTo(book);
        Check.Equal((TrekSeries)42, customEdition.Series);
        Check.Equal("new-arc", customEdition.StoryArcId);
        Check.True(customEdition.Validate(references: directory) is null);
        var crossover = new CatalogReferenceData([..directory.Series, new(43, "Another series", "SECOND")],
            [directory.Arcs[0] with { Series = [(TrekSeries)42, (TrekSeries)43],
                Parts = [directory.Arcs[0].Parts[0] with { Series = [(TrekSeries)42] }] }]);
        var wrongPart = customEdition with { Series = (TrekSeries)43 };
        Check.Equal("storyArcPart", wrongPart.Validate(references: crossover)?.Field);
        Check.True((wrongPart with { Title = "Corrected title" }).Validate(wrongPart, crossover) is null);
        using var customExport = new MemoryStream(CatalogWorkbook.Write([edition with { Metadata = customEdition }], directory));
        Check.Equal(customEdition, (await CatalogWorkbook.ReadAsync(customExport, references: directory)).Single().Metadata);
        // Check deserialization of saved API records, including the original automatic marker.
        foreach (var stored in new[] { "{}", """{"storyArcId":null}""", """{"storyArcId":""}""", """{"storyArcId":"auto"}""" })
            Check.Equal("none", System.Text.Json.JsonSerializer.Deserialize<EditionMetadata>(stored, System.Text.Json.JsonSerializerOptions.Web)!.StoryArcId);
        var legacy = book with { StoryArcId = "" };
        using var legacyExport = new MemoryStream(CatalogWorkbook.Write([edition with { Metadata = legacy }]));
        var imported = (await CatalogWorkbook.ReadAsync(legacyExport)).Single();
        Check.Equal("none", imported.Metadata.StoryArcId);
        Check.Equal(legacy.Normalize(), imported.ApplyTo(legacy).Normalize());
    }

    public static async Task WebsiteTemplate()
    {
        using var file = new MemoryStream();
        var template = Path.Combine(AppContext.BaseDirectory, "Fixtures", "library-import-template.xlsx");
        await using (var original = File.OpenRead(template)) await original.CopyToAsync(file);
        file.Position = 0;
        try
        {
            await SpreadsheetReader.ReadAsync(file);
            throw new Exception("The shipped template should start without example copies.");
        }
        catch (InvalidDataException error) when (error.Message.Contains("at least one book", StringComparison.Ordinal)) { }

        file.Position = 0;
        using (var zip = new ZipArchive(file, ZipArchiveMode.Update, leaveOpen: true))
        {
            using var part = zip.GetEntry("xl/worksheets/sheet1.xml")!.Open();
            var sheet = XDocument.Load(part);
            XNamespace ns = sheet.Root!.Name.Namespace;
            var data = sheet.Root.Element(ns + "sheetData")!;
            var row = data.Elements(ns + "row").FirstOrDefault(e => (int?)e.Attribute("r") == 2);
            if (row == null) { row = new XElement(ns + "row", new XAttribute("r", 2)); data.Add(row); }
            row.ReplaceNodes(new XElement(ns + "c", new XAttribute("r", "A2"), new XAttribute("t", "inlineStr"),
                new XElement(ns + "is", new XElement(ns + "t", "0671652419"))));
            part.Position = 0;
            part.SetLength(0);
            sheet.Save(part);
        }
        file.Position = 0;
        var book = (await SpreadsheetReader.ReadAsync(file)).Single();
        if (book.RowNumber != 2 || book.Isbn != "0671652419" || book.Format.HasValue)
            throw new Exception("The populated website template did not preserve the entered ISBN.");
    }
}
