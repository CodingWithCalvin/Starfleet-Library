using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using StarfleetLibrary.Accounts;
using StarfleetLibrary.Core;

var root = Path.Combine(Path.GetTempPath(), "StarfleetAccountTests", Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
var member = new AccountMember(Guid.NewGuid(), "Reader");
var session = new AccountSession("https://library.example/", new string('a', 43), DateTimeOffset.UtcNow.AddDays(30).ToUnixTimeMilliseconds(), member);
var metadata = new EditionMetadata { Title = "The Genesis Wave, Book One", Isbn = IsbnUtility.Canonical("067104723X")!, Authors = "John Vornholt", Publisher = "Pocket Books", PageCount = 300, OfficialSourceUrl = "https://www.simonandschuster.com/books/test", EligibilityNotes = "Test fixture" };
var edition = new CatalogEdition(Guid.NewGuid(), Guid.NewGuid(), 1, metadata);
using var server = new AccountServer(member, edition);
using var http = new HttpClient(server) { BaseAddress = session.Origin() };
var api = new AccountApi(http); var library = new AccountLibrary(root, session); var checks = 0;

await library.AddAsync(edition, OwnershipStatus.Owned);
var original = library.Books.Single();
await library.SaveAsync(original with { Notes = "Private notes", CurrentPage = 123, Rating = 5 }, original);
library = new AccountLibrary(root, session);
Assert(library.PendingCount == 1 && library.Books.Single().Notes == "Private notes", "Offline edits did not survive restart");
await library.SyncAsync(api);
Assert(library.PendingCount == 0 && server.Copies.Count == 1 && library.Books.Single().CopyRevision == 1, "First copy was not acknowledged");
Pass("offline edits survive restart and upload as personal copies");

var book = library.Books.Single();
await Throws<InvalidOperationException>(() => library.SaveAsync(book with { Title = "Unreviewed title" }, book));
server.Edition = edition with { Version = 2, Metadata = metadata with { Title = "The Genesis Wave: Book One", PageCount = 90 } };
await library.SyncAsync(api); book = library.Books.Single();
Assert(book.Title == server.Edition.Metadata.Title && book.CurrentPage == 123 && book.Notes == "Private notes" && book.ValidationError is null, "Approved metadata damaged private copy data");
Pass("approved metadata updates flow through without changing notes or progress");

await library.SaveAsync(book with { Notes = "Saved but response lost" }, book); server.LoseNextResponse = true;
await Throws<HttpRequestException>(() => library.SyncAsync(api));
Assert(library.PendingCount == 1 && server.Copies.Single().Notes == "Saved but response lost", "Lost-response fixture did not save remotely");
library = new AccountLibrary(root, session); await library.SyncAsync(api);
Assert(library.PendingCount == 0 && server.Copies.Count == 1 && library.Books.Single().CopyRevision == 2, "Retry duplicated or conflicted with acknowledged content");
Pass("lost save responses retry without duplicating copies");

book = library.Books.Single(); await library.SaveAsync(book with { Notes = "Offline local edit" }, book);
server.Copies[0] = server.Copies[0] with { Notes = "Another device", Revision = 3 };
await library.SyncAsync(api);
Assert(library.Conflicts.Length == 1 && library.Books.Single().Notes == "Offline local edit", "Concurrent edit was silently overwritten");
await library.ResolveAsync(library.Conflicts.Single(), keepLocal: true); await library.SyncAsync(api);
Assert(server.Copies[0].Notes == "Offline local edit" && server.Copies[0].Revision == 4 && library.PendingCount == 0, "Explicit conflict resolution failed");
Pass("conflicting edits require a decision and then rebase safely");

book = library.Books.Single(); await library.SaveAsync(book with { Notes = "Racing local edit" }, book); server.RaceNextSave = true;
await library.SyncAsync(api);
Assert(library.Conflicts.Single().Remote?.Notes == "Racing remote edit", "Conflict used a stale server copy");
await library.ResolveAsync(library.Conflicts.Single(), keepLocal: false);
Assert(library.Books.Single().Notes == "Racing remote edit" && library.PendingCount == 0, "Remote choice not applied");
Pass("a write race refreshes the other device's latest version before review");

var workspace = new AccountWorkspace(root, true); workspace.Activate(session);
workspace.SignOut(); Assert(workspace.IsEnabled && workspace.Library is null, "Sign-out exposed original library automatically");
var other = session with { Member = new(Guid.NewGuid(), "Other reader") };
workspace.Activate(other);
Assert(workspace.Library!.Books.Length == 0 && workspace.Library.Root != library.Root, "Another account saw cached books");
workspace.Activate(session); Assert(workspace.Library!.Books.Single().Notes == "Racing remote edit", "Returning account lost its cache");
var otherHost = new AccountLibrary(root, session with { Server = "https://other.example/" });
Assert(otherHost.Books.Length == 0, "Different service shared private cache");
Pass("sign-out, account switching and different services keep separate caches");

server.Member = other.Member;
await Throws<InvalidDataException>(() => library.SyncAsync(api)); server.Member = member;
Assert(library.Books.Single().Notes == "Racing remote edit", "Wrong identity changed local state");
Pass("sync rejects a session reporting another account");

await library.AddAsync(server.Edition, OwnershipStatus.Wishlist); var unsent = library.Books.Single(b => b.CopyRevision == 0);
await library.DeleteAsync(unsent.Id, unsent);
Assert(library.PendingCount == 0 && library.Books.Length == 1, "Removing a new offline copy left an upload behind");
book = library.Books.Single(); await library.DeleteAsync(book.Id, book); await library.SyncAsync(api);
Assert(library.Books.Length == 0 && server.Copies.Single().Deleted, "Deletion did not synchronize as a tombstone");
Pass("unsent removals and synchronized deletions preserve copy identity");

await File.WriteAllTextAsync(Path.Combine(library.Root, "library.json"), "{\"server\":\"https://library.example/\",\"memberId\":\"" + member.Id + "\",\"snapshot\":null,\"pending\":[],\"conflicts\":[]}");
var corrupt = new AccountLibrary(root, session);
Assert(corrupt.LoadError is not null, "Corrupt cache did not report an error");
await Throws<InvalidOperationException>(() => corrupt.AddAsync(edition, OwnershipStatus.Owned));
Assert((await File.ReadAllTextAsync(Path.Combine(library.Root, "library.json"))).Contains("\"snapshot\":null"), "Corrupt cache was overwritten");
Pass("corrupt caches remain preserved and unwritable");
Console.WriteLine($"{checks}/{checks} account checks passed.");

void Assert(bool condition, string message) { if (!condition) throw new Exception(message); }
void Pass(string name) { checks++; Console.WriteLine("PASS " + name); }
async Task Throws<T>(Func<Task> action) where T : Exception { try { await action(); } catch (T) { return; } throw new Exception("Expected " + typeof(T).Name); }

sealed class AccountServer(AccountMember member, CatalogEdition edition) : HttpMessageHandler
{
    public AccountMember Member = member;
    public CatalogEdition Edition = edition;
    public List<CollectionCopy> Copies = [];
    public bool LoseNextResponse, RaceNextSave;
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        if (request.RequestUri!.AbsolutePath == "/api/account") return Json(new AccountProfile(Member, ["Microsoft"], ["Microsoft"]), AccountJson.Default.AccountProfile);
        if (request.Method == HttpMethod.Get) return Json(new CollectionSnapshot(Copies.ToArray(), [Edition], []), AccountJson.Default.CollectionSnapshot);
        var copy = (await request.Content!.ReadFromJsonAsync(AccountJson.Default.CollectionCopy, ct))!;
        var existing = Copies.SingleOrDefault(c => c.Id == copy.Id);
        if (RaceNextSave && existing is not null) { RaceNextSave = false; Copies.Remove(existing); existing = existing with { Notes = "Racing remote edit", Revision = existing.Revision + 1 }; Copies.Add(existing); }
        if ((existing?.Revision ?? 0) != copy.Revision) return new(HttpStatusCode.Conflict) { Content = JsonContent.Create(new ApiProblem("The copy changed"), AccountJson.Default.ApiProblem) };
        var saved = copy with { Revision = copy.Revision + 1 }; if (existing is not null) Copies.Remove(existing); Copies.Add(saved);
        if (LoseNextResponse) { LoseNextResponse = false; throw new HttpRequestException("Simulated lost response"); }
        return Json(saved, AccountJson.Default.CollectionCopy);
    }
    private static HttpResponseMessage Json<T>(T value, JsonTypeInfo<T> type) => new(HttpStatusCode.OK) { Content = JsonContent.Create(value, type) };
}
