using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using StarfleetLibrary.Core;
using StarfleetLibrary.Server;
using StarfleetLibrary.Server.Data;

var root = Path.Combine(Path.GetTempPath(), "starfleet-account-tests-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
var checkout = new DirectoryInfo(AppContext.BaseDirectory);
while (checkout is not null && !File.Exists(Path.Combine(checkout.FullName, "StarfleetLibrary.Uno.slnx"))) checkout = checkout.Parent;
var serverRoot = Path.Combine(checkout?.FullName ?? throw new InvalidOperationException("Checkout not found."), "src", "StarfleetLibrary.Server");
await using var factory = new WebApplicationFactory<CatalogService>().WithWebHostBuilder(builder =>
{
    builder.UseContentRoot(serverRoot);
    builder.UseEnvironment("Testing");
    builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
    {
        ["ConnectionStrings:LocalLibrary"] = "Data Source=" + Path.Combine(root, "library.db"),
        ["Logging:LogLevel:Default"] = "Warning"
    }));
});
using var anonymous = Client();
var members = Enumerable.Range(0, 5).Select(i => new Member { DisplayName = "Member " + i, IsAdmin = i == 4 }).ToArray();
await using (var scope = factory.Services.CreateAsyncScope())
{
    var db = scope.ServiceProvider.GetRequiredService<LibraryDatabase>();
    db.Members.AddRange(members); await db.SaveChangesAsync();
}
var clients = new List<HttpClient>();
foreach (var member in members) clients.Add(await SignIn(member));
var checks = 0;
try
{
    await Status(await anonymous.GetAsync("/api/collection"), HttpStatusCode.Unauthorized);
    await Status(await anonymous.PostAsJsonAsync("/api/collection", new CollectionCopy()), HttpStatusCode.Unauthorized);
    Pass("anonymous requests cannot access personal collections");
    var metadata = new EditionMetadata { Title = "The Genesis Wave, Book One", Authors = "John Vornholt", Publisher = "Pocket Books", Isbn = "067104723X",
        Format = BookFormat.Paperback, Series = TrekSeries.NextGeneration, PageCount = 300,
        OfficialSourceUrl = "https://www.simonandschuster.com/books/test-reference", EligibilityNotes = "Fixture: official Star Trek publication evidence." };
    Assert(metadata.ValidationError is null, metadata.ValidationError ?? "");
    var proposal = await Submit(clients[0], metadata);
    var proposalId = proposal.GetProperty("id").GetGuid(); var editionId = proposal.GetProperty("editionId").GetGuid();
    var copy = new CollectionCopy { EditionId = editionId, Notes = "Private notes", Rating = 4, CurrentPage = 100 };
    await Status(await clients[0].PostAsJsonAsync("/api/collection", copy), HttpStatusCode.Conflict);
    await Status(await Review(clients[0], proposalId), HttpStatusCode.Forbidden);
    await Status(await clients[1].PostAsJsonAsync($"/api/proposals/{proposalId}/review", new CatalogEndpoints.ReviewRequest(true, false, true, "")), HttpStatusCode.BadRequest);
    Pass("pending definitions, self-approval and unconfirmed license evidence are rejected");
    await Status(await Review(clients[1], proposalId), HttpStatusCode.OK);
    await Status(await Review(clients[1], proposalId), HttpStatusCode.OK);
    await Status(await Review(clients[2], proposalId), HttpStatusCode.OK);
    await Status(await clients[0].PostAsJsonAsync("/api/collection", copy), HttpStatusCode.Conflict);
    await Status(await Review(clients[3], proposalId), HttpStatusCode.OK);
    var saved = await Read<CollectionCopy>(await clients[0].PostAsJsonAsync("/api/collection", copy));
    Assert(saved.Revision == 1, "Copy has an initial revision");
    Pass("three distinct other accounts publish once; duplicate votes do not advance the count");
    var mine = await Json(await clients[0].GetAsync("/api/collection"));
    var other = await Json(await clients[1].GetAsync("/api/collection"));
    Assert(mine.GetProperty("copies").GetArrayLength() == 1 && other.GetProperty("copies").GetArrayLength() == 0, "Accounts leaked copies");
    await Status(await clients[1].PostAsJsonAsync("/api/collection", saved with { Notes = "Overwrite someone else" }), HttpStatusCode.Conflict);
    var sibling = await Read<CollectionCopy>(await clients[0].PostAsJsonAsync("/api/collection", copy with { Id = Guid.NewGuid() }));
    Assert(sibling.Id != saved.Id, "Duplicate physical copies were merged");
    Pass("personal collections are isolated and duplicate physical copies stay separate");
    var changed = metadata with { Title = "The Genesis Wave: Book One", PageCount = 90 };
    var update = await Submit(clients[0], changed, editionId, 1);
    var stale = await Submit(clients[1], metadata with { Title = "Stale title" }, editionId, 1);
    foreach (var client in clients.Skip(1).Take(3)) await Status(await Review(client, update.GetProperty("id").GetGuid()), HttpStatusCode.OK);
    await Status(await Review(clients[2], stale.GetProperty("id").GetGuid()), HttpStatusCode.Conflict);
    var updated = await Json(await clients[0].GetAsync("/api/collection"));
    Assert(updated.GetProperty("editions")[0].GetProperty("metadata").GetProperty("title").GetString() == changed.Title, "Approved metadata did not flow to copies");
    Assert(updated.GetProperty("copies")[0].GetProperty("notes").GetString() == copy.Notes && updated.GetProperty("copies").GetArrayLength() == 2, "Curation changed personal data or copy count");
    await Status(await clients[0].PostAsJsonAsync("/api/collection", saved with { Notes = "Updated personal note" }), HttpStatusCode.OK);
    Pass("approved metadata flows to collections without rewriting notes, progress or duplicate counts");
    var pending = await Submit(clients[0], changed with { Title = "First draft" }, editionId, 2);
    await Status(await Review(clients[1], pending.GetProperty("id").GetGuid()), HttpStatusCode.OK);
    var replacement = await Submit(clients[0], changed with { Title = "Replacement draft" }, editionId, 2, pending.GetProperty("id").GetGuid());
    await Status(await Review(clients[2], pending.GetProperty("id").GetGuid()), HttpStatusCode.Conflict);
    var queue = await Json(await clients[0].GetAsync("/api/proposals?mine=true"));
    Assert(queue.EnumerateArray().Single(p => p.GetProperty("id").GetGuid() == replacement.GetProperty("id").GetGuid()).GetProperty("approvals").GetInt32() == 0, "Replacement inherited votes");
    await Status(await clients[0].PostAsJsonAsync("/api/proposals", new CatalogEndpoints.Submission(changed with { Format = BookFormat.Ebook }, editionId, 2, null, null)), HttpStatusCode.BadRequest);
    Pass("replacements start with zero votes; curation cannot convert print editions into ebooks");
    await Status(await clients[0].PostAsync("/api/bootstrap", null), HttpStatusCode.Forbidden);
    var batch = await Json(await clients[4].PostAsync("/api/bootstrap", null));
    var batchId = batch.GetProperty("id").GetGuid();
    var seed = await Submit(clients[4], metadata with { Isbn = "", PublisherIdentifier = "Initial licensed publication 1" });
    var seedId = seed.GetProperty("id").GetGuid();
    var approval = new CatalogEndpoints.BootstrapApproval("Verified the official publisher reference for the initial catalog.");
    await Status(await clients[4].PostAsJsonAsync($"/api/bootstrap/approve/{seedId}", approval), HttpStatusCode.Conflict);
    await Status(await clients[4].PostAsync($"/api/bootstrap/{batchId}/stage/{seedId}", null), HttpStatusCode.NoContent);
    await Status(await clients[0].PostAsJsonAsync($"/api/bootstrap/approve/{seedId}", approval), HttpStatusCode.Forbidden);
    await Status(await clients[4].PostAsJsonAsync($"/api/bootstrap/approve/{seedId}", new CatalogEndpoints.BootstrapApproval("")), HttpStatusCode.BadRequest);
    await Status(await clients[4].PostAsJsonAsync($"/api/bootstrap/approve/{seedId}", approval), HttpStatusCode.NoContent);
    var remainingSeed = await Submit(clients[4], metadata with { Isbn = "", PublisherIdentifier = "Initial licensed publication 2" });
    var remainingId = remainingSeed.GetProperty("id").GetGuid();
    await Status(await clients[4].PostAsync($"/api/bootstrap/{batchId}/stage/{remainingId}", null), HttpStatusCode.NoContent);
    await Status(await clients[4].PostAsync($"/api/bootstrap/{batchId}/close", null), HttpStatusCode.NoContent);
    await Status(await clients[4].PostAsJsonAsync($"/api/bootstrap/approve/{remainingId}", approval), HttpStatusCode.Conflict);
    await Status(await clients[4].PostAsync("/api/bootstrap", null), HttpStatusCode.Conflict);
    Pass("initial import approval requires an administrator, explicit staging, a reason and a still-open one-time batch");
    using var noCsrf = Client();
    noCsrf.DefaultRequestHeaders.Add("Cookie", clients[0].DefaultRequestHeaders.GetValues("Cookie"));
    await Status(await noCsrf.PostAsJsonAsync("/api/collection", copy), HttpStatusCode.Forbidden);
    using var crossOrigin = new HttpRequestMessage(HttpMethod.Post, "/api/collection") { Content = JsonContent.Create(copy) };
    crossOrigin.Headers.Add("Origin", "https://attacker.invalid");
    await Status(await clients[0].SendAsync(crossOrigin), HttpStatusCode.Forbidden);
    Pass("cookie-authenticated changes require CSRF protection and reject foreign origins");
    var verifier = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    var start = await Json(await anonymous.PostAsJsonAsync("/api/native/start", new AccountAuthentication.NativeStart("iphone", AccountAuthentication.Challenge(verifier))));
    var loginId = start.GetProperty("id").GetGuid();
    await Status(await anonymous.PostAsJsonAsync("/api/native/exchange", new AccountAuthentication.NativeExchange(loginId, verifier)), HttpStatusCode.Accepted);
    await Status(await clients[0].PostAsync($"/api/native/{loginId}/approve", null), HttpStatusCode.NoContent);
    await Status(await anonymous.PostAsJsonAsync("/api/native/exchange", new AccountAuthentication.NativeExchange(loginId, new string('x', 64))), HttpStatusCode.BadRequest);
    var exchange = await Json(await anonymous.PostAsJsonAsync("/api/native/exchange", new AccountAuthentication.NativeExchange(loginId, verifier)));
    await Status(await anonymous.PostAsJsonAsync("/api/native/exchange", new AccountAuthentication.NativeExchange(loginId, verifier)), HttpStatusCode.BadRequest);
    using var native = Client(); native.DefaultRequestHeaders.Authorization = new("Bearer", exchange.GetProperty("token").GetString());
    var nativeCollection = await Json(await native.GetAsync("/api/collection"));
    Assert(nativeCollection.GetProperty("copies").GetArrayLength() == 2, "Native session selected wrong account");
    await Status(await native.PostAsync("/api/account/revoke-all", null), HttpStatusCode.NoContent);
    await Status(await native.GetAsync("/api/collection"), HttpStatusCode.Unauthorized);
    await Status(await clients[0].GetAsync("/api/collection"), HttpStatusCode.Unauthorized);
    Pass("native sign-in requires the original proof, is single-use, and can revoke all devices");
    Console.WriteLine($"{checks}/{checks} server checks passed."); return 0;
}
finally { foreach (var client in clients) client.Dispose(); }

HttpClient Client() => factory.CreateClient(new() { BaseAddress = new Uri("https://localhost"), HandleCookies = false });
async Task<HttpClient> SignIn(Member member)
{
    var client = Client();
    var options = factory.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>().Get(AccountAuthentication.Cookie);
    var ticket = new AuthenticationTicket(AccountAuthentication.Principal(member, AccountAuthentication.Cookie), new AuthenticationProperties { ExpiresUtc = DateTimeOffset.UtcNow.AddDays(1) }, AccountAuthentication.Cookie);
    var cookie = "Starfleet.Session=" + options.TicketDataFormat.Protect(ticket);
    client.DefaultRequestHeaders.Add("Cookie", cookie);
    var response = await client.GetAsync("/api/account"); var account = await Json(response);
    var csrfCookies = response.Headers.TryGetValues("Set-Cookie", out var values) ? values.Select(v => v.Split(';')[0]).ToArray() : [];
    client.DefaultRequestHeaders.Remove("Cookie"); client.DefaultRequestHeaders.Add("Cookie", string.Join("; ", new[] { cookie }.Concat(csrfCookies)));
    client.DefaultRequestHeaders.Add("X-CSRF-Token", account.GetProperty("csrf").GetString()); return client;
}
async Task<JsonElement> Submit(HttpClient client, EditionMetadata metadata, Guid? editionId = null, long version = 0, Guid? supersedes = null) =>
    await Json(await client.PostAsJsonAsync("/api/proposals", new CatalogEndpoints.Submission(metadata, editionId, version, null, supersedes)));
Task<HttpResponseMessage> Review(HttpClient client, Guid id) => client.PostAsJsonAsync($"/api/proposals/{id}/review", new CatalogEndpoints.ReviewRequest(true, true, true, ""));
async Task<JsonElement> Json(HttpResponseMessage response) { await Status(response, HttpStatusCode.OK); return await response.Content.ReadFromJsonAsync<JsonElement>(); }
async Task<T> Read<T>(HttpResponseMessage response) { await Status(response, HttpStatusCode.OK); return (await response.Content.ReadFromJsonAsync<T>())!; }
async Task Status(HttpResponseMessage response, HttpStatusCode expected)
{
    if (response.StatusCode != expected) throw new Exception($"Expected {expected}, got {response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
}
void Assert(bool condition, string message) { if (!condition) throw new Exception(message); }
void Pass(string message) { checks++; Console.WriteLine("PASS " + message); }
