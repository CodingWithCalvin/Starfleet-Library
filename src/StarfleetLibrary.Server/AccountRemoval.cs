using Microsoft.EntityFrameworkCore;
using StarfleetLibrary.Core;
using StarfleetLibrary.Server.Data;

namespace StarfleetLibrary.Server;

internal static class AccountRemoval
{
    // Both deletion paths authorize the caller and open a serializable transaction before removing any data.
    public static async Task DeleteAsync(LibraryDatabase db, Member member, string? email, CancellationToken ct)
    {
        var id = member.Id;
        await db.EmailTickets.Where(x => x.MemberId == id || email != null && x.Email == email).ExecuteDeleteAsync(ct);
        await db.PasswordAccounts.Where(x => x.MemberId == id).ExecuteDeleteAsync(ct);
        await db.Identities.Where(x => x.MemberId == id).ExecuteDeleteAsync(ct);
        await db.Friendships.Where(x => x.FirstMemberId == id || x.SecondMemberId == id).ExecuteDeleteAsync(ct);
        await db.SharingProfiles.Where(x => x.MemberId == id).ExecuteDeleteAsync(ct);
        await db.SpreadsheetCopies.Where(x => x.MemberId == id).ExecuteDeleteAsync(ct);
        await db.ImportReceipts.Where(x => x.MemberId == id).ExecuteDeleteAsync(ct);
        await db.Copies.Where(x => x.MemberId == id).ExecuteDeleteAsync(ct);
        await db.CoverUploads.Where(x => x.MemberId == id).ExecuteDeleteAsync(ct);
        await db.Reviews.Where(r => r.MemberId == id && db.Proposals.Any(p => p.Id == r.ProposalId && p.State == ReviewState.Pending)).ExecuteDeleteAsync(ct);

        var proposals = db.Proposals.Where(x => x.SubmitterId == id);
        var reviews = db.Reviews.Where(x => x.MemberId == id);
        var reports = db.Reports.Where(x => x.ReporterId == id);
        if (await proposals.AnyAsync(ct) || await reviews.AnyAsync(ct) || await reports.AnyAsync(ct))
        {
            // A distinct anonymous author preserves independent reviews, including their eligibility when the account was removed.
            var contributor = new Member { DisplayName = "Deleted member", IsHistoricalContributor = true, Suspended = member.Suspended };
            db.Members.Add(contributor);
            await db.SaveChangesAsync(ct);
            await proposals.ExecuteUpdateAsync(set => set.SetProperty(x => x.SubmitterId, contributor.Id), ct);
            await reviews.ExecuteUpdateAsync(set => set.SetProperty(x => x.MemberId, contributor.Id), ct);
            await reports.ExecuteUpdateAsync(set => set.SetProperty(x => x.ReporterId, contributor.Id), ct);
        }

        await db.Members.Where(x => x.Id == id).ExecuteDeleteAsync(ct);
    }
}
