using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using StarfleetLibrary.Core;
using StarfleetLibrary.Server.Data;

namespace StarfleetLibrary.Server.Tests;

internal static class EditionLinkChecks
{
    public static async Task Run(LibraryDatabase db, HttpClient visitor, IReadOnlyList<HttpClient> clients)
    {
        var ebookWork = new Work { Title = "A Fury Scorned" };
        var printWork = new Work { Title = ebookWork.Title };
        db.AddRange(ebookWork, printWork);
        Definition Create(Work work, BookFormat format, string isbn, BookKind kind = BookKind.Book)
        {
            var metadata = new EditionMetadata { Title = work.Title, Publisher = "Fixture Press", Authors = "Pamela Sargent, George Zebrowski",
                Format = format, Isbn = isbn, BookNumber = "43", Series = TrekSeries.NextGeneration, Kind = kind,
                PublicationType = kind == BookKind.Book ? PublicationType.Novel : PublicationType.Comic };
            var edition = new Definition { WorkId = work.Id, Title = work.Title, Isbn13 = isbn, Version = 1,
                ApprovedMetadata = JsonSerializer.Serialize(metadata.Normalize(), CatalogService.Json) };
            db.Add(edition);
            return edition;
        }
        var ebook = Create(ebookWork, BookFormat.Ebook, "9780743421218");
        var print = Create(printWork, BookFormat.Paperback, "9780671527037");
        var sibling = Create(ebookWork, BookFormat.Hardcover, "9780306406164");
        var comicWork = new Work { Title = "A comic" };
        db.Add(comicWork);
        var comic = Create(comicWork, BookFormat.Paperback, "9780306406171", BookKind.Comic);
        var draft = new Definition { WorkId = printWork.Id, Title = "Unapproved related edition" };
        db.Add(draft);
        await db.SaveChangesAsync();
        var submitter = clients[0];
        var shopper = clients[3];
        var admin = clients[4];
        Task<HttpResponseMessage> Submit(HttpClient client, Definition from, Definition to, long currentVersion = 1, long anchorVersion = 1) =>
            client.PostAsJsonAsync($"/api/catalog/{from.Id}/link-proposals", new { baseVersion = currentVersion, targetEditionId = to.Id, targetVersion = anchorVersion });
        Task<HttpResponseMessage> Vote(HttpClient client, Guid id, bool confirmsWorkLink) =>
            client.PostAsJsonAsync($"/api/proposals/{id}/review", new { approve = true, confirmsMetadata = true, confirmsLicense = true, confirmsWorkLink });
        Task<HttpResponseMessage> Approve(Guid id, bool confirmsWorkLink) =>
            admin.PostAsJsonAsync($"/api/admin/proposals/{id}/approve", new { confirmsMetadata = true, confirmsLicense = true, confirmsWorkLink });
        Task<Definition> Current(Definition value) => db.Definitions.AsNoTracking().SingleAsync(d => d.Id == value.Id);
        await Expect(Submit(visitor, ebook, print), HttpStatusCode.Unauthorized);
        await Expect(Submit(submitter, ebook, ebook), HttpStatusCode.BadRequest);
        await Expect(Submit(submitter, ebook, sibling), HttpStatusCode.Conflict);
        await Expect(Submit(submitter, ebook, comic), HttpStatusCode.BadRequest);
        await Expect(Submit(submitter, ebook, print, anchorVersion: 99), HttpStatusCode.Conflict);
        var copy = new CollectionCopy { EditionId = ebook.Id, CurrentPage = 12, Notes = "Private inscription" };
        await Expect(shopper.PostAsJsonAsync("/api/collection", copy), HttpStatusCode.OK);
        var saved = await db.Copies.AsNoTracking().SingleAsync(c => c.Id == copy.Id);
        var scanUri = "/api/scan?code=" + print.Isbn13;
        var before = (await Json(shopper.GetAsync(scanUri))).GetProperty("matches")[0];
        Check(before.GetProperty("related").GetArrayLength() == 0, "Different works were already grouped.");
        var proposal = (await Json(Submit(submitter, ebook, print))).GetProperty("id").GetGuid();
        await Expect(Submit(submitter, ebook, print), HttpStatusCode.Conflict);
        await CheckLinkedGroup(visitor, admin, print, print);
        await CheckLinkedGroup(visitor, admin, ebook, ebook, sibling);
        await Expect(visitor.GetAsync($"/api/catalog/{draft.Id}/linked-editions"), HttpStatusCode.NotFound);
        var draftList = await Json(admin.GetAsync("/api/admin/definitions?q=Unapproved%20related%20edition"));
        Check(draftList.GetProperty("items")[0].GetProperty("linkedEditionCount").GetInt32() == 0,
            "The admin list marked an unapproved definition as linked.");
        var link = (await Json(shopper.GetAsync($"/api/proposals/{proposal}"))).GetProperty("workLink");
        Check(link.GetProperty("sourceWorkId").GetGuid() == ebookWork.Id && link.GetProperty("targetWorkId").GetGuid() == printWork.Id &&
            link.GetProperty("targetEdition").GetProperty("metadata").GetProperty("isbn").GetString() == print.Isbn13, "Review lost the target edition.");
        await Expect(Vote(submitter, proposal, true), HttpStatusCode.Forbidden);
        await Expect(Vote(clients[1], proposal, false), HttpStatusCode.BadRequest);
        await Expect(Approve(proposal, false), HttpStatusCode.BadRequest);
        var replacement = new CatalogEndpoints.Submission(JsonSerializer.Deserialize<EditionMetadata>(ebook.ApprovedMetadata!, CatalogService.Json)!,
            ebook.Id, 1, null, proposal);
        await Expect(submitter.PostAsJsonAsync("/api/proposals", replacement), HttpStatusCode.Conflict);
        await Expect(Vote(clients[1], proposal, true), HttpStatusCode.OK);
        await Expect(Vote(clients[2], proposal, true), HttpStatusCode.OK);
        Check((await Current(ebook)).WorkId == ebookWork.Id, "An unapproved link moved the source.");
        await Expect(Vote(clients[3], proposal, true), HttpStatusCode.OK);
        var moved = await Current(ebook);
        Check(moved.WorkId == printWork.Id && moved.Version == 2 && moved.ApprovedMetadata == ebook.ApprovedMetadata &&
            (await Current(print)).Version == 1 && (await Current(sibling)).WorkId == ebookWork.Id, "Approval modified unrelated editions.");
        await CheckLinkedGroup(visitor, admin, print, print, ebook);
        await CheckLinkedGroup(visitor, admin, sibling, sibling);
        var after = (await Json(shopper.GetAsync(scanUri))).GetProperty("matches")[0];
        Check(after.GetProperty("owned").GetInt32() == 0 &&
            after.GetProperty("related").EnumerateArray().Single().GetProperty("edition").GetProperty("id").GetGuid() == ebook.Id,
            "An exact paperback scan failed to distinguish the member's linked ebook.");
        var copyAfter = await db.Copies.AsNoTracking().SingleAsync(c => c.Id == copy.Id);
        Check(copyAfter.EditionId == ebook.Id && copyAfter.Revision == saved.Revision && copyAfter.Data == saved.Data, "Link approval rewrote a copy.");
        var history = await Json(visitor.GetAsync($"/api/catalog/{ebook.Id}/history"));
        Check(history[0].GetProperty("targetEditionId").GetGuid() == print.Id, "The approved link is missing in revision history.");

        var second = (await Json(Submit(submitter, sibling, print))).GetProperty("id").GetGuid();
        await db.Definitions.Where(d => d.Id == print.Id).ExecuteUpdateAsync(set => set.SetProperty(d => d.Version, 2L));
        await Expect(Approve(second, true), HttpStatusCode.Conflict);
        Check((await Current(sibling)).WorkId == ebookWork.Id, "An administrator approved a stale link.");
        var next = (await Json(Submit(submitter, sibling, ebook, anchorVersion: 2))).GetProperty("id").GetGuid();
        await db.Definitions.Where(d => d.Id == ebook.Id).ExecuteUpdateAsync(set => set.SetProperty(d => d.Withdrawn, true));
        await CheckLinkedGroup(visitor, admin, print, print);
        await Expect(visitor.GetAsync($"/api/catalog/{ebook.Id}/linked-editions"), HttpStatusCode.NotFound);
        var withdrawn = await Json(admin.GetAsync($"/api/admin/definitions/{ebook.Id}"));
        Check(withdrawn.GetProperty("linkedEditionCount").GetInt32() == 0, "A withdrawn edition retained its indicator.");
        await Expect(Approve(next, true), HttpStatusCode.Conflict);
        await db.Definitions.Where(d => d.Id == ebook.Id).ExecuteUpdateAsync(set => set.SetProperty(d => d.Withdrawn, false));
        await Expect(admin.PostAsJsonAsync($"/api/admin/proposals/{next}/approve", new { }), HttpStatusCode.NoContent);
        Check((await Current(sibling)).WorkId == printWork.Id, "A direct administrator approval failed to link the edition.");
        var lastPage = await Json(visitor.GetAsync("/api/catalog?q=A%20Fury%20Scorned&skip=2"));
        var lastEdition = lastPage.GetProperty("editions").EnumerateArray().Single();
        Check(lastEdition.GetProperty("linkedEditionCount").GetInt32() == 3, "The count was limited to the catalog page.");
    }

    private static async Task CheckLinkedGroup(HttpClient visitor, HttpClient admin, Definition anchor, params Definition[] expected)
    {
        var catalog = await Json(visitor.GetAsync($"/api/catalog?q={anchor.Isbn13}"));
        var adminList = await Json(admin.GetAsync($"/api/admin/definitions?q={anchor.Isbn13}"));
        var details = await Json(visitor.GetAsync($"/api/catalog/{anchor.Id}"));
        var adminDetails = await Json(admin.GetAsync($"/api/admin/definitions/{anchor.Id}"));
        foreach (var row in new[] { catalog.GetProperty("editions").EnumerateArray().Single(),
            adminList.GetProperty("items").EnumerateArray().Single(), details, adminDetails })
            Check(row.GetProperty("linkedEditionCount").GetInt32() == expected.Length, "Filtering by one ISBN changed the group count.");

        var linked = await Json(visitor.GetAsync($"/api/catalog/{anchor.Id}/linked-editions"));
        var editions = linked.GetProperty("editions").EnumerateArray().ToDictionary(row => row.GetProperty("id").GetGuid());
        Check(editions.Keys.ToHashSet().SetEquals(expected.Select(d => d.Id)), "The public list did not match the approved work group.");
        foreach (var edition in expected)
        {
            var row = editions[edition.Id];
            Check(row.GetProperty("linkedEditionCount").GetInt32() == expected.Length &&
                row.GetProperty("metadata").GetProperty("isbn").GetString() == edition.Isbn13, "Linked edition details were incorrect.");
        }
    }

    private static async Task<JsonElement> Json(Task<HttpResponseMessage> request)
    {
        using var response = await request;
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }
    private static async Task Expect(Task<HttpResponseMessage> request, HttpStatusCode expected)
    {
        using var response = await request;
        Check(response.StatusCode == expected, $"{response.RequestMessage?.RequestUri?.AbsolutePath}: expected {expected}, received {response.StatusCode}. {await response.Content.ReadAsStringAsync()}");
    }
    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }
}
