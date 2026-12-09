using StarfleetLibrary.Core;

// No test packages are needed: `dotnet run --project tests/StarfleetLibrary.Core.Tests`.
// This suite returns a failing process exit code when any assertion fails.
var tests = new (string Name, Func<Task> Run)[]
{
    ("ISBN lookup fills verified numbers and keeps optional failures harmless", LookupChecks.Run),
    ("ISBN fallbacks return metadata from the exact edition across publishers", IsbnSourceChecks.Run),
    ("Library catalog ISBN matches preserve edition boundaries", K10PlusLookupChecks.Run),
    ("Library title searches keep distinct ISBNs and edition-specific details", K10PlusLookupChecks.TitleSearch),
    ("ISBN checksums and formatting", () => Run(IsbnChecksums)),
    ("Malformed ISBNs never validate", () => Run(InvalidIsbns)),
    ("Equivalent ISBN-10 and ISBN-13 keys", () => Run(IsbnCanonicalization)),
    ("Numbered reference ISBNs and series ranges are consistent", () => Run(NumberingChecks.Reference)),
    ("Series gaps respect ownership, formats, duplicates and incomplete numbering", () => Run(NumberingChecks.Gaps)),
    ("Only unambiguous explicit series numbers are accepted", () => Run(NumberingChecks.Metadata)),
    ("Story arcs declare membership in one or more specific series", () => Run(StoryArcChecks.SeriesMembership)),
    ("Story arcs identify missing print volumes without counting ebook omnibuses", () => Run(StoryArcChecks.Coverage)),
    ("Buying guide merges wishlist, arc and numbered gaps without changing books", () => Run(BuyingGuideChecks.Combined)),
    ("Buying guide respects physical formats and specific edition wishes", () => Run(BuyingGuideChecks.Formats)),
    ("Buying guide handles invalid ranges, unknown titles and comics", () => Run(BuyingGuideChecks.Boundaries)),
    ("Only a saved story arc and part count toward novel coverage", () => Run(StoryArcChecks.Matching)),
    ("Explicit Dominion War parts identify TNG and DS9 print gaps", () => Run(StoryArcChecks.DominionWar)),
    ("The Left Hand of Destiny identifies its DS9 volumes without starting the Destiny trilogy", () => Run(StoryArcChecks.LeftHandOfDestiny)),
    ("Day of Honor distinguishes four numbered novels from its two companions", () => Run(StoryArcChecks.DayOfHonor)),
    ("Cover groups recognize title variants and ISBNs without combining distinct volumes", () => Run(CoverGroupingChecks.Variants)),
    ("ISBN search distinguishes ebook, print and unknown formats", () => Run(CoverSearchChecks.Formats)),
    ("New series and story arc classification respect explicit assignments", () => Run(SeriesArcChecks.Classification)),
    ("Buying guide combines main series, arc and format filters", () => Run(SeriesArcChecks.Shopping)),
    ("Manual story-arc assignments validate the selected part", () => Run(SeriesArcChecks.ValidateParts)),
    ("Book validation and progress boundaries", () => Run(BookValidation)),
    ("Excel imports preserve ISBNs, headers, copy identities and private collection data", SpreadsheetChecks.Values),
    ("Excel rejects inconsistent rows, unsafe workbook parts and oversized uploads", SpreadsheetChecks.Invalid),
    ("The downloadable Excel template imports after one book is entered", SpreadsheetChecks.WebsiteTemplate),
    ("Catalog workbooks preserve edition metadata, identity and contributor row numbers", SpreadsheetChecks.Catalog),
    ("Exact matches include owned and wished equivalent ISBNs", () => Run(ExactMatching)),
    ("Other-edition hints are conservative", () => Run(OtherEditionHints)),
    ("Cover groups count each format without merging edition records", () => Run(CoverGrouping)),
    ("Cover URLs prefer saved images and fall back to valid ISBNs", () => Run(CoverChecks.Sources)),
    ("Title search finds edition ISBNs without artwork and distinct cover choices", CoverSearchChecks.EditionsAndCovers),
    ("Cover search handles exact ISBNs, partial outages, bad responses and cancellation", CoverSearchChecks.IsbnAndFailures),
    ("Comic type and SNW have distinct catalog labels", () => Run(BookClassification))
};

var failures = 0;
foreach (var test in tests)
{
    try
    {
        await test.Run();
        Console.WriteLine($"PASS {test.Name}");
    }
    catch (Exception error)
    {
        failures++;
        Console.Error.WriteLine($"FAIL {test.Name}: {error}");
    }
}
Console.WriteLine($"{tests.Length - failures}/{tests.Length} checks passed.");
return failures == 0 ? 0 : 1;

static Task Run(Action assertion)
{
    assertion();
    return Task.CompletedTask;
}

static void IsbnChecksums()
{
    Check.True(IsbnUtility.IsValid("0-306-40615-2"));
    Check.True(IsbnUtility.IsValid("978-0-306-40615-7"));
    Check.True(IsbnUtility.IsValid("0-8044-2957-X"));
    Check.True(IsbnUtility.IsValid("9791090636071"));
    Check.Equal("080442957X", IsbnUtility.Normalize(" 0-8044-2957-x\n"));
}

static void InvalidIsbns()
{
    foreach (var value in new[]
    {
        "", "9780306406158", "0306406153", "X804429570", "978O306406157",
        "1234567890128", "0000000000000", "９７８０３０６４０６１５７", "٠٨٠٤٤٢٩٥٧X",
        "9780306406157\u200B"
    })
    {
        Check.False(IsbnUtility.IsValid(value), $"Should reject {value}");
        Check.Equal<string?>(null, IsbnUtility.Canonical(value));
    }
}

static void IsbnCanonicalization()
{
    Check.Equal("9780306406157", IsbnUtility.Canonical("0-306-40615-2"));
    Check.Equal("9780306406157", IsbnUtility.Canonical(" 978-0-306-40615-7 "));
    Check.Equal("9780804429573", IsbnUtility.Canonical("080442957x"));
    Check.Equal("9791090636071", IsbnUtility.Canonical("9791090636071"));
    Check.False(IsbnUtility.Canonical("9791090636071") == IsbnUtility.Canonical("9781090636072"));
}

static void BookValidation()
{
    var book = CompleteBook();
    Check.Equal<string?>(null, book.ValidationError);
    Check.Equal(0.25, book.Progress);
    Check.NotNull((book with { Title = " \n" }).ValidationError);
    Check.NotNull((book with { PageCount = -1 }).ValidationError);
    Check.NotNull((book with { CurrentPage = -1 }).ValidationError);
    Check.NotNull((book with { CurrentPage = 201 }).ValidationError);
    Check.NotNull((book with { Rating = 6 }).ValidationError);
    Check.NotNull((book with { Rating = -1 }).ValidationError);
    Check.NotNull((book with { Isbn = "9780306406158" }).ValidationError);
    Check.NotNull((book with { PublicationYear = "19x4" }).ValidationError);
    Check.Equal<string?>(null, (book with { Isbn = "", PublicationYear = "", PageCount = 0 }).ValidationError);
    Check.Equal(0.0, (book with { CurrentPage = -1 }).Progress);
    Check.Equal(1.0, (book with { CurrentPage = 300 }).Progress);
    Check.Equal(0.0, (book with { PageCount = 0 }).Progress);
    Check.Equal(1.0, (book with { PageCount = 0, ReadingStatus = ReadingStatus.Finished }).Progress);
}

static void ExactMatching()
{
    var owned = CompleteBook();
    owned.Isbn = "0306406152";
    var wish = owned with { Id = Guid.NewGuid(), Isbn = "9780306406157", Ownership = OwnershipStatus.Wishlist };
    var other = owned with { Id = Guid.NewGuid(), Isbn = "9780804429573" };
    Check.Equal(new[] { owned.Id, wish.Id }, CatalogMatcher.ExactMatches("978-0-306-40615-7", new[] { owned, wish, other }).Select(b => b.Id).ToArray(), sequence: true);
    var invalid = owned with { Id = Guid.NewGuid(), Isbn = "bad" };
    var blank = owned with { Id = Guid.NewGuid(), Isbn = "" };
    Check.Equal(0, CatalogMatcher.ExactMatches("", new[] { invalid, blank }).Count);
    Check.Equal(0, CatalogMatcher.ExactMatches("bad", new[] { invalid, blank }).Count);
}

static void OtherEditionHints()
{
    var candidate = CompleteBook() with { Title = "Q-SQUARED", Authors = "Péter David" };
    var ebook = candidate with { Id = Guid.NewGuid(), Title = "Q squared", Authors = "Peter   David", Isbn = "9780804429573", Format = BookFormat.Ebook };
    var noIsbn = ebook with { Id = Guid.NewGuid(), Isbn = "", Format = BookFormat.Paperback };
    var exact = candidate with { Id = Guid.NewGuid(), Isbn = "0306406152" };
    var differentAuthor = ebook with { Id = Guid.NewGuid(), Authors = "Another Author" };
    var differentTitle = ebook with { Id = Guid.NewGuid(), Title = "Q Squared: Part Two", Isbn = "" };
    var missingAuthor = ebook with { Id = Guid.NewGuid(), Authors = "" };
    var matches = CatalogMatcher.PossibleOtherEditions(candidate, new[] { candidate, ebook, noIsbn, exact, differentAuthor, differentTitle, missingAuthor });
    Check.Equal(new[] { ebook.Id, noIsbn.Id }, matches.Select(b => b.Id).ToArray(), sequence: true);
    Check.Equal(0, CatalogMatcher.PossibleOtherEditions(candidate with { Authors = "" }, new[] { ebook }).Count);
    Check.Equal(0, CatalogMatcher.PossibleOtherEditions(candidate with { Title = "" }, new[] { ebook }).Count);
}

static void CoverGrouping()
{
    var first = CompleteBook() with { Title = "Q Squared", Format = BookFormat.Paperback };
    var second = first with { Id = Guid.NewGuid(), Title = "  q   SQUARED\t", Isbn = "9780804429573", Notes = "Another physical copy", ReadingStatus = ReadingStatus.Unread };
    var ebook = first with { Id = Guid.NewGuid(), Format = BookFormat.Ebook };
    var wished = first with { Id = Guid.NewGuid(), Ownership = OwnershipStatus.Wishlist };
    var sequel = first with { Id = Guid.NewGuid(), Title = "Q Squared: Part Two", Isbn = "" };
    var books = new[] { first, ebook, second, wished, sequel };
    var before = books.Select(book => book with { }).ToArray();
    var groups = CoverGroups.Group(books);
    Check.Equal(3, groups.Length);
    Check.Equal(new[] { first.Id, ebook.Id, second.Id }, groups[0].Select(book => book.Id).ToArray(), sequence: true);
    Check.Equal(wished.Id, groups[1][0].Id);
    Check.Equal(sequel.Id, groups[2][0].Id);
    Check.Equal(new[] { "Paperback ×2", "E-book ×1" }, CoverGroups.FormatCounts(groups[0]).Select(count => count.Label).ToArray(), sequence: true);
    Check.Equal(5, groups.Sum(group => group.Length));
    Check.True(before.SequenceEqual(books));
    Check.Equal(1, CoverGroups.Group(books.Where(book => book.Isbn == second.Isbn))[0].Length);
    Check.Equal(1, CoverGroups.Group(new[] { first })[0].Length);
    Check.Equal(0, CoverGroups.Group([]).Length);
    Check.True(CoverGroups.SameGroup(first, ebook));
    var printGroup = CoverGroups.Group(books.Where(book => book.Format == BookFormat.Paperback))[0];
    Check.Equal(new[] { "Paperback ×2" }, CoverGroups.FormatCounts(printGroup).Select(count => count.Label).ToArray(), sequence: true);
    Check.True(CoverGroups.CopyLabel(ebook, 0).Contains("E-book"));
    Check.False(CoverGroups.SameGroup(first, wished));
    Check.True(CoverGroups.SameGroup(first with { Title = "Café" }, second with { Title = "CAFE\u0301" }));
    Check.True(CoverGroups.SameGroup(first, second with { Title = "Q-Squared" }));
}

static void BookClassification()
{
    var comic = CompleteBook() with { Kind = BookKind.Comic, Series = TrekSeries.StrangeNewWorlds, Format = BookFormat.Ebook };
    Check.Equal("SNW", comic.Series.ShortName());
    Check.Equal("COMIC · SNW", comic.CatalogLabel());
    Check.NotNull((comic with { Kind = (BookKind)999 }).ValidationError);
}

static Book CompleteBook() => new()
{
    Id = Guid.Parse("cf33324d-55ab-44be-aee2-56d2d9814967"),
    Title = "Synthetic test edition", Authors = "Example Author", Series = TrekSeries.OriginalSeries,
    BookNumber = "2", Isbn = "9780306406157", Publisher = "Example Publisher", PublicationYear = "1988",
    Edition = "First printing", Format = BookFormat.Hardcover, Ownership = OwnershipStatus.Owned,
    ReadingStatus = ReadingStatus.Reading, PageCount = 200, CurrentPage = 50, Rating = 4,
    Notes = "Signed copy — test only\nSecond line.", AddedAt = DateTimeOffset.Parse("2026-01-02T03:04:05.1234567Z"),
    FinishedAt = null, CoverUrl = "https://example.invalid/cover.jpg"
};

static class Check
{
    public static void True(bool value, string? message = null)
    {
        if (!value) throw new InvalidOperationException(message ?? "Expected true.");
    }
    public static void False(bool value, string? message = null) => True(!value, message ?? "Expected false.");
    public static void NotNull(object? value) => True(value is not null, "Expected a validation error.");
    public static void Equal<T>(T expected, T actual)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException($"Expected {expected}, got {actual}.");
    }
    public static void Equal<T>(T[] expected, T[] actual, bool sequence)
    {
        if (!sequence) throw new ArgumentException("Sequence equality must be explicit.", nameof(sequence));
        if (!expected.SequenceEqual(actual))
            throw new InvalidOperationException($"Sequences differ. Expected [{string.Join(", ", expected)}], got [{string.Join(", ", actual)}].");
    }
    public static void Throws(Action action)
    {
        try { action(); }
        catch (Exception) { return; }
        throw new InvalidOperationException("Expected an exception.");
    }
    public static async Task ThrowsAsync(Func<Task> action)
    {
        try { await action(); }
        catch (Exception) { return; }
        throw new InvalidOperationException("Expected an exception.");
    }
}
