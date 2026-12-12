using System.Text.RegularExpressions;

namespace StarfleetLibrary.Core;

public static class BookClassification
{
    // Only recognizable branding on entries still filed as Other is inferred. Saved choices win.
    public static TrekSeries MainSeries(Book book, CatalogReferenceData? references = null)
    {
        if (book.Series != TrekSeries.Other) return book.Series;
        var title = Regex.Replace(book.Title.ToLowerInvariant(), "[^a-z0-9]+", " ").Trim();
        if (title.StartsWith("star trek ", StringComparison.Ordinal)) title = title["star trek ".Length..];
        foreach (var series in (references ?? CatalogReferenceData.Seed).Series)
            foreach (var prefix in series.TitlePrefixes)
                if (title == prefix || title.StartsWith(prefix + " ", StringComparison.Ordinal)) return (TrekSeries)series.Id;
        return book.Series;
    }

    public static bool Matches(Book book, TrekSeries? series = null, string? arcId = null) =>
        (series is null || MainSeries(book) == series) && (string.IsNullOrEmpty(arcId) || StoryArcs.InArc(book, arcId));
}
