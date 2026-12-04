using System.Net;
using System.Text.Json;
using StarfleetLibrary.Core;

internal static class LookupChecks
{
    public static async Task Run()
    {
        var handler = new MetadataHandler("9780671520960");
        using var client = new HttpClient(handler);
        var lookup = new ISBNLookup(client, client);
        var result = await lookup.FindEditionAsync("0671520962");
        var found = result.Book;
        Assert(result.SuggestedFormat is null && result.OfficialSourceUrl is null && result.MetadataSource == "Open Library", "Open Library supplied an unverified format or source");
        Assert(found.Series == TrekSeries.Voyager && found.BookNumber == "2", "Reference did not correct the series and number");
        Assert(handler.Calls == 1, "Known reference made unnecessary edition request");
        handler.Isbn = "9780306406157";
        handler.Edition = "{\"series\":[\"Star Trek: The Next Generation #7\"]}";
        found = await lookup.FindAsync(handler.Isbn);
        Assert(found.Series == TrekSeries.NextGeneration && found.BookNumber == "7", "Explicit series metadata was ignored");
        foreach (var metadata in new[] { "{}", "[]", "{\"series\":[\"Homecoming Book 1\"]}", "{\"series\":[\"Voyager #2\",\"Voyager #3\"]}", "{\"series\":42}", "broken" })
        {
            handler.Edition = metadata;
            found = await lookup.FindAsync(handler.Isbn);
            Assert(found.Title == "Homecoming Book 1" && found.BookNumber == "" && found.Authors == "Example Author", "Optional metadata damaged title/author lookup or guessed a number");
        }
        handler.EditionStatus = HttpStatusCode.ServiceUnavailable;
        found = await lookup.FindAsync(handler.Isbn);
        Assert(found.BookNumber == "" && found.Title.Length > 0, "Optional HTTP failure discarded metadata");
        handler.CancelEdition = true;
        found = await lookup.FindAsync(handler.Isbn);
        Assert(found.BookNumber == "" && found.Title.Length > 0, "Optional timeout discarded metadata");
        using var cancel = new CancellationTokenSource();
        handler.CallerCancellation = cancel;
        try { await lookup.FindAsync(handler.Isbn, cancel.Token); throw new Exception("Caller cancellation was swallowed"); }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }

        await CheckMisses();
    }

    private static async Task CheckMisses()
    {
        const string isbn = "0671520962";
        const string expectedUrl = "https://www.penguinrandomhouse.com/books/isbn/9780671520960/";
        const string zeroRecords = """<searchRetrieveResponse xmlns="http://www.loc.gov/zing/srw/"><numberOfRecords>0</numberOfRecords></searchRetrieveResponse>""";
        var missing = HttpStatusCode.NotFound;
        var offline = HttpStatusCode.ServiceUnavailable;
        foreach (var (primary, json, publisher, error) in new[]
        {
            (HttpStatusCode.OK, "{}", missing, typeof(IsbnNotFoundException)),
            (HttpStatusCode.OK, """{"ISBN:9780671520960":{"title":"Mixed editions","identifiers":{"isbn_10":["0671520962"],"isbn_13":["9798217305872"]}}}""",
                missing, typeof(IsbnNotFoundException)),
            (missing, "", missing, typeof(IsbnNotFoundException)),
            (offline, "", missing, typeof(HttpRequestException)),
            (HttpStatusCode.OK, "{}", offline, typeof(HttpRequestException)),
            (HttpStatusCode.OK, "invalid JSON", missing, typeof(HttpRequestException))
        })
        {
            var primaryHandler = new ReplyHandler(primary, json);
            var publisherHandler = new ReplyHandler(publisher, "");
            var catalogHandler = new ReplyHandler(HttpStatusCode.OK, zeroRecords);
            using var openLibrary = new HttpClient(primaryHandler);
            using var publisherClient = new HttpClient(publisherHandler);
            using var catalogClient = new HttpClient(catalogHandler);
            try { await new ISBNLookup(openLibrary, publisherClient, k10PlusClient: catalogClient).FindAsync(isbn); throw new Exception("Unexpected ISBN result."); }
            catch (Exception ex) when (ex.GetType() == error) { }
            Assert(primaryHandler.Calls == 1 && publisherHandler.Calls == 1 && catalogHandler.Calls == 1 && publisherHandler.LastUrl == expectedUrl,
                "Lookup did not try the canonical ISBN once with each source");
        }

        var timedOut = new ReplyHandler(HttpStatusCode.OK, "") { Timeout = true };
        var absent = new ReplyHandler(missing, "");
        var emptyCatalog = new ReplyHandler(HttpStatusCode.OK, zeroRecords);
        using var slowClient = new HttpClient(timedOut);
        using var finalClient = new HttpClient(absent);
        using var emptyClient = new HttpClient(emptyCatalog);
        var lookup = new ISBNLookup(slowClient, finalClient, k10PlusClient: emptyClient);
        try { await lookup.FindAsync(isbn); throw new Exception("Provider timeout reported as an edition miss."); }
        catch (TimeoutException) { }
        Assert(absent.Calls == 1, "Timeout consumed the next provider's opportunity to look up the ISBN");
        try { await lookup.FindAsync("bad"); throw new Exception("Invalid ISBN accepted."); }
        catch (ArgumentException) { }
        try { await lookup.FindAsync(isbn, new CancellationToken(canceled: true)); throw new Exception("Caller cancellation was swallowed."); }
        catch (OperationCanceledException) { }
        Assert(timedOut.Calls == 1 && absent.Calls == 1 && emptyCatalog.Calls == 1, "Invalid or canceled lookup started a network request");
    }

    private sealed class ReplyHandler(HttpStatusCode status, string content) : HttpMessageHandler
    {
        public int Calls;
        public bool Timeout;
        public string? LastUrl;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            LastUrl = request.RequestUri?.AbsoluteUri;
            if (Timeout) throw new OperationCanceledException();
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(content) });
        }
    }
    private static void Assert(bool value, string message) { if (!value) throw new Exception(message); }
    private sealed class MetadataHandler(string isbn) : HttpMessageHandler
    {
        public string Isbn = isbn;
        public int Calls;
        public string Edition = "{}";
        public HttpStatusCode EditionStatus = HttpStatusCode.OK;
        public bool CancelEdition;
        public CancellationTokenSource? CallerCancellation;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            if (request.RequestUri!.AbsolutePath == "/api/books")
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(new Dictionary<string, object> { [$"ISBN:{Isbn}"] = new { title = "Homecoming Book 1", authors = new[] { new { name = "Example Author" } }, publish_date = "1995" } })) });
            Assert(request.RequestUri.AbsolutePath == $"/isbn/{Isbn}.json", "Wrong edition endpoint");
            CallerCancellation?.Cancel();
            if (CancelEdition) throw new OperationCanceledException();
            return Task.FromResult(new HttpResponseMessage(EditionStatus) { Content = new StringContent(Edition) });
        }
    }
}
