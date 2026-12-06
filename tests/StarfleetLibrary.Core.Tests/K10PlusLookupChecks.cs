using System.Net;
using System.Text;
using StarfleetLibrary.Core;

internal static class K10PlusLookupChecks
{
    private const string Record = """
        <record><recordData><mods xmlns="http://www.loc.gov/mods/v3">
          <titleInfo><nonSort>The  </nonSort><title>great Gatsby</title></titleInfo>
          <name type="personal"><namePart>Fitzgerald, F. Scott</namePart><namePart type="date">1896-1940</namePart><role><roleTerm>aut</roleTerm></role></name>
          <name type="personal"><namePart>Sample, Writer</namePart><role><roleTerm>wpr</roleTerm></role></name>
          <originInfo><edition>Paperback edition</edition></originInfo>
          <originInfo eventType="publication"><agent><namePart>Scribner</namePart><role><roleTerm>publisher</roleTerm></role></agent><dateIssued>[2004]</dateIssued></originInfo>
          <physicalDescription><extent>180 S.</extent></physicalDescription>
          <identifier type="isbn">0743273567</identifier>
        </mods></recordData></record>
        """;

    public static async Task Run()
    {
        const string isbn = "9780743273565";
        using var open = new HttpClient(new Handler(_ => new() { Content = new StringContent("{}") }));
        using var publisher = new HttpClient(new Handler(_ => new(HttpStatusCode.NotFound)));
        async Task<IsbnLookupResult> Lookup(string xml)
        {
            using var catalog = new HttpClient(new Handler(request =>
            {
                if (request.RequestUri?.Host != "sru.k10plus.de" || !request.RequestUri.Query.Contains($"pica.isb%3D{isbn}"))
                    throw new Exception("K10plus did not query the canonical ISBN.");
                return new() { Content = new StringContent(xml, Encoding.UTF8, "application/xml") };
            }));
            return await new ISBNLookup(open, publisher, k10PlusClient: catalog).FindEditionAsync(isbn);
        }

        var result = await Lookup(Response(Record));
        Require(result.Book.Title == "The great Gatsby" && result.Book.Authors == "F. Scott Fitzgerald"
            && result.Book.Publisher == "Scribner" && result.Book.PublicationYear == "2004" && result.Book.PageCount == 180
            && result.SuggestedFormat == BookFormat.Paperback && result.Book.Isbn == isbn && result.OfficialSourceUrl is null,
            "Single-edition MODS metadata, author roles, or ISBN-10 equivalence failed.");

        var merged = Record.Replace("</mods>", """<identifier type="isbn">9798217305872</identifier></mods>""");
        result = await Lookup(Response(merged));
        Require(result.Book.Title == "The great Gatsby" && result.Book.Authors == "F. Scott Fitzgerald" && result.SuggestedFormat is null
            && result.Book.PageCount == 0 && result.Book.Publisher == "" && result.Book.PublicationYear == "" && result.OfficialSourceUrl is null,
            "A multi-edition MODS record supplied binding-specific details.");
        result = await Lookup(Response(merged + Record, 2));
        Require(result.SuggestedFormat == BookFormat.Paperback, "An earlier multi-edition record hid the precise edition match.");

        var wrongRecord = Record.Replace("0743273567", "9798217305872");
        var invalid = wrongRecord.Replace("</mods>", """<identifier type="isbn" invalid="yes">0743273567</identifier></mods>""");
        foreach (var xml in new[] { Response(wrongRecord), Response(invalid), Response("", 0) })
        {
            try { await Lookup(xml); throw new Exception("A missing, invalid, or unconfirmed ISBN matched."); }
            catch (IsbnNotFoundException) { }
        }
        foreach (var xml in new[] { Response("<diagnostics/>", 0), "<invalid>", "<!DOCTYPE s SYSTEM 'urn:blocked'>" + Response(Record) })
        {
            try { await Lookup(xml); throw new Exception("A catalog or malformed XML error was reported as a successful lookup."); }
            catch (HttpRequestException) { }
        }
    }

    public static async Task TitleSearch()
    {
        const string isbn = "9780743273565";
        var record = Record.Replace("</titleInfo>", "<subTitle>A novel</subTitle></titleInfo>");
        var merged = record.Replace("</mods>", """<identifier type="isbn">9798217305872</identifier></mods>""");
        var withoutIsbn = record.Replace("""<identifier type="isbn">0743273567</identifier>""", "");
        using var catalog = new HttpClient(new Handler(request =>
        {
            var query = Uri.UnescapeDataString(request.RequestUri!.Query);
            Require(query.Contains("pica.tit=\"The great Gatsby\"") && query.Contains("pica.per=\"Fitzgerald, F Scott\""),
                "The title and author search did not send literal title words and both name orders.");
            return new() { Content = new StringContent(Response(merged + record + withoutIsbn, 3), Encoding.UTF8, "application/xml") };
        }));
        var editions = await K10PlusCatalog.FindByTitleAsync(catalog, "The great: Gatsby", "F. Scott Fitzgerald", default);
        Require(editions.Length == 3 && editions.All(e => e.Title == "The great Gatsby: A novel"),
            "Lost an edition, duplicated an ISBN, or dropped a subtitle.");
        var exact = editions.Single(e => e.Isbn == isbn);
        Require(exact.Authors == "F. Scott Fitzgerald" && exact.Publisher == "Scribner" && exact.SuggestedFormat == BookFormat.Paperback,
            "A shared record took precedence over the precise edition.");
        var other = editions.Single(e => e.Isbn == "9798217305872");
        Require(other.Publisher == "" && other.PublicationYear == "" && other.SuggestedFormat == null,
            "A shared record supplied details from a different edition.");
        Require(editions.Single(e => e.Isbn == "").SuggestedFormat == BookFormat.Paperback, "Lost the edition without an ISBN.");
    }

    private static string Response(string records, int count = 1) =>
        $"""<searchRetrieveResponse xmlns="http://www.loc.gov/zing/srw/"><numberOfRecords>{count}</numberOfRecords><records>{records}</records></searchRetrieveResponse>""";

    private static void Require(bool check, string message)
    {
        if (!check) throw new Exception(message);
    }

    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(respond(request));
    }
}
