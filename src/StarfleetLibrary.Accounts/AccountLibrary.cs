using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using StarfleetLibrary.Core;

namespace StarfleetLibrary.Accounts;

/// <summary>Per-account offline copies and a durable queue. Shared metadata is never uploaded as a personal edit.</summary>
public sealed class AccountLibrary
{
    private readonly SemaphoreSlim gate = new(1, 1);
    private AccountCache state;
    public AccountSession Session { get; private set; }
    public string Root { get; }
    public string CoverDirectory => Path.Combine(Root, "covers");
    private string StatePath => Path.Combine(Root, "library.json");
    public DateTimeOffset? LastSync => state.LastSync;
    public int PendingCount => state.Pending.Length;
    public AccountConflict[] Conflicts => state.Conflicts.ToArray();
    public string? LoadError { get; private set; }
    public Guid[] Withdrawn => state.Snapshot.Withdrawn.ToArray();
    public CatalogEdition[] Editions => state.Snapshot.Editions.ToArray();
    public Book[] Books => state.Snapshot.Copies.Where(c => !c.Deleted).Select(c =>
        state.Snapshot.Editions.FirstOrDefault(e => e.Id == c.EditionId) is { } e ? BookProjection.Project(e, c, Session.Origin()) : null).OfType<Book>().ToArray();

    public AccountLibrary(string baseDirectory, AccountSession session)
    {
        Session = session; var origin = session.Origin().AbsoluteUri;
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(origin + "|" + session.Member.Id))).ToLowerInvariant();
        Root = Path.Combine(baseDirectory, "accounts", key);
        state = new(origin, session.Member.Id, new([], [], []), [], [], null);
        try
        {
            if (File.Exists(StatePath))
            {
                var loaded = JsonSerializer.Deserialize(File.ReadAllText(StatePath), AccountJson.Default.AccountCache) ?? throw new InvalidDataException("Empty account cache.");
                if (loaded.Server != origin || loaded.MemberId != session.Member.Id) throw new InvalidDataException("This saved cache belongs to a different account.");
                if (loaded.Snapshot is null || loaded.Snapshot.Copies is null || loaded.Snapshot.Editions is null || loaded.Snapshot.Withdrawn is null ||
                    loaded.Pending is null || loaded.Conflicts is null || loaded.Snapshot.Copies.Any(c => c is null || c.ValidationError != null) ||
                    loaded.Pending.Any(p => p?.Copy is null || p.Copy.ValidationError != null) || loaded.Snapshot.Editions.Any(e => e?.Metadata is null) ||
                    loaded.Snapshot.Copies.Select(c => c.Id).Distinct().Count() != loaded.Snapshot.Copies.Length ||
                    loaded.Snapshot.Editions.Select(e => e.Id).Distinct().Count() != loaded.Snapshot.Editions.Length ||
                    loaded.Snapshot.Copies.Any(c => !loaded.Snapshot.Editions.Any(e => e.Id == c.EditionId)))
                    throw new InvalidDataException("Invalid saved copies.");
                state = loaded;
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        { LoadError = "The account cache could not be opened. Its files have been preserved. " + error.Message; }
    }

    public async Task AddAsync(CatalogEdition edition, OwnershipStatus ownership, CancellationToken ct = default)
    {
        await gate.WaitAsync(ct);
        try
        {
            if (edition.Version <= 0 || state.Snapshot.Withdrawn.Contains(edition.Id)) throw new InvalidOperationException("Choose an approved, available edition.");
            var copy = new CollectionCopy { EditionId = edition.Id, Ownership = ownership };
            var next = state with { Snapshot = state.Snapshot with { Editions = state.Snapshot.Editions.Where(e => e.Id != edition.Id).Append(edition).ToArray() } };
            await QueueAsync(next, copy, ct);
        }
        finally { gate.Release(); }
    }

    public async Task SaveAsync(Book book, Book? expected = null, CancellationToken ct = default)
    {
        await gate.WaitAsync(ct);
        try
        {
            var current = state.Snapshot.Copies.SingleOrDefault(c => c.Id == book.Id && !c.Deleted) ?? throw new InvalidOperationException("Choose an approved edition from the shared catalog first.");
            var definition = state.Snapshot.Editions.Single(e => e.Id == current.EditionId);
            var previous = expected ?? BookProjection.Project(definition, current, Session.Origin());
            if (BookProjection.Copy(previous) != current) throw new InvalidOperationException("This copy changed. Reopen it before saving.");
            if (!BookProjection.SameMetadata(book, previous)) throw new InvalidOperationException("Book details and cover changes need community review. Use Propose correction.");
            var next = BookProjection.Copy(book) with { Revision = current.Revision };
            if (next.ValidationError is { } error) throw new InvalidDataException(error);
            await QueueAsync(state, next, ct);
        }
        finally { gate.Release(); }
    }

    public async Task DeleteAsync(Guid id, Book? expected = null, CancellationToken ct = default)
    {
        await gate.WaitAsync(ct);
        try
        {
            var current = state.Snapshot.Copies.SingleOrDefault(c => c.Id == id && !c.Deleted) ?? throw new InvalidOperationException("Copy not found.");
            if (expected is not null && BookProjection.Copy(expected) != current) throw new InvalidOperationException("This copy changed. Reopen it before removing it.");
            if (current.Revision == 0)
            {
                await PersistAsync(state with { Snapshot = state.Snapshot with { Copies = state.Snapshot.Copies.Where(c => c.Id != id).ToArray() },
                    Pending = state.Pending.Where(p => p.Copy.Id != id).ToArray(), Conflicts = state.Conflicts.Where(c => c.Local.Id != id).ToArray() }, ct);
            }
            else await QueueAsync(state, current with { Deleted = true }, ct);
        }
        finally { gate.Release(); }
    }

    public async Task SyncAsync(AccountApi api, CancellationToken ct = default)
    {
        await gate.WaitAsync(ct);
        try
        {
            RequireWritable();
            var profile = await api.ProfileAsync(ct);
            if (profile.Member?.Id != Session.Member.Id) throw new InvalidDataException("The session belongs to another account. Sign in again.");
            Session = Session with { Member = profile.Member };
            var remote = await api.CollectionAsync(ct);
            // Persist each acknowledgement so an interrupted sync can safely retry its remaining queue.
            foreach (var pending in state.Pending.ToArray())
            {
                var local = pending.Copy; var saved = remote.Copies.SingleOrDefault(c => c.Id == local.Id);
                if (saved is not null && Equivalent(saved, local)) { await AcknowledgeAsync(saved, ct); continue; }
                if ((saved?.Revision ?? 0) != local.Revision)
                { await ConflictAsync(local, saved, "This copy changed on another device. Choose which version to keep.", ct); continue; }
                try { var result = await api.SaveAsync(local, ct); await AcknowledgeAsync(result, ct); }
                catch (AccountRequestException error) when (error.Status == HttpStatusCode.Conflict || error.Status == HttpStatusCode.NotFound)
                {
                    remote = await api.CollectionAsync(ct);
                    await ConflictAsync(local, remote.Copies.SingleOrDefault(c => c.Id == local.Id), error.Message, ct);
                }
            }
            remote = await api.CollectionAsync(ct);
            var pendingIds = state.Pending.Select(p => p.Copy.Id).ToHashSet();
            var editions = state.Snapshot.Editions.Concat(remote.Editions).GroupBy(e => e.Id).Select(g => g.OrderByDescending(e => e.Version).First()).ToArray();
            await PersistAsync(state with { Snapshot = remote with { Editions = editions, Copies = remote.Copies.Where(c => !pendingIds.Contains(c.Id)).Concat(state.Pending.Select(p => p.Copy)).ToArray() }, LastSync = DateTimeOffset.UtcNow }, ct);
            Directory.CreateDirectory(CoverDirectory);
            foreach (var hash in remote.Editions.Select(e => e.Metadata.CoverAssetId).OfType<string>().Distinct())
            {
                var file = Path.Combine(CoverDirectory, hash + ".jpg"); if (File.Exists(file)) continue;
                try { var bytes = await api.CoverAsync(hash, ct); await File.WriteAllBytesAsync(file + ".tmp", bytes, ct); File.Move(file + ".tmp", file, true); }
                catch (AccountRequestException error) when (error.Status == HttpStatusCode.NotFound) { /* Withdrawn artwork is unavailable; copies remain. */ }
                catch (Exception error) when (error is IOException or HttpRequestException || error is OperationCanceledException && !ct.IsCancellationRequested) { /* Retry optional artwork next sync. */ }
            }
        }
        finally { gate.Release(); }
    }

    public async Task ResolveAsync(AccountConflict conflict, bool keepLocal, CancellationToken ct = default)
    {
        await gate.WaitAsync(ct);
        try
        {
            var current = state.Pending.SingleOrDefault(p => p.Copy.Id == conflict.Local.Id)?.Copy;
            if (current != conflict.Local || !state.Conflicts.Contains(conflict)) throw new InvalidOperationException("The conflict changed. Review it again.");
            var next = state with { Pending = state.Pending.Where(p => p.Copy.Id != current.Id).ToArray(), Conflicts = state.Conflicts.Where(c => c.Local.Id != current.Id).ToArray(),
                Snapshot = state.Snapshot with { Copies = state.Snapshot.Copies.Where(c => c.Id != current.Id).Concat(conflict.Remote is null ? [] : new[] { conflict.Remote }).ToArray() } };
            if (keepLocal) await QueueAsync(next, current with { Revision = conflict.Remote?.Revision ?? 0 }, ct);
            else await PersistAsync(next, ct);
        }
        finally { gate.Release(); }
    }

    public string? CoverFile(Book book)
    {
        var asset = state.Snapshot.Editions.SingleOrDefault(e => e.Id == book.DefinitionId)?.Metadata.CoverAssetId;
        if (asset is null) return null; var file = Path.Combine(CoverDirectory, asset + ".jpg");
        return File.Exists(file) ? file : null;
    }
    private static bool Equivalent(CollectionCopy first, CollectionCopy second) => first with { Revision = 0 } == second with { Revision = 0 };
    private Task QueueAsync(AccountCache baseline, CollectionCopy copy, CancellationToken ct) => PersistAsync(baseline with
    {
        Snapshot = baseline.Snapshot with { Copies = baseline.Snapshot.Copies.Where(c => c.Id != copy.Id).Append(copy).ToArray() },
        Pending = baseline.Pending.Where(p => p.Copy.Id != copy.Id).Append(new(copy)).ToArray(), Conflicts = baseline.Conflicts.Where(c => c.Local.Id != copy.Id).ToArray()
    }, ct);
    private Task AcknowledgeAsync(CollectionCopy copy, CancellationToken ct) => PersistAsync(state with
    {
        Snapshot = state.Snapshot with { Copies = state.Snapshot.Copies.Where(c => c.Id != copy.Id).Append(copy).ToArray() },
        Pending = state.Pending.Where(p => p.Copy.Id != copy.Id).ToArray(), Conflicts = state.Conflicts.Where(c => c.Local.Id != copy.Id).ToArray()
    }, ct);
    private Task ConflictAsync(CollectionCopy local, CollectionCopy? remote, string reason, CancellationToken ct) => PersistAsync(state with
        { Conflicts = state.Conflicts.Where(c => c.Local.Id != local.Id).Append(new(local, remote, reason)).ToArray() }, ct);
    private async Task PersistAsync(AccountCache next, CancellationToken ct)
    {
        RequireWritable(); Directory.CreateDirectory(Root);
        await File.WriteAllTextAsync(StatePath + ".tmp", JsonSerializer.Serialize(next, AccountJson.Default.AccountCache), ct);
        File.Move(StatePath + ".tmp", StatePath, true); state = next;
    }
    private void RequireWritable() { if (LoadError is not null) throw new InvalidOperationException(LoadError); }
}
