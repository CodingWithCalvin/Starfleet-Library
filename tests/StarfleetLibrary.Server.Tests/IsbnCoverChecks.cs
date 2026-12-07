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
    internal List<Uri> Requests { get; } = [];
    internal Func<Uri, HttpResponseMessage> Respond { get; set; } = _ => new(HttpStatusCode.NotFound);

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var uri = request.RequestUri!;
        Requests.Add(uri);
        return Task.FromResult(Respond(uri));
    }
}
