using System.Security.Cryptography;
using StarfleetLibrary.Core;

namespace StarfleetLibrary.Sync;

public static class SelectedCoverSync
{
    // Use the public image client inside the cache, never the authenticated sync client,
    // to fetch third-party artwork. Upload bytes before referencing their hashes.
    public static async Task<Dictionary<Guid, string>> UploadAsync(SyncClient client, IReadOnlyList<Book> books,
        IReadOnlyList<SyncEntry> baseline, CoverImageCache cache)
    {
        var hashes = new Dictionary<Guid, string>();
        var uploaded = baseline.Where(entry => entry.Cover is not null).Select(entry => entry.Cover!).ToHashSet();
        foreach (var book in books.Where(book => BookCover.IsWebUrl(book.CoverUrl)))
        {
            var path = await cache.GetUrlAsync(book.CoverUrl!);
            if (path is null) continue;
            var bytes = await File.ReadAllBytesAsync(path);
            var hash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
            hashes[book.Id] = hash;
            if (uploaded.Add(hash)) await client.UploadCoverAsync(hash, bytes);
        }
        return hashes;
    }
}
