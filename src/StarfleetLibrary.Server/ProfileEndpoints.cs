using System.Net;
using Microsoft.EntityFrameworkCore;
using StarfleetLibrary.Server.Data;

namespace StarfleetLibrary.Server;

public static class ProfileEndpoints
{
    private const string Path = "/api/account/profile";
    public sealed record CollectionVisibility(bool Bio, bool Location, bool FavoriteSeries, bool Avatar);
    public sealed record GuidePreferences(string Numbering, bool PreferredPublisherOnly, int[]? CompleteSeries = null,
        bool? IncludeNumberedGaps = null, bool? IncludeStoryGaps = null, string? CollectionFormat = null, bool? IncludeComics = null);
    public sealed record EditProfile(string? DisplayName, string? Bio, string? Location, string? FavoriteSeries,
        CollectionVisibility? CollectionVisibility = null);

    public static void Map(WebApplication app)
    {
        var routes = app.MapGroup(Path).RequireAuthorization();
        routes.MapGet("", (HttpContext context, LibraryDatabase db, CancellationToken ct) =>
            ReadProfile(db, AccountAuthentication.UserId(context.User), ct));
        routes.MapPut("", Update).RequireRateLimiting("write");
        routes.MapPut("/guide", UpdateGuide).RequireRateLimiting("write");
        routes.MapGet("/avatar", ReadAvatar);
        routes.MapPut("/avatar", UploadAvatar).RequireRateLimiting("write");
        routes.MapPost("/gravatar", UseGravatar).RequireRateLimiting("write");
        routes.MapDelete("/avatar", (HttpContext context, LibraryDatabase db, CancellationToken ct) =>
            SaveAvatar(db, AccountAuthentication.UserId(context.User), "initials", null, ct)).RequireRateLimiting("write");
        app.MapGet("/api/member-avatars/{version:guid}", async (Guid version, HttpContext context, LibraryDatabase db, CancellationToken ct) =>
        {
            var jpeg = await VisibleAvatars(db, AccountAuthentication.UserId(context.User))
                .Where(p => p.AvatarVersion == version).Select(p => p.AvatarJpeg).SingleOrDefaultAsync(ct);
            return jpeg is null ? Results.NotFound() : Results.Bytes(jpeg, "image/jpeg");
        }).WithMetadata(new FirstPartyImage());
    }

    internal static string? AvatarUrl(Guid? version) => version.HasValue ? $"{Path}/avatar?v={version:N}" : null;

    // A token-only collection grants access through that link; attribution elsewhere must not reveal its picture.
    private static IQueryable<MemberProfile> VisibleAvatars(LibraryDatabase db, Guid viewer) =>
        from p in db.MemberProfiles.AsNoTracking()
        join m in db.Members on p.MemberId equals m.Id
        where !m.Suspended && p.AvatarVersion != null && (p.MemberId == viewer ||
            p.ShareAvatar && !string.IsNullOrWhiteSpace(m.DisplayName) && !m.DisplayName.Contains("@") &&
            (db.SharingProfiles.Any(s => s.MemberId == p.MemberId && s.PublicToken != null && s.PublicHandle != null) ||
                db.Friendships.Any(f => f.Accepted && (f.FirstMemberId == viewer && f.SecondMemberId == p.MemberId ||
                    f.SecondMemberId == viewer && f.FirstMemberId == p.MemberId))))
        select p;

    internal static async Task<Dictionary<Guid, string>> VisibleAvatarUrls(LibraryDatabase db, Guid viewer,
        IEnumerable<Guid> memberIds, CancellationToken ct)
    {
        var ids = memberIds.Distinct().ToArray();
        if (ids.Length == 0) return [];
        return await VisibleAvatars(db, viewer).Where(p => ids.Contains(p.MemberId))
            .Select(p => new { p.MemberId, p.AvatarVersion }).ToDictionaryAsync(p => p.MemberId,
                p => p.MemberId == viewer ? AvatarUrl(p.AvatarVersion)! : $"/api/member-avatars/{p.AvatarVersion:N}", ct);
    }

    private static async Task<IResult> ReadProfile(LibraryDatabase db, Guid id, CancellationToken ct)
    {
        var row = await (from member in db.Members
                         join details in db.MemberProfiles on member.Id equals details.MemberId into profiles
                         from profile in profiles.DefaultIfEmpty()
                         where member.Id == id
                         select new { member.DisplayName, profile.Bio, profile.Location, profile.FavoriteSeries,
                             profile.AvatarSource, profile.AvatarVersion,
                             numbering = profile != null && profile.UseTitanNumbering ? "titan" : "pocket",
                             preferredPublisherOnly = profile != null && profile.PreferredPublisherOnly,
                             profile.CompleteSeries, profile.IncludeNumberedGaps, profile.IncludeStoryGaps, profile.CollectionFormat, profile.IncludeComics,
                             collectionVisibility = new CollectionVisibility(profile != null && profile.ShareBio,
                                 profile != null && profile.ShareLocation, profile != null && profile.ShareFavoriteSeries, profile != null && profile.ShareAvatar) }).SingleAsync(ct);
        return Results.Ok(new { row.DisplayName, bio = row.Bio ?? "", location = row.Location ?? "",
            favoriteSeries = row.FavoriteSeries ?? "", avatarSource = row.AvatarSource ?? "initials", avatarUrl = AvatarUrl(row.AvatarVersion),
            row.collectionVisibility, guidePreferences = new GuidePreferences(row.numbering, row.preferredPublisherOnly,
                row.CompleteSeries ?? [], row.IncludeNumberedGaps ?? false, row.IncludeStoryGaps ?? false, row.CollectionFormat ?? "print", row.IncludeComics ?? true) });
    }

    private static async Task<IResult> UpdateGuide(GuidePreferences input, HttpContext context, LibraryDatabase db, CancellationToken ct)
    {
        if (input.Numbering is not ("pocket" or "titan"))
            return Results.BadRequest(new { field = "numbering", error = "Choose Pocket Books (US) or Titan Books (UK)." });
        if (input.CollectionFormat is not (null or "print" or "printOrEbook" or "any"))
            return Results.BadRequest(new { field = "collectionFormat", error = "Choose print, print or e-book, or any format." });
        if (input.CompleteSeries is { Length: > 0 } requested)
        {
            var available = await db.Series.Select(s => s.Id).ToHashSetAsync(ct);
            if (requested.Any(id => !available.Contains(id)))
                return Results.BadRequest(new { field = "completeSeries", error = "Choose a series from the current catalog." });
        }
        var profile = await GetOrCreate(db, AccountAuthentication.UserId(context.User), ct);
        profile.UseTitanNumbering = input.Numbering == "titan";
        profile.PreferredPublisherOnly = input.PreferredPublisherOnly;
        // Preserve optional preferences omitted by older clients.
        if (input.CompleteSeries is { } series) profile.CompleteSeries = series.Distinct().Order().ToArray();
        if (input.IncludeNumberedGaps is { } numbered) profile.IncludeNumberedGaps = numbered;
        if (input.IncludeStoryGaps is { } stories) profile.IncludeStoryGaps = stories;
        if (input.IncludeComics is { } comics) profile.IncludeComics = comics;
        if (input.CollectionFormat is { } format) profile.CollectionFormat = format;
        profile.Revision = Guid.NewGuid();
        await db.SaveChangesAsync(ct);
        return Results.Ok(input with { CompleteSeries = profile.CompleteSeries ?? [],
            IncludeNumberedGaps = profile.IncludeNumberedGaps ?? false, IncludeStoryGaps = profile.IncludeStoryGaps ?? false,
            CollectionFormat = profile.CollectionFormat ?? "print", IncludeComics = profile.IncludeComics ?? true });
    }

    private static async Task<MemberProfile> GetOrCreate(LibraryDatabase db, Guid id, CancellationToken ct)
    {
        var profile = await db.MemberProfiles.FindAsync([id], ct);
        return profile ?? db.MemberProfiles.Add(new MemberProfile { MemberId = id }).Entity;
    }

    private static async Task<IResult> Update(EditProfile input, HttpContext context, LibraryDatabase db, CancellationToken ct)
    {
        var name = input.DisplayName?.Trim();
        var bio = input.Bio?.Trim() ?? "";
        var location = input.Location?.Trim() ?? "";
        var series = input.FavoriteSeries?.Trim() ?? "";
        if (name is not { Length: > 0 and <= 120 } || name.Any(char.IsControl))
            return Results.BadRequest(new { field = "displayName", error = "Enter a display name of 1 to 120 characters." });
        if (bio.Length > 1000 || bio.Any(c => char.IsControl(c) && c is not ('\r' or '\n' or '\t')))
            return Results.BadRequest(new { field = "bio", error = "Enter a bio of up to 1,000 characters." });
        var invalidLocation = location.Length > 120 || location.Any(char.IsControl);
        if (invalidLocation || series.Length > 120 || series.Any(char.IsControl))
            return Results.BadRequest(new { field = invalidLocation ? "location" : "favoriteSeries", error = "Location and favorite series can each be up to 120 characters on one line." });
        var id = AccountAuthentication.UserId(context.User);
        var member = await db.Members.SingleAsync(x => x.Id == id, ct);
        var profile = await GetOrCreate(db, id, ct);
        member.DisplayName = name;
        profile.Bio = bio;
        profile.Location = location;
        profile.FavoriteSeries = series;
        if (input.CollectionVisibility is { } visibility)
        {
            if (profile.ShareAvatar != visibility.Avatar && profile.AvatarVersion.HasValue)
                profile.AvatarVersion = Guid.NewGuid();
            profile.ShareBio = visibility.Bio;
            profile.ShareLocation = visibility.Location;
            profile.ShareFavoriteSeries = visibility.FavoriteSeries;
            profile.ShareAvatar = visibility.Avatar;
        }
        profile.Revision = Guid.NewGuid();
        await db.SaveChangesAsync(ct);
        return await ReadProfile(db, id, ct);
    }

    private static async Task<IResult> ReadAvatar(Guid? v, HttpContext context, LibraryDatabase db, CancellationToken ct)
    {
        var memberId = AccountAuthentication.UserId(context.User);
        context.Response.Headers["Cross-Origin-Resource-Policy"] = "same-origin";
        context.Response.Headers.CacheControl = "private, no-store";
        var bytes = await db.MemberProfiles.Where(p => p.MemberId == memberId && (!v.HasValue || p.AvatarVersion == v))
            .Select(p => p.AvatarJpeg).SingleOrDefaultAsync(ct);
        return bytes is null ? Results.NotFound() : Results.Bytes(bytes, "image/jpeg");
    }

    private static async Task<IResult> UploadAvatar(HttpContext context, LibraryDatabase db, CancellationToken ct)
    {
        var image = await UploadedImage.ReadAsync(context.Request.Body, 256, square: true, ct);
        return await SaveAvatar(db, AccountAuthentication.UserId(context.User), "upload", image.Jpeg, ct);
    }

    private static async Task<IResult> UseGravatar(HttpContext context, LibraryDatabase db, IHttpClientFactory clients, CancellationToken ct)
    {
        var id = AccountAuthentication.UserId(context.User);
        var email = await db.PasswordAccounts.Where(p => p.MemberId == id && p.PasswordHash != null).Select(p => p.Email).SingleOrDefaultAsync(ct);
        if (email is null) return Results.BadRequest(new { error = "Set up a verified account email to use Gravatar." });
        var hash = AccountAuthentication.Hash(email.Trim().ToLowerInvariant());
        using var client = clients.CreateClient("gravatar");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        byte[] jpeg;
        try
        {
            using var response = await client.GetAsync($"https://gravatar.com/avatar/{hash}?s=256&d=404&r=g", HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            if (response.StatusCode == HttpStatusCode.NotFound)
                return Results.NotFound(new { error = "Gravatar has no matching image for your account email." });
            response.EnsureSuccessStatusCode();
            await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token);
            jpeg = (await UploadedImage.ReadAsync(stream, 256, square: true, timeout.Token, allowGif: true)).Jpeg;
        }
        catch (Exception error) when (error is HttpRequestException or IOException or CatalogException ||
                                      error is OperationCanceledException && !ct.IsCancellationRequested)
        {
            return Results.Json(new { error = "Gravatar could not supply an image. Please try again later." }, statusCode: 502);
        }
        return await SaveAvatar(db, id, "gravatar", jpeg, ct);
    }

    private static async Task<IResult> SaveAvatar(LibraryDatabase db, Guid id, string source, byte[]? image, CancellationToken ct)
    {
        var profile = await GetOrCreate(db, id, ct);
        profile.AvatarSource = source;
        profile.AvatarJpeg = image;
        profile.AvatarVersion = image is null ? null : Guid.NewGuid();
        profile.Revision = Guid.NewGuid();
        await db.SaveChangesAsync(ct);
        return await ReadProfile(db, id, ct);
    }
}
