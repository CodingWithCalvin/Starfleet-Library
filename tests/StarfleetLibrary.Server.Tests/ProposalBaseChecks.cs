using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using StarfleetLibrary.Core;
using StarfleetLibrary.Server.Data;

namespace StarfleetLibrary.Server.Tests;

internal static class ProposalBaseChecks
{
    public static async Task Run(LibraryDatabase db, HttpClient reader, HttpClient guest, Guid author, Guid admin)
    {
        // This existing imprint supplies casing at publication, independently of what was submitted.
        var work = new Work { Title = "Imprint directory fixture" };
        var first = new EditionMetadata { Title = "Snapshot edition", Authors = "Fixture Author",
            AuthorIds = [(await db.Authors.SingleAsync(a => a.Name == "Fixture Author")).Id], Publisher = "Snapshot Press", PublisherIdentifier = "SNAPSHOT-EDITION" }.Normalize();
        db.Works.Add(work);
        db.Definitions.Add(new Definition { WorkId = work.Id, Title = work.Title, Version = 1,
            ApprovedMetadata = JsonSerializer.Serialize(first with { Title = work.Title }, CatalogService.Json) });
        await db.SaveChangesAsync();

        var service = new CatalogService(db);
        Task Publish(Proposal proposal) => service.ApproveAsAdminAsync(admin, proposal.Id, new AdminApproval(), default);
        async Task<JsonElement> Detail(Proposal proposal) =>
            await reader.GetFromJsonAsync<JsonElement>($"/api/proposals/{proposal.Id}");
        static void Check(bool valid, string message)
        {
            if (!valid) throw new InvalidOperationException(message);
        }

        var original = await service.SubmitAsync(author, first with { Publisher = "snapshot press" });
        await Publish(original);
        var originalDetail = await Detail(original);
        Check(originalDetail.GetProperty("baseMetadata").ValueKind == JsonValueKind.Null &&
            originalDetail.GetProperty("metadata").GetProperty("publisher").GetString() == "snapshot press" &&
            originalDetail.GetProperty("current").GetProperty("metadata").GetProperty("publisher").GetString() == first.Publisher,
            "The fixture must distinguish the proposed publisher from the approved spelling.");

        var second = first with { Title = "Second revision", Publisher = "Pocket Books",
            PublicationType = PublicationType.FilmNovelization, IsYoungAdult = true };
        var revision = await service.SubmitAsync(author, second, original.EditionId, 1);
        var secondProposal = await Detail(revision);
        Check(secondProposal.GetProperty("baseMetadata").Deserialize<EditionMetadata>(CatalogService.Json)!.SameContent(first), "A new revision must capture all approved fields at submission.");
        Check(secondProposal.GetProperty("metadata").GetProperty("isYoungAdult").GetBoolean() &&
            !secondProposal.GetProperty("current").GetProperty("metadata").GetProperty("isYoungAdult").GetBoolean(),
            "A pending classification must be visible in review and leave the published edition alone.");
        await Publish(revision);
        var third = second with { Title = "Third revision", PageCount = 305 };
        // Clients predating the classification fields can still correct another field safely.
        var latest = await service.SubmitAsync(author, third with { IsYoungAdult = null, IsRelaunch = null }, original.EditionId, 2);
        await Publish(latest);

        var published = await guest.GetFromJsonAsync<CatalogEdition>($"/api/catalog/{original.EditionId}");
        Check(published!.Metadata.PublicationType == PublicationType.FilmNovelization && published.Metadata.IsYoungAdult == true,
            "A subsequent edit lost the reviewed young adult film classification.");
        var historical = await Detail(revision);
        Check(historical.GetProperty("current").GetProperty("version").GetInt32() == 3 &&
            historical.GetProperty("baseMetadata").Deserialize<EditionMetadata>(CatalogService.Json)!.SameContent(first),
            "Reviewing an earlier revision after another publication must still show its original approved base.");
        using var denial = await guest.GetAsync($"/api/proposals/{revision.Id}");
        Check(denial.StatusCode == HttpStatusCode.Unauthorized, "Anonymous visitors must not receive proposal detail snapshots.");
        var publicHistory = await guest.GetFromJsonAsync<JsonElement>($"/api/catalog/{original.EditionId}/history");
        Check(publicHistory.EnumerateArray().All(row => !row.TryGetProperty("baseMetadata", out _)), "The snapshots are for signed-in reviews.");

        var pending = await service.SubmitAsync(author, third with { PageCount = 307, IsYoungAdult = false }, original.EditionId, 3);
        Check(!(await Detail(pending)).GetProperty("metadata").GetProperty("isYoungAdult").GetBoolean(),
            "Explicitly clearing the audience must be distinguishable from an omitted field.");
        pending.BaseMetadata = revision.BaseMetadata = latest.BaseMetadata = null;
        await db.SaveChangesAsync();
        Check((await Detail(pending)).GetProperty("baseMetadata").Deserialize<EditionMetadata>(CatalogService.Json)!.SameContent(third),
            "A legacy proposal at the current version should use that exact approved version.");
        Check((await Detail(latest)).GetProperty("baseMetadata").Deserialize<EditionMetadata>(CatalogService.Json)!.SameContent(second),
            "A legacy proposal may use the unique exact predecessor that published its base version.");
        Check((await Detail(revision)).GetProperty("baseMetadata").ValueKind == JsonValueKind.Null,
            "A legacy submitted publisher cannot stand in for an uncertain approved spelling.");
        var historicalJson = revision.Metadata;
        revision.Metadata = "[";
        await db.SaveChangesAsync();
        Check((await Detail(latest)).GetProperty("baseMetadata").ValueKind == JsonValueKind.Null,
            "An unreadable historical predecessor must not prevent review of an otherwise valid proposal.");
        revision.Metadata = historicalJson;
        db.Proposals.Add(new Proposal { EditionId = original.EditionId, SubmitterId = author, BaseVersion = 1,
            Metadata = revision.Metadata, State = ReviewState.Approved });
        await db.SaveChangesAsync();
        Check((await Detail(latest)).GetProperty("baseMetadata").ValueKind == JsonValueKind.Null,
            "Ambiguous legacy publication records must not be chosen arbitrarily.");
    }
}
