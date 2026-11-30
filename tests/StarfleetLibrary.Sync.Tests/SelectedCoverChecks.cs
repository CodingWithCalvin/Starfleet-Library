using System.Net;
using System.Security.Cryptography;
using StarfleetLibrary.Core;
using StarfleetLibrary.Sync;

static class SelectedCoverChecks
{
    public static async Task Run()
    {
        var directory = Path.Combine(Path.GetTempPath(), "starfleet-selected-covers-" + Guid.NewGuid());
        var bytes = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jRZkAAAAASUVORK5CYII=");
        var expectedHash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        var uploads = 0;
        using var publicHttp = new HttpClient(new Handler(request =>
        {
            if (request.Headers.Authorization is not null) throw new Exception("Sync credentials sent to artwork provider");
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) });
        }));
        using var syncHttp = new HttpClient(new Handler(async request =>
        {
            if (request.Method != HttpMethod.Put || request.RequestUri!.AbsolutePath != "/api/covers/" + expectedHash) throw new Exception("Unexpected upload");
            if (!(await request.Content!.ReadAsByteArrayAsync()).SequenceEqual(bytes)) throw new Exception("Cover bytes changed");
            uploads++; return new(HttpStatusCode.NoContent);
        })) { BaseAddress = new("https://sync.test/"), DefaultRequestHeaders = { Authorization = new("Bearer", "synthetic-test-token") } };
        try
        {
            var cache = new CoverImageCache(publicHttp, directory);
            var book = new Book { Title = "Imported book without ISBN", CoverUrl = "https://images.test/selected.png", Notes = "Keep these", Format = BookFormat.Ebook };
            var secondCopy = book with { Id = Guid.NewGuid() };
            var hashes = await SelectedCoverSync.UploadAsync(new(syncHttp), [book, secondCopy], [], cache);
            if (uploads != 1 || hashes.Count != 2 || hashes[book.Id] != expectedHash) throw new Exception("Shared selected artwork did not upload once");
            var baseline = new[] { new SyncEntry(book.Id, 1, book, expectedHash) };
            await SelectedCoverSync.UploadAsync(new(syncHttp), [book], baseline, cache);
            if (uploads != 1) throw new Exception("Unchanged artwork uploaded again");
            using var offline = new HttpClient(new Handler(_ => throw new HttpRequestException("Offline")));
            var offlineCache = new CoverImageCache(offline, directory);
            var retry = await SelectedCoverSync.UploadAsync(new(syncHttp), [book], baseline, offlineCache);
            if (retry[book.Id] != expectedHash) throw new Exception("Cached cover lost while provider offline");
            var missing = await SelectedCoverSync.UploadAsync(new(syncHttp), [book with { CoverUrl = "https://images.test/missing" }], baseline, offlineCache);
            if (missing.Count != 0) throw new Exception("Missing image replaced an existing synced cover");
            Console.WriteLine("PASS selected cover uploads, deduplication, offline cache and separate provider credentials");
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }
    private sealed class Handler(Func<HttpRequestMessage, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => send(request);
    }
}
