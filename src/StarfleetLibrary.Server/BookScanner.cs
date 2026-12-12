using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using StarfleetLibrary.Core;
using StarfleetLibrary.Server.Data;

namespace StarfleetLibrary.Server;

internal static class BookScanner
{
    private sealed record ShelfEdition(CatalogEdition Edition, int Owned, int Wishlist);
    private sealed class IdentifierRow
    {
        public Guid Id { get; set; }
        public string? Identifier { get; set; }
    }

    public static async Task<IResult> Lookup(string? code, string? format, string? supplement, ClaimsPrincipal user, LibraryDatabase db, CancellationToken ct)
    {
        if (code is null || code.Length > 64 || format is not (null or "ean_13" or "ean_8" or "upc_a" or "upc_e"))
            return Results.BadRequest(new { error = "Enter an ISBN or a retail barcode." });
        if (supplement is not null && (supplement.Length is not (2 or 5) || !supplement.All(char.IsAsciiDigit)))
            return Results.BadRequest(new { error = "The barcode supplement must contain two or five digits." });
        var digits = IsbnUtility.Normalize(code);
        var isbn = IsbnUtility.Canonical(digits);
        var approved = Approved(db);
        Definition[] exact;
        if (isbn != null)
            exact = await approved.Where(d => d.Isbn13 == isbn).ToArrayAsync(ct);
        else
        {
            var retailKeys = RetailKeys(digits, format);
            if (retailKeys.Length == 0)
                return Results.BadRequest(new { error = "Check the digits and try the ISBN or retail barcode again." });
            var ids = await RetailCandidates(db, retailKeys, supplement, ct);
            exact = await approved.Where(d => ids.Contains(d.Id)).OrderBy(d => d.Title).ThenBy(d => d.Id).ToArrayAsync(ct);
        }

        var signedIn = user.Identity?.IsAuthenticated == true;
        var covers = await WorkCovers.ResolveAsync(db, exact.Select(d => d.WorkId), ct);
        CatalogEdition EditionWithCover(Definition d) => CatalogEndpoints.Edition(d) with { FeaturedCoverAssetId = covers.GetValueOrDefault(d.WorkId) };
        var shelf = new List<ShelfEdition>();
        if (signedIn && exact.Length != 0)
        {
            var member = AccountAuthentication.UserId(user);
            var works = exact.Select(d => d.WorkId).Distinct().ToArray();
            var relatedEditions = await MemberEditions(db, member).Where(d => works.Contains(d.WorkId)).ToArrayAsync(ct);
            shelf = await CountCopies(db, member, relatedEditions.Select(EditionWithCover), ct);
        }
        var byEdition = shelf.ToDictionary(s => s.Edition.Id);
        var byWork = shelf.ToLookup(s => s.Edition.WorkId);
        return Results.Ok(new { code = isbn ?? digits, kind = isbn == null ? "retail" : "isbn", signedIn,
            matches = exact.Select(d =>
            {
                var own = byEdition.GetValueOrDefault(d.Id);
                return new { edition = own?.Edition ?? EditionWithCover(d), owned = own?.Owned ?? 0, wishlist = own?.Wishlist ?? 0,
                    related = byWork[d.WorkId].Where(s => s.Edition.Id != d.Id) };
            }) });
    }

    public static async Task<IResult> OtherEditions(string? code, ISBNLookup lookup, ClaimsPrincipal user, LibraryDatabase db, CancellationToken ct)
    {
        if (code is null || code.Length > 64 || IsbnUtility.Canonical(code) is not { } isbn)
            return Results.BadRequest(new { error = "Enter a valid ISBN-10 or ISBN-13." });
        Book book;
        try { book = await lookup.FindAsync(isbn, ct); }
        catch (IsbnNotFoundException error) { return Results.NotFound(new { error = error.Message }); }

        var member = AccountAuthentication.UserId(user);
        var definitions = await MemberEditions(db, member).ToArrayAsync(ct);
        var editions = (await WorkCovers.EditionsAsync(db, definitions, ct)).ToDictionary(e => e.Id);
        var candidates = editions.Values.Select(e => new Book
        {
            Id = e.Id, WorkId = e.WorkId, Title = e.Metadata.Title, Authors = e.Metadata.Authors, Isbn = e.Metadata.Isbn,
            Series = e.Metadata.Series, Kind = e.Metadata.Kind, BookNumber = e.Metadata.BookNumber,
            StoryArcId = e.Metadata.StoryArcId, StoryArcPart = e.Metadata.StoryArcPart
        });
        var references = await ReferenceDirectory.ReadAsync(db, ct);
        var possible = CatalogMatcher.PossibleOtherEditions(book, candidates, lookupMayOmitSeries: true, references: references);
        var related = await CountCopies(db, member, possible.Select(b => editions[b.Id]), ct);
        return Results.Ok(new { code = isbn, book.Title, book.Authors, related });
    }

    private static IQueryable<Definition> Approved(LibraryDatabase db) =>
        db.Definitions.AsNoTracking().Where(d => d.Version > 0 && !d.Withdrawn && d.ApprovedMetadata != null);

    private static IQueryable<Definition> MemberEditions(LibraryDatabase db, Guid member) =>
        Approved(db).Where(d => db.Copies.Any(c => c.MemberId == member && c.EditionId == d.Id)).OrderBy(d => d.Title).ThenBy(d => d.Id);

    private static async Task<List<ShelfEdition>> CountCopies(LibraryDatabase db, Guid member, IEnumerable<CatalogEdition> editions, CancellationToken ct)
    {
        var byId = editions.ToDictionary(e => e.Id);
        if (byId.Count == 0) return [];
        var ids = byId.Keys.ToArray();
        var data = await db.Copies.AsNoTracking().Where(c => c.MemberId == member && ids.Contains(c.EditionId)).Select(c => c.Data).ToArrayAsync(ct);
        var copies = data.Select(json => JsonSerializer.Deserialize<CollectionCopy>(json, CatalogService.Json)!)
            .Where(c => !c.Deleted).ToLookup(c => c.EditionId);
        var shelf = new List<ShelfEdition>();
        foreach (var edition in byId.Values)
        {
            var entries = copies[edition.Id];
            var owned = entries.Count(c => c.Ownership == OwnershipStatus.Owned);
            var wishlist = entries.Count(c => c.Ownership == OwnershipStatus.Wishlist);
            if (owned + wishlist > 0) shelf.Add(new(edition, owned, wishlist));
        }
        return shelf;
    }

    private static async Task<Guid[]> RetailCandidates(LibraryDatabase db, string[] keys, string? supplement, CancellationToken ct)
    {
        var identifiers = db.Database.IsSqlite()
            ? db.Database.SqlQuery<IdentifierRow>($"SELECT Id, json_extract(ApprovedMetadata, '$.publisherIdentifier') AS Identifier FROM Definitions WHERE Version > 0 AND Withdrawn = 0")
            : db.Database.SqlQuery<IdentifierRow>($"SELECT Id, JSON_VALUE(ApprovedMetadata, '$.publisherIdentifier') AS Identifier FROM Definitions WHERE Version > 0 AND Withdrawn = 0");
        var normalized = identifiers.Where(r => r.Identifier != null && r.Identifier != "").Select(r => new
        {
            r.Id, Key = r.Identifier!.ToUpper().Replace("UPC", "").Replace("EAN", "").Replace(":", "").Replace("-", "").Replace(" ", "").Replace("+", "")
        });
        var matches = keys.Select(key => normalized.Where(r => r.Key.StartsWith(key)).Select(r => new { r.Id, r.Key }))
            .Aggregate((a, b) => a.Union(b));
        var rows = await matches.ToArrayAsync(ct);
        // A retail code can be shared by several comic issues. An add-on can narrow the candidates.
        return rows.Where(r => keys.Any(key =>
        {
            if (!r.Key.StartsWith(key, StringComparison.Ordinal)) return false;
            var suffix = r.Key[key.Length..];
            return suffix.Length == 0 || (suffix.Length is 2 or 5 && suffix.All(char.IsAsciiDigit) && (supplement == null || suffix == supplement));
        })).Select(r => r.Id).Distinct().ToArray();
    }

    private static string[] RetailKeys(string digits, string? format)
    {
        if (digits.Length is not (8 or 12 or 13) || !digits.All(char.IsAsciiDigit)) return [];
        var keys = new HashSet<string>(StringComparer.Ordinal);
        if (format != "upc_e" && ValidRetailChecksum(digits))
        {
            keys.Add(digits);
            if (digits.Length == 12) keys.Add("0" + digits);
            if (digits.Length == 13 && digits[0] == '0') keys.Add(digits[1..]);
        }
        if (digits.Length == 8 && digits[0] is '0' or '1' && format is null or "upc_e")
        {
            var expanded = digits[6] switch
            {
                '0' or '1' or '2' => digits[..3] + digits[6] + "0000" + digits[3..6] + digits[7],
                '3' => digits[..4] + "00000" + digits[4..6] + digits[7],
                '4' => digits[..5] + "00000" + digits[5] + digits[7],
                _ => digits[..6] + "0000" + digits[6..]
            };
            if (ValidRetailChecksum(expanded))
            {
                keys.Add(digits);
                keys.Add(expanded);
                keys.Add("0" + expanded);
            }
        }
        return keys.ToArray();
    }

    private static bool ValidRetailChecksum(string digits)
    {
        var sum = 0;
        for (var i = digits.Length - 1; i >= 0; i--)
            sum += (digits[i] - '0') * ((digits.Length - i) % 2 == 1 ? 1 : 3);
        return sum % 10 == 0;
    }
}
