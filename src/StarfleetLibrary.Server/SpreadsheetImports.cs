using System.Data;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using StarfleetLibrary.Core;
using StarfleetLibrary.Server.Data;

namespace StarfleetLibrary.Server;

public sealed record SpreadsheetResult(int Added, int Queued, int Skipped);

public sealed class SpreadsheetImports(LibraryDatabase db, CatalogService catalog)
{
    private sealed record Edition(Definition Definition, EditionMetadata Metadata, Guid? ProposalId);
    private static string Key(string value) => value.Trim().ToUpperInvariant();
    private static bool Same(string a, string b) => string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);
    private static bool SameAuthors(string a, string b) =>
        AuthorDirectory.NameKey(CatalogAuthors.Standardize(a)) == AuthorDirectory.NameKey(CatalogAuthors.Standardize(b));

    public async Task<SpreadsheetResult> UploadAsync(Guid member, Stream input, CancellationToken ct)
    {
        await catalog.MemberAsync(member, ct);
        IReadOnlyList<SpreadsheetRow> rows;
        try { rows = await SpreadsheetReader.ReadAsync(input, ct); }
        catch (InvalidDataException error) { throw new CatalogException(error.Message, field: "import-file"); }

        int added = 0, queued = 0, skipped = 0;
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        foreach (var chunk in rows.Chunk(200))
        {
            var sourceIds = chunk.Select(x => x.SourceId).ToArray();
            var knownIds = (await db.SpreadsheetCopies.Where(x => x.MemberId == member && sourceIds.Contains(x.SourceId)).Select(x => x.SourceId).ToListAsync(ct)).ToHashSet();
            knownIds.UnionWith(await db.ImportReceipts.Where(x => x.MemberId == member && sourceIds.Contains(x.SourceId)).Select(x => x.SourceId).ToListAsync(ct));
            knownIds.UnionWith(await db.Copies.Where(x => x.MemberId == member && sourceIds.Contains(x.Id)).Select(x => x.Id).ToListAsync(ct));

            var work = new List<(SpreadsheetRow Row, SpreadsheetCandidate Candidate)>();
            foreach (var row in chunk)
            {
                if (!knownIds.Add(row.SourceId)) { skipped++; continue; }
                var normalized = new SpreadsheetCandidate { Isbn = IsbnUtility.Canonical(row.Isbn) ?? "",
                    Title = row.Title.Trim(), Authors = row.Authors.Trim(), Format = row.Format, Kind = row.Kind };
                normalized.Fingerprint = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(
                    new { normalized.Isbn, Title = Key(normalized.Title), Authors = Key(normalized.Authors), normalized.Format, normalized.Kind })));
                work.Add((row, normalized));
            }

            var keys = work.Select(x => x.Candidate.Fingerprint).Distinct().ToArray();
            var known = await db.SpreadsheetCandidates.Where(x => keys.Contains(x.Fingerprint)).ToDictionaryAsync(x => x.Fingerprint, ct);
            var knownCandidates = known.Values.Select(c => c.Id).ToArray();
            var outstanding = (await db.SpreadsheetCopies.Where(c => knownCandidates.Contains(c.CandidateId) && !c.Delivered && c.RejectionReason == null)
                .Select(c => c.CandidateId).Distinct().ToListAsync(ct)).ToHashSet();
            // A previous import's choice may now be ambiguous after other editions have been published.
            foreach (var candidate in known.Values.Where(c => !outstanding.Contains(c.Id))) candidate.EditionId = null;
            var editions = await EditionsAsync(db, work.Select(x => x.Candidate).Concat(known.Values).ToArray(), ct);
            foreach (var (row, proposed) in work)
            {
                if (!known.TryGetValue(proposed.Fingerprint, out var candidate))
                {
                    candidate = proposed;
                    known.Add(candidate.Fingerprint, candidate);
                    db.SpreadsheetCandidates.Add(candidate);
                }
                var item = new SpreadsheetCopy { MemberId = member, SourceId = row.SourceId, CandidateId = candidate.Id,
                    Ownership = row.Ownership, Notes = row.Notes, CreatedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() };
                db.SpreadsheetCopies.Add(item);
                var match = Match(candidate, editions);
                if (match is not null)
                {
                    candidate.EditionId = match.Definition.Id;
                    if (match.Definition.Version > 0)
                    {
                        Deliver(db, item, match.Definition.Id);
                        added++;
                        continue;
                    }
                }
                queued++;
            }
            await db.SaveChangesAsync(ct);
        }
        await transaction.CommitAsync(ct);
        return new(added, queued, skipped);
    }

    private static async Task<Edition[]> EditionsAsync(LibraryDatabase db, SpreadsheetCandidate[] candidates, CancellationToken ct)
    {
        var ids = candidates.Where(x => x.EditionId.HasValue).Select(x => x.EditionId!.Value).Distinct().ToArray();
        var isbns = candidates.Select(x => x.Isbn).Where(s => s.Length != 0).Distinct().ToArray();
        var titles = candidates.Where(x => x.Isbn.Length == 0 && x.Title.Length != 0).Select(x => Key(x.Title)).Distinct().ToArray();
        var definitions = await db.Definitions.AsNoTracking().Where(x => !x.Withdrawn &&
            (ids.Contains(x.Id) || x.Isbn13 != null && isbns.Contains(x.Isbn13) || titles.Contains(x.Title.ToUpper()))).ToArrayAsync(ct);
        var pendingIds = definitions.Where(d => d.Version == 0).Select(d => d.Id).ToArray();
        var pending = (await db.Proposals.AsNoTracking().Where(p => pendingIds.Contains(p.EditionId) && p.State == ReviewState.Pending)
            .OrderByDescending(p => p.SubmittedAt).ThenByDescending(p => p.Id).ToListAsync(ct)).ToLookup(p => p.EditionId);
        var result = new List<Edition>();
        foreach (var definition in definitions)
        {
            var proposal = pending[definition.Id].FirstOrDefault();
            if ((definition.ApprovedMetadata ?? proposal?.Metadata) is { } json)
                result.Add(new(definition, JsonSerializer.Deserialize<EditionMetadata>(json, CatalogService.Json)!, proposal?.Id));
        }
        return result.ToArray();
    }

    private static bool Compatible(SpreadsheetCandidate candidate, EditionMetadata edition) =>
        (candidate.Format == null || candidate.Format == edition.Format) && (candidate.Kind == null || candidate.Kind == edition.Kind) &&
        (candidate.Isbn.Length == 0 || candidate.Isbn == IsbnUtility.Canonical(edition.Isbn));

    private static Edition? Match(SpreadsheetCandidate candidate, Edition[] editions)
    {
        if (candidate.EditionId is { } selected)
            return editions.SingleOrDefault(e => e.Definition.Id == selected && Compatible(candidate, e.Metadata));
        // Without an ISBN, require the title and author together. Multiple editions need an explicit choice.
        if (candidate.Isbn.Length == 0 && (candidate.Title.Length == 0 || candidate.Authors.Length == 0)) return null;
        var matches = editions.Where(e => Compatible(candidate, e.Metadata) &&
            (candidate.Title.Length == 0 || Same(candidate.Title, e.Metadata.Title)) &&
            (candidate.Authors.Length == 0 || SameAuthors(candidate.Authors, e.Metadata.Authors))).Take(2).ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }

    private static void Deliver(LibraryDatabase db, SpreadsheetCopy request, Guid editionId)
    {
        var copy = new CollectionCopy { Id = request.SourceId, EditionId = editionId, Revision = 1, Ownership = request.Ownership,
            Notes = request.Notes, AddedAt = DateTimeOffset.FromUnixTimeMilliseconds(request.CreatedAt) };
        db.Copies.Add(new() { Id = copy.Id, MemberId = request.MemberId, EditionId = editionId, Revision = 1,
            Data = JsonSerializer.Serialize(copy, CatalogService.Json) });
        db.ImportReceipts.Add(new() { MemberId = request.MemberId, SourceId = request.SourceId, EditionId = editionId, CopyId = copy.Id });
        request.Delivered = true;
    }

    public async Task<object> MineAsync(Guid member, CancellationToken ct)
    {
        await catalog.MemberAsync(member, ct);
        return await (from item in db.SpreadsheetCopies.AsNoTracking()
            join c in db.SpreadsheetCandidates on item.CandidateId equals c.Id
            where item.MemberId == member
            orderby item.CreatedAt descending, item.SourceId
            select new { id = item.SourceId, c.Title, c.Isbn, c.Format, c.Kind,
                editionId = item.RejectionReason != null ? null : item.Delivered
                    ? db.Copies.Where(r => r.MemberId == member && r.Id == item.SourceId).Select(r => (Guid?)r.EditionId).FirstOrDefault() : c.EditionId,
                reason = item.RejectionReason, status = item.RejectionReason != null ? "rejected" : item.Delivered ? "added"
                    : db.Proposals.Any(p => p.EditionId == c.EditionId && p.State == ReviewState.Pending) ? "pending" : "queued" }).ToListAsync(ct);
    }

    public async Task<object> ValidationAsync(Guid member, CancellationToken ct)
    {
        await catalog.MemberAsync(member, ct);
        var rows = await (from c in db.SpreadsheetCandidates.AsNoTracking()
            where db.SpreadsheetCopies.Any(r => r.CandidateId == c.Id && !r.Delivered && r.RejectionReason == null)
            orderby c.Title, c.Isbn, c.Id
            select new { c.Id, c.Title, c.Authors, c.Isbn, c.Format, c.Kind, c.EditionId,
                proposalId = db.Proposals.Where(p => p.EditionId == c.EditionId && p.State == ReviewState.Pending)
                    .OrderByDescending(p => p.SubmittedAt).ThenByDescending(p => p.Id).Select(p => (Guid?)p.Id).FirstOrDefault() }).ToListAsync(ct);
        return rows.Select(c => new { c.Id, c.Title, authors = CatalogAuthors.Standardize(c.Authors), c.Isbn, c.Format, c.Kind, c.EditionId, c.proposalId,
            status = c.proposalId.HasValue ? "pending" : "queued" });
    }

    private async Task<SpreadsheetCandidate> OpenAsync(Guid candidateId, CancellationToken ct) =>
        await db.SpreadsheetCandidates.SingleOrDefaultAsync(c => c.Id == candidateId && db.SpreadsheetCopies.Any(x => x.CandidateId == c.Id && !x.Delivered && x.RejectionReason == null), ct)
        ?? throw new CatalogException("This item is no longer in the validation queue.", 404);

    public async Task RejectAsync(Guid member, Guid id, string? reason, CancellationToken ct)
    {
        await catalog.AdminAsync(member, ct);
        if (string.IsNullOrWhiteSpace(reason) || reason.Length > 2000) throw new CatalogException("Enter a reason of up to 2,000 characters.", field: "reason");
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var candidate = await OpenAsync(id, ct);
        var explanation = reason.Trim();
        await db.SpreadsheetCopies.Where(x => x.CandidateId == candidate.Id && !x.Delivered && x.RejectionReason == null)
            .ExecuteUpdateAsync(setters => setters.SetProperty(x => x.RejectionReason, explanation), ct);
        db.Audit.Add(new() { ActorId = member, SubjectId = candidate.Id, Action = "spreadsheet.rejected", Reason = explanation });
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    public async Task MatchAsync(Guid member, Guid id, Guid editionId, CancellationToken ct)
    {
        await catalog.AdminAsync(member, ct);
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var candidate = await OpenAsync(id, ct);
        var definition = await db.Definitions.SingleOrDefaultAsync(d => d.Id == editionId && d.Version > 0 && !d.Withdrawn, ct)
            ?? throw new CatalogException("Choose an approved, available edition.", 409);
        var metadata = JsonSerializer.Deserialize<EditionMetadata>(definition.ApprovedMetadata!, CatalogService.Json)!;
        if (!Compatible(candidate, metadata)) throw new CatalogException("The edition conflicts with the submitted ISBN, format or publication kind.");
        candidate.EditionId = editionId;
        await ReleaseCopiesAsync(db, [candidate.Id], editionId, ct);
        db.Audit.Add(new() { ActorId = member, SubjectId = candidate.Id, Action = "spreadsheet.matched", Reason = $"Matched to approved edition {editionId}." });
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    public async Task<Proposal> SubmitAsync(Guid member, Guid id, CatalogEndpoints.Submission submission, CancellationToken ct)
    {
        await catalog.MemberAsync(member, ct);
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var candidate = await OpenAsync(id, ct);
        if (submission.Metadata is null || !Compatible(candidate, submission.Metadata))
            throw new CatalogException("Keep the submitted ISBN, format and publication kind.");
        if (candidate.Isbn.Length == 0 && !Same(candidate.Title, submission.Metadata.Title))
            throw new CatalogException("Keep the title from the spreadsheet row.", field: "title");
        if (submission.BaseVersion != 0 || submission.Supersedes.HasValue)
            throw new CatalogException("Submit a new edition for validation.");
        var editionId = candidate.EditionId;
        if (editionId == null && candidate.Isbn.Length > 0)
            editionId = await db.Definitions.Where(d => d.Isbn13 == candidate.Isbn).Select(d => (Guid?)d.Id).SingleOrDefaultAsync(ct);
        if (submission.EditionId.HasValue && submission.EditionId != editionId)
            throw new CatalogException("Use the matching edition for this queue item.");
        if (editionId.HasValue && await db.Proposals.AnyAsync(p => p.EditionId == editionId && p.State == ReviewState.Pending, ct))
            throw new CatalogException("An edition proposal is already awaiting review.", 409);
        var proposal = await catalog.AddProposalAsync(member, submission.Metadata, editionId, 0, submission.WorkId, null, ct);
        if (candidate.Isbn.Length == 0)
        {
            var resolved = JsonSerializer.Deserialize<EditionMetadata>(proposal.Metadata, CatalogService.Json)!;
            if (!SameAuthors(candidate.Authors, resolved.Authors))
                throw new CatalogException("Select the authors credited on the spreadsheet row.", field: "authors");
        }
        candidate.EditionId = proposal.EditionId;
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return proposal;
    }

    internal static async Task ReleaseForPublicationAsync(LibraryDatabase db, Definition edition, CancellationToken ct)
    {
        var title = Key(edition.Title);
        var candidates = await db.SpreadsheetCandidates.Where(c => (c.EditionId == edition.Id ||
                c.EditionId == null && (c.Isbn != "" && c.Isbn == edition.Isbn13 || c.Isbn == "" && c.Title.ToUpper() == title)) &&
                db.SpreadsheetCopies.Any(r => r.CandidateId == c.Id && !r.Delivered && r.RejectionReason == null)).ToListAsync(ct);
        foreach (var chunk in candidates.Chunk(200))
        {
            var options = await EditionsAsync(db, chunk, ct);
            var release = chunk.Where(c => Match(c, options)?.Definition.Id == edition.Id).ToArray();
            foreach (var candidate in release) candidate.EditionId = edition.Id;
            await ReleaseCopiesAsync(db, release.Select(c => c.Id).ToArray(), edition.Id, ct);
        }
    }

    private static async Task ReleaseCopiesAsync(LibraryDatabase db, Guid[] candidates, Guid editionId, CancellationToken ct)
    {
        if (candidates.Length == 0) return;
        var waiting = await db.SpreadsheetCopies.Where(r => candidates.Contains(r.CandidateId) && !r.Delivered && r.RejectionReason == null).ToListAsync(ct);
        foreach (var group in waiting.Chunk(200))
        {
            var ids = group.Select(r => r.SourceId).ToArray();
            var previous = (await db.ImportReceipts.Where(r => ids.Contains(r.SourceId)).Select(r => new { r.MemberId, Id = r.SourceId }).ToListAsync(ct)).ToHashSet();
            previous.UnionWith(await db.Copies.Where(x => ids.Contains(x.Id)).Select(x => new { x.MemberId, x.Id }).ToListAsync(ct));
            foreach (var item in group)
            {
                if (previous.Contains(new { item.MemberId, Id = item.SourceId })) item.Delivered = true;
                else Deliver(db, item, editionId);
            }
        }
    }
}
