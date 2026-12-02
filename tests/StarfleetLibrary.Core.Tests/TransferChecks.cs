using System.Security.Cryptography;
using StarfleetLibrary.Core;

internal static class TransferChecks
{
    public static async Task LargeLibrary()
    {
        var file = Path.GetTempFileName(); var parts = new List<MemoryStream>();
        try
        {
            var artwork = new byte[CatalogTransfer.MaximumCoverBytes]; artwork[0] = 0xff; artwork[^1] = 0x7a;
            await File.WriteAllBytesAsync(file, artwork); var hash = SHA256.HashData(artwork);
            var books = Enumerable.Range(0, 21).Select(i => new Book { Title = "Transfer edition " + i, Notes = "Private notes " + i, Ownership = i % 2 == 0 ? OwnershipStatus.Owned : OwnershipStatus.Wishlist }).ToArray();
            var result = await CatalogTransfer.WritePartsAsync(_ => { var stream = new MemoryStream(); parts.Add(stream); return Task.FromResult<Stream>(stream); }, books, (_, _) => Task.FromResult<string?>(file));
            if (parts.Count < 2 || result.Sum(r => r.Books) != books.Length || result.Sum(r => r.Covers) != books.Length) throw new Exception("Large transfer was not split with every copy and cover.");
            var restored = new List<Book>();
            foreach (var part in parts)
            {
                var bytes = part.ToArray();
                if (bytes.Length > CatalogTransfer.MaximumArchiveBytes) throw new Exception("A transfer part exceeds the upload limit.");
                using var input = new MemoryStream(bytes);
                var read = await CatalogTransfer.ReadAsync(input); restored.AddRange(read.Books);
                if (read.Covers.Values.Any(image => !SHA256.HashData(image).SequenceEqual(hash))) throw new Exception("Artwork changed in the transfer.");
            }
            if (!CatalogBackup.Encode(restored).SequenceEqual(CatalogBackup.Encode(books))) throw new Exception("Transfer lost copies, shelf assignments or private fields.");
        }
        finally { foreach (var part in parts) part.Dispose(); File.Delete(file); }
    }
}
