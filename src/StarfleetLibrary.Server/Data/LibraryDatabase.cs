using Microsoft.EntityFrameworkCore;
using StarfleetLibrary.Core;

namespace StarfleetLibrary.Server.Data;

public sealed class LibraryDatabase(DbContextOptions<LibraryDatabase> options) : DbContext(options)
{
    public DbSet<Member> Members => Set<Member>();
    public DbSet<MemberProfile> MemberProfiles => Set<MemberProfile>();
    public DbSet<PasswordAccount> PasswordAccounts => Set<PasswordAccount>();
    public DbSet<EmailTicket> EmailTickets => Set<EmailTicket>();
    public DbSet<ExternalIdentity> Identities => Set<ExternalIdentity>();
    public DbSet<SeriesEntry> Series => Set<SeriesEntry>();
    public DbSet<ArcEntry> StoryArcs => Set<ArcEntry>();
    public DbSet<ArcSeries> ArcSeries => Set<ArcSeries>();
    public DbSet<CatalogAuthor> Authors => Set<CatalogAuthor>();
    public DbSet<EditionAuthor> EditionAuthors => Set<EditionAuthor>();
    public DbSet<Work> Works => Set<Work>();
    public DbSet<Definition> Definitions => Set<Definition>();
    public DbSet<Proposal> Proposals => Set<Proposal>();
    public DbSet<EditionWorkLink> EditionWorkLinks => Set<EditionWorkLink>();
    public DbSet<WorkCoverChoice> WorkCoverChoices => Set<WorkCoverChoice>();
    public DbSet<WorkCoverPreference> WorkCoverPreferences => Set<WorkCoverPreference>();
    public DbSet<Review> Reviews => Set<Review>();
    public DbSet<PersonalCopy> Copies => Set<PersonalCopy>();
    public DbSet<BootstrapImport> BootstrapImports => Set<BootstrapImport>();
    public DbSet<AuditEvent> Audit => Set<AuditEvent>();
    public DbSet<CoverAsset> CoverAssets => Set<CoverAsset>();
    public DbSet<CoverUpload> CoverUploads => Set<CoverUpload>();
    public DbSet<CatalogReport> Reports => Set<CatalogReport>();
    public DbSet<ImportReceipt> ImportReceipts => Set<ImportReceipt>();
    public DbSet<SpreadsheetCandidate> SpreadsheetCandidates => Set<SpreadsheetCandidate>();
    public DbSet<SpreadsheetCopy> SpreadsheetCopies => Set<SpreadsheetCopy>();
    public DbSet<SharingProfile> SharingProfiles => Set<SharingProfile>();
    public DbSet<Friendship> Friendships => Set<Friendship>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<Member>().Property(x => x.DisplayName).HasMaxLength(120);
        // Anonymous attribution for completed catalog work is never a sign-in or a directory entry.
        model.Entity<Member>().HasQueryFilter(x => !x.IsHistoricalContributor);
        model.Entity<MemberProfile>().HasKey(x => x.MemberId);
        model.Entity<MemberProfile>().HasOne<Member>().WithMany().HasForeignKey(x => x.MemberId).OnDelete(DeleteBehavior.Cascade);
        model.Entity<MemberProfile>().Property(x => x.Bio).HasMaxLength(1000);
        model.Entity<MemberProfile>().Property(x => x.Location).HasMaxLength(120);
        model.Entity<MemberProfile>().Property(x => x.FavoriteSeries).HasMaxLength(120);
        model.Entity<MemberProfile>().Property(x => x.CompleteSeries).HasDefaultValueSql("'[]'");
        model.Entity<MemberProfile>().Property(x => x.AvatarSource).HasMaxLength(10);
        model.Entity<MemberProfile>().Property(x => x.Revision).IsConcurrencyToken();
        model.Entity<SharingProfile>().HasKey(x => x.MemberId);
        model.Entity<SharingProfile>().HasOne<Member>().WithMany().HasForeignKey(x => x.MemberId).OnDelete(DeleteBehavior.Restrict);
        model.Entity<SharingProfile>().Property(x => x.FriendCode).HasMaxLength(20);
        model.Entity<SharingProfile>().HasIndex(x => x.FriendCode).IsUnique();
        model.Entity<SharingProfile>().Property(x => x.PublicToken).HasMaxLength(32);
        model.Entity<SharingProfile>().HasIndex(x => x.PublicToken).IsUnique().HasFilter("[PublicToken] IS NOT NULL");
        model.Entity<SharingProfile>().Property(x => x.PublicHandle).HasMaxLength(30);
        model.Entity<SharingProfile>().HasIndex(x => x.PublicHandle).IsUnique().HasFilter("[PublicHandle] IS NOT NULL");
        model.Entity<Friendship>().HasOne<Member>().WithMany().HasForeignKey(x => x.FirstMemberId).OnDelete(DeleteBehavior.Restrict);
        model.Entity<Friendship>().HasOne<Member>().WithMany().HasForeignKey(x => x.SecondMemberId).OnDelete(DeleteBehavior.Restrict);
        model.Entity<Friendship>().HasIndex(x => new { x.FirstMemberId, x.SecondMemberId }).IsUnique();
        model.Entity<PasswordAccount>().HasKey(x => x.MemberId);
        model.Entity<PasswordAccount>().HasOne<Member>().WithMany().HasForeignKey(x => x.MemberId);
        model.Entity<PasswordAccount>().Property(x => x.Email).HasMaxLength(254);
        model.Entity<PasswordAccount>().HasIndex(x => x.Email).IsUnique();
        model.Entity<PasswordAccount>().Property(x => x.PasswordHash).HasMaxLength(512);
        model.Entity<EmailTicket>().HasKey(x => x.Hash);
        model.Entity<EmailTicket>().Property(x => x.Hash).HasMaxLength(64);
        model.Entity<EmailTicket>().Property(x => x.Email).HasMaxLength(254);
        model.Entity<EmailTicket>().Property(x => x.Purpose).HasMaxLength(20);
        model.Entity<EmailTicket>().HasIndex(x => new { x.Email, x.Purpose, x.CreatedAt });
        model.Entity<EmailTicket>().HasIndex(x => x.ExpiresAt);
        model.Entity<EmailTicket>().HasOne<Member>().WithMany().HasForeignKey(x => x.MemberId);
        model.Entity<ExternalIdentity>().HasKey(x => new { x.Provider, x.Subject });
        model.Entity<ExternalIdentity>().Property(x => x.Provider).HasMaxLength(40);
        model.Entity<ExternalIdentity>().Property(x => x.Subject).HasMaxLength(255);
        model.Entity<ExternalIdentity>().HasOne<Member>().WithMany().HasForeignKey(x => x.MemberId).OnDelete(DeleteBehavior.Restrict);
        model.Entity<SeriesEntry>().Property(row => row.Id).ValueGeneratedNever();
        model.Entity<SeriesEntry>().Property(row => row.Name).HasMaxLength(150);
        model.Entity<SeriesEntry>().Property(row => row.NameKey).HasMaxLength(300);
        model.Entity<SeriesEntry>().HasIndex(row => row.NameKey).IsUnique();
        model.Entity<SeriesEntry>().Property(row => row.Code).HasMaxLength(24);
        model.Entity<SeriesEntry>().HasIndex(row => row.Code).IsUnique();
        model.Entity<SeriesEntry>().Property(row => row.Version).IsConcurrencyToken();
        model.Entity<ArcEntry>().Property(row => row.Id).HasMaxLength(100);
        model.Entity<ArcEntry>().Property(row => row.Name).HasMaxLength(150);
        model.Entity<ArcEntry>().Property(row => row.NameKey).HasMaxLength(300);
        model.Entity<ArcEntry>().HasIndex(row => row.NameKey).IsUnique();
        model.Entity<ArcEntry>().Property(row => row.Version).IsConcurrencyToken();
        model.Entity<ArcSeries>().HasKey(row => new { row.ArcId, row.SeriesId });
        model.Entity<ArcSeries>().HasOne<ArcEntry>().WithMany(arc => arc.Memberships).HasForeignKey(row => row.ArcId);
        model.Entity<ArcSeries>().HasOne<SeriesEntry>().WithMany().HasForeignKey(row => row.SeriesId).OnDelete(DeleteBehavior.Restrict);
        model.Entity<CatalogAuthor>().Property(a => a.Name).HasMaxLength(200);
        model.Entity<CatalogAuthor>().Property(a => a.NameKey).HasMaxLength(320)
            .UseCollation(Database.IsSqlite() ? "BINARY" : "Latin1_General_100_BIN2");
        model.Entity<CatalogAuthor>().Property(a => a.SearchKey).HasMaxLength(512);
        model.Entity<CatalogAuthor>().HasIndex(a => a.SearchKey);
        model.Entity<CatalogAuthor>().HasIndex(a => a.NameKey).IsUnique();
        model.Entity<EditionAuthor>().HasKey(a => new { a.EditionId, a.AuthorId });
        model.Entity<EditionAuthor>().HasIndex(a => a.AuthorId);
        model.Entity<EditionAuthor>().HasOne<Definition>().WithMany().HasForeignKey(a => a.EditionId);
        model.Entity<EditionAuthor>().HasOne<CatalogAuthor>().WithMany().HasForeignKey(a => a.AuthorId).OnDelete(DeleteBehavior.Restrict);
        model.Entity<Work>().Property(x => x.Title).HasMaxLength(500);
        model.Entity<Definition>().HasOne<Work>().WithMany().HasForeignKey(x => x.WorkId).OnDelete(DeleteBehavior.Restrict);
        model.Entity<Definition>().Property(x => x.Isbn13).HasMaxLength(13);
        model.Entity<Definition>().HasIndex(x => x.Isbn13).IsUnique().HasFilter("[Isbn13] IS NOT NULL");
        model.Entity<Definition>().Property(x => x.Title).HasMaxLength(500);
        model.Entity<Definition>().Property(x => x.Version).IsConcurrencyToken();
        model.Entity<Proposal>().HasOne<Definition>().WithMany().HasForeignKey(x => x.EditionId).OnDelete(DeleteBehavior.Restrict);
        model.Entity<Proposal>().HasOne<Member>().WithMany().HasForeignKey(x => x.SubmitterId).OnDelete(DeleteBehavior.Restrict);
        model.Entity<Proposal>().HasOne<BootstrapImport>().WithMany().HasForeignKey(x => x.BootstrapImportId).OnDelete(DeleteBehavior.Restrict);
        model.Entity<Proposal>().Property(x => x.State).IsConcurrencyToken();
        model.Entity<EditionWorkLink>().HasKey(x => x.ProposalId);
        model.Entity<EditionWorkLink>().HasOne<Proposal>().WithOne(x => x.WorkLink).HasForeignKey<EditionWorkLink>(x => x.ProposalId);
        model.Entity<EditionWorkLink>().HasOne<Definition>().WithMany().HasForeignKey(x => x.TargetEditionId).OnDelete(DeleteBehavior.Restrict);
        model.Entity<WorkCoverChoice>().HasKey(x => x.ProposalId);
        model.Entity<WorkCoverChoice>().HasOne<Proposal>().WithOne(x => x.WorkCover).HasForeignKey<WorkCoverChoice>(x => x.ProposalId);
        model.Entity<WorkCoverChoice>().HasOne<Definition>().WithMany().HasForeignKey(x => x.CoverEditionId).OnDelete(DeleteBehavior.Restrict);
        model.Entity<WorkCoverChoice>().Property(x => x.PreviousAssetId).HasMaxLength(64);
        model.Entity<WorkCoverChoice>().Property(x => x.AssetId).HasMaxLength(64);
        model.Entity<WorkCoverPreference>().HasKey(x => x.WorkId);
        model.Entity<WorkCoverPreference>().HasOne<Work>().WithOne().HasForeignKey<WorkCoverPreference>(x => x.WorkId);
        model.Entity<WorkCoverPreference>().HasOne<Definition>().WithMany().HasForeignKey(x => x.EditionId).OnDelete(DeleteBehavior.Restrict);
        model.Entity<WorkCoverPreference>().Property(x => x.Version).IsConcurrencyToken();
        model.Entity<Review>().HasKey(x => new { x.ProposalId, x.MemberId });
        model.Entity<Review>().HasOne<Proposal>().WithMany().HasForeignKey(x => x.ProposalId).OnDelete(DeleteBehavior.Restrict);
        model.Entity<Review>().HasOne<Member>().WithMany().HasForeignKey(x => x.MemberId).OnDelete(DeleteBehavior.Restrict);
        model.Entity<Review>().Property(x => x.Comment).HasMaxLength(2000);
        model.Entity<PersonalCopy>().HasKey(x => new { x.MemberId, x.Id });
        model.Entity<PersonalCopy>().HasOne<Member>().WithMany().HasForeignKey(x => x.MemberId).OnDelete(DeleteBehavior.Restrict);
        model.Entity<PersonalCopy>().HasOne<Definition>().WithMany().HasForeignKey(x => x.EditionId).OnDelete(DeleteBehavior.Restrict);
        model.Entity<PersonalCopy>().Property(x => x.Revision).IsConcurrencyToken();
        model.Entity<AuditEvent>().Property(x => x.Action).HasMaxLength(80);
        model.Entity<AuditEvent>().Property(x => x.Reason).HasMaxLength(4000);
        model.Entity<BootstrapImport>().Property(x => x.ClosedAt).IsConcurrencyToken();
        model.Entity<CoverAsset>().Property(x => x.Id).HasMaxLength(64);
        model.Entity<CoverUpload>().HasKey(x => new { x.MemberId, x.AssetId });
        model.Entity<CoverUpload>().HasOne<Member>().WithMany().HasForeignKey(x => x.MemberId).OnDelete(DeleteBehavior.Restrict);
        model.Entity<CoverUpload>().HasOne<CoverAsset>().WithMany().HasForeignKey(x => x.AssetId).OnDelete(DeleteBehavior.Restrict);
        model.Entity<Definition>().HasOne<CoverAsset>().WithMany().HasForeignKey(x => x.CoverAssetId).OnDelete(DeleteBehavior.Restrict);
        model.Entity<Proposal>().HasOne<CoverAsset>().WithMany().HasForeignKey(x => x.CoverAssetId).OnDelete(DeleteBehavior.Restrict);
        model.Entity<CatalogReport>().HasOne<Member>().WithMany().HasForeignKey(x => x.ReporterId).OnDelete(DeleteBehavior.Restrict);
        model.Entity<CatalogReport>().Property(x => x.Reason).HasMaxLength(2000);
        model.Entity<CatalogReport>().Property(x => x.Resolution).HasMaxLength(2000);
        model.Entity<CatalogReport>().Property(x => x.ClosedAt).IsConcurrencyToken();
        model.Entity<ImportReceipt>().HasKey(x => new { x.MemberId, x.SourceId });
        model.Entity<ImportReceipt>().HasOne<Member>().WithMany().HasForeignKey(x => x.MemberId).OnDelete(DeleteBehavior.Restrict);
        model.Entity<ImportReceipt>().HasOne<Definition>().WithMany().HasForeignKey(x => x.EditionId).OnDelete(DeleteBehavior.Restrict);
        model.Entity<SpreadsheetCandidate>().Property(x => x.Fingerprint).HasMaxLength(64);
        model.Entity<SpreadsheetCandidate>().HasIndex(x => x.Fingerprint).IsUnique();
        model.Entity<SpreadsheetCandidate>().Property(x => x.Isbn).HasMaxLength(13);
        model.Entity<SpreadsheetCandidate>().HasIndex(x => x.Isbn);
        model.Entity<SpreadsheetCandidate>().Property(x => x.Title).HasMaxLength(500);
        model.Entity<SpreadsheetCandidate>().Property(x => x.Authors).HasMaxLength(1000);
        model.Entity<SpreadsheetCandidate>().HasOne<Definition>().WithMany().HasForeignKey(x => x.EditionId).OnDelete(DeleteBehavior.Restrict);
        model.Entity<SpreadsheetCopy>().HasKey(x => new { x.MemberId, x.SourceId });
        model.Entity<SpreadsheetCopy>().Property(x => x.RejectionReason).HasMaxLength(2000);
        model.Entity<SpreadsheetCopy>().HasOne<Member>().WithMany().HasForeignKey(x => x.MemberId).OnDelete(DeleteBehavior.Restrict);
        model.Entity<SpreadsheetCopy>().HasOne<SpreadsheetCandidate>().WithMany().HasForeignKey(x => x.CandidateId).OnDelete(DeleteBehavior.Restrict);
        model.Entity<SpreadsheetCopy>().HasIndex(x => new { x.CandidateId, x.Delivered });
    }
}

public sealed class Member
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string DisplayName { get; set; } = "Library member";
    public bool IsAdmin { get; set; }
    public bool IsOwner { get; set; }
    public bool Suspended { get; set; }
    public bool IsHistoricalContributor { get; set; }
    public int SecurityVersion { get; set; }
    public long CreatedAt { get; set; } = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
}
public sealed class ExternalIdentity
{
    public string Provider { get; set; } = "";
    public string Subject { get; set; } = "";
    public Guid MemberId { get; set; }
}
public sealed class CatalogAuthor
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public string NameKey { get; set; } = "";
    public string SearchKey { get; set; } = "";
}

public sealed class EditionAuthor
{
    public Guid EditionId { get; set; }
    public int Position { get; set; }
    public Guid AuthorId { get; set; }
}

public sealed class Work
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Title { get; set; } = "";
}
public sealed class Definition
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid WorkId { get; set; }
    public string? Isbn13 { get; set; }
    public string Title { get; set; } = "";
    public long Version { get; set; }
    public string? ApprovedMetadata { get; set; }
    public bool Withdrawn { get; set; }
    public string? CoverAssetId { get; set; }
}
public sealed class Proposal
{
    [System.Text.Json.Serialization.JsonIgnore]
    public EditionWorkLink? WorkLink { get; set; }
    [System.Text.Json.Serialization.JsonIgnore]
    public WorkCoverChoice? WorkCover { get; set; }
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid EditionId { get; set; }
    public Guid SubmitterId { get; set; }
    public long BaseVersion { get; set; }
    [System.Text.Json.Serialization.JsonIgnore]
    public string? BaseMetadata { get; set; }
    public string Metadata { get; set; } = "";
    public ReviewState State { get; set; }
    public long SubmittedAt { get; set; } = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    public Guid? BootstrapImportId { get; set; }
    public string? CoverAssetId { get; set; }
}
public sealed class EditionWorkLink
{
    public Guid ProposalId { get; set; }
    public Guid SourceWorkId { get; set; }
    public Guid TargetEditionId { get; set; }
    public Guid TargetWorkId { get; set; }
    public long TargetVersion { get; set; }
    public string TargetMetadata { get; set; } = "";
}
public sealed class WorkCoverPreference
{
    public Guid WorkId { get; set; }
    public Guid? EditionId { get; set; }
    public long Version { get; set; }
}
public sealed class WorkCoverChoice
{
    public Guid ProposalId { get; set; }
    public Guid WorkId { get; set; }
    public long PreferenceVersion { get; set; }
    public string? PreviousAssetId { get; set; }
    public Guid CoverEditionId { get; set; }
    public Guid CoverWorkId { get; set; }
    public long CoverVersion { get; set; }
    public string CoverMetadata { get; set; } = "";
    public string AssetId { get; set; } = "";
}
public sealed class Review
{
    public Guid ProposalId { get; set; }
    public Guid MemberId { get; set; }
    public bool Approve { get; set; }
    public string Comment { get; set; } = "";
    public long ReviewedAt { get; set; }
}
public sealed class PersonalCopy
{
    public Guid MemberId { get; set; }
    public Guid Id { get; set; }
    public Guid EditionId { get; set; }
    public long Revision { get; set; }
    public string Data { get; set; } = "";
}
public sealed class BootstrapImport
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid StartedBy { get; set; }
    public long StartedAt { get; set; } = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    public long? ClosedAt { get; set; }
}
public sealed class AuditEvent
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ActorId { get; set; }
    public Guid SubjectId { get; set; }
    public string Action { get; set; } = "";
    public string Reason { get; set; } = "";
    public long CreatedAt { get; set; } = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
}

public sealed class CoverAsset
{
    public string Id { get; set; } = "";
    public int Width { get; set; }
    public int Height { get; set; }
    public int Bytes { get; set; }
}
public sealed class CoverUpload
{
    public Guid MemberId { get; set; }
    public string AssetId { get; set; } = "";
}

public sealed class CatalogReport
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ReporterId { get; set; }
    public Guid SubjectId { get; set; }
    public bool IsProposal { get; set; }
    public string Reason { get; set; } = "";
    public long CreatedAt { get; set; } = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    public long? ClosedAt { get; set; }
    public string Resolution { get; set; } = "";
}

public sealed class ImportReceipt
{
    public Guid MemberId { get; set; }
    public Guid SourceId { get; set; }
    public Guid EditionId { get; set; }
    public Guid CopyId { get; set; }
    public long ImportedAt { get; set; } = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
}
