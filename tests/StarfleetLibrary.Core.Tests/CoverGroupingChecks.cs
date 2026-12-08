using StarfleetLibrary.Core;

internal static class CoverGroupingChecks
{
    public static void Variants()
    {
        Book Entry(string title, string isbn = "") => new() { Title = title, Isbn = isbn, Series = TrekSeries.NextGeneration, Format = BookFormat.Ebook };
        foreach (var (a,b) in new[] {
            ("Before Dishonor", "Star Trek: The Next Generation: Before Dishonor"),
            ("The Devil's Heart", "The Devil’s Heart (Star Trek: The Next Generation)"),
            ("Strike Zone", "Strike Zone (Star Trek: The Next Generation, Book 5)"),
            ("Q-Squared", "Q Squared"), ("Café", "Cafe"),
            ("Voyager: Spirit Walk: Old Wounds", "Star Trek: Voyager: Spirit Walk: Old Wounds") })
            Check.True(CoverGroups.SameGroup(Entry(a), Entry(b)), a);
        Check.True(CoverGroups.SameGroup(Entry("Alternate title", "0306406152"), Entry("Very different title", "9780306406157")));
        var firstVolume = Entry("The Dominion War: Book 1");
        var alternate = Entry("Behind Enemy Lines", "9780671024994");
        Check.False(CoverGroups.SameGroup(firstVolume, alternate));
        Check.True(CoverGroups.SameGroup(firstVolume with { StoryArcId = "dominion-war", StoryArcPart = 1 },
            alternate with { StoryArcId = "dominion-war", StoryArcPart = 1 }));
        Check.True(CoverGroups.SameGroup(Entry("Genesis Wave: Book One"), Entry("The Genesis Wave, Book One", "9780743411820") with { Format = BookFormat.Paperback }));
        Check.False(CoverGroups.SameGroup(Entry("Genesis Wave: Book One"), Entry("The Genesis Wave, Book Two")));
        Check.False(CoverGroups.SameGroup(Entry("Gemworld, Book One"), Entry("Gemworld, Book Two")));
        Check.False(CoverGroups.SameGroup(Entry("Double Helix Omnibus"), Entry("Infection")));
        Check.False(CoverGroups.SameGroup(Entry("Title"), Entry("Title") with { Kind = BookKind.Comic }));
        Check.True(CoverGroups.SameGroup(Entry("Title"), Entry("Title") with { Format = BookFormat.Paperback }));
        Check.False(CoverGroups.SameGroup(Entry("Title"), Entry("Title") with { Ownership = OwnershipStatus.Wishlist }));
        Check.False(CoverGroups.SameGroup(Entry("Title") with { BookNumber = "1" }, Entry("Title") with { BookNumber = "2" }));
        var first=Entry("Alternate title", "0306406152"); var bridge=Entry("Actual title", "9780306406157"); var third=Entry("Star Trek: The Next Generation: Actual title");
        var books = new[] { first, bridge, third }; var before = books.Select(book => book with { }).ToArray();
        Check.Equal(1, CoverGroups.Group(books).Length); Check.Equal(3, CoverGroups.CopiesOf(first,books).Length);
        Check.Equal(1, CoverGroups.Group([third])[0].Length); Check.True(before.SequenceEqual(books));
        Check.Equal(3, CoverGroups.Group([Entry("Ghost Ship"), Entry("Ghost Ship") with { Series = TrekSeries.Other }, Entry("Ghost Ship") with { Series = TrekSeries.OriginalSeries }]).Length);
        Check.False(CoverGroups.SameGroup(Entry("Star Trek: Picard—Countdown", "9781684068807") with { Kind = BookKind.Comic, Series = TrekSeries.Picard }, Entry("Star Trek: Countdown", "9781613772522") with { Kind = BookKind.Comic, Series = TrekSeries.Other }));
        Check.Equal(1, CatalogMatcher.PossibleOtherEditions(Entry("Before Dishonor") with { Authors = "Author" }, [Entry("Star Trek: The Next Generation: Before Dishonor") with { Authors = "Author" }]).Count);
    }
}
