using System.Text;
using Microsoft.EntityFrameworkCore;
using StarfleetLibrary.Core;
using StarfleetLibrary.Server.Data;

namespace StarfleetLibrary.Server;

internal static class CatalogSearch
{
    public static async Task<(int Total, IQueryable<Definition> Page)> PageAsync(
        LibraryDatabase db, IQueryable<Definition> definitions, string text, int? skip, CancellationToken ct)
    {
        const int pageSize = 100;
        var offset = Math.Max(0, skip ?? 0);
        var ordered = definitions.OrderBy(d => d.Title).ThenBy(d => d.Id);
        if (text.Length == 0)
            return (await definitions.CountAsync(ct), ordered.Skip(offset).Take(pageSize));

        var key = SearchKey(text);
        if (key.Length == 0)
            return (0, definitions.Where(d => false));

        var isbn = IsbnUtility.Canonical(key);
        var pageIds = new List<Guid>(pageSize);
        var total = 0;
        var creditedEditions = from credit in db.EditionAuthors
                               join author in db.Authors on credit.AuthorId equals author.Id
                               where author.SearchKey.Contains(key)
                               select credit.EditionId;
        // Stream the small search fields so both database providers use the same Unicode rules.
        // Only materialize edition metadata for matches on the requested page.
        var titles = ordered.Select(d => new { d.Id, d.Title, d.Isbn13, MatchesAuthor = creditedEditions.Contains(d.Id) }).AsAsyncEnumerable();
        await foreach (var row in titles.WithCancellation(ct))
        {
            if (!row.MatchesAuthor && !SearchKey(row.Title).Contains(key, StringComparison.Ordinal)
                && row.Isbn13?.Contains(key, StringComparison.Ordinal) != true
                && (isbn == null || row.Isbn13 != isbn))
                continue;

            if (total >= offset && pageIds.Count < pageSize)
                pageIds.Add(row.Id);
            total++;
        }
        return (total, ordered.Where(d => pageIds.Contains(d.Id)));
    }

    internal static string SearchKey(string text)
    {
        var folded = text.Normalize(NormalizationForm.FormKD).ToLowerInvariant();
        var key = new StringBuilder(folded.Length);
        foreach (var rune in folded.EnumerateRunes())
            if (Rune.IsLetter(rune) || Rune.IsNumber(rune))
                key.Append(rune);
        return key.ToString();
    }
}
