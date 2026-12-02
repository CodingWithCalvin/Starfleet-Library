using System.IO.Compression;

namespace StarfleetLibrary.Core;

public sealed record CatalogTransferData(IReadOnlyList<Book> Books, IReadOnlyDictionary<Guid, byte[]> Covers);
public sealed record CatalogTransferResult(int Books, int Covers, int MissingCovers);

/// <summary>A portable catalog.json plus cover images. Connection settings and sync credentials are not included.</summary>
public static class CatalogTransfer
{
    public const int MaximumArchiveBytes = 100 * 1024 * 1024;
    public const int MaximumExpandedBytes = 150 * 1024 * 1024;
    public const int MaximumCoverBytes = 5 * 1024 * 1024;
    public const int MaximumBooks = 5000;

    /// <summary>Split large libraries into independently importable ZIP files without resizing original artwork.</summary>
    public static async Task<IReadOnlyList<CatalogTransferResult>> WritePartsAsync(Func<int, Task<Stream>> openPart, IEnumerable<Book> source,
        Func<Book, CancellationToken, Task<string?>> coverPath, CancellationToken ct = default)
    {
        var books = source.Select(b => b with { }).ToArray();
        if (books.Length > MaximumBooks) throw new InvalidDataException("Export at most 5,000 copies per transfer.");
        var catalogBytes = CatalogBackup.Encode(books).Length;
        var paths = new Dictionary<Guid, string?>(); var results = new List<CatalogTransferResult>();
        var part = new List<Book>(); long bytes = catalogBytes;
        foreach (var book in books)
        {
            ct.ThrowIfCancellationRequested();
            string? path;
            try { path = await coverPath(book, ct); }
            catch (Exception error) when (error is IOException or HttpRequestException or TimeoutException) { path = null; }
            var length = path is not null && File.Exists(path) ? new FileInfo(path).Length : 0;
            if (length > MaximumCoverBytes) { path = null; length = 0; }
            if (part.Count > 0 && bytes + length > MaximumArchiveBytes - CatalogBackup.MaximumBytes) await Flush();
            part.Add(book); paths[book.Id] = path; bytes += length;
        }
        if (part.Count > 0 || results.Count == 0) await Flush();
        return results;
        async Task Flush()
        {
            await using var output = await openPart(results.Count);
            results.Add(await WriteAsync(output, part, (book, _) => Task.FromResult(paths.GetValueOrDefault(book.Id)), ct));
            part.Clear(); paths.Clear(); bytes = catalogBytes;
        }
    }

    public static async Task<CatalogTransferResult> WriteAsync(Stream destination, IEnumerable<Book> source,
        Func<Book, CancellationToken, Task<string?>> coverPath, CancellationToken ct = default)
    {
        var books = source.Select(b => b with { }).ToArray();
        if (books.Length > MaximumBooks) throw new InvalidDataException("Export at most 5,000 copies per transfer.");
        var catalog = CatalogBackup.Encode(books); var total = catalog.Length; var covers = 0;
        using var zip = new ZipArchive(destination, ZipArchiveMode.Create, leaveOpen: true);
        await using (var output = zip.CreateEntry("catalog.json", CompressionLevel.Optimal).Open()) await output.WriteAsync(catalog, ct);
        foreach (var book in books)
        {
            ct.ThrowIfCancellationRequested();
            string? path;
            try { path = await coverPath(book, ct); }
            catch (Exception error) when (error is IOException or HttpRequestException or TimeoutException) { continue; }
            if (path is null || !File.Exists(path)) continue;
            var info = new FileInfo(path);
            if (info.Length == 0 || info.Length > MaximumCoverBytes) continue;
            total += checked((int)info.Length);
            if (total > MaximumArchiveBytes - CatalogBackup.MaximumBytes) throw new InvalidDataException("This transfer is too large. Export a smaller selection.");
            await using var input = File.OpenRead(path);
            await using var target = zip.CreateEntry($"covers/{book.Id:N}.jpg", CompressionLevel.NoCompression).Open();
            await input.CopyToAsync(target, ct); covers++;
        }
        return new(books.Length, covers, books.Length - covers);
    }

    public static async Task<CatalogTransferData> ReadAsync(Stream input, CancellationToken ct = default)
    {
        var bytes = await ReadBoundedAsync(input, MaximumArchiveBytes, ct);
        if (bytes.Length < 4 || bytes[0] != 'P' || bytes[1] != 'K') return new(CatalogBackup.Decode(bytes), new Dictionary<Guid, byte[]>());
        using var memory = new MemoryStream(bytes, writable: false);
        using var zip = new ZipArchive(memory, ZipArchiveMode.Read);
        if (zip.Entries.Count > MaximumBooks + 1 || zip.Entries.Select(e => e.FullName).Distinct(StringComparer.OrdinalIgnoreCase).Count() != zip.Entries.Count)
            throw new InvalidDataException("The transfer contains too many or duplicate files.");
        var catalog = zip.GetEntry("catalog.json") ?? throw new InvalidDataException("The ZIP must contain catalog.json from Starfleet Library.");
        if (catalog.Length > CatalogBackup.MaximumBytes) throw new InvalidDataException("The catalog exceeds the 10 MB limit.");
        IReadOnlyList<Book> books;
        await using (var stream = catalog.Open()) books = CatalogBackup.Decode(await ReadBoundedAsync(stream, CatalogBackup.MaximumBytes, ct));
        if (books.Count > MaximumBooks) throw new InvalidDataException("Import at most 5,000 copies per transfer.");
        var ids = books.Select(b => b.Id).ToHashSet(); var images = new Dictionary<Guid, byte[]>(); long total = catalog.Length;
        foreach (var entry in zip.Entries.Where(e => e != catalog))
        {
            var name = entry.FullName;
            if (!name.StartsWith("covers/", StringComparison.Ordinal) || !name.EndsWith(".jpg", StringComparison.Ordinal) ||
                !Guid.TryParseExact(name[7..^4], "N", out var id) || !ids.Contains(id) || images.ContainsKey(id))
                throw new InvalidDataException("The transfer has an unexpected file. Choose a Starfleet Library export.");
            total += entry.Length;
            if (entry.Length > MaximumCoverBytes || total > MaximumExpandedBytes) throw new InvalidDataException("The uncompressed transfer exceeds its size limit.");
            await using var stream = entry.Open(); images[id] = await ReadBoundedAsync(stream, MaximumCoverBytes, ct);
        }
        return new(books, images);
    }

    public static async Task<byte[]> ReadBoundedAsync(Stream input, int maximum, CancellationToken ct)
    {
        using var memory = new MemoryStream(); var buffer = new byte[65536]; int count;
        while ((count = await input.ReadAsync(buffer, ct)) > 0)
        {
            if (memory.Length + count > maximum) throw new InvalidDataException("The selected file exceeds the transfer size limit.");
            memory.Write(buffer, 0, count);
        }
        return memory.ToArray();
    }
}
