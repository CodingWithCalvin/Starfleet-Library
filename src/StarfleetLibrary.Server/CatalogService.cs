using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using StarfleetLibrary.Core;
using StarfleetLibrary.Server.Data;

namespace StarfleetLibrary.Server;

public sealed class CatalogException(string message, int status = 400, string? field = null) : Exception(message)
{
    public CatalogException(ValidationIssue issue) : this(issue.Message, field: issue.Field) { }
    public string? Field { get; } = field;
    public int Status { get; } = status;
}

public sealed record AdminApproval(string? Reason = null, bool? ConfirmsLicense = null, bool? ConfirmsMetadata = null,
    bool? ConfirmsWorkLink = null, bool? ConfirmsWorkCover = null)
{
    // Installed clients can still submit the checklist. An empty request approves directly.
    internal bool HasChecklist => ConfirmsLicense.HasValue || ConfirmsMetadata.HasValue || ConfirmsWorkLink.HasValue || ConfirmsWorkCover.HasValue;
}

public sealed class CatalogService(LibraryDatabase db)
{
    public const int RequiredApprovals = 3;
    private const string AdminApprovalEvent = "proposal.admin-approved";
    private const string BootstrapApprovalPrefix = "Initial import administrator approval: ";
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<Proposal> SubmitAsync(Guid memberId, EditionMetadata metadata, Guid? editionId = null,
        long baseVersion = 0, Guid? workId = null, Guid? supersedes = null, CancellationToken ct = default)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var proposal = await AddProposalAsync(memberId, metadata, editionId, baseVersion, workId, supersedes, ct);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return proposal;
    }

    internal async Task<Proposal> AddProposalAsync(Guid memberId, EditionMetadata metadata, Guid? editionId,
        long baseVersion, Guid? workId, Guid? supersedes, CancellationToken ct, CatalogReferenceData? references = null)
    {
        await MemberAsync(memberId, ct);
        var definition = editionId is { } id
            ? await db.Definitions.SingleOrDefaultAsync(x => x.Id == id, ct) ?? throw new CatalogException("Edition not found.", 404)
            : null;
        var approved = definition?.ApprovedMetadata is { } stored ? JsonSerializer.Deserialize<EditionMetadata>(stored, Json) : null;
        references ??= await ReferenceDirectory.ReadAsync(db, ct);
        if (metadata.Validate(approved, references) is { } error) throw new CatalogException(error);
        var isbn = IsbnUtility.Canonical(metadata.Isbn);
        var previous = approved;
        if (metadata.CoverAssetId is { } asset && !await CoverStorage.CanUseAsync(db, asset, memberId, ct))
            throw new CatalogException("Upload a cover or choose an existing catalog cover before submitting.", field: "coverAssetId");
        Proposal? replaced = null;
        EditionMetadata? pendingBase = null;
        if (supersedes is { } replacedId)
        {
            if (definition is null) throw new CatalogException("A new definition cannot replace an existing revision.");
            replaced = await db.Proposals.Include(x => x.WorkLink).Include(x => x.WorkCover).SingleOrDefaultAsync(x => x.Id == replacedId && x.SubmitterId == memberId && x.EditionId == definition.Id, ct)
                ?? throw new CatalogException("Submission not found.", 404);
            if (replaced.State != ReviewState.Pending) throw new CatalogException("Only a pending submission can be replaced.", 409);
            if (replaced.WorkLink is not null) throw new CatalogException("An edition link cannot be replaced with a metadata correction.", 409);
            if (replaced.WorkCover is not null) throw new CatalogException("A group cover choice cannot be replaced with a metadata correction.", 409);
            pendingBase = JsonSerializer.Deserialize<EditionMetadata>(replaced.Metadata, Json);
        }
        metadata = await AuthorDirectory.ResolveAsync(db, metadata, pendingBase ?? approved, ct);
        if (definition is not null)
        {
            if (definition.Withdrawn || definition.Version != baseVersion) throw new CatalogException("This definition changed. Reload it before proposing an edit.", 409);
            if (workId is not null && definition.WorkId != workId)
                throw new CatalogException("Propose an edition link to change this edition's work.", field: "workId");
            previous ??= JsonSerializer.Deserialize<EditionMetadata>(await db.Proposals.Where(x => x.EditionId == definition.Id)
                .OrderBy(x => x.SubmittedAt).Select(x => x.Metadata).FirstAsync(ct), Json)!;
            if (previous.Format != metadata.Format || previous.Kind != metadata.Kind || previous.Isbn != (isbn ?? ""))
                throw new CatalogException("A different ISBN, format or publication kind needs a separate edition. It cannot change existing owners' copies.");
        }
        else
        {
            if (baseVersion != 0 || supersedes is not null) throw new CatalogException("A new definition cannot replace an existing revision.");
            if (isbn is not null && await db.Definitions.AnyAsync(x => x.Isbn13 == isbn, ct))
                throw new CatalogException("This ISBN already has a definition or pending submission. Review that edition instead.", 409, field: "isbn");
            var title = metadata.Title.Trim();
            var work = workId is { } linked
                ? await db.Works.FindAsync([linked], ct) ?? throw new CatalogException("Work not found.", 404, field: "workId")
                : new Work { Title = title };
            if (workId is not null)
            {
                var reference = await db.Definitions.FirstOrDefaultAsync(x => x.WorkId == work.Id && x.Version > 0 && !x.Withdrawn, ct)
                    ?? throw new CatalogException("Choose a work with an approved, available edition.", field: "workId");
                if (JsonSerializer.Deserialize<EditionMetadata>(reference.ApprovedMetadata!, Json)!.Kind != metadata.Kind)
                    throw new CatalogException("Books and comics must belong to separate works.", field: "workId");
            }
            if (workId is null) db.Works.Add(work);
            definition = new Definition { WorkId = work.Id, Isbn13 = isbn, Title = title };
            db.Definitions.Add(definition);
        }
        if (replaced is not null) replaced.State = ReviewState.Superseded;
        metadata = metadata.Normalize(pendingBase ?? previous);
        var proposal = new Proposal
        {
            EditionId = definition.Id, SubmitterId = memberId, BaseVersion = baseVersion,
            BaseMetadata = baseVersion > 0 ? definition.ApprovedMetadata : null,
            Metadata = JsonSerializer.Serialize(metadata, Json), CoverAssetId = metadata.CoverAssetId
        };
        db.Proposals.Add(proposal);
        Audit(memberId, proposal.Id, "proposal.submitted", "Submitted for independent review.");
        return proposal;
    }

    public async Task<Proposal> ProposeLinkAsync(Guid memberId, Guid sourceId, long sourceVersion, Guid targetId,
        long targetVersion, Guid? coverEditionId, long? coverVersion, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        await MemberAsync(memberId, ct);
        if (targetId == Guid.Empty || sourceId == targetId)
            throw new CatalogException("Choose another approved edition of this work.", field: "targetEditionId");
        var source = await db.Definitions.FindAsync([sourceId], ct) ?? throw new CatalogException("Source edition not found.", 404);
        var target = await db.Definitions.FindAsync([targetId], ct) ?? throw new CatalogException("Target edition not found.", 404, "targetEditionId");
        if (source.Version == 0 || source.ApprovedMetadata is null || source.Withdrawn || source.Version != sourceVersion ||
            target.Version == 0 || target.ApprovedMetadata is null || target.Withdrawn || target.Version != targetVersion)
            throw new CatalogException("An edition has changed or is unavailable. Reload both editions before proposing a link.", 409);
        if (source.WorkId == target.WorkId) throw new CatalogException("These editions already share a work.", 409, "targetEditionId");
        if (CatalogEndpoints.Edition(source).Metadata.Kind != CatalogEndpoints.Edition(target).Metadata.Kind)
            throw new CatalogException("Books and comics must belong to separate works.", field: "targetEditionId");
        var duplicates = await db.Proposals.AsNoTracking().Include(p => p.WorkLink).Include(p => p.WorkCover).Where(p => p.EditionId == sourceId && p.BaseVersion == sourceVersion &&
            p.State == ReviewState.Pending && p.WorkLink != null && p.WorkLink.TargetWorkId == target.WorkId &&
            db.Definitions.Any(d => d.Id == p.WorkLink.TargetEditionId && d.WorkId == target.WorkId &&
                d.Version == p.WorkLink.TargetVersion && !d.Withdrawn)).ToArrayAsync(ct);
        foreach (var other in duplicates)
            if (other.WorkCover is null || await WorkCovers.IsCurrentAsync(db, other, source, ct))
                throw new CatalogException("A link to this work is already awaiting review.", 409);
        var proposal = new Proposal
        {
            EditionId = source.Id, SubmitterId = memberId, BaseVersion = source.Version, Metadata = source.ApprovedMetadata,
            CoverAssetId = source.CoverAssetId, WorkLink = new EditionWorkLink
            {
                SourceWorkId = source.WorkId, TargetEditionId = target.Id, TargetWorkId = target.WorkId,
                TargetVersion = target.Version, TargetMetadata = target.ApprovedMetadata
            }
        };
        if (coverEditionId is { } selected)
        {
            if (selected != source.Id && selected != target.Id)
                throw new CatalogException("Choose the source or target edition's cover for this link.", field: "coverEditionId");
            var candidate = selected == source.Id ? source : target;
            proposal.WorkCover = await WorkCovers.SnapshotAsync(db, target.WorkId, candidate, coverVersion ?? candidate.Version, false, ct);
        }
        else if (coverVersion.HasValue) throw new CatalogException("Choose a cover edition.", field: "coverEditionId");
        db.Proposals.Add(proposal);
        Audit(memberId, proposal.Id, "proposal.submitted", "Submitted an edition link for independent review.");
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return proposal;
    }

    public async Task<Proposal> ProposeCoverAsync(Guid memberId, Guid sourceId, long baseVersion, Guid coverEditionId, long coverVersion, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        await MemberAsync(memberId, ct);
        var source = await db.Definitions.FindAsync([sourceId], ct) ?? throw new CatalogException("Source edition not found.", 404);
        if (source.Withdrawn || source.Version != baseVersion || source.Version == 0 || source.ApprovedMetadata is null)
            throw new CatalogException("This edition changed or is unavailable. Reload it before choosing a cover.", 409);
        var candidate = await db.Definitions.FindAsync([coverEditionId], ct) ?? throw new CatalogException("Cover edition not found.", 404, "coverEditionId");
        if (candidate.WorkId != source.WorkId)
            throw new CatalogException("Choose a cover from an edition of the same work.", field: "coverEditionId");
        var choice = await WorkCovers.SnapshotAsync(db, source.WorkId, candidate, coverVersion, true, ct);
        if (await db.Proposals.AnyAsync(p => p.State == ReviewState.Pending && p.WorkLink == null && p.WorkCover != null &&
            p.WorkCover.WorkId == choice.WorkId && p.WorkCover.CoverEditionId == candidate.Id &&
            p.WorkCover.CoverVersion == coverVersion && p.WorkCover.PreferenceVersion == choice.PreferenceVersion &&
            p.WorkCover.PreviousAssetId == choice.PreviousAssetId &&
            db.Definitions.Any(d => d.Id == p.EditionId && d.Version == p.BaseVersion && d.WorkId == choice.WorkId && !d.Withdrawn), ct))
            throw new CatalogException("This group cover is already awaiting review.", 409);
        var proposal = new Proposal { EditionId = source.Id, SubmitterId = memberId, BaseVersion = source.Version,
            Metadata = source.ApprovedMetadata, CoverAssetId = source.CoverAssetId, WorkCover = choice };
        db.Proposals.Add(proposal);
        Audit(memberId, proposal.Id, "proposal.submitted", "Submitted a group cover choice for independent review.");
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return proposal;
    }

    public async Task<Proposal> ReviewAsync(Guid memberId, Guid proposalId, bool approve, bool confirmsLicense,
        bool confirmsMetadata, string? comment, bool confirmsWorkLink, bool confirmsWorkCover, CancellationToken ct)
    {
        await MemberAsync(memberId, ct);
        if (comment is { Length: > 2000 }) throw new CatalogException("Keep the review comment within 2,000 characters.", field: "comment");
        if (!approve && string.IsNullOrWhiteSpace(comment))
            throw new CatalogException("Explain the requested correction (up to 2,000 characters).", field: "comment");
        if (approve && (!confirmsLicense || !confirmsMetadata)) throw new CatalogException("Verify the official Star Trek license evidence and edition metadata before approving.", field: !confirmsLicense ? "confirmsLicense" : "confirmsMetadata");
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var proposal = await db.Proposals.Include(p => p.WorkLink).Include(p => p.WorkCover).SingleOrDefaultAsync(p => p.Id == proposalId, ct)
            ?? throw new CatalogException("Submission not found.", 404);
        if (proposal.SubmitterId == memberId) throw new CatalogException("You cannot approve your own submission.", 403);
        var definition = await PendingDefinitionAsync(proposal, ct);
        if (approve) CheckWorkConfirmations(proposal, confirmsWorkLink, confirmsWorkCover);
        var review = await db.Reviews.FindAsync([proposalId, memberId], ct);
        if (review is null) { review = new Review { ProposalId = proposalId, MemberId = memberId }; db.Reviews.Add(review); }
        review.Approve = approve; review.Comment = comment?.Trim() ?? ""; review.ReviewedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        await db.SaveChangesAsync(ct);
        var approvals = await db.Reviews.CountAsync(x => x.ProposalId == proposalId && x.Approve && !db.Members.Any(m => m.Id == x.MemberId && m.Suspended), ct);
        if (approve && approvals >= RequiredApprovals)
            await PublishAsync(definition, proposal, ct, proposal.WorkLink is null && proposal.WorkCover is null ? null : memberId);
        Audit(memberId, proposalId, approve ? "review.approved" : "review.correction-requested", review.Comment);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return proposal;
    }

    public async Task ApproveAsAdminAsync(Guid memberId, Guid proposalId, AdminApproval approval, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        await AdminAsync(memberId, ct);
        if (approval.HasChecklist && (approval.ConfirmsLicense != true || approval.ConfirmsMetadata != true))
            throw new CatalogException("Verify the official Star Trek license evidence and edition metadata before approving.",
                field: approval.ConfirmsLicense != true ? "confirmsLicense" : "confirmsMetadata");
        if (approval.Reason is { Length: > 2000 }) throw new CatalogException("Keep the approval note within 2,000 characters.", field: "reason");
        var proposal = await db.Proposals.Include(p => p.WorkLink).Include(p => p.WorkCover).SingleOrDefaultAsync(p => p.Id == proposalId, ct)
            ?? throw new CatalogException("Submission not found.", 404);
        var definition = await PendingDefinitionAsync(proposal, ct);
        if (approval.HasChecklist) CheckWorkConfirmations(proposal, approval.ConfirmsWorkLink == true, approval.ConfirmsWorkCover == true);
        Audit(memberId, proposalId, AdminApprovalEvent, approval.Reason?.Trim() ?? "");
        await PublishAsync(definition, proposal, ct, memberId,
            $"Revision {definition.Version + 1} approved by an administrator.");
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    private async Task<Definition> PendingDefinitionAsync(Proposal proposal, CancellationToken ct)
    {
        if (proposal.State != ReviewState.Pending) throw new CatalogException("This submission is no longer awaiting review.", 409);
        var definition = await db.Definitions.SingleAsync(x => x.Id == proposal.EditionId, ct);
        if (definition.Version != proposal.BaseVersion || definition.Withdrawn)
            throw new CatalogException("This submission is stale. Submit a new revision for review.", 409);
        if (proposal.WorkLink is { } link && !await LinkIsCurrentAsync(db, definition, proposal.BaseVersion, link, ct))
            throw new CatalogException("An edition in this link has changed or is unavailable. Propose a new link.", 409);
        if (proposal.WorkCover is not null && !await WorkCovers.IsCurrentAsync(db, proposal, definition, ct))
            throw new CatalogException("The group cover or edition has changed. Propose a new cover choice.", 409);
        return definition;
    }

    internal static async Task<bool> LinkIsCurrentAsync(LibraryDatabase db, Definition source, long baseVersion, EditionWorkLink link, CancellationToken ct)
    {
        if (source.Withdrawn || source.Version != baseVersion || source.WorkId != link.SourceWorkId) return false;
        return await db.Definitions.AnyAsync(d => d.Id == link.TargetEditionId && d.WorkId == link.TargetWorkId &&
            d.Version == link.TargetVersion && !d.Withdrawn, ct);
    }

    private static void CheckWorkConfirmations(Proposal proposal, bool confirmsLink, bool confirmsCover)
    {
        if (proposal.WorkLink is not null && !confirmsLink)
            throw new CatalogException("Confirm that these are two editions of the same book or comic.", field: "confirmsWorkLink");
        if (proposal.WorkCover is not null && !confirmsCover)
            throw new CatalogException("Confirm the proposed group cover.", field: "confirmsWorkCover");
    }

    public async Task<CollectionCopy> SaveCopyAsync(Guid memberId, CollectionCopy copy, CancellationToken ct = default)
    {
        await MemberAsync(memberId, ct);
        if (copy.Validate() is { } error) throw new CatalogException(error);
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var saved = await db.Copies.FindAsync([memberId, copy.Id], ct);
        if ((saved?.Revision ?? 0) != copy.Revision) throw new CatalogException("This copy changed. Reload it before saving.", 409);
        if (saved is not null && saved.EditionId != copy.EditionId) throw new CatalogException("An existing copy cannot silently change editions.");
        if (copy.Deleted && saved is null) throw new CatalogException("Copy not found.", 404);
        var metadata = await db.Definitions.Where(x => x.Id == copy.EditionId && x.Version > 0 && (!x.Withdrawn || saved != null))
            .Select(x => x.ApprovedMetadata).SingleOrDefaultAsync(ct);
        if (metadata is null)
            throw new CatalogException("Only approved, available definitions can be added to a collection or wishlist.", 409);
        var previous = saved is null ? null : JsonSerializer.Deserialize<CollectionCopy>(saved.Data, Json);
        var condition = copy.ConditionSpecified ? copy.Condition : previous?.Condition;
        if (copy.Ownership == OwnershipStatus.Wishlist && previous?.Ownership == OwnershipStatus.Owned)
            condition = null;
        if (condition is not null && (copy.Ownership != OwnershipStatus.Owned ||
            JsonSerializer.Deserialize<EditionMetadata>(metadata, Json)!.Format is not (BookFormat.Paperback or BookFormat.Hardcover)))
            throw new CatalogException("Condition applies to an owned paperback or hardcover copy.", field: "condition");
        var next = copy with { Revision = copy.Revision + 1, Condition = condition };
        if (saved is null) { saved = new PersonalCopy { MemberId = memberId, Id = copy.Id, EditionId = copy.EditionId }; db.Copies.Add(saved); }
        saved.Revision = next.Revision; saved.Data = JsonSerializer.Serialize(next, Json);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return next;
    }

    public async Task<BootstrapImport> BeginBootstrapAsync(Guid memberId, CancellationToken ct = default)
    {
        await AdminAsync(memberId, ct);
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (await db.BootstrapImports.AnyAsync(ct)) throw new CatalogException("The initial catalog import has already been started. It cannot be reopened.", 409);
        var batch = new BootstrapImport { StartedBy = memberId };
        db.BootstrapImports.Add(batch); Audit(memberId, batch.Id, "bootstrap.opened", "One-time initial catalog import.");
        await db.SaveChangesAsync(ct); await transaction.CommitAsync(ct); return batch;
    }

    public async Task MarkBootstrapAsync(Guid memberId, Guid batchId, Guid proposalId, CancellationToken ct = default)
    {
        await AdminAsync(memberId, ct);
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var batch = await db.BootstrapImports.FindAsync([batchId], ct);
        var proposal = await db.Proposals.FindAsync([proposalId], ct);
        if (batch is null || batch.ClosedAt is not null) throw new CatalogException("The initial catalog import is closed.", 409);
        if (proposal is null || proposal.SubmitterId != memberId || proposal.BaseVersion != 0 || proposal.State != ReviewState.Pending ||
            await db.Definitions.AnyAsync(x => x.Id == proposal.EditionId && x.Version != 0, ct))
            throw new CatalogException("Only the administrator's new, unpublished initial definitions can join this import.", 409);
        proposal.BootstrapImportId = batchId; Audit(memberId, proposalId, "bootstrap.staged", batchId.ToString());
        await db.SaveChangesAsync(ct); await transaction.CommitAsync(ct);
    }

    public async Task ApproveBootstrapAsync(Guid memberId, Guid proposalId, string reason, CancellationToken ct = default)
    {
        await AdminAsync(memberId, ct);
        if (string.IsNullOrWhiteSpace(reason) || reason.Length > 2000) throw new CatalogException("Record why the initial definition and its license evidence were approved.", field: "reason");
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var proposal = await db.Proposals.FindAsync([proposalId], ct) ?? throw new CatalogException("Submission not found.", 404);
        var definition = await db.Definitions.SingleAsync(x => x.Id == proposal.EditionId, ct);
        if (proposal.State != ReviewState.Pending || proposal.BaseVersion != 0 || definition.Version != 0 || definition.Withdrawn ||
            proposal.BootstrapImportId is not { } batchId || !await db.BootstrapImports.AnyAsync(x => x.Id == batchId && x.ClosedAt == null, ct))
            throw new CatalogException("This is not a new definition in the open initial import. It needs community approval.", 409);
        await PublishAsync(definition, proposal, ct, memberId, BootstrapApprovalPrefix + reason.Trim());
        await db.SaveChangesAsync(ct); await transaction.CommitAsync(ct);
    }

    public async Task CloseBootstrapAsync(Guid memberId, Guid batchId, CancellationToken ct = default)
    {
        await AdminAsync(memberId, ct);
        var batch = await db.BootstrapImports.FindAsync([batchId], ct) ?? throw new CatalogException("Import not found.", 404);
        if (batch.ClosedAt is not null) return;
        batch.ClosedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        Audit(memberId, batchId, "bootstrap.closed", "Initial import approval exception permanently closed.");
        await db.SaveChangesAsync(ct);
    }

    internal async Task AdminAsync(Guid memberId, CancellationToken ct)
    {
        var member = await MemberAsync(memberId, ct);
        if (!member.IsAdmin && !member.IsOwner) throw new CatalogException("Administrator access required.", 403);
    }

    public async Task<Member> MemberAsync(Guid memberId, CancellationToken ct = default)
    {
        var member = await db.Members.AsNoTracking().SingleOrDefaultAsync(x => x.Id == memberId, ct);
        return member is { Suspended: false } ? member : throw new CatalogException("Sign in to an active account.", 401);
    }

    private async Task PublishAsync(Definition definition, Proposal proposal, CancellationToken ct, Guid? actor = null, string? reason = null)
    {
        if (proposal.WorkLink is { } link)
        {
            await WorkCovers.LeaveWorkAsync(db, definition, ct);
            definition.WorkId = link.TargetWorkId;
            Audit(actor ?? proposal.SubmitterId, proposal.Id, "definition.work-linked",
                $"Edition {definition.Id} moved from work {link.SourceWorkId} to work {link.TargetWorkId} with edition {link.TargetEditionId} (version {link.TargetVersion}).");
        }
        if (proposal.WorkCover is { } cover)
        {
            await WorkCovers.ApplyAsync(db, cover, ct);
            Audit(actor ?? proposal.SubmitterId, proposal.Id, "work.cover-selected",
                $"Work {cover.WorkId} now features the cover of edition {cover.CoverEditionId} (version {cover.CoverVersion}).");
        }
        if (proposal.WorkLink is not null || proposal.WorkCover is not null)
        {
            definition.Version++;
            proposal.State = ReviewState.Approved;
            return;
        }
        // A pending revision created before snapshots existed still has its exact base at publication.
        if (proposal.BaseVersion > 0)
            proposal.BaseMetadata ??= definition.ApprovedMetadata;
        EditionMetadata? metadata;
        try { metadata = JsonSerializer.Deserialize<EditionMetadata>(proposal.Metadata, Json); }
        catch (JsonException) { throw new CatalogException("The submission contains invalid edition metadata."); }
        if (metadata is null) throw new CatalogException("Edition metadata is required.");
        var approved = definition.ApprovedMetadata is { } stored ? JsonSerializer.Deserialize<EditionMetadata>(stored, Json) : null;
        if (metadata.Validate(approved, await ReferenceDirectory.ReadAsync(db, ct)) is { } error) throw new CatalogException(error);
        var publisher = PublisherDirectory.Resolve(metadata.Publisher, await PublisherDirectory.ApprovedNamesAsync(db, ct));
        var published = await AuthorDirectory.ResolveAsync(db, metadata, approved, ct, historical: metadata.AuthorIds is null or { Length: 0 });
        await AuthorDirectory.PublishCreditsAsync(db, definition.Id, published.AuthorIds!, ct);
        definition.Version++;
        published = published with { Publisher = publisher };
        if (published.SameContent(metadata)) definition.ApprovedMetadata = proposal.Metadata;
        else
        {
            var data = System.Text.Json.Nodes.JsonNode.Parse(proposal.Metadata)!.AsObject();
            data["publisher"] = published.Publisher;
            data["authors"] = published.Authors;
            data["authorIds"] = JsonSerializer.SerializeToNode(published.AuthorIds);
            definition.ApprovedMetadata = data.ToJsonString();
        }
        definition.Title = metadata.Title;
        definition.CoverAssetId = metadata.CoverAssetId;
        definition.Isbn13 = IsbnUtility.Canonical(metadata.Isbn); proposal.State = ReviewState.Approved;
        Audit(actor ?? proposal.SubmitterId, proposal.Id, "definition.published", reason ?? $"Revision {definition.Version}; {RequiredApprovals} independent approvals.");
        // Persist the new revision inside the approval transaction so matching sees it.
        await db.SaveChangesAsync(ct);
        await SpreadsheetImports.ReleaseForPublicationAsync(db, definition, ct);
    }

    private void Audit(Guid actor, Guid subject, string action, string reason) =>
        db.Audit.Add(new() { ActorId = actor, SubjectId = subject, Action = action, Reason = reason });

    internal static async Task<Dictionary<Guid, string>> ApprovalSourcesAsync(LibraryDatabase db, Guid[] approvedIds, CancellationToken ct)
    {
        if (approvedIds.Length == 0) return [];
        var sources = approvedIds.ToDictionary(id => id, _ => "community");
        var exceptions = await db.Audit.AsNoTracking().Where(a => approvedIds.Contains(a.SubjectId) &&
            (a.Action == AdminApprovalEvent || a.Action == "definition.published" && a.Reason.StartsWith(BootstrapApprovalPrefix)))
            .Select(a => new { a.SubjectId, a.Action }).ToListAsync(ct);
        foreach (var entry in exceptions)
            sources[entry.SubjectId] = entry.Action == AdminApprovalEvent ? "administrator" : "initialImport";
        return sources;
    }
}
