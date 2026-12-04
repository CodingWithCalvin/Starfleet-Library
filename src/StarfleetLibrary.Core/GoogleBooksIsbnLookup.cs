using System.Text.Json;

namespace StarfleetLibrary.Core;

internal static class GoogleBooksIsbnLookup
{
    internal static async Task<IsbnEditionMetadata?> FindAsync(HttpClient client, string canonical, string apiKey, CancellationToken ct)
    {
        const string fields = "totalItems,items(volumeInfo(title,authors,publisher,publishedDate,pageCount,industryIdentifiers,imageLinks))";
        using var request = new HttpRequestMessage(HttpMethod.Get,
            $"https://www.googleapis.com/books/v1/volumes?q=isbn%3A{canonical}&maxResults=5&fields={Uri.EscapeDataString(fields)}");
        request.Headers.Add("X-Goog-Api-Key", apiKey);
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();
        await response.Content.LoadIntoBufferAsync(256 * 1024, ct);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStreamAsync(ct));
        var root = json.RootElement;
        if (root.ValueKind != JsonValueKind.Object) throw new JsonException("Invalid Google Books search results.");
        if (!root.TryGetProperty("items", out var items))
        {
            if (root.TryGetProperty("totalItems", out var total) && total.ValueKind == JsonValueKind.Number &&
                total.TryGetInt32(out var count) && count == 0)
                return null;
            throw new JsonException("Missing Google Books search results.");
        }
        if (items.ValueKind != JsonValueKind.Array) throw new JsonException("Invalid Google Books search results.");
        foreach (var item in items.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object || !item.TryGetProperty("volumeInfo", out var info) ||
                info.ValueKind != JsonValueKind.Object || !HasEditionIsbn(info, canonical)) continue;
            var title = Text(info, "title");
            if (title.Length == 0) continue;
            var authors = info.TryGetProperty("authors", out var names) && names.ValueKind == JsonValueKind.Array
                ? string.Join(", ", names.EnumerateArray().Where(name => name.ValueKind == JsonValueKind.String)
                    .Select(name => name.GetString()!.Trim()).Where(name => name.Length > 0)) : "";
            var date = Text(info, "publishedDate");
            var year = date.Length >= 4 && date[..4].All(char.IsAsciiDigit) ? date[..4] : "";
            var pages = info.TryGetProperty("pageCount", out var pageCount) && pageCount.ValueKind == JsonValueKind.Number &&
                pageCount.TryGetInt32(out var number) && number > 0 ? number : 0;
            // Preview availability and printType don't identify the binding of this ISBN.
            return new(title, authors, Text(info, "publisher"), year, pages, null, null, CoverUrl(info));
        }
        return null;
    }

    private static bool HasEditionIsbn(JsonElement info, string canonical)
    {
        if (!info.TryGetProperty("industryIdentifiers", out var ids) || ids.ValueKind != JsonValueKind.Array) return false;
        var found = false;
        foreach (var id in ids.EnumerateArray())
        {
            if (Text(id, "type") is not ("ISBN_10" or "ISBN_13")) continue;
            if (IsbnUtility.Canonical(Text(id, "identifier")) != canonical) return false;
            found = true;
        }
        return found;
    }

    private static string Text(JsonElement element, string property) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()!.Trim() : "";

    private static string? CoverUrl(JsonElement info)
    {
        if (!info.TryGetProperty("imageLinks", out var images)) return null;
        foreach (var size in new[] { "large", "medium", "thumbnail", "smallThumbnail" })
        {
            if (Uri.TryCreate(Text(images, size), UriKind.Absolute, out var uri) && uri.Host == "books.google.com" &&
                uri.Scheme is "https" or "http" && uri.IsDefaultPort && uri.UserInfo.Length == 0 && uri.AbsolutePath == "/books/content")
                return new UriBuilder(uri) { Scheme = "https", Port = -1 }.Uri.AbsoluteUri;
        }
        return null;
    }
}
