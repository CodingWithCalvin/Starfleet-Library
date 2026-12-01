using StarfleetLibrary.Core;
using StarfleetLibrary.Sync;
using StarfleetLibrary.Uno.Services;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

if(args.FirstOrDefault()=="export")
{
    if(args.Length!=3)throw new ArgumentException("Pass the original library directory and a new destination ZIP filename.");
    var source=Path.GetFullPath(args[1]);
    var catalog=Path.Combine(source,"Data","catalog.json");
    var bytes=await File.ReadAllBytesAsync(catalog);
    var books=CatalogBackup.Decode(bytes);
    using var unusedHttp=new HttpClient();
    var cache=new CoverImageCache(unusedHttp,Path.Combine(source,"Cache","covers"));
    // Read existing artwork only; never alter the source catalog/cache or download images during export.
    string? LocalCover(Book book)
    {
        if(cache.CachedUrl(book.CoverUrl) is {} selected)return selected;
        foreach(var extension in new[]{".jpg",".png",".gif"})
        {
            var file=Path.Combine(source,"Data","covers",book.Id.ToString("N")+extension);
            if(File.Exists(file))return file;
        }
        return cache.CachedUrl(BookCover.Source(book with { CoverUrl=null })?.AbsoluteUri);
    }
    var destination=Path.GetFullPath(args[2]);var files=new List<string>();var verifiedBooks=new List<Book>();var coverCount=0;
    var results=await CatalogTransfer.WritePartsAsync(part=>
    {
        var path=part==0 ? destination : Path.Combine(Path.GetDirectoryName(destination)!,Path.GetFileNameWithoutExtension(destination)+$"-part{part+1}.zip");
        Stream output=new FileStream(path,FileMode.CreateNew,FileAccess.Write);files.Add(path);return Task.FromResult(output);
    },books,(book,_)=>Task.FromResult(LocalCover(book)));
    foreach(var file in files)
    {
        await using var check=File.OpenRead(file);
        var verified=await CatalogTransfer.ReadAsync(check);
        verifiedBooks.AddRange(verified.Books);coverCount+=verified.Covers.Count;
    }
    if(!CatalogBackup.Encode(verifiedBooks).SequenceEqual(CatalogBackup.Encode(books)) || coverCount!=results.Sum(r=>r.Covers))throw new InvalidDataException("Export verification failed.");
    var after=await File.ReadAllBytesAsync(catalog);
    if(!bytes.SequenceEqual(after))throw new InvalidOperationException("The original catalog changed while exporting; export again after saving edits.");
    Console.WriteLine($"Verified export: {results.Sum(r=>r.Books)} copies, {coverCount} covers, {results.Sum(r=>r.MissingCovers)} unavailable covers in {files.Count} ZIP files. Original catalog unchanged.");
    return;
}
if(args.FirstOrDefault()=="initialize")
{
    if(args.Length!=2)throw new ArgumentException("Pass the private service HTTPS origin.");
    var settings=await SyncAccess.ReadAsync() ?? new PrivateSyncSettings(args[1],Guid.NewGuid(),Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)));
    if(settings.ServerUrl!=args[1])throw new InvalidOperationException("A different vault is already configured.");
    await SyncAccess.SaveAsync(settings);
    // These server-side values do not disclose the device token or encryption key.
    Console.WriteLine(JsonSerializer.Serialize(new { VAULT_ID=settings.VaultId, DEVICE_TOKEN_HASHES=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(settings.DeviceToken))).ToLowerInvariant() }));
    return;
}
if(args.FirstOrDefault()=="connect")
{
    var json=(await Console.In.ReadLineAsync())?.Trim() ?? throw new InvalidOperationException("Missing private connection.");
    var settings=JsonSerializer.Deserialize(json,PrivateJson.Context.PrivateSyncSettings) ?? throw new InvalidDataException("Invalid connection.");
    using var test=settings.CreateClient();await new SyncClient(test).GetAsync();
    await SyncAccess.SaveAsync(settings);
    Console.WriteLine("Private connection verified and protected for this Windows user.");
    return;
}
var root=args.Length>1 ? args[1] : UnoLibraryStore.DefaultRoot;
using var http=await SyncAccess.OpenAsync() ?? throw new InvalidOperationException("Connect the private service first.");
if (args.FirstOrDefault()=="publish-public")
{
    // The device-side adapter publishes only the limited public projection when
    // PUBLIC_READER_ENABLED is explicitly enabled on the authenticated service.
    http.Timeout=TimeSpan.FromMinutes(10);
    var published=await new SyncClient(http).GetAsync();
    Console.WriteLine($"Public catalog publication checked for {published.Count(entry=>entry.Book is not null)} editions. No private catalog records were changed.");
    return;
}
if (args.FirstOrDefault()=="verify")
{
    var entries=await new SyncClient(http).GetAsync();
    var active=entries.Where(entry=>entry.Book is not null).ToArray();
    var hashes=active.Where(entry=>entry.Cover is not null).Select(entry=>entry.Cover!).Distinct().ToArray();
    await Parallel.ForEachAsync(hashes,new ParallelOptions { MaxDegreeOfParallelism=4 },async (hash,ct)=>
    {
        using var response=await http.GetAsync("api/covers/"+hash,ct);
        response.EnsureSuccessStatusCode();
        var bytes=await response.Content.ReadAsByteArrayAsync(ct);
        if(!Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)).Equals(hash,StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("A hosted cover failed its checksum.");
    });
    Console.WriteLine($"Verified {active.Length} hosted editions, {active.Count(entry=>entry.Cover is not null)} editions with covers, and {hashes.Length} cover checksums.");
    return;
}
using var coverHttp=new HttpClient{Timeout=TimeSpan.FromSeconds(20)};
var store=new UnoLibraryStore(root);await store.InitializeAsync();
if(store.Accounts.IsEnabled)throw new InvalidOperationException("This tool syncs the original paired library only. Open the original local library in desktop Settings first.");
if(store.IsReadOnly)throw new InvalidOperationException(store.LoadError);
Console.WriteLine($"Syncing {store.Books.Count} editions and their covers…");
await store.SynchronizeAsync(http,new CoverImageCache(coverHttp,store.CacheDirectory,store.CoverDirectory));
Console.WriteLine($"Saved {store.Books.Count} editions; {store.SyncConflicts.Length} conflicts require review.");
