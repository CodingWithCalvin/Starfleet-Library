using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using StarfleetLibrary.Core;
using StarfleetLibrary.Server.Data;

namespace StarfleetLibrary.Server.Tests;

internal static class ShoppingCatalogChecks
{
    public static async Task Run(LibraryDatabase db, HttpClient guest, HttpClient member, Guid memberId, string coverId)
    {
        const string path = "/api/catalog/shopping";
        using var denied = await guest.GetAsync(path);
        Check(denied.StatusCode == HttpStatusCode.Unauthorized, "The shopping endpoint allowed anonymous access.");

        Definition Add(EditionMetadata book, Guid? workId = null)
        {
            var work = workId ?? db.Works.Add(new Work { Title = book.Title }).Entity.Id;
            return db.Definitions.Add(new Definition { WorkId = work, Title = book.Title, Version = 1,
                ApprovedMetadata = JsonSerializer.Serialize(book, CatalogService.Json), CoverAssetId = book.CoverAssetId }).Entity;
        }

        // One shopping request must cover more than a single ordinary catalog page.
        var book = new EditionMetadata { Title = "Shopping fixture", Authors = "Fixture Author", Series = TrekSeries.Voyager,
            BookNumber = "21", StoryArcId = "dark-matters", StoryArcPart = 3, PublisherIdentifier = "shopping-print",
            Publisher = "Pocket Books", Format = BookFormat.Paperback, Edition = "First printing", EligibilityNotes = "Fixture evidence" };
        for (var i = 1; i <= 101; i++)
            Add(book with { Title = $"Shopping comic {i:D3}", PublisherIdentifier = $"comic-{i}", Kind = BookKind.Comic,
                PublicationType = PublicationType.Comic, StoryArcId = "none", StoryArcPart = null, BookNumber = "" });
        var paperback = Add(book with { PublicationType = PublicationType.OriginalNovel, IsYoungAdult = true, IsRelaunch = false });
        var ebook = Add(book with { PublisherIdentifier = "shopping-digital", Format = BookFormat.Ebook, CoverAssetId = coverId }, paperback.WorkId);
        db.WorkCoverPreferences.Add(new WorkCoverPreference { WorkId = paperback.WorkId, EditionId = ebook.Id, Version = 1 });
        Add(book with { Title = "Withdrawn edition" }).Withdrawn = true;
        Add(book with { Title = "Pending edition" }).Version = 0;
        db.Proposals.Add(new Proposal { EditionId = paperback.Id, SubmitterId = memberId, BaseVersion = paperback.Version,
            Metadata = JsonSerializer.Serialize(book with { Title = "Pending revision" }, CatalogService.Json) });
        await db.SaveChangesAsync();

        var expected = await db.Definitions.Where(d => d.Version > 0 && !d.Withdrawn && d.ApprovedMetadata != null)
            .OrderBy(d => d.Title).ThenBy(d => d.Id).Select(d => d.Id).ToArrayAsync();
        var result = await member.GetFromJsonAsync<JsonElement>(path);
        var editions = result.GetProperty("editions").EnumerateArray().ToArray();
        Check(editions.Select(e => e.GetProperty("id").GetGuid()).SequenceEqual(expected), "Shopping editions were missing, out of order or unavailable.");
        var print = editions.Single(e => e.GetProperty("id").GetGuid() == paperback.Id);
        var m = print.GetProperty("metadata");
        Check(print.GetProperty("workId").GetGuid() == ebook.WorkId && print.GetProperty("featuredCoverAssetId").GetString() == coverId &&
            m.GetProperty("coverAssetId").GetString() == null, "Featured artwork replaced a linked edition's own cover.");
        Check(m.GetProperty("title").GetString() == book.Title && m.GetProperty("bookNumber").GetString() == "21" &&
            m.GetProperty("storyArcId").GetString() == book.StoryArcId && m.GetProperty("storyArcPart").GetInt32() == 3,
            "The guide lost approved numbering or used a pending correction.");
        Check(m.GetProperty("authors").GetString() == book.Authors && m.GetProperty("edition").GetString() == book.Edition &&
            m.GetProperty("series").GetInt32() == (int)book.Series && m.GetProperty("format").GetInt32() == (int)book.Format &&
            m.GetProperty("publicationType").GetInt32() == (int)PublicationType.OriginalNovel &&
            m.GetProperty("isYoungAdult").GetBoolean() && !m.GetProperty("isRelaunch").GetBoolean(),
            "Shopping omitted the edition or publication details needed to distinguish complete series entries.");
        Check(!result.TryGetProperty("copies", out _) && !m.TryGetProperty("eligibilityNotes", out _) &&
            !m.TryGetProperty("officialSourceUrl", out _), "Shopping returned personal data or the full review metadata.");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
