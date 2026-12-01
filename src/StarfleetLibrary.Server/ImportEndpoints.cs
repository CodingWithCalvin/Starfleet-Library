using Microsoft.AspNetCore.Http.Features;
using Microsoft.EntityFrameworkCore;
using StarfleetLibrary.Core;
using StarfleetLibrary.Server.Data;

namespace StarfleetLibrary.Server;

public static class ImportEndpoints
{
    public static void Map(WebApplication app)
    {
        var routes = app.MapGroup("/api/imports").RequireAuthorization();
        routes.MapGet("/", async (HttpContext context, LibraryDatabase db) => Results.Ok(await db.Imports.AsNoTracking()
            .Where(x => x.MemberId == AccountAuthentication.UserId(context.User)).OrderByDescending(x => x.CreatedAt)
            .Select(x => new { x.Id, x.CreatedAt }).ToArrayAsync()));
        routes.MapPost("/", async (HttpContext context, ImportService imports) =>
        {
            if (context.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } size) size.MaxRequestBodySize = CatalogTransfer.MaximumArchiveBytes;
            var batch = await imports.UploadAsync(AccountAuthentication.UserId(context.User), context.Request.Body, context.RequestAborted);
            return Results.Ok(new { batch.Id });
        }).RequireRateLimiting("write");
        routes.MapGet("/{id:guid}", async (Guid id, HttpContext context, ImportService imports) =>
            Results.Ok(await imports.PreviewAsync(AccountAuthentication.UserId(context.User), id, context.RequestAborted)));
        routes.MapPost("/{id:guid}/select/{sourceId:guid}", async (Guid id, Guid sourceId, Match request, HttpContext context, ImportService imports) =>
        {
            await imports.SelectAsync(AccountAuthentication.UserId(context.User), id, sourceId, request.EditionId, context.RequestAborted); return Results.NoContent();
        }).RequireRateLimiting("write");
        routes.MapPost("/{id:guid}/submit/{sourceId:guid}", async (Guid id, Guid sourceId, CatalogEndpoints.Submission request, HttpContext context, ImportService imports) =>
        {
            var proposal = await imports.SubmitAsync(AccountAuthentication.UserId(context.User), id, sourceId, request, context.RequestAborted);
            return Results.Ok(new { proposal.Id, proposal.EditionId, proposal.State });
        }).RequireRateLimiting("write");
        routes.MapPost("/{id:guid}/commit", async (Guid id, Selection request, HttpContext context, ImportService imports) =>
            Results.Ok(new { imported = await imports.CommitAsync(AccountAuthentication.UserId(context.User), id, request.SourceIds, context.RequestAborted) })).RequireRateLimiting("write");
        routes.MapDelete("/{id:guid}", async (Guid id, HttpContext context, ImportService imports, LibraryDatabase db) =>
        {
            var batch = await imports.BatchAsync(AccountAuthentication.UserId(context.User), id, context.RequestAborted);
            await using var transaction = await db.Database.BeginTransactionAsync();
            await db.ImportSelections.Where(x => x.ImportId == id).ExecuteDeleteAsync(); db.Imports.Remove(batch);
            await db.SaveChangesAsync(); await transaction.CommitAsync(); return Results.NoContent();
        }).RequireRateLimiting("write");
    }
    public sealed record Match(Guid EditionId);
    public sealed record Selection(Guid[] SourceIds);
}
