using StarfleetLibrary.Core;

internal static class StoryArcChecks
{
    public static void SeriesMembership()
    {
        var avatar = StoryArcs.Reference.Single(a => a.Id == "avatar");
        Check.True(StoryArcs.IncludesSeries(avatar, TrekSeries.DeepSpaceNine));
        Check.False(StoryArcs.IncludesSeries(avatar, TrekSeries.Other));
        Check.False(StoryArcs.IncludesSeries(avatar, TrekSeries.NextGeneration));

        var dayOfHonor = StoryArcs.Reference.Single(a => a.Id == "day-of-honor");
        Check.True(StoryArcs.IncludesSeries(dayOfHonor, TrekSeries.OriginalSeries));
        Check.True(StoryArcs.IncludesSeries(dayOfHonor, TrekSeries.Voyager));
        Check.True(StoryArcs.IncludesSeries(dayOfHonor, TrekSeries.Other));
        Check.False(StoryArcs.IncludesSeries(dayOfHonor, TrekSeries.Discovery));

        foreach (var arc in StoryArcs.Reference)
        {
            Check.True(StoryArcs.IncludesSeries(arc, null));
            Check.True(arc.Series.Length > 0 && arc.Series.All(series => Enum.IsDefined(series)));
            Check.True(arc.Parts.All(part => part.Series is null || part.Series.All(series => StoryArcs.IncludesSeries(arc, series))));
        }
    }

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
        var books = helix.Parts.Take(5).Select(part => new Book { Title = $"Double Helix, Book {part.Number}: {part.Title}", StoryArcId = helix.Id, StoryArcPart = part.Number, Series = TrekSeries.NextGeneration, Isbn = part.Isbns[0], Format = BookFormat.Paperback }).ToList();
        books.Add(books[0] with { Id = Guid.NewGuid() });
        books.Add(new Book { Title = "Double Helix Omnibus", StoryArcId = helix.Id, StoryArcPart = 0, Series = TrekSeries.NextGeneration, Format = BookFormat.Ebook });
        var before = books.Select(book => book with { }).ToArray();
        var physical = StoryArcs.Analyze(books, helix, null, physicalOnly: true);
        Check.Equal(5, physical.OwnedCount);
        Check.Equal("Part 6: The First Virtue", physical.MissingTitles);
        Check.Equal(1, physical.Slots[5].OtherFormats.Length);
        Check.Equal(6, StoryArcs.Analyze(books, helix, null).OwnedCount);
        Check.Equal("Owned via omnibus", StoryArcs.Analyze(books, helix, null).Slots[5].Status);
        Check.True(StoryArcs.Analyze(books, helix, BookFormat.Ebook).Slots.All(slot => slot.Status == "Owned via omnibus"));
        Check.True(before.SequenceEqual(books), "Story-arc report changed the catalog");
        books.Add(new Book { Title = "The First Virtue", StoryArcId = helix.Id, StoryArcPart = 6, Series = TrekSeries.NextGeneration, Format = BookFormat.Paperback, Ownership = OwnershipStatus.Wishlist });
        Check.Equal("On wishlist", StoryArcs.Analyze(books, helix, null, true).Slots[5].Status);
        books.Add(new Book { Title = "The First Virtue", StoryArcId = helix.Id, StoryArcPart = 6, Series = TrekSeries.NextGeneration, Format = BookFormat.Hardcover });
        Check.Equal(6, StoryArcs.Analyze(books, helix, null, true).OwnedCount);
        Check.Equal(5, StoryArcs.Analyze(books, helix, BookFormat.Paperback).OwnedCount);
    }
    public static void Matching()
    {
        var helix = StoryArcs.Reference.Single(arc => arc.Id == "double-helix");
        var book = new Book { Title = helix.Parts[0].Title, Isbn = helix.Parts[0].Isbns[0], Series = TrekSeries.NextGeneration };
        foreach (var noArc in new[] { "", "none", "auto" })
        {
            var unassigned = book with { StoryArcId = noArc };
            Check.False(StoryArcs.InArc(unassigned, helix.Id));
            Check.False(StoryArcs.InArc(unassigned, noArc));
            Check.Equal("", StoryArcs.Label(unassigned));
            Check.False(StoryArcs.Matches(helix, helix.Parts[0], unassigned));
            Check.False(StoryArcs.IsOmnibus(helix, unassigned with { Title = helix.OmnibusTitles[0], Isbn = helix.OmnibusIsbns[0] }));
            Check.Equal(0, StoryArcs.Analyze([unassigned], helix, null).Unmatched.Length);
        }

        var assigned = book with { StoryArcId = helix.Id };
        Check.Equal(helix.Name, StoryArcs.Label(assigned));
        var report = StoryArcs.Analyze([assigned], helix, null);
        Check.Equal(1, report.Unmatched.Length);
        Check.Equal(0, report.OwnedCount);
        Check.False(StoryArcs.IsOmnibus(helix, assigned with { Title = helix.OmnibusTitles[0], Isbn = helix.OmnibusIsbns[0] }));

        var explicitPart = assigned with { StoryArcPart = 2 };
        Check.False(StoryArcs.Matches(helix, helix.Parts[0], explicitPart));
        Check.True(StoryArcs.Matches(helix, helix.Parts[1], explicitPart));
        var comic = explicitPart with { Kind = BookKind.Comic };
        Check.True(StoryArcs.InArc(comic, helix.Id));
        Check.False(StoryArcs.Matches(helix, helix.Parts[1], comic));
    }

    public static void DominionWar()
    {
        var arc = StoryArcs.Reference.Single(a => a.Id == "dominion-war");
        Book[] books = [
            new() { StoryArcId = arc.Id, StoryArcPart = 1, Title = "The Dominion War, Book One: Behind Enemy Lines", Isbn = "9780671024994", Series = TrekSeries.NextGeneration },
            new() { StoryArcId = arc.Id, StoryArcPart = 1, Title = "The Dominion War: Book 1", Series = TrekSeries.NextGeneration, Format = BookFormat.Ebook },
            new() { StoryArcId = arc.Id, StoryArcPart = 3, Title = "Star Trek: The Next Generation: The Dominion War: Tunnel Through the Stars", Series = TrekSeries.NextGeneration, Format = BookFormat.Ebook },
            new() { StoryArcId = arc.Id, StoryArcPart = 2, Title = "Star Trek: Deep Space Nine: The Dominion Wars: Call to Action", Series = TrekSeries.DeepSpaceNine, Format = BookFormat.Ebook },
            new() { StoryArcId = arc.Id, StoryArcPart = 4, Title = "Star Trek: The Dominion War: Sacrifice of Angels", Series = TrekSeries.DeepSpaceNine, Format = BookFormat.Ebook }];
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
        var first = new Book { Title = "The Left Hand of Destiny, Book One", Series = TrekSeries.DeepSpaceNine, StoryArcId = arc.Id, StoryArcPart = 1 };
        var second = first with { Title = "The Left Hand of Destiny, Book Two", StoryArcPart = 2 };
        Check.True(StoryArcs.Matches(arc, arc.Parts[0], first));
        Check.True(StoryArcs.Matches(arc, arc.Parts[1], second));
        Check.False(StoryArcs.InArc(first, "destiny"));
        Check.Equal(2, StoryArcs.Analyze([first, second], arc, null).OwnedCount);
        Check.Equal(arc.Parts[1].Title, BuyingGuide.Build([first], TrekSeries.DeepSpaceNine, null, 1, 27, true, true, arc.Id).Items.Single().Title);

        var unsorted = first with { Isbn = arc.Parts[0].Isbns[0], StoryArcId = "", StoryArcPart = null };
        Check.Equal("", StoryArcs.Label(unsorted));
        Check.False(StoryArcs.InArc(unsorted, arc.Id));
        Check.False(StoryArcs.InArc(unsorted, "destiny"));
        Check.Equal("Destiny · Part 2", StoryArcs.Label(unsorted with { StoryArcId = "destiny", StoryArcPart = 2 }));
    }

    public static void DayOfHonor()
    {
        var arc = StoryArcs.Reference.Single(a => a.Id == "day-of-honor");
        Book[] books =
        [
            new() { StoryArcId = arc.Id, StoryArcPart = 1, Title = "Day of Honor: Ancient Blood", Isbn = "9780671002381", Series = TrekSeries.NextGeneration },
            new() { StoryArcId = arc.Id, StoryArcPart = 2, Title = "Day of Honor: Armageddon Sky", Isbn = "9780671006754", Series = TrekSeries.Other },
            new() { StoryArcId = arc.Id, StoryArcPart = 3, Title = "Her Klingon Soul: Day of Honor", Series = TrekSeries.Voyager },
            new() { StoryArcId = arc.Id, StoryArcPart = 4, Title = "Treaty’s Law: Day of Honor", Series = TrekSeries.Other }
        ];
        var missing = StoryArcs.Analyze(books, arc, null).Slots.Where(s => s.Missing).Select(s => s.Part.Label).ToArray();
        Check.Equal(new[] { "Television novelization", "Young-reader companion" }, missing, true);
        var voyager = StoryArcs.Analyze(books, arc, null, series: TrekSeries.Voyager);
        Check.Equal(new[] { 3, 5 }, voyager.Slots.Select(s => s.Part.Number).ToArray(), true);
        Check.False(StoryArcs.InArc(books[2] with { StoryArcId = "none", Isbn = "9780671002404" }, arc.Id));
        var omnibus = new Book { Title = "Day of Honor", StoryArcId = arc.Id, StoryArcPart = 0, Isbn = "9780743455909", Format = BookFormat.Ebook };
        Check.Equal(6, StoryArcs.Analyze([omnibus], arc, BookFormat.Ebook).OwnedCount);
        Check.Equal(0, StoryArcs.Analyze([omnibus], arc, null, true).OwnedCount);
    }
}
