using Microsoft.EntityFrameworkCore;
using StarfleetLibrary.Core;
using StarfleetLibrary.Server.Data;

namespace StarfleetLibrary.Server;

internal static class LinkedEditions
{
    internal static IQueryable<Definition> Available(LibraryDatabase db) =>
        db.Definitions.AsNoTracking().Where(d => d.Version > 0 && !d.Withdrawn && d.ApprovedMetadata != null);

    internal static Task<Dictionary<Guid, int>> CountsAsync(LibraryDatabase db, IEnumerable<Guid> workIds, CancellationToken ct)
    {
        var ids = workIds.Distinct().ToArray();
        return Available(db).Where(d => ids.Contains(d.WorkId)).GroupBy(d => d.WorkId)
            .Select(group => new { WorkId = group.Key, Count = group.Count() })
            .ToDictionaryAsync(group => group.WorkId, group => group.Count, ct);
    }

    internal static async Task<CatalogEdition[]> CatalogPageAsync(LibraryDatabase db, Definition[] rows, CancellationToken ct)
    {
        var counts = await CountsAsync(db, rows.Select(d => d.WorkId), ct);
        var editions = await WorkCovers.EditionsAsync(db, rows, ct);
        return editions.Select(e => e with { LinkedEditionCount = counts.GetValueOrDefault(e.WorkId) }).ToArray();
    }

    internal static async Task<IResult> List(Guid id, LibraryDatabase db, CancellationToken ct)
    {
        var available = Available(db);
        var work = available.Where(d => d.Id == id).Select(d => d.WorkId);
        var rows = await available.Where(d => work.Contains(d.WorkId)).OrderBy(d => d.Title).ThenBy(d => d.Id).ToArrayAsync(ct);
        if (rows.Length == 0) return Results.NotFound();
        var editions = await WorkCovers.EditionsAsync(db, rows, ct);
        return Results.Ok(new { editions = editions.Select(e => e with { LinkedEditionCount = rows.Length }) });
    }
}
