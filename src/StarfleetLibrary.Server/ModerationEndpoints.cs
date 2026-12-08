using System.Data;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using StarfleetLibrary.Core;
using StarfleetLibrary.Server.Data;

namespace StarfleetLibrary.Server;

public static class ModerationEndpoints
{
    public static void Map(WebApplication app)
    {
        app.MapGet("/api/catalog/{id:guid}/history", async (Guid id, HttpContext context, LibraryDatabase db, CancellationToken ct) =>
        {
            if (!await db.Definitions.AnyAsync(x => x.Id == id && x.Version > 0 && !x.Withdrawn)) return Results.NotFound();
            var rows = await (from p in db.Proposals.AsNoTracking() join member in db.Members.IgnoreQueryFilters() on p.SubmitterId equals member.Id
                where p.EditionId == id && p.State == ReviewState.Approved orderby p.BaseVersion descending
                select new { p.Id, p.BaseVersion, p.Metadata, p.SubmittedAt, p.SubmitterId, member.DisplayName,
                    TargetEditionId = p.WorkLink == null ? (Guid?)null : p.WorkLink.TargetEditionId,
                    CoverEditionId = p.WorkCover == null ? (Guid?)null : p.WorkCover.CoverEditionId }).ToArrayAsync(ct);
            var avatars = await ProfileEndpoints.VisibleAvatarUrls(db, AccountAuthentication.UserId(context.User), rows.Select(p => p.SubmitterId), ct);
            var sources = await CatalogService.ApprovalSourcesAsync(db, rows.Select(p => p.Id).ToArray(), ct);
            return Results.Ok(rows.Select(p => new { p.Id, p.TargetEditionId, p.CoverEditionId, version = p.BaseVersion + 1, metadata = JsonSerializer.Deserialize<EditionMetadata>(p.Metadata, CatalogService.Json),
                submittedAt = DateTimeOffset.FromUnixTimeMilliseconds(p.SubmittedAt), contributor = SharingEndpoints.DisplayName(p.DisplayName),
                avatarUrl = avatars.GetValueOrDefault(p.SubmitterId),
                approvalSource = sources[p.Id], initialImport = sources[p.Id] == "initialImport" }));
        });
        app.MapPost("/api/reports", async (ReportRequest request, HttpContext context, LibraryDatabase db) =>
        {
            Reason(request.Reason);
            var exists = request.IsProposal ? await db.Proposals.AnyAsync(x => x.Id == request.SubjectId) : await db.Definitions.AnyAsync(x => x.Id == request.SubjectId && x.Version > 0);
            if (!exists) return Results.NotFound();
            var user = AccountAuthentication.UserId(context.User);
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
            if (await db.Reports.AnyAsync(x => x.ReporterId == user && x.SubjectId == request.SubjectId && x.ClosedAt == null))
                return Results.Conflict(new { error = "Your report for this item is already awaiting review." });
            var report = new CatalogReport { ReporterId = user, SubjectId = request.SubjectId, IsProposal = request.IsProposal, Reason = request.Reason.Trim() };
            db.Reports.Add(report); await db.SaveChangesAsync(); await transaction.CommitAsync(); return Results.Ok(new { report.Id });
        }).RequireAuthorization().RequireRateLimiting("write");

        var admin = app.MapGroup("/api/admin").RequireAuthorization();
        admin.AddEndpointFilter(async (context, next) =>
        {
            var db = context.HttpContext.RequestServices.GetRequiredService<LibraryDatabase>();
            var member = await db.Members.FindAsync(AccountAuthentication.UserId(context.HttpContext.User));
            if (member is not { Suspended: false } || (!member.IsAdmin && !member.IsOwner)) return Results.Forbid();
            return await next(context);
        });
        admin.MapGet("/overview", async (LibraryDatabase db) => Results.Ok(new
        {
            approved = await db.Definitions.CountAsync(x => x.Version > 0 && !x.Withdrawn),
            pending = await db.Proposals.CountAsync(x => x.State == ReviewState.Pending),
            reports = await db.Reports.CountAsync(x => x.ClosedAt == null),
            bootstrap = await db.BootstrapImports.AsNoTracking().SingleOrDefaultAsync(),
            staged = await db.Proposals.AsNoTracking().Where(x => x.BootstrapImportId != null && x.State == ReviewState.Pending)
                .Select(x => new { x.Id, x.EditionId, x.Metadata }).ToArrayAsync()
        }));
        admin.MapGet("/reports", async (int? skip, LibraryDatabase db) => Results.Ok(await db.Reports.AsNoTracking()
            .Where(x => x.ClosedAt == null).OrderBy(x => x.CreatedAt).ThenBy(x => x.Id)
            .Skip(Math.Max(0, skip ?? 0)).Take(200).ToArrayAsync()));
        admin.MapPost("/reports/{id:guid}/resolve", async (Guid id, Decision request, HttpContext context, LibraryDatabase db) =>
        {
            Reason(request.Reason); var report = await db.Reports.FindAsync(id); if (report is null) return Results.NotFound();
            if (report.ClosedAt != null) return Results.Conflict(new { error = "This report has already been resolved." });
            report.ClosedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(); report.Resolution = request.Reason.Trim();
            Audit(db, context, id, "report.resolved", request.Reason); await db.SaveChangesAsync(); return Results.NoContent();
        });
        admin.MapGet("/definitions", async (LibraryDatabase db, string? q, int? skip, bool? includeMetadata, CancellationToken ct) =>
        {
            var query = db.Definitions.AsNoTracking(); var search = q?.Trim() ?? "";
            if (search.Length > 200) return Results.BadRequest();
            var (total, page) = await CatalogSearch.PageAsync(query, search, skip, ct);
            var catalogPage = page.Select(d => new { definition = d, snapshot = (string?)null, cover = (string?)null });
            if (includeMetadata == true)
                catalogPage = page.Select(d => new { definition = d, snapshot = d.ApprovedMetadata ?? db.Proposals
                    .Where(p => p.EditionId == d.Id && p.BaseVersion == d.Version)
                    .OrderByDescending(p => p.State == ReviewState.Pending).ThenByDescending(p => p.SubmittedAt).ThenBy(p => p.Id)
                    .Select(p => p.Metadata).FirstOrDefault(), cover = d.CoverAssetId });
            var rows = await (from item in catalogPage
                let x = item.definition
                select new { x.Id, x.WorkId, x.Title, x.Isbn13, x.Version, x.Withdrawn, item.snapshot, item.cover,
                    available = !x.Withdrawn && x.Version > 0 && x.ApprovedMetadata != null,
                    pendingProposalId = db.Proposals.Where(p => !x.Withdrawn && p.EditionId == x.Id && p.BaseVersion == x.Version && p.State == ReviewState.Pending)
                        .OrderByDescending(p => p.SubmittedAt).ThenBy(p => p.Id).Select(p => (Guid?)p.Id).FirstOrDefault() }).ToArrayAsync(ct);
            var counts = await LinkedEditions.CountsAsync(db, rows.Where(row => row.available).Select(row => row.WorkId), ct);
            var pendingIds = rows.Where(row => row.pendingProposalId.HasValue).Select(row => row.pendingProposalId!.Value).ToArray();
            var pending = await db.Proposals.AsNoTracking().Where(p => pendingIds.Contains(p.Id) && p.State == ReviewState.Pending)
                .Select(p => new { p.Id, TargetEditionId = p.WorkLink == null ? (Guid?)null : p.WorkLink.TargetEditionId,
                    CoverEditionId = p.WorkCover == null ? (Guid?)null : p.WorkCover.CoverEditionId }).ToDictionaryAsync(p => p.Id, ct);
            var covers = includeMetadata == true ? await WorkCovers.ResolveAsync(db, rows.Select(row => row.WorkId), ct) : null;
            return Results.Ok(new { total, items = rows.Select(row =>
            {
                var linkedEditionCount = row.available ? counts.GetValueOrDefault(row.WorkId) : 0;
                var pendingProposal = row.pendingProposalId is { } id ? pending.GetValueOrDefault(id) : null;
                if (covers is null)
                    return (object)new { row.Id, row.WorkId, row.Title, row.Isbn13, row.Version, row.Withdrawn,
                        linkedEditionCount, row.pendingProposalId, pendingProposal };
                object metadata = row.snapshot is { } json ? CatalogEndpoints.ApprovedMetadata(json) :
                    new { row.Title, isbn = row.Isbn13 ?? "", coverAssetId = row.cover };
                return new { row.Id, row.WorkId, row.Title, row.Isbn13, row.Version, row.Withdrawn, linkedEditionCount,
                    row.pendingProposalId, pendingProposal, metadata, featuredCoverAssetId = covers.GetValueOrDefault(row.WorkId) };
            }) });
        });
        admin.MapGet("/definitions/{id:guid}", async (Guid id, LibraryDatabase db, CancellationToken ct) =>
        {
            var definition = await db.Definitions.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id); if (definition is null) return Results.NotFound();
            if (definition.ApprovedMetadata is { } approved)
                definition.ApprovedMetadata = JsonSerializer.Serialize(CatalogEndpoints.ApprovedMetadata(approved), CatalogService.Json);
            var proposals = await db.Proposals.AsNoTracking().Where(x => x.EditionId == id).OrderByDescending(x => x.SubmittedAt)
                .Select(p => new { p.Id, p.EditionId, p.SubmitterId, p.BaseVersion, p.Metadata, p.State, p.SubmittedAt, p.BootstrapImportId, p.CoverAssetId,
                    TargetEditionId = p.WorkLink == null ? (Guid?)null : p.WorkLink.TargetEditionId,
                    CoverEditionId = p.WorkCover == null ? (Guid?)null : p.WorkCover.CoverEditionId }).ToArrayAsync();
            var ids = proposals.Select(x => x.Id).Append(id).ToArray();
            var linkedEditionCount = definition.Version > 0 && !definition.Withdrawn && definition.ApprovedMetadata != null
                ? await LinkedEditions.Available(db).CountAsync(d => d.WorkId == definition.WorkId, ct) : 0;
            return Results.Ok(new { definition, linkedEditionCount, proposals, audit = await db.Audit.AsNoTracking().Where(x => ids.Contains(x.SubjectId)).OrderByDescending(x => x.CreatedAt).Take(200).ToArrayAsync() });
        });
        admin.MapPost("/definitions/{id:guid}/availability", async (Guid id, Availability request, HttpContext context, LibraryDatabase db) =>
        {
            Reason(request.Reason);
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
            var definition = await db.Definitions.FindAsync(id); if (definition is null) return Results.NotFound();
            if (definition.Version == 0) return Results.Conflict(new { error = "Review the pending submission. Unapproved definitions cannot be made available here." });
            definition.Withdrawn = request.Withdrawn;
            Audit(db, context, id, request.Withdrawn ? "definition.withdrawn" : "definition.restored", request.Reason);
            await db.SaveChangesAsync(); await transaction.CommitAsync(); return Results.NoContent();
        });
        admin.MapPost("/proposals/{id:guid}/approve", async (Guid id, AdminApproval request, HttpContext context, CatalogService service, CancellationToken ct) =>
        {
            await service.ApproveAsAdminAsync(AccountAuthentication.UserId(context.User), id, request.Reason, request.ConfirmsLicense, request.ConfirmsMetadata, request.ConfirmsWorkLink, request.ConfirmsWorkCover, ct);
            return Results.NoContent();
        }).RequireRateLimiting("write");
        admin.MapPost("/proposals/{id:guid}/reject", async (Guid id, Decision request, HttpContext context, LibraryDatabase db) =>
        {
            Reason(request.Reason);
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
            var proposal = await db.Proposals.FindAsync(id); if (proposal is null) return Results.NotFound();
            if (proposal.State != ReviewState.Pending) return Results.Conflict(new { error = "Only a pending submission can be rejected." });
            proposal.State = ReviewState.Rejected; Audit(db, context, id, "proposal.rejected", request.Reason);
            await db.SaveChangesAsync(); await transaction.CommitAsync(); return Results.NoContent();
        });
        admin.MapGet("/members", ListMembers);
        admin.MapDelete("/members/{id:guid}", DeleteMember).RequireRateLimiting("write");
        admin.MapPost("/members/{id:guid}", async (Guid id, MemberAccess request, HttpContext context, LibraryDatabase db) =>
        {
            if (!await Owner(context, db)) return Results.Forbid(); Reason(request.Reason);
            var member = await db.Members.FindAsync(id); if (member is null) return Results.NotFound();
            if (member.IsOwner || member.Id == AccountAuthentication.UserId(context.User)) return Results.Conflict(new { error = "Owner access cannot be removed from this screen." });
            member.IsAdmin = request.IsAdmin; member.Suspended = request.Suspended; member.SecurityVersion++;
            Audit(db, context, id, "member.access-changed", $"Administrator={request.IsAdmin}; suspended={request.Suspended}. {request.Reason.Trim()}");
            await db.SaveChangesAsync(); return Results.NoContent();
        });
    }

    private static async Task<IResult> ListMembers(string? q, int? skip, HttpContext context, LibraryDatabase db, CancellationToken ct)
    {
        var search = q?.Trim().ToLowerInvariant() ?? "";
        if (search.Length > 254 || skip < 0)
            return Results.BadRequest(new { error = "Enter a search of up to 254 characters and a valid page." });

        var owner = await Owner(context, db);
        var query = db.Members.AsNoTracking().Select(member => new
        {
            member.Id, DisplayName = !owner && member.DisplayName.Contains("@") ? "Library member" : member.DisplayName,
            member.IsAdmin, member.IsOwner, member.Suspended,
            Email = owner ? db.PasswordAccounts.Where(account => account.MemberId == member.Id).Select(account => account.Email).SingleOrDefault() : null
        });
        if (search.Length > 0)
            query = query.Where(member => member.DisplayName.ToLower().Contains(search) || member.Email != null && member.Email.Contains(search));
        var total = await query.CountAsync(ct);
        var page = await query.OrderBy(member => member.DisplayName).ThenBy(member => member.Id).Skip(skip ?? 0).Take(50).ToArrayAsync(ct);
        var avatars = await ProfileEndpoints.VisibleAvatarUrls(db, AccountAuthentication.UserId(context.User), page.Select(m => m.Id), ct);
        return Results.Ok(new { total, items = page.Select(m => new { m.Id, m.DisplayName, m.IsAdmin, m.IsOwner, m.Suspended, m.Email,
            avatarUrl = avatars.GetValueOrDefault(m.Id) }) });
    }

    private static async Task<IResult> DeleteMember(Guid id, [FromBody] DeleteMemberRequest request, HttpContext context, LibraryDatabase db, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (!await Owner(context, db)) return Results.Forbid();
        var member = await db.Members.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct);
        if (member is null) return Results.NotFound();
        if (id == AccountAuthentication.UserId(context.User) || member.IsOwner || member.IsAdmin)
            return Results.Conflict(new { error = "Only ordinary member accounts can be deleted." });

        Reason(request.Reason);
        if (string.IsNullOrWhiteSpace(request.Confirmation))
            return Results.BadRequest(new { field = "confirmation", error = "Enter the account identifier to confirm deletion." });
        var email = await db.PasswordAccounts.Where(x => x.MemberId == id).Select(x => x.Email).SingleOrDefaultAsync(ct);
        var confirmed = email is null ? member.DisplayName == request.Confirmation.Trim() : email == PasswordAccount.NormalizeEmail(request.Confirmation);
        if (!confirmed) return Results.Conflict(new { field = "confirmation", error = "The confirmation does not match the selected account." });

        await AccountRemoval.DeleteAsync(db, member, email, ct);
        Audit(db, context, id, "member.deleted", request.Reason);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return Results.NoContent();
    }
    private static async Task<bool> Owner(HttpContext context, LibraryDatabase db) => await db.Members.AnyAsync(x => x.Id == AccountAuthentication.UserId(context.User) && x.IsOwner && !x.Suspended);
    private static void Reason(string? reason) { if (string.IsNullOrWhiteSpace(reason) || reason.Length > 2000) throw new CatalogException("Record a reason (up to 2,000 characters).", field: "reason"); }
    private static void Audit(LibraryDatabase db, HttpContext context, Guid subject, string action, string reason) => db.Audit.Add(new() { ActorId = AccountAuthentication.UserId(context.User), SubjectId = subject, Action = action, Reason = reason.Trim() });
    public sealed record ReportRequest(Guid SubjectId, bool IsProposal, string Reason);
    public sealed record Decision(string Reason);
    public sealed record AdminApproval(string? Reason, bool ConfirmsLicense, bool ConfirmsMetadata, bool ConfirmsWorkLink = false, bool ConfirmsWorkCover = false);
    public sealed record Availability(bool Withdrawn, string Reason);
    public sealed record MemberAccess(bool IsAdmin, bool Suspended, string Reason);
    public sealed record DeleteMemberRequest(string? Confirmation, string Reason);
}
