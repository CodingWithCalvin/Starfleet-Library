using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using SkiaSharp;
using StarfleetLibrary.Server.Data;

namespace StarfleetLibrary.Server.Tests;

internal sealed class GravatarFixture : HttpMessageHandler
{
    internal const string Missing = "missing-gravatar@example.test";
    internal const string Unavailable = "unavailable-gravatar@example.test";

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var uri = request.RequestUri!;
        var prefix = "https://gravatar.com/avatar/";
        if (!uri.AbsoluteUri.StartsWith(prefix, StringComparison.Ordinal) || uri.Query != "?s=256&d=404&r=g" ||
            uri.Segments[^1].Length != 64 || uri.Segments[^1].Any(c => !char.IsAsciiHexDigitLower(c)))
            throw new InvalidOperationException("Unexpected Gravatar image request.");
        if (uri.Segments[^1] == AccountAuthentication.Hash(Missing)) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        if (uri.Segments[^1] == AccountAuthentication.Hash(Unavailable)) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadGateway));
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(ProfileChecks.Image()) });
    }
}

internal static class ProfileChecks
{
    private const string Path = "/api/account/profile";
    internal static byte[] Image()
    {
        using var bitmap = new SKBitmap(512, 288);
        using (var canvas = new SKCanvas(bitmap)) canvas.Clear(SKColors.DeepSkyBlue);
        using var png = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return png.ToArray();
    }

    internal static async Task Run(LibraryDatabase db, Func<Member, Task<HttpClient>> signIn, HttpClient visitor, HttpClient anotherMember)
    {
        var member = new Member { DisplayName = "Profile test" };
        var account = new PasswordAccount { MemberId = member.Id, Email = "  Missing-Gravatar@EXAMPLE.TEST ", PasswordHash = "fixture" };
        db.Members.Add(member);
        db.PasswordAccounts.Add(account);
        await db.SaveChangesAsync();
        using var client = await signIn(member);
        Check((await visitor.GetAsync(Path)).StatusCode == HttpStatusCode.Unauthorized, "Profile was readable anonymously.");
        var initial = await Read(await client.GetAsync(Path));
        static bool HasGuide(JsonElement profile, string numbering, bool strict, string format, params int[] series)
        {
            var guide = profile.GetProperty("guidePreferences");
            return guide.GetProperty("numbering").GetString() == numbering &&
                guide.GetProperty("preferredPublisherOnly").GetBoolean() == strict &&
                guide.GetProperty("collectionFormat").GetString() == format &&
                guide.GetProperty("completeSeries").EnumerateArray().Select(id => id.GetInt32()).SequenceEqual(series);
        }
        static bool HasSources(JsonElement guide, bool numbered, bool stories, bool comics = true) =>
            guide.GetProperty("includeNumberedGaps").GetBoolean() == numbered &&
            guide.GetProperty("includeStoryGaps").GetBoolean() == stories &&
            guide.GetProperty("includeComics").GetBoolean() == comics;
        Check(HasGuide(initial, "pocket", false, "print") && HasSources(initial.GetProperty("guidePreferences"), false, false),
            "New members must start with print editions including comics, Pocket numbering, any publisher and both optional gap sources off.");
        var guidePath = Path + "/guide";
        // Upgrades leave the optional guide columns null until a member chooses a setting.
        db.MemberProfiles.Add(new MemberProfile { MemberId = member.Id, CompleteSeries = null,
            UseTitanNumbering = true, PreferredPublisherOnly = true, Bio = "Existing profile" });
        await db.SaveChangesAsync();
        var previous = await Read(await client.GetAsync(Path));
        Check(HasGuide(previous, "titan", true, "print") && HasSources(previous.GetProperty("guidePreferences"), false, false),
            "An upgraded profile should retain its guide settings and include comics by default.");
        var legacy = await Read(await client.PutAsJsonAsync(guidePath, new { numbering = "titan", preferredPublisherOnly = true }));
        Check(legacy.GetProperty("completeSeries").GetArrayLength() == 0 && legacy.GetProperty("numbering").GetString() == "titan" &&
            legacy.GetProperty("preferredPublisherOnly").GetBoolean() && legacy.GetProperty("collectionFormat").GetString() == "print" &&
            HasSources(legacy, false, false),
            "An older client must receive empty goals and both sources off for an upgraded profile.");
        var uk = new { numbering = "titan", preferredPublisherOnly = true, completeSeries = new[] { 1, 0, 1 },
            includeNumberedGaps = true, includeStoryGaps = false, collectionFormat = "printOrEbook" };
        Check((await visitor.PutAsJsonAsync(guidePath, uk)).StatusCode == HttpStatusCode.Unauthorized, "Anonymous guide updates must be rejected.");
        var updated = await Read(await client.PutAsJsonAsync(guidePath, uk));
        Check(HasSources(updated, true, false) && updated.GetProperty("collectionFormat").GetString() == "printOrEbook" &&
            updated.GetProperty("numbering").GetString() == "titan" && updated.GetProperty("preferredPublisherOnly").GetBoolean() &&
            updated.GetProperty("completeSeries").EnumerateArray().Select(id => id.GetInt32()).SequenceEqual([0, 1]),
            "Guide update failed to return distinct series goals in stable order.");
        var upgraded = await Read(await client.GetAsync(Path));
        Check(HasGuide(upgraded, "titan", true, "printOrEbook", 0, 1) && HasSources(upgraded.GetProperty("guidePreferences"), true, false) &&
            upgraded.GetProperty("bio").GetString() == "Existing profile",
            "An upgraded profile could not save its first goals without losing other preferences.");
        var both = await Read(await client.PutAsJsonAsync(guidePath, new { numbering = "titan", preferredPublisherOnly = true,
            includeStoryGaps = true, collectionFormat = (string?)null, includeComics = false }));
        Check(HasSources(both, true, true, comics: false) && both.GetProperty("collectionFormat").GetString() == "printOrEbook",
            "Enabling story gaps and hiding comics did not preserve the other guide settings.");
        using var invalidFormat = await client.PutAsJsonAsync(guidePath, new { numbering = "pocket", collectionFormat = "invalid" });
        Check(invalidFormat.StatusCode == HttpStatusCode.BadRequest &&
            (await invalidFormat.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("field").GetString() == "collectionFormat",
            "An invalid collection format was accepted or its field was missing.");
        using var invalidGoal = await client.PutAsJsonAsync(guidePath, new { numbering = "pocket", preferredPublisherOnly = false,
            completeSeries = new[] { 1, 999999 } });
        Check(invalidGoal.StatusCode == HttpStatusCode.BadRequest &&
            (await invalidGoal.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("field").GetString() == "completeSeries",
            "An unknown series was accepted or its field was missing.");
        Check((await client.PutAsJsonAsync(guidePath, new { numbering = "invalid", preferredPublisherOnly = false })).StatusCode == HttpStatusCode.BadRequest,
            "Invalid guide numbering was accepted.");
        Check(initial.GetProperty("avatarUrl").ValueKind == JsonValueKind.Null && initial.GetProperty("avatarSource").GetString() == "initials",
            "An existing account should start with initials.");
        var input = new { displayName = "  Reader One ", bio = "First line\nSecond line", location = "San Francisco", favoriteSeries = "Deep Space Nine" };
        var saved = await Read(await client.PutAsJsonAsync(Path, input));
        Check(saved.GetProperty("displayName").GetString() == "Reader One" && saved.GetProperty("bio").GetString() == input.bio &&
            saved.GetProperty("location").GetString() == input.location && saved.GetProperty("favoriteSeries").GetString() == input.favoriteSeries,
            "Profile details were not persisted.");
        var other = await Read(await anotherMember.GetAsync(Path));
        Check(HasGuide(saved, "titan", true, "printOrEbook", 0, 1) && HasSources(saved.GetProperty("guidePreferences"), true, true, comics: false) &&
            HasGuide(other, "pocket", false, "print") && HasSources(other.GetProperty("guidePreferences"), false, false),
            "Profile edits must preserve private guide settings.");
        var oldClient = await Read(await client.PutAsJsonAsync(guidePath, new { numbering = "pocket", preferredPublisherOnly = false }));
        var restored = await Read(await client.GetAsync(Path));
        Check(HasGuide(restored, "pocket", false, "printOrEbook", 0, 1) && HasSources(oldClient, true, true, comics: false) &&
            oldClient.GetProperty("collectionFormat").GetString() == "printOrEbook" &&
            HasSources(restored.GetProperty("guidePreferences"), true, true, comics: false) && restored.GetProperty("bio").GetString() == input.bio,
            "A numbering-only update changed the source settings, series goals or other profile data.");
        var storiesOnly = await Read(await client.PutAsJsonAsync(guidePath, new { numbering = "pocket", preferredPublisherOnly = false,
            includeNumberedGaps = false, collectionFormat = "any", includeComics = (bool?)null }));
        Check(HasSources(storiesOnly, false, true, comics: false) && HasGuide(await Read(await client.GetAsync(Path)), "pocket", false, "any", 0, 1),
            "Changing to any format and disabling numbered gaps lost other preferences.");
        var resetSources = await Read(await client.PutAsJsonAsync(guidePath, new { numbering = "pocket", preferredPublisherOnly = false,
            completeSeries = Array.Empty<int>(), includeNumberedGaps = false, includeStoryGaps = false, collectionFormat = "print", includeComics = true }));
        var reset = await Read(await client.GetAsync(Path));
        Check(HasGuide(reset, "pocket", false, "print") && HasSources(resetSources, false, false) &&
            HasSources(reset.GetProperty("guidePreferences"), false, false), "Reset did not restore comics, clear goals and disable both gap sources.");
        Check(other.GetProperty("bio").GetString() == "", "A different member received private profile details.");
        Check((await client.PutAsJsonAsync(Path, new { displayName = input.displayName, bio = new string('a', 1001) })).StatusCode == HttpStatusCode.BadRequest,
            "An oversized bio was accepted.");
        var upload = await Read(await client.PutAsync(Path + "/avatar", new ByteArrayContent(Image())));
        var url = upload.GetProperty("avatarUrl").GetString()!;
        Check(upload.GetProperty("avatarSource").GetString() == "upload" && url.StartsWith(Path + "/avatar?v=", StringComparison.Ordinal),
            "Expected a versioned local avatar URL.");
        using var image = await client.GetAsync(url);
        var avatar = await image.Content.ReadAsByteArrayAsync();
        using var bitmap = SKBitmap.Decode(avatar);
        Check(image.Content.Headers.ContentType?.MediaType == "image/jpeg" && bitmap?.Width == 256 && bitmap.Height == 256,
            "Uploaded photograph was not cropped and normalized to a thumbnail.");
        Check((await visitor.GetAsync(url)).StatusCode == HttpStatusCode.Unauthorized && (await anotherMember.GetAsync(url)).StatusCode == HttpStatusCode.NotFound,
            "Private avatar was readable through a different account.");
        Check((await client.PutAsync(Path + "/avatar", new StringContent("<svg/>"))).StatusCode == HttpStatusCode.BadRequest, "Unsupported upload was accepted.");
        Check((await client.PostAsync(Path + "/gravatar", null)).StatusCode == HttpStatusCode.NotFound,
            "Missing Gravatar did not use the trimmed lowercase email identifier.");
        account.Email = GravatarFixture.Unavailable;
        await db.SaveChangesAsync();
        Check((await client.PostAsync(Path + "/gravatar", null)).StatusCode == HttpStatusCode.BadGateway, "Gravatar failure was not surfaced.");
        Check((await client.GetByteArrayAsync(url)).SequenceEqual(avatar), "An invalid image or failed Gravatar request erased the previous avatar.");
        account.Email = "reader-with-gravatar@example.test";
        await db.SaveChangesAsync();
        var gravatar = await Read(await client.PostAsync(Path + "/gravatar", null));
        var refreshedUrl = gravatar.GetProperty("avatarUrl").GetString();
        var menu = (await Read(await client.GetAsync("/api/account"))).GetProperty("member");
        Check(gravatar.GetProperty("avatarSource").GetString() == "gravatar" && refreshedUrl != url &&
            menu.GetProperty("avatarUrl").GetString() == refreshedUrl && menu.GetProperty("displayName").GetString() == "Reader One",
            "Updated name and Gravatar were missing from the account menu.");
        var cleared = await Read(await client.DeleteAsync(Path + "/avatar"));
        Check(cleared.GetProperty("avatarSource").GetString() == "initials" && cleared.GetProperty("avatarUrl").ValueKind == JsonValueKind.Null &&
            (await client.GetAsync(refreshedUrl)).StatusCode == HttpStatusCode.NotFound, "Removing the avatar left image bytes accessible.");
    }

    private static async Task<JsonElement> Read(HttpResponseMessage response)
    {
        using (response)
        {
            if (response.StatusCode != HttpStatusCode.OK) throw new InvalidOperationException(await response.Content.ReadAsStringAsync());
            return await response.Content.ReadFromJsonAsync<JsonElement>();
        }
    }

    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }
}
