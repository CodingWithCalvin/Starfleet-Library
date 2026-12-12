using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Data.SqlClient;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using StarfleetLibrary.Core;
using StarfleetLibrary.Server.Data;

namespace StarfleetLibrary.Server;

public static class SharingEndpoints
{
    public sealed record FriendRequest(string? FriendCode);
    public sealed record PublicSharingRequest(bool? Enabled);
    public sealed record PublicHandleRequest([property: JsonRequired] string? Handle);
    public sealed record PublicCollectionLink(string? Handle, string? Token);

    public static void Map(WebApplication app)
    {
        var routes = app.MapGroup("/api/sharing").RequireAuthorization();
        routes.MapGet("", GetSettings);
        routes.MapPost("/requests", SendRequest).RequireRateLimiting("write");
        routes.MapGet("/public-friendship", GetPublicFriendship);
        routes.MapPost("/public-requests", SendPublicRequest).RequireRateLimiting("write");
        routes.MapPost("/relationships/{id:guid}/accept", AcceptRequest).RequireRateLimiting("write");
        routes.MapDelete("/relationships/{id:guid}", RemoveRelationship).RequireRateLimiting("write");
        routes.MapPut("/public", SetPublicSharing).RequireRateLimiting("write");
        routes.MapPut("/handle", SetPublicHandle).RequireRateLimiting("write");
        routes.MapGet("/relationships/{id:guid}/collection", (Guid id, HttpContext ctx, LibraryDatabase db, CancellationToken ct) =>
            ReadCollection(FriendOwners(db, id, AccountAuthentication.UserId(ctx.User)), $"/api/sharing/relationships/{id}/collection", AccountAuthentication.UserId(ctx.User), db, ct));
        routes.MapGet("/relationships/{id:guid}/collection/avatar/{version:guid}", (Guid id, Guid version, HttpContext ctx, LibraryDatabase db, CancellationToken ct) =>
            ReadAvatar(FriendOwners(db, id, AccountAuthentication.UserId(ctx.User)), version, db, ct)).WithMetadata(new FirstPartyImage());
        app.MapGet("/api/public/collections/{token}", (string token, HttpContext ctx, LibraryDatabase db, CancellationToken ct) =>
            ReadCollection(PublicOwners(db, null, token), $"/api/public/collections/{token}", AccountAuthentication.UserId(ctx.User), db, ct));
        app.MapGet("/api/public/collections/{token}/avatar/{version:guid}", (string token, Guid version, LibraryDatabase db, CancellationToken ct) =>
            ReadAvatar(PublicOwners(db, null, token), version, db, ct)).WithMetadata(new FirstPartyImage());
        app.MapGet("/api/public/collections/by-handle/{handle}", GetCollectionByHandle);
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

    internal static string DisplayName(string name) =>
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
                                   select new { f.Id, PeerId = peer.Id, peer.DisplayName, f.Accepted, Outgoing = f.FirstRequested == (f.FirstMemberId == member) }).ToArrayAsync(ct);
        var avatars = await ProfileEndpoints.VisibleAvatarUrls(db, member, relationships.Select(f => f.PeerId), ct);
        return Results.Ok(new
        {
            friendCode = string.Join("-", Enumerable.Range(0, 5).Select(i => profile.FriendCode.Substring(i * 4, 4))),
            profile.PublicToken,
            profile.PublicHandle,
            relationships = relationships.Select(f => new { f.Id, displayName = DisplayName(f.DisplayName), avatarUrl = avatars.GetValueOrDefault(f.PeerId),
                status = f.Accepted ? "friends" : f.Outgoing ? "outgoing" : "incoming" })
        });
    }

    private static async Task<IResult> SendRequest(FriendRequest request, HttpContext ctx, LibraryDatabase db, CancellationToken ct)
    {
        if (request.FriendCode is not { Length: > 0 and <= 64 } input)
            return Results.BadRequest(new { field = "friendCode", error = "Enter a friend code." });
        var code = input.Replace("-", "").Replace(" ", "").Trim().ToUpperInvariant();
        if (code.Length != 20 || !code.All(char.IsAsciiHexDigit))
            return Results.BadRequest(new { field = "friendCode", error = "Enter the complete friend code." });

        var member = AccountAuthentication.UserId(ctx.User);
        var target = await (from profile in db.SharingProfiles
                            join peer in db.Members on profile.MemberId equals peer.Id
                            where profile.FriendCode == code && !peer.Suspended
                            select (Guid?)peer.Id).SingleOrDefaultAsync(ct);
        if (target is null) return Results.NotFound(new { field = "friendCode", error = "This friend code was not found." });
        return await RequestFriendship(member, target.Value, db, ct);
    }

    private static async Task<IResult> SendPublicRequest(PublicCollectionLink link, HttpContext ctx, LibraryDatabase db, CancellationToken ct)
    {
        if ((link.Handle is null) == (link.Token is null)) return InvalidPublicLink();
        // Keep the public link and suspension state stable until the request has been saved.
        var isolation = db.Database.IsSqlite() ? System.Data.IsolationLevel.Serializable : System.Data.IsolationLevel.RepeatableRead;
        await using var transaction = await db.Database.BeginTransactionAsync(isolation, ct);
        var target = await PublicOwners(db, link.Handle, link.Token).Select(m => (Guid?)m.Id).SingleOrDefaultAsync(ct);
        if (target is null) return MissingCollection();
        var result = await RequestFriendship(AccountAuthentication.UserId(ctx.User), target.Value, db, ct);
        await transaction.CommitAsync(ct);
        return result;
    }

    private static async Task<IResult> RequestFriendship(Guid member, Guid target, LibraryDatabase db, CancellationToken ct)
    {
        if (target == member) return Results.BadRequest(new { error = "You cannot send a friend request to yourself." });

        // Store the same ordered pair regardless of which member sent the invitation.
        var firstRequested = member.CompareTo(target) < 0;
        var first = firstRequested ? member : target;
        var second = firstRequested ? target : member;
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

    private static IQueryable<Member> FriendOwners(LibraryDatabase db, Guid id, Guid member) =>
        from f in Relationships(db, member)
        join peer in db.Members on (f.FirstMemberId == member ? f.SecondMemberId : f.FirstMemberId) equals peer.Id
        where f.Id == id && f.Accepted && !peer.Suspended
        select peer;

    internal static string? NormalizeHandle(string handle)
    {
        if (handle.Length is < 3 or > 30 || handle[0] == '-' || handle[^1] == '-' || handle.Contains("--", StringComparison.Ordinal)
            || !handle.All(c => char.IsAsciiLetterOrDigit(c) || c == '-')) return null;
        return handle.ToLowerInvariant();
    }

    private static async Task<IResult> SetPublicHandle(PublicHandleRequest request, HttpContext ctx, LibraryDatabase db, CancellationToken ct)
    {
        var handle = request.Handle is null ? null : NormalizeHandle(request.Handle);
        if (request.Handle is not null && handle is null)
            return Results.BadRequest(new { field = "handle", error = "Use 3 to 30 letters (A–Z) or digits, with optional single hyphens between them." });

        var member = AccountAuthentication.UserId(ctx.User);
        await GetProfile(db, member, ct);
        try
        {
            await db.SharingProfiles.Where(p => p.MemberId == member).ExecuteUpdateAsync(set => set.SetProperty(p => p.PublicHandle, handle), ct);
        }
        catch (System.Data.Common.DbException error) when (error is SqlException { Number: 2601 or 2627 } or SqliteException { SqliteExtendedErrorCode: 2067 })
        {
            return Results.Conflict(new { field = "handle", error = "This public handle is already in use. Choose another handle." });
        }
        return Results.Ok(new { publicHandle = handle });
    }

    internal static IQueryable<Member> PublicOwners(LibraryDatabase db, string? handle, string? token)
    {
        var profiles = db.SharingProfiles.Where(p => p.PublicToken != null);
        if (handle is not null && NormalizeHandle(handle) is { } name)
            profiles = profiles.Where(p => p.PublicHandle == name);
        else if (token is { Length: 32 } && token.All(char.IsAsciiHexDigit))
        {
            var key = token.ToLowerInvariant();
            profiles = profiles.Where(p => p.PublicToken == key);
        }
        else return db.Members.Where(m => false);
        return from p in profiles
               join m in db.Members on p.MemberId equals m.Id
               where !m.Suspended
               select m;
    }

    private static async Task<IResult> GetCollectionByHandle(string handle, HttpContext ctx, LibraryDatabase db, CancellationToken ct)
    {
        if (NormalizeHandle(handle) is not { } name) return MissingCollection();
        var profiles = db.SharingProfiles.Where(p => p.PublicHandle == name);
        var token = await profiles.Select(p => p.PublicToken).SingleOrDefaultAsync(ct);
        if (token is null) return MissingCollection();

        // A handle can be claimed by another member. Bind the displayed collection and its follow-up actions to the same link.
        var owners = PublicOwners(db, null, token).Where(m => profiles.Any(p => p.MemberId == m.Id));
        var collection = await ReadCollection(owners, "/api/public/collections/" + token, AccountAuthentication.UserId(ctx.User), db, ct);
        if (collection is IStatusCodeHttpResult { StatusCode: StatusCodes.Status200OK })
            ctx.Response.Headers.ContentLocation = "/api/public/collections/" + token;
        return collection;
    }

    private static async Task<IResult> GetPublicFriendship(string? handle, string? token, HttpContext ctx, LibraryDatabase db, CancellationToken ct)
    {
        if ((handle is null) == (token is null)) return InvalidPublicLink();
        var me = AccountAuthentication.UserId(ctx.User);
        var state = await (from owner in PublicOwners(db, handle, token)
                           join f in Relationships(db, me) on owner.Id equals (f.FirstMemberId == me ? f.SecondMemberId : f.FirstMemberId) into pair
                           from f in pair.DefaultIfEmpty()
                           select new { Self = owner.Id == me, Relationship = f }).SingleOrDefaultAsync(ct);
        if (state is null) return MissingCollection();
        var friend = state.Relationship;
        var status = state.Self ? "self" : friend is null ? "none" : friend.Accepted ? "friends"
            : friend.FirstRequested == (friend.FirstMemberId == me) ? "outgoing" : "incoming";
        return Results.Ok(new { status, relationshipId = friend?.Id });
    }

    private static IResult InvalidPublicLink() => Results.BadRequest(new { error = "Supply one public handle or collection token." });
    private static IResult MissingCollection() => Results.NotFound(new { error = "This collection is unavailable." });

    private sealed class OwnedEditionCount
    {
        public Guid EditionId { get; init; }
        public int CopyCount { get; init; }
    }

    private static async Task<IResult> ReadAvatar(IQueryable<Member> accessibleOwner, Guid version, LibraryDatabase db, CancellationToken ct)
    {
        var jpeg = await (from member in accessibleOwner
                          join p in db.MemberProfiles on member.Id equals p.MemberId
                          where p.ShareAvatar && p.AvatarVersion == version
                          select p.AvatarJpeg).SingleOrDefaultAsync(ct);
        return jpeg is null ? Results.NotFound() : Results.Bytes(jpeg, "image/jpeg");
    }

    internal sealed class OwnedEdition
    {
        public required Definition Edition { get; init; }
        public int CopyCount { get; init; }
    }

    internal static IQueryable<OwnedEdition> ShareableEditions(LibraryDatabase db, Guid ownerId)
    {
        // Project only the owned, live edition counts from the existing copy JSON. Notes and reading data never leave the database.
        var owned = db.Database.IsSqlite()
            ? db.Database.SqlQuery<OwnedEditionCount>($"""
                SELECT EditionId, COUNT(*) AS CopyCount FROM Copies WHERE MemberId = {ownerId}
                AND json_extract(Data, '$.ownership') = {(int)OwnershipStatus.Owned} AND json_extract(Data, '$.deleted') = 0 GROUP BY EditionId
                """)
            : db.Database.SqlQuery<OwnedEditionCount>($"""
                SELECT EditionId, COUNT(*) AS CopyCount FROM Copies WHERE MemberId = {ownerId}
                AND JSON_VALUE(Data, '$.ownership') = {((int)OwnershipStatus.Owned).ToString(System.Globalization.CultureInfo.InvariantCulture)}
                AND JSON_VALUE(Data, '$.deleted') = 'false' GROUP BY EditionId
                """);
        return from c in owned
               join d in db.Definitions.AsNoTracking() on c.EditionId equals d.Id
               where d.Version > 0 && !d.Withdrawn && d.ApprovedMetadata != null
               select new OwnedEdition { Edition = d, CopyCount = c.CopyCount };
    }

    private static async Task<IResult> ReadCollection(IQueryable<Member> accessibleOwner, string collectionPath, Guid viewer, LibraryDatabase db, CancellationToken ct)
    {
        var ownerId = await accessibleOwner.Select(member => (Guid?)member.Id).SingleOrDefaultAsync(ct);
        if (ownerId is null) return MissingCollection();
        var editions = await ShareableEditions(db, ownerId.Value).OrderBy(x => x.Edition.Title).ThenBy(x => x.Edition.Id)
            .Select(x => new { x.Edition.Id, x.Edition.WorkId, x.Edition.ApprovedMetadata, x.CopyCount }).ToArrayAsync(ct);
        var covers = await WorkCovers.ResolveAsync(db, editions.Select(e => e.WorkId), ct);
        // Recheck access and project the member's current disclosure choices immediately before returning the shelf.
        var owner = await (from m in accessibleOwner
                           join p in db.MemberProfiles on m.Id equals p.MemberId into profiles
                           from p in profiles.DefaultIfEmpty()
                           where m.Id == ownerId.Value
                           select new { m.DisplayName, Bio = p != null && p.ShareBio ? p.Bio : null,
                               Location = p != null && p.ShareLocation ? p.Location : null,
                               FavoriteSeries = p != null && p.ShareFavoriteSeries ? p.FavoriteSeries : null,
                               AvatarVersion = p != null && (m.Id == viewer || p.ShareAvatar) ? p.AvatarVersion : null }).SingleOrDefaultAsync(ct);
        if (owner is null) return MissingCollection();
        var avatarUrl = ownerId == viewer ? ProfileEndpoints.AvatarUrl(owner.AvatarVersion)
            : owner.AvatarVersion is Guid version ? $"{collectionPath}/avatar/{version:N}" : null;
        return Results.Ok(new { displayName = DisplayName(owner.DisplayName),
            profile = new { owner.Bio, owner.Location, owner.FavoriteSeries, avatarUrl },
            editions = editions.Select(e =>
        {
            var m = CatalogEndpoints.ApprovedMetadata(e.ApprovedMetadata!);
            return new { e.Id, e.WorkId, featuredCoverAssetId = covers.GetValueOrDefault(e.WorkId), count = e.CopyCount, metadata = new { m.Title, m.Authors, m.AuthorIds, m.Isbn, m.Format, m.Kind,
                m.Series, m.PublicationType, m.IsYoungAdult, m.IsRelaunch, m.PublicationYear, m.BookNumber, m.CoverAssetId, m.StoryArcId, m.StoryArcPart, m.Publisher } };
        }) });
    }
}
