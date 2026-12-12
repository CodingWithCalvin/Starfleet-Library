namespace StarfleetLibrary.Core;

// Published editions and review snapshots use these numeric IDs.
public enum PublicationType
{
    Novel = 0, Comic = 1, Reference = 2, TechnicalManual = 3, Guide = 4, OtherLicensedPublication = 5,
    EpisodeNovelization = 6, FilmNovelization = 7, Omnibus = 8, Anthology = 9, OriginalNovel = 10,
    Novella = 11, ShortStoryCollection = 12, ShortStory = 13
}
public enum ReviewState { Pending, Approved, Rejected, Superseded }
public enum CopyCondition { Poor, Fair, Good, VeryGood, NearMint, Mint }

/// <summary>Public edition metadata. Personal ownership and reading fields do not belong here.</summary>
public sealed record EditionMetadata
{
    public string Title { get; init; } = "";
    public string Authors { get; init; } = "";
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Guid[]? AuthorIds { get; init; }

    public bool SameContent(EditionMetadata other) =>
        (this with { AuthorIds = other.AuthorIds }) == other &&
        (AuthorIds is null ? other.AuthorIds is null : other.AuthorIds is not null && AuthorIds.SequenceEqual(other.AuthorIds));
    public string Isbn { get; init; } = "";
    public string PublisherIdentifier { get; init; } = "";
    public string Publisher { get; init; } = "";
    public string PublicationYear { get; init; } = "";
    public string Edition { get; init; } = "";
    public BookFormat Format { get; init; }
    public BookKind Kind { get; init; }
    public PublicationType PublicationType { get; init; }
    // Omitted fields from older clients preserve the reviewed edition's classification.
    public bool? IsYoungAdult { get; init; }
    public bool? IsRelaunch { get; init; }
    public TrekSeries Series { get; init; } = TrekSeries.Other;
    public string BookNumber { get; init; } = "";
    private string storyArcId = "none";
    public string StoryArcId { get => storyArcId; init => storyArcId = StoryArcs.CanonicalId(value); }
    public int? StoryArcPart { get; init; }
    public int PageCount { get; init; }
    public string? CoverAssetId { get; init; }
    public string? OfficialSourceUrl { get; init; }
    public string? EligibilityNotes { get; init; }

    private bool SupportsRelaunch => PublicationType is
        PublicationType.Novel or PublicationType.OriginalNovel or PublicationType.EpisodeNovelization or
        PublicationType.FilmNovelization or PublicationType.Omnibus or PublicationType.Anthology or
        PublicationType.Novella or PublicationType.ShortStoryCollection or PublicationType.ShortStory;

    public EditionMetadata Normalize(EditionMetadata? previous = null) => this with
    {
        IsYoungAdult = IsYoungAdult ?? previous?.IsYoungAdult ?? false,
        IsRelaunch = IsRelaunch ?? (SupportsRelaunch && previous?.IsRelaunch == true),
        Title = Title.Trim(), Authors = CatalogAuthors.Standardize(Authors), Isbn = IsbnUtility.Canonical(Isbn) ?? Isbn.Trim(),
        PublisherIdentifier = PublisherIdentifier.Trim(), Publisher = PublisherNames.Standardize(Publisher), PublicationYear = PublicationYear.Trim(),
        Edition = Edition.Trim(), BookNumber = BookNumber.Trim(),
        OfficialSourceUrl = OfficialSourceUrl?.Trim() ?? previous?.OfficialSourceUrl ?? "",
        EligibilityNotes = EligibilityNotes?.Trim() ?? previous?.EligibilityNotes ?? ""
    };

    [System.Text.Json.Serialization.JsonIgnore]
    public string? ValidationError => Validate()?.Message;

    public ValidationIssue? Validate(EditionMetadata? approved = null, CatalogReferenceData? references = null)
    {
        var fields = new (string Name, string? Text, int MaxLength)[]
        {
            ("title", Title, 500), ("authors", Authors, 1000), ("isbn", Isbn, int.MaxValue),
            ("publisherIdentifier", PublisherIdentifier, 200), ("publisher", Publisher, 300),
            ("publicationYear", PublicationYear, int.MaxValue), ("edition", Edition, 300),
            ("bookNumber", BookNumber, 40), ("storyArcId", StoryArcId, int.MaxValue)
        };
        foreach (var field in fields)
            if (field.Text is null) return new("Text fields cannot be null.", field.Name);
        const string tooLong = "A metadata field is too long.";
        foreach (var field in fields)
            if (field.Text?.Length > field.MaxLength) return new(tooLong, field.Name);
        if (AuthorIds is { } ids && (ids.Length > 100 || ids.Any(id => id == Guid.Empty) || ids.Distinct().Count() != ids.Length))
            return new("Choose each credited author once, up to 100 authors.", "authors");
        if (CatalogAuthors.Standardize(Authors).Length > 1000) return new(tooLong, "authors");
        if (OfficialSourceUrl?.Length > 2000) return new(tooLong, "officialSourceUrl");
        if (EligibilityNotes?.Length > 4000) return new(tooLong, "eligibilityNotes");
        if (!Enum.IsDefined(PublicationType)) return new("Choose a publication type.", "publicationType");
        if ((PublicationType == PublicationType.Comic) != (Kind == BookKind.Comic)) return new("Comic definitions must use the comic publication type.", "publicationType");
        if (IsRelaunch == true && !SupportsRelaunch)
            return new("Relaunch applies only to prose fiction and its collections.", "isRelaunch");
        if (string.IsNullOrWhiteSpace(Publisher)) return new("Enter the publisher.", "publisher");
        if (string.IsNullOrWhiteSpace(Isbn) && string.IsNullOrWhiteSpace(PublisherIdentifier)) return new("Enter an ISBN or a publisher/issue identifier.", "isbn");
        if (!string.IsNullOrWhiteSpace(OfficialSourceUrl) && (!Uri.TryCreate(OfficialSourceUrl, UriKind.Absolute, out var source) ||
            source.Scheme != "https" || source.IsLoopback || source.UserInfo.Length != 0 || System.Net.IPAddress.TryParse(source.Host, out _)))
            return new("Use a public HTTPS link for the publisher or license-holder page.", "officialSourceUrl");
        if (CoverAssetId is not null && (CoverAssetId.Length != 64 || CoverAssetId.Any(c => !char.IsAsciiHexDigit(c)))) return new("Choose an uploaded cover.", "coverAssetId");
        references ??= CatalogReferenceData.Seed;
        var bookError = new Book { Title = Title, Authors = Authors, Isbn = Isbn, Publisher = Publisher,
            PublicationYear = PublicationYear, Edition = Edition, Format = Format, Kind = Kind, Series = Series,
            BookNumber = BookNumber, StoryArcId = StoryArcId, StoryArcPart = StoryArcPart, PageCount = PageCount }.Validate(references);
        if (bookError is not null) return bookError;

        // An unrelated correction can preserve an already published series and arc.
        if (StoryArcId != "none" && (approved?.Series != Series || approved.StoryArcId != StoryArcId || approved.StoryArcPart != StoryArcPart))
        {
            var arc = references.FindArc(StoryArcId);
            if (arc is null) return new("Choose a listed story arc or No story arc.", "storyArcId");
            var seriesName = references.FindSeries(Series)!.Name;
            if (!StoryArcs.IncludesSeries(arc, Series))
                return new($"{arc.Name} does not belong to {seriesName}. Choose an arc for this series or No story arc.", "storyArcId");
            if (StoryArcPart is > 0 && arc.Parts.FirstOrDefault(p => p.Number == StoryArcPart) is { } part &&
                !StoryArcs.IncludesSeries(arc, part, Series))
                return new($"Part {part.Number} of {arc.Name} does not belong to {seriesName}. Choose a part for this series.", "storyArcPart");
        }
        return null;
    }
}

public sealed record CatalogEdition(Guid Id, Guid WorkId, long Version, EditionMetadata Metadata, string? FeaturedCoverAssetId = null)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? LinkedEditionCount { get; init; }
}
public sealed record CatalogProposal(Guid Id, Guid EditionId, Guid SubmitterId, long BaseVersion, EditionMetadata Metadata,
    ReviewState State, int Approvals, int RequiredApprovals, DateTimeOffset SubmittedAt, string? ApprovalSource = null,
    Guid? TargetEditionId = null, Guid? CoverEditionId = null);

/// <summary>One owned or wished copy. Metadata is obtained from its approved edition.</summary>
public sealed record CollectionCopy
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid EditionId { get; init; }
    public long Revision { get; init; }
    public OwnershipStatus Ownership { get; init; }
    public ReadingStatus ReadingStatus { get; init; }
    public int CurrentPage { get; init; }
    public int Rating { get; init; }
    public CopyCondition? Condition
    {
        get;
        init { field = value; ConditionSpecified = true; }
    }
    // Older clients omit this field when editing a copy. An explicit null clears its grade.
    [System.Text.Json.Serialization.JsonIgnore]
    public bool ConditionSpecified { get; private init; }
    public string Notes { get; init; } = "";
    public DateTimeOffset AddedAt { get; init; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? FinishedAt { get; init; }
    public bool Deleted { get; init; }

    [System.Text.Json.Serialization.JsonIgnore]
    public string? ValidationError => Validate()?.Message;

    public ValidationIssue? Validate()
    {
        if (Id == Guid.Empty || EditionId == Guid.Empty) return new("Choose a copy and an approved edition.");
        if (Revision < 0) return new("Invalid copy revision.");
        if (!Enum.IsDefined(Ownership)) return new("Choose valid ownership and reading states.", "ownership");
        if (!Enum.IsDefined(ReadingStatus)) return new("Choose valid ownership and reading states.", "readingStatus");
        if (CurrentPage < 0) return new("Reading progress cannot be negative.", "currentPage");
        if (Rating is < 0 or > 5) return new("Choose a rating from zero to five.", "rating");
        if (Condition is { } grade && !Enum.IsDefined(grade)) return new("Choose a valid copy condition.", "condition");
        if (Notes is null || Notes.Length > 20000) return new("Notes must contain at most 20,000 characters.", "notes");
        return null;
    }
}
