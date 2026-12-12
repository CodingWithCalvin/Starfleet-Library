using System.Data;
using System.Text.Json;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.EntityFrameworkCore;
using StarfleetLibrary.Core;
using StarfleetLibrary.Server.Data;

namespace StarfleetLibrary.Server;

public static class CatalogWorkbookEndpoints
{
    private const string ContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
    private sealed record Issue(int Row, string Message);

    public static void Map(WebApplication app)
    {
        var routes = app.MapGroup("/api/admin/catalog-workbook").RequireAuthorization();
        routes.AddEndpointFilter(async (context, next) =>
        {
            var http = context.HttpContext;
            await http.RequestServices.GetRequiredService<CatalogService>().AdminAsync(AccountAuthentication.UserId(http.User), http.RequestAborted);
            return await next(context);
        });
        routes.MapGet("/template", async (LibraryDatabase db, CancellationToken ct) => Results.File(CatalogWorkbook.Write([], await ReferenceDirectory.ReadAsync(db, ct)), ContentType, "starfleet-catalog-template.xlsx"));
        routes.MapGet("/export", async (LibraryDatabase db, CancellationToken ct) =>
        {
            var editions = await db.Definitions.AsNoTracking().Where(d => d.Version > 0 && !d.Withdrawn)
                .OrderBy(d => d.Title).ThenBy(d => d.Id).ToListAsync(ct);
            return Results.File(CatalogWorkbook.Write(editions.Select(CatalogEndpoints.Edition), await ReferenceDirectory.ReadAsync(db, ct)), ContentType, "starfleet-catalog.xlsx");
        });
        routes.MapPost("/import", Import).RequireRateLimiting("write");
    }

    private static async Task<IResult> Import(HttpContext context, LibraryDatabase db, CatalogService catalog, CancellationToken ct)
    {
        if (context.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } size)
            size.MaxRequestBodySize = SpreadsheetReader.MaximumBytes;
        if (context.Request.ContentLength > SpreadsheetReader.MaximumBytes)
            throw new CatalogException("Choose an .xlsx workbook no larger than 5 MB.", 413);
        IReadOnlyList<CatalogWorkbookRow> rows;
        try { rows = await CatalogWorkbook.ReadAsync(context.Request.Body, ct, await ReferenceDirectory.ReadAsync(db, ct)); }
        catch (InvalidDataException error) { throw new CatalogException(error.Message); }

        var member = AccountAuthentication.UserId(context.User);
        var issues = new List<Issue>();
        int added = 0, revisions = 0, unchanged = 0;
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        await catalog.AdminAsync(member, ct);
        var references = await ReferenceDirectory.ReadAsync(db, ct);
        var index = await EditionIndex.LoadAsync(db, ct);
        foreach (var row in rows)
        {
            try
            {
                if (row.Error is not null) throw new CatalogException(row.Error);
                var match = index.Match(row);
                if (row.Version is { } expected && expected != match?.Version)
                    throw new CatalogException("The catalog version has changed. Export the latest edition before editing it.");
                if (match?.Withdrawn == true) throw new CatalogException("This edition has been withdrawn.");
                if (match is not null && row.WorkId is { } workId && workId != match.WorkId)
                    throw new CatalogException("The work ID does not belong to the matched edition.");
                var current = match?.ApprovedMetadata is null ? null : CatalogEndpoints.Edition(match).Metadata;
                if (match is null && !row.HasFormat) throw new CatalogException("Enter the format for a new edition.");
                var candidate = row.ApplyTo(current).Normalize(current);
                if (current is not null && candidate.SameContent(current.Normalize())) { unchanged++; continue; }
                if (match is not null && (current is null || index.Pending.Contains(match.Id)))
                    throw new CatalogException("A definition already exists for this edition. Check its review status before submitting changes.");

                var proposal = await catalog.AddProposalAsync(member, candidate, match?.Id, match?.Version ?? 0, row.WorkId, null, ct, references);
                index.Pending.Add(proposal.EditionId);
                var definition = match ?? await db.Definitions.FindAsync([proposal.EditionId], ct);
                index.Register(definition!, candidate);
                if (match is null) added++;
                else revisions++;
            }
            catch (CatalogException error) when (error.Status is 400 or 404 or 409)
            {
                issues.Add(new(row.Number, error.Message));
            }
        }
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return Results.Ok(new { added, revisions, unchanged, skipped = issues.Count, issues });
    }

    private sealed class EditionIndex
    {
        private readonly Dictionary<Guid, Definition> byId = [];
        private readonly Dictionary<string, Definition> byIsbn = [];
        private readonly Dictionary<string, HashSet<(Guid Id, string Publisher)>> byPublisherId = new(StringComparer.OrdinalIgnoreCase);
        internal HashSet<Guid> Pending { get; } = [];

        internal static async Task<EditionIndex> LoadAsync(LibraryDatabase db, CancellationToken ct)
        {
            var index = new EditionIndex();
            foreach (var definition in await db.Definitions.AsNoTracking().ToListAsync(ct))
                index.Register(definition, definition.ApprovedMetadata is null ? null : CatalogEndpoints.Edition(definition).Metadata);
            // An unpublished definition can be identified only by metadata on its proposals.
            var proposals = await db.Proposals.AsNoTracking().Where(p => p.State == ReviewState.Pending ||
                db.Definitions.Any(d => d.Id == p.EditionId && d.Version == 0))
                .Select(p => new { p.EditionId, p.Metadata, p.State }).ToListAsync(ct);
            foreach (var proposal in proposals)
            {
                if (proposal.State == ReviewState.Pending) index.Pending.Add(proposal.EditionId);
                index.Register(index.byId[proposal.EditionId], JsonSerializer.Deserialize<EditionMetadata>(proposal.Metadata, CatalogService.Json));
            }
            return index;
        }

        internal void Register(Definition definition, EditionMetadata? metadata)
        {
            byId[definition.Id] = definition;
            if (definition.Isbn13 is not null) byIsbn[definition.Isbn13] = definition;
            if (metadata is null || string.IsNullOrWhiteSpace(metadata.PublisherIdentifier)) return;
            var key = metadata.PublisherIdentifier.Trim();
            if (!byPublisherId.TryGetValue(key, out var matches)) byPublisherId[key] = matches = [];
            matches.Add((definition.Id, PublisherNames.Standardize(metadata.Publisher).ToUpperInvariant()));
        }

        internal Definition? Match(CatalogWorkbookRow row)
        {
            Definition? match = null;
            if (row.EditionId is { } id && !byId.TryGetValue(id, out match))
                throw new CatalogException("Edition ID does not exist in this catalog.");
            var isbn = IsbnUtility.Canonical(row.Metadata.Isbn);
            if (isbn is not null)
            {
                var byNumber = byIsbn.GetValueOrDefault(isbn);
                if (match is not null && match.Id != byNumber?.Id) throw new CatalogException("ISBN and edition ID do not match.");
                match = byNumber;
            }
            var publisherId = row.Metadata.PublisherIdentifier.Trim();
            if (publisherId.Length == 0 || !byPublisherId.TryGetValue(publisherId, out var matches)) return match;
            var publisher = PublisherNames.Standardize(row.Metadata.Publisher).ToUpperInvariant();
            var candidates = matches.Where(m => publisher.Length == 0 || publisher == m.Publisher).Select(m => m.Id).Distinct().ToArray();
            if (match is not null && (candidates.Length == 0 || candidates.Contains(match.Id))) return match;
            if (match is not null) throw new CatalogException("The publisher identifier belongs to another edition.");
            if (candidates.Length > 1) throw new CatalogException("The publisher identifier matches multiple editions. Enter the edition ID.");
            if (candidates.Length != 0 && isbn is not null) throw new CatalogException("The ISBN and publisher identifier identify different editions.");
            return candidates.Length == 0 ? null : byId[candidates[0]];
        }
    }
}
