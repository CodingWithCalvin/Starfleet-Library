using System.Text;
using System.Globalization;
using System.Text.RegularExpressions;

namespace StarfleetLibrary.Core;

/// <summary>Display-only groups; every copy keeps its own identity and metadata.</summary>
public static class CoverGroups
{
    private const string Brands = "(?:the )?(?:next generation|original series|animated series)|deep space (?:nine|9)|voyager|enterprise|discovery|picard|strange new worlds|titan|new frontier|vanguard|seekers|(?:starfleet )?corps of engineers|department of temporal investigations|lower decks|prodigy";
    private static string Words(string text) => Regex.Replace(text, @"[^\p{L}\p{Nd}]+", " ").Trim();
    public static string TitleKey(string title)
    {
        var text = new string(title.Normalize(NormalizationForm.FormD).Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark).ToArray()).ToLowerInvariant().Replace("'", "").Replace("’", "");
        // Remove only franchise labels, never arbitrary subtitles or volume/part names.
        text = Regex.Replace(text, @"\s*[\(\[]([^()\[\]]+)[\)\]]\s*$", match =>
            Regex.IsMatch(Words(match.Groups[1].Value), $"^(?:star trek(?: (?:{Brands}))?|(?:{Brands}))(?: (?:book )?[0-9]+)?$") ? "" : match.Value);
        var key = Words(text);
        if (key.StartsWith("star trek ", StringComparison.Ordinal))
        {
            key = key[10..];
            key = Regex.Replace(key, $"^(?:{Brands}) (?=.+)", "");
        }
        else if (Regex.IsMatch(text, $@"^\s*(?:{Brands})\s*[:—–-]\s*\S"))
            key = Regex.Replace(key, $"^(?:{Brands}) ", "");
        return Regex.Replace(key, "^the (?=.+)", "");
    }

    private sealed record Work(string Title, string? Isbn, TrekSeries Series, BookKind Kind, int? Number, string? Reference, string? ReferenceTitle, Guid? Id);
    private static Work Describe(Book book, CatalogReferenceData references)
    {
        string? reference = null, referenceTitle = null;
        if (book.Kind == BookKind.Book)
        {
            var omnibus = references.Arcs.FirstOrDefault(arc => StoryArcs.IsOmnibus(arc, book));
            if (omnibus is not null) reference = "omnibus:" + omnibus.Id;
            else
            {
                var parts = references.Arcs.SelectMany(arc => arc.Parts.Where(part => StoryArcs.Matches(arc, part, book)).Select(part => (arc, part))).Take(2).ToArray();
                if (parts.Length == 1) { reference = $"arc:{parts[0].arc.Id}:{parts[0].part.Number}"; referenceTitle = TitleKey(parts[0].part.Title); }
            }
        }
        return new(TitleKey(book.Title), IsbnUtility.Canonical(book.Isbn), BookClassification.MainSeries(book, references), book.Kind, NumberedBooks.ParseNumber(book.BookNumber), reference, referenceTitle, book.WorkId);
    }
    private static bool SameWork(Work first, Work second)
    {
        if (first.Id is not null && second.Id is not null) return first.Id == second.Id;
        if (Incompatible(first, second)) return false;
        if (first.Reference is not null && second.Reference is not null) return true;
        if (first.Isbn is not null && first.Isbn == second.Isbn) return true;
        return first.Title.Length > 0 && (first.Title == second.Title || first.ReferenceTitle == second.Title || first.Title == second.ReferenceTitle);
    }
    private static bool Incompatible(Work first, Work second)
    {
        if (first.Id is not null && second.Id is not null) return first.Id != second.Id;
        if (first.Kind != second.Kind) return true;
        if (first.Reference is not null && second.Reference is not null) return first.Reference != second.Reference;
        if (first.Isbn is not null && first.Isbn == second.Isbn) return false;
        // Other includes crossover works, not just unclassified entries. Only a
        // shared ISBN or known arc part can bridge different series labels.
        return first.Series != second.Series ||
            first.Number is not null && second.Number is not null && first.Number != second.Number;
    }
    public static bool SameWork(Book first, Book second, CatalogReferenceData? references = null)
    {
        references ??= CatalogReferenceData.Seed;
        return SameWork(Describe(first, references), Describe(second, references));
    }

    public static bool SameGroup(Book first, Book second) => first.Ownership == second.Ownership && SameWork(first, second);

    // Call after filtering and sorting: counts describe matching copies, and the
    // first matching copy determines each tile's place in the current sort order.
    public static Book[][] Group(IEnumerable<Book> books)
    {
        var rows = books.ToArray(); var works = rows.Select(book => Describe(book, CatalogReferenceData.Seed)).ToArray();
        var parents = Enumerable.Range(0, rows.Length).ToArray();
        int Root(int index) { while (parents[index] != index) { parents[index] = parents[parents[index]]; index = parents[index]; } return index; }
        for (var i = 0; i < rows.Length; i++)
            for (var j = 0; j < i; j++)
                if (rows[i].Ownership == rows[j].Ownership && SameWork(works[i], works[j]))
                {
                    var left = Root(i); var right = Root(j);
                    if (left != right && !Enumerable.Range(0, rows.Length).Where(a => Root(a) == left).Any(a =>
                        Enumerable.Range(0, rows.Length).Any(b => Root(b) == right && Incompatible(works[a], works[b])))) parents[left] = right;
                }
        return rows.Select((book, index) => (book, root: Root(index))).GroupBy(pair => pair.root).Select(group => group.Select(pair => pair.book).ToArray()).ToArray();
    }
    public static Book[] CopiesOf(Book book, IEnumerable<Book> catalog) => Group(catalog).FirstOrDefault(group => group.Any(copy => copy.Id == book.Id)) ?? [book];

    public static CoverFormatCount[] FormatCounts(IEnumerable<Book> copies) => copies.GroupBy(book => book.Format)
        .OrderBy(group => group.Key).Select(group => new CoverFormatCount(group.Key, group.Count())).ToArray();

    public static string CopyLabel(Book book, int index) => string.Join(" · ",
        new[] { $"Copy {index + 1}", book.Format.DisplayName(), book.Edition, book.Isbn, book.ReadingStatus.DisplayName() }
            .Where(value => !string.IsNullOrWhiteSpace(value)));
}

public sealed record CoverFormatCount(BookFormat Format, int Count)
{
    public string Label => $"{Format.DisplayName()} ×{Count}";
}
