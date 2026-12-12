using System.Data;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using StarfleetLibrary.Core;
using StarfleetLibrary.Server.Data;

namespace StarfleetLibrary.Server;

public static class ReferenceDirectory
{
    public sealed record SeriesEdit(string? Name, string? Code, int? Version = null);
    public sealed record PartEdit(int Number, string? Title, int[]? Series = null);
    public sealed record ArcEdit(string? Name, int[]? Series, PartEdit?[]? Parts = null, int? Version = null);
    private sealed record ReadingList(StoryArcPart[] Parts, string[] OmnibusTitles, string[] OmnibusIsbns, string[] Sources);

    public static void Map(WebApplication app)
    {
        app.MapGet("/api/catalog/references", ReadAsync);
        app.MapGet("/shared/story-arcs.json", async (LibraryDatabase db, HttpContext http, CancellationToken ct) =>
        {
            http.Response.Headers.CacheControl = "no-cache";
            return (await ReadAsync(db, ct)).Arcs;
        });
        var admin = app.MapGroup("/api/admin/references").RequireAuthorization().RequireRateLimiting("write");
        admin.AddEndpointFilter(async (context, next) =>
        {
            var http = context.HttpContext;
            await http.RequestServices.GetRequiredService<CatalogService>().AdminAsync(AccountAuthentication.UserId(http.User), http.RequestAborted);
            return await next(context);
        });
        admin.MapPost("/series", (SeriesEdit edit, LibraryDatabase db, HttpContext http, CancellationToken ct) =>
            SaveSeriesAsync(db, null, edit, AccountAuthentication.UserId(http.User), ct));
        admin.MapPut("/series/{id:int}", (int id, SeriesEdit edit, LibraryDatabase db, HttpContext http, CancellationToken ct) =>
            SaveSeriesAsync(db, id, edit, AccountAuthentication.UserId(http.User), ct));
        admin.MapPost("/arcs", (ArcEdit edit, LibraryDatabase db, HttpContext http, CancellationToken ct) =>
            SaveArcAsync(db, null, edit, AccountAuthentication.UserId(http.User), ct));
        admin.MapPut("/arcs/{id}", (string id, ArcEdit edit, LibraryDatabase db, HttpContext http, CancellationToken ct) =>
            SaveArcAsync(db, id, edit, AccountAuthentication.UserId(http.User), ct));
    }

    public static async Task<CatalogReferenceData> ReadAsync(LibraryDatabase db, CancellationToken ct)
    {
        var arcs = await db.StoryArcs.AsNoTracking().Include(arc => arc.Memberships).OrderBy(arc => arc.Name).ToArrayAsync(ct);
        var series = await db.Series.AsNoTracking().OrderBy(s => s.Id).ToArrayAsync(ct);
        return new(series.Select(ReadSeries).ToArray(), arcs.Select(ReadArc).ToArray());
    }

    private static CatalogSeries ReadSeries(SeriesEntry row) =>
        new(row.Id, row.Name, row.Code, row.Version) { TitlePrefixes = JsonSerializer.Deserialize<string[]>(row.TitlePrefixes, CatalogService.Json)! };

    private static StoryArc ReadArc(ArcEntry row)
    {
        var list = JsonSerializer.Deserialize<ReadingList>(row.ReadingList, CatalogService.Json)!;
        return new(row.Id, row.Name, row.Memberships.OrderBy(m => m.Position).Select(m => (TrekSeries)m.SeriesId).ToArray(),
            list.Parts, list.OmnibusTitles, list.OmnibusIsbns, list.Sources, row.Version);
    }

    private static void StoreArc(ArcEntry row, StoryArc arc)
    {
        row.Name = arc.Name;
        row.NameKey = CatalogSearch.SearchKey(arc.Name);
        row.Version = arc.Version;
        row.ReadingList = JsonSerializer.Serialize(new ReadingList(arc.Parts, arc.OmnibusTitles, arc.OmnibusIsbns, arc.Sources), CatalogService.Json);
        for (var i = 0; i < arc.Series.Length; i++)
        {
            var id = (int)arc.Series[i];
            var membership = row.Memberships.SingleOrDefault(m => m.SeriesId == id);
            if (membership is null) row.Memberships.Add(new ArcSeries { ArcId = row.Id, SeriesId = id, Position = i });
            else membership.Position = i;
        }
        row.Memberships.RemoveAll(m => !arc.Series.Contains((TrekSeries)m.SeriesId));
    }

    // Serialize directory writers, including simultaneous first starts. SQLite's write transaction obtains its own lock.
    private static async Task LockDirectoryAsync(LibraryDatabase db, CancellationToken ct)
    {
        if (db.Database.IsSqlServer())
            await db.Database.ExecuteSqlRawAsync("""
                DECLARE @result int;
                EXEC @result = sp_getapplock @Resource = 'StarfleetLibrary.ReferenceDirectory', @LockMode = 'Exclusive', @LockOwner = 'Transaction';
                IF @result < 0 THROW 50000, 'Could not acquire the reference directory lock.', 1;
                """, ct);
    }

    public static async Task SeedAsync(LibraryDatabase db, CancellationToken ct = default)
    {
        if (await db.Series.AnyAsync(ct)) return;
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        await LockDirectoryAsync(db, ct);
        if (!await db.Series.AnyAsync(ct))
        {
            foreach (var series in CatalogReferenceData.Seed.Series)
                db.Series.Add(new SeriesEntry
                {
                    Id = series.Id, Name = series.Name, NameKey = CatalogSearch.SearchKey(series.Name), Code = series.Code,
                    TitlePrefixes = JsonSerializer.Serialize(series.TitlePrefixes, CatalogService.Json)
                });
            foreach (var arc in CatalogReferenceData.Seed.Arcs)
            {
                var row = new ArcEntry { Id = arc.Id };
                StoreArc(row, arc);
                db.StoryArcs.Add(row);
            }
            await db.SaveChangesAsync(ct);
        }
        await tx.CommitAsync(ct);
    }

    private static string CleanText(string? value, string field, string label, int limit)
    {
        var text = value?.Trim() ?? "";
        if (text.Length == 0 || text.Length > limit || text.Any(char.IsControl))
            throw new CatalogException($"Enter a {label} of up to {limit} characters.", field: field);
        return text;
    }

    private static string NameKey(string name)
    {
        var key = CatalogSearch.SearchKey(name);
        if (key.Length is 0 or > 300)
            throw new CatalogException("Choose a shorter name containing letters or numbers.", field: "name");
        return key;
    }

    private static void CheckVersion(int? supplied, int current)
    {
        if (supplied != current)
            throw new CatalogException("The directory entry changed. Reload it before saving.", 409, "version");
    }

    private static async Task<CatalogSeries> SaveSeriesAsync(LibraryDatabase db, int? id, SeriesEdit edit, Guid actor, CancellationToken ct)
    {
        var name = CleanText(edit.Name, "name", "series name", 150);
        var key = NameKey(name);
        var code = CleanText(edit.Code, "code", "series code", 24).ToUpperInvariant();
        if (!code.All(c => char.IsAsciiLetterOrDigit(c) || c == '-') || !code.Any(char.IsAsciiLetterOrDigit))
            throw new CatalogException("Use letters, numbers, or hyphens in the series code.", field: "code");
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        await LockDirectoryAsync(db, ct);
        var row = id is int existing
            ? await db.Series.SingleOrDefaultAsync(s => s.Id == existing, ct) ?? throw new CatalogException("Series not found.", 404)
            : new SeriesEntry { Id = checked(await db.Series.MaxAsync(s => s.Id, ct) + 1) };
        if (id.HasValue) CheckVersion(edit.Version, row.Version);
        // Workbooks accept either label. A name and a code from different rows must also be distinguishable.
        var others = await db.Series.Where(s => s.Id != row.Id).Select(s => new { s.NameKey, s.Code }).ToArrayAsync(ct);
        var taken = others.SelectMany(s => new[] { s.NameKey, CatalogSearch.SearchKey(s.Code) }).ToHashSet(StringComparer.Ordinal);
        if (taken.Contains(key))
            throw new CatalogException("This name is already used by another series or its code.", 409, "name");
        if (taken.Contains(CatalogSearch.SearchKey(code)))
            throw new CatalogException("This code is already used by another series.", 409, "code");
        row.Name = name;
        row.NameKey = key;
        row.Code = code;
        if (id.HasValue) row.Version++;
        else db.Series.Add(row);
        Audit(db, actor, id.HasValue ? "series.updated" : "series.created", $"{row.Id} {name} ({code}), revision {row.Version}");
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return ReadSeries(row);
    }

    private static async Task<string> NewArcIdAsync(LibraryDatabase db, string name, CancellationToken ct)
    {
        var stem = Regex.Replace(name.ToLowerInvariant(), "[^a-z0-9]+", "-").Trim('-');
        if (stem.Length > 86) stem = stem[..86].TrimEnd('-');
        if (stem is "" or "none" or "auto") stem = "arc";
        var id = stem;
        for (int next = 2; await db.StoryArcs.AnyAsync(a => a.Id == id, ct); next++) id = $"{stem}-{next}";
        return id;
    }

    private static async Task<StoryArc> SaveArcAsync(LibraryDatabase db, string? id, ArcEdit edit, Guid actor, CancellationToken ct)
    {
        var name = CleanText(edit.Name, "name", "story arc name", 150);
        var key = NameKey(name);
        if (edit.Series is not { Length: > 0 } selected || selected.Distinct().Count() != selected.Length)
            throw new CatalogException("Choose at least one participating series and list each once.", field: "series");
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        await LockDirectoryAsync(db, ct);
        var row = id is null ? new ArcEntry { Id = await NewArcIdAsync(db, name, ct) } :
            await db.StoryArcs.Include(a => a.Memberships).SingleOrDefaultAsync(a => a.Id == id, ct) ?? throw new CatalogException("Story arc not found.", 404);
        if (id is not null) CheckVersion(edit.Version, row.Version);
        if (await db.StoryArcs.AnyAsync(a => a.Id != row.Id && a.NameKey == key, ct))
            throw new CatalogException("A story arc with this name already exists.", 409, "name");
        if (await db.Series.CountAsync(s => selected.Contains(s.Id), ct) != selected.Length)
            throw new CatalogException("Choose participating series from the series directory.", field: "series");
        var series = selected.Select(s => (TrekSeries)s).ToArray();
        var previous = id is null ? new StoryArc(row.Id, name, [], [], [], [], []) : ReadArc(row);
        var parts = edit.Parts is null ? previous.Parts : BuildParts(edit.Parts, previous.Parts);
        if (parts.Any(p => p.Series?.Any(s => !series.Contains(s)) == true))
            throw new CatalogException("Each part’s series must also belong to the story arc.", field: "parts");
        var arc = previous with { Name = name, Series = series, Parts = parts, Version = id is null ? 1 : row.Version + 1 };
        if (id is not null) await CheckAssignmentsAsync(db, previous, arc, ct);
        StoreArc(row, arc);
        if (id is null) db.StoryArcs.Add(row);
        Audit(db, actor, id is null ? "arc.created" : "arc.updated", $"{arc.Id} {name}, revision {arc.Version}");
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return arc;
    }

    private static StoryArcPart[] BuildParts(PartEdit?[] edits, StoryArcPart[] previous)
    {
        if (edits.Length > 1000) throw new CatalogException("A story arc can track up to 1,000 numbered parts.", field: "parts");
        var seen = new HashSet<int>();
        var result = new List<StoryArcPart>();
        foreach (var edit in edits)
        {
            if (edit is null || edit.Number is < 1 or > 1000 || !seen.Add(edit.Number))
                throw new CatalogException("Give each part a unique number from 1 to 1,000.", field: "parts");
            var title = CleanText(edit.Title, "parts", "part title", 500);
            if (edit.Series is { } ids && (ids.Length == 0 || ids.Length != ids.Distinct().Count()))
                throw new CatalogException("Choose each part series once, or use the full arc’s series.", field: "parts");
            var series = edit.Series?.Select(s => (TrekSeries)s).ToArray();
            var part = previous.SingleOrDefault(p => p.Number == edit.Number) ?? new StoryArcPart(edit.Number, title, [], []);
            result.Add(part with { Title = title, Series = series });
        }
        return result.OrderBy(p => p.Number).ToArray();
    }

    private static async Task CheckAssignmentsAsync(LibraryDatabase db, StoryArc before, StoryArc after, CancellationToken ct)
    {
        var removedSeries = before.Series.Except(after.Series).ToHashSet();
        var currentParts = after.Parts.ToDictionary(p => p.Number);
        var removedParts = before.Parts.Where(p => !currentParts.ContainsKey(p.Number)).Select(p => p.Number).ToHashSet();
        var removedPartSeries = before.Parts.Where(p => currentParts.ContainsKey(p.Number))
            .ToDictionary(p => p.Number, p => (p.Series ?? before.Series).Except(currentParts[p.Number].Series ?? after.Series).ToArray());
        if (removedSeries.Count == 0 && removedParts.Count == 0 && removedPartSeries.Values.All(s => s.Length == 0)) return;
        var entries = db.Definitions.Where(d => d.ApprovedMetadata != null).Select(d => d.ApprovedMetadata!)
            .Concat(db.Proposals.Where(p => p.State == ReviewState.Pending).Select(p => p.Metadata)).AsAsyncEnumerable();
        await foreach (var json in entries.WithCancellation(ct))
        {
            var book = JsonSerializer.Deserialize<EditionMetadata>(json, CatalogService.Json)!;
            if (book.StoryArcId != before.Id) continue;
            if (removedSeries.Contains(book.Series))
                throw new CatalogException("An approved edition or pending submission uses this arc and series together.", 409, "series");
            if (book.StoryArcPart is int number && (removedParts.Contains(number) ||
                removedPartSeries.TryGetValue(number, out var removed) && removed.Contains(book.Series)))
                throw new CatalogException($"Part {number} is in use. Keep the part and its assigned series.", 409, "parts");
        }
    }

    private static void Audit(LibraryDatabase db, Guid member, string action, string reason) =>
        db.Audit.Add(new AuditEvent { ActorId = member, SubjectId = member, Action = action, Reason = reason });
}
