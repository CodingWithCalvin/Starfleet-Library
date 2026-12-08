using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using StarfleetLibrary.Core;
using StarfleetLibrary.Server.Data;

namespace StarfleetLibrary.Server.Tests;

internal static class AdminApprovalChecks
{
    public static async Task Run(LibraryDatabase db, HttpClient guest, IReadOnlyList<HttpClient> clients, IReadOnlyList<Member> members, EditionMetadata template)
    {
        var admin = clients[4];
        var owner = clients[5];
        var reader = clients[3];
        const string reason = "Verified the imprint, edition and licensing against the publisher record.";
        var edition = template with { Title = "Zenith approval fixture", Isbn = "", PublisherIdentifier = "TEST-ZENITH-01", OfficialSourceUrl = null, EligibilityNotes = null };
        var request = new CatalogEndpoints.Submission(edition, null, 0, null, null);
        Check(await db.BootstrapImports.AnyAsync(b => b.ClosedAt != null), "The fixture must exercise ongoing approval after the initial catalog closed.");
        var workbook = SpreadsheetChecks.Workbook(["Title", "Author", "Format", "Ownership", "Notes"],
            [edition.Title, edition.Authors, "Paperback", "Wishlist", "Private approval fixture"]);
        var uploaded = await Json(reader.PostAsync("/api/spreadsheet-imports/", new ByteArrayContent(workbook)));
        Check(uploaded.GetProperty("queued").GetInt32() == 1, "The unknown edition did not enter validation.");
        var queue = await Json(admin.GetAsync("/api/spreadsheet-imports/validation"));
        var candidate = queue.EnumerateArray().Single(row => row.GetProperty("title").GetString() == edition.Title);
        var submission = await Json(admin.PostAsJsonAsync($"/api/spreadsheet-imports/validation/{candidate.GetProperty("id").GetGuid()}/submit", request));
        var id = submission.GetProperty("id").GetGuid();
        var editionId = submission.GetProperty("editionId").GetGuid();
        var publicUrl = $"/api/catalog/{editionId}";
        const string query = "?q=Zenith%20approval%20fixture";
        const string adminList = "/api/admin/definitions" + query + "&includeMetadata=true";
        const string publicList = "/api/catalog" + query + "&includeMetadata=true";
        async Task<JsonElement> AdminRow(HttpClient client) =>
            (await Json(client.GetAsync(adminList))).GetProperty("items").EnumerateArray().Single();
        await Expect(guest.GetAsync(adminList), HttpStatusCode.Unauthorized);
        await Expect(reader.GetAsync(adminList), HttpStatusCode.Forbidden);
        var unpublished = await AdminRow(admin);
        Check(unpublished.GetProperty("id").GetGuid() == editionId && unpublished.GetProperty("workId").GetGuid() != Guid.Empty &&
            unpublished.GetProperty("version").GetInt32() == 0 && !unpublished.GetProperty("withdrawn").GetBoolean() &&
            unpublished.GetProperty("pendingProposalId").GetGuid() == id && unpublished.GetProperty("pendingProposal").GetProperty("id").GetGuid() == id &&
            unpublished.GetProperty("metadata").GetProperty("publisherIdentifier").GetString() == edition.PublisherIdentifier &&
            unpublished.GetProperty("featuredCoverAssetId").ValueKind == JsonValueKind.Null && unpublished.GetProperty("linkedEditionCount").GetInt32() == 0,
            "The admin catalog did not return the pending edition and its proposed metadata.");
        var compact = (await Json(admin.GetAsync("/api/admin/definitions" + query))).GetProperty("items")[0];
        Check(!compact.TryGetProperty("metadata", out _) && !compact.TryGetProperty("featuredCoverAssetId", out _),
            "The summary list began returning full edition data without an opt-in.");
        var emptyPage = await Json(admin.GetAsync(adminList + "&skip=1"));
        Check(emptyPage.GetProperty("total").GetInt32() == 1 && emptyPage.GetProperty("items").GetArrayLength() == 0,
            "The enriched catalog ignored the page offset.");
        Check((await Json(reader.GetAsync(publicList))).GetProperty("total").GetInt32() == 0,
            "An unpublished edition appeared in the member catalog.");
        Task<HttpResponseMessage> Approve(HttpClient actor, Guid proposal) =>
            actor.PostAsJsonAsync($"/api/admin/proposals/{proposal}/approve", new { });
        await Expect(Approve(guest, id), HttpStatusCode.Unauthorized);
        await Expect(Approve(reader, id), HttpStatusCode.Forbidden);
        await Expect(Approve(admin, Guid.NewGuid()), HttpStatusCode.NotFound);
        var approveUrl = $"/api/admin/proposals/{id}/approve";
        await Expect(admin.PostAsJsonAsync(approveUrl, new { reason = new string('a', 2001) }), HttpStatusCode.BadRequest);
        await Expect(admin.PostAsJsonAsync(approveUrl, new { confirmsMetadata = true, confirmsLicense = false }), HttpStatusCode.BadRequest);
        await Expect(admin.PostAsJsonAsync(approveUrl, new { confirmsMetadata = false, confirmsLicense = true }), HttpStatusCode.BadRequest);
        await Expect(admin.PostAsJsonAsync($"/api/proposals/{id}/review", new CatalogEndpoints.ReviewRequest(true, true, true, "")), HttpStatusCode.Forbidden);
        // Stored submissions can predate current evidence rules. The administrator must still approve a valid edition.
        var draft = db.Proposals.Where(p => p.Id == id);
        var original = await draft.Select(p => p.Metadata).SingleAsync();
        var invalidSource = JsonSerializer.Serialize(edition with { OfficialSourceUrl = "http://example.org/book" }, CatalogService.Json);
        await draft.ExecuteUpdateAsync(q => q.SetProperty(p => p.Metadata, invalidSource));
        try { await Expect(Approve(admin, id), HttpStatusCode.BadRequest); }
        finally { await draft.ExecuteUpdateAsync(q => q.SetProperty(p => p.Metadata, original)); }
        await Expect(guest.GetAsync(publicUrl), HttpStatusCode.NotFound);
        await Expect(Approve(admin, id), HttpStatusCode.NoContent);
        await Expect(Approve(admin, id), HttpStatusCode.Conflict);
        await CheckDecision(id, members[4].Id, members[4].Id, "");
        var published = await Json(guest.GetAsync(publicUrl));
        Check(published.GetProperty("metadata").GetProperty("officialSourceUrl").GetString() == "",
            "Publication without a source link did not preserve the empty field");
        Check(published.GetProperty("version").GetInt32() == 1 && published.GetProperty("metadata").GetProperty("title").GetString() == edition.Title,
            "An administrator's own submission did not publish exactly once.");
        var collection = await Json(reader.GetAsync("/api/collection"));
        var linked = collection.GetProperty("copies").EnumerateArray().Single(c => c.GetProperty("editionId").GetGuid() == editionId);
        Check(linked.GetProperty("ownership").GetInt32() == (int)OwnershipStatus.Wishlist && linked.GetProperty("notes").GetString() == "Private approval fixture",
            "Administrative publication did not release the waiting reader's wishlist copy.");
        await Expect(admin.PostAsJsonAsync("/api/collection", new CollectionCopy { EditionId = editionId }), HttpStatusCode.OK);

        var correction = request with { EditionId = editionId, BaseVersion = 1, Metadata = edition with { Title = edition.Title + " revised" } };
        var winning = (await Json(reader.PostAsJsonAsync("/api/proposals", correction))).GetProperty("id").GetGuid();
        var stale = (await Json(owner.PostAsJsonAsync("/api/proposals", correction))).GetProperty("id").GetGuid();
        var current = await AdminRow(owner);
        var memberRow = (await Json(reader.GetAsync(publicList))).GetProperty("editions")[0];
        Check(current.GetProperty("metadata").GetProperty("title").GetString() == edition.Title &&
            current.GetProperty("pendingProposalId").ValueKind == JsonValueKind.String && current.GetProperty("linkedEditionCount").GetInt32() == 1 &&
            memberRow.GetProperty("metadata").GetProperty("title").GetString() == edition.Title && !memberRow.TryGetProperty("pendingProposalId", out _),
            "The catalog replaced published metadata with a pending correction or exposed its moderation data to a member.");
        var reviewUrl = $"/api/proposals/{stale}/review";
        await Expect(reader.PostAsJsonAsync(reviewUrl, new { approve = false, confirmsLicense = false, confirmsMetadata = false }), HttpStatusCode.BadRequest);
        await Expect(reader.PostAsJsonAsync(reviewUrl, new { approve = true, confirmsLicense = true, confirmsMetadata = true }), HttpStatusCode.OK);
        Task<HttpResponseMessage> Availability(bool withdrawn) =>
            owner.PostAsJsonAsync($"/api/admin/definitions/{editionId}/availability", new { withdrawn, reason = "Fixture availability change" });
        await Expect(Availability(true), HttpStatusCode.NoContent);
        var withdrawn = await AdminRow(owner);
        Check(withdrawn.GetProperty("withdrawn").GetBoolean() && withdrawn.GetProperty("metadata").GetProperty("title").GetString() == edition.Title &&
            withdrawn.GetProperty("pendingProposalId").ValueKind == JsonValueKind.Null && withdrawn.GetProperty("linkedEditionCount").GetInt32() == 0 &&
            (await Json(guest.GetAsync(publicList))).GetProperty("total").GetInt32() == 0,
            "The admin catalog failed to preserve withdrawn metadata or the public catalog exposed the withdrawn edition.");
        await Expect(Approve(owner, winning), HttpStatusCode.Conflict);
        await Expect(Availability(false), HttpStatusCode.NoContent);
        await Expect(owner.PostAsJsonAsync($"/api/admin/proposals/{winning}/approve", new { reason = " " + reason + " ", confirmsLicense = true, confirmsMetadata = true }), HttpStatusCode.NoContent);
        await Expect(Approve(owner, stale), HttpStatusCode.Conflict);
        await CheckDecision(winning, members[5].Id, members[3].Id, reason);
        var history = await Json(guest.GetAsync(publicUrl + "/history"));
        Check(history.GetArrayLength() == 2 && history.EnumerateArray().All(h => h.GetProperty("approvalSource").GetString() == "administrator" && !h.GetProperty("initialImport").GetBoolean())
            && !history.GetRawText().Contains(reason), "Public history misattributed an administrator decision or published its private reason.");
        var shelf = await Json(reader.GetAsync("/api/collection"));
        var updated = shelf.GetProperty("editions").EnumerateArray().Single(e => e.GetProperty("id").GetGuid() == editionId);
        Check(updated.GetProperty("metadata").GetProperty("title").GetString() == correction.Metadata.Title && updated.GetProperty("version").GetInt32() == 2,
            "An approved correction did not reach an existing copy or a stale proposal published over it.");

        var orphan = new Definition { Title = "Unpublished catalog fallback", WorkId = unpublished.GetProperty("workId").GetGuid(), Isbn13 = "9780000000002" };
        db.Add(orphan);
        await db.SaveChangesAsync();
        var orphanPage = await Json(admin.GetAsync("/api/admin/definitions?q=Unpublished%20catalog%20fallback&includeMetadata=true"));
        var fallback = orphanPage.GetProperty("items")[0].GetProperty("metadata");
        Check(fallback.GetProperty("title").GetString() == orphan.Title && fallback.GetProperty("isbn").GetString() == orphan.Isbn13 &&
            !fallback.TryGetProperty("format", out _), "Missing metadata should preserve known identifiers without inventing an edition format.");

        async Task CheckDecision(Guid proposal, Guid actor, Guid author, string expectedReason)
        {
            var details = await Json(reader.GetAsync($"/api/proposals/{proposal}"));
            Check(details.GetProperty("approvalSource").GetString() == "administrator" && details.GetProperty("submitterId").GetGuid() == author &&
                details.GetProperty("reviews").GetArrayLength() == 0, "The approval created fake peer votes or reassigned authorship.");
            var audit = await db.Audit.Where(e => e.SubjectId == proposal).ToListAsync();
            var decision = audit.Single(e => e.Action == "proposal.admin-approved");
            var publication = audit.Single(e => e.Action == "definition.published");
            Check(decision.ActorId == actor && decision.Reason == expectedReason && publication.ActorId == actor && publication.Reason.Contains("approved by an administrator."),
                "The audit failed to record the actual approving member and moderation reason.");
        }
    }

    private static async Task<JsonElement> Json(Task<HttpResponseMessage> request)
    {
        using var message = await request;
        message.EnsureSuccessStatusCode();
        return await message.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static async Task Expect(Task<HttpResponseMessage> request, HttpStatusCode status)
    {
        using var response = await request;
        Check(response.StatusCode == status, $"{response.RequestMessage?.RequestUri?.AbsolutePath}: expected {status}, got {response.StatusCode}.");
    }

    private static void Check(bool valid, string message)
    {
        if (!valid) throw new InvalidOperationException(message);
    }
}
