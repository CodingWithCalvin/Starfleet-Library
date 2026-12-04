using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using StarfleetLibrary.Server.Data;

namespace StarfleetLibrary.Server.Tests;

internal static class CollectionProfileChecks
{
    private const string Profile = "/api/account/profile";
    private const string Sharing = "/api/sharing";
    private const string Email = "private-shelf-reader@example.test";
    private const string Bio = "My shelf biography";
    private const string Location = "My private library location";
    private const string Series = "Voyager";

    internal static async Task Run(LibraryDatabase db, Func<Member, Task<HttpClient>> signIn, HttpClient visitor, HttpClient outsider)
    {
        var member = new Member { DisplayName = Email };
        var peer = new Member { DisplayName = "Shelf visitor" };
        db.Members.AddRange(member, peer);
        await db.SaveChangesAsync();
        using var owner = await signIn(member);
        using var friend = await signIn(peer);
        var none = new { bio = false, location = false, favoriteSeries = false, avatar = false };
        var selected = new { bio = true, location = false, favoriteSeries = true, avatar = true };
        var initial = await Json(owner.GetAsync(Profile));
        Check(JsonElement.DeepEquals(initial.GetProperty("collectionVisibility"), JsonSerializer.SerializeToElement(none)), "A new reader automatically shared profile details.");
        var legacy = new { displayName = Email, bio = Bio, location = Location, favoriteSeries = Series };
        Task<JsonElement> Save(object visibility) => Json(owner.PutAsJsonAsync(Profile, new { legacy.displayName, legacy.bio, legacy.location, legacy.favoriteSeries, collectionVisibility = visibility }));
        await Json(owner.PutAsJsonAsync(Profile, legacy));
        await Json(owner.PutAsync(Profile + "/avatar", new ByteArrayContent(ProfileChecks.Image())));
        var code = (await Json(owner.GetAsync(Sharing))).GetProperty("friendCode").GetString();
        await Status(friend.PostAsJsonAsync(Sharing + "/requests", new { friendCode = code }), HttpStatusCode.NoContent);
        var relationship = (await Json(owner.GetAsync(Sharing))).GetProperty("relationships").EnumerateArray().Single().GetProperty("id").GetGuid();
        var pair = $"{Sharing}/relationships/{relationship}";
        await Status(owner.PostAsync(pair + "/accept", null), HttpStatusCode.NoContent);
        var publicToken = (await Json(owner.PutAsJsonAsync(Sharing + "/public", new { enabled = true }))).GetProperty("publicToken").GetString();
        var tokenPath = "/api/public/collections/" + publicToken;
        await Json(owner.PutAsJsonAsync(Sharing + "/handle", new { handle = "collection-profile-check" }));
        var handlePath = "/api/public/collections/by-handle/collection-profile-check";
        var privateImage = (await Json(owner.GetAsync(Profile))).GetProperty("avatarUrl").GetString();
        foreach (var path in new[] { tokenPath, handlePath })
        {
            var ownShelf = await Json(owner.GetAsync(path));
            Check(ownShelf.GetProperty("profile").GetProperty("avatarUrl").GetString() == privateImage && privateImage is not null,
                "The signed-in owner's picture was missing on their own shared link.");
        }

        async Task<JsonElement> Shelf(HttpClient viewer, string path)
        {
            var shelf = await Json(viewer.GetAsync(path));
            Check(shelf.GetProperty("displayName").GetString() == "Library member" && !shelf.GetRawText().Contains(Email),
                "A shared profile included a private email-like display name.");
            Check(!shelf.GetRawText().Contains(member.Id.ToString(), StringComparison.OrdinalIgnoreCase), "A shared profile exposed a member ID.");
            return shelf.GetProperty("profile");
        }
        foreach (var shelf in new[] { await Shelf(friend, pair + "/collection"), await Shelf(visitor, tokenPath) })
            foreach (var key in new[] { "bio", "location", "favoriteSeries", "avatarUrl" })
                Check(!shelf.TryGetProperty(key, out var field) || field.ValueKind == JsonValueKind.Null, $"An opted-out {key} reached a visitor.");

        await Save(selected);
        var updated = await Json(owner.PutAsJsonAsync(Profile, legacy));
        Check(JsonElement.DeepEquals(updated.GetProperty("collectionVisibility"), JsonSerializer.SerializeToElement(selected)),
            "An older profile client changed visibility while updating profile details.");
        var linked = await Shelf(visitor, tokenPath);
        var fromHandle = await Shelf(visitor, handlePath);
        var fromFriend = await Shelf(friend, pair + "/collection");
        foreach (var shelf in new[] { linked, fromHandle, fromFriend })
        {
            Check(shelf.GetProperty("bio").GetString() == Bio && shelf.GetProperty("favoriteSeries").GetString() == Series, "A selected profile detail was missing.");
            Check(!shelf.GetRawText().Contains(Location) && !shelf.GetRawText().Contains("/api/account/"), "A shared shelf leaked the location or a private avatar URL.");
        }
        string Photo(JsonElement shelf) => shelf.GetProperty("avatarUrl").GetString()!;
        var publicPhoto = Photo(linked);
        var friendPhoto = Photo(fromFriend);
        await Image(visitor, publicPhoto, HttpStatusCode.OK);
        await Image(visitor, Photo(fromHandle), HttpStatusCode.OK);
        await Image(friend, friendPhoto, HttpStatusCode.OK);
        await Image(outsider, friendPhoto, HttpStatusCode.NotFound);
        await Status(visitor.GetAsync(publicPhoto), HttpStatusCode.Forbidden);

        await Save(new { bio = false, location = true, favoriteSeries = false, avatar = false });
        var optedOut = await Shelf(visitor, tokenPath);
        Check(optedOut.GetProperty("location").GetString() == Location && !optedOut.GetRawText().Contains(Bio)
            && !optedOut.GetRawText().Contains(Series), "Toggling individual fields retained or lost another field.");
        await Image(visitor, publicPhoto, HttpStatusCode.NotFound);
        await Image(friend, friendPhoto, HttpStatusCode.NotFound);
        var privateProfile = await Json(owner.GetAsync(Profile));
        Check(privateProfile.GetProperty("bio").GetString() == Bio, "Turning off visibility erased the owner's bio.");
        await Status(owner.GetAsync(Photo(privateProfile)), HttpStatusCode.OK);
        await Save(selected);
        await Image(visitor, publicPhoto, HttpStatusCode.NotFound);
        publicPhoto = Photo(await Shelf(visitor, tokenPath));
        friendPhoto = Photo(await Shelf(friend, pair + "/collection"));
        var ownerRow = db.Members.Where(m => m.Id == member.Id);
        await ownerRow.ExecuteUpdateAsync(s => s.SetProperty(m => m.Suspended, true));
        try
        {
            await Image(visitor, publicPhoto, HttpStatusCode.NotFound);
            await Image(friend, friendPhoto, HttpStatusCode.NotFound);
        }
        finally { await ownerRow.ExecuteUpdateAsync(s => s.SetProperty(m => m.Suspended, false)); }
        await Json(owner.PutAsJsonAsync(Sharing + "/public", new { enabled = false }));
        await Image(visitor, publicPhoto, HttpStatusCode.NotFound);
        await Image(friend, friendPhoto, HttpStatusCode.OK);
        await Json(owner.PutAsJsonAsync(Sharing + "/public", new { enabled = true }));
        await Image(visitor, publicPhoto, HttpStatusCode.NotFound);
        await Status(friend.DeleteAsync(pair), HttpStatusCode.NoContent);
        await Image(friend, friendPhoto, HttpStatusCode.NotFound);
        await Image(visitor, Photo(await Shelf(visitor, handlePath)), HttpStatusCode.OK);
    }

    private static async Task Image(HttpClient client, string path, HttpStatusCode expected)
    {
        using var response = await CoverChecks.ImageAt(client, path);
        Check(response.StatusCode == expected, $"Shared avatar returned {response.StatusCode}, expected {expected}.");
        if (expected == HttpStatusCode.OK)
        {
            CoverChecks.CheckImageHeaders(response);
            Check(response.Content.Headers.ContentType?.MediaType == "image/jpeg" && (await response.Content.ReadAsByteArrayAsync()).Length > 0,
                "A shared avatar was not an image.");
        }
    }

    private static async Task<JsonElement> Json(Task<HttpResponseMessage> request)
    {
        using var response = await request;
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static async Task Status(Task<HttpResponseMessage> request, HttpStatusCode expected)
    {
        using var response = await request;
        Check(response.StatusCode == expected, $"{response.RequestMessage?.RequestUri?.AbsolutePath}: expected {expected}, got {response.StatusCode}.");
    }

    private static void Check(bool value, string message)
    {
        if (!value) throw new InvalidOperationException(message);
    }
}
