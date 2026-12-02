using Microsoft.AspNetCore.Http.Features;

namespace StarfleetLibrary.Server;

public static class SpreadsheetImportEndpoints
{
    public sealed record EditionMatch(Guid EditionId);

    public static void Map(WebApplication app)
    {
        var routes = app.MapGroup("/api/spreadsheet-imports").RequireAuthorization();
        routes.MapPost("/", async (HttpContext context, SpreadsheetImports imports, CancellationToken ct) =>
        {
            if (context.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } size)
                size.MaxRequestBodySize = StarfleetLibrary.Core.SpreadsheetReader.MaximumBytes;
            if (context.Request.ContentLength > StarfleetLibrary.Core.SpreadsheetReader.MaximumBytes)
                return Results.Json(new { error = "Choose a workbook smaller than 5 MB." }, statusCode: StatusCodes.Status413PayloadTooLarge);
            var result = await imports.UploadAsync(AccountAuthentication.UserId(context.User), context.Request.Body, ct);
            return Results.Ok(result);
        }).RequireRateLimiting("write");
        routes.MapGet("/", async (HttpContext context, SpreadsheetImports imports, CancellationToken ct) =>
            Results.Ok(await imports.MineAsync(AccountAuthentication.UserId(context.User), ct)));
        routes.MapGet("/validation", async (HttpContext context, SpreadsheetImports imports, CancellationToken ct) =>
            Results.Ok(await imports.ValidationAsync(AccountAuthentication.UserId(context.User), ct)));
        routes.MapPost("/validation/{id:guid}/reject", async (Guid id, ModerationEndpoints.Decision decision, HttpContext context, SpreadsheetImports imports, CancellationToken ct) =>
        {
            await imports.RejectAsync(AccountAuthentication.UserId(context.User), id, decision.Reason, ct);
            return Results.NoContent();
        }).RequireRateLimiting("write");
        routes.MapPost("/validation/{id:guid}/match", async (Guid id, EditionMatch selection, HttpContext context, SpreadsheetImports imports, CancellationToken ct) =>
        {
            await imports.MatchAsync(AccountAuthentication.UserId(context.User), id, selection.EditionId, ct);
            return Results.NoContent();
        }).RequireRateLimiting("write");
        routes.MapPost("/validation/{id:guid}/submit", async (Guid id, CatalogEndpoints.Submission submission, HttpContext context, SpreadsheetImports imports, CancellationToken ct) =>
        {
            var proposal = await imports.SubmitAsync(AccountAuthentication.UserId(context.User), id, submission, ct);
            return Results.Ok(new { proposal.Id, proposal.EditionId, proposal.State });
        }).RequireRateLimiting("write");
    }
}
