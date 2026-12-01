using System.Data;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using StarfleetLibrary.Core;
using StarfleetLibrary.Server.Data;

namespace StarfleetLibrary.Server;

public sealed record ImportRow(Book Source, string Status, Guid? EditionId, string Message, CatalogEdition[] Candidates, string? CoverAssetId, Guid? ProposalId = null);
public sealed record ImportPreview(Guid Id, ImportRow[] Rows, int Owned, int Wishlist, int Ready, int Imported, int NeedsReview, int Covers);

public sealed class ImportService(LibraryDatabase db, CatalogService catalog, CoverStorage covers)
{
    public async Task<CollectionImport> UploadAsync(Guid member, Stream input, CancellationToken ct)
    {
        await catalog.MemberAsync(member, ct);
        CatalogTransferData transfer;
        try { transfer = await CatalogTransfer.ReadAsync(input, ct); }
        catch (InvalidDataException error) { throw new CatalogException(error.Message); }
        if (transfer.Books.Count > CatalogTransfer.MaximumBooks) throw new CatalogException("Import at most 5,000 copies at once.");
        var bytes = CatalogBackup.Encode(transfer.Books);
        using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256); digest.AppendData(bytes);
        foreach (var image in transfer.Covers.OrderBy(x => x.Key)) { digest.AppendData(image.Key.ToByteArray()); digest.AppendData(SHA256.HashData(image.Value)); }
        var fingerprint = Convert.ToHexString(digest.GetHashAndReset()).ToLowerInvariant();
        var existing = await db.Imports.SingleOrDefaultAsync(x => x.MemberId == member && x.Fingerprint == fingerprint, ct);
        if (existing is not null) return existing;
        if (await db.Imports.CountAsync(x => x.MemberId == member, ct) >= 10) throw new CatalogException("You already have ten saved import previews. Finish or discard an older preview first.");
        var images = new Dictionary<Guid, string>();
        foreach (var (id, content) in transfer.Covers)
        {
            using var stream = new MemoryStream(content, writable: false);
            var asset = await covers.SaveAsync(stream, member, db, ct); images[id] = asset.Id;
        }
        var batch = new CollectionImport { MemberId = member, Fingerprint = fingerprint, CatalogJson = Encoding.UTF8.GetString(bytes), CoversJson = JsonSerializer.Serialize(images, CatalogService.Json) };
        db.Imports.Add(batch); await db.SaveChangesAsync(ct); return batch;
    }

    public async Task<ImportPreview> PreviewAsync(Guid member, Guid id, CancellationToken ct)
    {
        var batch = await BatchAsync(member, id, ct); var books = Books(batch);
        var selections = await db.ImportSelections.AsNoTracking().Where(x => x.ImportId == id).ToDictionaryAsync(x => x.SourceId, x => x.EditionId, ct);
        var isbnKeys = books.Select(b => IsbnUtility.Canonical(b.Isbn)).OfType<string>().Distinct().ToArray();
        var titles = books.Select(b => b.Title).Distinct().ToArray();
        var definitionIds = selections.Values.Concat(books.Select(b => b.DefinitionId).OfType<Guid>()).Distinct().ToArray();
        var definitions = await db.Definitions.AsNoTracking().Where(x => definitionIds.Contains(x.Id) || titles.Contains(x.Title) || x.Isbn13 != null && isbnKeys.Contains(x.Isbn13)).ToArrayAsync(ct);
        var pendingIds = definitions.Where(x => x.Version == 0).Select(x => x.Id).ToArray();
        var pending = await db.Proposals.AsNoTracking().Where(x => pendingIds.Contains(x.EditionId) && x.State == ReviewState.Pending).OrderByDescending(x => x.SubmittedAt).ToArrayAsync(ct);
        var sourceIds = books.Select(b => b.Id).ToArray();
        var imported = await db.ImportReceipts.AsNoTracking().Where(x => x.MemberId == member && sourceIds.Contains(x.SourceId)).ToDictionaryAsync(x => x.SourceId, ct);
        var images = JsonSerializer.Deserialize<Dictionary<Guid, string>>(batch.CoversJson, CatalogService.Json)!;
        var result = new List<ImportRow>();
        foreach (var book in books)
        {
            if (imported.TryGetValue(book.Id, out var receipt)) { result.Add(new(book, "imported", receipt.EditionId, "Already imported; your current copy will remain unchanged.", [], images.GetValueOrDefault(book.Id))); continue; }
            var isbn = IsbnUtility.Canonical(book.Isbn);
            var selected = selections.TryGetValue(book.Id, out var chosen) ? definitions.SingleOrDefault(x => x.Id == chosen) : null;
            var exact = selected ?? (isbn is null ? null : definitions.SingleOrDefault(x => x.Isbn13 == isbn));
            var candidates = definitions.Where(x => x.Version > 0 && !x.Withdrawn).Select(CatalogEndpoints.Edition)
                .Where(e => e.Metadata.Format == book.Format && e.Metadata.Kind == book.Kind &&
                    (e.Metadata.Isbn == isbn && isbn != null || CoverGroups.TitleKey(e.Metadata.Title) == CoverGroups.TitleKey(book.Title))).ToArray();
            var status = "review"; var message = "Choose an approved edition, or submit a new definition for review."; Guid? editionId = null;
            if (exact is not null)
            {
                var metadata = exact.ApprovedMetadata is { } approved ? JsonSerializer.Deserialize<EditionMetadata>(approved, CatalogService.Json) :
                    pending.FirstOrDefault(p => p.EditionId == exact.Id) is { } proposal ? JsonSerializer.Deserialize<EditionMetadata>(proposal.Metadata, CatalogService.Json) : null;
                if (metadata is null) message = "The existing definition has no active revision. It needs a new community submission.";
                else if (metadata.Format != book.Format || metadata.Kind != book.Kind)
                    message = $"This ISBN belongs to {metadata.Format.DisplayName()} / {metadata.Kind.DisplayName()}, but your copy is {book.Format.DisplayName()} / {book.Kind.DisplayName()}. Choose the correct edition; the import will not change its format.";
                else if (exact.Withdrawn) message = "This definition is withdrawn. Choose another approved edition or contact an administrator.";
                else { editionId = exact.Id; status = exact.Version > 0 ? "ready" : "pending"; message = exact.Version > 0 ? "Matched to an approved edition." : "Definition is awaiting approval. This copy cannot be imported yet."; }
            }
            result.Add(new(book, status, editionId, message, candidates, images.GetValueOrDefault(book.Id), pending.FirstOrDefault(p => p.EditionId == editionId)?.Id));
        }
        return new(id, result.ToArray(), books.Count(b => b.Ownership == OwnershipStatus.Owned), books.Count(b => b.Ownership == OwnershipStatus.Wishlist),
            result.Count(r => r.Status == "ready"), result.Count(r => r.Status == "imported"), result.Count(r => r.Status is "review" or "pending"), images.Count);
    }

    public async Task SelectAsync(Guid member, Guid batchId, Guid sourceId, Guid editionId, CancellationToken ct)
    {
        var batch = await BatchAsync(member, batchId, ct); var source = Books(batch).SingleOrDefault(b => b.Id == sourceId) ?? throw new CatalogException("Source copy not found.", 404);
        var definition = await db.Definitions.SingleOrDefaultAsync(x => x.Id == editionId && !x.Withdrawn, ct) ?? throw new CatalogException("Definition not found.", 404);
        var json = definition.ApprovedMetadata ?? await db.Proposals.Where(x => x.EditionId == editionId && x.State == ReviewState.Pending).OrderByDescending(x => x.SubmittedAt).Select(x => x.Metadata).FirstOrDefaultAsync(ct);
        var metadata = json is null ? null : JsonSerializer.Deserialize<EditionMetadata>(json, CatalogService.Json);
        if (metadata is null || metadata.Format != source.Format || metadata.Kind != source.Kind) throw new CatalogException("Choose the same format and publication kind as the original copy. An ebook cannot become a print edition during import.");
        var selection = await db.ImportSelections.FindAsync([batchId, sourceId], ct);
        if (selection is null) { selection = new() { ImportId = batchId, SourceId = sourceId }; db.ImportSelections.Add(selection); }
        selection.EditionId = editionId; await db.SaveChangesAsync(ct);
    }

    public async Task<Proposal> SubmitAsync(Guid member, Guid batchId, Guid sourceId, CatalogEndpoints.Submission request, CancellationToken ct)
    {
        var batch = await BatchAsync(member, batchId, ct); var source = Books(batch).SingleOrDefault(b => b.Id == sourceId) ?? throw new CatalogException("Source copy not found.", 404);
        if (request.Metadata is null || request.Metadata.Format != source.Format || request.Metadata.Kind != source.Kind)
            throw new CatalogException("Keep the original copy's format and publication kind when submitting its definition.");
        var proposal = await catalog.SubmitAsync(member, request.Metadata, request.EditionId, request.BaseVersion, request.WorkId, request.Supersedes, ct);
        await SelectAsync(member, batchId, sourceId, proposal.EditionId, ct); return proposal;
    }

    public async Task<int> CommitAsync(Guid member, Guid id, Guid[] sourceIds, CancellationToken ct)
    {
        if (sourceIds is null || sourceIds.Length == 0 || sourceIds.Length > CatalogTransfer.MaximumBooks || sourceIds.Distinct().Count() != sourceIds.Length)
            throw new CatalogException("Select the ready copies you want to import.");
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var preview = await PreviewAsync(member, id, ct); var count = 0;
        foreach (var sourceId in sourceIds)
        {
            var row = preview.Rows.SingleOrDefault(r => r.Source.Id == sourceId) ?? throw new CatalogException("A selected copy is not in this import.");
            if (row.Status == "imported") continue;
            if (row.Status != "ready" || row.EditionId is null) throw new CatalogException("Every selected copy must reference an approved, available edition. Refresh the preview.", 409);
            if (await db.Copies.AnyAsync(x => x.MemberId == member && x.Id == sourceId, ct)) throw new CatalogException("A selected copy identifier is already in your account. Nothing was replaced.", 409);
            var b = row.Source;
            var copy = new CollectionCopy { Id = b.Id, EditionId = row.EditionId.Value, Revision = 1, Ownership = b.Ownership, ReadingStatus = b.ReadingStatus,
                CurrentPage = b.CurrentPage, Rating = b.Rating, Notes = b.Notes, AddedAt = b.AddedAt, FinishedAt = b.FinishedAt };
            if (copy.ValidationError is { } error) throw new CatalogException(error);
            db.Copies.Add(new() { MemberId = member, Id = copy.Id, EditionId = copy.EditionId, Revision = copy.Revision, Data = JsonSerializer.Serialize(copy, CatalogService.Json) });
            db.ImportReceipts.Add(new() { MemberId = member, SourceId = sourceId, CopyId = copy.Id, EditionId = copy.EditionId }); count++;
        }
        await db.SaveChangesAsync(ct); await transaction.CommitAsync(ct); return count;
    }

    public Task<CollectionImport> BatchAsync(Guid member, Guid id, CancellationToken ct) => FindBatch(member, id, ct);
    private async Task<CollectionImport> FindBatch(Guid member, Guid id, CancellationToken ct) =>
        await db.Imports.SingleOrDefaultAsync(x => x.Id == id && x.MemberId == member, ct) ?? throw new CatalogException("Import preview not found.", 404);
    public static IReadOnlyList<Book> Books(CollectionImport batch) => CatalogBackup.Decode(Encoding.UTF8.GetBytes(batch.CatalogJson));
}
