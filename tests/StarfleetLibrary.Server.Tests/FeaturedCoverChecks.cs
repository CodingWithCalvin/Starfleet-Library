using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using StarfleetLibrary.Core;
using StarfleetLibrary.Server.Data;

namespace StarfleetLibrary.Server.Tests;

internal static class FeaturedCoverChecks
{
    public static async Task Run(LibraryDatabase db, HttpClient visitor, IReadOnlyList<HttpClient> clients)
    {
        var cataloger = clients[0];
        var admin = clients[4];
        var reader = clients[2];
        var firstWork = new Work { Title = "Featured cover fixture" };
        var otherWork = new Work { Title = firstWork.Title };
        db.AddRange(firstWork, otherWork);
        Definition Make(Work work, BookFormat format, char? key)
        {
            string? asset = key is null ? null : new string(key.Value, 64);
            if (asset != null) db.Add(new CoverAsset { Id = asset, Width = 400, Height = 600, Bytes = 5000 });
            var m = new EditionMetadata { Title = work.Title, Authors = "Fixture author", Publisher = "Test Press",
                PublisherIdentifier = Guid.NewGuid().ToString(), Format = format, CoverAssetId = asset };
            var d = new Definition { WorkId = work.Id, Title = m.Title, Version = 1, ApprovedMetadata = JsonSerializer.Serialize(m.Normalize(), CatalogService.Json),
                CoverAssetId = asset };
            db.Add(d);
            return d;
        }
        var paperback = Make(firstWork, BookFormat.Paperback, 'b');
        var hardcover = Make(firstWork, BookFormat.Hardcover, 'c');
        var ebook = Make(otherWork, BookFormat.Ebook, 'd');
        var noArt = Make(firstWork, BookFormat.Audiobook, null);
        await db.SaveChangesAsync();
        var copy = new CollectionCopy { EditionId = paperback.Id, Notes = "Personal notes" };
        await Ok(reader.PostAsJsonAsync("/api/collection", copy));
        Task<HttpResponseMessage> Propose(HttpClient actor, Definition from, Definition chosen, long sourceVersion = 1, long chosenVersion = 1) =>
            actor.PostAsJsonAsync($"/api/catalog/{from.Id}/cover-proposals", new { baseVersion = sourceVersion, coverEditionId = chosen.Id, coverVersion = chosenVersion });
        Task<HttpResponseMessage> Approve(Guid id, bool choice, bool link = false) => admin.PostAsJsonAsync($"/api/admin/proposals/{id}/approve",
            new { confirmsMetadata = true, confirmsLicense = true, confirmsWorkCover = choice, confirmsWorkLink = link });
        Task<HttpResponseMessage> Vote(HttpClient actor, Guid id, bool choice) => actor.PostAsJsonAsync($"/api/proposals/{id}/review",
            new { approve = true, confirmsMetadata = true, confirmsLicense = true, confirmsWorkCover = choice });
        Task<JsonElement> Public(Definition d) => Json(visitor.GetAsync($"/api/catalog/{d.Id}"));
        static string? Featured(JsonElement edition) => edition.TryGetProperty("featuredCoverAssetId", out var f) ? f.GetString() : null;
        var options = await Json(cataloger.GetAsync($"/api/catalog/{paperback.Id}/cover-options"));
        var eligible = options.GetProperty("editions").EnumerateArray().Select(e => e.GetProperty("id").GetGuid()).ToHashSet();
        Check(eligible.SetEquals([paperback.Id, hardcover.Id]), "The selection offered an unrelated edition or missing artwork.");
        await Expect(Propose(visitor, paperback, hardcover), HttpStatusCode.Unauthorized);
        await Invalid(Propose(cataloger, paperback, ebook));
        await Invalid(Propose(cataloger, paperback, noArt));
        var first = (await Json(Propose(cataloger, paperback, hardcover))).GetProperty("id").GetGuid();
        var pending = (await Json(reader.GetAsync($"/api/proposals/{first}"))).GetProperty("workCover");
        Check(pending.GetProperty("edition").GetProperty("id").GetGuid() == hardcover.Id && Featured(await Public(paperback)) == null,
            "A pending proposal was applied early or lost the selected artwork.");
        await Expect(Vote(clients[1], first, false), HttpStatusCode.BadRequest);
        await Expect(Approve(first, false), HttpStatusCode.BadRequest);
        foreach (var voter in clients.Skip(1).Take(3)) await Ok(Vote(voter, first, true));
        var approved = await Public(paperback);
        Check(Featured(approved) == hardcover.CoverAssetId && approved.GetProperty("metadata").GetProperty("coverAssetId").GetString() == paperback.CoverAssetId,
            "The work preference replaced or failed to accompany the paperback cover.");
        var adminList = (await Json(admin.GetAsync("/api/admin/definitions?q=Featured%20cover%20fixture&includeMetadata=true"))).GetProperty("items");
        var adminPaperback = adminList.EnumerateArray().Single(e => e.GetProperty("id").GetGuid() == paperback.Id);
        Check(Featured(adminPaperback) == hardcover.CoverAssetId && adminPaperback.GetProperty("metadata").GetProperty("coverAssetId").GetString() == paperback.CoverAssetId,
            "The admin catalog failed to distinguish the featured group cover from the edition cover.");
        var own = (await Json(reader.GetAsync("/api/collection"))).GetProperty("editions").EnumerateArray().Single(e => e.GetProperty("id").GetGuid() == paperback.Id);
        Check(Featured(own) == hardcover.CoverAssetId, "The member cannot see the featured cover of a format they don't own.");
        var publicToken = (await Json(reader.PutAsJsonAsync("/api/sharing/public", new { enabled = true }))).GetProperty("publicToken").GetString();
        var shared = (await Json(visitor.GetAsync("/api/public/collections/" + publicToken))).GetProperty("editions").EnumerateArray()
            .Single(e => e.GetProperty("id").GetGuid() == paperback.Id);
        Check(Featured(shared) == hardcover.CoverAssetId && shared.GetProperty("metadata").GetProperty("coverAssetId").GetString() == paperback.CoverAssetId,
            "The public collection did not preserve the edition artwork alongside the featured cover.");
        await Ok(reader.PutAsJsonAsync("/api/sharing/public", new { enabled = false }));
        long targetVersion = approved.GetProperty("version").GetInt64();
        var standalone = (await Json(Propose(cataloger, hardcover, paperback, chosenVersion: targetVersion))).GetProperty("id").GetGuid();
        var body = new { baseVersion = 1, targetEditionId = paperback.Id, targetVersion, coverEditionId = ebook.Id };
        var combo = (await Json(cataloger.PostAsJsonAsync($"/api/catalog/{ebook.Id}/link-proposals", body))).GetProperty("id").GetGuid();
        await Expect(Approve(combo, false, true), HttpStatusCode.BadRequest);
        await Expect(Approve(combo, true, false), HttpStatusCode.BadRequest);
        Check(Featured(await Public(paperback)) == hardcover.CoverAssetId, "A failed link approval changed the cover.");
        await Expect(admin.PostAsJsonAsync($"/api/admin/proposals/{combo}/approve", new { }), HttpStatusCode.NoContent);
        Check(Featured(await Public(paperback)) == ebook.CoverAssetId && (await Public(ebook)).GetProperty("workId").GetGuid() == firstWork.Id,
            "Combined approval did not link the work and select its artwork together.");
        await Expect(Approve(standalone, true), HttpStatusCode.Conflict);
        await db.Definitions.Where(d => d.Id == ebook.Id).ExecuteUpdateAsync(set => set.SetProperty(d => d.Withdrawn, true));
        Check(Featured(await Public(paperback)) != ebook.CoverAssetId, "The catalog disclosed withdrawn featured artwork.");
        var newChoice = (await Json(Propose(cataloger, hardcover, hardcover))).GetProperty("id").GetGuid();
        await Expect(admin.PostAsJsonAsync($"/api/admin/proposals/{newChoice}/approve", new { }), HttpStatusCode.NoContent);
        Check(Featured(await Public(paperback)) == hardcover.CoverAssetId, "Direct approval did not apply the selected cover.");
    }

    private static async Task<JsonElement> Json(Task<HttpResponseMessage> request)
    {
        using var response = await request;
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }
    private static async Task Ok(Task<HttpResponseMessage> request)
    {
        using var response = await request;
        response.EnsureSuccessStatusCode();
    }
    private static async Task Expect(Task<HttpResponseMessage> request, HttpStatusCode status)
    {
        using var response = await request;
        Check(response.StatusCode == status, $"{response.RequestMessage?.RequestUri?.AbsolutePath}: expected {status}, got {response.StatusCode}.");
    }
    private static async Task Invalid(Task<HttpResponseMessage> request)
    {
        using var response = await request;
        Check(response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Conflict, "An invalid cover choice was accepted.");
    }
    private static void Check(bool valid, string message)
    {
        if (!valid) throw new InvalidOperationException(message);
    }
}
