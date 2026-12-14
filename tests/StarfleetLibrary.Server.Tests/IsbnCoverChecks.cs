using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using SkiaSharp;

namespace StarfleetLibrary.Server.Tests;

internal static class IsbnCoverChecks
{
    public static async Task Run(HttpClient guest, HttpClient member, IsbnCoverFixture fixture)
    {
        const string isbn = "9780671002381";
        const string endpoint = "/api/covers/isbn/";
        const string image = "https://covers.openlibrary.org/b/isbn/" + isbn + "-L.jpg?default=false";
        const string archive = "https://archive.org/download/olcovers40/olcovers40-L.zip/403196-L.jpg";
        const string file = "https://ia800708.us.archive.org/view_archive.php?archive=/16/items/olcovers40/olcovers40-L.zip&file=403196-L.jpg";
        async Task ExpectError(HttpStatusCode expected, string? field = null, string input = isbn)
        {
            using var response = await member.PostAsync(endpoint + input, null);
            Check(response.StatusCode == expected, $"ISBN cover lookup returned {response.StatusCode}, expected {expected}.");
            var error = await response.Content.ReadFromJsonAsync<JsonElement>();
            var actualField = error.TryGetProperty("field", out var target) ? target.GetString() : null;
            Check(actualField == field, "Cover lookup error was directed to the wrong field.");
        }

        using var denied = await guest.PostAsync(endpoint + isbn, null);
        Check(denied.StatusCode == HttpStatusCode.Unauthorized, "Cover lookup requires a signed-in member.");
        await ExpectError(HttpStatusCode.BadRequest, "isbn", "123");
        Check(fixture.Requests.Count == 0, "Invalid input reached a cover provider.");

        fixture.Respond = uri => uri.AbsoluteUri switch
        {
            image => Redirect(archive),
            archive => Redirect(file),
            file => Artwork(900, 1800),
            _ => new(HttpStatusCode.NotFound)
        };
        using var found = await member.PostAsync(endpoint + "0-671-00238-4", null);
        found.EnsureSuccessStatusCode();
        var asset = await found.Content.ReadFromJsonAsync<JsonElement>();
        Check(new[] {image, archive, file}.All(url => fixture.Requests.Contains(new Uri(url))), "ISBN lookup did not follow the artwork redirect chain.");
        Check(asset.GetProperty("width").GetInt32() == 800 && asset.GetProperty("height").GetInt32() == 1600, "A regular ISBN lookup should fit artwork to 1600 pixels.");
        var id = asset.GetProperty("id").GetString()!;
        using var preview = await CoverChecks.Image(member, id);
        preview.EnsureSuccessStatusCode();
        Check(preview.Content.Headers.ContentType?.MediaType == "image/jpeg", "The stored cover could not be previewed as a JPEG.");
        using var unpublished = await CoverChecks.Image(guest, id);
        Check(unpublished.StatusCode == HttpStatusCode.NotFound, "A searched cover was public before approval.");
        using var artwork = Artwork(900, 1800);
        using var upload = await member.PostAsync("/api/covers", artwork.Content);
        upload.EnsureSuccessStatusCode();
        var uploaded = await upload.Content.ReadFromJsonAsync<JsonElement>();
        Check(uploaded.GetProperty("id").GetString() == id, "An upload and a regular ISBN search should normalize identical artwork consistently.");

        foreach (var unusable in new Func<HttpResponseMessage>[]
        {
            () => Artwork(1, 1),
            () => new(HttpStatusCode.OK) { Content = new StringContent("Image service unavailable") },
            () => Redirect("https://example.org/catalog"),
            () => throw new TaskCanceledException("Simulated upstream timeout")
        })
        {
            fixture.Requests.Clear();
            fixture.Respond = uri => uri.AbsoluteUri == image ? unusable()
                : uri.AbsoluteUri == "https://images.penguinrandomhouse.com/cover/" + isbn + "?alt=none"
                    ? Artwork(200, 300) : new(HttpStatusCode.NotFound);
            using var retry = await member.PostAsync(endpoint + isbn, null);
            retry.EnsureSuccessStatusCode();
            var fallback = await retry.Content.ReadFromJsonAsync<JsonElement>();
            Check(fallback.GetProperty("width").GetInt32() == 200, "An unusable provider response replaced the publisher cover.");
            Check(fixture.Requests.Any(uri => uri.AbsoluteUri == image), "The first provider was never consulted.");
            Check(fixture.Requests.All(uri => uri.Host != "example.org"), "An unrelated redirect was followed.");
        }

        fixture.Respond = _ => new(HttpStatusCode.NotFound);
        await ExpectError(HttpStatusCode.NotFound);
        fixture.Respond = uri => new(uri.AbsoluteUri == image ? HttpStatusCode.TooManyRequests : HttpStatusCode.NotFound);
        await ExpectError(HttpStatusCode.ServiceUnavailable);
        fixture.Respond = _ => new(HttpStatusCode.NotFound);
    }

    public static async Task Choices(HttpClient guest, HttpClient member, HttpClient other, IsbnCoverFixture fixture)
    {
        const string isbn = "9780671002381";
        const string endpoint = "/api/covers/isbn/0-671-00238-4/choices";
        const string direct = "https://covers.openlibrary.org/b/isbn/" + isbn + "-L.jpg?default=false";
        const string publisher = "https://images.penguinrandomhouse.com/cover/" + isbn + "?alt=none";
        const string highRes = "https://images.penguinrandomhouse.com/cover/m/" + isbn + "?alt=none";
        const string bookPage = "https://www.simonandschuster.com/books/" + isbn;
        const string pageHint = "https://www.simonandschuster.com/books/Fixture-Book/Writer/Imprint/" + isbn;
        const string publisherAsset = "https://d28hgpri8am2if.cloudfront.net/book_images/onix/cvr" + isbn + "/fixture-book-" + isbn + "_hr.jpg";
        var hints = "?title=Alternate%20title&page=" + Uri.EscapeDataString(pageHint);
        const string metadata = "https://openlibrary.org/isbn/" + isbn + ".json";
        const string edition = "https://openlibrary.org/books/OL12345M.json";
        const string byId = "https://covers.openlibrary.org/b/id/";
        const string large = "-L.jpg?default=false";
        static HttpResponseMessage Json(string json) => new(HttpStatusCode.OK) { Content = new StringContent(json) };
        async Task<JsonElement> Lookup(string query = "")
        {
            using var result = await member.PostAsync(endpoint + query, null);
            result.EnsureSuccessStatusCode();
            return await result.Content.ReadFromJsonAsync<JsonElement>();
        }

        fixture.Requests.Clear();
        using var denied = await guest.PostAsync(endpoint, null);
        using var invalid = await member.PostAsync("/api/covers/isbn/123/choices", null);
        using var invalidTitle = await member.PostAsync(endpoint + "?title=" + new string('a', 501), null);
        Check(invalidTitle.StatusCode == HttpStatusCode.BadRequest &&
            (await invalidTitle.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("field").GetString() == "title",
            "An overlength cover search title did not return a field error.");
        Check(denied.StatusCode == HttpStatusCode.Unauthorized && invalid.StatusCode == HttpStatusCode.BadRequest &&
            (await invalid.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("field").GetString() == "isbn" && fixture.Requests.Count == 0,
            "Invalid or unauthenticated choices requests contacted providers.");

        fixture.Respond = uri => uri.AbsoluteUri switch
        {
            direct or byId + "5" + large => Artwork(120, 180),
            publisherAsset => Artwork(1200, 2400),
            highRes => Artwork(1100, 2200),
            metadata => Redirect(edition),
            edition => Json("""{"isbn_10":["0-671-00238-4"],"isbn_13":["9780671002381"],"covers":[5,6,6,-1,0,"https://example.org/cover",7]}"""),
            byId + "6" + large => Artwork(230, 300),
            byId + "7" + large => new(HttpStatusCode.ServiceUnavailable),
            _ => throw new InvalidOperationException($"Unexpected cover request to {uri}")
        };
        var result = await Lookup(hints);
        var covers = result.GetProperty("covers").EnumerateArray().ToArray();
        Check(result.GetProperty("incomplete").GetBoolean() && covers.Length == 4 &&
            covers.Select(c => c.GetProperty("width").GetInt32()).SequenceEqual([1200, 1100, 120, 230]) &&
            covers.Select(c => c.GetProperty("source").GetString()).SequenceEqual(["Simon & Schuster", "Penguin Random House", "Open Library", "Open Library"]) &&
            covers.All(c => c.GetProperty("bytes").GetInt32() > 0) && fixture.Requests.Count == 8 && !fixture.Requests.Contains(new Uri(publisher)),
            "The chooser lost distinct covers, returned duplicates or failed to flag a partial outage.");
        var ids = covers.Select(c => c.GetProperty("id").GetString()!).ToArray();
        Check(ids.Distinct().Count() == 4, "The picker repeated a stored cover.");
        var editUrl = "/api/covers?editOf=" + ids[0];
        using var rotated = Artwork(2400, 1200);
        using var deniedEdit = await other.PostAsync(editUrl, rotated.Content);
        Check(deniedEdit.StatusCode == HttpStatusCode.NotFound, "A private candidate was available for another member to edit.");
        using var edit = await member.PostAsync(editUrl, rotated.Content);
        edit.EnsureSuccessStatusCode();
        var edited = await edit.Content.ReadFromJsonAsync<JsonElement>();
        Check(edited.GetProperty("width").GetInt32() == 2400 && edited.GetProperty("height").GetInt32() == 1200
            && edited.GetProperty("id").GetString() != ids[0], "Editing a publisher cover lost resolution or replaced the original.");
        using var privateEdit = await CoverChecks.Image(guest, edited.GetProperty("id").GetString()!);
        Check(privateEdit.StatusCode == HttpStatusCode.NotFound, "Edited artwork was public before submission.");
        foreach (var id in ids)
        {
            using var preview = await CoverChecks.Image(member, id);
            using var hidden = await CoverChecks.Image(guest, id);
            using var privateToMember = await CoverChecks.Image(other, id);
            Check(preview.IsSuccessStatusCode && hidden.StatusCode == HttpStatusCode.NotFound && privateToMember.StatusCode == HttpStatusCode.NotFound,
                "A candidate had the wrong visibility.");
        }
        var retry = await Lookup(hints);
        Check(retry.GetProperty("covers").EnumerateArray().Select(c => c.GetProperty("id").GetString()).SequenceEqual(ids),
            "Repeating a lookup generated new asset IDs.");

        fixture.Requests.Clear();
        fixture.Respond = uri => uri.AbsoluteUri switch
        {
            highRes => new(HttpStatusCode.ServiceUnavailable),
            publisher or direct => Artwork(180, 270),
            bookPage or metadata => new(HttpStatusCode.NotFound),
            _ => throw new InvalidOperationException($"Unexpected fallback cover request to {uri}")
        };
        var fallback = await Lookup();
        Check(fallback.GetProperty("incomplete").GetBoolean() && fallback.GetProperty("covers").GetArrayLength() == 1 &&
            fallback.GetProperty("covers")[0].GetProperty("source").GetString() == "Penguin Random House" &&
            fixture.Requests.Count(uri => uri.AbsoluteUri == publisher) == 1,
            "A failing high-resolution source duplicated or dropped the standard publisher fallback.");

        foreach (var isbnFields in new[] { "\"isbn_13\":[\"9781439123386\"]", "\"isbn_13\":[\"9780671002381\",\"9781439123386\"]", "\"title\":\"Similar book\"" })
        {
            fixture.Respond = uri => uri.AbsoluteUri switch
            {
                direct => Artwork(120, 180),
                metadata => Json("{" + isbnFields + ",\"covers\":[99]}"),
                publisher or highRes or bookPage => new(HttpStatusCode.NotFound),
                _ => throw new InvalidOperationException("Artwork from another or unverified edition was fetched.")
            };
            var exact = await Lookup();
            Check(!exact.GetProperty("incomplete").GetBoolean() && exact.GetProperty("covers").GetArrayLength() == 1,
                "An unrelated edition record was accepted or treated as a network outage.");
        }

        fixture.Requests.Clear();
        fixture.Respond = uri => uri.AbsoluteUri switch
        {
            metadata => Json("""{"isbn_13":["9780671002381"],"covers":[1,2,3,4,5,6,7,8,9,10]}"""),
            direct or publisher or highRes or bookPage => new(HttpStatusCode.NotFound),
            _ => Artwork(100 + fixture.Requests.Count, 180)
        };
        var limited = await Lookup();
        Check(limited.GetProperty("covers").GetArrayLength() == 6 && fixture.Requests.Count(u => u.AbsoluteUri.StartsWith(byId)) == 6,
            "The picker did not stop after six distinct images.");

        fixture.Respond = _ => new(HttpStatusCode.NotFound);
        using var missing = await member.PostAsync(endpoint, null);
        Check(missing.StatusCode == HttpStatusCode.NotFound, "Definitive cover misses should return 404.");
        foreach (var redirect in new[] { "https://example.org/books/OL12345M.json", "https://openlibrary.org/works/OL12345W.json" })
        {
            fixture.Respond = uri => uri.AbsoluteUri switch
            {
                metadata => Redirect(redirect),
                direct or publisher or highRes or bookPage => new(HttpStatusCode.NotFound),
                _ => throw new InvalidOperationException("The lookup followed an untrusted metadata redirect.")
            };
            using var unavailable = await member.PostAsync(endpoint, null);
            Check(unavailable.StatusCode == HttpStatusCode.ServiceUnavailable, "An unavailable provider was reported as no artwork.");
        }
        fixture.Respond = _ => new(HttpStatusCode.NotFound);
    }

    public static async Task Combined(HttpClient guest, HttpClient member, IsbnCoverFixture fixture)
    {
        const string endpoint = "/api/covers/choices";
        const string isbn = "9781439123386";
        var query = new { isbn, title = "Full Circle", authors = "Kirsten Beyer" };
        static HttpResponseMessage Json(string json) => new(HttpStatusCode.OK) { Content = new StringContent(json) };
        async Task<JsonElement> Lookup(object input)
        {
            using var response = await member.PostAsJsonAsync(endpoint, input);
            response.EnsureSuccessStatusCode();
            return await response.Content.ReadFromJsonAsync<JsonElement>();
        }

        fixture.Requests.Clear();
        using var denied = await guest.PostAsJsonAsync(endpoint, query);
        Check(denied.StatusCode == HttpStatusCode.Unauthorized, "Anonymous cover search was accepted.");
        foreach (var (input, field) in new (object, string)[] { (new { authors = "Author only" }, "title"),
            (new { isbn = "11111", title = "Full Circle" }, "isbn"), (new { title = new string('A', 501) }, "title"),
            (new { title = "T", authors = new string('A', 1001) }, "authors"), (new { isbn, page = new string('x', 2001) }, "officialSourceUrl") })
        {
            using var response = await member.PostAsJsonAsync(endpoint, input);
            Check(response.StatusCode == HttpStatusCode.BadRequest && (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("field").GetString() == field,
                $"Cover search did not validate {field}.");
        }
        Check(fixture.Requests.IsEmpty, "Invalid searches contacted external providers.");

        const string titleOnly = """{"docs":[{"title":"Full Circle","author_name":["Kirsten Beyer"],"cover_i":20},{"title":"Full Circle","author_name":["Other Writer"],"cover_i":30},{"title":"Full Moon","cover_i":93}]}""";
        const string withAuthor = """{"docs":[{"title":"Full Circle"},{"title":"Star Trek Voyager - Full Circle","author_name":["Kirsten Beyer"],"cover_i":20,"first_publish_year":2009},{"title":"Full Circle","author_name":["Kirsten Beyer"],"cover_i":11},{"title":"Full Circle","author_name":["Different Writer"],"cover_i":91},{"title":"Unrelated","author_name":["Kirsten Beyer"],"cover_i":92}]}""";
        var broadStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.BeforeResponse = (uri, ct) =>
        {
            if (uri.AbsolutePath != "/search.json") return Task.CompletedTask;
            if (uri.Query.Contains("&author=")) return broadStarted.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
            broadStarted.TrySetResult();
            return Task.CompletedTask;
        };
        fixture.Respond = uri =>
        {
            if (uri.AbsolutePath == "/search.json")
            {
                var parameters = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(uri.Query);
                Check(parameters["title"] == "Full Circle" && parameters["limit"] == "8", "Work search lost its title or result limit.");
                Check(!parameters.ContainsKey("author") || parameters["author"] == "Kirsten Beyer", "Title and author query lost the requested credit.");
                return Json(parameters.ContainsKey("author") ? withAuthor : titleOnly);
            }
            if (uri.Host == "d28hgpri8am2if.cloudfront.net") return Artwork(600, 900);
            if (uri.AbsolutePath == "/isbn/" + isbn + ".json") return Json("""{"isbn_13":["9781439123386"],"covers":[11,12,13,14,15,16,17]}""");
            if (uri.AbsolutePath == "/b/isbn/" + isbn + "-L.jpg") return Redirect("https://covers.openlibrary.org/b/id/11-L.jpg");
            if (uri.AbsolutePath.StartsWith("/b/id/"))
            {
                var id = int.Parse(uri.Segments[^1].Split('-')[0]);
                Check(id < 90, "Downloaded artwork for a mismatched title or author.");
                return Artwork(90 + id, 180);
            }
            return new(HttpStatusCode.NotFound);
        };
        JsonElement result;
        try { result = await Lookup(query); }
        finally { fixture.BeforeResponse = null; }
        var covers = result.GetProperty("covers").EnumerateArray().ToArray();
        Check(!result.GetProperty("incomplete").GetBoolean() && covers.Length == 6 &&
            covers.Select(c => c.GetProperty("matchType").GetString()).SequenceEqual(["isbn","isbn","isbn","isbn","titleAuthor","title"]) &&
            covers[4].GetProperty("title").GetString() == "Star Trek Voyager - Full Circle" && covers[4].GetProperty("authors").GetString() == "Kirsten Beyer" &&
            covers[4].GetProperty("year").GetInt32() == 2009 && covers[5].GetProperty("authors").GetString() == "Other Writer",
            "Combined search lost exact priority, plausible alternatives, or work-level attribution.");
        Check(fixture.Requests.Count(u => u.AbsolutePath == "/b/id/11-L.jpg") == 1 && fixture.Requests.Count(u => u.AbsolutePath == "/b/id/20-L.jpg") == 1 &&
            fixture.Requests.Count(u => u.AbsolutePath == "/search.json") == 2, "Duplicate edition or search cover IDs caused redundant outbound requests.");

        fixture.Requests.Clear();
        var titleOnlyResult = await Lookup(new { title = "Full Circle" });
        Check(titleOnlyResult.GetProperty("covers").GetArrayLength() == 2 &&
            titleOnlyResult.GetProperty("covers").EnumerateArray().All(c => c.GetProperty("matchType").GetString() == "title") &&
            fixture.Requests.All(u => u.AbsolutePath == "/search.json" || u.AbsolutePath.StartsWith("/b/id/")) &&
            fixture.Requests.Count(u => u.AbsolutePath == "/search.json") == 1, "A title-only query lost alternatives or contacted ISBN providers.");
        fixture.Requests.Clear();
        var exactOnly = await Lookup(new { isbn });
        Check(exactOnly.GetProperty("covers").EnumerateArray().All(c => c.GetProperty("matchType").GetString() == "isbn") &&
            !fixture.Requests.Any(u => u.AbsolutePath == "/search.json"), "An ISBN-only search ran a title query.");

        fixture.Respond = uri => uri.AbsolutePath == "/search.json"
            ? uri.Query.Contains("&author=") ? new(HttpStatusCode.ServiceUnavailable) : Json(titleOnly)
            : uri.AbsolutePath.StartsWith("/b/id/") ? Artwork(90, 180) : new(HttpStatusCode.NotFound);
        var partial = await Lookup(new { title = "Full Circle", authors = "Kirsten Beyer" });
        Check(partial.GetProperty("incomplete").GetBoolean() && partial.GetProperty("covers").GetArrayLength() == 1 &&
            partial.GetProperty("covers")[0].GetProperty("matchType").GetString() == "title",
            "An author-search outage lost valid title choices or identical pixels were repeated.");
        fixture.Respond = _ => new(HttpStatusCode.NotFound);
    }

    public static async Task Publisher(HttpClient member, IsbnCoverFixture fixture)
    {
        const string endpoint = "/api/covers/isbn/";
        const string fullCircle = "9781439123386";
        const string timelines = "9798217305872";
        const string image = "https://d28hgpri8am2if.cloudfront.net/book_images/onix/cvr9781439123386/full-circle-9781439123386_hr.jpg";
        fixture.Requests.Clear();
        using var invalid = await member.PostAsync(endpoint + fullCircle + "?source=unknown", null);
        Check(invalid.StatusCode == HttpStatusCode.BadRequest && fixture.Requests.Count == 0, "Unknown cover source reached a provider.");
        fixture.Respond = uri => uri.AbsoluteUri == image ? Artwork(640, 960) : new(HttpStatusCode.NotFound);
        async Task Verify(string isbn, string query, string source, int width, int height)
        {
            using var found = await member.PostAsync(endpoint + isbn + "?source=publisher" + query, null);
            found.EnsureSuccessStatusCode();
            var asset = await found.Content.ReadFromJsonAsync<JsonElement>();
            Check(asset.GetProperty("source").GetString() == source && asset.GetProperty("width").GetInt32() == width
                && asset.GetProperty("height").GetInt32() == height, "The official publisher artwork or its attribution did not match.");
            using var preview = await CoverChecks.Image(member, asset.GetProperty("id").GetString()!);
            preview.EnsureSuccessStatusCode();
        }
        await Verify(fullCircle, "&title=Full%20Circle", "Simon & Schuster", 640, 960);

        fixture.Respond = OfficialEbook;
        await Verify(EbookIsbn, "", "Simon & Schuster", 600, 900);
        Check(!fixture.Requests.Any(uri => uri.Host == "d28hgpri8am2if.cloudfront.net" && uri.AbsoluteUri != image && uri.AbsoluteUri != EbookImage),
            "Publisher lookup fetched a thumbnail or another edition’s artwork.");

        const string shortTitle = "&title=A%20Time%20to%20Heal&page=";
        fixture.Respond = uri => uri.AbsoluteUri == EbookImage ? Artwork(1500, 3000) : new(HttpStatusCode.NotFound);
        await Verify(EbookIsbn, shortTitle + Uri.EscapeDataString(EbookProduct), "Simon & Schuster", 1280, 2560);
        foreach (var page in new[] { EbookProduct.Replace(EbookIsbn, "9781476777221"), EbookProduct.Replace("www.simonandschuster.com", "example.org") })
        {
            using var wrongHint = await member.PostAsync(endpoint + EbookIsbn + "?source=publisher" + shortTitle + Uri.EscapeDataString(page), null);
            Check(wrongHint.StatusCode == HttpStatusCode.NotFound, "A different edition or publisher supplied the cover filename.");
        }
        Check(fixture.Requests.All(uri => uri.Host != "example.org"), "Cover search followed an unrelated page.");

        fixture.Respond = uri => uri.AbsoluteUri == "https://images.penguinrandomhouse.com/cover/m/" + timelines + "?alt=none"
            ? Artwork(1009, 1201) : new(HttpStatusCode.NotFound);
        await Verify(timelines, "", "Penguin Random House", 1009, 1201);
        fixture.Respond = _ => new(HttpStatusCode.NotFound);
        using var missing = await member.PostAsync(endpoint + timelines + "?source=publisher", null);
        Check(missing.StatusCode == HttpStatusCode.NotFound, "Publisher misses should report missing artwork.");
        fixture.Respond = uri => new(uri.Host == "www.simonandschuster.com" ? HttpStatusCode.TooManyRequests : HttpStatusCode.NotFound);
        using var unavailable = await member.PostAsync(endpoint + timelines + "?source=publisher", null);
        Check(unavailable.StatusCode == HttpStatusCode.ServiceUnavailable, "A publisher outage was reported as missing artwork.");
        Check(fixture.Requests.All(uri => uri.Host != "covers.openlibrary.org"), "Publisher-only lookup contacted Open Library.");
        fixture.Respond = _ => new(HttpStatusCode.NotFound);
    }

    private const string EbookIsbn = "9780743499927";
    private const string EbookProduct = "https://www.simonandschuster.com/books/A-Star-Trek-The-Next-Generation-Time-8-A-Time-to-Heal/David-Mack/Star-Trek-The-Next-Generation/" + EbookIsbn;
    private const string EbookImage = "https://d28hgpri8am2if.cloudfront.net/book_images/onix/cvr9780743499927/a-star-trek-the-next-generation-time-8-a-time-to-heal-9780743499927_hr.jpg";

    // The publisher's actual cover filename uses a longer title than the library catalog.
    internal static HttpResponseMessage OfficialEbook(Uri uri) => uri.AbsoluteUri switch
    {
        "https://www.simonandschuster.com/books/" + EbookIsbn => Redirect(EbookProduct),
        EbookProduct => new(HttpStatusCode.OK) { Content = new StringContent($"""
            <h3>High Resolution Images</h3>
            <a href="https://d28hgpri8am2if.cloudfront.net/book_images/onix/cvr9781476777221/a-star-trek-the-next-generation-time-8-a-time-to-heal-9781476777221_hr.jpg">Book Cover Image (jpg): A Time to Heal</a>
            <img src="https://d28hgpri8am2if.cloudfront.net/book_images/onix/cvr9780743499927/a-time-to-heal-9780743499927.jpg">
            <a href="{EbookImage}">Book Cover Image (jpg): A Time to Heal</a> eBook {EbookIsbn}
            """, System.Text.Encoding.UTF8, "text/html") },
        var search when uri.Host == "openlibrary.org" && uri.AbsolutePath == "/search.json" &&
            Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(uri.Query)["title"].ToString().Equals("A Time to Heal", StringComparison.OrdinalIgnoreCase)
            => new(HttpStatusCode.OK) { Content = new StringContent("""{"docs":[{"title":"A Time to Heal","author_name":["David Mack"],"cover_i":7254,"first_publish_year":2004}]}""") },
        "https://covers.openlibrary.org/b/id/7254-L.jpg?default=false" => Artwork(600, 900),
        EbookImage => Artwork(600, 900),
        _ => new(HttpStatusCode.NotFound)
    };

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static HttpResponseMessage Redirect(string location) =>
        new(HttpStatusCode.Redirect) { Headers = { Location = new Uri(location) } };

    private static HttpResponseMessage Artwork(int width, int height)
    {
        using var bitmap = new SKBitmap(width, height);
        using (var canvas = new SKCanvas(bitmap)) canvas.Clear(SKColors.Indigo);
        using var encoded = bitmap.Encode(SKEncodedImageFormat.Png, 95);
        var image = new ByteArrayContent(encoded.ToArray());
        image.Headers.ContentType = new("image/png");
        return new(HttpStatusCode.OK) { Content = image };
    }
}

internal sealed class IsbnCoverFixture : HttpMessageHandler
{
    internal ConcurrentQueue<Uri> Requests { get; } = new();
    internal Func<Uri, HttpResponseMessage> Respond { get; set; } = _ => new(HttpStatusCode.NotFound);

    internal Func<Uri, CancellationToken, Task>? BeforeResponse { get; set; }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var uri = request.RequestUri!;
        Requests.Enqueue(uri);
        if (BeforeResponse is { } wait) await wait(uri, ct);
        return Respond(uri);
    }
}
