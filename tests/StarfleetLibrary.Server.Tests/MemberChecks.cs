using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using StarfleetLibrary.Core;
using StarfleetLibrary.Server.Data;

namespace StarfleetLibrary.Server.Tests;

internal static class MemberChecks
{
    private const string Directory = "/api/admin/members";
    private const string Email = "retiring.reader@example.test";

    public static async Task<(Member Target, Member Other)> PrepareArchivedImports(string connectionString)
    {
        var options = new DbContextOptionsBuilder<LibraryDatabase>().UseSqlite(connectionString).Options;
        await using var db = new LibraryDatabase(options);
        await db.Database.EnsureCreatedAsync();
        var target = new Member { DisplayName = "Archive deletion fixture" };
        var other = new Member { DisplayName = "Archive retention fixture" };
        var work = new Work { Title = "Archived edition fixture" };
        var edition = new Definition { WorkId = work.Id, Title = work.Title };
        db.Members.AddRange(target, other);
        db.Works.Add(work);
        db.Definitions.Add(edition);
        await db.SaveChangesAsync();
        await db.Database.ExecuteSqlRawAsync("""
            ALTER TABLE Members DROP COLUMN IsHistoricalContributor;
            DROP TABLE MemberProfiles;
            CREATE TABLE Imports (
                Id TEXT PRIMARY KEY, MemberId TEXT NOT NULL REFERENCES Members(Id) ON DELETE RESTRICT,
                Fingerprint TEXT NOT NULL, CatalogJson TEXT NOT NULL, CoversJson TEXT NOT NULL, CreatedAt INTEGER NOT NULL);
            CREATE TABLE ImportSelections (
                ImportId TEXT NOT NULL REFERENCES Imports(Id) ON DELETE RESTRICT, SourceId TEXT NOT NULL,
                EditionId TEXT NOT NULL REFERENCES Definitions(Id) ON DELETE RESTRICT, PRIMARY KEY (ImportId, SourceId));
            """);
        foreach (var member in new[] { target, other })
        {
            var import = Guid.NewGuid();
            await db.Database.ExecuteSqlAsync($"INSERT INTO Imports (Id, MemberId, Fingerprint, CatalogJson, CoversJson, CreatedAt) VALUES ({import}, {member.Id}, 'fixture', '[]', '[]', 0)");
            await db.Database.ExecuteSqlAsync($"INSERT INTO ImportSelections (ImportId, SourceId, EditionId) VALUES ({import}, {Guid.NewGuid()}, {edition.Id})");
        }
        return (target, other);
    }

    public static async Task CheckArchivedImports(LibraryDatabase db, HttpClient owner, (Member Target, Member Other) members)
    {
        var imports = db.Database.SqlQueryRaw<Guid>("SELECT MemberId AS Value FROM Imports");
        var selections = db.Database.SqlQueryRaw<Guid>("SELECT i.MemberId AS Value FROM ImportSelections s JOIN Imports i ON i.Id=s.ImportId");
        var before = new HashSet<Guid> { members.Target.Id, members.Other.Id };
        Check(before.SetEquals(await imports.ToListAsync()) && before.SetEquals(await selections.ToListAsync()),
            "Upgrading the database changed existing members' archived imports.");
        await Expect(Delete(owner, members.Target.Id, members.Target.DisplayName), HttpStatusCode.NoContent);
        Check(await imports.SingleAsync() == members.Other.Id && await selections.SingleAsync() == members.Other.Id
            && await db.Database.SqlQueryRaw<int>("SELECT COUNT(*) AS Value FROM ImportSelections").SingleAsync() == 1,
            "Deleting a member left an archived import behind or changed another member's archived selections.");
    }

    public static async Task Run(LibraryDatabase db, Func<Member, Task<HttpClient>> signIn, HttpClient visitor,
        IReadOnlyList<HttpClient> sessions, IReadOnlyList<Member> members, string coverId)
    {
        var admin = sessions[4];
        var owner = sessions[5];
        var reader = new Member { DisplayName = "Retiring reader" };
        var otherVoter = new Member { DisplayName = "Retiring reviewer", Suspended = true };
        var collector = new Member { DisplayName = "Fellow collector" };
        db.Members.AddRange(reader, otherVoter, collector);
        db.PasswordAccounts.Add(new() { MemberId = reader.Id, Email = Email });
        await CheckDirectory(db, owner, admin, sessions[1], visitor, reader);

        var work = new Work { Title = "Member administration fixture" };
        var metadata = JsonSerializer.Serialize(new EditionMetadata { Title = work.Title, Authors = "Fixture author", CoverAssetId = coverId }, CatalogService.Json);
        var edition = new Definition { WorkId = work.Id, Title = work.Title, Version = 2, CoverAssetId = coverId, ApprovedMetadata = metadata };
        var original = new Proposal { EditionId = edition.Id, SubmitterId = reader.Id, BaseVersion = 0, State = ReviewState.Approved, Metadata = metadata };
        var correction = new Proposal { EditionId = edition.Id, SubmitterId = collector.Id, BaseVersion = 1, State = ReviewState.Approved, Metadata = metadata };
        db.Works.Add(work);
        db.Definitions.Add(edition);
        var pending = new Proposal { EditionId = edition.Id, SubmitterId = collector.Id, BaseVersion = 2, State = ReviewState.Pending, Metadata = metadata };
        db.Proposals.AddRange(original, correction, pending);
        foreach (var voter in new[] { reader, otherVoter, members[1] })
            db.Reviews.Add(new() { ProposalId = correction.Id, MemberId = voter.Id, Approve = true });
        db.Reviews.Add(new() { ProposalId = pending.Id, MemberId = reader.Id, Approve = true });
        db.Reviews.Add(new() { ProposalId = pending.Id, MemberId = members[1].Id, Approve = true });
        var report = new CatalogReport { ReporterId = reader.Id, SubjectId = edition.Id, Reason = "Fixture report" };
        db.Reports.Add(report);
        var candidate = new SpreadsheetCandidate { Fingerprint = "member-deletion-fixture", Title = work.Title };
        db.SpreadsheetCandidates.Add(candidate);
        foreach (var member in new[] { reader, collector })
        {
            var copy = new CollectionCopy { EditionId = edition.Id, Notes = member.DisplayName + " private notes" };
            db.Copies.Add(new() { MemberId = member.Id, Id = copy.Id, EditionId = edition.Id, Data = JsonSerializer.Serialize(copy, CatalogService.Json), Revision = 1 });
            db.SpreadsheetCopies.Add(new() { MemberId = member.Id, SourceId = Guid.NewGuid(), CandidateId = candidate.Id, Notes = copy.Notes });
            db.ImportReceipts.Add(new() { MemberId = member.Id, SourceId = Guid.NewGuid(), EditionId = edition.Id, CopyId = copy.Id });
            db.CoverUploads.Add(new() { MemberId = member.Id, AssetId = coverId });
        }
        var token = Guid.NewGuid().ToString("N");
        db.SharingProfiles.Add(new() { MemberId = reader.Id, FriendCode = "dir-fixture", PublicHandle = "retiring-reader", PublicToken = token });
        db.Friendships.AddRange(
            new Friendship { FirstMemberId = reader.Id, SecondMemberId = collector.Id, Accepted = true },
            new Friendship { FirstMemberId = members[1].Id, SecondMemberId = reader.Id });
        db.Identities.Add(new() { MemberId = reader.Id, Provider = "fixture", Subject = "obsolete-identity" });
        db.EmailTickets.AddRange(
            new EmailTicket { Hash = "member-attached-ticket", Email = "enrollment@example.test", MemberId = reader.Id, Purpose = "enroll" },
            new EmailTicket { Hash = "member-unattached-ticket", Email = Email, Purpose = "signup" },
            new EmailTicket { Hash = "collector-ticket", Email = "collector@example.test", MemberId = collector.Id, Purpose = "reset" });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        using var formerSession = await signIn(reader);
        using var friend = await signIn(collector);
        var sharedAvatar = await CheckAvatarAttribution(formerSession, friend, sessions[1], admin, visitor, reader, edition.Id, correction.Id, token);
        await Expect(formerSession.GetAsync("/api/collection"), HttpStatusCode.OK);
        await Expect(visitor.GetAsync("/api/public/collections/" + token), HttpStatusCode.OK);
        await Expect(Delete(visitor, reader.Id, Email), HttpStatusCode.Unauthorized);
        await Expect(Delete(sessions[1], reader.Id, Email), HttpStatusCode.Forbidden);
        await Expect(Delete(admin, reader.Id, Email), HttpStatusCode.Forbidden);
        await Expect(Delete(owner, members[4].Id, members[4].DisplayName), HttpStatusCode.Conflict);
        await Expect(Delete(owner, members[5].Id, "legacy-owner@example.test"), HttpStatusCode.Conflict);
        await Expect(Delete(owner, reader.Id, Email, reason: ""), HttpStatusCode.BadRequest);
        await Expect(Delete(owner, reader.Id, ""), HttpStatusCode.BadRequest);
        await Expect(Delete(owner, reader.Id, reader.DisplayName), HttpStatusCode.Conflict);
        await Expect(formerSession.GetAsync("/api/collection"), HttpStatusCode.OK);

        await Expect(Delete(owner, reader.Id, Email), HttpStatusCode.NoContent);
        await Expect(Delete(owner, reader.Id, Email), HttpStatusCode.NotFound);
        await Expect(Delete(owner, otherVoter.Id, otherVoter.DisplayName), HttpStatusCode.NoContent);
        await Expect(formerSession.GetAsync("/api/collection"), HttpStatusCode.Unauthorized);
        await Expect(CoverChecks.ImageAt(visitor, sharedAvatar), HttpStatusCode.NotFound);
        await Expect(visitor.GetAsync("/api/public/collections/" + token), HttpStatusCode.NotFound);
        await Expect(visitor.GetAsync("/api/public/collections/by-handle/retiring-reader"), HttpStatusCode.NotFound);
        var matches = await owner.GetFromJsonAsync<JsonElement>(Directory + "?q=Retiring");
        Check(matches.GetProperty("total").GetInt32() == 0, "Deleted accounts are still listed in the member directory.");
        var historical = await owner.GetFromJsonAsync<JsonElement>(Directory + "?q=Deleted%20member");
        Check(historical.GetProperty("total").GetInt32() == 0, "Historical contributors appeared as member accounts.");
        Check(!await db.Members.IgnoreQueryFilters().AnyAsync(m => m.Id == reader.Id || m.Id == otherVoter.Id)
            && !await db.PasswordAccounts.AnyAsync(a => a.MemberId == reader.Id || a.Email == Email)
            && !await db.Identities.AnyAsync(i => i.MemberId == reader.Id)
            && !await db.EmailTickets.AnyAsync(t => t.MemberId == reader.Id || t.Email == Email)
            && await db.EmailTickets.AnyAsync(t => t.Hash == "collector-ticket"), "Deletion failed to isolate the account and sign-in records.");
        Check(!await db.Copies.AnyAsync(c => c.MemberId == reader.Id)
            && !await db.ImportReceipts.AnyAsync(r => r.MemberId == reader.Id)
            && !await db.SpreadsheetCopies.AnyAsync(c => c.MemberId == reader.Id)
            && !await db.SharingProfiles.AnyAsync(s => s.MemberId == reader.Id)
            && !await db.Friendships.AnyAsync(f => f.FirstMemberId == reader.Id || f.SecondMemberId == reader.Id)
            && !await db.CoverUploads.AnyAsync(c => c.MemberId == reader.Id), "Deleted member retained private records.");
        Check(await db.Copies.AnyAsync(c => c.MemberId == collector.Id && c.EditionId == edition.Id)
            && await db.SpreadsheetCopies.AnyAsync(c => c.MemberId == collector.Id && c.CandidateId == candidate.Id)
            && await db.ImportReceipts.AnyAsync(r => r.MemberId == collector.Id && r.EditionId == edition.Id)
            && await db.CoverUploads.AnyAsync(c => c.MemberId == collector.Id && c.AssetId == coverId),
            "Deletion changed a different collector's copies, import records or cover access.");
        var history = await visitor.GetFromJsonAsync<JsonElement>($"/api/catalog/{edition.Id}/history");
        Check(history.GetArrayLength() == 2 && history.EnumerateArray().Single(x => x.GetProperty("version").GetInt32() == 1)
            .GetProperty("contributor").GetString() == "Deleted member", "Published history lost its revision or exposed the deleted contributor.");
        await Expect(CoverChecks.Image(visitor, coverId), HttpStatusCode.OK);
        var voters = await db.Reviews.Where(r => r.ProposalId == correction.Id && r.Approve).Select(r => r.MemberId).ToListAsync();
        Check(voters.Distinct().Count() == 3 && voters.Contains(members[1].Id)
            && !voters.Contains(reader.Id) && !voters.Contains(otherVoter.Id), "Deletion lost, merged or misattributed a community approval.");
        var reviewed = await sessions[1].GetFromJsonAsync<JsonElement>($"/api/proposals/{correction.Id}");
        Check(reviewed.GetProperty("reviews").GetArrayLength() == 2, "Deleting a suspended reviewer altered the historical count of eligible votes.");
        Check(await db.Reviews.Where(r => r.ProposalId == pending.Id).Select(r => r.MemberId).SingleAsync() == members[1].Id,
            "A removed member's vote remained eligible on a pending correction.");
        Check(await db.Reports.AnyAsync(r => r.Id == report.Id && r.ReporterId != reader.Id)
            && await db.Audit.AnyAsync(a => a.Action == "member.deleted" && a.SubjectId == reader.Id && a.ActorId == members[5].Id),
            "Deletion lost the moderation report or its owner audit record.");
    }

    private static async Task<string> CheckAvatarAttribution(HttpClient reader, HttpClient friend, HttpClient pending,
        HttpClient admin, HttpClient visitor, Member author, Guid editionId, Guid correctionId, string token)
    {
        const string profile = "/api/account/profile";
        async Task<string?> DirectoryPhoto() => (await admin.GetFromJsonAsync<JsonElement>(Directory + "?q=Retiring"))
            .GetProperty("items").EnumerateArray().Single(m => m.GetProperty("id").GetGuid() == author.Id).GetProperty("avatarUrl").GetString();
        async Task<string?> FriendPhoto(HttpClient viewer) => (await viewer.GetFromJsonAsync<JsonElement>("/api/sharing"))
            .GetProperty("relationships").EnumerateArray().Single(m => m.GetProperty("displayName").GetString() == author.DisplayName)
            .GetProperty("avatarUrl").GetString();
        async Task<string?> HistoryPhoto(HttpClient viewer) => (await viewer.GetFromJsonAsync<JsonElement>($"/api/catalog/{editionId}/history"))
            .EnumerateArray().Single(r => r.GetProperty("version").GetInt32() == 1).GetProperty("avatarUrl").GetString();

        await Expect(reader.PutAsync(profile + "/avatar", new ByteArrayContent(ProfileChecks.Image())), HttpStatusCode.OK);
        Check((await HistoryPhoto(reader))?.StartsWith(profile + "/avatar?", StringComparison.Ordinal) == true &&
            await DirectoryPhoto() is null && await FriendPhoto(friend) is null && await HistoryPhoto(visitor) is null,
            "Private attribution must show the picture only to its owner.");
        await Expect(reader.PutAsJsonAsync(profile, new { author.DisplayName,
            collectionVisibility = new { bio = false, location = false, favoriteSeries = false, avatar = true } }), HttpStatusCode.OK);
        var shared = await HistoryPhoto(visitor) ?? throw new InvalidOperationException("Public contributor picture is missing.");
        Check(!shared.Contains(author.Id.ToString(), StringComparison.OrdinalIgnoreCase) && !shared.Contains(token) &&
            await DirectoryPhoto() == shared && await FriendPhoto(pending) == shared, "Authorized identities did not share a safe avatar URL.");
        var reviews = (await friend.GetFromJsonAsync<JsonElement>($"/api/proposals/{correctionId}")).GetProperty("reviews");
        Check(reviews.EnumerateArray().Single(r => r.GetProperty("memberId").GetGuid() == author.Id).GetProperty("avatarUrl").GetString() == shared,
            "A review from a friend did not carry their picture.");
        using (var image = await CoverChecks.ImageAt(visitor, shared))
        {
            image.EnsureSuccessStatusCode();
            CoverChecks.CheckImageHeaders(image);
            Check(image.Content.Headers.ContentType?.MediaType == "image/jpeg", "Public identity picture did not return JPEG.");
        }
        await Expect(reader.PutAsJsonAsync("/api/sharing/handle", new { handle = (string?)null }), HttpStatusCode.OK);
        Check(await HistoryPhoto(visitor) is null && await DirectoryPhoto() is null && await FriendPhoto(pending) is null &&
            await FriendPhoto(friend) == shared, "A token-only shelf exposed its member's avatar outside its permitted audience.");
        await Expect(CoverChecks.ImageAt(visitor, shared), HttpStatusCode.NotFound);
        await Expect(CoverChecks.ImageAt(friend, shared), HttpStatusCode.OK);
        await Expect(reader.PutAsJsonAsync("/api/sharing/handle", new { handle = "retiring-reader" }), HttpStatusCode.OK);
        await Expect(CoverChecks.ImageAt(visitor, shared), HttpStatusCode.OK);
        return shared;
    }

    public static async Task CheckSelfDeletion(LibraryDatabase db, Func<Member, Task<HttpClient>> signIn,
        HttpClient visitor, Member collector)
    {
        var reader = new Member { DisplayName = "Departing author" };
        var password = Guid.NewGuid().ToString("N");
        var work = new Work { Title = "Star Trek retirement test title" };
        var metadata = JsonSerializer.Serialize(new EditionMetadata { Title = work.Title, Authors = "Fixture" }, CatalogService.Json);
        var edition = new Definition { WorkId = work.Id, Title = work.Title, Version = 1, ApprovedMetadata = metadata };
        var proposal = new Proposal { EditionId = edition.Id, SubmitterId = reader.Id, State = ReviewState.Approved, Metadata = metadata };
        db.Members.Add(reader);
        db.PasswordAccounts.Add(new() { MemberId = reader.Id, Email = "self-deletion@example.test",
            PasswordHash = new PasswordHasher<Member>().HashPassword(reader, password) });
        db.Works.Add(work);
        db.Definitions.Add(edition);
        db.Proposals.Add(proposal);
        foreach (var (member, ownership) in new[] { (reader, OwnershipStatus.Owned), (reader, OwnershipStatus.Wishlist), (collector, OwnershipStatus.Owned) })
        {
            var copy = new CollectionCopy { EditionId = edition.Id, Ownership = ownership, Notes = "Private fixture" };
            db.Copies.Add(new() { MemberId = member.Id, Id = copy.Id, EditionId = edition.Id, Data = JsonSerializer.Serialize(copy, CatalogService.Json), Revision = 1 });
        }
        await db.SaveChangesAsync();
        using var first = await signIn(reader);
        using var second = await signIn(reader);
        await Expect(first.PutAsJsonAsync("/api/account/profile", new { displayName = reader.DisplayName, bio = "Private biography" }), HttpStatusCode.OK);
        await Expect(first.PutAsync("/api/account/profile/avatar", new ByteArrayContent(ProfileChecks.Image())), HttpStatusCode.OK);
        await Expect(DeleteSelf(visitor, password, "DELETE"), HttpStatusCode.Unauthorized);
        second.DefaultRequestHeaders.Remove("X-CSRF-Token");
        await Expect(DeleteSelf(second, password, "DELETE"), HttpStatusCode.Forbidden);
        await Expect(DeleteSelf(first, password, "wrong"), HttpStatusCode.BadRequest);
        await Expect(DeleteSelf(first, "wrong", "DELETE"), HttpStatusCode.BadRequest);
        Check(await db.Copies.CountAsync(c => c.MemberId == reader.Id) == 2, "A rejected deletion changed the member's library.");
        Check(await db.PasswordAccounts.Where(a => a.MemberId == reader.Id).Select(a => a.FailedAttempts).SingleAsync() == 1,
            "Incorrect deletion credentials did not count against the password attempt limit.");
        await Expect(DeleteSelf(first, password, "DELETE"), HttpStatusCode.NoContent);
        await Expect(first.GetAsync("/api/collection"), HttpStatusCode.Unauthorized);
        await Expect(second.GetAsync("/api/collection"), HttpStatusCode.Unauthorized);
        Check(!await db.Members.IgnoreQueryFilters().AnyAsync(m => m.Id == reader.Id)
            && !await db.Copies.AnyAsync(c => c.MemberId == reader.Id)
            && !await db.MemberProfiles.AnyAsync(p => p.MemberId == reader.Id)
            && !await db.PasswordAccounts.AnyAsync(a => a.MemberId == reader.Id), "Self-deletion retained private data.");
        Check(await db.Copies.AnyAsync(c => c.MemberId == collector.Id && c.EditionId == edition.Id), "Self-deletion removed another collector's copy.");
        await Expect(visitor.GetAsync($"/api/catalog/{edition.Id}"), HttpStatusCode.OK);
        var history = await visitor.GetFromJsonAsync<JsonElement>($"/api/catalog/{edition.Id}/history");
        Check(history.EnumerateArray().Single().GetProperty("contributor").GetString() == "Deleted member",
            "Self-deletion removed or failed to anonymize a catalog contribution.");
    }

    private static async Task<HttpResponseMessage> DeleteSelf(HttpClient client, string password, string confirmation)
    {
        using var request = new HttpRequestMessage(HttpMethod.Delete, "/api/account") { Content = JsonContent.Create(new { password, confirmation }) };
        return await client.SendAsync(request);
    }

    private static async Task CheckDirectory(LibraryDatabase db, HttpClient owner, HttpClient admin, HttpClient member, HttpClient visitor, Member reader)
    {
        var pageMembers = Enumerable.Range(0, 51).Select(i => new Member { DisplayName = $"Pagination fixture {i:D2}" }).ToArray();
        db.Members.AddRange(pageMembers);
        await db.SaveChangesAsync();
        await Expect(visitor.GetAsync(Directory), HttpStatusCode.Unauthorized);
        await Expect(member.GetAsync(Directory), HttpStatusCode.Forbidden);
        var first = await admin.GetFromJsonAsync<JsonElement>(Directory + "?q=Pagination");
        var next = await admin.GetFromJsonAsync<JsonElement>(Directory + "?q=Pagination&skip=50");
        var items = first.GetProperty("items").EnumerateArray().Concat(next.GetProperty("items").EnumerateArray());
        Check(first.GetProperty("total").GetInt32() == 51 && first.GetProperty("items").GetArrayLength() == 50
            && items.Select(x => x.GetProperty("id").GetGuid()).SequenceEqual(pageMembers.Select(m => m.Id)),
            "Member pagination lost, repeated or misordered a result.");
        var adminByName = await admin.GetFromJsonAsync<JsonElement>(Directory + "?q=Retiring%20reader");
        var publicRow = adminByName.GetProperty("items").EnumerateArray().Single();
        Check(publicRow.GetProperty("id").GetGuid() == reader.Id && publicRow.GetProperty("email").ValueKind == JsonValueKind.Null,
            "Administrators could not identify the member by name or could read the member's private email.");
        var adminByEmail = await admin.GetFromJsonAsync<JsonElement>(Directory + "?q=" + Uri.EscapeDataString(Email));
        Check(adminByEmail.GetProperty("total").GetInt32() == 0, "Administrator search disclosed a member's email.");
        var legacyEmail = await admin.GetFromJsonAsync<JsonElement>(Directory + "?q=legacy-display-name");
        Check(legacyEmail.GetProperty("total").GetInt32() == 0, "An email used as a display name was disclosed through administrator search.");
        var ownerByEmail = await owner.GetFromJsonAsync<JsonElement>(Directory + "?q=" + Uri.EscapeDataString(Email.ToUpperInvariant()));
        var ownerRow = ownerByEmail.GetProperty("items").EnumerateArray().Single();
        Check(ownerRow.GetProperty("id").GetGuid() == reader.Id && ownerRow.GetProperty("email").GetString() == Email,
            "Owner could not find the correct account by email.");
    }

    private static async Task<HttpResponseMessage> Delete(HttpClient client, Guid id, string confirmation, string reason = "Account removal fixture")
    {
        using var request = new HttpRequestMessage(HttpMethod.Delete, $"{Directory}/{id}") { Content = JsonContent.Create(new { confirmation, reason }) };
        return await client.SendAsync(request);
    }

    private static async Task Expect(Task<HttpResponseMessage> request, HttpStatusCode status)
    {
        using var response = await request;
        Check(response.StatusCode == status, $"{response.RequestMessage?.RequestUri?.AbsolutePath}: expected {status}, got {response.StatusCode}.");
    }

    private static void Check(bool matches, string message)
    {
        if (!matches) throw new InvalidOperationException(message);
    }
}
