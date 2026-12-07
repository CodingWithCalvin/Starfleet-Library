using System.Text.Json;
using System.Xml;
using StarfleetLibrary.Core;

namespace StarfleetLibrary.Server;

internal static class CatalogTitleLookup
{
    public static async Task<IResult> Search(string? title, string? author, IHttpClientFactory clients, CancellationToken ct)
    {
        var query = title?.Trim() ?? "";
        var writer = author?.Trim() ?? "";
        if (query.Length > 200 || writer.Length > 200)
            return Results.BadRequest(new { field = query.Length > 200 ? "title-query" : "author-query", error = "Keep the title and author search fields within 200 characters each." });
        var key = CatalogSearch.SearchKey(query);
        if (key.Length == 0) return Results.BadRequest(new { field = "title-query", error = "Enter a book title to search." });

        using var client = clients.CreateClient("titleLookup");
        var matches = new List<TitleLookupEdition>();
        var incomplete = false;
        try
        {
            var primary = await new CoverSearch(client).FindEditionsAsync(query, writer, ct, TimeSpan.FromSeconds(12));
            matches.AddRange(primary.Editions);
            incomplete = primary.Incomplete;
        }
        catch (Exception ex) when (ProviderUnavailable(ex) && !ct.IsCancellationRequested)
        {
            incomplete = true;
        }

        // A general title search also returns loosely related works. Try a second catalog when none
        // match the requested title, keeping the first provider's results if the second is unavailable.
        bool MatchesTitle(TitleLookupEdition edition)
        {
            if (CatalogSearch.SearchKey(edition.Title) == key) return true;
            var subtitle = edition.Title.IndexOf(':');
            return subtitle > 0 && CatalogSearch.SearchKey(edition.Title[..subtitle]) == key;
        }
        if (!matches.Any(MatchesTitle))
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(8));
            try
            {
                matches.AddRange(await K10PlusCatalog.FindByTitleAsync(client, query, writer, timeout.Token));
            }
            catch (Exception ex) when (ProviderUnavailable(ex) && !ct.IsCancellationRequested)
            {
                if (incomplete && matches.Count == 0)
                    throw new HttpRequestException("Title search providers are unavailable.", ex);
                incomplete = true;
            }
        }
        ct.ThrowIfCancellationRequested();

        const int limit = 40;
        var seenIsbns = new HashSet<string>();
        var ranked = matches.OrderByDescending(MatchesTitle).ThenByDescending(e => e.Isbn.Length > 0)
            .Where(e => e.Isbn.Length == 0 || seenIsbns.Add(e.Isbn)).Take(limit + 1).ToArray();
        var notice = incomplete ? "Some editions could not be loaded. Try again or refine your search." :
            ranked.Length > limit ? $"Showing the first {limit} editions. Refine the title or add an author for more specific matches." : null;
        return Results.Ok(new { editions = ranked.Take(limit).Select(e => e with {
            Publisher = PublisherNames.Standardize(e.Publisher), Authors = CatalogAuthors.Standardize(e.Authors) }), notice });
    }

    private static bool ProviderUnavailable(Exception ex) =>
        ex is HttpRequestException or IOException or InvalidDataException or JsonException or XmlException or OperationCanceledException or TimeoutException;
}
