using System.Text.Json.Nodes;
using System.Text;
using StarfleetLibrary.Core;
using BookKinds = StarfleetLibrary.Core.BookClassification;

internal static class SeriesArcChecks
{
    public static void Classification()
    {
        Check.Equal(8, (int)TrekSeries.StrangeNewWorlds); Check.Equal(9, (int)TrekSeries.Titan);
        var titan = new Book { Title = "Star Trek: Titan: Taking Wing" };
        Check.Equal(TrekSeries.Titan, BookKinds.MainSeries(titan));
        Check.Equal(TrekSeries.NextGeneration, BookKinds.MainSeries(titan with { Series = TrekSeries.NextGeneration }));
        Check.Equal(TrekSeries.NewFrontier, BookKinds.MainSeries(new Book { Title = "Star Trek: New Frontier", Kind = BookKind.Comic }));
        Check.True(StoryArcs.InArc(new Book { Title = "Rogue: Section 31", Series = TrekSeries.NextGeneration }, "section-31"));
        Check.True(StoryArcs.InArc(new Book { Title = "Star Trek: The Fall: Peaceable Kingdoms" }, "the-fall"));
        Check.False(StoryArcs.InArc(new Book { Title = "The Fall of Terok Nor", Series = TrekSeries.DeepSpaceNine }, "the-fall"));
        Check.False(StoryArcs.InArc(new Book { Title = "Star Trek: Manifest Destiny", Kind = BookKind.Comic }, "destiny"));
        Check.False(StoryArcs.InArc(new Book { Title = "Rogue: Section 31", StoryArcId = "none" }, "section-31"));
        var destiny = StoryArcs.Reference.Single(a => a.Id == "destiny");
        var manual = new Book { Title = "Custom title", Series = TrekSeries.Titan, StoryArcId = "destiny", StoryArcPart = 3 };
        Check.Equal("Destiny · Part 3", StoryArcs.Label(manual));
        manual.StoryArcId = "coda"; Check.False(StoryArcs.InArc(manual, "destiny")); manual.StoryArcId = "destiny";
        Check.True(BookKinds.Matches(manual, TrekSeries.Titan, "destiny"));
        Check.False(BookKinds.Matches(manual, TrekSeries.Voyager, "destiny"));
        Check.Equal(1, StoryArcs.Analyze([manual], destiny, null, true).OwnedCount);
        Check.Equal(0, StoryArcs.Analyze([manual with { StoryArcPart = null }], destiny, null, true).OwnedCount);
        var omnibus = manual with { StoryArcPart = 0, Format = BookFormat.Ebook };
        Check.Equal(0, StoryArcs.Analyze([omnibus], destiny, null, true).OwnedCount);
        Check.Equal(3, StoryArcs.Analyze([omnibus], destiny, BookFormat.Ebook).OwnedCount);
    }
    public static void Shopping()
    {
        BuyingGuideReport Guide(Book[] books, TrekSeries? series = null, string? arc = null, BookFormat? format = null, bool print = true)
            => BuyingGuide.Build(books, series, format, 1, 63, print, true, arc);
        Check.Equal(6, Guide([], arc: "section-31").Items.Length);
        Check.Equal(new[] { "Control", "Rogue" }, Guide([], TrekSeries.NextGeneration, "section-31").Items.Select(i => i.Title).ToArray(), true);
        var rogue = new Book { Title = "Rogue: Section 31", Series = TrekSeries.NextGeneration };
        Check.Equal(5, Guide([rogue], arc: "section-31").Items.Length);
        Check.Equal(6, Guide([rogue with { Format = BookFormat.Ebook }], arc: "section-31").Items.Length);
        Check.True(Guide([], arc: "section-31").Items.All(i => i.Reasons.Contains("Section 31 · Novel")));
        Check.Equal(7, Guide([], arc: "typhon-pact").Items.Length);
        var ebooks = Guide([], arc: "typhon-pact", format: BookFormat.Ebook, print: false);
        Check.Equal(8, ebooks.Items.Length);
        Check.Equal("Typhon Pact · Ebook novella", ebooks.Items.Single(i => i.Title == "The Struggle Within").Reasons.Single());
        Check.Equal(3, Guide([], TrekSeries.Titan, "destiny").Items.Length);
        var numbered = NumberedBooks.Analyze([], TrekSeries.NextGeneration, null, 1, 63, true, "double-helix");
        Check.Equal(Enumerable.Range(51, 6).ToArray(), numbered.Slots.Select(s => s.Number).ToArray(), true);
        Check.Equal(6, Guide([], TrekSeries.NextGeneration, "double-helix").Items.Length);
        var first = NumberedBooks.Reference.Single(n => n.Series == TrekSeries.NextGeneration && n.Number == 1);
        Book[] books = [new() { Title = first.Title, Isbn = first.Isbn, Series = first.Series }, new() { Title = "Titan wish", Series = TrekSeries.Titan, Ownership = OwnershipStatus.Wishlist }];
        var before = CatalogBackup.Encode(books); var all = Guide(books);
        Check.Equal(62, all.Items.Count(i => i.Key.StartsWith("number:1:"))); Check.Equal("Titan wish", all.Items[0].Title);
        Check.True(before.SequenceEqual(CatalogBackup.Encode(books)));
    }
    public static void Persistence()
    {
        var book = new Book { Title = "Custom title", Series = TrekSeries.Titan, StoryArcId = "destiny", StoryArcPart = 3 };
        Check.Equal(book, CatalogBackup.Decode(CatalogBackup.Encode([book])).Single());
        var legacy = JsonNode.Parse(CatalogBackup.Encode([book with { Series = TrekSeries.Other }]))!;
        var row = legacy["books"]![0]!.AsObject(); row.Remove("storyArcId"); row.Remove("storyArcPart");
        var imported = CatalogBackup.Decode(Encoding.UTF8.GetBytes(legacy.ToJsonString())).Single();
        Check.Equal("", imported.StoryArcId); Check.True(imported.StoryArcPart is null);
        foreach (var invalid in new[] { book with { StoryArcId = "", StoryArcPart = 1 }, book with { StoryArcId = "none", StoryArcPart = 0 }, book with { StoryArcPart = -1 }, book with { StoryArcPart = 99 }, book with { StoryArcId = "invalid id" } })
            Check.True(invalid.ValidationError is not null);
    }
}
