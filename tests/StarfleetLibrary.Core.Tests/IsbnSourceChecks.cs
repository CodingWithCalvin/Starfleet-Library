using System.Net;
using System.Text;
using StarfleetLibrary.Core;

internal static class IsbnSourceChecks
{
    public static async Task Run()
    {
        const string isbn = "9798217305872";
        const string bookUrl = "https://www.penguinrandomhouse.com/books/827370/star-trek-timelines-by-derek-tyler-attico/";
        const string publisherHtml = """
            <script type="application/ld+json">
            {"@type":"WebPage","mainEntity":{"@type":"Book","isbn":"9798217305872","name":"Star Trek Timelines",
            "author":"Derek Tyler Attico, Michael Dismuke, Kelli Fitzpatrick, Jim Johnson","publisherImprint":"DK",
            "image":"https://images.penguinrandomhouse.com/cover/9798217305872","numberOfPages":336,"workExample":[
              {"isbn":9798217498321,"bookFormat":"https://schema.org/EBook","datePublished":"2027-03-02"},
              {"isbn":9798217305872,"bookFormat":"https://schema.org/Hardcover","datePublished":"2026-11-24"}]}}
            </script>
            """;
        using var openLibrary = Client(_ => Json("{}"));
        using var publisher = Client(request =>
        {
            if (request.RequestUri!.AbsoluteUri == $"https://www.penguinrandomhouse.com/books/isbn/{isbn}/")
                return new HttpResponseMessage(HttpStatusCode.Found) { Headers = { Location = new Uri(bookUrl) } };
            Require(request.RequestUri.AbsoluteUri == bookUrl, "Unexpected publisher URL");
            return new HttpResponseMessage { Content = new StringContent(publisherHtml, Encoding.UTF8, "text/html") };
        });
        var result = await new ISBNLookup(openLibrary, publisher).FindEditionAsync(isbn);
        Require(result.MetadataSource == "Penguin Random House" && result.OfficialSourceUrl == bookUrl, "Missing publisher attribution");
        Require(result.Book.Title == "Star Trek Timelines" && result.Book.Publisher == "DK" && result.Book.Isbn == isbn &&
            result.Book.Authors == "Derek Tyler Attico, Michael Dismuke, Kelli Fitzpatrick, Jim Johnson", "Incomplete publisher record");
        Require(result.SuggestedFormat == BookFormat.Hardcover && result.Book.PublicationYear == "2026" && result.Book.PageCount == 336 &&
            result.Book.CoverUrl == $"https://images.penguinrandomhouse.com/cover/{isbn}", "Lookup mixed the hardcover and ebook");

        // A link to the requested edition inside another book's metadata cannot authenticate the page itself.
        var otherPage = publisherHtml.Replace("\"isbn\":\"9798217305872\"", "\"isbn\":\"9798217498321\"");
        using var mismatch = Client(_ => new HttpResponseMessage { Content = new StringContent(otherPage) });
        using var emptyCatalog = Client(_ => new HttpResponseMessage { Content = new StringContent(
            """<searchRetrieveResponse xmlns="http://www.loc.gov/zing/srw/"><numberOfRecords>0</numberOfRecords></searchRetrieveResponse>""") });
        try
        {
            await new ISBNLookup(openLibrary, mismatch, k10PlusClient: emptyCatalog).FindEditionAsync(isbn);
            throw new Exception("Accepted publisher page for a different ISBN");
        }
        catch (IsbnNotFoundException) { }

        const string results = """
            {"totalItems":3,"items":[
              {"volumeInfo":{"title":"Other edition","industryIdentifiers":[{"type":"ISBN_13","identifier":"9798217498321"}]}},
              {"volumeInfo":{"title":"Inconsistent edition","industryIdentifiers":[{"type":"ISBN_13","identifier":"9780671019150"},{"type":"ISBN_10","identifier":"0671520962"}]}},
              {"volumeInfo":{"title":"Q-Space","authors":["Greg Cox"],"publisher":"Pocket Books",
                "industryIdentifiers":[{"type":"ISBN_10","identifier":"0-671-01915-5"}],"publishedDate":"1998-08","pageCount":288,
                "imageLinks":{"thumbnail":"http://books.google.com/books/content?id=fixture"},"printType":"BOOK"},
               "accessInfo":{"epub":{"isAvailable":true}}}]}
            """;
        using var google = Client(request =>
        {
            Require(request.RequestUri!.Host == "www.googleapis.com" && request.RequestUri.Query.Contains("isbn%3A9780671019150") &&
                !request.RequestUri.Query.Contains("fixture-key") && request.Headers.GetValues("X-Goog-Api-Key").Single() == "fixture-key", "Wrong Google Books request");
            return Json(results);
        });
        using var unexpected = Client(_ => throw new Exception("Publisher lookup after an exact Google Books result"));
        result = await new ISBNLookup(openLibrary, unexpected, google, "fixture-key").FindEditionAsync("9780671019150");
        Require(result.MetadataSource == "Google Books" && result.Book.Title == "Q-Space" && result.Book.Authors == "Greg Cox" &&
            result.Book.Publisher == "Pocket Books" && result.Book.PublicationYear == "1998" && result.Book.PageCount == 288, "Ignored exact cross-publisher edition");
        Require(result.SuggestedFormat is null && result.OfficialSourceUrl is null && result.Book.CoverUrl?.StartsWith("https://books.google.com/") == true,
            "Preview misidentified as a binding or official licensing evidence");
        foreach (var response in new[] { Json(results), Json("""{"totalItems":0}"""), new HttpResponseMessage(HttpStatusCode.TooManyRequests) })
        {
            using var secondary = Client(_ => response);
            result = await new ISBNLookup(openLibrary, publisher, secondary, "fixture-key").FindEditionAsync(isbn);
            Require(result.MetadataSource == "Penguin Random House", "Google Books mismatch, absence or outage blocked a publisher match");
        }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    private static HttpResponseMessage Json(string content) => new() { Content = new StringContent(content, Encoding.UTF8, "application/json") };
    private static HttpClient Client(Func<HttpRequestMessage, HttpResponseMessage> respond) => new(new Handler(respond));
    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(respond(request));
    }
}
