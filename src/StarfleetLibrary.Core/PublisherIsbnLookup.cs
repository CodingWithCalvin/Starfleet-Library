using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace StarfleetLibrary.Core;

internal sealed record IsbnEditionMetadata(string Title, string Authors, string Publisher, string PublicationYear,
    int PageCount, BookFormat? Format, string? SourceUrl, string? CoverUrl);

internal static partial class PublisherIsbnLookup
{
    private const int MaxRedirects = 4;
    private const int MaxPageBytes = 2 * 1024 * 1024;

    internal static async Task<IsbnEditionMetadata?> FindAsync(HttpClient client, string canonical, CancellationToken ct)
    {
        if (IsbnUtility.Canonical(canonical) is not { } isbn) return null;
        var url = new Uri($"https://www.penguinrandomhouse.com/books/isbn/{isbn}/");
        for (var redirects = 0; redirects <= MaxRedirects; redirects++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Accept.ParseAdd("text/html");
            request.Headers.UserAgent.ParseAdd("StarfleetLibrary/1.0");
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            var page = response.RequestMessage?.RequestUri ?? url;
            if (!IsPublisherPage(page)) throw new HttpRequestException("Unexpected publisher page address.");
            if (response.StatusCode is HttpStatusCode.MovedPermanently or HttpStatusCode.Redirect or HttpStatusCode.SeeOther
                or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect)
            {
                if (response.Headers.Location is not { } location || !Uri.TryCreate(page, location, out var next) || !IsPublisherPage(next))
                    throw new HttpRequestException("Unexpected publisher redirect.");
                url = next;
                continue;
            }
            if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone) return null;
            response.EnsureSuccessStatusCode();
            await response.Content.LoadIntoBufferAsync(MaxPageBytes, ct);
            var html = await response.Content.ReadAsStringAsync(ct);
            return ReadEdition(html, isbn, page, ct);
        }
        throw new HttpRequestException("Too many publisher redirects.");
    }

    private static bool IsPublisherPage(Uri url) => url.IsAbsoluteUri && url.Scheme == Uri.UriSchemeHttps && url.IsDefaultPort
        && url.UserInfo.Length == 0 && url.Host is "www.penguinrandomhouse.com" or "penguinrandomhouse.com";

    private static IsbnEditionMetadata? ReadEdition(string html, string isbn, Uri page, CancellationToken ct)
    {
        foreach (Match script in ScriptTag().Matches(html))
        {
            ct.ThrowIfCancellationRequested();
            if (!JsonLdType().IsMatch(script.Groups["attributes"].Value)) continue;
            try
            {
                using var doc = JsonDocument.Parse(script.Groups["json"].Value);
                foreach (var book in BookNodes(doc.RootElement))
                {
                    if (IsbnUtility.Canonical(Text(book, "isbn")) != isbn) continue;
                    var title = Text(book, "name");
                    if (title.Length == 0) continue;
                    // The page describes one ISBN, but its examples list all bindings, each with its own release date.
                    var edition = Items(Field(book, "workExample")).FirstOrDefault(item => IsbnUtility.Canonical(Text(item, "isbn")) == isbn);
                    var publisher = First(Text(book, "publisherImprint"), Names(Field(book, "publisher")), Names(Field(edition, "publisher")));
                    var date = First(Text(edition, "datePublished"), Text(book, "datePublished"));
                    var year = date.Length >= 4 && date.AsSpan(0, 4).ContainsAnyExceptInRange('0', '9') == false ? date[..4] : "";
                    var pages = First(Text(edition, "numberOfPages"), Text(book, "numberOfPages"));
                    var format = ReadFormat(Text(edition, "bookFormat")) ?? ReadFormat(Text(book, "bookFormat"));
                    var cover = Cover(Field(edition, "image")) ?? Cover(Field(book, "image"));
                    return new(title, Names(Field(book, "author")), publisher, year,
                        int.TryParse(pages, NumberStyles.None, CultureInfo.InvariantCulture, out var count) ? count : 0,
                        format, page.AbsoluteUri, cover);
                }
            }
            catch (JsonException) { /* A page may contain unrelated structured-data blocks. */ }
        }
        return null;
    }

    private static IEnumerable<JsonElement> BookNodes(JsonElement root)
    {
        foreach (var node in Items(root))
        {
            if (node.ValueKind != JsonValueKind.Object) continue;
            if (Items(Field(node, "@type")).Any(type => type.ValueKind == JsonValueKind.String && type.GetString() == "Book"))
                yield return node;
            foreach (var item in BookNodes(Field(node, "mainEntity"))) yield return item;
            foreach (var item in BookNodes(Field(node, "@graph"))) yield return item;
        }
    }

    private static IEnumerable<JsonElement> Items(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Array)
            foreach (var item in value.EnumerateArray()) yield return item;
        else if (value.ValueKind is not (JsonValueKind.Undefined or JsonValueKind.Null))
            yield return value;
    }

    private static JsonElement Field(JsonElement item, string name) =>
        item.ValueKind == JsonValueKind.Object && item.TryGetProperty(name, out var value) ? value : default;

    private static string Text(JsonElement item, string name) => Field(item, name) switch
    {
        { ValueKind: JsonValueKind.String } value => WebUtility.HtmlDecode(value.GetString()!).Trim(),
        { ValueKind: JsonValueKind.Number } value => value.GetRawText(),
        _ => ""
    };

    private static string Names(JsonElement value) => string.Join(", ", Items(value).Select(item =>
        item.ValueKind == JsonValueKind.String ? WebUtility.HtmlDecode(item.GetString()!).Trim() : Text(item, "name"))
        .Where(name => name.Length > 0));

    private static string First(params string[] values) => values.FirstOrDefault(value => value.Length > 0) ?? "";

    private static BookFormat? ReadFormat(string value) => value[(value.LastIndexOf('/') + 1)..].ToLowerInvariant() switch
    {
        "hardcover" => BookFormat.Hardcover,
        "paperback" or "mass market paperback" or "trade paperback" => BookFormat.Paperback,
        "ebook" => BookFormat.Ebook,
        "audiobook" or "audiobookformat" => BookFormat.Audiobook,
        _ => null
    };

    private static string? Cover(JsonElement image)
    {
        foreach (var item in Items(image))
        {
            var value = item.ValueKind == JsonValueKind.String ? item.GetString() : First(Text(item, "url"), Text(item, "contentUrl"));
            if (Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps && uri.IsDefaultPort
                && uri.UserInfo.Length == 0 && uri.Host == "images.penguinrandomhouse.com") return uri.AbsoluteUri;
        }
        return null;
    }

    [GeneratedRegex(@"<script\b(?<attributes>[^>]*)>(?<json>.*?)</script\s*>", RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex ScriptTag();

    [GeneratedRegex("""\stype\s*=\s*(?:"application/ld\+json"|'application/ld\+json'|application/ld\+json(?:\s|$))""", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex JsonLdType();
}
