using System.Data;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using StarfleetLibrary.Core;
using StarfleetLibrary.Server.Data;

namespace StarfleetLibrary.Server;

public static partial class AuthorDirectory
{
    public sealed record Entry(Guid Id, string Name);
    public sealed record NewAuthor(string? Name);

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
    [GeneratedRegex(@"(?<![\p{L}\p{N}])(\p{L})\.")]
    private static partial Regex Initial();
    [GeneratedRegex(@"\b(and|with|by|editor|editors|various|uncredited|unknown|anonymous|et al)\b|[&/()\[\]]", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex UncertainCredit();

    // Keep accents, word boundaries and meaningful punctuation distinct. A.C. and A. C. share an identity.
    public static string NameKey(string name) => Whitespace().Replace(
        Initial().Replace(name.Normalize(NormalizationForm.FormC).Replace('’', '\''), "$1 "), " ").Trim().ToUpperInvariant();

    public static void Map(WebApplication app)
    {
        app.MapGet("/api/catalog/authors", async (string? q, LibraryDatabase db, CancellationToken ct) =>
        {
            if (q is { Length: > 200 }) throw new CatalogException("Search with up to 200 characters.", field: "authors");
            var rows = db.Authors.AsNoTracking();
            if (!string.IsNullOrWhiteSpace(q))
            {
                var search = CatalogSearch.SearchKey(q);
                rows = rows.Where(a => search != "" && a.SearchKey.Contains(search));
            }
            var authors = await rows.OrderBy(a => a.Name).ThenBy(a => a.Id).Select(a => new Entry(a.Id, a.Name)).ToArrayAsync(ct);
            return Results.Ok(new { authors });
        });
        app.MapPost("/api/catalog/authors", async (NewAuthor input, HttpContext http, LibraryDatabase db, CatalogService catalog, CancellationToken ct) =>
        {
            await catalog.MemberAsync(AccountAuthentication.UserId(http.User), ct);
            var raw = input.Name?.Trim() ?? "";
            if (raw.Length == 0 || raw.Length > 200 || raw.Any(char.IsControl) || raw.Contains(';') ||
                !raw.Any(char.IsLetter) || NameKey(raw).Length > 320 || CatalogSearch.SearchKey(raw).Length > 512 || ParseByline(raw).Length > 1)
                throw new CatalogException("Enter one author name of up to 200 characters.", field: "authors");
            var name = Whitespace().Replace(raw.Normalize(NormalizationForm.FormC), " ");
            var key = NameKey(name);
            var existing = await db.Authors.AsNoTracking().SingleOrDefaultAsync(a => a.NameKey == key, ct);
            if (existing is not null) return Results.Ok(new Entry(existing.Id, existing.Name));
            var author = new CatalogAuthor { Name = name, NameKey = key, SearchKey = CatalogSearch.SearchKey(name) };
            db.Authors.Add(author);
            try { await db.SaveChangesAsync(ct); }
            catch (DbUpdateException)
            {
                // A concurrent request for a spelling variant may have won the unique-key insert.
                db.Entry(author).State = EntityState.Detached;
                existing = await db.Authors.AsNoTracking().SingleOrDefaultAsync(a => a.NameKey == key, ct);
                if (existing is null) throw;
                return Results.Ok(new Entry(existing.Id, existing.Name));
            }
            return Results.Ok(new Entry(author.Id, author.Name));
        }).RequireAuthorization().RequireRateLimiting("write");
    }

    // Only split comma-separated credits when each name is recognizable. Inverted or collective bylines
    // keep the exact printed text until a member selects the authors on a reviewed correction.
    private static bool ClearNameInList(string name)
    {
        var words = NameKey(name).Split(' ');
        if (words.Length < 2 || words[^1].Length == 1) return false;
        // A leading surname particle or a trailing initial can indicate an inverted name.
        return words[0] is not ("DE" or "DEL" or "DEN" or "DER" or "DU" or "LA" or "LE" or "VAN" or "VON");
    }

    private static string[] ParseByline(string byline)
    {
        if (string.IsNullOrWhiteSpace(byline) || UncertainCredit().IsMatch(byline)) return [];
        var parts = byline.Split([',', ';'], StringSplitOptions.TrimEntries);
        var names = new List<string>();
        foreach (var part in parts)
        {
            var suffix = part.TrimEnd('.').ToUpperInvariant() is "JR" or "SR" or "II" or "III" or "IV";
            if (suffix && names.Count > 0) names[^1] += ", " + part;
            else if (part.Length == 0 || !part.Any(char.IsLetter) || part.Any(char.IsControl)) return [];
            else names.Add(part);
        }
        if (names.Count > 100 || names.Any(n => n.Length > 200 || NameKey(n).Length > 320 || CatalogSearch.SearchKey(n).Length > 512) ||
            (names.Count > 1 && names.Any(n => !ClearNameInList(n))) ||
            names.Select(NameKey).Distinct(StringComparer.Ordinal).Count() != names.Count) return [];
        return names.ToArray();
    }

    public static async Task<EditionMetadata> ResolveAsync(LibraryDatabase db, EditionMetadata input, EditionMetadata? previous,
        CancellationToken ct, bool historical = false)
    {
        var byline = CatalogAuthors.Standardize(input.Authors);
        var samePrintedCredit = previous is not null && byline == CatalogAuthors.Standardize(previous.Authors);
        var ids = input.AuthorIds;
        if (ids is null && samePrintedCredit && previous!.AuthorIds is not null)
            return input with { AuthorIds = previous.AuthorIds, Authors = byline };

        if (ids is { Length: > 0 })
        {
            var authors = await db.Authors.AsNoTracking().Where(a => ids.Contains(a.Id)).ToDictionaryAsync(a => a.Id, ct);
            if (authors.Count != ids.Length)
                throw new CatalogException("Select each author once from the directory.", field: "authors");
            var selected = ids.Select(id => authors[id]).ToArray();
            var unchanged = previous?.AuthorIds?.SequenceEqual(ids) == true ||
                previous is not null && ParseByline(previous.Authors).Select(NameKey).SequenceEqual(selected.Select(a => a.NameKey));
            var printed = unchanged ? CatalogAuthors.Standardize(previous!.Authors) : string.Join(", ", selected.Select(a => a.Name));
            if (printed.Length > 1000) throw new CatalogException("Keep the combined author credit within 1,000 characters.", field: "authors");
            return input with { AuthorIds = ids, Authors = printed };
        }

        if (byline.Length == 0) return input with { AuthorIds = [], Authors = "" };
        if (ids is null)
        {
            var keys = ParseByline(input.Authors).Select(NameKey).ToArray();
            var fullKey = NameKey(byline);
            var candidates = keys.Append(fullKey).Distinct().ToArray();
            var known = await db.Authors.AsNoTracking().Where(a => candidates.Contains(a.NameKey)).ToDictionaryAsync(a => a.NameKey, ct);
            if (known.TryGetValue(fullKey, out var exact))
                return input with { AuthorIds = [exact.Id], Authors = byline };
            if (keys.Length > 0 && keys.All(known.ContainsKey))
                return input with { AuthorIds = keys.Select(k => known[k].Id).ToArray(), Authors = byline };
        }
        if (historical || samePrintedCredit && previous!.AuthorIds is null or { Length: 0 })
            return input with { AuthorIds = [], Authors = byline };
        throw new CatalogException("Select the credited authors from the directory. Add a missing author first.", field: "authors");
    }

    public static async Task PublishCreditsAsync(LibraryDatabase db, Guid editionId, Guid[] ids, CancellationToken ct)
    {
        var current = await db.EditionAuthors.Where(c => c.EditionId == editionId).ToListAsync(ct);
        SetCredits(db, editionId, current, ids);
    }

    private static void SetCredits(LibraryDatabase db, Guid editionId, IEnumerable<EditionAuthor> current, Guid[] ids)
    {
        var credits = current.ToDictionary(c => c.AuthorId);
        for (var pos = 0; pos < ids.Length; pos++)
        {
            if (credits.Remove(ids[pos], out var credit)) credit.Position = pos;
            else db.EditionAuthors.Add(new EditionAuthor { EditionId = editionId, AuthorId = ids[pos], Position = pos });
        }
        db.EditionAuthors.RemoveRange(credits.Values);
    }

    // The app's managed identity can read and update catalog data. The migration identity only creates the tables.
    public static async Task BackfillAsync(LibraryDatabase db, CancellationToken ct = default)
    {
        var legacy = db.Database.IsSqlite()
            ? db.Definitions.FromSqlRaw("SELECT * FROM Definitions WHERE ApprovedMetadata IS NOT NULL AND COALESCE(json_type(ApprovedMetadata, '$.authorIds'), 'null') != 'array'")
            : db.Definitions.FromSqlRaw("SELECT * FROM dbo.Definitions WHERE ApprovedMetadata IS NOT NULL AND JSON_QUERY(ApprovedMetadata, '$.authorIds') IS NULL");
        if (!await legacy.AnyAsync(ct)) return;
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (db.Database.IsSqlServer())
            await db.Database.ExecuteSqlRawAsync("""
                DECLARE @result int;
                EXEC @result = sp_getapplock @Resource = 'StarfleetLibrary.AuthorBackfill', @LockMode = 'Exclusive', @LockOwner = 'Transaction';
                IF @result < 0 THROW 50000, 'Could not acquire author backfill lock.', 1;
                """, ct);
        var editions = await legacy.OrderBy(d => d.Id).ToListAsync(ct);
        var known = await db.Authors.ToDictionaryAsync(a => a.NameKey, ct);
        var existing = (await db.EditionAuthors.Where(c => legacy.Any(d => d.Id == c.EditionId)).ToListAsync(ct)).ToLookup(c => c.EditionId);
        foreach (var edition in editions)
        {
            var data = JsonNode.Parse(edition.ApprovedMetadata!)!.AsObject();
            var names = ParseByline(data["authors"]?.GetValue<string>() ?? "");
            var ids = new List<Guid>();
            foreach (var name in names)
            {
                var key = NameKey(name);
                if (!known.TryGetValue(key, out var author))
                {
                    author = new CatalogAuthor { Name = name, NameKey = key, SearchKey = CatalogSearch.SearchKey(name) };
                    db.Authors.Add(author);
                    known.Add(key, author);
                }
                ids.Add(author.Id);
            }
            SetCredits(db, edition.Id, existing[edition.Id], ids.ToArray());
            data["authorIds"] = JsonSerializer.SerializeToNode(ids);
            edition.ApprovedMetadata = data.ToJsonString();
        }
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }
}
