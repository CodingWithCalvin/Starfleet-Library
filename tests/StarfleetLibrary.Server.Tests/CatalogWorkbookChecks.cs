using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Xml.Linq;
using Microsoft.EntityFrameworkCore;
using StarfleetLibrary.Core;
using StarfleetLibrary.Server.Data;

namespace StarfleetLibrary.Server.Tests;

internal static class CatalogWorkbookChecks
{
    private const string Root = "/api/admin/catalog-workbook";
    private const string Excel = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    public static async Task Run(LibraryDatabase db, HttpClient visitor, HttpClient member, Guid memberId, HttpClient admin, HttpClient owner)
    {
        foreach (var (client, expected) in new[] { (visitor, HttpStatusCode.Unauthorized), (member, HttpStatusCode.Forbidden) })
        {
            foreach (var action in new[] { "template", "export" })
            {
                using var unavailable = await client.GetAsync($"{Root}/{action}");
                Check(unavailable.StatusCode == expected, $"Workbook {action} access returned {unavailable.StatusCode}, expected {expected}.");
            }
            using var invalid = await Upload(client, [1, 2, 3]);
            Check(invalid.StatusCode == expected, "Import parsed the workbook before checking administrator access.");
        }
        using (var invalidToken = new HttpRequestMessage(HttpMethod.Post, Root + "/import") { Content = Content([1, 2, 3]) })
        {
            invalidToken.Headers.Add("X-CSRF-Token", "invalid");
            using var response = await admin.SendAsync(invalidToken);
            Check(response.StatusCode == HttpStatusCode.Forbidden, "Administrator import accepted an invalid CSRF token.");
        }

        // This older approved edition has a DS9 arc filed under Voyager.
        var original = new EditionMetadata { Title = "Workbook fixture", Authors = "Fixture Writer, Jr.;  Second Author", Publisher = "Pocket Books/Star Trek",
            AuthorIds = [(await db.Authors.SingleAsync(a => a.Name == "Fixture Writer, Jr.")).Id,
                (await db.Authors.SingleAsync(a => a.Name == "Second Author")).Id],
            PublisherIdentifier = "Workbook-Original", Format = BookFormat.Hardcover, PageCount = 210, Series = TrekSeries.Voyager, StoryArcId = "avatar" };
        var work = new Work { Title = original.Title };
        var edition = new Definition { WorkId = work.Id, Title = original.Title, Version = 2,
            ApprovedMetadata = JsonSerializer.Serialize(original, CatalogService.Json) };
        var retired = new Definition { WorkId = work.Id, Title = "Withdrawn workbook fixture", Version = 1, Withdrawn = true,
            ApprovedMetadata = JsonSerializer.Serialize(original with { Title = "Withdrawn workbook fixture", Publisher = "Withdrawn Fixture Press", PublisherIdentifier = "Workbook-Withdrawn" }, CatalogService.Json) };
        var copy = new CollectionCopy { EditionId = edition.Id, CurrentPage = 29, Rating = 4, Condition = CopyCondition.Good, Notes = "Private workbook fixture note" };
        var copyData = JsonSerializer.Serialize(copy, CatalogService.Json);
        db.AddRange(work, edition, retired, new PersonalCopy { MemberId = memberId, Id = copy.Id, EditionId = edition.Id, Revision = 1, Data = copyData });
        await db.SaveChangesAsync();
        var copyCount = await db.Copies.CountAsync();
        var proposalCount = await db.Proposals.CountAsync();
        var approvedCount = await db.Definitions.CountAsync(d => d.Version > 0 && !d.Withdrawn);

        foreach (var curator in new[] { admin, owner })
        {
            var template = await Download(curator, "template");
            Check((await CatalogWorkbook.ReadAsync(new MemoryStream(template))).Count == 0, "The starter workbook contains editions.");
            var export = await Download(curator, "export");
            var rows = await CatalogWorkbook.ReadAsync(new MemoryStream(export));
            Check(rows.Single(r => r.EditionId == edition.Id).Metadata.Authors == "Fixture Writer, Jr., Second Author",
                "The workbook did not standardize legacy author separators.");
            Check(rows.Count == approvedCount && rows.Any(r => r.EditionId == edition.Id && r.Version == 2 && r.Metadata.Publisher == "Pocket Books") &&
                rows.All(r => r.EditionId != retired.Id), "The export did not select current available editions.");
            using var zip = new ZipArchive(new MemoryStream(export));
            using var sheet = zip.Entries.Single(e => e.FullName.StartsWith("xl/worksheets/") && e.FullName.EndsWith(".xml")).Open();
            XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
            var cells = XDocument.Load(sheet).Descendants(ns + "t").Select(t => t.Value).ToHashSet(StringComparer.OrdinalIgnoreCase);
            Check(!cells.Overlaps(["Copy ID", "Member ID", "Condition", "Ownership", "Current page", "Reading status", "Notes", "Rating",
                copy.Notes, copy.Id.ToString(), memberId.ToString()]), "The catalog workbook contained personal collection data.");
            var roundTrip = await Import(curator, export);
            Counts(roundTrip, 0, 0, approvedCount, 0);
        }
        Check(await db.Proposals.CountAsync() == proposalCount, "Reimporting an unchanged catalog created a proposal.");
        var byPublisherId = SpreadsheetChecks.Workbook(["Publisher identifier","Publisher","Title"],
            [original.PublisherIdentifier, "Pocket", original.Title]);
        Counts(await Import(owner, byPublisherId), 0, 0, 1, 0);

        var directory = await visitor.GetFromJsonAsync<JsonElement>("/api/catalog/publishers");
        var names = directory.GetProperty("publishers").EnumerateArray().Select(p => p.GetString()).ToArray();
        foreach (var (raw, expected) in new[] {
            ("Pocket Books, Pocket Books/Star Trek", "Pocket Books"), ("  pocket   books / Simon & Schuster ", "Pocket Books"),
            ("Pioneer, Las Vegas, NV: Pioneer Books, In, Brand: Las Vegas, NV: Pioneer Books, In", "Pioneer Books"),
            ("DK (Dorling Kindersley)", "DK"), ("Pocket Star", "Pocket Star"), ("Star Trek", "Star Trek"),
            ("Gallery Books", "Gallery Books"), ("DK Children", "DK Children")
        })
            Check((original with { Publisher = raw }).Normalize().Publisher == expected, $"Unexpected publisher for {raw}.");
        Check(names.Contains("Pocket Books") && !names.Contains(original.Publisher) && !names.Contains("Withdrawn Fixture Press") &&
            directory.GetProperty("labels").GetProperty("DK").GetString() == "DK (Dorling Kindersley)" &&
            directory.GetProperty("aliases").GetProperty("Dorling Kindersley").GetString() == "DK",
            "The publisher picker returned an obsolete label, a withdrawn publisher, or an incorrect display name.");

        var wrongSeries = SpreadsheetChecks.Workbook(["Edition ID", "Series", "Story arc"],
            [edition.Id.ToString(), "Discovery", "Avatar"], [edition.Id.ToString(), "Voyager", "Double Helix"]);
        var rejectedArcs = await Import(owner, wrongSeries);
        Counts(rejectedArcs, 0, 0, 0, 2);
        Check(rejectedArcs.GetProperty("issues").EnumerateArray().All(i => i.GetProperty("message").GetString()!.Contains("series", StringComparison.OrdinalIgnoreCase)),
            "A workbook revision introduced an incompatible series or arc without an actionable row error.");

        const string newTitle = "New workbook fixture";
        const string newPublisher = "New Fixture Press";
        const string changedTitle = "Corrected workbook fixture";
        string[] headers = ["Edition ID", "Work ID", "Version", "Publisher identifier", "Format", "Title", "Authors", "Publisher", "ISBN"];
        var mixed = SpreadsheetChecks.Workbook(headers,
            ["", work.Id.ToString(), "", "Workbook-New", "Hardcover", newTitle, original.Authors, newPublisher, ""],
            [edition.Id.ToString(), "", "2", "", "", changedTitle, "", "", ""],
            ["", "", "", "", "Hardcover", "Invalid ISBN fixture", original.Authors, original.Publisher, "0000000001"],
            ["", work.Id.ToString(), "", "Workbook-New", "Hardcover", newTitle, original.Authors, newPublisher, ""]);
        var imported = await Import(admin, mixed);
        Counts(imported, 1, 1, 0, 2);
        var issues = imported.GetProperty("issues").EnumerateArray().ToArray();
        Check(issues.Select(i => i.GetProperty("row").GetInt32()).SequenceEqual([4, 5]) &&
            issues.All(i => !string.IsNullOrWhiteSpace(i.GetProperty("message").GetString())), "Invalid or duplicate rows lack their Excel row and explanation.");
        var pending = await db.Proposals.AsNoTracking().Where(p => db.Definitions.Any(d => d.Id == p.EditionId && d.WorkId == work.Id)).ToListAsync();
        Check(pending.Count == 2 && pending.All(p => p.State == ReviewState.Pending), "Import published proposals or lost a valid row.");
        var newEdition = await db.Definitions.AsNoTracking().SingleAsync(d => d.Title == newTitle && d.WorkId == work.Id);
        var unchanged = await db.Definitions.AsNoTracking().SingleAsync(d => d.Id == edition.Id);
        var revision = pending.Single(p => p.EditionId == edition.Id);
        var candidate = JsonSerializer.Deserialize<EditionMetadata>(revision.Metadata, CatalogService.Json);
        Check(candidate!.SameContent((original with { Title = changedTitle }).Normalize()) && revision.BaseVersion == 2,
            "A correction overwrote approved metadata from blank or absent cells.");
        Check(newEdition.Version == 0 && newEdition.ApprovedMetadata is null && unchanged.Title == original.Title && unchanged.Version == 2,
            "An import modified published metadata before review.");
        var stillPublic = await CatalogWorkbook.ReadAsync(new MemoryStream(await Download(owner, "export")));
        Check(stillPublic.Count == approvedCount && stillPublic.All(r => r.Metadata.Title != newTitle && r.Metadata.Title != changedTitle),
            "The catalog export exposed a pending edition or revision.");
        Counts(await Import(owner, mixed), 0, 0, 0, 4);
        var stale = SpreadsheetChecks.Workbook(headers, [edition.Id.ToString(), "", "1", "", "", changedTitle, "", "", ""]);
        var conflict = await Import(owner, stale);
        Counts(conflict, 0, 0, 0, 1);
        Check(conflict.GetProperty("issues")[0].GetProperty("message").GetString()!.Contains("version", StringComparison.OrdinalIgnoreCase),
            "A stale workbook revision lost its version conflict.");
        Check(await db.Proposals.CountAsync() == proposalCount + 2 && await db.Copies.CountAsync() == copyCount &&
            (await db.Copies.AsNoTracking().SingleAsync(c => c.Id == copy.Id && c.MemberId == memberId)).Data == copyData,
            "Retrying the import added a proposal or altered personal shelves.");

        // These identifiers belong solely to this test's work; leave the browser fixture pristine.
        async Task<bool> PublisherIsListed()
        {
            var result = await visitor.GetFromJsonAsync<JsonElement>("/api/catalog/publishers");
            return result.GetProperty("publishers").EnumerateArray().Any(p => p.GetString() == newPublisher);
        }
        Check(!await PublisherIsListed(), "A pending book added a new publisher to the picker.");
        var newProposal = pending.Single(p => p.EditionId == newEdition.Id);
        using var approval = await owner.PostAsJsonAsync($"/api/admin/proposals/{newProposal.Id}/approve",
            new AdminApproval());
        Check(approval.IsSuccessStatusCode && await PublisherIsListed(), "The approved publisher was missing from the picker.");
        using var revisionApproval = await owner.PostAsJsonAsync($"/api/admin/proposals/{revision.Id}/approve", new AdminApproval());
        var published = await db.Definitions.AsNoTracking().SingleAsync(d => d.Id == edition.Id);
        var publishedMetadata = JsonSerializer.Deserialize<EditionMetadata>(published.ApprovedMetadata!, CatalogService.Json)!;
        Check(revisionApproval.IsSuccessStatusCode && published.Title == changedTitle && publishedMetadata.Series == original.Series
            && publishedMetadata.StoryArcId == original.StoryArcId, "An unrelated approved correction lost the original series and arc.");
        var proposalIds = pending.Select(p => p.Id).ToArray();
        await db.Audit.Where(e => proposalIds.Contains(e.SubjectId)).ExecuteDeleteAsync();
        await db.Proposals.Where(p => proposalIds.Contains(p.Id)).ExecuteDeleteAsync();
        await db.Copies.Where(c => c.MemberId == memberId && c.Id == copy.Id).ExecuteDeleteAsync();
        await db.Definitions.Where(d => d.WorkId == work.Id).ExecuteDeleteAsync();
        await db.Works.Where(w => w.Id == work.Id).ExecuteDeleteAsync();
    }

    private static ByteArrayContent Content(byte[] data)
    {
        var body = new ByteArrayContent(data);
        body.Headers.ContentType = new MediaTypeHeaderValue(Excel);
        return body;
    }

    private static async Task<HttpResponseMessage> Upload(HttpClient client, byte[] data)
    {
        using var body = Content(data);
        return await client.PostAsync(Root + "/import", body);
    }

    private static async Task<JsonElement> Import(HttpClient client, byte[] data)
    {
        using var response = await Upload(client, data);
        Check(response.StatusCode == HttpStatusCode.OK, $"Workbook import returned {response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static async Task<byte[]> Download(HttpClient client, string action)
    {
        using var response = await client.GetAsync($"{Root}/{action}");
        Check(response.StatusCode == HttpStatusCode.OK && response.Content.Headers.ContentType?.MediaType == Excel &&
            response.Content.Headers.ContentDisposition?.FileName?.Trim('"').EndsWith(".xlsx") == true, $"Invalid {action} download.");
        return await response.Content.ReadAsByteArrayAsync();
    }

    private static void Counts(JsonElement result, int added, int revisions, int unchanged, int skipped) =>
        Check(result.GetProperty("added").GetInt32() == added && result.GetProperty("revisions").GetInt32() == revisions &&
            result.GetProperty("unchanged").GetInt32() == unchanged && result.GetProperty("skipped").GetInt32() == skipped &&
            result.GetProperty("issues").GetArrayLength() == skipped, $"Unexpected catalog workbook result: {result}");

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
