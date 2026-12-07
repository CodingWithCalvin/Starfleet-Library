using System.Data;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using StarfleetLibrary.Core;
using StarfleetLibrary.Server.Data;

namespace StarfleetLibrary.Admin;

public static class CatalogCreditMaintenance
{
    private sealed record PublisherCorrection(string Original, string Publisher, string Source);
    private sealed record Change(string Before, string After);
    public sealed record Summary(int Examined, int Editions, int Publishers, int Authors, int Held);

    // This UUID is the operator tool's audit actor, never a member or a proposal reviewer.
    public static readonly Guid MaintenanceActor = new("68e9efe2-75c7-4b88-bf4b-5d31997b62f7");
    public const string AuditAction = "definition.credits-standardized";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private static readonly Dictionary<string, PublisherCorrection> Verified = new()
    {
        ["9780671705619"] = new("Star Trek", "Pocket Books", "https://archive.org/details/contamination00vorn"),
        ["9780671864859"] = new("Star Trek", "Pocket Books", "https://archive.org/details/possession00dill"),
        ["9780671735555"] = new("Star Trek", "Pocket Books", "https://archive.org/details/childrenofhamlin00carm"),
        ["9780743499446"] = new("Simon & Schuster, Limited", "Pocket Books", "https://www.simonandschuster.com/books/A-Star-Trek-The-Next-Generation-Time-2-A-Time-to-Die/John-Vornholt/Star-Trek-The-Next-Generation/9780743499446"),
        ["9780671520977"] = new("Simon & Schuster", "Pocket Books", "https://obnb.uk/p11349227-make-it-so-leadership-lessons-from-star-trek-the-next-generation"),
        ["9781555600792"] = new("McGraw-Hill/Contemporary, FASA Corporation", "FASA Corporation", "https://www.cygnus-x1.net/links/lcars/FASA-TNG.php")
    };

    public static async Task<Summary> RunAsync(LibraryDatabase db, bool apply, TextWriter output, CancellationToken ct = default)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var heldVersions = await PendingVersionsAsync(db, ct);
        var disputed = (await db.Reports.AsNoTracking().Where(r => r.ClosedAt == null && !r.IsProposal)
            .Select(r => r.SubjectId).ToListAsync(ct)).ToHashSet();
        disputed.UnionWith(await (from r in db.Reports.AsNoTracking() join p in db.Proposals on r.SubjectId equals p.Id
            where r.ClosedAt == null && r.IsProposal select p.EditionId).ToListAsync(ct));
        var definitions = await db.Definitions.Where(d => d.Version > 0 && !d.Withdrawn && d.ApprovedMetadata != null)
            .OrderBy(d => d.Id).ToListAsync(ct);
        int editions = 0, publishers = 0, authors = 0, held = 0;
        foreach (var edition in definitions)
        {
            var changes = new Dictionary<string, Change>();
            string? issue = null, source = null;
            JsonObject? metadata = null;
            try
            {
                metadata = JsonNode.Parse(edition.ApprovedMetadata!) as JsonObject;
                if (metadata is null) throw new JsonException();
                var rawPublisher = metadata["publisher"]?.GetValue<string>();
                if (rawPublisher is null && edition.Isbn13 is not null && Verified.ContainsKey(edition.Isbn13))
                    issue = "The publisher differs from the verified original value.";
                if (rawPublisher is not null)
                {
                    var publisher = PublisherNames.Standardize(rawPublisher);
                    if (edition.Isbn13 is not null && Verified.TryGetValue(edition.Isbn13, out var verified))
                    {
                        if (IsbnUtility.Canonical(metadata["isbn"]?.GetValue<string>()) != edition.Isbn13)
                            issue = "The catalog and metadata ISBNs disagree.";
                        else if (rawPublisher == verified.Original) { publisher = verified.Publisher; source = verified.Source; }
                        else if (rawPublisher != verified.Publisher) issue = "The publisher differs from the verified original value.";
                    }
                    // Limit general corrections to the established aliases, including their spelling and case.
                    if (rawPublisher != publisher && (source is not null || PublisherNames.Aliases.Values.Contains(publisher)))
                        changes.Add("publisher", new(rawPublisher, publisher));
                }
                if (metadata["authors"]?.GetValue<string>() is { } rawAuthors && rawAuthors.Contains(';'))
                {
                    var names = CatalogAuthors.Standardize(rawAuthors);
                    if (names.Length > 1000) issue ??= "The standardized author list exceeds the catalog length limit.";
                    if (rawAuthors != names) changes.Add("authors", new(rawAuthors, names));
                }
            }
            catch (Exception error) when (error is JsonException or InvalidOperationException or ArgumentException)
            {
                issue = "The stored edition metadata could not be read safely.";
            }
            if (changes.Count == 0 && issue is null) continue;
            if (heldVersions.Contains((edition.Id, edition.Version))) issue ??= "A pending proposal depends on this edition version.";
            if (disputed.Contains(edition.Id)) issue ??= "An unresolved catalog report concerns this edition.";
            var audit = JsonSerializer.Serialize(new { actor = "Catalog maintenance", fromVersion = edition.Version,
                toVersion = edition.Version + 1, changes, publisherSource = source }, Json);
            if (audit.Length > 4000) issue ??= "The full change exceeds the audit record length limit.";
            output.WriteLine(JsonSerializer.Serialize(new { status = issue is not null ? "held" : apply ? "applying" : "preview",
                editionId = edition.Id, edition.Title, isbn = edition.Isbn13, edition.Version, changes, publisherSource = source, issue }, Json));
            if (issue is not null) { held++; continue; }
            editions++;
            if (changes.ContainsKey("publisher")) publishers++;
            if (changes.ContainsKey("authors")) authors++;
            if (!apply) continue;
            foreach (var (field, change) in changes) metadata![field] = change.After;
            edition.ApprovedMetadata = metadata!.ToJsonString(Json);
            edition.Version++;
            db.Audit.Add(new AuditEvent { ActorId = MaintenanceActor, SubjectId = edition.Id, Action = AuditAction, Reason = audit });
        }
        if (apply) await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return new(definitions.Count, editions, publishers, authors, held);
    }

    private static async Task<HashSet<(Guid, long)>> PendingVersionsAsync(LibraryDatabase db, CancellationToken ct)
    {
        var pending = await db.Proposals.AsNoTracking().Where(p => p.State == ReviewState.Pending &&
            db.Definitions.Any(d => d.Id == p.EditionId && !d.Withdrawn && d.Version == p.BaseVersion))
            .Select(p => new { p.EditionId, p.BaseVersion,
                TargetId = p.WorkLink == null ? (Guid?)null : p.WorkLink.TargetEditionId,
                TargetVersion = p.WorkLink == null ? 0 : p.WorkLink.TargetVersion,
                CoverId = p.WorkCover == null ? (Guid?)null : p.WorkCover.CoverEditionId,
                CoverVersion = p.WorkCover == null ? 0 : p.WorkCover.CoverVersion }).ToListAsync(ct);
        var result = new HashSet<(Guid, long)>();
        foreach (var p in pending)
        {
            result.Add((p.EditionId, p.BaseVersion));
            if (p.TargetId is { } target) result.Add((target, p.TargetVersion));
            if (p.CoverId is { } cover) result.Add((cover, p.CoverVersion));
        }
        return result;
    }
}
