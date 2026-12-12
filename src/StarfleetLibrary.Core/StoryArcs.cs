using System.Text.Json;
using System.Text.Json.Serialization;

namespace StarfleetLibrary.Core;

public sealed record StoryArcPart(int Number, string Title, string[] Isbns, string[] Aliases, TrekSeries[]? Series = null, string? Label = null, BookFormat[]? Formats = null);
public sealed record StoryArc(string Id, string Name, TrekSeries[] Series, StoryArcPart[] Parts, string[] OmnibusTitles, string[] OmnibusIsbns, string[] Sources, int Version = 1);
public sealed record StoryArcSlot(StoryArcPart Part, Book[] Owned, Book[] Wishlist, Book[] OtherFormats, bool ViaOmnibus)
{
    public bool Missing => Owned.Length == 0;
    public string Status => Missing ? Wishlist.Length > 0 ? "On wishlist" : "Missing" : ViaOmnibus ? "Owned via omnibus" : "Owned";
}
public sealed record StoryArcReport(StoryArc Arc, StoryArcSlot[] Slots, Book[] Unmatched)
{
    public int OwnedCount => Slots.Count(slot => !slot.Missing);
    public string MissingTitles => string.Join("\n", Slots.Where(slot => slot.Missing).Select(slot => $"{StoryArcs.PartLabel(slot.Part)}: {slot.Part.Title}"));
}

public static class StoryArcs
{
    private static readonly Lazy<StoryArc[]> reference = new(() =>
    {
        using var stream = typeof(StoryArcs).Assembly.GetManifestResourceStream("StarfleetLibrary.StoryArcs.json")!;
        return JsonSerializer.Deserialize(stream, StoryArcJson.Default.StoryArcArray)!;
    });
    public static IReadOnlyList<StoryArc> Reference => reference.Value;
    public static string PartLabel(StoryArcPart part) => part.Label ?? $"Part {part.Number}";
    public static bool IncludesSeries(StoryArc arc, TrekSeries? series) => series is null || arc.Series.Contains(series.Value);
    public static bool IncludesSeries(StoryArc arc, StoryArcPart part, TrekSeries? series) => series is null || (part.Series ?? arc.Series).Contains(series.Value);
    public static string CanonicalId(string? id) => id is null or "" or "auto" ? "none" : id;

    public static bool InArc(Book book, string arcId) =>
        CanonicalId(arcId) != "none" && book.StoryArcId == arcId;

    public static bool IsOmnibus(StoryArc arc, Book book) =>
        book.Kind == BookKind.Book && InArc(book, arc.Id) && book.StoryArcPart == 0;

    public static bool Matches(StoryArc arc, StoryArcPart part, Book book) =>
        book.Kind == BookKind.Book && InArc(book, arc.Id) && (book.StoryArcPart == 0 || book.StoryArcPart == part.Number);

    public static string Label(Book book)
    {
        var arc = Reference.FirstOrDefault(a => InArc(book, a.Id));
        if (arc is null) return "";
        if (IsOmnibus(arc, book)) return arc.Name + " · Omnibus";
        var part = arc.Parts.FirstOrDefault(p => Matches(arc, p, book));
        return part is null ? arc.Name : arc.Name + " · " + PartLabel(part);
    }

    // The two reference lists share ISBNs. This lookup classifies numbered reference slots only.
    private static readonly Lazy<HashSet<(string Arc, string? Isbn)>> numberedReferenceIsbns = new(() => Reference
        .SelectMany(arc => arc.Parts.SelectMany(part => part.Isbns.Select(isbn => (arc.Id, IsbnUtility.Canonical(isbn)))))
        .ToHashSet());
    internal static bool IncludesNumberedReference(string arcId, NumberedNovel novel) =>
        numberedReferenceIsbns.Value.Contains((arcId, novel.Isbn));

    public static StoryArcReport Analyze(IEnumerable<Book> books, StoryArc arc, BookFormat? format, bool physicalOnly = false, TrekSeries? series = null)
    {
        var all = books.Where(book => book.Kind == BookKind.Book).ToArray();
        bool InFormat(Book book) => (format is null || book.Format == format) && (!physicalOnly || book.Format is BookFormat.Paperback or BookFormat.Hardcover);
        var slots = arc.Parts.Where(part => IncludesSeries(arc, part, series) && (part.Formats is null ||
            (physicalOnly ? part.Formats.Any(f => f is BookFormat.Paperback or BookFormat.Hardcover) : format is null || part.Formats.Contains(format.Value)))).Select(part =>
        {
            var matching = all.Where(book => Matches(arc, part, book)).ToArray();
            var owned = matching.Where(book => book.Ownership == OwnershipStatus.Owned && InFormat(book)).ToArray();
            return new StoryArcSlot(part, owned, matching.Where(book => book.Ownership == OwnershipStatus.Wishlist && InFormat(book)).ToArray(),
                matching.Where(book => book.Ownership == OwnershipStatus.Owned && !InFormat(book)).ToArray(), owned.Length > 0 && owned.All(book => IsOmnibus(arc, book)));
        }).ToArray();
        var unmatched = all.Where(book => book.Ownership == OwnershipStatus.Owned && InFormat(book) && (series is null || BookClassification.MainSeries(book) == series) &&
            InArc(book, arc.Id) && !arc.Parts.Any(part => Matches(arc, part, book))).ToArray();
        return new(arc, slots, unmatched);
    }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(CatalogSeries[]))]
[JsonSerializable(typeof(StoryArc[]))]
internal partial class StoryArcJson : JsonSerializerContext;
