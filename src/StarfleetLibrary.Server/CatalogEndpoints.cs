using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using StarfleetLibrary.Core;
using StarfleetLibrary.Server.Data;

namespace StarfleetLibrary.Server;

public static class CatalogEndpoints
{
    public static void Map(WebApplication app)
    {
        AuthorDirectory.Map(app);
        app.MapGet("/api/scan", BookScanner.Lookup);
        app.MapGet("/api/scan/other-editions", BookScanner.OtherEditions).RequireAuthorization().RequireRateLimiting("write");
        app.MapGet("/api/lookup/title", CatalogTitleLookup.Search).RequireAuthorization().RequireRateLimiting("write");
        app.MapGet("/api/lookup/{isbn}", async (string isbn, ISBNLookup lookup, HttpContext context) =>
        {
            if (!IsbnUtility.IsValid(isbn)) return Results.BadRequest(new { field = "isbn", error = "Enter a valid ISBN-10 or ISBN-13." });
            try
            {
                var result = await lookup.FindEditionAsync(isbn, context.RequestAborted);
                var book = result.Book;
                return Results.Ok(new { book.Title, authors = CatalogAuthors.Standardize(book.Authors), book.Isbn, publisher = PublisherNames.Standardize(book.Publisher), book.PublicationYear, book.PageCount,
                    book.Series, book.BookNumber, book.CoverUrl, result.SuggestedFormat, result.OfficialSourceUrl, result.MetadataSource });
            }
            catch (IsbnNotFoundException error) { return Results.NotFound(new { error = error.Message }); }
        }).RequireAuthorization().RequireRateLimiting("write");
        app.MapGet("/api/catalog/publishers", async (LibraryDatabase db, CancellationToken ct) =>
            Results.Ok(new { publishers = await PublisherDirectory.ApprovedNamesAsync(db, ct), aliases = PublisherNames.Aliases,
                labels = PublisherNames.PickerLabels }));
        app.MapGet("/api/catalog/incomplete", IncompleteCatalog.List).RequireAuthorization();
        app.MapGet("/api/catalog/shopping", async (LibraryDatabase db, CancellationToken ct) =>
        {
            // Match an entire run across formats without fetching each page of full definitions.
            var rows = await LinkedEditions.Available(db).OrderBy(d => d.Title).ThenBy(d => d.Id).ToArrayAsync(ct);
            var editions = await WorkCovers.EditionsAsync(db, rows, ct);
            return Results.Ok(new
            {
                editions = editions.Select(e =>
                {
                    var m = e.Metadata;
                    return new
                    {
                        e.Id, e.WorkId, e.Version, e.FeaturedCoverAssetId,
                        metadata = new
                        {
                            m.Title, m.Authors, m.AuthorIds, m.Isbn, m.PublisherIdentifier, m.Publisher, m.PublicationYear, m.Edition,
                            m.Format, m.Series, m.BookNumber, m.Kind, m.PublicationType, m.IsYoungAdult, m.IsRelaunch,
                            m.StoryArcId, m.StoryArcPart, m.CoverAssetId
                        }
                    };
                })
            });
        }).RequireAuthorization();
        app.MapGet("/api/catalog", async (string? q, int? skip, LibraryDatabase db, CancellationToken ct) =>
        {
            var query = LinkedEditions.Available(db);
            var text = q?.Trim() ?? "";
            if (text.Length > 200) return Results.BadRequest(new { error = "Search is too long." });
            var (total, page) = await CatalogSearch.PageAsync(db, query, text, skip, ct);
            var rows = await page.ToArrayAsync(ct);
            return Results.Ok(new { total, editions = await LinkedEditions.CatalogPageAsync(db, rows, ct) });
        });
        app.MapGet("/api/catalog/{id:guid}", async (Guid id, LibraryDatabase db, CancellationToken ct) =>
        {
            var definition = await LinkedEditions.Available(db).SingleOrDefaultAsync(x => x.Id == id, ct);
            return definition is null ? Results.NotFound() : Results.Ok((await LinkedEditions.CatalogPageAsync(db, [definition], ct)).Single());
        });
        app.MapGet("/api/catalog/{id:guid}/linked-editions", LinkedEditions.List);
        app.MapGet("/api/catalog/{id:guid}/cover-options", async (Guid id, LibraryDatabase db, CancellationToken ct) =>
        {
            var workId = await db.Definitions.AsNoTracking().Where(d => d.Id == id && d.Version > 0 && !d.Withdrawn)
                .Select(d => (Guid?)d.WorkId).SingleOrDefaultAsync(ct);
            if (workId is null) return Results.NotFound();
            var rows = await db.Definitions.AsNoTracking().Where(d => d.WorkId == workId && d.Version > 0 && !d.Withdrawn &&
                d.ApprovedMetadata != null && d.CoverAssetId != null).OrderBy(d => d.Title).ThenBy(d => d.Id).ToArrayAsync(ct);
            var editions = await WorkCovers.EditionsAsync(db, rows, ct);
            return Results.Ok(new { editions, featuredCoverAssetId = editions.FirstOrDefault()?.FeaturedCoverAssetId });
        });
        app.MapGet("/api/collection", async (HttpContext context, LibraryDatabase db) =>
        {
            var memberId = AccountAuthentication.UserId(context.User);
            var copies = await db.Copies.AsNoTracking().Where(x => x.MemberId == memberId).OrderBy(x => x.Id).ToArrayAsync();
            var definitions = await db.Definitions.AsNoTracking().Where(x => db.Copies.Any(c => c.MemberId == memberId && c.EditionId == x.Id)).ToArrayAsync();
            return Results.Ok(new { copies = copies.Select(x => JsonSerializer.Deserialize<CollectionCopy>(x.Data, CatalogService.Json)),
                editions = await WorkCovers.EditionsAsync(db, definitions.Where(x => x.ApprovedMetadata is not null), context.RequestAborted),
                withdrawn = definitions.Where(x => x.Withdrawn).Select(x => x.Id) });
        }).RequireAuthorization();
        app.MapPost("/api/collection", async (CollectionCopy copy, HttpContext context, CatalogService catalog) =>
            Results.Ok(await catalog.SaveCopyAsync(AccountAuthentication.UserId(context.User), copy, context.RequestAborted)))
            .RequireAuthorization().RequireRateLimiting("write");
        app.MapGet("/api/proposals/review-count", async (HttpContext context, LibraryDatabase db, CancellationToken ct) =>
        {
            var viewer = AccountAuthentication.UserId(context.User);
            var pending = db.Proposals.Where(p => p.State == ReviewState.Pending);
            // Count a linked import through its pending proposal only, even if the viewer cannot vote.
            var queued = SpreadsheetImports.OpenCandidates(db).Where(c => !pending.Any(p => p.EditionId == c.EditionId));
            var result = await db.Members.Where(m => m.Id == viewer && !m.Suspended)
                .Select(m => new
                {
                    count = queued.Count() + pending.Count(p => m.IsAdmin || m.IsOwner ||
                        (p.SubmitterId != m.Id && !db.Reviews.Any(r => r.ProposalId == p.Id && r.MemberId == m.Id)))
                }).SingleOrDefaultAsync(ct);
            return result is null ? Results.Unauthorized() : Results.Ok(result);
        }).RequireAuthorization();
        app.MapGet("/api/proposals", async (bool? mine, HttpContext context, LibraryDatabase db) =>
        {
            var user = AccountAuthentication.UserId(context.User);
            var query = db.Proposals.AsNoTracking();
            query = mine == true ? query.Where(x => x.SubmitterId == user) : query.Where(x => x.State == ReviewState.Pending);
            var rows = await query.OrderByDescending(x => x.SubmittedAt).Take(200)
                .Select(x => new { x.Id, x.EditionId, x.SubmitterId, x.BaseVersion, x.Metadata, x.State, x.SubmittedAt,
                    TargetEditionId = x.WorkLink == null ? (Guid?)null : x.WorkLink.TargetEditionId,
                    CoverEditionId = x.WorkCover == null ? (Guid?)null : x.WorkCover.CoverEditionId }).ToArrayAsync();
            var ids = rows.Select(x => x.Id).ToArray();
            var sources = await CatalogService.ApprovalSourcesAsync(db, rows.Where(p => p.State == ReviewState.Approved).Select(p => p.Id).ToArray(), context.RequestAborted);
            var votes = await db.Reviews.AsNoTracking().Where(x => ids.Contains(x.ProposalId) && !db.Members.IgnoreQueryFilters().Any(m => m.Id == x.MemberId && m.Suspended)).ToArrayAsync();
            return Results.Ok(rows.Select(x => new CatalogProposal(x.Id, x.EditionId, x.SubmitterId, x.BaseVersion,
                JsonSerializer.Deserialize<EditionMetadata>(x.Metadata, CatalogService.Json)!, x.State,
                votes.Count(v => v.ProposalId == x.Id && v.Approve), CatalogService.RequiredApprovals,
                DateTimeOffset.FromUnixTimeMilliseconds(x.SubmittedAt), sources.GetValueOrDefault(x.Id), x.TargetEditionId, x.CoverEditionId)));
        }).RequireAuthorization();
        app.MapGet("/api/proposals/{id:guid}", async (Guid id, HttpContext context, LibraryDatabase db, CancellationToken ct) =>
        {
            var proposal = await db.Proposals.AsNoTracking().Include(p => p.WorkLink).Include(p => p.WorkCover).SingleOrDefaultAsync(x => x.Id == id);
            if (proposal is null) return Results.NotFound();
            var definition = await db.Definitions.AsNoTracking().SingleAsync(x => x.Id == proposal.EditionId);
            var reviews = await (from review in db.Reviews.AsNoTracking()
                join member in db.Members.IgnoreQueryFilters() on review.MemberId equals member.Id
                where review.ProposalId == id && !member.Suspended
                select new { review.MemberId, member.DisplayName, review.Approve, review.Comment, review.ReviewedAt }).ToArrayAsync(ct);
            var avatars = await ProfileEndpoints.VisibleAvatarUrls(db, AccountAuthentication.UserId(context.User), reviews.Select(r => r.MemberId), ct);
            var related = await db.Definitions.AsNoTracking().Where(x => x.WorkId == definition.WorkId && x.Id != definition.Id && x.Version > 0 && !x.Withdrawn).Take(50).ToArrayAsync();
            var sources = await CatalogService.ApprovalSourcesAsync(db, proposal.State == ReviewState.Approved ? [id] : [], ct);
            var featured = (await WorkCovers.ResolveAsync(db, [definition.WorkId], ct)).GetValueOrDefault(definition.WorkId);
            WorkLinkDetails? workLink = null;
            if (proposal.WorkLink is { } link)
            {
                var target = new CatalogEdition(link.TargetEditionId, link.TargetWorkId, link.TargetVersion,
                    JsonSerializer.Deserialize<EditionMetadata>(link.TargetMetadata, CatalogService.Json)!);
                var stale = proposal.State == ReviewState.Pending && !await CatalogService.LinkIsCurrentAsync(db, definition, proposal.BaseVersion, link, ct);
                workLink = new(target, link.TargetWorkId, link.TargetVersion, link.SourceWorkId, stale);
            }
            WorkCoverDetails? workCover = null;
            if (proposal.WorkCover is { } choice)
            {
                var chosen = new CatalogEdition(choice.CoverEditionId, choice.CoverWorkId, choice.CoverVersion,
                    JsonSerializer.Deserialize<EditionMetadata>(choice.CoverMetadata, CatalogService.Json)!);
                var stale = proposal.State == ReviewState.Pending && !await WorkCovers.IsCurrentAsync(db, proposal, definition, ct);
                workCover = new(chosen, choice.PreviousAssetId, stale);
            }
            return Results.Ok(new ProposalDetails(proposal.Id, proposal.SubmitterId, proposal.EditionId, proposal.BaseVersion, proposal.State, definition.WorkId,
                definition.Withdrawn, sources.GetValueOrDefault(id), related.Select(d => Edition(d) with { FeaturedCoverAssetId = featured }),
                JsonSerializer.Deserialize<EditionMetadata>(proposal.Metadata, CatalogService.Json)!,
                definition.ApprovedMetadata is null ? null : Edition(definition) with { FeaturedCoverAssetId = featured },
                reviews.Select(r => new ProposalReview(r.MemberId, SharingEndpoints.DisplayName(r.DisplayName),
                    avatars.GetValueOrDefault(r.MemberId), r.Approve, r.Comment, r.ReviewedAt)),
                await db.Audit.Where(x => x.SubjectId == id && x.Action == "proposal.rejected").Select(x => new ProposalDecision(x.Reason, x.CreatedAt)).ToArrayAsync(ct),
                workLink, workCover, await BaseMetadataAsync(db, proposal, definition, ct)));
        }).RequireAuthorization();
        app.MapPost("/api/catalog/{id:guid}/link-proposals", async (Guid id, LinkRequest request, HttpContext context, CatalogService catalog, CancellationToken ct) =>
        {
            var proposal = await catalog.ProposeLinkAsync(AccountAuthentication.UserId(context.User), id, request.BaseVersion,
                request.TargetEditionId, request.TargetVersion, request.CoverEditionId, request.CoverVersion, ct);
            return Results.Ok(new { proposal.Id, proposal.EditionId, proposal.State });
        }).RequireAuthorization().RequireRateLimiting("write");
        app.MapPost("/api/catalog/{id:guid}/cover-proposals", async (Guid id, CoverRequest request, HttpContext context, CatalogService catalog, CancellationToken ct) =>
        {
            var proposal = await catalog.ProposeCoverAsync(AccountAuthentication.UserId(context.User), id, request.BaseVersion, request.CoverEditionId, request.CoverVersion, ct);
            return Results.Ok(new { proposal.Id, proposal.EditionId, proposal.State });
        }).RequireAuthorization().RequireRateLimiting("write");
        app.MapPost("/api/proposals", async (Submission request, HttpContext context, CatalogService catalog) =>
        {
            if (request.Metadata is null) return Results.BadRequest(new { error = "Edition metadata is required." });
            var proposal = await catalog.SubmitAsync(AccountAuthentication.UserId(context.User), request.Metadata, request.EditionId,
                request.BaseVersion, request.WorkId, request.Supersedes, context.RequestAborted);
            return Results.Ok(new { proposal.Id, proposal.EditionId, proposal.State });
        }).RequireAuthorization().RequireRateLimiting("write");
        app.MapPost("/api/bootstrap", async (HttpContext context, CatalogService catalog) =>
            Results.Ok(await catalog.BeginBootstrapAsync(AccountAuthentication.UserId(context.User)))).RequireAuthorization();
        app.MapPost("/api/bootstrap/{batchId:guid}/stage/{proposalId:guid}", async (Guid batchId, Guid proposalId, HttpContext context, CatalogService catalog) =>
        {
            await catalog.MarkBootstrapAsync(AccountAuthentication.UserId(context.User), batchId, proposalId); return Results.NoContent();
        }).RequireAuthorization();
        app.MapPost("/api/bootstrap/approve/{proposalId:guid}", async (Guid proposalId, BootstrapApproval request, HttpContext context, CatalogService catalog) =>
        {
            await catalog.ApproveBootstrapAsync(AccountAuthentication.UserId(context.User), proposalId, request.Reason); return Results.NoContent();
        }).RequireAuthorization();
        app.MapPost("/api/bootstrap/{batchId:guid}/close", async (Guid batchId, HttpContext context, CatalogService catalog) =>
        {
            await catalog.CloseBootstrapAsync(AccountAuthentication.UserId(context.User), batchId); return Results.NoContent();
        }).RequireAuthorization();
        app.MapPost("/api/proposals/{id:guid}/review", async (Guid id, ReviewRequest request, HttpContext context, CatalogService catalog) =>
        {
            var proposal = await catalog.ReviewAsync(AccountAuthentication.UserId(context.User), id, request.Approve,
                request.ConfirmsLicense, request.ConfirmsMetadata, request.Comment, request.ConfirmsWorkLink, request.ConfirmsWorkCover, context.RequestAborted);
            return Results.Ok(new { proposal.Id, proposal.State });
        }).RequireAuthorization().RequireRateLimiting("write");
    }

    private static async Task<EditionMetadata?> BaseMetadataAsync(LibraryDatabase db, Proposal proposal, Definition definition, CancellationToken ct)
    {
        if (proposal.BaseVersion == 0 || proposal.WorkLink is not null || proposal.WorkCover is not null) return null;
        var exact = proposal.BaseMetadata ?? (definition.Version == proposal.BaseVersion ? definition.ApprovedMetadata : null);
        if (exact is not null) return ReadSnapshot(exact);

        var prior = await db.Proposals.AsNoTracking()
            .Where(p => p.EditionId == proposal.EditionId && p.State == ReviewState.Approved && p.BaseVersion == proposal.BaseVersion - 1)
            .Select(p => new { p.Metadata, GroupOnly = p.WorkLink != null || p.WorkCover != null }).Take(2).ToArrayAsync(ct);
        if (prior.Length != 1) return null;
        var snapshot = ReadSnapshot(prior[0].Metadata);
        if (snapshot is null || prior[0].GroupOnly) return snapshot;

        // A regular approval could adopt an earlier publisher's casing. Only a fixed canonical
        // spelling is independent of the directory at publication. Legacy proposals may also
        // predate other publication normalization, so do not silently apply it to old values.
        return PublisherNames.Aliases.Values.Contains(snapshot.Publisher, StringComparer.Ordinal) &&
            ApprovedMetadata(prior[0].Metadata).SameContent(snapshot) ? snapshot : null;
    }

    private static EditionMetadata? ReadSnapshot(string json)
    {
        try { return JsonSerializer.Deserialize<EditionMetadata>(json, CatalogService.Json); }
        catch (JsonException) { return null; }
    }

    public static CatalogEdition Edition(Definition definition) => new(definition.Id, definition.WorkId, definition.Version,
        ApprovedMetadata(definition.ApprovedMetadata!));

    internal static EditionMetadata ApprovedMetadata(string json)
    {
        var metadata = JsonSerializer.Deserialize<EditionMetadata>(json, CatalogService.Json)!;
        return metadata with { Publisher = PublisherNames.Standardize(metadata.Publisher), Authors = CatalogAuthors.Standardize(metadata.Authors) };
    }
    public sealed record Submission(EditionMetadata Metadata, Guid? EditionId, long BaseVersion, Guid? WorkId, Guid? Supersedes);
    public sealed record ReviewRequest(bool Approve, bool ConfirmsLicense, bool ConfirmsMetadata, string? Comment, bool ConfirmsWorkLink = false, bool ConfirmsWorkCover = false);
    public sealed record LinkRequest(long BaseVersion, Guid TargetEditionId, long TargetVersion, Guid? CoverEditionId = null, long? CoverVersion = null);
    public sealed record CoverRequest(long BaseVersion, Guid CoverEditionId, long CoverVersion);
    private sealed record WorkLinkDetails(CatalogEdition TargetEdition, Guid TargetWorkId, long TargetVersion, Guid SourceWorkId, bool Stale);
    private sealed record WorkCoverDetails(CatalogEdition Edition, string? PreviousAssetId, bool Stale);
    private sealed record ProposalReview(Guid MemberId, string DisplayName, string? AvatarUrl, bool Approve, string Comment, long ReviewedAt);
    private sealed record ProposalDecision(string Reason, long CreatedAt);
    private sealed record ProposalDetails(Guid Id, Guid SubmitterId, Guid EditionId, long BaseVersion, ReviewState State, Guid WorkId,
        bool Withdrawn, string? ApprovalSource, IEnumerable<CatalogEdition> RelatedEditions, EditionMetadata Metadata, CatalogEdition? Current,
        IEnumerable<ProposalReview> Reviews, IEnumerable<ProposalDecision> Decisions,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] WorkLinkDetails? WorkLink,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] WorkCoverDetails? WorkCover, EditionMetadata? BaseMetadata);
    public sealed record BootstrapApproval(string Reason);
}
