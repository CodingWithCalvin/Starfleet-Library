using System.Text.Json.Serialization;

namespace StarfleetLibrary.Core;

public sealed record ValidationIssue([property: JsonPropertyName("error")] string Message,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Field = null);

// Stable IDs for the original catalog. The database assigns IDs to additional series.
public enum TrekSeries { OriginalSeries, NextGeneration, DeepSpaceNine, Voyager, Enterprise, Discovery, Picard, Other, StrangeNewWorlds, Titan, NewFrontier, Vanguard, Seekers, CorpsOfEngineers, TemporalInvestigations, LowerDecks, Prodigy, AnimatedSeries }
public enum BookKind { Book, Comic }
public enum BookFormat { Paperback, Hardcover, Ebook, Audiobook }
public enum OwnershipStatus { Owned, Wishlist }
public enum ReadingStatus { Unread, Reading, Finished }

/// <summary>An individual edition/copy; different formats can have separate reading logs.</summary>
public sealed record Book
{
    [JsonRequired] public Guid Id { get; set; } = Guid.NewGuid();
    [JsonRequired] public string Title { get; set; } = string.Empty;
    [JsonRequired] public string Authors { get; set; } = string.Empty;
    [JsonRequired] public TrekSeries Series { get; set; } = TrekSeries.Other;
    [JsonRequired] public string BookNumber { get; set; } = string.Empty;
    [JsonRequired] public string Isbn { get; set; } = string.Empty;
    [JsonRequired] public string Publisher { get; set; } = string.Empty;
    [JsonRequired] public string PublicationYear { get; set; } = string.Empty;
    [JsonRequired] public string Edition { get; set; } = string.Empty;
    [JsonRequired] public BookFormat Format { get; set; } = BookFormat.Paperback;
    public BookKind Kind { get; set; } = BookKind.Book;
    [JsonRequired] public OwnershipStatus Ownership { get; set; } = OwnershipStatus.Owned;
    [JsonRequired] public ReadingStatus ReadingStatus { get; set; } = ReadingStatus.Unread;
    [JsonRequired] public int PageCount { get; set; }
    [JsonRequired] public int CurrentPage { get; set; }
    [JsonRequired] public int Rating { get; set; }
    [JsonRequired] public string Notes { get; set; } = string.Empty;
    [JsonRequired] public DateTimeOffset AddedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? FinishedAt { get; set; }
    public string? CoverUrl { get; set; }
    // Legacy empty and "auto" values also mean no story arc.
    public string StoryArcId { get; set; } = string.Empty;
    // Null means the part is unspecified; zero is a complete-arc omnibus. This is not BookNumber.
    public int? StoryArcPart { get; set; }
    // Set only for copies linked to the approved community catalog.
    public Guid? DefinitionId { get; set; }
    public Guid? WorkId { get; set; }
    public long DefinitionVersion { get; set; }
    public long CopyRevision { get; set; }

    [JsonIgnore]
    public double Progress => ReadingStatus == global::StarfleetLibrary.Core.ReadingStatus.Finished ? 1 :
        PageCount > 0 ? Math.Clamp((double)CurrentPage / PageCount, 0, 1) : 0;

    [JsonIgnore]
    public string? ValidationError => Validate()?.Message;

    public ValidationIssue? Validate(CatalogReferenceData? references = null)
    {
        if (Id == Guid.Empty) return new("The book identifier cannot be empty.");
        if (Title is null || Authors is null || BookNumber is null || Isbn is null || Publisher is null ||
            PublicationYear is null || Edition is null || Notes is null)
            return new("Text fields cannot be null.");
        if (string.IsNullOrWhiteSpace(Title)) return new("Enter a book title.", "title");
        if (StoryArcId is null || StoryArcId.Length > 100 || StoryArcId.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-')) return new("Choose a valid story arc.", "storyArcId");
        if (StoryArcPart is < 0 or > 1000) return new("Choose a story arc before setting its part.", "storyArcPart");
        if (StoryArcPart is not null && StoryArcs.CanonicalId(StoryArcId) == "none") return new("Choose a story arc before setting its part.", "storyArcId");
        references ??= CatalogReferenceData.Seed;
        if (StoryArcPart is > 0 && references.FindArc(StoryArcId) is { } arc && !arc.Parts.Any(p => p.Number == StoryArcPart)) return new("Choose a part from this story arc.", "storyArcPart");
        const string invalidSelection = "Choose a recognized series, format, ownership, and reading status.";
        if (references.FindSeries(Series) is null) return new(invalidSelection, "series");
        if (!Enum.IsDefined(Format)) return new(invalidSelection, "format");
        if (!Enum.IsDefined(Kind)) return new(invalidSelection, "publicationType");
        if (!Enum.IsDefined(Ownership)) return new(invalidSelection, "ownership");
        if (!Enum.IsDefined(ReadingStatus)) return new(invalidSelection, "readingStatus");
        if (PageCount < 0 || CurrentPage < 0) return new("Page numbers cannot be negative.", PageCount < 0 ? "pageCount" : "currentPage");
        if (DefinitionId is null && PageCount > 0 && CurrentPage > PageCount) return new("Current page cannot exceed the total pages.", "currentPage");
        if (Rating is < 0 or > 5) return new("Choose a rating from zero to five stars.", "rating");
        if (!string.IsNullOrWhiteSpace(Isbn) && !IsbnUtility.IsValid(Isbn))
            return new("Enter a valid ISBN-10 or ISBN-13, or leave ISBN empty.", "isbn");
        var year = PublicationYear.Trim();
        if (year.Length != 0 && (year.Length != 4 || year.Any(c => c is < '0' or > '9')))
            return new("Enter a four-digit publication year, or leave it empty.", "publicationYear");
        return null;
    }
}

public static class BookLabels
{
    public static string DisplayName(this TrekSeries value) => value switch
    {
        TrekSeries.OriginalSeries => "The Original Series",
        TrekSeries.NextGeneration => "The Next Generation",
        TrekSeries.DeepSpaceNine => "Deep Space Nine",
        TrekSeries.Voyager => "Voyager",
        TrekSeries.Enterprise => "Enterprise",
        TrekSeries.Discovery => "Discovery",
        TrekSeries.Picard => "Picard",
        TrekSeries.StrangeNewWorlds => "Strange New Worlds",
        TrekSeries.Titan => "Titan", TrekSeries.NewFrontier => "New Frontier", TrekSeries.Vanguard => "Vanguard", TrekSeries.Seekers => "Seekers",
        TrekSeries.CorpsOfEngineers => "Starfleet Corps of Engineers", TrekSeries.TemporalInvestigations => "Department of Temporal Investigations",
        TrekSeries.LowerDecks => "Lower Decks", TrekSeries.Prodigy => "Prodigy", TrekSeries.AnimatedSeries => "The Animated Series",
        _ => "Other / Crossover"
    };

    public static string ShortName(this TrekSeries value) => value switch
    {
        TrekSeries.OriginalSeries => "TOS", TrekSeries.NextGeneration => "TNG",
        TrekSeries.DeepSpaceNine => "DS9", TrekSeries.Voyager => "VOY",
        TrekSeries.Enterprise => "ENT", TrekSeries.Discovery => "DIS",
        TrekSeries.Picard => "PIC", TrekSeries.StrangeNewWorlds => "SNW", TrekSeries.Titan => "TITAN", TrekSeries.NewFrontier => "NF",
        TrekSeries.Vanguard => "VAN", TrekSeries.Seekers => "SEEK", TrekSeries.CorpsOfEngineers => "SCE", TrekSeries.TemporalInvestigations => "DTI",
        TrekSeries.LowerDecks => "LD", TrekSeries.Prodigy => "PRO", TrekSeries.AnimatedSeries => "TAS", _ => "OTHER"
    };

    public static string DisplayName(this BookKind value) => value == BookKind.Comic ? "Comic" : "Book";

    public static string CatalogLabel(this Book book) => book.Kind == BookKind.Comic
        ? BookClassification.MainSeries(book) == TrekSeries.Other ? "COMIC" : $"COMIC · {BookClassification.MainSeries(book).ShortName()}"
        : BookClassification.MainSeries(book).ShortName();

    public static string DisplayName(this BookFormat value) => value switch
    {
        BookFormat.Paperback => "Paperback", BookFormat.Hardcover => "Hardcover",
        BookFormat.Ebook => "E-book", BookFormat.Audiobook => "Audiobook", _ => "Unknown"
    };

    public static string DisplayName(this OwnershipStatus value) => value == OwnershipStatus.Owned ? "Owned" : "Wish list";

    public static string DisplayName(this ReadingStatus value) => value switch
    {
        ReadingStatus.Unread => "Unread", ReadingStatus.Reading => "Reading",
        ReadingStatus.Finished => "Finished", _ => "Unknown"
    };
}
