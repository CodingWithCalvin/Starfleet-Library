using System.Net;
using System.Net.Http.Json;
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
var localLibrary = "Data Source=" + Path.Combine(root, "library.db");
var archivedMembers = await MemberChecks.PrepareArchivedImports(localLibrary);
var browserTests = args.Contains("--browser");
var mailbox = new TestMailbox();
var coverLookup = new IsbnCoverFixture();
await using var factory = new WebApplicationFactory<CatalogService>().WithWebHostBuilder(builder =>
{
    builder.UseContentRoot(serverRoot);
    builder.ConfigureServices(services =>
    {
        services.AddSingleton<IAccountEmailSender>(mailbox);
        services.AddHttpClient("gravatar").ConfigurePrimaryHttpMessageHandler(() => new GravatarFixture());
        services.AddHttpClient("titleLookup").ConfigurePrimaryHttpMessageHandler(() => new TitleLookupFixture());
        services.AddHttpClient("coverLookup").ConfigurePrimaryHttpMessageHandler(() => coverLookup);
        foreach (var name in new[] { "openLibraryIsbn", "publisherIsbn", "googleBooksIsbn" })
            services.AddHttpClient(name).ConfigurePrimaryHttpMessageHandler(() => new ScannerIsbnHandler());
        services.AddDataProtection().PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(root, "keys")));
        if (browserTests)
            services.PostConfigure<CookieAuthenticationOptions>(AccountAuthentication.Cookie,
                options => options.Cookie.SecurePolicy = Microsoft.AspNetCore.Http.CookieSecurePolicy.SameAsRequest);
    });
    builder.UseEnvironment("Testing");
    builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
    {
        ["ConnectionStrings:LocalLibrary"] = localLibrary,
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
    foreach (var name in new[] { "John Vornholt", "Fixture Writer, Jr.", "Second Author", "Fixture Writer", "Fixture Author",
            "Pamela Sargent", "George Zebrowski", "Trek Fixture Editor" })
    {
        using var created = await clients[2].PostAsJsonAsync("/api/catalog/authors", new { name });
        created.EnsureSuccessStatusCode();
    }
    await CatalogCreditMaintenanceChecks.Run();
    Pass("catalog maintenance previews, audits verified credit changes, and preserves pending reviews and private records");
    await Status(await anonymous.GetAsync("/api/collection"), HttpStatusCode.Unauthorized);
    await Status(await anonymous.PostAsJsonAsync("/api/collection", new CollectionCopy()), HttpStatusCode.Unauthorized);
    Pass("anonymous requests cannot access personal collections");
    await using (var scope = factory.Services.CreateAsyncScope())
        await CatalogWorkbookChecks.Run(scope.ServiceProvider.GetRequiredService<LibraryDatabase>(), anonymous, clients[1],
            members[1].Id, clients[4], clients[5]);
    Pass("catalog workbooks require administrator access, preserve private copies, and queue distinct versioned proposals for review");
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
    await Status(await CoverChecks.Image(anonymous, coverId), HttpStatusCode.NotFound);
    await Status(await CoverChecks.Image(clients[1], coverId), HttpStatusCode.NotFound);
    await Status(await CoverChecks.Image(clients[0], coverId), HttpStatusCode.OK);
    Pass("browser assets load and unpublished cover uploads remain private");
    var metadata = new EditionMetadata { Title = "The Genesis Wave, Book One", Authors = "John Vornholt", Publisher = "Pocket Books", Isbn = "067104723X",
        Format = BookFormat.Paperback, Series = TrekSeries.NextGeneration, PageCount = 300, CoverAssetId = coverId,
        OfficialSourceUrl = "https://www.simonandschuster.com/books/test-reference", EligibilityNotes = "Fixture: official Star Trek publication evidence." };
    Assert(metadata.ValidationError is null, metadata.ValidationError ?? "");
    var invalidSource = metadata with { OfficialSourceUrl = "http://example.org/edition" };
    await FieldError(await clients[0].PostAsJsonAsync("/api/proposals", new CatalogEndpoints.Submission(invalidSource, null, 0, null, null)),
        HttpStatusCode.BadRequest, "officialSourceUrl");
    await FieldError(await clients[0].GetAsync("/api/lookup/1234"), HttpStatusCode.BadRequest, "isbn");
    Assert((metadata with { EligibilityNotes = new string('a', 4001) }).ValidationError is not null, "Oversized source notes were accepted");
    foreach (var arc in new[] { "avatar", "unknown-arc" })
        await FieldError(await clients[0].PostAsJsonAsync("/api/proposals",
            new CatalogEndpoints.Submission(metadata with { StoryArcId = arc }, null, 0, null, null)), HttpStatusCode.BadRequest, "storyArcId");
    var proposal = await Submit(clients[0], metadata);
    await FieldError(await clients[0].PostAsJsonAsync("/api/proposals", new CatalogEndpoints.Submission(metadata, null, 0, null, null)),
        HttpStatusCode.Conflict, "isbn");
    await Status(await CoverChecks.Image(clients[1], coverId), HttpStatusCode.OK);
    await Status(await CoverChecks.Image(anonymous, coverId), HttpStatusCode.NotFound);
    var proposalId = proposal.GetProperty("id").GetGuid(); var editionId = proposal.GetProperty("editionId").GetGuid();
    var copy = new CollectionCopy { EditionId = editionId, Notes = "Private notes", Rating = 4, CurrentPage = 100 };
    await Status(await clients[0].PostAsJsonAsync("/api/collection", copy), HttpStatusCode.Conflict);
    await Status(await Review(clients[0], proposalId), HttpStatusCode.Forbidden);
    await FieldError(await clients[1].PostAsJsonAsync($"/api/proposals/{proposalId}/review", new CatalogEndpoints.ReviewRequest(true, false, true, "")),
        HttpStatusCode.BadRequest, "confirmsLicense");
    Pass("pending definitions, self-approval and unconfirmed license evidence are rejected");
    await Status(await Review(clients[1], proposalId), HttpStatusCode.OK);
    await Status(await Review(clients[1], proposalId), HttpStatusCode.OK);
    await Status(await Review(clients[2], proposalId), HttpStatusCode.OK);
    await Status(await clients[0].PostAsJsonAsync("/api/collection", copy), HttpStatusCode.Conflict);
    await Status(await Review(clients[3], proposalId), HttpStatusCode.OK);
    using var publicCover = await CoverChecks.Image(anonymous, coverId);
    await Status(publicCover, HttpStatusCode.OK);
    Assert(publicCover.Content.Headers.ContentType?.MediaType == "image/jpeg", "Approved cover was not normalized to JPEG");
    CoverChecks.CheckImageHeaders(publicCover);
    await Status(await CoverChecks.Image(anonymous, coverId, legacy: true), HttpStatusCode.OK);
    await CoverChecks.CheckDirectAccess(anonymous, coverId);
    await Status(await clients[4].PostAsJsonAsync($"/api/admin/definitions/{editionId}/availability", new ModerationEndpoints.Availability(true, "Check public cover withdrawal.")), HttpStatusCode.NoContent);
    await Status(await CoverChecks.Image(anonymous, coverId), HttpStatusCode.NotFound);
    await Status(await clients[4].PostAsJsonAsync($"/api/admin/definitions/{editionId}/availability", new ModerationEndpoints.Availability(false, "Restore verified cover.")), HttpStatusCode.NoContent);
    await Status(await CoverChecks.Image(anonymous, coverId), HttpStatusCode.OK);
    Pass("published covers load as first-party images and withdrawal revokes public image access");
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
    var correction = JsonSerializer.SerializeToNode(new CatalogEndpoints.Submission(changed, editionId, 1, null, null), CatalogService.Json)!;
    correction["metadata"]!.AsObject().Remove("eligibilityNotes");
    correction["metadata"]!.AsObject().Remove("officialSourceUrl");
    var update = await Json(await clients[0].PostAsJsonAsync("/api/proposals", correction));
    var stale = await Submit(clients[1], metadata with { Title = "Stale title" }, editionId, 1);
    foreach (var client in clients.Skip(1).Take(3)) await Status(await Review(client, update.GetProperty("id").GetGuid()), HttpStatusCode.OK);
    await Status(await Review(clients[2], stale.GetProperty("id").GetGuid()), HttpStatusCode.Conflict);
    var updated = await Json(await clients[0].GetAsync("/api/collection"));
    Assert(updated.GetProperty("editions")[0].GetProperty("metadata").GetProperty("title").GetString() == changed.Title, "Approved metadata did not flow to copies");
    Assert(updated.GetProperty("editions")[0].GetProperty("metadata").GetProperty("eligibilityNotes").GetString() == metadata.EligibilityNotes,
        "Correcting an unrelated field removed the existing source note");
    Assert(updated.GetProperty("editions")[0].GetProperty("metadata").GetProperty("officialSourceUrl").GetString() == metadata.OfficialSourceUrl,
        "Correcting an unrelated field removed the existing publisher link");
    foreach (var (client, route, list) in new[] { (anonymous, "/api/catalog", "editions"), (clients[4], "/api/admin/definitions", "items") })
    {
        foreach (var query in new[] { "GENESIS WAVE — BOOK ONE", "Genesis.Wave,BookOne", "génesiswavebookone", "0-671-04723-X" })
        {
            var found = await Json(await client.GetAsync($"{route}?q={Uri.EscapeDataString(query)}"));
            Assert(found.GetProperty("total").GetInt32() == 1 && found.GetProperty(list)[0].GetProperty("id").GetGuid() == editionId, $"Search missed {query} in {route}");
        }
        var symbols = await Json(await client.GetAsync($"{route}?q={Uri.EscapeDataString("—.,/")}"));
        Assert(symbols.GetProperty("total").GetInt32() == 0, $"Punctuation alone listed books in {route}");
        var nextPage = await Json(await client.GetAsync($"{route}?q=genesis-wave&skip=1"));
        Assert(nextPage.GetProperty("total").GetInt32() == 1 && nextPage.GetProperty(list).GetArrayLength() == 0, $"Search pagination was inconsistent in {route}");
    }
    Pass("catalog and administration searches ignore punctuation, accents and case and accept equivalent ISBNs");
    Assert(updated.GetProperty("copies")[0].GetProperty("notes").GetString() == copy.Notes && updated.GetProperty("copies").GetArrayLength() == 2, "Curation changed personal data or copy count");
    await Status(await clients[0].PostAsJsonAsync("/api/collection", saved with { Notes = "Updated personal note" }), HttpStatusCode.OK);
    Pass("approved metadata flows to collections without rewriting notes, progress or duplicate counts");
    var pending = await Submit(clients[0], changed with { Title = "First draft", OfficialSourceUrl = "   ", EligibilityNotes = "   " }, editionId, 2);
    await Status(await Review(clients[1], pending.GetProperty("id").GetGuid()), HttpStatusCode.OK);
    var replacement = await Submit(clients[0], changed with { Title = "Replacement draft", OfficialSourceUrl = null, EligibilityNotes = null }, editionId, 2, pending.GetProperty("id").GetGuid());
    await Status(await Review(clients[2], pending.GetProperty("id").GetGuid()), HttpStatusCode.Conflict);
    var queue = await Json(await clients[0].GetAsync("/api/proposals?mine=true"));
    var replacedDraft = queue.EnumerateArray().Single(p => p.GetProperty("id").GetGuid() == replacement.GetProperty("id").GetGuid());
    Assert(replacedDraft.GetProperty("approvals").GetInt32() == 0, "Replacement inherited votes");
    Assert(replacedDraft.GetProperty("metadata").GetProperty("eligibilityNotes").GetString() == "",
        "Replacing a pending draft restored its explicitly cleared source note");
    Assert(replacedDraft.GetProperty("metadata").GetProperty("officialSourceUrl").GetString() == "",
        "Replacing a pending draft restored its explicitly cleared publisher link");
    await Status(await clients[0].PostAsJsonAsync("/api/proposals", new CatalogEndpoints.Submission(changed with { Format = BookFormat.Ebook }, editionId, 2, null, null)), HttpStatusCode.BadRequest);
    Pass("replacements start with zero votes; curation cannot convert print editions into ebooks");
    await Status(await clients[0].PostAsync("/api/bootstrap", null), HttpStatusCode.Forbidden);
    var batch = await Json(await clients[4].PostAsync("/api/bootstrap", null));
    var batchId = batch.GetProperty("id").GetGuid();
    var queuedSeed = SpreadsheetChecks.Workbook(["Title","Author","Format","Notes"], [metadata.Title, metadata.Authors, "ebook", "Bootstrap spreadsheet delivery"]);
    var seedUpload = await Json(await clients[1].PostAsync("/api/spreadsheet-imports/", new ByteArrayContent(queuedSeed)));
    Assert(seedUpload.GetProperty("queued").GetInt32() == 1, "Unknown spreadsheet entry did not wait for validation");
    var sharedWork = (await Json(await anonymous.GetAsync($"/api/catalog/{editionId}"))).GetProperty("workId").GetGuid();
    var seed = await Submit(clients[4], metadata with { Isbn = "", Format = BookFormat.Ebook, PublisherIdentifier = "Initial licensed publication 1", EligibilityNotes = null }, workId: sharedWork);
    var seedId = seed.GetProperty("id").GetGuid();
    var linkedProposal = await Json(await clients[1].GetAsync($"/api/proposals/{seedId}"));
    Assert(linkedProposal.GetProperty("metadata").GetProperty("eligibilityNotes").GetString() == "", "Source-only submission did not produce an empty note");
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
    await Status(await clients[4].GetAsync("/api/admin/members"), HttpStatusCode.OK);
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
    Assert(history.EnumerateArray().All(h => h.GetProperty("approvalSource").GetString() == "community" && !h.GetProperty("initialImport").GetBoolean()),
        "Existing peer-reviewed publications must keep their community attribution.");
    var initialHistory = await Json(await anonymous.GetAsync($"/api/catalog/{seed.GetProperty("editionId").GetGuid()}/history"));
    var initialVersion = initialHistory.EnumerateArray().Single();
    Assert(initialVersion.GetProperty("approvalSource").GetString() == "initialImport" && initialVersion.GetProperty("initialImport").GetBoolean(),
        "The original catalog import must retain its distinct approval source.");
    await Status(await clients[4].PostAsJsonAsync($"/api/admin/proposals/{remainingId}/reject", new ModerationEndpoints.Decision("Missing official publication evidence.")), HttpStatusCode.NoContent);
    await Status(await Review(clients[2], remainingId), HttpStatusCode.Conflict);
    await Status(await clients[5].PostAsJsonAsync($"/api/admin/members/{members[5].Id}", new ModerationEndpoints.MemberAccess(false, true, "Attempt to disable owner")), HttpStatusCode.Conflict);
    Pass("catalog history, reports and administrator decisions preserve private copies and enforce roles");
    await SpreadsheetChecks.Run(clients, anonymous, changed, editionId);
    Pass("spreadsheet imports deliver approved copies and privately release queued requests after publication");
    await using (var scope = factory.Services.CreateAsyncScope())
        await AdminApprovalChecks.Run(scope.ServiceProvider.GetRequiredService<LibraryDatabase>(), anonymous, clients, members, metadata);
    Pass("administrator approval publishes verified revisions, releases queued copies, and records the decision separately from peer votes");
    var conditionClient = clients[2];
    var legacyCopy = new CollectionCopy { EditionId = editionId, Revision = 1, Notes = "Original inscription" };
    var legacyData = JsonSerializer.SerializeToNode(legacyCopy, CatalogService.Json)!.AsObject();
    legacyData.Remove("condition");
    await using (var scope = factory.Services.CreateAsyncScope())
    {
        var db = scope.ServiceProvider.GetRequiredService<LibraryDatabase>();
        db.Copies.Add(new PersonalCopy { Id = legacyCopy.Id, MemberId = members[2].Id, EditionId = editionId, Revision = 1, Data = legacyData.ToJsonString() });
        await db.SaveChangesAsync();
    }
    var legacyShelf = await Json(await conditionClient.GetAsync("/api/collection"));
    var oldEntry = legacyShelf.GetProperty("copies").EnumerateArray().Single(c => c.GetProperty("id").GetGuid() == legacyCopy.Id);
    Assert(oldEntry.GetProperty("condition").ValueKind == JsonValueKind.Null, "An existing copy was assigned an invented grade.");
    var graded = await Read<CollectionCopy>(await conditionClient.PostAsJsonAsync("/api/collection", legacyCopy with { Condition = CopyCondition.Poor }));
    var secondCopy = await Read<CollectionCopy>(await conditionClient.PostAsJsonAsync("/api/collection", new CollectionCopy { EditionId = editionId, Condition = CopyCondition.Mint }));
    legacyData["revision"] = graded.Revision;
    legacyData["notes"] = "Edit from an older client";
    var retained = await Read<CollectionCopy>(await conditionClient.PostAsJsonAsync("/api/collection", legacyData));
    Assert(retained.Condition == CopyCondition.Poor && retained.Notes == legacyData["notes"]!.GetValue<string>(), "A legacy update lost the condition.");
    await Status(await conditionClient.PostAsJsonAsync("/api/collection", graded with { Condition = CopyCondition.Good }), HttpStatusCode.Conflict);
    var cleared = await Read<CollectionCopy>(await conditionClient.PostAsJsonAsync("/api/collection", retained with { Condition = null }));
    Assert(cleared.Condition is null, "An explicit null did not clear the condition.");
    var shelf = (await Json(await conditionClient.GetAsync("/api/collection"))).GetProperty("copies").Deserialize<CollectionCopy[]>(CatalogService.Json)!;
    Assert(shelf.Single(c => c.Id == secondCopy.Id).Condition == CopyCondition.Mint, "Editing one copy affected another copy of the same edition.");
    var moved = await Read<CollectionCopy>(await conditionClient.PostAsJsonAsync("/api/collection", secondCopy with { Ownership = OwnershipStatus.Wishlist }));
    Assert(moved.Condition is null, "A wishlist entry retained a physical copy grade.");
    foreach (var invalidGrade in new[] {
        new CollectionCopy { EditionId = editionId, Condition = (CopyCondition)6 },
        new CollectionCopy { EditionId = editionId, Condition = CopyCondition.Good, Ownership = OwnershipStatus.Wishlist },
        new CollectionCopy { EditionId = seed.GetProperty("editionId").GetGuid(), Condition = CopyCondition.Good } })
        await FieldError(await conditionClient.PostAsJsonAsync("/api/collection", invalidGrade), HttpStatusCode.BadRequest, "condition");
    Pass("physical condition is optional, isolated per copy, and preserved across older client edits");
    await SharingChecks.Run(anonymous, clients[6], members[6], clients[7], members[7], clients[4], editionId, seed.GetProperty("editionId").GetGuid(), coverId);
    Pass("friend consent, public link revocation and privacy of shared copies");
    await using (var scope = factory.Services.CreateAsyncScope())
        await SharingChecks.PublicFriendship(scope.ServiceProvider.GetRequiredService<LibraryDatabase>(), anonymous, clients[6], members[6].Id, clients[7]);
    Pass("public collections can receive friend requests by handle or link, subject to visibility and mutual consent");
    await using (var scope = factory.Services.CreateAsyncScope())
        await ScannerChecks.Run(scope.ServiceProvider.GetRequiredService<LibraryDatabase>(), anonymous, clients[2], members[2].Id, clients[4]);
    Pass("barcode lookups distinguish exact copies, linked formats and comic issues while isolating member shelves");
    if (!browserTests)
    {
        // An unpublished proposal from before the membership check has no approved pair to preserve.
        await using (var arcScope = factory.Services.CreateAsyncScope())
        {
            var db = arcScope.ServiceProvider.GetRequiredService<LibraryDatabase>();
            var legacy = new EditionMetadata { Title = "Legacy pending arc", PublisherIdentifier = "ARC-PENDING",
                Publisher = "Pocket Books", Series = TrekSeries.Voyager, StoryArcId = "avatar" };
            var work = new Work { Title = legacy.Title };
            var definition = new Definition { WorkId = work.Id, Title = legacy.Title };
            var draft = new Proposal { EditionId = definition.Id, SubmitterId = members[3].Id, Metadata = JsonSerializer.Serialize(legacy, CatalogService.Json) };
            db.AddRange(work, definition, draft);
            await db.SaveChangesAsync();

            await FieldError(await clients[3].PostAsJsonAsync("/api/proposals", new CatalogEndpoints.Submission(
                legacy with { PageCount = 240 }, definition.Id, 0, null, draft.Id)), HttpStatusCode.BadRequest, "storyArcId");
            await FieldError(await clients[5].PostAsJsonAsync($"/api/admin/proposals/{draft.Id}/approve", new AdminApproval()),
                HttpStatusCode.BadRequest, "storyArcId");
            await Status(await anonymous.GetAsync($"/api/catalog/{definition.Id}"), HttpStatusCode.NotFound);
        }
        Pass("unpublished legacy arc assignments must match the series before replacement or approval");
        await using (var snapshotScope = factory.Services.CreateAsyncScope())
            await ProposalBaseChecks.Run(snapshotScope.ServiceProvider.GetRequiredService<LibraryDatabase>(), clients[3], anonymous, members[3].Id, members[5].Id);
        Pass("signed revision details preserve exact base metadata across publications and unknown legacy history");
        await using var linkScope = factory.Services.CreateAsyncScope();
        await EditionLinkChecks.Run(linkScope.ServiceProvider.GetRequiredService<LibraryDatabase>(), anonymous, clients);
        Pass("reviewed edition links preserve exact ISBNs and copies, and surface other owned formats after approval");
        await FeaturedCoverChecks.Run(linkScope.ServiceProvider.GetRequiredService<LibraryDatabase>(), anonymous, clients);
        Pass("reviewed cover choices preserve edition artwork, handle unowned formats and reject stale proposals");
        await TitleLookupChecks.Run(anonymous, clients[7]);
        Pass("title lookup finds and ranks external editions, handles missing sources, and requires a signed-in member");
        await IsbnCoverChecks.Run(anonymous, clients[7], coverLookup);
        Pass("ISBN cover lookup follows artwork redirects, falls back by edition and distinguishes outages from missing covers");
        await IsbnCoverChecks.Publisher(clients[7], coverLookup);
        Pass("publisher cover search returns high-resolution artwork and source for the exact edition");
        var coverMember = new Member { DisplayName = "ISBN cover selector" };
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<LibraryDatabase>();
            db.Members.Add(coverMember);
            await db.SaveChangesAsync();
        }
        using var coverClient = await SignIn(coverMember);
        await IsbnCoverChecks.Choices(anonymous, coverClient, clients[7], coverLookup);
        Pass("exact ISBN cover choices protect private previews, deduplicate artwork, bound results and distinguish partial outages");
        await IsbnCoverChecks.Combined(anonymous, coverClient, coverLookup);
        Pass("combined cover search ranks ISBN and title matches, preserves work context and deduplicates concurrent searches");
    }
    using var secondSession = await SignIn(members[0]);
    await Status(await clients[0].PostAsync("/api/account/revoke-all", null), HttpStatusCode.NoContent);
    await Status(await clients[0].GetAsync("/api/collection"), HttpStatusCode.Unauthorized);
    await Status(await secondSession.GetAsync("/api/collection"), HttpStatusCode.Unauthorized);
    Pass("signing out everywhere revokes each browser session for that member");
    var loginFixture = await PasswordChecks.Run(Client, mailbox, clients[5], members[5].Id);
    Pass("email verification, password recovery, session revocation and existing owner enrollment");
    await using (var scope = factory.Services.CreateAsyncScope())
        await ProfileChecks.Run(scope.ServiceProvider.GetRequiredService<LibraryDatabase>(), SignIn, anonymous, clients[6]);
    Pass("profile edits stay private and avatar uploads, Gravatar and removal honor account boundaries");
    await using (var scope = factory.Services.CreateAsyncScope())
        await CollectionProfileChecks.Run(scope.ServiceProvider.GetRequiredService<LibraryDatabase>(), SignIn, anonymous, clients[1]);
    Pass("shared collection profile fields and pictures respect consent, friendship and public link revocation");
    await using (var scope = factory.Services.CreateAsyncScope())
        await CollectionPreviewChecks.Run(scope.ServiceProvider.GetRequiredService<LibraryDatabase>(), SignIn, anonymous, editionId, seed.GetProperty("editionId").GetGuid());
    Pass("public share links provide crawler-ready preview cards and remove access when the shelf goes private");
    await using (var scope = factory.Services.CreateAsyncScope())
        await MemberChecks.Run(scope.ServiceProvider.GetRequiredService<LibraryDatabase>(), SignIn, anonymous, clients, members, coverId);
    Pass("member directory permissions, owner deletion and preservation of shared catalog contributions");
    await using (var scope = factory.Services.CreateAsyncScope())
        await MemberChecks.CheckSelfDeletion(scope.ServiceProvider.GetRequiredService<LibraryDatabase>(), SignIn, anonymous, members[1]);
    Pass("self-deletion confirms the current password, removes both shelves, revokes sessions and keeps shared books");
    await using (var scope = factory.Services.CreateAsyncScope())
        await MemberChecks.CheckArchivedImports(scope.ServiceProvider.GetRequiredService<LibraryDatabase>(), clients[5], archivedMembers);
    Pass("upgraded databases delete only the selected member's archived import and selections");
    if (!browserTests)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        await IncompleteCatalogChecks.Run(scope.ServiceProvider.GetRequiredService<LibraryDatabase>(), anonymous, clients[2], clients[5], coverId);
        Pass("incomplete metadata lists approved editions by applicable fields and tracks corrections through publication");
    }
    if (!browserTests)
    {
        await using (var referenceScope = factory.Services.CreateAsyncScope())
            await ReferenceDirectoryChecks.Run(anonymous, clients[3], clients[4],
                referenceScope.ServiceProvider.GetRequiredService<LibraryDatabase>());
        Pass("the series and arc directory preserves reference data and protects assignments on approved and pending editions");
        await AuthorDirectoryChecks.Run(anonymous, clients[3], clients[5]);
        await using var authorScope = factory.Services.CreateAsyncScope();
        await AuthorDirectoryChecks.Backfill(authorScope.ServiceProvider.GetRequiredService<LibraryDatabase>(), clients[3]);
        Pass("author selection reuses identities and publishes ordered credits to catalog search only after review");
        await using var shoppingScope = factory.Services.CreateAsyncScope();
        await ShoppingCatalogChecks.Run(shoppingScope.ServiceProvider.GetRequiredService<LibraryDatabase>(), anonymous, clients[3], members[3].Id, coverId);
        Pass("the shopping catalog includes every approved edition with reviewed covers and omits drafts and withdrawals");
        await using var reviewScope = factory.Services.CreateAsyncScope();
        await ReviewCountChecks.Run(reviewScope.ServiceProvider.GetRequiredService<LibraryDatabase>(), anonymous, SignIn);
        Pass("review counts combine eligible submissions and unique queued spreadsheet entries across every page");
    }
    Console.WriteLine($"{checks}/{checks} server checks passed.");
    if (browserTests)
    {
        coverLookup.Respond = IsbnCoverChecks.OfficialEbook;
        static string SessionCookie(HttpClient client) => client.DefaultRequestHeaders.GetValues("Cookie").Single().Split(';', StringSplitOptions.TrimEntries)
            .Single(pair => pair.StartsWith("Starfleet.Session=", StringComparison.Ordinal))["Starfleet.Session=".Length..];
        var cookie = SessionCookie(clients[5]);
        var shopper = new Member { DisplayName = "Bookstore reader" };
        var titleLookupMember = new Member { DisplayName = "Title lookup contributor" };
        var editionAdmin = new Member { DisplayName = "Edition link reviewer", IsAdmin = true };
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<LibraryDatabase>();
            var directoryReader = new Member { DisplayName = "Directory test reader" };
            db.Members.AddRange(shopper, directoryReader, titleLookupMember, editionAdmin);
            db.PasswordAccounts.Add(new PasswordAccount { MemberId = directoryReader.Id, Email = "directory.reader@example.test" });
            await db.SaveChangesAsync();
        }
        using var titleLookupClient = await SignIn(titleLookupMember);
        using var editionAdminClient = await SignIn(editionAdmin);
        using var shoppingClient = await SignIn(shopper);
        await Status(await shoppingClient.PostAsJsonAsync("/api/collection", new CollectionCopy { EditionId = editionId, Ownership = OwnershipStatus.Wishlist }), HttpStatusCode.OK);
        await Status(await shoppingClient.PostAsJsonAsync("/api/collection", new CollectionCopy { EditionId = seed.GetProperty("editionId").GetGuid() }), HttpStatusCode.OK);
        using var signupClient = Client();
        var signupToken = await PasswordChecks.PrepareBrowserSignup(signupClient, mailbox);
        var profileSignups = new Dictionary<string, string>();
        var collectionProfileCookies = new Dictionary<string, string>();
        foreach (var engine in new[] { "chromium", "firefox", "webkit" })
        {
            profileSignups[engine] = await PasswordChecks.PrepareBrowserSignup(signupClient, mailbox, $"profile-{engine}@example.test");
            var reader = new Member { DisplayName = "Collection profile reader" };
            await using var scope = factory.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<LibraryDatabase>();
            db.Members.Add(reader);
            await db.SaveChangesAsync();
            using var session = await SignIn(reader);
            await Status(await session.PostAsJsonAsync("/api/collection", new CollectionCopy { EditionId = editionId }), HttpStatusCode.OK);
            collectionProfileCookies[engine] = SessionCookie(session);
        }
        var fixture = Path.Combine(checkout!.FullName, "work", "browser-fixture.json"); Directory.CreateDirectory(Path.GetDirectoryName(fixture)!);
        var importWorkbook = Convert.ToBase64String(SpreadsheetChecks.Workbook(["ISBN","Title","Author"], [metadata.Isbn,"",""],
            ["","Browser spreadsheet candidate","Fixture Author"], ["","Browser off-topic candidate","Fixture Author"]));
        await File.WriteAllTextAsync(fixture, JsonSerializer.Serialize(new { cookie, signupToken, profileSignups, collectionProfileCookies, loginEmail = loginFixture.Email, loginPassword = loginFixture.Password, editionId, coverId, proposalId = replacement.GetProperty("id").GetGuid(), importWorkbook,
            titleLookupCookie = SessionCookie(titleLookupClient), editionAdminCookie = SessionCookie(editionAdminClient), sharingOwnerCookie = SessionCookie(clients[6]), sharingFriendCookie = SessionCookie(clients[7]), scannerCookie = SessionCookie(shoppingClient) }));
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
async Task FieldError(HttpResponseMessage response, HttpStatusCode expected, string field)
{
    await Status(response, expected);
    var error = await response.Content.ReadFromJsonAsync<JsonElement>();
    Assert(error.GetProperty("field").GetString() == field && !string.IsNullOrEmpty(error.GetProperty("error").GetString()),
        $"Missing message or incorrect field for {field}.");
}
void Assert(bool condition, string message) { if (!condition) throw new Exception(message); }
void Pass(string message) { checks++; Console.WriteLine("PASS " + message); }
