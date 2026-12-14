using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using StarfleetLibrary.Core;
using StarfleetLibrary.Server.Data;

namespace StarfleetLibrary.Server.Tests;

internal static class IncompleteCatalogChecks
{
    private const string Url = "/api/catalog/incomplete";
    private sealed record Item(CatalogEdition Edition, string[] Reasons);
    private sealed record Page(int Total, Item[] Items);

    public static async Task Run(LibraryDatabase db, HttpClient guest, HttpClient member, HttpClient owner, string coverId)
    {
        async Task<Page> PageAsync(string query = "") => (await member.GetFromJsonAsync<Page>(Url + query))!;
        static void Check(bool value, string message)
        {
            if (!value) throw new InvalidOperationException(message);
        }
        using var denied = await guest.GetAsync(Url);
        Check(denied.StatusCode == HttpStatusCode.Unauthorized, "Anonymous visitors entered metadata review.");
        foreach (var invalid in new[] { "?reason=storyArcId", "?skip=-1", "?take=0", "?take=101",
            "?series=-1", "?series=2147483647", "?search=" + new string('x', 201) })
        {
            using var response = await member.GetAsync(Url + invalid);
            Check(response.StatusCode == HttpStatusCode.BadRequest, "The queue accepted an invalid filter or page.");
        }

        var original = await PageAsync("?take=100");
        var originalIdentifiers = await PageAsync("?reason=identifier&take=100");
        var work = new Work { Title = "!! Review fixture" };
        db.Add(work);
        using var savedAuthor = await member.PostAsJsonAsync("/api/catalog/authors", new { name = "Credited author" });
        savedAuthor.EnsureSuccessStatusCode();
        var authorId = (await savedAuthor.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        var complete = new EditionMetadata { Title = work.Title, Series = TrekSeries.OriginalSeries, Authors = "Credited author", AuthorIds = [authorId], Publisher = "Pocket Books",
            PublicationYear = "1994", PublisherIdentifier = "local edition identifier", CoverAssetId = coverId, Format = BookFormat.Paperback, PageCount = 224 };
        Definition Add(EditionMetadata metadata, bool withdrawn = false, long version = 1)
        {
            var definition = new Definition { WorkId = work.Id, Title = metadata.Title, Version = version, Withdrawn = withdrawn,
                Isbn13 = IsbnUtility.Canonical(metadata.Isbn), CoverAssetId = metadata.CoverAssetId, ApprovedMetadata = JsonSerializer.Serialize(metadata, CatalogService.Json) };
            db.Add(definition);
            return definition;
        }
        var empty = new EditionMetadata { Title = work.Title, Series = TrekSeries.NextGeneration, Authors = " \t ", Format = BookFormat.Hardcover };
        var first = Add(empty);
        var second = Add(empty with { Publisher = null! });
        var year = Add(complete with { PublicationYear = "" });
        var comic = Add(complete with { PublisherIdentifier = "", Isbn = "9780553573404", PageCount = 0,
            Kind = BookKind.Comic, PublicationType = PublicationType.Comic });
        var ebook = Add(complete with { Format = BookFormat.Ebook, PageCount = 0 });
        var audiobook = Add(complete with { Format = BookFormat.Audiobook, PageCount = 0 });
        var withdrawn = Add(empty, withdrawn: true);
        var pending = Add(empty, version: 0);
        db.Add(new WorkCoverPreference { WorkId = work.Id, EditionId = ebook.Id, Version = 1 });
        await db.SaveChangesAsync();

        var all = await PageAsync("?take=100");
        Check(all.Total == original.Total + 4, "Complete, digital or unavailable editions polluted the queue.");
        var fixtures = all.Items.Where(i => i.Edition.WorkId == work.Id).ToDictionary(i => i.Edition.Id);
        Check(new[] { ebook, audiobook, withdrawn, pending }.All(d => !fixtures.ContainsKey(d.Id)), "Excluded editions were returned.");
        Check(fixtures[first.Id].Reasons.SequenceEqual(["authors", "cover", "identifier", "pageCount", "publicationYear", "publisher"]) &&
            fixtures[second.Id].Edition.FeaturedCoverAssetId == coverId && fixtures[year.Id].Reasons.SequenceEqual(["publicationYear"]) &&
            fixtures[comic.Id].Reasons.SequenceEqual(["pageCount"]), "Field applicability or the edition-specific cover check was incorrect.");
        foreach (var key in fixtures[first.Id].Reasons)
        {
            var group = await PageAsync("?take=100&reason=" + key);
            var matches = group.Items.Where(i => i.Edition.WorkId == work.Id).ToArray();
            Check(matches.Length == fixtures.Values.Count(i => i.Reasons.Contains(key)) &&
                matches.Single(i => i.Edition.Id == first.Id).Reasons.SequenceEqual(fixtures[first.Id].Reasons),
                "A reason filter lost matches or hid the edition's other missing fields.");
        }
        var a = await PageAsync("?reason=identifier&skip=0&take=1");
        var b = await PageAsync("?reason=identifier&skip=1&take=1");
        var repeated = await PageAsync("?reason=identifier&skip=0&take=1");
        var beyond = await PageAsync("?reason=identifier&skip=2147483647");
        Check(a.Total == originalIdentifiers.Total + 2 && b.Total == a.Total && beyond.Total == a.Total && beyond.Items.Length == 0 &&
            a.Items.Single().Edition.Id == repeated.Items.Single().Edition.Id && b.Items.Single().Edition.Id != a.Items.Single().Edition.Id,
            "Filtered paging changed totals, repeated a row, or lost the stable tie-break.");

        const string filtered = "?series=1&reason=cover&search=REVIEW-fixture&take=1";
        var pageOne = await PageAsync(filtered);
        var pageTwo = await PageAsync(filtered + "&skip=1");
        Check(pageOne.Total == 2 && pageTwo.Total == 2 &&
            new[] { pageOne.Items.Single().Edition.Id, pageTwo.Items.Single().Edition.Id }.ToHashSet().SetEquals([first.Id, second.Id]),
            "Search, series and missing fields were not applied together before counting and paging.");
        Check((await PageAsync("?series=0&search=ReviewFixture&reason=cover")).Total == 0 &&
            (await PageAsync("?series=0&search=Credited-Author&reason=publicationYear")).Items.Single().Edition.Id == year.Id &&
            (await PageAsync("?search=local-edition-identifier")).Items.Single().Edition.Id == year.Id,
            "Series zero, author search or publisher identifier search selected an incorrect edition.");
        foreach (var term in new[] { "t.n.g.", "Next%20Generation" })
        {
            var results = await PageAsync("?search=" + term + "&reason=identifier&take=100");
            Check(results.Items.Any(i => i.Edition.Id == first.Id) && results.Items.Any(i => i.Edition.Id == second.Id),
                "The review search missed a series code or name.");
        }
        foreach (var term in new[] { "0-553-57340-3", "9780553573404" })
            Check((await PageAsync("?search=" + term)).Items.Single().Edition.Id == comic.Id, "Equivalent ISBNs disagreed.");
        Check((await PageAsync("?search=---")).Total == 0, "Punctuation alone matched every edition.");

        var fix = new CatalogEndpoints.Submission(complete, year.Id, year.Version, null, null);
        using var submission = await member.PostAsJsonAsync("/api/proposals", fix);
        submission.EnsureSuccessStatusCode();
        var proposal = (await submission.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        Check((await PageAsync("?reason=publicationYear&take=100")).Items.Any(i => i.Edition.Id == year.Id),
            "A pending revision removed an approved edition from the queue.");
        using var approval = await owner.PostAsJsonAsync($"/api/admin/proposals/{proposal}/approve", new { confirmsLicense = true, confirmsMetadata = true });
        approval.EnsureSuccessStatusCode();
        var corrected = await PageAsync("?take=100");
        Check(corrected.Total == all.Total - 1 && corrected.Items.All(i => i.Edition.Id != year.Id),
            "The queue retained a corrected edition after publication.");

        var branded = Add(empty with { Series = TrekSeries.Other, Title = "Star Trek: Titan — Review" });
        await db.SaveChangesAsync();
        Check((await PageAsync($"?series={(int)TrekSeries.Titan}&search=TitanReview")).Items.Single().Edition.Id == branded.Id &&
            (await PageAsync($"?series={(int)TrekSeries.Other}&search=TitanReview")).Total == 0,
            "The series filter disagreed with the catalog's title-prefix classification.");
    }
}
