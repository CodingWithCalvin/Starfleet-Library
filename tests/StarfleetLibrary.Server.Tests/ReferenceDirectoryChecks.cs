using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using StarfleetLibrary.Core;
using StarfleetLibrary.Server.Data;

namespace StarfleetLibrary.Server.Tests;

internal static class ReferenceDirectoryChecks
{
    private const string Root = "/api/admin/references";

    public static async Task Run(HttpClient visitor, HttpClient member, HttpClient admin, LibraryDatabase db)
    {
        var references = await visitor.GetFromJsonAsync<CatalogReferenceData>("/api/catalog/references");
        Check(JsonSerializer.Serialize(references!.Series.OrderBy(s => s.Id)) == JsonSerializer.Serialize(CatalogReferenceData.Seed.Series.OrderBy(s => s.Id)),
            "Seeded series identities or title prefixes changed.");
        var legacy = await visitor.GetFromJsonAsync<StoryArc[]>("/shared/story-arcs.json");
        var seedJson = JsonSerializer.Serialize(CatalogReferenceData.Seed.Arcs.OrderBy(a => a.Id));
        Check(JsonSerializer.Serialize(references.Arcs.OrderBy(a => a.Id)) == seedJson &&
            JsonSerializer.Serialize(legacy!.OrderBy(a => a.Id)) == seedJson, "The reference directory lost story arc data.");
        await ReferenceDirectory.SeedAsync(db);

        var input = new { name = "Reference fixture", code = "rfx" };
        await Expect(visitor.PostAsJsonAsync(Root + "/series", input), HttpStatusCode.Unauthorized);
        await Expect(member.PostAsJsonAsync(Root + "/series", input), HttpStatusCode.Forbidden);
        var series = await Read<CatalogSeries>(admin.PostAsJsonAsync(Root + "/series", input));
        Check(series.Id >= references.Series.Length && series.Code == "RFX", "A new series did not receive a distinct ID and display code.");
        var goals = await Read<JsonElement>(member.PutAsJsonAsync("/api/account/profile/guide",
            new { numbering = "pocket", preferredPublisherOnly = false, completeSeries = new[] { series.Id } }));
        Check(goals.GetProperty("completeSeries").EnumerateArray().Single().GetInt32() == series.Id,
            "The guide did not accept the new series from the live directory.");
        await Expect(admin.PostAsJsonAsync(Root + "/series", new { name = "Reference fixture!", code = "ALT" }), HttpStatusCode.Conflict, "name");
        await Expect(admin.PostAsJsonAsync(Root + "/series", new { name = "Different series", code = "RFX" }), HttpStatusCode.Conflict, "code");
        await Expect(admin.PostAsJsonAsync(Root + "/series", new { name = "RFX", code = "ALPHA" }), HttpStatusCode.Conflict, "name");
        await Expect(admin.PostAsJsonAsync(Root + "/series", new { name = "Alternative", code = "r-fx" }), HttpStatusCode.Conflict, "code");
        var edit = new { name = "Reference fixture renamed", code = series.Code, version = series.Version };
        var renamed = await Read<CatalogSeries>(admin.PutAsJsonAsync($"{Root}/series/{series.Id}", edit));
        Check(renamed.Id == series.Id && renamed.Version == series.Version + 1, "Renaming a series changed its ID or lost its version.");
        await Expect(admin.PutAsJsonAsync($"{Root}/series/{series.Id}", edit), HttpStatusCode.Conflict, "version");

        var prefixed = references.Series.First(s => s.TitlePrefixes.Length != 0);
        var editedSeries = await Read<CatalogSeries>(admin.PutAsJsonAsync($"{Root}/series/{prefixed.Id}",
            new { name = prefixed.Name + " (fixture)", prefixed.Code, prefixed.Version }));
        Check(editedSeries.TitlePrefixes.SequenceEqual(prefixed.TitlePrefixes), "Renaming a series discarded its title prefixes.");

        var ids = new[] { series.Id, 0, 7 };
        const string title = "New crossover fixture";
        object Part(int n) => new { number = n, title = $"Installment {n}" };
        await Expect(admin.PostAsJsonAsync(Root + "/arcs", new { name = title, series = new[] { int.MaxValue } }), HttpStatusCode.BadRequest, "series");
        await Expect(admin.PostAsJsonAsync(Root + "/arcs", new { name = title, series = ids, parts = new[] { Part(1), Part(1) } }), HttpStatusCode.BadRequest, "parts");
        var arc = await Read<StoryArc>(admin.PostAsJsonAsync(Root + "/arcs", new { name = title, series = ids, parts = new[] { Part(3), Part(1), Part(2) } }));
        Check(arc.Series.Select(s => (int)s).SequenceEqual(ids) && arc.Parts.Select(p => p.Number).SequenceEqual([1, 2, 3]), "Arc membership order or part numbering was lost.");

        Task<JsonElement> Submit(int seriesId, int part) => Read<JsonElement>(member.PostAsJsonAsync("/api/proposals", new CatalogEndpoints.Submission(
            new EditionMetadata { Title = $"{title} {part}", Publisher = "Pocket Books", PublisherIdentifier = $"RFX-{part}",
                Series = (TrekSeries)seriesId, StoryArcId = arc.Id, StoryArcPart = part }, null, 0, null, null)));
        var first = await Submit(series.Id, 1);
        await Expect(admin.PostAsJsonAsync($"/api/admin/proposals/{first.GetProperty("id").GetGuid()}/approve",
            new AdminApproval()), HttpStatusCode.NoContent);
        var approved = await visitor.GetFromJsonAsync<CatalogEdition>($"/api/catalog/{first.GetProperty("editionId").GetGuid()}");
        Check(approved!.Version == 1 && (int)approved.Metadata.Series == series.Id &&
            approved.Metadata.StoryArcId == arc.Id && approved.Metadata.StoryArcPart == 1, "A published edition lost its custom series or arc identifiers.");
        var review = await member.GetFromJsonAsync<JsonElement>($"/api/catalog/incomplete?series={series.Id}&search=reference-fixture-renamed");
        Check(review.GetProperty("items").EnumerateArray().Single().GetProperty("edition").GetProperty("id").GetGuid() == approved.Id,
            "Incomplete Metadata failed to filter by a newly assigned series ID and its current name.");
        await Submit(0, 2);

        string path = $"{Root}/arcs/{arc.Id}";
        Task<HttpResponseMessage> Put(int[] seriesIds, params object[] parts) =>
            admin.PutAsJsonAsync(path, new { name = title, series = seriesIds, parts, version = arc.Version });
        await Expect(Put([0, 7], Part(1), Part(2)), HttpStatusCode.Conflict, "series");
        await Expect(Put(ids, Part(2)), HttpStatusCode.Conflict, "parts");
        await Expect(Put(ids, Part(1)), HttpStatusCode.Conflict, "parts");
        await Expect(Put(ids, new { number = 1, title, series = new[] { 0 } }, Part(2)), HttpStatusCode.Conflict, "parts");
        var updated = await Read<StoryArc>(Put([series.Id, 0], Part(1), Part(2)));
        Check(updated.Id == arc.Id && updated.Version == arc.Version + 1 && updated.Parts.Length == 2 && updated.Series.Length == 2, "Removing unused memberships or parts failed.");
        var reopened = (await visitor.GetFromJsonAsync<CatalogReferenceData>("/api/catalog/references"))!.FindArc(arc.Id)!;
        Check(reopened.Series.SequenceEqual(updated.Series) && reopened.Parts.Select(p => p.Number).SequenceEqual([1, 2]), "The database did not retain the arc changes.");

        var honor = references.Arcs.Single(a => a.Id == "day-of-honor");
        var partEdits = honor.Parts.Select(p => new { p.Number, p.Title, p.Series });
        var edited = await Read<StoryArc>(admin.PutAsJsonAsync($"{Root}/arcs/{honor.Id}", new { name = honor.Name + " (fixture)", honor.Series, parts = partEdits, honor.Version }));
        Check(JsonSerializer.Serialize(edited with { Name = honor.Name, Version = honor.Version }) == JsonSerializer.Serialize(honor),
            "Editing the part list discarded ISBNs, aliases, source links, format limits, or omnibus data.");
        await Expect(admin.PutAsJsonAsync($"{Root}/arcs/{honor.Id}", new { name = honor.Name, series = new[] { 0 }, edited.Version }), HttpStatusCode.BadRequest, "parts");
    }

    private static async Task<T> Read<T>(Task<HttpResponseMessage> request)
    {
        using var response = await request;
        Check(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    private static async Task Expect(Task<HttpResponseMessage> request, HttpStatusCode status, string? field = null)
    {
        using var response = await request;
        Check(response.StatusCode == status, $"Expected {status}, received {response.StatusCode}.");
        if (field != null) Check((await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("field").GetString() == field,
            $"Expected the error to identify {field}.");
    }

    private static void Check(bool success, string message)
    {
        if (!success) throw new InvalidOperationException(message);
    }
}
