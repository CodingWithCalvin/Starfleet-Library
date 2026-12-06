using System.Net;
using System.Text;
using StarfleetLibrary.Core;

static class CoverSearchChecks
{
    private const string Search = """
        {"docs":[{"key":"/works/OL1W","title":"A & B","author_name":["Example Author"],"cover_i":10,"first_publish_year":2000},
        {"key":"https://untrusted.invalid/","cover_i":99},null]}
        """;
    private const string Editions = """
        {"entries":[
        {"key":"/books/OL1M","title":"A & B","isbn_13":["invalid","9780306406157"],"physical_format":"Paperback","publishers":["Example Press"],"publish_date":"2000","covers":[10,-1,"bad"]},
        {"key":"/books/OL2M","title":"A & B","isbn_10":["080442957X"],"physical_format":"Hardcover","publishers":["Second Press"],"publish_date":"2001"},
        {"key":"/books/OL3M","title":"A & B","isbn_13":["9780306406158"],"covers":[11,11]},
        {"key":"/books/OL4M","title":"A & B","isbn_10":["0306406152"],"covers":[10]},
        {"key":"/books/OL5M","title":"Combined","isbn_13":["9780306406157","9780671041045"],"physical_format":"Paperback","publishers":["Combined Press"],"publish_date":"2010"},null]}
        """;

    public static async Task EditionsAndCovers()
    {
        var calls = new List<Uri>();
        using var http = new HttpClient(new Handler(request =>
        {
            calls.Add(request.RequestUri!);
            Check.True(request.Headers.UserAgent.ToString().Contains("StarfleetLibrary"));
            return Reply(request.RequestUri!.AbsolutePath == "/search.json" ? Search : Editions);
        }));
        var service = new CoverSearch(http);
        var result = await service.FindEditionsAsync("A & B", "Example Author");
        Check.Equal(2, calls.Count);
        Check.True(calls[0].Query.Contains("title=A%20%26%20B"));
        Check.True(calls[0].Query.Contains("author=Example%20Author"));
        Check.True(calls.All(uri => uri.Host == "openlibrary.org"));
        var paperback = result.Covers.First(c => c.Isbn == "9780306406157");
        Check.True(paperback.Edition.Contains("Paperback") && paperback.Edition.Contains("Example Press"));
        Check.True(paperback.Format == BookFormat.Paperback);
        var hardcover = result.Covers.Single(c => c.Isbn == "9780804429573");
        Check.Equal("", hardcover.ImageUrl); // ISBN selection must work without artwork.
        Check.True(hardcover.Format == BookFormat.Hardcover);
        Check.True(result.Covers.First(c => c.SourceUrl.EndsWith("OL4M")).Format is null);
        Check.True(result.Covers.Where(c => c.Isbn.Length > 0).All(c => IsbnUtility.IsValid(c.Isbn)));
        Check.Equal(4, result.Editions.Length);
        var selected = result.Editions.Single(e => e.Isbn == "9780306406157");
        Check.True(selected == new TitleLookupEdition("A & B", "Example Author", selected.Isbn, "Example Press", "2000", BookFormat.Paperback, "Open Library"));
        Check.True(result.Editions.Single(e => e.Isbn == "").SuggestedFormat is null);
        var combined = result.Editions.Single(e => e.Isbn == "9780671041045");
        Check.True(combined.SuggestedFormat is null && combined.Publisher == "" && combined.PublicationYear == "");
        var covers = await service.SearchAsync("A & B", "Example Author");
        Check.Equal(2, covers.Covers.Length);
        Check.Equal(2, covers.Covers.Select(c => c.ImageUrl).Distinct().Count());
        Check.True(covers.Covers.All(c => c.ImageUrl.StartsWith("https://covers.openlibrary.org/b/id/")));
        Check.Equal("9780306406157", covers.Covers[0].Isbn);
    }
    public static void Formats()
    {
        foreach(var format in new[] { "eBook", "E-book", "EPUB", "Electronic resource", "Kindle", "PDF" }) Check.True(CoverSearch.ParseFormat(format) == BookFormat.Ebook);
        Check.True(CoverSearch.ParseFormat("Digital audio") == BookFormat.Audiobook);
        Check.True(CoverSearch.ParseFormat("Mass Market Paperback") == BookFormat.Paperback);
        Check.True(CoverSearch.ParseFormat("Hardback") == BookFormat.Hardcover);
        Check.True(CoverSearch.ParseFormat("") is null); Check.True(CoverSearch.ParseFormat("Library binding") is null);
        var print = new CoverCandidate("Title", "Author", "Paperback", "9780306406157", "", "https://openlibrary.org", BookFormat.Paperback);
        var unknown = print with { Isbn = "9780804429573", Format = null };
        var ebook = print with { Isbn = "9780671041045", Format = BookFormat.Ebook };
        Check.Equal(new[] { ebook, unknown, print }, CoverSearch.EditionsForFormat([print, unknown, ebook], BookFormat.Ebook), true);
        Check.Equal(new[] { unknown, print }, CoverSearch.EditionsForFormat([print, unknown], BookFormat.Ebook), true);
    }

    public static async Task IsbnAndFailures()
    {
        using var exact = new HttpClient(new Handler(request =>
        {
            Check.True(request.RequestUri!.Query.Contains("ISBN%3A9780306406157"));
            return Reply("""{"ISBN:9780306406157":{"title":"Exact edition","authors":[{"name":"Author"}],"cover":{"large":"http://covers.openlibrary.org/b/id/123-L.jpg"}}}""");
        }));
        var found = await new CoverSearch(exact).SearchAsync("", "", "0306406152");
        Check.Equal("9780306406157", found.Covers.Single().Isbn);
        Check.Equal("https://covers.openlibrary.org/b/id/123-L.jpg", found.Covers.Single().ImageUrl);
        using var partial = new HttpClient(new Handler(request => request.RequestUri!.AbsolutePath == "/search.json" ? Reply(Search) : new(HttpStatusCode.ServiceUnavailable)));
        var available = await new CoverSearch(partial).SearchAsync("A & B", "");
        Check.Equal(1, available.Covers.Length); Check.True(available.Notice!.Contains("could not be loaded"));
        using var malformed = new HttpClient(new Handler(_ => Reply("[]")));
        await Check.ThrowsAsync(() => new CoverSearch(malformed).SearchAsync("Title", ""));
        using var invalid = new HttpClient(new Handler(_ => throw new Exception("Invalid input must not send a request")));
        await Check.ThrowsAsync(() => new CoverSearch(invalid).SearchAsync("", ""));
        await Check.ThrowsAsync(() => new CoverSearch(invalid).SearchAsync("Title", "Author", "9780306406158"));
        using var cancel = new CancellationTokenSource(); cancel.Cancel();
        try { await new CoverSearch(invalid).FindEditionsAsync("Title", "", cancel.Token); throw new Exception("Cancellation ignored"); }
        catch (OperationCanceledException) { }
    }

    private static HttpResponseMessage Reply(string json) => new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => Task.FromResult(respond(request));
    }
}
