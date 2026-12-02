using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Xml.Linq;
using StarfleetLibrary.Core;

namespace StarfleetLibrary.Server.Tests;

internal static class SpreadsheetChecks
{
    public static byte[] Workbook(params string[][] rows)
    {
        const string spreadsheet = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        const string relationships = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        const string packageRelationships = "http://schemas.openxmlformats.org/package/2006/relationships";
        using var output = new MemoryStream();
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, true))
        {
            void Write(string name, string xml)
            {
                using var writer = new StreamWriter(zip.CreateEntry(name).Open());
                writer.Write(xml);
            }
            Write("[Content_Types].xml", """<Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/></Types>""");
            Write("_rels/.rels", $"""<Relationships xmlns="{packageRelationships}"><Relationship Id="doc" Type="{relationships}/officeDocument" Target="xl/workbook.xml"/></Relationships>""");
            Write("xl/workbook.xml", $"""<workbook xmlns="{spreadsheet}" xmlns:r="{relationships}"><sheets><sheet name="Books" sheetId="1" r:id="s1"/></sheets></workbook>""");
            Write("xl/_rels/workbook.xml.rels", $"""<Relationships xmlns="{packageRelationships}"><Relationship Id="s1" Type="{relationships}/worksheet" Target="worksheets/books.xml"/></Relationships>""");
            XNamespace ns = spreadsheet;
            var cells = rows.Select((row, n) => new XElement(ns + "row", new XAttribute("r", n + 1),
                row.Select((text, i) => new XElement(ns + "c", new XAttribute("r", $"{(char)('A' + i)}{n + 1}"), new XAttribute("t", "inlineStr"),
                    new XElement(ns + "is", new XElement(ns + "t", text))))));
            Write("xl/worksheets/books.xml", new XElement(ns + "worksheet", new XElement(ns + "sheetData", cells)).ToString());
        }
        return output.ToArray();
    }

    public static async Task Run(IReadOnlyList<HttpClient> clients, HttpClient anonymous, EditionMetadata known, Guid knownEdition, Guid legacyId)
    {
        const string root = "/api/spreadsheet-imports";
        const string title = "Unknown spreadsheet edition";
        const string writer = "Fixture Writer";
        var shelf = clients[1];
        var curator = clients[0];
        var other = clients[2];
        static Task<HttpResponseMessage> Upload(HttpClient client, byte[] content) => client.PostAsync(root + "/", new ByteArrayContent(content));
        static async Task<JsonElement> Ok(HttpResponseMessage response)
        {
            var content = await response.Content.ReadAsStringAsync();
            if (!response.IsSuccessStatusCode) throw new Exception($"Unexpected {response.StatusCode}: {content}");
            return JsonDocument.Parse(content).RootElement.Clone();
        }
        static void Check(bool condition, string failure) { if (!condition) throw new Exception(failure); }

        var copyId = Guid.NewGuid(); var wrongSource = Guid.NewGuid();
        var sheet = Workbook(["ISBN","Title","Author","Format","Notes","Ownership","Copy ID"],
            [known.Isbn,"","","paperback","My first copy","Owned",copyId.ToString()],
            ["",title,writer,"ebook","Private wishlist note","Wishlist",""],
            [known.Isbn,"","","ebook","Private wrong-format note","Owned",wrongSource.ToString()]);
        var privateOther = Workbook(["Title","Author","Format","Notes"], [title,writer,"ebook","Different member note"]);
        Check((await Upload(anonymous, sheet)).StatusCode == HttpStatusCode.Unauthorized, "Anonymous upload was allowed");
        Check((await anonymous.GetAsync(root + "/validation")).StatusCode == HttpStatusCode.Unauthorized, "Anonymous queue access was allowed");
        Check((await Upload(shelf, [1,2,3])).StatusCode == HttpStatusCode.BadRequest, "Unexpected data was accepted as Excel");
        var first = await Ok(await Upload(shelf, sheet));
        Check(first.GetProperty("added").GetInt32() == 1 && first.GetProperty("queued").GetInt32() == 2, "Upload did not separate approved and unknown/mismatched editions");
        Check((await Ok(await Upload(shelf, sheet))).GetProperty("skipped").GetInt32() == 3, "Repeat upload duplicated requests");
        Check((await Ok(await Upload(other, privateOther))).GetProperty("queued").GetInt32() == 1, "Other member could not join the shared queue");
        var list = await Ok(await curator.GetAsync(root + "/validation"));
        var item = list.EnumerateArray().Single(x => x.GetProperty("title").GetString() == title);
        var id = item.GetProperty("id").GetGuid();
        Check(!list.GetRawText().Contains("Private") && !item.TryGetProperty("notes", out _) && !item.TryGetProperty("ownership", out _) &&
            !item.TryGetProperty("memberId", out _) && !item.TryGetProperty("sourceId", out _), "Validation disclosed private copy data");
        var wrong = list.EnumerateArray().Single(x => x.GetProperty("isbn").GetString() == IsbnUtility.Canonical(known.Isbn));
        Check((await clients[4].PostAsJsonAsync($"{root}/validation/{wrong.GetProperty("id").GetGuid()}/match", new { editionId = knownEdition })).StatusCode == HttpStatusCode.BadRequest,
            "A wrong-format edition was linked by an admin");
        Check((await other.PostAsJsonAsync($"{root}/validation/{id}/match", new { editionId = knownEdition })).StatusCode == HttpStatusCode.Forbidden,
            "A non-admin could bind a queue entry without approval");
        var edition = known with { Isbn = "", Title = title, Authors = writer, Format = BookFormat.Ebook, PublisherIdentifier = "Fixture Issue 42" };
        var request = new CatalogEndpoints.Submission(edition, null, 0, null, null);
        Check((await curator.PostAsJsonAsync($"{root}/validation/{id}/submit", request with { Metadata = edition with { OfficialSourceUrl = "" } })).StatusCode == HttpStatusCode.BadRequest,
            "An unverified edition entered the approval workflow");
        var pending = await Ok(await curator.PostAsJsonAsync($"{root}/validation/{id}/submit", request));
        Check((await curator.PostAsJsonAsync($"{root}/validation/{id}/submit", request)).StatusCode == HttpStatusCode.Conflict, "Duplicate proposal was accepted");
        var proposal = pending.GetProperty("id").GetGuid();
        foreach (var voter in clients.Skip(1).Take(2))
            await Ok(await voter.PostAsJsonAsync($"/api/proposals/{proposal}/review", new CatalogEndpoints.ReviewRequest(true,true,true,"")));
        var before = await Ok(await shelf.GetAsync(root));
        Check(before.EnumerateArray().Single(x => x.GetProperty("title").GetString()==title).GetProperty("status").GetString()=="pending", "Two approvals released a queue entry");
        await Ok(await clients[3].PostAsJsonAsync($"/api/proposals/{proposal}/review", new CatalogEndpoints.ReviewRequest(true,true,true,"")));
        static async Task<CollectionCopy[]> Copies(HttpClient client) =>
            (await Ok(await client.GetAsync("/api/collection"))).GetProperty("copies").Deserialize<CollectionCopy[]>(CatalogService.Json)!;
        var resolved = (await Copies(shelf)).Single(x => x.Notes == "Private wishlist note");
        var second = (await Copies(other)).Single(x => x.Notes == "Different member note");
        Check(resolved.EditionId == second.EditionId && resolved.Ownership == OwnershipStatus.Wishlist && second.Ownership == OwnershipStatus.Owned,
            "Approval did not preserve the right data for each member");
        Check(!(await Copies(shelf)).Any(x => x.Notes == "Different member note" || x.Id == wrongSource), "Another member's notes or the wrong binding were imported");

        await Ok(await shelf.PostAsJsonAsync("/api/collection", resolved with { Deleted = true }));
        Check((await Ok(await Upload(shelf, sheet))).GetProperty("skipped").GetInt32()==3 && (await Copies(shelf)).Single(x=>x.Id==resolved.Id).Deleted,
            "Repeat import resurrected a deleted copy");
        var legacyRetry=Workbook(["ISBN","Copy ID"],[known.Isbn, legacyId.ToString()]);
        Check((await Ok(await Upload(clients[3], legacyRetry))).GetProperty("skipped").GetInt32()==1, "An existing legacy receipt was imported twice");

        var noFormat = Workbook(["Title","Author","Notes"], [title,writer,"Unspecified binding"]);
        Check((await Ok(await Upload(shelf, noFormat))).GetProperty("added").GetInt32() == 1, "An unambiguous title/author did not import");
        var audiobook = edition with { Format = BookFormat.Audiobook, PublisherIdentifier = "Fixture audiobook 42" };
        var anotherFormat = await Ok(await curator.PostAsJsonAsync("/api/proposals", request with { Metadata = audiobook }));
        Check((await Ok(await Upload(other, noFormat))).GetProperty("queued").GetInt32() == 1,
            "A prior import choice overrode a newly ambiguous title/author");
        var ambiguous = (await Ok(await curator.GetAsync(root + "/validation"))).EnumerateArray()
            .Single(x => x.GetProperty("title").GetString() == title && x.GetProperty("format").ValueKind == JsonValueKind.Null);
        var path = $"{root}/validation/{ambiguous.GetProperty("id").GetGuid()}";
        var decision = new { reason = "The supplied row does not identify the intended edition." };
        Check((await other.PostAsJsonAsync(path + "/reject", decision)).StatusCode == HttpStatusCode.Forbidden, "Non-admin could decline imports");
        Check((await clients[4].PostAsJsonAsync(path + "/reject", new { reason = "" })).StatusCode == HttpStatusCode.BadRequest, "Decline accepted without a reason");
        Check((await clients[4].PostAsJsonAsync(path + "/reject", decision)).StatusCode == HttpStatusCode.NoContent, "Admin could not decline the ambiguous import");
        var anotherProposal = anotherFormat.GetProperty("id").GetGuid();
        foreach (var voter in clients.Skip(1).Take(3))
            await Ok(await voter.PostAsJsonAsync($"/api/proposals/{anotherProposal}/review", new CatalogEndpoints.ReviewRequest(true,true,true,"")));
        var history = await Ok(await other.GetAsync(root));
        var declined = history.EnumerateArray().Single(x => x.GetProperty("status").GetString()=="rejected");
        Check(declined.GetProperty("reason").GetString() == decision.reason && !(await Copies(other)).Any(c => c.Notes == "Unspecified binding"),
            "Later approval released a declined row or lost the member's explanation");
        Check((await Ok(await Upload(other, noFormat))).GetProperty("skipped").GetInt32() == 1 &&
            !(await (await curator.GetAsync(root + "/validation")).Content.ReadAsStringAsync()).Contains(decision.reason), "Retry requeued a declined request");
        var anotherRequest = Workbook(["Title","Author","Copy ID"], [title,writer,Guid.NewGuid().ToString()]);
        Check((await Ok(await Upload(other, anotherRequest))).GetProperty("queued").GetInt32() == 1, "Distinct copies of an ambiguous title were dropped");
        Check((await clients[4].PostAsJsonAsync(path + "/match", new { editionId = anotherFormat.GetProperty("editionId").GetGuid() })).StatusCode == HttpStatusCode.NoContent,
            "Administrator could not resolve the new request to an approved edition");
        Check((await Copies(other)).Count(c => c.EditionId == anotherFormat.GetProperty("editionId").GetGuid()) == 1,
            "Manual resolution delivered a declined or duplicate copy");
    }
}
