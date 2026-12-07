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
        static void Check(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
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
            file => Artwork(180, 250),
            _ => new(HttpStatusCode.NotFound)
        };
        using var found = await member.PostAsync(endpoint + "0-671-00238-4", null);
        found.EnsureSuccessStatusCode();
        var asset = await found.Content.ReadFromJsonAsync<JsonElement>();
        Check(new[] {image, archive, file}.All(url => fixture.Requests.Contains(new Uri(url))), "ISBN lookup did not follow the artwork redirect chain.");
        Check(asset.GetProperty("width").GetInt32() == 180 && asset.GetProperty("height").GetInt32() == 250, "Unexpected stored cover dimensions.");
        var id = asset.GetProperty("id").GetString()!;
        using var preview = await CoverChecks.Image(member, id);
        preview.EnsureSuccessStatusCode();
        Check(preview.Content.Headers.ContentType?.MediaType == "image/jpeg", "The stored cover could not be previewed as a JPEG.");
        using var unpublished = await CoverChecks.Image(guest, id);
        Check(unpublished.StatusCode == HttpStatusCode.NotFound, "A searched cover was public before approval.");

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
