using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using StarfleetLibrary.Core;
using StarfleetLibrary.Server;
using StarfleetLibrary.Server.Data;
using StarfleetLibrary.Server.Tests;
using SkiaSharp;

var root = Path.Combine(Path.GetTempPath(), "starfleet-account-tests-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
var checkout = new DirectoryInfo(AppContext.BaseDirectory);
while (checkout is not null && !File.Exists(Path.Combine(checkout.FullName, "StarfleetLibrary.slnx"))) checkout = checkout.Parent;
var serverRoot = Path.Combine(checkout?.FullName ?? throw new InvalidOperationException("Checkout not found."), "src", "StarfleetLibrary.Server");
var browserTests = args.Contains("--browser");
var mailbox = new TestMailbox();
await using var factory = new WebApplicationFactory<CatalogService>().WithWebHostBuilder(builder =>
{
    builder.UseContentRoot(serverRoot);
    builder.ConfigureServices(services =>
    {
        services.AddSingleton<IAccountEmailSender>(mailbox);
        services.AddHttpClient<ISBNLookup>().ConfigurePrimaryHttpMessageHandler(() => new ScannerIsbnHandler());
        services.AddDataProtection().PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(root, "keys")));
        if (browserTests)
            services.PostConfigure<CookieAuthenticationOptions>(AccountAuthentication.Cookie,
                options => options.Cookie.SecurePolicy = Microsoft.AspNetCore.Http.CookieSecurePolicy.SameAsRequest);
    });
    builder.UseEnvironment("Testing");
    builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
    {
        ["ConnectionStrings:LocalLibrary"] = "Data Source=" + Path.Combine(root, "library.db"),
        ["Covers:LocalDirectory"] = Path.Combine(root, "covers"),
        ["Site:Origin"] = "https://library.example/",
        ["Logging:LogLevel:Default"] = "Warning"
    }));
});
if (browserTests) factory.UseKestrel(options => options.ListenLocalhost(5268));
using var anonymous = Client();
var members = Enumerable.Range(0, 8).Select(i => new Member { DisplayName = "Member " + i, IsAdmin = i == 4, IsOwner = i == 5 }).ToArray();
members[7].DisplayName = "legacy-display-name@example.test";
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
    using (var alias = browserTests
        ? new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }) { BaseAddress = new Uri("http://localhost:5268") }
        : factory.CreateClient(new() { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false, HandleCookies = false }))
    {
        alias.DefaultRequestHeaders.Host = "www.library.example";
        using var redirected = await alias.GetAsync("/?view=guide");
        Assert(redirected.StatusCode == HttpStatusCode.MovedPermanently && redirected.Headers.Location?.AbsoluteUri == "https://library.example/?view=guide", "The www alias did not preserve the page at the canonical origin");
    }
    Assert((await anonymous.GetStringAsync("/")).Contains("STARFLEET"), "Browser shell was not served");
    Assert((await anonymous.GetStringAsync("/shared/buying-guide.js")).Contains("export function buyingGuide"), "Shared buying guide was not served");
    await Status(await clients[0].PostAsync("/api/covers", new StringContent("<svg onload='alert(1)'></svg>")), HttpStatusCode.BadRequest);
    using var bitmap = new SKBitmap(40, 60);
    using (var canvas = new SKCanvas(bitmap)) canvas.Clear(SKColors.Gold);
    using var encodedCover = bitmap.Encode(SKEncodedImageFormat.Png, 100);
    var uploaded = await Json(await clients[0].PostAsync("/api/covers", new ByteArrayContent(encodedCover.ToArray())));
    var coverId = uploaded.GetProperty("id").GetString()!;
    await Status(await anonymous.GetAsync("/api/covers/" + coverId), HttpStatusCode.NotFound);
    await Status(await clients[1].GetAsync("/api/covers/" + coverId), HttpStatusCode.NotFound);
    await Status(await clients[0].GetAsync("/api/covers/" + coverId), HttpStatusCode.OK);
    Pass("browser assets load and unpublished cover uploads remain private");
    var metadata = new EditionMetadata { Title = "The Genesis Wave, Book One", Authors = "John Vornholt", Publisher = "Pocket Books", Isbn = "067104723X",
        Format = BookFormat.Paperback, Series = TrekSeries.NextGeneration, PageCount = 300, CoverAssetId = coverId,
        OfficialSourceUrl = "https://www.simonandschuster.com/books/test-reference", EligibilityNotes = "Fixture: official Star Trek publication evidence." };
    Assert(metadata.ValidationError is null, metadata.ValidationError ?? "");
    var proposal = await Submit(clients[0], metadata);
    await Status(await clients[1].GetAsync("/api/covers/" + coverId), HttpStatusCode.OK);
    await Status(await anonymous.GetAsync("/api/covers/" + coverId), HttpStatusCode.NotFound);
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
    var publicCover = await anonymous.GetAsync("/api/covers/" + coverId);
    await Status(publicCover, HttpStatusCode.OK);
    Assert(publicCover.Content.Headers.ContentType?.MediaType == "image/jpeg", "Approved cover was not normalized to JPEG");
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
    var queuedSeed = SpreadsheetChecks.Workbook(["Title","Author","Format","Notes"], [metadata.Title, metadata.Authors, "ebook", "Bootstrap spreadsheet delivery"]);
    var seedUpload = await Json(await clients[1].PostAsync("/api/spreadsheet-imports/", new ByteArrayContent(queuedSeed)));
    Assert(seedUpload.GetProperty("queued").GetInt32() == 1, "Unknown spreadsheet entry did not wait for validation");
    var sharedWork = (await Json(await anonymous.GetAsync($"/api/catalog/{editionId}"))).GetProperty("workId").GetGuid();
    var seed = await Submit(clients[4], metadata with { Isbn = "", Format = BookFormat.Ebook, PublisherIdentifier = "Initial licensed publication 1" }, workId: sharedWork);
    var seedId = seed.GetProperty("id").GetGuid();
    var linkedProposal = await Json(await clients[1].GetAsync($"/api/proposals/{seedId}"));
    Assert(linkedProposal.GetProperty("workId").GetGuid() == sharedWork && linkedProposal.GetProperty("relatedEditions")[0].GetProperty("id").GetGuid() == editionId, "Reviewers could not inspect the edition grouping");
    await Status(await clients[4].PostAsJsonAsync("/api/proposals", new CatalogEndpoints.Submission(metadata with { Isbn = "", PublisherIdentifier = "Comic fixture", Kind = BookKind.Comic, PublicationType = PublicationType.Comic }, null, 0, sharedWork, null)), HttpStatusCode.BadRequest);
    var approval = new CatalogEndpoints.BootstrapApproval("Verified the official publisher reference for the initial catalog.");
    await Status(await clients[4].PostAsJsonAsync($"/api/bootstrap/approve/{seedId}", approval), HttpStatusCode.Conflict);
    await Status(await clients[4].PostAsync($"/api/bootstrap/{batchId}/stage/{seedId}", null), HttpStatusCode.NoContent);
    await Status(await clients[0].PostAsJsonAsync($"/api/bootstrap/approve/{seedId}", approval), HttpStatusCode.Forbidden);
    await Status(await clients[4].PostAsJsonAsync($"/api/bootstrap/approve/{seedId}", new CatalogEndpoints.BootstrapApproval("")), HttpStatusCode.BadRequest);
    await Status(await clients[4].PostAsJsonAsync($"/api/bootstrap/approve/{seedId}", approval), HttpStatusCode.NoContent);
    var seedLibrary = await Json(await clients[1].GetAsync("/api/collection"));
    Assert(seedLibrary.GetProperty("copies").EnumerateArray().Any(c => c.GetProperty("notes").GetString() == "Bootstrap spreadsheet delivery"
        && c.GetProperty("editionId").GetGuid() == seed.GetProperty("editionId").GetGuid()), "Initial approval did not release an outstanding spreadsheet request");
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
    await Status(await clients[0].GetAsync("/api/admin/overview"), HttpStatusCode.Forbidden);
    await Status(await clients[4].GetAsync("/api/admin/members"), HttpStatusCode.Forbidden);
    await Status(await clients[5].GetAsync("/api/admin/members"), HttpStatusCode.OK);
    var report = await Json(await clients[0].PostAsJsonAsync("/api/reports", new ModerationEndpoints.ReportRequest(editionId, false, "Please verify the license source.")));
    await Status(await clients[0].PostAsJsonAsync("/api/reports", new ModerationEndpoints.ReportRequest(editionId, false, "Repeated report")), HttpStatusCode.Conflict);
    var reportId = report.GetProperty("id").GetGuid();
    await Status(await clients[4].PostAsJsonAsync($"/api/admin/reports/{reportId}/resolve", new ModerationEndpoints.Decision("Verified the source; current metadata is correct.")), HttpStatusCode.NoContent);
    var moderation = await Json(await clients[4].GetAsync($"/api/admin/definitions/{editionId}"));
    Assert(!moderation.GetRawText().Contains("Private notes"), "Administration leaked collection data");
    await Status(await clients[4].PostAsJsonAsync($"/api/admin/definitions/{editionId}/availability", new ModerationEndpoints.Availability(true, "License evidence under review.")), HttpStatusCode.NoContent);
    await Status(await anonymous.GetAsync($"/api/catalog/{editionId}"), HttpStatusCode.NotFound);
    await Status(await clients[1].PostAsJsonAsync("/api/collection", copy with { Id = Guid.NewGuid() }), HttpStatusCode.Conflict);
    Assert((await Json(await clients[0].GetAsync("/api/collection"))).GetProperty("copies").GetArrayLength() == 2, "Withdrawal deleted owned copies");
    await Status(await clients[4].PostAsJsonAsync($"/api/admin/definitions/{editionId}/availability", new ModerationEndpoints.Availability(false, "Official reference confirmed.")), HttpStatusCode.NoContent);
    var history = await Json(await anonymous.GetAsync($"/api/catalog/{editionId}/history"));
    Assert(history.GetArrayLength() == 2 && !history.GetRawText().Contains("Replacement draft"), "Public history exposed an unapproved revision");
    await Status(await clients[4].PostAsJsonAsync($"/api/admin/proposals/{remainingId}/reject", new ModerationEndpoints.Decision("Missing official publication evidence.")), HttpStatusCode.NoContent);
    await Status(await Review(clients[2], remainingId), HttpStatusCode.Conflict);
    await Status(await clients[5].PostAsJsonAsync($"/api/admin/members/{members[5].Id}", new ModerationEndpoints.MemberAccess(false, true, "Attempt to disable owner")), HttpStatusCode.Conflict);
    Pass("catalog history, reports and administrator decisions preserve private copies and enforce roles");
    var original = new Book { Title = metadata.Title, Authors = metadata.Authors, Isbn = metadata.Isbn, Publisher = metadata.Publisher,
        Format = BookFormat.Paperback, PageCount = 300, CurrentPage = 123, Notes = "Private imported notes", Rating = 5,
        ReadingStatus = ReadingStatus.Reading, AddedAt = DateTimeOffset.Parse("2020-03-04T12:00:00Z") };
    var originalWish = original with { Id = Guid.NewGuid(), Ownership = OwnershipStatus.Wishlist, Notes = "Wishlist copy" };
    var wrongFormat = original with { Id = Guid.NewGuid(), Format = BookFormat.Ebook };
    var backupBytes = CatalogBackup.Encode([original, originalWish, wrongFormat]);
    await Status(await clients[3].PostAsync("/api/imports/", new ByteArrayContent(backupBytes)), HttpStatusCode.Gone);
    async Task<Guid> SavedLegacyPreview(byte[] bytes)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var imports = scope.ServiceProvider.GetRequiredService<ImportService>();
        return (await imports.UploadAsync(members[3].Id, new MemoryStream(bytes), default)).Id;
    }
    var importId = await SavedLegacyPreview(backupBytes);
    await Status(await clients[4].GetAsync($"/api/imports/{importId}"), HttpStatusCode.NotFound);
    var preview = await Json(await clients[3].GetAsync($"/api/imports/{importId}"));
    Assert(preview.GetProperty("ready").GetInt32() == 2 && preview.GetProperty("needsReview").GetInt32() == 1, "Import did not flag a print ISBN attached to an ebook");
    await Status(await clients[3].PostAsJsonAsync($"/api/imports/{importId}/select/{wrongFormat.Id}", new ImportEndpoints.Match(editionId)), HttpStatusCode.BadRequest);
    await Status(await clients[3].PostAsJsonAsync($"/api/imports/{importId}/commit", new ImportEndpoints.Selection([original.Id, wrongFormat.Id])), HttpStatusCode.Conflict);
    Assert((await Json(await clients[3].GetAsync("/api/collection"))).GetProperty("copies").GetArrayLength() == 0, "Failed import partially changed a collection");
    var commit = await Json(await clients[3].PostAsJsonAsync($"/api/imports/{importId}/commit", new ImportEndpoints.Selection([original.Id, originalWish.Id])));
    Assert(commit.GetProperty("imported").GetInt32() == 2, "Distinct original copies were merged");
    var importedCopies = (await Json(await clients[3].GetAsync("/api/collection"))).GetProperty("copies").Deserialize<CollectionCopy[]>(CatalogService.Json)!;
    var importedCopy = importedCopies.Single(c => c.Id == original.Id);
    Assert(importedCopy.Notes == original.Notes && importedCopy.CurrentPage == 123 && importedCopy.Rating == 5 && importedCopy.AddedAt == original.AddedAt,
        "Import changed personal notes, reading progress or dates");
    var repeatCommit = await Json(await clients[3].PostAsJsonAsync($"/api/imports/{importId}/commit", new ImportEndpoints.Selection([original.Id, originalWish.Id])));
    Assert(repeatCommit.GetProperty("imported").GetInt32() == 0, "Import retry created duplicate copies");
    using var transferZip = new MemoryStream();
    using (var archive = new System.IO.Compression.ZipArchive(transferZip, System.IO.Compression.ZipArchiveMode.Create, true))
    {
        using (var entry = archive.CreateEntry("catalog.json").Open()) entry.Write(backupBytes);
        using (var entry = archive.CreateEntry($"covers/{original.Id:N}.jpg").Open()) entry.Write(encodedCover.ToArray());
    }
    await Status(await clients[3].PostAsync("/api/imports/", new ByteArrayContent(transferZip.ToArray())), HttpStatusCode.Gone);
    var zipPreview = await Json(await clients[3].GetAsync("/api/imports/" + await SavedLegacyPreview(transferZip.ToArray())));
    Assert(zipPreview.GetProperty("covers").GetInt32() == 1 && zipPreview.GetProperty("imported").GetInt32() == 2, "ZIP import lost covers or forgot import receipts");
    using var unsafeZip = new MemoryStream();
    using (var archive = new System.IO.Compression.ZipArchive(unsafeZip, System.IO.Compression.ZipArchiveMode.Create, true))
    {
        using (var entry = archive.CreateEntry("catalog.json").Open()) entry.Write(backupBytes);
        using (var entry = archive.CreateEntry("../outside.jpg").Open()) entry.Write(encodedCover.ToArray());
    }
    await Status(await clients[3].PostAsync("/api/imports/", new ByteArrayContent(unsafeZip.ToArray())), HttpStatusCode.Gone);
    Pass("private import previews preserve duplicates, notes and covers, reject format mismatches, and safely retry without overwriting");
    await SpreadsheetChecks.Run(clients, anonymous, changed, editionId, original.Id);
    Pass("spreadsheet imports deliver approved copies and privately release queued requests after publication");
    await SharingChecks.Run(anonymous, clients[6], members[6], clients[7], members[7], clients[4], editionId, seed.GetProperty("editionId").GetGuid(), coverId);
    Pass("friend consent, public link revocation and privacy of shared copies");
    await using (var scope = factory.Services.CreateAsyncScope())
        await SharingChecks.PublicFriendship(scope.ServiceProvider.GetRequiredService<LibraryDatabase>(), anonymous, clients[6], members[6].Id, clients[7]);
    Pass("public collections can receive friend requests by handle or link, subject to visibility and mutual consent");
    await using (var scope = factory.Services.CreateAsyncScope())
        await ScannerChecks.Run(scope.ServiceProvider.GetRequiredService<LibraryDatabase>(), anonymous, clients[2], members[2].Id, clients[4]);
    Pass("barcode lookups distinguish exact copies, linked formats and comic issues while isolating member shelves");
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
    var nativeSession = new StarfleetLibrary.Accounts.AccountSession("https://localhost/", exchange.GetProperty("token").GetString()!,
        exchange.GetProperty("expiresAt").GetInt64(), new(members[0].Id, members[0].DisplayName));
    var nativeLibrary = new StarfleetLibrary.Accounts.AccountLibrary(Path.Combine(root, "native-cache"), nativeSession);
    var nativeApi = new StarfleetLibrary.Accounts.AccountApi(native);
    await nativeLibrary.SyncAsync(nativeApi);
    Assert(nativeLibrary.Books.Length == 2 && nativeLibrary.Books.All(b => b.DefinitionId == editionId), "Native client did not consume the actual server contract");
    var nativeBook = nativeLibrary.Books[0];
    await nativeLibrary.SaveAsync(nativeBook with { Notes = "Edited offline by the native client" }, nativeBook);
    await nativeLibrary.SyncAsync(nativeApi);
    Assert(nativeLibrary.PendingCount == 0 && (await clients[0].GetStringAsync("/api/collection")).Contains("Edited offline by the native client"), "Native edits did not reach the browser account");
    Assert(nativeLibrary.CoverFile(nativeLibrary.Books[0]) is not null, "Native cover download was not cached");
    Pass("the native account client downloads approved books and covers and syncs private edits to the same browser account");
    await Status(await native.PostAsync("/api/account/revoke-all", null), HttpStatusCode.NoContent);
    await Status(await native.GetAsync("/api/collection"), HttpStatusCode.Unauthorized);
    await Status(await clients[0].GetAsync("/api/collection"), HttpStatusCode.Unauthorized);
    Pass("native sign-in requires the original proof, is single-use, and can revoke all devices");
    var loginFixture = await PasswordChecks.Run(Client, mailbox, clients[5], members[5].Id);
    Pass("email verification, password recovery, session revocation and existing owner enrollment");
    Console.WriteLine($"{checks}/{checks} server checks passed.");
    if (browserTests)
    {
        static string SessionCookie(HttpClient client) => client.DefaultRequestHeaders.GetValues("Cookie").Single().Split(';', StringSplitOptions.TrimEntries)
            .Single(pair => pair.StartsWith("Starfleet.Session=", StringComparison.Ordinal))["Starfleet.Session=".Length..];
        var cookie = SessionCookie(clients[5]);
        var shopper = new Member { DisplayName = "Bookstore reader" };
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<LibraryDatabase>();
            db.Members.Add(shopper);
            await db.SaveChangesAsync();
        }
        using var shoppingClient = await SignIn(shopper);
        await Status(await shoppingClient.PostAsJsonAsync("/api/collection", new CollectionCopy { EditionId = editionId, Ownership = OwnershipStatus.Wishlist }), HttpStatusCode.OK);
        await Status(await shoppingClient.PostAsJsonAsync("/api/collection", new CollectionCopy { EditionId = seed.GetProperty("editionId").GetGuid() }), HttpStatusCode.OK);
        using var signupClient = Client();
        var signupToken = await PasswordChecks.PrepareBrowserSignup(signupClient, mailbox);
        var fixture = Path.Combine(checkout!.FullName, "work", "browser-fixture.json"); Directory.CreateDirectory(Path.GetDirectoryName(fixture)!);
        var importWorkbook = Convert.ToBase64String(SpreadsheetChecks.Workbook(["ISBN","Title","Author"], [metadata.Isbn,"",""],
            ["","Browser spreadsheet candidate","Fixture Author"], ["","Browser off-topic candidate","Fixture Author"]));
        await File.WriteAllTextAsync(fixture, JsonSerializer.Serialize(new { cookie, signupToken, loginEmail = loginFixture.Email, loginPassword = loginFixture.Password, editionId, proposalId = replacement.GetProperty("id").GetGuid(), importWorkbook, importId,
            sharingOwnerCookie = SessionCookie(clients[6]), sharingFriendCookie = SessionCookie(clients[7]), scannerCookie = SessionCookie(shoppingClient) }));
        Console.WriteLine("BROWSER_FIXTURE_READY");
        await Task.Delay(Timeout.Infinite);
    }
    return 0;
}
finally { foreach (var client in clients) client.Dispose(); }

HttpClient Client() => factory.CreateClient(new() { BaseAddress = new Uri(browserTests ? "http://localhost:5268" : "https://localhost"), HandleCookies = false });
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
async Task<JsonElement> Submit(HttpClient client, EditionMetadata metadata, Guid? editionId = null, long version = 0, Guid? supersedes = null, Guid? workId = null) =>
    await Json(await client.PostAsJsonAsync("/api/proposals", new CatalogEndpoints.Submission(metadata, editionId, version, workId, supersedes)));
Task<HttpResponseMessage> Review(HttpClient client, Guid id) => client.PostAsJsonAsync($"/api/proposals/{id}/review", new CatalogEndpoints.ReviewRequest(true, true, true, ""));
async Task<JsonElement> Json(HttpResponseMessage response) { await Status(response, HttpStatusCode.OK); return await response.Content.ReadFromJsonAsync<JsonElement>(); }
async Task<T> Read<T>(HttpResponseMessage response) { await Status(response, HttpStatusCode.OK); return (await response.Content.ReadFromJsonAsync<T>())!; }
async Task Status(HttpResponseMessage response, HttpStatusCode expected)
{
    if (response.StatusCode != expected) throw new Exception($"Expected {expected}, got {response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
}
void Assert(bool condition, string message) { if (!condition) throw new Exception(message); }
void Pass(string message) { checks++; Console.WriteLine("PASS " + message); }
