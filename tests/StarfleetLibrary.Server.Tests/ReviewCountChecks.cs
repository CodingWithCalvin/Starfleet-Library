using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using StarfleetLibrary.Core;
using StarfleetLibrary.Server.Data;

namespace StarfleetLibrary.Server.Tests;

internal static class ReviewCountChecks
{
    private const string Path = "/api/proposals/review-count";

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static async Task<int> Count(HttpClient client)
    {
        using var response = await client.GetAsync(Path);
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<JsonElement>();
        Check(response.Headers.CacheControl?.NoStore == true && result.EnumerateObject().Count() == 1,
            "The review badge must return only the count, without caching it.");
        return result.GetProperty("count").GetInt32();
    }

    internal static async Task Run(LibraryDatabase db, HttpClient guest, Func<Member, Task<HttpClient>> signIn)
    {
        using var denied = await guest.GetAsync(Path);
        Check(denied.StatusCode == HttpStatusCode.Unauthorized, "Review counts require a member session.");
        var reader = new Member { DisplayName = "Reviewer" };
        var admin = new Member { DisplayName = "Review administrator", IsAdmin = true };
        var owner = new Member { DisplayName = "Review owner", IsOwner = true };
        db.Members.AddRange(reader, admin, owner);
        await db.SaveChangesAsync();
        using var member = await signIn(reader);
        using var administrator = await signIn(admin);
        using var siteOwner = await signIn(owner);
        var baseline = await Count(member);

        var work = db.Works.Add(new Work { Title = "Review count" }).Entity;
        Proposal Submit(Member by, ReviewState state = ReviewState.Pending)
        {
            var edition = db.Definitions.Add(new Definition { WorkId = work.Id, Title = work.Title }).Entity;
            return db.Proposals.Add(new Proposal { EditionId = edition.Id, SubmitterId = by.Id, State = state, Metadata = "{}" }).Entity;
        }
        var own = Submit(reader);
        var voted = Submit(admin);
        var flagged = Submit(owner);
        db.Reviews.AddRange(
            new Review { MemberId = reader.Id, ProposalId = voted.Id, Approve = true },
            new Review { MemberId = reader.Id, ProposalId = flagged.Id, Approve = false },
            new Review { MemberId = admin.Id, ProposalId = own.Id, Approve = true });
        Submit(admin, ReviewState.Superseded);
        Submit(admin, ReviewState.Approved);
        Submit(owner, ReviewState.Rejected);
        for (var i = 0; i < 201; i++) Submit(owner);
        await db.SaveChangesAsync();
        Check(await Count(member) == baseline + 201, "Members should see every pending proposal they can still review.");
        Check(await Count(administrator) == baseline + 204 && await Count(siteOwner) == baseline + 204,
            "Administrators and owners can act on all pending submissions, including their own.");

        SpreadsheetCandidate Candidate(Proposal? proposal = null) => db.SpreadsheetCandidates.Add(
            new SpreadsheetCandidate { Fingerprint = Guid.NewGuid().ToString("N"), EditionId = proposal?.EditionId }).Entity;
        SpreadsheetCopy Copy(SpreadsheetCandidate candidate, Member by) => db.SpreadsheetCopies.Add(
            new SpreadsheetCopy { CandidateId = candidate.Id, MemberId = by.Id, SourceId = Guid.NewGuid(), Notes = "Private" }).Entity;
        var shared = Candidate();
        Copy(shared, reader);
        Copy(shared, owner);
        var closed = Candidate();
        Copy(closed, reader).Delivered = true;
        Copy(closed, owner).RejectionReason = "Rejected";
        Copy(Candidate(own), reader);
        Copy(Candidate(voted), owner);
        await db.SaveChangesAsync();
        Check(await Count(member) == baseline + 202 && await Count(administrator) == baseline + 205,
            "Only open candidates without a pending submission should count, once per candidate.");

        own.State = ReviewState.Rejected;
        reader.Suspended = true;
        await db.SaveChangesAsync();
        Check(await Count(administrator) == baseline + 205, "A linked open candidate should return to the queue when its proposal closes.");
        using var suspended = await member.GetAsync(Path);
        Check(suspended.StatusCode == HttpStatusCode.Unauthorized, "Suspended members cannot read the review count.");
    }
}
