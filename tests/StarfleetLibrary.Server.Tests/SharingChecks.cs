using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using StarfleetLibrary.Core;
using StarfleetLibrary.Server;
using StarfleetLibrary.Server.Data;

namespace StarfleetLibrary.Server.Tests;

internal static class SharingChecks
{
    private const string Sharing = "/api/sharing";
    private const string PublicCollections = "/api/public/collections/";

    internal static async Task Run(HttpClient visitor, HttpClient owner, Member ownerMember, HttpClient friend, Member friendMember,
        HttpClient administrator, Guid ownedEdition, Guid wishlistEdition, string coverId)
    {
        var owned = new CollectionCopy { EditionId = ownedEdition, Notes = "A personal book inscription", Rating = 5, CurrentPage = 29, Condition = CopyCondition.NearMint };
        await Expect(owner.PostAsJsonAsync("/api/collection", owned), HttpStatusCode.OK);
        await Expect(owner.PostAsJsonAsync("/api/collection", owned with { Id = Guid.NewGuid() }), HttpStatusCode.OK);
        await Expect(owner.PostAsJsonAsync("/api/collection", owned with { Id = Guid.NewGuid(), EditionId = wishlistEdition, Ownership = OwnershipStatus.Wishlist, Condition = null }), HttpStatusCode.OK);
        var removed = await Json(owner.PostAsJsonAsync("/api/collection", owned with { Id = Guid.NewGuid() }));
        var removedCopy = removed.Deserialize<CollectionCopy>(CatalogService.Json)!;
        await Expect(owner.PostAsJsonAsync("/api/collection", removedCopy with { Deleted = true }), HttpStatusCode.OK);

        await Expect(visitor.GetAsync(Sharing), HttpStatusCode.Unauthorized);
        await Expect(visitor.PutAsJsonAsync(Sharing + "/public", new { enabled = true }), HttpStatusCode.Unauthorized);
        var ownerState = await Json(owner.GetAsync(Sharing));
        var ownerCode = ownerState.GetProperty("friendCode").GetString()!;
        var friendCode = (await Json(friend.GetAsync(Sharing))).GetProperty("friendCode").GetString()!;
        Check(ownerState.GetProperty("publicToken").ValueKind == JsonValueKind.Null && ownerState.GetProperty("relationships").GetArrayLength() == 0,
            "A new account started with public or friend access.");
        Check(ownerCode != friendCode && (await Json(owner.GetAsync(Sharing))).GetProperty("friendCode").GetString() == ownerCode, "Friend codes were not distinct and stable.");
        await Expect(visitor.GetAsync(PublicCollections + ownerCode), HttpStatusCode.NotFound);
        await Expect(Request(owner, ownerCode), HttpStatusCode.BadRequest);

        await Expect(Request(owner, friendCode), HttpStatusCode.NoContent);
        await Expect(Request(owner, friendCode), HttpStatusCode.NoContent);
        await Expect(Request(friend, ownerCode), HttpStatusCode.Conflict);
        var pending = await Relationship(owner, "outgoing", "Library member");
        Check(await Relationship(friend, "incoming", ownerMember.DisplayName) == pending, "Friends saw different requests.");
        var path = Sharing + "/relationships/" + pending;
        await Expect(owner.GetAsync(path + "/collection"), HttpStatusCode.NotFound);
        await Expect(friend.GetAsync(path + "/collection"), HttpStatusCode.NotFound);
        await Expect(owner.PostAsync(path + "/accept", null), HttpStatusCode.NotFound);
        await Expect(administrator.PostAsync(path + "/accept", null), HttpStatusCode.NotFound);
        await Expect(administrator.DeleteAsync(path), HttpStatusCode.NotFound);
        await Expect(friend.DeleteAsync(path), HttpStatusCode.NoContent);
        await Expect(friend.PostAsync(path + "/accept", null), HttpStatusCode.NotFound);
        await Expect(Request(friend, ownerCode), HttpStatusCode.NoContent);
        var cancelled = Sharing + "/relationships/" + await Relationship(friend, "outgoing", ownerMember.DisplayName);
        await Expect(friend.DeleteAsync(cancelled), HttpStatusCode.NoContent);
        await Expect(owner.PostAsync(cancelled + "/accept", null), HttpStatusCode.NotFound);

        await Expect(Request(friend, ownerCode), HttpStatusCode.NoContent);
        var id = await Relationship(owner, "incoming", "Library member");
        path = Sharing + "/relationships/" + id;
        await Expect(owner.PostAsync(path + "/accept", null), HttpStatusCode.NoContent);
        await Expect(owner.PostAsync(path + "/accept", null), HttpStatusCode.NoContent);
        await Expect(Request(owner, friendCode), HttpStatusCode.NoContent);
        Check(await Relationship(friend, "friends", ownerMember.DisplayName) == id, "An accepted friend could not find the owner.");
        Check(await Relationship(owner, "friends", "Library member") == id, "Friendship was not mutual.");
        await Expect(visitor.GetAsync(path + "/collection"), HttpStatusCode.Unauthorized);
        await Expect(administrator.GetAsync(path + "/collection"), HttpStatusCode.NotFound);
        var collection = await Json(friend.GetAsync(path + "/collection"));
        Check(collection.GetProperty("displayName").GetString() == ownerMember.DisplayName, "The wrong member's collection was returned.");
        var entry = collection.GetProperty("editions").EnumerateArray().Single();
        Check(entry.GetProperty("id").GetGuid() == ownedEdition && entry.GetProperty("count").GetInt32() == 2,
            "Owned copies were miscounted, or a wishlist/deleted copy was published.");
        Check(entry.GetProperty("metadata").GetProperty("coverAssetId").GetString() == coverId, "The approved cover was missing.");
        var emptyShelf = await Json(owner.GetAsync(path + "/collection"));
        Check(emptyShelf.GetProperty("editions").GetArrayLength() == 0, "An empty friend collection contained the reader's own books.");
        Check(emptyShelf.GetProperty("displayName").GetString() == "Library member", "Sharing published the email address in a legacy display name.");
        var disallowedValues = new[] { ownerCode, friendCode, owned.Notes, owned.Id.ToString(), ownerMember.Id.ToString(), friendMember.Id.ToString(), wishlistEdition.ToString() };
        Check(!disallowedValues.Any(value => collection.GetRawText().Contains(value, StringComparison.OrdinalIgnoreCase)), "Shared data included a private ID, note or friend code.");
        var privateProperties = new[] { "notes", "addedAt", "rating", "condition", "readingStatus", "currentPage", "finishedAt", "deleted", "revision", "ownership",
            "email", "memberId", "copyId", "friendCode", "publicToken", "isAdmin", "isOwner" };
        foreach (var property in privateProperties)
            Check(!collection.GetRawText().Contains($"\"{property}\":", StringComparison.OrdinalIgnoreCase), $"Shared data included the private field '{property}'.");

        var firstToken = (await SetPublic(owner, true)).GetProperty("publicToken").GetString()!;
        Check(firstToken != ownerCode && firstToken == (await SetPublic(owner, true)).GetProperty("publicToken").GetString(), "Public links were coupled to friend codes or changed on a retry.");
        Check(JsonElement.DeepEquals(collection, await Json(visitor.GetAsync(PublicCollections + firstToken))), "Anonymous and friend views exposed different fields.");
        var availability = $"/api/admin/definitions/{ownedEdition}/availability";
        await Expect(administrator.PostAsJsonAsync(availability, new ModerationEndpoints.Availability(true, "Test a withdrawn edition on shared shelves.")), HttpStatusCode.NoContent);
        Check((await Json(friend.GetAsync(path + "/collection"))).GetProperty("editions").GetArrayLength() == 0 &&
            (await Json(visitor.GetAsync(PublicCollections + firstToken))).GetProperty("editions").GetArrayLength() == 0, "A withdrawn edition remained shared.");
        await Expect(administrator.PostAsJsonAsync(availability, new ModerationEndpoints.Availability(false, "Restore the verified test fixture.")), HttpStatusCode.NoContent);
        await SetPublic(friend, false);
        await Expect(visitor.GetAsync(PublicCollections + firstToken), HttpStatusCode.OK);
        Check((await SetPublic(owner, false)).GetProperty("publicToken").ValueKind == JsonValueKind.Null, "Turning off sharing returned a public link.");
        await Expect(visitor.GetAsync(PublicCollections + firstToken), HttpStatusCode.NotFound);
        await Expect(friend.GetAsync(path + "/collection"), HttpStatusCode.OK);
        var newToken = (await SetPublic(owner, true)).GetProperty("publicToken").GetString()!;
        Check(newToken != firstToken, "Re-enabling public sharing revived a previously revoked link.");
        await Expect(visitor.GetAsync(PublicCollections + firstToken), HttpStatusCode.NotFound);
        await Expect(friend.DeleteAsync(path), HttpStatusCode.NoContent);
        await Expect(owner.GetAsync(path + "/collection"), HttpStatusCode.NotFound);
        await Expect(friend.GetAsync(path + "/collection"), HttpStatusCode.NotFound);
        await Expect(visitor.GetAsync(PublicCollections + newToken), HttpStatusCode.OK);
        await SetPublic(owner, false);
        await Expect(visitor.GetAsync(PublicCollections + newToken), HttpStatusCode.NotFound);
        await CheckPublicHandles(visitor, owner, friend, collection);
    }

    private static async Task CheckPublicHandles(HttpClient visitor, HttpClient owner, HttpClient friend, JsonElement expectedShelf)
    {
        const string byHandle = PublicCollections + "by-handle/";
        const string first = "bridge-42", renamed = "ten-forward";
        static Task<HttpResponseMessage> PutHandle(HttpClient client, string? handle) =>
            client.PutAsJsonAsync(Sharing + "/handle", new { handle });
        static async Task SaveHandle(HttpClient client, string? handle)
        {
            using var saved = await PutHandle(client, handle);
            saved.EnsureSuccessStatusCode();
            var state = await Json(client.GetAsync(Sharing));
            Check(state.GetProperty("publicHandle").GetString() == handle?.ToLowerInvariant(), "The member's saved public handle did not round-trip.");
        }

        await Expect(PutHandle(visitor, first), HttpStatusCode.Unauthorized);
        Check((await Json(owner.GetAsync(Sharing))).GetProperty("publicHandle").ValueKind == JsonValueKind.Null, "An account without a handle returned a public handle.");
        foreach (var invalid in new[] { "ab", new string('b', 31), "-bridge", "bridge-", "two--hyphens", "space here", "café", "bridge_42", "a/b" })
            await Expect(PutHandle(owner, invalid), HttpStatusCode.BadRequest);
        await SaveHandle(owner, "abc");
        await SaveHandle(owner, new string('b', 30));
        await SaveHandle(owner, "Bridge-42");
        await SaveHandle(owner, first);
        await Expect(PutHandle(friend, "BRIDGE-42"), HttpStatusCode.Conflict);
        await Expect(visitor.GetAsync(byHandle + first), HttpStatusCode.NotFound);
        var tokenPath = PublicCollections + (await SetPublic(owner, true)).GetProperty("publicToken").GetString();
        Check(JsonElement.DeepEquals(expectedShelf, await Json(visitor.GetAsync(byHandle + "BRIDGE-42"))), "The public handle exposed a different collection than the private sharing projection.");
        await SaveHandle(owner, renamed);
        await Expect(visitor.GetAsync(byHandle + first), HttpStatusCode.NotFound);
        await Expect(visitor.GetAsync(byHandle + renamed), HttpStatusCode.OK);
        await Expect(visitor.GetAsync(tokenPath), HttpStatusCode.OK);
        await SetPublic(owner, false);
        await Expect(visitor.GetAsync(byHandle + renamed), HttpStatusCode.NotFound);
        await Expect(visitor.GetAsync(tokenPath), HttpStatusCode.NotFound);
        await Expect(PutHandle(friend, renamed), HttpStatusCode.Conflict);
        Check((await Json(owner.GetAsync(Sharing))).GetProperty("publicHandle").GetString() == renamed, "Disabling a public collection dropped its chosen handle.");
        var renewedTokenPath = PublicCollections + (await SetPublic(owner, true)).GetProperty("publicToken").GetString();
        await Expect(visitor.GetAsync(byHandle + renamed), HttpStatusCode.OK);
        await Expect(visitor.GetAsync(tokenPath), HttpStatusCode.NotFound);
        await SaveHandle(owner, null);
        await Expect(visitor.GetAsync(byHandle + renamed), HttpStatusCode.NotFound);
        await Expect(visitor.GetAsync(renewedTokenPath), HttpStatusCode.OK);
        await SetPublic(owner, false);
        await SaveHandle(friend, renamed);
        await SaveHandle(friend, null);
    }

    internal static async Task PublicFriendship(LibraryDatabase db, HttpClient visitor, HttpClient owner, Guid ownerId, HttpClient reader)
    {
        const string statusPath = Sharing + "/public-friendship";
        const string requestPath = Sharing + "/public-requests";
        const string handle = "friendship-shelf";
        var token = (await SetPublic(owner, true)).GetProperty("publicToken").GetString()!;
        var readerToken = (await SetPublic(reader, true)).GetProperty("publicToken").GetString()!;
        var byHandle = statusPath + "?handle=" + handle;
        var byToken = statusPath + "?token=" + token;
        var toReader = statusPath + "?token=" + readerToken;
        using (var handleSaved = await owner.PutAsJsonAsync(Sharing + "/handle", new { handle }))
            handleSaved.EnsureSuccessStatusCode();
        using (var shelf = await visitor.GetAsync(PublicCollections + "by-handle/" + handle))
        {
            shelf.EnsureSuccessStatusCode();
            Check(shelf.Content.Headers.ContentLocation?.OriginalString == PublicCollections + token,
                "The handle response did not identify the exact public shelf being viewed.");
        }

        async Task Status(HttpClient client, string path, string expected)
        {
            var state = await Json(client.GetAsync(path));
            Check(state.GetProperty("status").GetString() == expected, $"Expected {expected} friendship status for {path}.");
            Check(!state.GetRawText().Contains(ownerId.ToString(), StringComparison.OrdinalIgnoreCase) && !state.TryGetProperty("friendCode", out _),
                "Checking a public friendship exposed the member ID or friend code.");
        }

        await Expect(visitor.GetAsync(byToken), HttpStatusCode.Unauthorized);
        await Expect(visitor.PostAsJsonAsync(requestPath, new { handle }), HttpStatusCode.Unauthorized);
        await Expect(reader.GetAsync(statusPath), HttpStatusCode.BadRequest);
        await Expect(reader.GetAsync(byToken + "&handle=" + handle), HttpStatusCode.BadRequest);
        await Expect(reader.PostAsJsonAsync(requestPath, new { }), HttpStatusCode.BadRequest);
        await Expect(reader.PostAsJsonAsync(requestPath, new { handle, token }), HttpStatusCode.BadRequest);
        await Status(owner, byToken, "self");
        await Expect(owner.PostAsJsonAsync(requestPath, new { handle }), HttpStatusCode.BadRequest);
        await Status(reader, byHandle, "none");
        await Expect(reader.PostAsJsonAsync(requestPath, new { token }), HttpStatusCode.NoContent);
        await Expect(reader.PostAsJsonAsync(requestPath, new { handle }), HttpStatusCode.NoContent);
        await Status(reader, byHandle, "outgoing");
        await Status(owner, toReader, "incoming");
        await Expect(owner.PostAsJsonAsync(requestPath, new { token = readerToken }), HttpStatusCode.Conflict);
        await Status(owner, toReader, "incoming");
        var settings = await Json(owner.GetAsync(Sharing));
        var pair = Sharing + "/relationships/" + settings.GetProperty("relationships").EnumerateArray().Single().GetProperty("id").GetGuid();
        await Expect(owner.PostAsync(pair + "/accept", null), HttpStatusCode.NoContent);
        await Status(reader, byToken, "friends");
        await Status(owner, toReader, "friends");
        await Expect(reader.PostAsJsonAsync(requestPath, new { handle }), HttpStatusCode.NoContent);
        await Expect(reader.DeleteAsync(pair), HttpStatusCode.NoContent);
        await Expect(reader.PostAsJsonAsync(requestPath, new { handle }), HttpStatusCode.NoContent);
        settings = await Json(reader.GetAsync(Sharing));
        await Expect(reader.DeleteAsync(Sharing + "/relationships/" + settings.GetProperty("relationships").EnumerateArray().Single().GetProperty("id").GetGuid()), HttpStatusCode.NoContent);

        async Task Unavailable()
        {
            using var shelf = await visitor.GetAsync(PublicCollections + "by-handle/" + handle);
            Check(shelf.StatusCode == HttpStatusCode.NotFound && shelf.Content.Headers.ContentLocation is null,
                "An unavailable shelf exposed its canonical public address.");
            await Expect(reader.GetAsync(byHandle), HttpStatusCode.NotFound);
            await Expect(reader.GetAsync(byToken), HttpStatusCode.NotFound);
            await Expect(reader.PostAsJsonAsync(requestPath, new { handle }), HttpStatusCode.NotFound);
            await Expect(reader.PostAsJsonAsync(requestPath, new { token }), HttpStatusCode.NotFound);
        }
        var member = db.Members.Where(m => m.Id == ownerId);
        await member.ExecuteUpdateAsync(change => change.SetProperty(m => m.Suspended, true));
        try { await Unavailable(); }
        finally { await member.ExecuteUpdateAsync(change => change.SetProperty(m => m.Suspended, false)); }
        await Status(reader, byHandle, "none");
        await SetPublic(owner, false);
        await Unavailable();
        await SetPublic(reader, false);
        using var cleared = await owner.PutAsJsonAsync(Sharing + "/handle", new { handle = (string?)null });
        cleared.EnsureSuccessStatusCode();
    }

    private static Task<HttpResponseMessage> Request(HttpClient client, string friendCode) =>
        client.PostAsJsonAsync(Sharing + "/requests", new { friendCode });

    private static Task<JsonElement> SetPublic(HttpClient client, bool enabled) =>
        Json(client.PutAsJsonAsync(Sharing + "/public", new { enabled }));

    private static async Task<Guid> Relationship(HttpClient client, string status, string displayName)
    {
        var state = await Json(client.GetAsync(Sharing));
        var relationship = state.GetProperty("relationships").EnumerateArray().Single();
        Check(relationship.GetProperty("displayName").GetString() == displayName && relationship.GetProperty("status").GetString() == status,
            $"Expected a single {status} relationship with {displayName}.");
        return relationship.GetProperty("id").GetGuid();
    }

    private static async Task<JsonElement> Json(Task<HttpResponseMessage> request)
    {
        using var response = await request;
        Check(response.IsSuccessStatusCode, $"{response.RequestMessage?.RequestUri} returned {response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        Check(response.Headers.CacheControl?.NoStore == true, "A sharing response could be stored in a cache.");
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static async Task Expect(Task<HttpResponseMessage> request, HttpStatusCode expected)
    {
        using var response = await request;
        Check(response.StatusCode == expected, $"{response.RequestMessage?.RequestUri} returned {response.StatusCode}, expected {expected}: {await response.Content.ReadAsStringAsync()}");
    }

    private static void Check(bool correct, string message)
    {
        if (!correct) throw new InvalidOperationException(message);
    }
}
