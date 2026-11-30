using System.Text.RegularExpressions;

namespace StarfleetLibrary.Core;

public static class BookClassification
{
    // Only recognizable branding on entries still filed as Other is inferred. Saved choices win.
    public static TrekSeries MainSeries(Book book)
    {
        if (book.Series != TrekSeries.Other) return book.Series;
        var title = Regex.Replace(book.Title.ToLowerInvariant(), "[^a-z0-9]+", " ").Trim();
        var names = new (string Name, TrekSeries Series)[] { ("department of temporal investigations", TrekSeries.TemporalInvestigations),
            ("starfleet corps of engineers", TrekSeries.CorpsOfEngineers), ("corps of engineers", TrekSeries.CorpsOfEngineers),
            ("new frontier", TrekSeries.NewFrontier), ("lower decks", TrekSeries.LowerDecks), ("vanguard", TrekSeries.Vanguard),
            ("titan", TrekSeries.Titan), ("seekers", TrekSeries.Seekers), ("prodigy", TrekSeries.Prodigy), ("the animated series", TrekSeries.AnimatedSeries) };
        foreach (var (name, series) in names)
            if (title == name || title.StartsWith(name + " ", StringComparison.Ordinal) || title.StartsWith("star trek " + name + " ", StringComparison.Ordinal) || title == "star trek " + name) return series;
        return book.Series;
    }

    public static bool Matches(Book book, TrekSeries? series = null, string? arcId = null) =>
        (series is null || MainSeries(book) == series) && (string.IsNullOrEmpty(arcId) || StoryArcs.InArc(book, arcId));
}
