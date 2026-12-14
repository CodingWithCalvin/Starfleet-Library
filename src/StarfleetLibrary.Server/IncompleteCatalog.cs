using Microsoft.EntityFrameworkCore;
using StarfleetLibrary.Core;
using StarfleetLibrary.Server.Data;

namespace StarfleetLibrary.Server;

internal static class IncompleteCatalog
{
    private sealed record ReviewItem(CatalogEdition Edition, List<string> Reasons);

    internal static async Task<IResult> List(string? reason, int? series, string? search, int? kind, string? classification,
        int? skip, int? take, LibraryDatabase db, CancellationToken ct)
    {
        if (reason is not (null or "" or "authors" or "authorCredits" or "cover" or "identifier" or "pageCount" or "publicationYear" or "publisher"))
            return Results.BadRequest(new { field = "reason", error = "Choose a known missing field." });
        if (kind is int value && !Enum.IsDefined((BookKind)value))
            return Results.BadRequest(new { field = "kind", error = "Choose books or comics." });
        var matchesPublication = PublicationFilter(classification);
        if (matchesPublication is null)
            return Results.BadRequest(new { field = "classification", error = "Choose a known publication classification." });
        if (skip < 0) return Results.BadRequest(new { field = "skip", error = "The page offset must be zero or greater." });
        if (take is < 1 or > 100) return Results.BadRequest(new { field = "take", error = "Request between 1 and 100 editions." });

        var text = search?.Trim() ?? "";
        if (text.Length > 200) return Results.BadRequest(new { field = "search", error = "Search is too long." });
        var references = series.HasValue || text.Length > 0 ? await ReferenceDirectory.ReadAsync(db, ct) : null;
        if (series is int id && references?.FindSeries((TrekSeries)id) is null)
            return Results.BadRequest(new { field = "series", error = "Choose a known series." });

        var key = CatalogSearch.SearchKey(text);
        var isbn = IsbnUtility.Canonical(key);
        bool Contains(string? value) => !string.IsNullOrEmpty(value) && CatalogSearch.SearchKey(value).Contains(key, StringComparison.Ordinal);
        var matchingSeries = references?.Series.Where(s => Contains(s.Code) || Contains(s.Name)).Select(s => s.Id).ToHashSet();

        bool Matches(EditionMetadata metadata)
        {
            if (kind.HasValue && (int)metadata.Kind != kind) return false;
            if (!matchesPublication(metadata)) return false;
            if (references is null) return true;
            // Match the catalog's title-prefix rule only for editions filed under Other.
            var main = metadata.Series == TrekSeries.Other
                ? BookClassification.MainSeries(new Book { Title = metadata.Title }, references)
                : metadata.Series;
            if (series.HasValue && series != (int)main) return false;
            if (text.Length == 0) return true;
            return key.Length > 0 && (matchingSeries!.Contains((int)main) || Contains(metadata.Title) || Contains(metadata.Authors) ||
                Contains(metadata.Isbn) || Contains(metadata.PublisherIdentifier) || Contains(metadata.BookNumber) ||
                isbn != null && IsbnUtility.Canonical(metadata.Isbn) == isbn);
        }

        var offset = skip ?? 0;
        var limit = take ?? 50;
        var total = 0;
        var page = new List<ReviewItem>(limit);
        // Evaluate the approved metadata in one ordered stream on both providers. Only the requested page is retained.
        var active = LinkedEditions.Available(db)
            .OrderBy(d => d.Title).ThenBy(d => d.Id).Select(d => new { d.Id, d.WorkId, d.Version, d.ApprovedMetadata });
        await foreach (var row in active.AsAsyncEnumerable().WithCancellation(ct))
        {
            var metadata = CatalogEndpoints.ApprovedMetadata(row.ApprovedMetadata!);
            var reasons = Missing(metadata);
            if (reasons.Count == 0 || !string.IsNullOrEmpty(reason) && !reasons.Contains(reason)) continue;
            if (!Matches(metadata)) continue;
            if (total >= offset && page.Count < limit)
                page.Add(new(new CatalogEdition(row.Id, row.WorkId, row.Version, metadata), reasons));
            total++;
        }
        var covers = await WorkCovers.ResolveAsync(db, page.Select(item => item.Edition.WorkId), ct);
        return Results.Ok(new { total, items = page.Select(item => item with {
            Edition = item.Edition with { FeaturedCoverAssetId = covers.GetValueOrDefault(item.Edition.WorkId) } }) });
    }

    // Keep the server-side queue consistent with publicationChoices and matchesPublication in shared/catalog.js.
    private static Predicate<EditionMetadata>? PublicationFilter(string? choice)
    {
        static bool Omnibus(EditionMetadata m) => m.PublicationType == PublicationType.Omnibus ||
            (m.StoryArcId != "none" && m.StoryArcPart == 0);
        static bool Novel(EditionMetadata m) => m.Kind == BookKind.Book && !Omnibus(m) &&
            m.PublicationType is PublicationType.Novel or PublicationType.OriginalNovel or
                PublicationType.EpisodeNovelization or PublicationType.FilmNovelization;

        return choice switch
        {
            null or "" => _ => true,
            "novels" => Novel,
            "numbered" => m => Novel(m) && NumberedBooks.ParseNumber(m.BookNumber) is not null,
            "young-adult" => m => m.IsYoungAdult == true,
            "relaunch" => m => m.IsRelaunch == true,
            "0" => m => m.PublicationType == PublicationType.Novel && !Omnibus(m),
            "8" => Omnibus,
            _ when int.TryParse(choice, out var id) && choice == id.ToString() && Enum.IsDefined((PublicationType)id)
                => m => m.PublicationType == (PublicationType)id,
            _ => null
        };
    }

    private static List<string> Missing(EditionMetadata metadata)
    {
        var reasons = new List<string>();
        if (string.IsNullOrWhiteSpace(metadata.Authors)) reasons.Add("authors");
        else if (metadata.AuthorIds is { Length: 0 }) reasons.Add("authorCredits");
        if (string.IsNullOrWhiteSpace(metadata.CoverAssetId)) reasons.Add("cover");
        if (string.IsNullOrWhiteSpace(metadata.Isbn) && string.IsNullOrWhiteSpace(metadata.PublisherIdentifier)) reasons.Add("identifier");
        if (metadata.Format is BookFormat.Paperback or BookFormat.Hardcover && metadata.PageCount <= 0) reasons.Add("pageCount");
        if (string.IsNullOrWhiteSpace(metadata.PublicationYear)) reasons.Add("publicationYear");
        if (string.IsNullOrWhiteSpace(metadata.Publisher)) reasons.Add("publisher");
        return reasons;
    }
}
