using StarfleetLibrary.Core;

internal static class StoryArcChecks
{
    public static void Coverage()
    {
        Check.Equal(17, StoryArcs.Reference.Count);
        Check.Equal(77, StoryArcs.Reference.Sum(arc => arc.Parts.Length));
        foreach (var arc in StoryArcs.Reference)
        {
            Check.Equal(Enumerable.Range(1, arc.Parts.Length).ToArray(), arc.Parts.Select(part => part.Number).ToArray(), true);
            Check.True(arc.Parts.SelectMany(part => part.Isbns).Concat(arc.OmnibusIsbns).All(IsbnUtility.IsValid));
            Check.True(arc.Sources.Length > 0 && arc.Series.Length > 0);
        }
        var helix = StoryArcs.Reference.Single(arc => arc.Id == "double-helix");
        var books = helix.Parts.Take(5).Select(part => new Book { Title = $"Double Helix, Book {part.Number}: {part.Title}", Series = TrekSeries.NextGeneration, Isbn = part.Isbns[0], Format = BookFormat.Paperback }).ToList();
        books.Add(books[0] with { Id = Guid.NewGuid() });
        books.Add(new Book { Title = "Double Helix Omnibus", Series = TrekSeries.NextGeneration, Format = BookFormat.Ebook });
        var before = books.Select(book => book with { }).ToArray();
        var physical = StoryArcs.Analyze(books, helix, null, physicalOnly: true);
        Check.Equal(5, physical.OwnedCount);
        Check.Equal("Part 6: The First Virtue", physical.MissingTitles);
        Check.Equal(1, physical.Slots[5].OtherFormats.Length);
        Check.Equal(6, StoryArcs.Analyze(books, helix, null).OwnedCount);
        Check.Equal("Owned via omnibus", StoryArcs.Analyze(books, helix, null).Slots[5].Status);
        Check.True(StoryArcs.Analyze(books, helix, BookFormat.Ebook).Slots.All(slot => slot.Status == "Owned via omnibus"));
        Check.True(before.SequenceEqual(books), "Story-arc report changed the catalog");
        books.Add(new Book { Title = "The First Virtue", Series = TrekSeries.NextGeneration, Format = BookFormat.Paperback, Ownership = OwnershipStatus.Wishlist });
        Check.Equal("On wishlist", StoryArcs.Analyze(books, helix, null, true).Slots[5].Status);
        books.Add(new Book { Title = "The First Virtue", Series = TrekSeries.NextGeneration, Format = BookFormat.Hardcover });
        Check.Equal(6, StoryArcs.Analyze(books, helix, null, true).OwnedCount);
        Check.Equal(5, StoryArcs.Analyze(books, helix, BookFormat.Paperback).OwnedCount);
    }
    public static void Matching()
    {
        var helix = StoryArcs.Reference.Single(arc => arc.Id == "double-helix");
        var title = new Book { Title = "Star Trek: The Next Generation: Double Helix, Book One: Infection", Series = TrekSeries.NextGeneration };
        Check.True(StoryArcs.Matches(helix, helix.Parts[0], title));
        Check.False(StoryArcs.Matches(helix, helix.Parts[1], title));
        Check.False(StoryArcs.Matches(helix, helix.Parts[0], title with { Kind = BookKind.Comic }));
        Check.False(StoryArcs.Matches(helix, helix.Parts[0], title with { Title = "Double Helix Infection unrelated sequel" }));
        var conflicting = title with { Isbn = helix.Parts[1].Isbns[0], Series = TrekSeries.Voyager };
        Check.False(StoryArcs.Matches(helix, helix.Parts[0], conflicting));
        Check.True(StoryArcs.Matches(helix, helix.Parts[1], conflicting));
        Check.Equal(1, StoryArcs.Analyze([title with { Title = "Double Helix Collection" }], helix, null).Unmatched.Length);
        var destiny = StoryArcs.Reference.Single(arc => arc.Id == "destiny");
        Check.True(StoryArcs.Matches(destiny, destiny.Parts[2], new Book { Title = "Lost Souls (Destiny, Book III)", Series = TrekSeries.Other }));
        var genesis = StoryArcs.Reference.Single(arc => arc.Id == "genesis-wave");
        Check.True(StoryArcs.Matches(genesis, genesis.Parts[0], new Book { Title = "The Genesis Wave, Book One", Series = TrekSeries.NextGeneration }));
        var millennium = StoryArcs.Reference.Single(arc => arc.Id == "millennium");
        Check.Equal(3, StoryArcs.Analyze([new Book { Title = "Millennium: Fall of Terok Nor/War of the Prophets/Inferno (Star Trek: Deep Space Nine)", Series = TrekSeries.DeepSpaceNine, Format = BookFormat.Ebook }], millennium, null).OwnedCount);
    }
    public static void DominionWar()
    {
        var arc = StoryArcs.Reference.Single(a => a.Id == "dominion-war");
        Book[] books = [
            new() { Title = "The Dominion War, Book One: Behind Enemy Lines", Isbn = "9780671024994", Series = TrekSeries.NextGeneration },
            new() { Title = "The Dominion War: Book 1", Series = TrekSeries.NextGeneration, Format = BookFormat.Ebook },
            new() { Title = "Star Trek: The Next Generation: The Dominion War: Tunnel Through the Stars", Series = TrekSeries.NextGeneration, Format = BookFormat.Ebook },
            new() { Title = "Star Trek: Deep Space Nine: The Dominion Wars: Call to Action", Series = TrekSeries.DeepSpaceNine, Format = BookFormat.Ebook },
            new() { Title = "Star Trek: The Dominion War: Sacrifice of Angels", Series = TrekSeries.DeepSpaceNine, Format = BookFormat.Ebook }];
        Check.True(books.All(b => StoryArcs.InArc(b, arc.Id)));
        Check.Equal(1, StoryArcs.Analyze(books, arc, null, true).OwnedCount);
        Check.Equal(4, StoryArcs.Analyze(books, arc, BookFormat.Ebook).OwnedCount);
        Check.Equal(new[] { 1, 3 }, StoryArcs.Analyze([], arc, null, true, TrekSeries.NextGeneration).Slots.Select(s => s.Part.Number).ToArray(), true);
        Check.Equal(new[] { 2, 4 }, StoryArcs.Analyze([], arc, null, true, TrekSeries.DeepSpaceNine).Slots.Select(s => s.Part.Number).ToArray(), true);
        Check.Equal(3, BuyingGuide.Build(books, null, null, 1, 63, true, true, arc.Id).Items.Length);
        Check.Equal("Tunnel Through the Stars", BuyingGuide.Build(books, TrekSeries.NextGeneration, null, 1, 63, true, true, arc.Id).Items.Single().Title);
        Check.Equal(0, BuyingGuide.Build(books, null, BookFormat.Ebook, 1, 63, false, true, arc.Id).Items.Length);
        Check.False(StoryArcs.Matches(arc, arc.Parts[0], new Book { Title = "Tales of the Dominion War", Series = TrekSeries.NextGeneration }));
    }
    public static void LeftHandOfDestiny()
    {
        var arc = StoryArcs.Reference.Single(a => a.Id == "the-left-hand-of-destiny");
        var first = new Book { Title = "The Left Hand of Destiny, Book One", Series = TrekSeries.DeepSpaceNine };
        var second = first with { Title = "The Left Hand of Destiny, Book Two" };
        Check.True(StoryArcs.Matches(arc, arc.Parts[0], first));
        Check.True(StoryArcs.Matches(arc, arc.Parts[1], second));
        Check.False(StoryArcs.InArc(first, "destiny"));
        Check.Equal(2, StoryArcs.Analyze([first, second], arc, null).OwnedCount);
        Check.Equal(arc.Parts[1].Title, BuyingGuide.Build([first], TrekSeries.DeepSpaceNine, null, 1, 27, true, true, arc.Id).Items.Single().Title);

        foreach (var title in new[] { arc.Name, arc.Name + ": Unverified Subtitle" })
        {
            var unsorted = first with { Title = title };
            Check.Equal(arc.Name, StoryArcs.Label(unsorted));
            Check.Equal(0, StoryArcs.Analyze([unsorted], arc, null).OwnedCount);
            var wrongSeries = unsorted with { Series = TrekSeries.NextGeneration };
            Check.Equal("", StoryArcs.Label(wrongSeries));
        }
        var both = first with { Title = "The Left Hand of Destiny / The Dominion War" };
        Check.True(StoryArcs.InArc(both, arc.Id) && StoryArcs.InArc(both, "dominion-war"));
        Check.False(StoryArcs.InArc(both, "destiny"));

        var trilogy = StoryArcs.Reference.Single(a => a.Id == "destiny");
        Check.True(StoryArcs.Matches(trilogy, trilogy.Parts[0], first with { Isbn = trilogy.Parts[0].Isbns[0] }));
        Check.Equal("Destiny · Part 2", StoryArcs.Label(first with { StoryArcId = "destiny", StoryArcPart = 2 }));
        Check.Equal("", StoryArcs.Label(first with { StoryArcId = "none" }));
    }

    public static void DayOfHonor()
    {
        var arc = StoryArcs.Reference.Single(a => a.Id == "day-of-honor");
        Book[] books =
        [
            new() { Title = "Day of Honor: Ancient Blood", Isbn = "9780671002381", Series = TrekSeries.NextGeneration },
            new() { Title = "Day of Honor: Armageddon Sky", Isbn = "9780671006754", Series = TrekSeries.Other },
            new() { Title = "Her Klingon Soul: Day of Honor", Series = TrekSeries.Voyager },
            new() { Title = "Treaty’s Law: Day of Honor", Series = TrekSeries.Other }
        ];
        var missing = StoryArcs.Analyze(books, arc, null).Slots.Where(s => s.Missing).Select(s => s.Part.Label).ToArray();
        Check.Equal(new[] { "Television novelization", "Young-reader companion" }, missing, true);
        var voyager = StoryArcs.Analyze(books, arc, null, series: TrekSeries.Voyager);
        Check.Equal(new[] { 3, 5 }, voyager.Slots.Select(s => s.Part.Number).ToArray(), true);
        Check.False(StoryArcs.InArc(books[2] with { StoryArcId = "none", Isbn = "9780671002404" }, arc.Id));
        var omnibus = new Book { Title = "Day of Honor", Isbn = "9780743455909", Format = BookFormat.Ebook };
        Check.Equal(6, StoryArcs.Analyze([omnibus], arc, BookFormat.Ebook).OwnedCount);
        Check.Equal(0, StoryArcs.Analyze([omnibus], arc, null, true).OwnedCount);
    }
}
