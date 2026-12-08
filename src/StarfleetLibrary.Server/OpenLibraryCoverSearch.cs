using System.Net;
using System.Text.Json;
using StarfleetLibrary.Core;

namespace StarfleetLibrary.Server;

internal static partial class IsbnCoverLookup
{
    private static async Task<LibraryCover[]?> WorkCoversAsync(HttpClient client, string title, string? authors, CancellationToken ct)
    {
        var url = "https://openlibrary.org/search.json?title=" + Uri.EscapeDataString(title);
        if (authors != null) url += "&author=" + Uri.EscapeDataString(authors);
        using var request = new HttpRequestMessage(HttpMethod.Get, url + "&fields=title,author_name,cover_i,first_publish_year&limit=8");
        request.Headers.Accept.ParseAdd("application/json");
        using var response = await OpenLibraryMetadata.SendAsync(client, request, ct);
        if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone) return [];
        response.EnsureSuccessStatusCode();
        await response.Content.LoadIntoBufferAsync(256 * 1024, ct);
        using var json = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(ct));
        if (json.RootElement.ValueKind != JsonValueKind.Object || !json.RootElement.TryGetProperty("docs", out var docs) || docs.ValueKind != JsonValueKind.Array)
            throw new JsonException("Invalid Open Library search result.");
        var titleKey = CatalogSearch.SearchKey(CoverGroups.TitleKey(title));
        var authorKeys = (authors ?? "").Split([",", ";", " and ", " & "], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(CatalogSearch.SearchKey).Where(key => key.Length > 0).ToHashSet();
        var matches = new List<LibraryCover>();
        foreach (var doc in docs.EnumerateArray().Take(8))
        {
            if (doc.ValueKind != JsonValueKind.Object || !doc.TryGetProperty("cover_i", out var cover) || cover.ValueKind != JsonValueKind.Number ||
                !cover.TryGetInt64(out var id) || id <= 0 || !doc.TryGetProperty("title", out var name) || name.ValueKind != JsonValueKind.String) continue;
            var found = name.GetString()!.Trim();
            if (found.Length == 0 || found.Length > 500 || CatalogSearch.SearchKey(CoverGroups.TitleKey(found)) != titleKey) continue;
            var names = doc.TryGetProperty("author_name", out var credits) && credits.ValueKind == JsonValueKind.Array
                ? credits.EnumerateArray().Where(n => n.ValueKind == JsonValueKind.String).Select(n => n.GetString()!.Trim())
                    .Where(n => n.Length is > 0 and <= 200).Take(12).ToArray() : [];
            if (authors != null && !names.Any(n => authorKeys.Contains(CatalogSearch.SearchKey(n)))) continue;
            int? year = doc.TryGetProperty("first_publish_year", out var date) && date.ValueKind == JsonValueKind.Number &&
                date.TryGetInt32(out var number) && number is > 0 and < 10000 ? number : null;
            matches.Add(new(id, authors == null ? "title" : "titleAuthor", found, string.Join(", ", names), year));
        }
        return matches.ToArray();
    }
}
