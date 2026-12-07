using Microsoft.EntityFrameworkCore;
using StarfleetLibrary.Core;
using StarfleetLibrary.Server.Data;

namespace StarfleetLibrary.Server;

internal static class WorkCovers
{
    internal static async Task<Dictionary<Guid, string>> ResolveAsync(LibraryDatabase db, IEnumerable<Guid> workIds, CancellationToken ct)
    {
        var result = new Dictionary<Guid, string>();
        foreach (var batch in workIds.Distinct().Chunk(500))
        {
            var covers = await (from p in db.WorkCoverPreferences.AsNoTracking()
                join d in db.Definitions on p.EditionId equals d.Id
                where batch.Contains(p.WorkId) && d.WorkId == p.WorkId && d.Version > 0 && !d.Withdrawn &&
                    d.ApprovedMetadata != null && d.CoverAssetId != null
                select new { p.WorkId, d.CoverAssetId }).ToArrayAsync(ct);
            foreach (var cover in covers) result.Add(cover.WorkId, cover.CoverAssetId!);
        }
        return result;
    }

    internal static async Task<CatalogEdition[]> EditionsAsync(LibraryDatabase db, IEnumerable<Definition> definitions, CancellationToken ct)
    {
        var rows = definitions.ToArray();
        var covers = await ResolveAsync(db, rows.Select(d => d.WorkId), ct);
        return rows.Select(d => CatalogEndpoints.Edition(d) with { FeaturedCoverAssetId = covers.GetValueOrDefault(d.WorkId) }).ToArray();
    }

    internal static async Task<WorkCoverChoice> SnapshotAsync(LibraryDatabase db, Guid workId, Definition candidate,
        long coverVersion, bool standalone, CancellationToken ct)
    {
        if (candidate.Version != coverVersion || candidate.Withdrawn || candidate.Version == 0 || candidate.ApprovedMetadata is null)
            throw new CatalogException("The cover edition has changed or is unavailable. Select it again.", 409, "coverEditionId");
        if (candidate.CoverAssetId is null)
            throw new CatalogException("Choose an edition with an approved cover.", field: "coverEditionId");
        var preference = await db.WorkCoverPreferences.FindAsync([workId], ct);
        if (standalone && preference?.EditionId == candidate.Id)
            throw new CatalogException("This edition already supplies the group cover.", 409, "coverEditionId");
        var previous = (await ResolveAsync(db, [workId], ct)).GetValueOrDefault(workId);
        return new WorkCoverChoice { WorkId = workId, PreferenceVersion = preference?.Version ?? 0, PreviousAssetId = previous,
            CoverEditionId = candidate.Id, CoverWorkId = candidate.WorkId, CoverVersion = candidate.Version,
            CoverMetadata = candidate.ApprovedMetadata, AssetId = candidate.CoverAssetId };
    }

    internal static async Task<bool> IsCurrentAsync(LibraryDatabase db, Proposal proposal, Definition source, CancellationToken ct)
    {
        var choice = proposal.WorkCover!;
        if (source.Withdrawn || source.Version != proposal.BaseVersion || (proposal.WorkLink?.TargetWorkId ?? source.WorkId) != choice.WorkId) return false;
        if (proposal.WorkLink is { } link && !await CatalogService.LinkIsCurrentAsync(db, source, proposal.BaseVersion, link, ct)) return false;
        if (!await db.Definitions.AnyAsync(d => d.Id == choice.CoverEditionId && d.WorkId == choice.CoverWorkId &&
            !d.Withdrawn && d.Version == choice.CoverVersion && d.CoverAssetId == choice.AssetId, ct)) return false;
        var version = await db.WorkCoverPreferences.Where(p => p.WorkId == choice.WorkId).Select(p => (long?)p.Version).SingleOrDefaultAsync(ct);
        if ((version ?? 0) != choice.PreferenceVersion) return false;
        return (await ResolveAsync(db, [choice.WorkId], ct)).GetValueOrDefault(choice.WorkId) == choice.PreviousAssetId;
    }

    internal static async Task ApplyAsync(LibraryDatabase db, WorkCoverChoice choice, CancellationToken ct)
    {
        var preference = await db.WorkCoverPreferences.FindAsync([choice.WorkId], ct);
        if (preference is null)
        {
            preference = new WorkCoverPreference { WorkId = choice.WorkId };
            db.WorkCoverPreferences.Add(preference);
        }
        preference.Version++;
        preference.EditionId = choice.CoverEditionId;
    }

    internal static async Task LeaveWorkAsync(LibraryDatabase db, Definition source, CancellationToken ct)
    {
        var preference = await db.WorkCoverPreferences.FindAsync([source.WorkId], ct);
        if (preference?.EditionId != source.Id) return;
        preference.EditionId = null;
        preference.Version++;
    }
}
