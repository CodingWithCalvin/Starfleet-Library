using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using StarfleetLibrary.Core;
using StarfleetLibrary.Server.Data;

namespace StarfleetLibrary.Server.Tests;

internal static class AuthorDirectoryChecks
{
    public static async Task Run(HttpClient visitor, HttpClient member, HttpClient owner)
    {
        const string directory = "/api/catalog/authors";
        async Task<Guid> Add(HttpClient client, string name)
        {
            using var response = await client.PostAsJsonAsync(directory, new { name });
            response.EnsureSuccessStatusCode();
            return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        }
        async Task<JsonElement> Catalog(string name) =>
            await visitor.GetFromJsonAsync<JsonElement>("/api/catalog?q=" + Uri.EscapeDataString(name));
        var draft = new EditionMetadata { Title = "Author directory fixture", Publisher = "Pocket Books",
            PublisherIdentifier = "author-directory-fixture" };
        Task<HttpResponseMessage> Submit(EditionMetadata m, Guid? editionId = null, long version = 0) =>
            member.PostAsJsonAsync("/api/proposals", new CatalogEndpoints.Submission(m, editionId, version, null, null));
        async Task RejectAuthors(EditionMetadata metadata)
        {
            using var response = await Submit(metadata);
            Check(response.StatusCode == HttpStatusCode.BadRequest && (await response.Content.ReadFromJsonAsync<JsonElement>())
                .GetProperty("field").GetString() == "authors", "Invalid credits must produce an Authors field error.");
        }

        using var unauthenticated = await visitor.PostAsJsonAsync(directory, new { name = "Directory visitor" });
        Check(!unauthenticated.IsSuccessStatusCode, "A visitor was able to create an author.");
        var author1 = await Add(member, "A. C. Directory");
        var author2 = await Add(member, "Another Contributor");
        Check(await Add(owner, "a.c. directory") == author1, "A variant spelling of an existing name created a second author.");
        var list = await visitor.GetFromJsonAsync<JsonElement>(directory + "?q=Directory");
        Check(list.GetProperty("authors").EnumerateArray().Any(a => a.GetProperty("id").GetGuid() == author1), "Author lookup missed the saved name.");
        await RejectAuthors(draft with { Authors = "Unlisted Fixture Writer" });
        await RejectAuthors(draft with { AuthorIds = [Guid.NewGuid()] });
        await RejectAuthors(draft with { AuthorIds = [author1, author1] });

        using var submitted = await Submit(draft with { AuthorIds = [author2, author1] });
        submitted.EnsureSuccessStatusCode();
        var submission = await submitted.Content.ReadFromJsonAsync<JsonElement>();
        var edition = submission.GetProperty("editionId").GetGuid();
        var proposal = submission.GetProperty("id").GetGuid();
        Check((await Catalog("A.C. Directory")).GetProperty("total").GetInt32() == 0, "An unpublished credit appeared in the public catalog.");
        using var approval = await owner.PostAsJsonAsync($"/api/admin/proposals/{proposal}/approve", new AdminApproval());
        approval.EnsureSuccessStatusCode();
        var hit = (await Catalog("A.C. Directory")).GetProperty("editions").EnumerateArray().Single();
        var approved = hit.GetProperty("metadata");
        Check(hit.GetProperty("id").GetGuid() == edition && approved.GetProperty("authorIds").Deserialize<Guid[]>()!.SequenceEqual([author2, author1])
            && approved.GetProperty("authors").GetString() == "Another Contributor, A. C. Directory", "Approved author IDs and printed credit lost their order.");
        Check((await Catalog("Another Contributor")).GetProperty("total").GetInt32() == 1, "Searching a coauthor missed the edition.");

        using var reorder = await Submit(draft with { AuthorIds = [author1, author2] }, edition, 1);
        reorder.EnsureSuccessStatusCode();
        var orderProposal = (await reorder.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        using var acceptOrder = await owner.PostAsJsonAsync($"/api/admin/proposals/{orderProposal}/approve", new AdminApproval());
        acceptOrder.EnsureSuccessStatusCode();
        var ordered = (await Catalog("A.C. Directory")).GetProperty("editions")[0].GetProperty("metadata");
        Check(ordered.GetProperty("authorIds").Deserialize<Guid[]>()!.SequenceEqual([author1, author2])
            && ordered.GetProperty("authors").GetString() == "A. C. Directory, Another Contributor", "Reordering coauthors lost a credit.");
        using var edit = await Submit(draft with { AuthorIds = [author1] }, edition, 2);
        edit.EnsureSuccessStatusCode();
        var correction = (await edit.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        Check((await Catalog("Another Contributor")).GetProperty("total").GetInt32() == 1, "A pending correction changed public authorship.");
        using var publish = await owner.PostAsJsonAsync($"/api/admin/proposals/{correction}/approve", new AdminApproval());
        publish.EnsureSuccessStatusCode();
        Check((await Catalog("Another Contributor")).GetProperty("total").GetInt32() == 0, "A removed coauthor still returned the edition.");
    }

    public static async Task Backfill(LibraryDatabase db, HttpClient member)
    {
        var work = new Work { Title = "Author backfill fixture" };
        Definition Legacy(string title, string credit) => new()
        {
            WorkId = work.Id, Title = title, Version = 3,
            ApprovedMetadata = JsonSerializer.Serialize(new EditionMetadata { Title = title, Authors = credit,
                Publisher = "Pocket Books", PublisherIdentifier = title }, CatalogService.Json)
        };
        var solo = Legacy("Initials fixture", "L. A. Catalogwriter");
        var pair = Legacy("Coauthor fixture", "Another Contributor; L.A. Catalogwriter");
        var ambiguous = Legacy("Inverted byline fixture", "Surname, Given");
        db.AddRange(work, solo, pair, ambiguous);
        await db.SaveChangesAsync();

        await AuthorDirectory.BackfillAsync(db);
        var soloCredit = await db.EditionAuthors.SingleAsync(c => c.EditionId == solo.Id);
        var pairCredits = await db.EditionAuthors.Where(c => c.EditionId == pair.Id).OrderBy(c => c.Position).ToArrayAsync();
        Check(pairCredits.Length == 2 && pairCredits[1].AuthorId == soloCredit.AuthorId, "The backfill split a writer across editions or lost credit order.");
        var byline = JsonSerializer.Deserialize<EditionMetadata>(pair.ApprovedMetadata!, CatalogService.Json)!;
        Check(pair.Version == 3 && byline.Authors == "Another Contributor; L.A. Catalogwriter" && byline.AuthorIds!.SequenceEqual(pairCredits.Select(c => c.AuthorId)),
            "The backfill rewrote the printed credit or failed to record its selected authors.");
        Check(!await db.EditionAuthors.AnyAsync(c => c.EditionId == ambiguous.Id), "An ambiguous inverted name was split into separate people.");
        var issues = await member.GetFromJsonAsync<JsonElement>("/api/catalog/incomplete?reason=authorCredits&take=100");
        Check(issues.GetProperty("items").EnumerateArray().Any(item => item.GetProperty("edition").GetProperty("id").GetGuid() == ambiguous.Id),
            "An ambiguous credit was missing from the review list.");
        var count = await db.Authors.CountAsync();
        await AuthorDirectory.BackfillAsync(db);
        Check(await db.Authors.CountAsync() == count && await db.EditionAuthors.CountAsync(c => c.EditionId == pair.Id) == 2,
            "Repeating the author backfill created duplicate people or credits.");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
