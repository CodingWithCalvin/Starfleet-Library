extern alias adminops;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using StarfleetLibrary.Core;
using StarfleetLibrary.Server.Data;
using Maintenance = adminops::StarfleetLibrary.Admin.CatalogCreditMaintenance;

namespace StarfleetLibrary.Server.Tests;

internal static class CatalogCreditMaintenanceChecks
{
    public static async Task Run()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var db = new LibraryDatabase(new DbContextOptionsBuilder<LibraryDatabase>().UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync();
        var member = new Member();
        db.Members.Add(member);
        Definition Add(string publisher, string? isbn = null, string authors = "Author", bool withdrawn = false)
        {
            var work = new Work { Title = "Independent example" };
            db.Works.Add(work);
            var metadata = JsonSerializer.Serialize(new { title = work.Title, isbn = isbn ?? "", authors, publisher, futureField = new[] { 17, 23 } });
            var edition = new Definition { WorkId = work.Id, Isbn13 = isbn, Title = work.Title, ApprovedMetadata = metadata, Version = 1, Withdrawn = withdrawn };
            db.Definitions.Add(edition);
            db.Proposals.Add(new Proposal { EditionId = edition.Id, SubmitterId = member.Id, State = ReviewState.Approved, Metadata = metadata });
            return edition;
        }
        var both = Add("Star Trek", "9780671864859", "Dillard, J. M.;  Kathleen O'Malley");
        var original = both.ApprovedMetadata;
        Add("Star Trek", "9780671705619");
        Add("Star Trek", "9780671735555");
        Add("Simon & Schuster, Limited", "9780743499446");
        Add("Simon & Schuster", "9780671520977");
        var manual = Add("McGraw-Hill/Contemporary, FASA Corporation", "9781555600792");
        Add("Pocket Books/Star Trek");
        var independent = Add("Pocket Star", authors: "A. Author; B. Author, Jr.");
        var different = Add("Star Trek");
        var parent = Add("Simon & Schuster");
        var inactive = Add("Pocket", withdrawn: true);
        var disputed = Add("Pocket");
        db.Reports.Add(new CatalogReport { ReporterId = member.Id, SubjectId = disputed.Id, Reason = "Catalog report" });
        var pending = Add("Pocket");
        var target = Add("Pocket");
        var cover = Add("Pocket");
        db.Proposals.Add(new Proposal { EditionId = pending.Id, SubmitterId = member.Id, BaseVersion = 1, State = ReviewState.Pending, Metadata = pending.ApprovedMetadata!,
            WorkLink = new EditionWorkLink { TargetEditionId = target.Id, TargetVersion = 1, SourceWorkId = pending.WorkId, TargetWorkId = target.WorkId },
            WorkCover = new WorkCoverChoice { CoverEditionId = cover.Id, CoverVersion = 1, WorkId = target.WorkId } });
        var copy = new PersonalCopy { MemberId = member.Id, EditionId = both.Id, Id = Guid.NewGuid(), Revision = 5, Data = """{"notes":"private","condition":4}""" };
        db.Copies.Add(copy);
        await db.SaveChangesAsync();
        var proposalCount = await db.Proposals.CountAsync();
        db.ChangeTracker.Clear();
        using var preview = new StringWriter();
        var proposed = await Maintenance.RunAsync(db, false, preview);
        Check(proposed is { Editions: 8, Publishers: 7, Authors: 2, Held: 4 } && preview.ToString().Contains("https://archive.org/details/possession00dill"), "Incorrect preview or missing edition evidence");
        Check((await db.Definitions.AsNoTracking().SingleAsync(d => d.Id == both.Id)).ApprovedMetadata == original && !await db.Audit.AnyAsync(), "Preview changed storage");
        var applied = await Maintenance.RunAsync(db, true, TextWriter.Null);
        Check(proposed == applied, "Preview and application disagree");
        db.ChangeTracker.Clear();
        async Task<JsonObject> Metadata(Definition d) => JsonNode.Parse((await db.Definitions.AsNoTracking().SingleAsync(e => e.Id == d.Id)).ApprovedMetadata!)!.AsObject();
        var expected = JsonNode.Parse(original!)!.AsObject();
        expected["publisher"] = "Pocket Books"; expected["authors"] = "Dillard, J. M., Kathleen O'Malley";
        Check(JsonNode.DeepEquals(expected, await Metadata(both)), "Maintenance lost original metadata or rewrote other fields");
        Check((await Metadata(manual))["publisher"]!.ToString() == "FASA Corporation" && (await Metadata(independent))["publisher"]!.ToString() == "Pocket Star", "Edition-specific and imprint handling disagree");
        foreach (var preserved in new[] { different, parent, inactive, pending, disputed, target, cover })
            Check((await db.Definitions.AsNoTracking().SingleAsync(d => d.Id == preserved.Id)).ApprovedMetadata == preserved.ApprovedMetadata, "Changed an unverified or held edition");
        Check((await db.Definitions.AsNoTracking().SingleAsync(d => d.Id == both.Id)).Version == 2 && await db.Audit.CountAsync() == 8, "Each edition must advance once");
        var entry = await db.Audit.SingleAsync(a => a.SubjectId == both.Id);
        var audit = JsonNode.Parse(entry.Reason)!;
        Check(entry.ActorId == Maintenance.MaintenanceActor && entry.Action == Maintenance.AuditAction &&
            audit["changes"]!["authors"]!["before"]!.ToString() == "Dillard, J. M.;  Kathleen O'Malley" && audit["changes"]!["publisher"]!["after"]!.ToString() == "Pocket Books",
            "Missing original, revised or attribution data from the audit");
        Check(await db.Proposals.CountAsync() == proposalCount && (await db.Proposals.SingleAsync(p => p.EditionId == both.Id)).Metadata == original &&
            !await db.Reviews.AnyAsync() && (await db.Copies.SingleAsync()).Data == copy.Data, "Maintenance modified history, endorsements or ownership");
        var retry = await Maintenance.RunAsync(db, true, TextWriter.Null);
        Check(retry is { Editions: 0, Publishers: 0, Authors: 0, Held: 4 } && await db.Audit.CountAsync() == 8, "A retry produced extra changes");
        var corrected = await db.Definitions.FindAsync(both.Id);
        expected["publisher"] = "An independently corrected imprint";
        corrected!.ApprovedMetadata = expected.ToJsonString();
        await db.SaveChangesAsync();
        var mismatch = await Maintenance.RunAsync(db, true, TextWriter.Null);
        Check(mismatch is { Editions: 0, Held: 5 } && JsonNode.DeepEquals(await Metadata(both), expected), "Overwrote a publisher that had already been edited");
    }

    private static void Check(bool passed, string message)
    {
        if (!passed) throw new InvalidOperationException(message);
    }
}
