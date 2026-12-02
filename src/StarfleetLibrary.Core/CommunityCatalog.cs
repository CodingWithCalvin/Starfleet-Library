namespace StarfleetLibrary.Core;

public enum PublicationType { Novel, Comic, Reference, TechnicalManual, Guide, OtherLicensedPublication }
public enum ReviewState { Pending, Approved, Rejected, Superseded }

/// <summary>Public edition metadata. Personal ownership and reading fields do not belong here.</summary>
public sealed record EditionMetadata
{
    public string Title { get; init; } = "";
    public string Authors { get; init; } = "";
    public string Isbn { get; init; } = "";
    public string PublisherIdentifier { get; init; } = "";
    public string Publisher { get; init; } = "";
    public string PublicationYear { get; init; } = "";
    public string Edition { get; init; } = "";
    public BookFormat Format { get; init; }
    public BookKind Kind { get; init; }
    public PublicationType PublicationType { get; init; }
    public TrekSeries Series { get; init; } = TrekSeries.Other;
    public string BookNumber { get; init; } = "";
    public string StoryArcId { get; init; } = "";
    public int? StoryArcPart { get; init; }
    public int PageCount { get; init; }
    public string? CoverAssetId { get; init; }
    public string OfficialSourceUrl { get; init; } = "";
    public string EligibilityNotes { get; init; } = "";

    public EditionMetadata Normalize() => this with
    {
        Title = Title.Trim(), Authors = Authors.Trim(), Isbn = IsbnUtility.Canonical(Isbn) ?? Isbn.Trim(),
        PublisherIdentifier = PublisherIdentifier.Trim(), Publisher = Publisher.Trim(), PublicationYear = PublicationYear.Trim(),
        Edition = Edition.Trim(), BookNumber = BookNumber.Trim(), OfficialSourceUrl = OfficialSourceUrl.Trim(), EligibilityNotes = EligibilityNotes.Trim()
    };

    [System.Text.Json.Serialization.JsonIgnore]
    public string? ValidationError
    {
        get
        {
            var fields = new[] { Title, Authors, Isbn, PublisherIdentifier, Publisher, PublicationYear, Edition, BookNumber, StoryArcId, OfficialSourceUrl, EligibilityNotes };
            if (fields.Any(s => s is null)) return "Text fields cannot be null.";
            if (Title.Length > 500 || Authors.Length > 1000 || Publisher.Length > 300 || Edition.Length > 300 ||
                PublisherIdentifier.Length > 200 || OfficialSourceUrl.Length > 2000 || EligibilityNotes.Length > 4000 || BookNumber.Length > 40)
                return "A metadata field is too long.";
            if (!Enum.IsDefined(PublicationType)) return "Choose a publication type.";
            if ((PublicationType == PublicationType.Comic) != (Kind == BookKind.Comic)) return "Comic definitions must use the comic publication type.";
            if (string.IsNullOrWhiteSpace(Publisher)) return "Enter the publisher.";
            if (string.IsNullOrWhiteSpace(Isbn) && string.IsNullOrWhiteSpace(PublisherIdentifier)) return "Enter an ISBN or a publisher/issue identifier.";
            if (!Uri.TryCreate(OfficialSourceUrl, UriKind.Absolute, out var source) || source.Scheme != "https" ||
                source.IsLoopback || source.UserInfo.Length != 0 || System.Net.IPAddress.TryParse(source.Host, out _))
                return "Provide an HTTPS publisher or license-holder reference.";
            if (string.IsNullOrWhiteSpace(EligibilityNotes)) return "Explain how the source confirms this is an officially licensed Star Trek publication.";
            if (CoverAssetId is not null && (CoverAssetId.Length != 64 || CoverAssetId.Any(c => !char.IsAsciiHexDigit(c)))) return "Choose an uploaded cover.";
            return new Book { Title = Title, Authors = Authors, Isbn = Isbn, Publisher = Publisher,
                PublicationYear = PublicationYear, Edition = Edition, Format = Format, Kind = Kind, Series = Series,
                BookNumber = BookNumber, StoryArcId = StoryArcId, StoryArcPart = StoryArcPart, PageCount = PageCount }.ValidationError;
        }
    }
}

public sealed record CatalogEdition(Guid Id, Guid WorkId, long Version, EditionMetadata Metadata);
public sealed record CatalogProposal(Guid Id, Guid EditionId, Guid SubmitterId, long BaseVersion, EditionMetadata Metadata,
    ReviewState State, int Approvals, int RequiredApprovals, DateTimeOffset SubmittedAt, string? ApprovalSource = null);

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
    public string Notes { get; init; } = "";
    public DateTimeOffset AddedAt { get; init; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? FinishedAt { get; init; }
    public bool Deleted { get; init; }

    [System.Text.Json.Serialization.JsonIgnore]
    public string? ValidationError => Id == Guid.Empty || EditionId == Guid.Empty ? "Choose a copy and an approved edition." :
        Revision < 0 ? "Invalid copy revision." : !Enum.IsDefined(Ownership) || !Enum.IsDefined(ReadingStatus) ? "Choose valid ownership and reading states." :
        CurrentPage < 0 ? "Reading progress cannot be negative." : Rating is < 0 or > 5 ? "Choose a rating from zero to five." :
        Notes is null || Notes.Length > 20000 ? "Notes must contain at most 20,000 characters." : null;
}
