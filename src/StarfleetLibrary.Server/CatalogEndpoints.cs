using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using StarfleetLibrary.Core;
using StarfleetLibrary.Server.Data;

namespace StarfleetLibrary.Server;

public static class CatalogEndpoints
{
    public static void Map(WebApplication app)
    {
        app.MapGet("/api/catalog", async (string? q, int? skip, LibraryDatabase db) =>
        {
            var query = db.Definitions.AsNoTracking().Where(x => x.Version > 0 && !x.Withdrawn);
            var text = q?.Trim() ?? "";
            if (text.Length > 200) return Results.BadRequest(new { error = "Search is too long." });
            var isbn = IsbnUtility.Canonical(text);
            if (text.Length > 0) query = query.Where(x => x.Title.Contains(text) || x.Isbn13 == isbn && isbn != null);
            var total = await query.CountAsync();
            var rows = await query.OrderBy(x => x.Title).ThenBy(x => x.Id).Skip(Math.Max(0, skip ?? 0)).Take(100).ToArrayAsync();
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
            var rows = await query.OrderByDescending(x => x.SubmittedAt).Take(200).ToArrayAsync();
            var ids = rows.Select(x => x.Id).ToArray();
            var votes = await db.Reviews.AsNoTracking().Where(x => ids.Contains(x.ProposalId)).ToArrayAsync();
            return Results.Ok(rows.Select(x => new CatalogProposal(x.Id, x.EditionId, x.SubmitterId, x.BaseVersion,
                JsonSerializer.Deserialize<EditionMetadata>(x.Metadata, CatalogService.Json)!, x.State,
                votes.Count(v => v.ProposalId == x.Id && v.Approve), CatalogService.RequiredApprovals,
                DateTimeOffset.FromUnixTimeMilliseconds(x.SubmittedAt))));
        }).RequireAuthorization();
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
                request.ConfirmsLicense, request.ConfirmsMetadata, request.Comment, context.RequestAborted);
            return Results.Ok(new { proposal.Id, proposal.State });
        }).RequireAuthorization().RequireRateLimiting("write");
    }

    public static CatalogEdition Edition(Definition definition) => new(definition.Id, definition.WorkId, definition.Version,
        JsonSerializer.Deserialize<EditionMetadata>(definition.ApprovedMetadata!, CatalogService.Json)!);
    public sealed record Submission(EditionMetadata Metadata, Guid? EditionId, long BaseVersion, Guid? WorkId, Guid? Supersedes);
    public sealed record ReviewRequest(bool Approve, bool ConfirmsLicense, bool ConfirmsMetadata, string Comment);
    public sealed record BootstrapApproval(string Reason);
}
