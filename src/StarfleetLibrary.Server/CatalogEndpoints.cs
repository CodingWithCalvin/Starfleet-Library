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
                return Results.Ok(new { book.Title, book.Authors, book.Isbn, book.Publisher, book.PublicationYear, book.PageCount,
                    book.Series, book.BookNumber, book.CoverUrl, result.SuggestedFormat, result.OfficialSourceUrl, result.MetadataSource });
            }
            catch (IsbnNotFoundException error) { return Results.NotFound(new { error = error.Message }); }
        }).RequireAuthorization().RequireRateLimiting("write");
        app.MapGet("/api/catalog", async (string? q, int? skip, LibraryDatabase db, CancellationToken ct) =>
        {
            var query = db.Definitions.AsNoTracking().Where(x => x.Version > 0 && !x.Withdrawn);
            var text = q?.Trim() ?? "";
            if (text.Length > 200) return Results.BadRequest(new { error = "Search is too long." });
            var (total, page) = await CatalogSearch.PageAsync(query, text, skip, ct);
            var rows = await page.ToArrayAsync(ct);
            return Results.Ok(new { total, editions = rows.Select(Edition) });
        });
        app.MapGet("/api/catalog/{id:guid}", async (Guid id, LibraryDatabase db) =>
        {
            var definition = await db.Definitions.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id && x.Version > 0 && !x.Withdrawn);
            return definition is null ? Results.NotFound() : Results.Ok(Edition(definition));
        });
        app.MapGet("/api/collection", async (HttpContext context, LibraryDatabase db) =>
        {
            var memberId = AccountAuthentication.UserId(context.User);
            var copies = await db.Copies.AsNoTracking().Where(x => x.MemberId == memberId).OrderBy(x => x.Id).ToArrayAsync();
            var definitions = await db.Definitions.AsNoTracking().Where(x => db.Copies.Any(c => c.MemberId == memberId && c.EditionId == x.Id)).ToArrayAsync();
            return Results.Ok(new { copies = copies.Select(x => JsonSerializer.Deserialize<CollectionCopy>(x.Data, CatalogService.Json)),
                editions = definitions.Where(x => x.ApprovedMetadata is not null).Select(Edition), withdrawn = definitions.Where(x => x.Withdrawn).Select(x => x.Id) });
        }).RequireAuthorization();
        app.MapPost("/api/collection", async (CollectionCopy copy, HttpContext context, CatalogService catalog) =>
            Results.Ok(await catalog.SaveCopyAsync(AccountAuthentication.UserId(context.User), copy, context.RequestAborted)))
            .RequireAuthorization().RequireRateLimiting("write");
        app.MapGet("/api/proposals", async (bool? mine, HttpContext context, LibraryDatabase db) =>
        {
            var user = AccountAuthentication.UserId(context.User);
            var query = db.Proposals.AsNoTracking();
            query = mine == true ? query.Where(x => x.SubmitterId == user) : query.Where(x => x.State == ReviewState.Pending);
            var rows = await query.OrderByDescending(x => x.SubmittedAt).Take(200)
                .Select(x => new { x.Id, x.EditionId, x.SubmitterId, x.BaseVersion, x.Metadata, x.State, x.SubmittedAt,
                    TargetEditionId = x.WorkLink == null ? (Guid?)null : x.WorkLink.TargetEditionId }).ToArrayAsync();
            var ids = rows.Select(x => x.Id).ToArray();
            var sources = await CatalogService.ApprovalSourcesAsync(db, rows.Where(p => p.State == ReviewState.Approved).Select(p => p.Id).ToArray(), context.RequestAborted);
            var votes = await db.Reviews.AsNoTracking().Where(x => ids.Contains(x.ProposalId) && !db.Members.IgnoreQueryFilters().Any(m => m.Id == x.MemberId && m.Suspended)).ToArrayAsync();
            return Results.Ok(rows.Select(x => new CatalogProposal(x.Id, x.EditionId, x.SubmitterId, x.BaseVersion,
                JsonSerializer.Deserialize<EditionMetadata>(x.Metadata, CatalogService.Json)!, x.State,
                votes.Count(v => v.ProposalId == x.Id && v.Approve), CatalogService.RequiredApprovals,
                DateTimeOffset.FromUnixTimeMilliseconds(x.SubmittedAt), sources.GetValueOrDefault(x.Id), x.TargetEditionId)));
        }).RequireAuthorization();
        app.MapGet("/api/proposals/{id:guid}", async (Guid id, HttpContext context, LibraryDatabase db, CancellationToken ct) =>
        {
            var proposal = await db.Proposals.AsNoTracking().Include(p => p.WorkLink).SingleOrDefaultAsync(x => x.Id == id);
            if (proposal is null) return Results.NotFound();
            var definition = await db.Definitions.AsNoTracking().SingleAsync(x => x.Id == proposal.EditionId);
            var reviews = await (from review in db.Reviews.AsNoTracking()
                join member in db.Members.IgnoreQueryFilters() on review.MemberId equals member.Id
                where review.ProposalId == id && !member.Suspended
                select new { review.MemberId, member.DisplayName, review.Approve, review.Comment, review.ReviewedAt }).ToArrayAsync(ct);
            var avatars = await ProfileEndpoints.VisibleAvatarUrls(db, AccountAuthentication.UserId(context.User), reviews.Select(r => r.MemberId), ct);
            var related = await db.Definitions.AsNoTracking().Where(x => x.WorkId == definition.WorkId && x.Id != definition.Id && x.Version > 0 && !x.Withdrawn).Take(50).ToArrayAsync();
            var sources = await CatalogService.ApprovalSourcesAsync(db, proposal.State == ReviewState.Approved ? [id] : [], ct);
            WorkLinkDetails? workLink = null;
            if (proposal.WorkLink is { } link)
            {
                var target = new CatalogEdition(link.TargetEditionId, link.TargetWorkId, link.TargetVersion,
                    JsonSerializer.Deserialize<EditionMetadata>(link.TargetMetadata, CatalogService.Json)!);
                var stale = proposal.State == ReviewState.Pending && !await CatalogService.LinkIsCurrentAsync(db, definition, proposal.BaseVersion, link, ct);
                workLink = new(target, link.TargetWorkId, link.TargetVersion, link.SourceWorkId, stale);
            }
            return Results.Ok(new ProposalDetails(proposal.Id, proposal.SubmitterId, proposal.EditionId, proposal.BaseVersion, proposal.State, definition.WorkId,
                definition.Withdrawn, sources.GetValueOrDefault(id), related.Select(Edition),
                JsonSerializer.Deserialize<EditionMetadata>(proposal.Metadata, CatalogService.Json)!,
                definition.ApprovedMetadata is null ? null : Edition(definition),
                reviews.Select(r => new ProposalReview(r.MemberId, SharingEndpoints.DisplayName(r.DisplayName),
                    avatars.GetValueOrDefault(r.MemberId), r.Approve, r.Comment, r.ReviewedAt)),
                await db.Audit.Where(x => x.SubjectId == id && x.Action == "proposal.rejected").Select(x => new ProposalDecision(x.Reason, x.CreatedAt)).ToArrayAsync(ct),
                workLink));
        }).RequireAuthorization();
        app.MapPost("/api/catalog/{id:guid}/link-proposals", async (Guid id, LinkRequest request, HttpContext context, CatalogService catalog, CancellationToken ct) =>
        {
            var proposal = await catalog.ProposeLinkAsync(AccountAuthentication.UserId(context.User), id, request.BaseVersion, request.TargetEditionId, request.TargetVersion, ct);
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
                request.ConfirmsLicense, request.ConfirmsMetadata, request.Comment, request.ConfirmsWorkLink, context.RequestAborted);
            return Results.Ok(new { proposal.Id, proposal.State });
        }).RequireAuthorization().RequireRateLimiting("write");
    }

    public static CatalogEdition Edition(Definition definition) => new(definition.Id, definition.WorkId, definition.Version,
        JsonSerializer.Deserialize<EditionMetadata>(definition.ApprovedMetadata!, CatalogService.Json)!);
    public sealed record Submission(EditionMetadata Metadata, Guid? EditionId, long BaseVersion, Guid? WorkId, Guid? Supersedes);
    public sealed record ReviewRequest(bool Approve, bool ConfirmsLicense, bool ConfirmsMetadata, string? Comment, bool ConfirmsWorkLink = false);
    public sealed record LinkRequest(long BaseVersion, Guid TargetEditionId, long TargetVersion);
    private sealed record WorkLinkDetails(CatalogEdition TargetEdition, Guid TargetWorkId, long TargetVersion, Guid SourceWorkId, bool Stale);
    private sealed record ProposalReview(Guid MemberId, string DisplayName, string? AvatarUrl, bool Approve, string Comment, long ReviewedAt);
    private sealed record ProposalDecision(string Reason, long CreatedAt);
    private sealed record ProposalDetails(Guid Id, Guid SubmitterId, Guid EditionId, long BaseVersion, ReviewState State, Guid WorkId,
        bool Withdrawn, string? ApprovalSource, IEnumerable<CatalogEdition> RelatedEditions, EditionMetadata Metadata, CatalogEdition? Current,
        IEnumerable<ProposalReview> Reviews, IEnumerable<ProposalDecision> Decisions,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] WorkLinkDetails? WorkLink);
    public sealed record BootstrapApproval(string Reason);
}
