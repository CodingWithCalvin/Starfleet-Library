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
        routes.MapPost("/", () => Results.Json(new { error = "Upload an Excel workbook on the Import collection page." }, statusCode: StatusCodes.Status410Gone));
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
