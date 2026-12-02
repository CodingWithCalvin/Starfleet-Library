using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using StarfleetLibrary.Core;
using StarfleetLibrary.Server.Data;

namespace StarfleetLibrary.Server;

public static class SharingEndpoints
{
    public sealed record FriendRequest(string? FriendCode);
    public sealed record PublicSharingRequest(bool? Enabled);

    public static void Map(WebApplication app)
    {
        var routes = app.MapGroup("/api/sharing").RequireAuthorization();
        routes.MapGet("", GetSettings);
        routes.MapPost("/requests", SendRequest).RequireRateLimiting("write");
        routes.MapPost("/relationships/{id:guid}/accept", AcceptRequest).RequireRateLimiting("write");
        routes.MapDelete("/relationships/{id:guid}", RemoveRelationship).RequireRateLimiting("write");
        routes.MapPut("/public", SetPublicSharing).RequireRateLimiting("write");
        routes.MapGet("/relationships/{id:guid}/collection", GetFriendCollection);
        app.MapGet("/api/public/collections/{token}", GetPublicCollection);
    }

    private static async Task<SharingProfile> GetProfile(LibraryDatabase db, Guid member, CancellationToken ct)
    {
        var profile = await db.SharingProfiles.AsNoTracking().SingleOrDefaultAsync(x => x.MemberId == member, ct);
        if (profile is not null) return profile;

        profile = new SharingProfile { MemberId = member, FriendCode = Convert.ToHexString(RandomNumberGenerator.GetBytes(10)) };
        db.SharingProfiles.Add(profile);
        try
        {
            await db.SaveChangesAsync(ct);
            return profile;
        }
        catch (DbUpdateException)
        {
            // Two devices can open sharing for the first time at the same moment.
            db.Entry(profile).State = EntityState.Detached;
            var existing = await db.SharingProfiles.AsNoTracking().SingleOrDefaultAsync(x => x.MemberId == member, ct);
            if (existing is null) throw;
            return existing;
        }
    }

    private static string DisplayName(string name) =>
        string.IsNullOrWhiteSpace(name) || name.Contains('@') ? "Library member" : name;

    private static IQueryable<Friendship> Relationships(LibraryDatabase db, Guid member) =>
        db.Friendships.AsNoTracking().Where(f => f.FirstMemberId == member || f.SecondMemberId == member);

    private static async Task<IResult> GetSettings(HttpContext ctx, LibraryDatabase db, CancellationToken ct)
    {
        var member = AccountAuthentication.UserId(ctx.User);
        var profile = await GetProfile(db, member, ct);
        var relationships = await (from f in Relationships(db, member)
                                   join peer in db.Members on (f.FirstMemberId == member ? f.SecondMemberId : f.FirstMemberId) equals peer.Id
                                   where !peer.Suspended
                                   orderby peer.DisplayName, f.Id
                                   select new { f.Id, peer.DisplayName, f.Accepted, Outgoing = f.FirstRequested == (f.FirstMemberId == member) }).ToArrayAsync(ct);
        return Results.Ok(new
        {
            friendCode = string.Join("-", Enumerable.Range(0, 5).Select(i => profile.FriendCode.Substring(i * 4, 4))),
            profile.PublicToken,
            relationships = relationships.Select(f => new { f.Id, displayName = DisplayName(f.DisplayName),
                status = f.Accepted ? "friends" : f.Outgoing ? "outgoing" : "incoming" })
        });
    }

    private static async Task<IResult> SendRequest(FriendRequest request, HttpContext ctx, LibraryDatabase db, CancellationToken ct)
    {
        if (request.FriendCode is not { Length: > 0 and <= 64 } input)
            return Results.BadRequest(new { error = "Enter a friend code." });
        var code = input.Replace("-", "").Replace(" ", "").Trim().ToUpperInvariant();
        if (code.Length != 20 || !code.All(char.IsAsciiHexDigit))
            return Results.BadRequest(new { error = "Enter the complete friend code." });

        var member = AccountAuthentication.UserId(ctx.User);
        var target = await (from profile in db.SharingProfiles
                            join peer in db.Members on profile.MemberId equals peer.Id
                            where profile.FriendCode == code && !peer.Suspended
                            select (Guid?)peer.Id).SingleOrDefaultAsync(ct);
        if (target is null) return Results.NotFound(new { error = "This friend code was not found." });
        if (target == member) return Results.BadRequest(new { error = "Enter another member's friend code." });

        // Store the same ordered pair regardless of which member sent the invitation.
        var firstRequested = member.CompareTo(target.Value) < 0;
        var first = firstRequested ? member : target.Value;
        var second = firstRequested ? target.Value : member;
        var pair = db.Friendships.AsNoTracking().Where(f => f.FirstMemberId == first && f.SecondMemberId == second);
        var existing = await pair.SingleOrDefaultAsync(ct);
        if (existing is null)
        {
            var pending = new Friendship { FirstMemberId = first, SecondMemberId = second, FirstRequested = firstRequested };
            db.Friendships.Add(pending);
            try
            {
                await db.SaveChangesAsync(ct);
                return Results.NoContent();
            }
            catch (DbUpdateException)
            {
                db.Entry(pending).State = EntityState.Detached;
                existing = await pair.SingleOrDefaultAsync(ct);
                if (existing is null) throw;
            }
        }
        return existing.Accepted || existing.FirstRequested == firstRequested ? Results.NoContent()
            : Results.Conflict(new { error = "This member has already sent you a request. Open your received requests to accept it." });
    }

    private static async Task<IResult> AcceptRequest(Guid id, HttpContext ctx, LibraryDatabase db, CancellationToken ct)
    {
        var member = AccountAuthentication.UserId(ctx.User);
        var incoming = Relationships(db, member).Where(f => f.Id == id && f.FirstRequested != (f.FirstMemberId == member)
            && db.Members.Any(m => m.Id == (f.FirstRequested ? f.FirstMemberId : f.SecondMemberId) && !m.Suspended));
        var found = await incoming.ExecuteUpdateAsync(set => set.SetProperty(f => f.Accepted, true), ct);
        return found == 1 ? Results.NoContent() : MissingRelationship();
    }

    private static async Task<IResult> RemoveRelationship(Guid id, HttpContext ctx, LibraryDatabase db, CancellationToken ct)
    {
        var member = AccountAuthentication.UserId(ctx.User);
        var found = await Relationships(db, member).Where(f => f.Id == id).ExecuteDeleteAsync(ct);
        return found == 1 ? Results.NoContent() : MissingRelationship();
    }

    private static IResult MissingRelationship() => Results.NotFound(new { error = "This friendship or request is unavailable." });

    private static async Task<IResult> SetPublicSharing(PublicSharingRequest request, HttpContext ctx, LibraryDatabase db, CancellationToken ct)
    {
        if (request.Enabled is null) return Results.BadRequest(new { error = "Choose whether to share your collection publicly." });
        var member = AccountAuthentication.UserId(ctx.User);
        await GetProfile(db, member, ct);
        var profile = db.SharingProfiles.Where(x => x.MemberId == member);
        if (!request.Enabled.Value)
        {
            await profile.ExecuteUpdateAsync(set => set.SetProperty(x => x.PublicToken, (string?)null), ct);
            return Results.Ok(new { publicToken = (string?)null });
        }

        var token = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
        await profile.Where(x => x.PublicToken == null).ExecuteUpdateAsync(set => set.SetProperty(x => x.PublicToken, token), ct);
        return Results.Ok(new { publicToken = await profile.Select(x => x.PublicToken).SingleAsync(ct) });
    }

    private static Task<IResult> GetFriendCollection(Guid id, HttpContext ctx, LibraryDatabase db, CancellationToken ct)
    {
        var member = AccountAuthentication.UserId(ctx.User);
        var owner = from f in Relationships(db, member)
                    join peer in db.Members on (f.FirstMemberId == member ? f.SecondMemberId : f.FirstMemberId) equals peer.Id
                    where f.Id == id && f.Accepted && !peer.Suspended
                    select peer;
        return ReadCollection(owner, db, ct);
    }

    private static Task<IResult> GetPublicCollection(string token, LibraryDatabase db, CancellationToken ct)
    {
        if (token.Length != 32 || !token.All(char.IsAsciiHexDigit)) return Task.FromResult(MissingCollection());
        var key = token.ToLowerInvariant();
        var owner = from p in db.SharingProfiles
                    join m in db.Members on p.MemberId equals m.Id
                    where p.PublicToken == key && !m.Suspended
                    select m;
        return ReadCollection(owner, db, ct);
    }

    private static IResult MissingCollection() => Results.NotFound(new { error = "This collection is unavailable." });

    private sealed class OwnedEditionCount
    {
        public Guid EditionId { get; init; }
        public int CopyCount { get; init; }
    }

    private static async Task<IResult> ReadCollection(IQueryable<Member> accessibleOwner, LibraryDatabase db, CancellationToken ct)
    {
        var owner = await accessibleOwner.Select(m => new { m.Id, m.DisplayName }).SingleOrDefaultAsync(ct);
        if (owner is null) return MissingCollection();

        // Project only the owned, live edition counts from the existing copy JSON. Notes and reading data never leave the database.
        var owned = db.Database.IsSqlite()
            ? db.Database.SqlQuery<OwnedEditionCount>($"""
                SELECT EditionId, COUNT(*) AS CopyCount FROM Copies WHERE MemberId = {owner.Id}
                AND json_extract(Data, '$.ownership') = {(int)OwnershipStatus.Owned} AND json_extract(Data, '$.deleted') = 0 GROUP BY EditionId
                """)
            : db.Database.SqlQuery<OwnedEditionCount>($"""
                SELECT EditionId, COUNT(*) AS CopyCount FROM Copies WHERE MemberId = {owner.Id}
                AND JSON_VALUE(Data, '$.ownership') = {((int)OwnershipStatus.Owned).ToString(System.Globalization.CultureInfo.InvariantCulture)}
                AND JSON_VALUE(Data, '$.deleted') = 'false' GROUP BY EditionId
                """);
        var editions = await (from c in owned
                              join d in db.Definitions on c.EditionId equals d.Id
                              where d.Version > 0 && !d.Withdrawn && d.ApprovedMetadata != null && accessibleOwner.Any(m => m.Id == owner.Id)
                              orderby d.Title, d.Id
                              select new { d.Id, d.WorkId, d.ApprovedMetadata, c.CopyCount }).ToArrayAsync(ct);
        return Results.Ok(new { displayName = DisplayName(owner.DisplayName), editions = editions.Select(e =>
        {
            var m = JsonSerializer.Deserialize<EditionMetadata>(e.ApprovedMetadata!, CatalogService.Json)!;
            return new { e.Id, e.WorkId, count = e.CopyCount, metadata = new { m.Title, m.Authors, m.Isbn, m.Format, m.Kind,
                m.Series, m.PublicationYear, m.BookNumber, m.CoverAssetId, m.StoryArcId, m.StoryArcPart, m.Publisher } };
        }) });
    }
}
