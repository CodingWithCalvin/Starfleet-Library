using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace StarfleetLibrary.Core;

public sealed record StoryArcPart(int Number, string Title, string[] Isbns, string[] Aliases, TrekSeries[]? Series = null, string? Label = null, BookFormat[]? Formats = null);
public sealed record StoryArc(string Id, string Name, TrekSeries[] Series, StoryArcPart[] Parts, string[] OmnibusTitles, string[] OmnibusIsbns, string[] Sources);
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
    public static bool IncludesSeries(StoryArc arc, StoryArcPart part, TrekSeries? series) => series is null || (part.Series ?? arc.Series).Contains(series.Value);
    private sealed class MembershipCache
    {
        public (string Title, string Isbn, TrekSeries Series, BookKind Kind, string ArcId, int? Part) Key;
        public HashSet<string> Ids = [];
    }
    private static readonly Lazy<(StoryArc Arc, string Phrase)[]> arcNames = new(() => Reference
        .Select(arc => (arc, $" {Key(arc.Name)} ")).ToArray());
    private static readonly ConditionalWeakTable<Book, MembershipCache> memberships = new();
    private static HashSet<string> Memberships(Book book)
    {
        var cached = memberships.GetOrCreateValue(book);
        var key = (book.Title, book.Isbn, book.Series, book.Kind, book.StoryArcId, book.StoryArcPart);
        lock (cached)
        {
            if (cached.Key == key) return cached.Ids;
            HashSet<string> ids;
            if (book.StoryArcId.Length > 0) ids = [book.StoryArcId];
            else
            {
                ids = Reference.Where(arc => arc.Parts.Any(part => Matches(arc, part, book))).Select(arc => arc.Id).ToHashSet();
                if (ids.Count == 0 && book.Kind == BookKind.Book)
                {
                    var title = " " + Key(book.Title) + " ";
                    var series = BookClassification.MainSeries(book);
                    var named = arcNames.Value.Where(match => title.Contains(match.Phrase, StringComparison.Ordinal)).ToArray();
                    // A nested name cannot identify a second arc, even if the longer name is in another franchise.
                    ids = named.Where(match => match.Arc.Series.Contains(series) && !named.Any(other =>
                        other.Phrase.Length > match.Phrase.Length && other.Phrase.Contains(match.Phrase, StringComparison.Ordinal)))
                        .Select(match => match.Arc.Id).ToHashSet();
                }
            }
            cached.Key = key; cached.Ids = ids; return ids;
        }
    }
    public static bool InArc(Book book, string arcId)
    {
        return Memberships(book).Contains(arcId);
    }
    public static string Label(Book book)
    {
        var labels = Reference.Where(arc => InArc(book, arc.Id)).Select(arc =>
        {
            if (IsOmnibus(arc, book)) return arc.Name + " · Omnibus";
            var parts = arc.Parts.Where(part => Matches(arc, part, book)).ToArray();
            return parts.Length == 1 ? arc.Name + " · " + PartLabel(parts[0]) : arc.Name;
        });
        return string.Join(" · ", labels);
    }
    private static readonly string[] words = ["", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine"];
    private static readonly string[] roman = ["", "i", "ii", "iii", "iv", "v", "vi", "vii", "viii", "ix"];
    private static readonly Lazy<Dictionary<string, (string Arc, int Part)>> isbnIndex = new(() => Reference
        .SelectMany(arc => arc.Parts.SelectMany(part => part.Isbns.Select(isbn => (Isbn: IsbnUtility.Canonical(isbn)!, Arc: arc.Id, Part: part.Number)))
            .Concat(arc.OmnibusIsbns.Select(isbn => (Isbn: IsbnUtility.Canonical(isbn)!, Arc: arc.Id, Part: 0))))
        .ToDictionary(entry => entry.Isbn, entry => (entry.Arc, entry.Part)));
    private static readonly Lazy<Dictionary<(string Arc, int Part), HashSet<string>>> titleIndex = new(() => Reference
        .SelectMany(arc => arc.Parts.Select(part => (arc, part))).ToDictionary(pair => (pair.arc.Id, pair.part.Number), pair => CandidateTitles(pair.arc, pair.part).Select(Key).ToHashSet(StringComparer.Ordinal)));
    private static IEnumerable<string> CandidateTitles(StoryArc arc, StoryArcPart part)
    {
        yield return part.Title; yield return $"{arc.Name} {part.Title}"; yield return $"{part.Title} {arc.Name}";
        foreach (var alias in part.Aliases) yield return alias;
        foreach (var number in new[] { part.Number.ToString(CultureInfo.InvariantCulture), words.ElementAtOrDefault(part.Number), roman.ElementAtOrDefault(part.Number) }.Where(value => value is not null))
            foreach (var label in new[] { "", "book ", "part " })
            {
                yield return $"{arc.Name} {label}{number} {part.Title}";
                yield return $"{arc.Name} {part.Title} {label}{number}";
                yield return $"{part.Title} {arc.Name} {label}{number}";
            }
    }
    private static string Key(string value)
    {
        var normalized = new string(value.Normalize(NormalizationForm.FormD).Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark).ToArray()).ToLowerInvariant();
        normalized = Regex.Replace(normalized, "[^a-z0-9]+", " ").Trim();
        normalized = Regex.Replace(normalized, @"^(?:star trek\s+)?(?:(?:the\s+)?(?:next generation|original series)|deep space (?:nine|9)|voyager|enterprise)\s+", "");
        normalized = Regex.Replace(normalized, @"^star trek\s+", "");
        return Regex.Replace(normalized, @"^the\s+", "");
    }
    private static bool OmnibusTitleMatches(StoryArc arc, Book book) =>
        arc.Series.Contains(BookClassification.MainSeries(book)) && arc.OmnibusTitles.Any(title => Key(title) == Key(book.Title));
    public static bool IsOmnibus(StoryArc arc, Book book)
    {
        if (book.Kind != BookKind.Book) return false;
        if (book.StoryArcId.Length > 0 && (book.StoryArcId != arc.Id || book.StoryArcPart is not null))
            return book.StoryArcId == arc.Id && book.StoryArcPart == 0;
        if (IsbnUtility.Canonical(book.Isbn) is { } isbn && isbnIndex.Value.TryGetValue(isbn, out var known))
            return known.Arc == arc.Id && known.Part == 0;
        return OmnibusTitleMatches(arc, book);
    }
    public static bool Matches(StoryArc arc, StoryArcPart part, Book book)
    {
        if (book.Kind != BookKind.Book) return false;
        if (book.StoryArcId.Length > 0)
        {
            if (book.StoryArcId != arc.Id) return false;
            if (book.StoryArcPart is { } explicitPart) return explicitPart == 0 || explicitPart == part.Number;
        }
        var isbn = IsbnUtility.Canonical(book.Isbn);
        // A known ISBN takes precedence over conflicting title text or an incorrect saved franchise.
        if (isbn is not null && isbnIndex.Value.TryGetValue(isbn, out var known))
            return known.Arc == arc.Id && (known.Part == 0 || known.Part == part.Number);
        if (OmnibusTitleMatches(arc, book)) return true;
        if (book.StoryArcId.Length == 0 && !IncludesSeries(arc, part, BookClassification.MainSeries(book)) && BookClassification.MainSeries(book) != TrekSeries.Other) return false;
        // Other/Crossover may infer a known exact title, but ambiguous bare titles stay unassigned.
        var title = Key(book.Title);
        return titleIndex.Value[(arc.Id, part.Number)].Contains(title) && (BookClassification.MainSeries(book) != TrekSeries.Other ||
            Reference.SelectMany(set => set.Parts.Select(p => (set, p))).Count(pair => titleIndex.Value[(pair.set.Id, pair.p.Number)].Contains(title)) == 1);
    }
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
[JsonSerializable(typeof(StoryArc[]))]
internal partial class StoryArcJson : JsonSerializerContext;
