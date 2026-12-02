using StarfleetLibrary.Core;

namespace StarfleetLibrary.Server.Data;

// Shared queue entries contain only the submitted bibliographic fields.
public sealed class SpreadsheetCandidate
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Fingerprint { get; set; } = "";
    public string Isbn { get; set; } = "";
    public string Title { get; set; } = "";
    public string Authors { get; set; } = "";
    public BookFormat? Format { get; set; }
    public BookKind? Kind { get; set; }
    public Guid? EditionId { get; set; }
}

public sealed class SpreadsheetCopy
{
    public Guid MemberId { get; set; }
    public Guid SourceId { get; set; }
    public Guid CandidateId { get; set; }
    public OwnershipStatus Ownership { get; set; }
    public string Notes { get; set; } = "";
    public long CreatedAt { get; set; }
    public bool Delivered { get; set; }
    public string? RejectionReason { get; set; }
}
