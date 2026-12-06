namespace StarfleetLibrary.Core;

public sealed record BuyingGuideItem(string Key, string Title, string Isbn, string[] Reasons, string[] Formats, bool OnWishlist)
{
    public string Identification => string.Join(" · ", Reasons);
    public string FormatLabel => string.Join(", ", Formats);
}
public sealed record BuyingGuideReport(BuyingGuideItem[] Items, string[] Warnings)
{
    public string ShoppingList => string.Join("\n", Items.Select(item => $"☐ {item.Title} — {item.Identification} · {item.FormatLabel}" + (item.Isbn.Length > 0 ? $" · ISBN {item.Isbn}" : "")));
}

/// <summary>A read-only shopping projection. Inferred numbers never alter catalog records.</summary>
public static class BuyingGuide
{
    private static string TitleKey(string value) => CoverGroups.TitleKey(value);

    private static NumberedNovel? IdentifyNumber(Book book)
    {
        if (book.Kind != BookKind.Book) return null;
        if (NumberedBooks.FindByIsbn(book.Isbn) is { } isbnMatch) return isbnMatch;
        if (NumberedBooks.ParseNumber(book.BookNumber) is { } number)
            return NumberedBooks.Reference.FirstOrDefault(n => n.Series == book.Series && n.Number == number)
                ?? new(book.Series, number, book.Title, IsbnUtility.Canonical(book.Isbn) ?? "");
        var exact = NumberedBooks.Reference.Where(n => n.Series == book.Series && TitleKey(n.Title) == TitleKey(book.Title)).ToArray();
        if (exact.Length == 1) return exact[0];
        foreach (var arc in StoryArcs.Reference)
        {
            if (StoryArcs.IsOmnibus(arc, book)) continue;
            foreach (var part in arc.Parts.Where(part => StoryArcs.Matches(arc, part, book)))
                foreach (var isbn in part.Isbns)
                    if (NumberedBooks.FindByIsbn(isbn) is { } match) return match;
        }
        return null;
    }
    private static string Identity(Book book)
    {
        if (IdentifyNumber(book) is { } n) return $"number:{(int)n.Series}:{n.Number}";
        foreach (var arc in StoryArcs.Reference)
        {
            if (StoryArcs.IsOmnibus(arc, book)) continue;
            foreach (var part in arc.Parts)
                if (StoryArcs.Matches(arc, part, book)) return $"arc:{arc.Id}:{part.Number}";
        }
        return $"title:{(int)book.Kind}:{(int)book.Series}:{TitleKey(book.Title)}";
    }

    public static BuyingGuideReport Build(IEnumerable<Book> catalog, TrekSeries? series, BookFormat? format,
        int first, int last, bool physicalOnly = false, bool startedArcsOnly = true, string? arcId = null)
    {
        var books = catalog.Select(book => book with { Series = BookClassification.MainSeries(book) }).ToArray();
        bool InFormat(Book b) => (format is null || b.Format == format) && (!physicalOnly || b.Format is BookFormat.Paperback or BookFormat.Hardcover);
        var owned = books.Where(b => b.Ownership == OwnershipStatus.Owned).ToArray();
        var identities = books.ToDictionary(b => b.Id, Identity);
        string Key(Book b) => identities.TryGetValue(b.Id, out var key) ? key : Identity(b);
        var covered = owned.Where(InFormat).Select(Key).ToHashSet();
        foreach (var arc in StoryArcs.Reference)
            foreach (var part in arc.Parts.Where(p => owned.Any(b => InFormat(b) && StoryArcs.Matches(arc, p, b))))
                foreach (var isbn in part.Isbns)
                    if (NumberedBooks.FindByIsbn(isbn) is { } n) covered.Add($"number:{(int)n.Series}:{n.Number}");
        var items = new Dictionary<string, BuyingGuideItem>();
        var warnings = new List<string>();
        var selectedFormat = physicalOnly ? "Print" : format?.DisplayName() ?? "Any format";
        void Add(string key, string title, string isbn, string reason, string formatLabel, bool wishlist = false)
        {
            if (items.TryGetValue(key, out var old))
                items[key] = old with { Title = old.OnWishlist ? old.Title : title, Reasons = old.Reasons.Append(reason).Distinct().ToArray(),
                    Formats = old.Formats.Append(formatLabel).Distinct().ToArray(), OnWishlist = old.OnWishlist || wishlist,
                    Isbn = old.Isbn.Length > 0 ? old.Isbn : isbn };
            else items[key] = new(key, title, isbn, [reason], [formatLabel], wishlist);
        }
        // A wish for a hardcover remains useful even when a paperback is owned.
        foreach (var book in books.Where(b => BookClassification.Matches(b, series, arcId) && b.Ownership == OwnershipStatus.Wishlist && InFormat(b)))
        {
            var key = Key(book);
            if (owned.Any(b => b.Format == book.Format && Key(b) == key)) continue;
            var number = IdentifyNumber(book);
            var reason = book.Kind == BookKind.Comic ? "Wishlist · COMIC" : "Wishlist";
            Add(key, book.Title, IsbnUtility.Canonical(book.Isbn) ?? "", reason, book.Format.DisplayName(), true);
            if (number is not null) Add(key, book.Title, number.Isbn, $"{number.Series.ShortName()} #{number.Number}", book.Format.DisplayName());
        }
        // All series uses the known ranges for numbered runs already started in this format.
        var numberedSeries = series is { } single ? new[] { single } : owned.Where(InFormat).Select(IdentifyNumber).Where(n => n is not null).Select(n => n!.Series).Distinct().ToArray();
        foreach (var selectedSeries in numberedSeries)
        {
            var start = series is null ? 1 : first;
            var end = series is null ? NumberedBooks.SuggestedEnd(books, selectedSeries) : last;
            if (start < 1 || end < start || end > NumberedBooks.MaximumNumber)
            {
                if (string.IsNullOrEmpty(arcId)) warnings.Add("Numbered gaps omitted: choose a valid first and last number. Some series have no standard numbered run.");
                continue;
            }
            for (var number = start; number <= end; number++)
            {
                var key = $"number:{(int)selectedSeries}:{number}";
                if (covered.Contains(key)) continue;
                var novel = NumberedBooks.Reference.FirstOrDefault(n => n.Series == selectedSeries && n.Number == number);
                if (!string.IsNullOrEmpty(arcId) && (novel is null || !StoryArcs.InArc(new Book { Title = novel.Title, Isbn = novel.Isbn, Series = selectedSeries }, arcId))) continue;
                Add(key, novel?.Title ?? $"{selectedSeries.ShortName()} #{number} (title unknown)", novel?.Isbn ?? "", $"{selectedSeries.ShortName()} #{number}", selectedFormat);
            }
        }
        foreach (var arc in StoryArcs.Reference.Where(a => (series is null || a.Series.Contains(series.Value)) && (string.IsNullOrEmpty(arcId) || a.Id == arcId)))
        {
            var report = StoryArcs.Analyze(books, arc, format, physicalOnly);
            if (string.IsNullOrEmpty(arcId) && startedArcsOnly && report.OwnedCount == 0 && report.Unmatched.Length == 0) continue;
            foreach (var slot in report.Slots.Where(s => s.Missing && StoryArcs.IncludesSeries(arc, s.Part, series)))
            {
                var isbn = slot.Part.Isbns.Select(IsbnUtility.Canonical).FirstOrDefault(s => s is not null) ?? "";
                var candidate = new Book { Title = slot.Part.Title, Isbn = isbn, Series = series ?? (slot.Part.Series ?? arc.Series)[0], StoryArcId = arc.Id, StoryArcPart = slot.Part.Number };
                if (owned.Any(b => InFormat(b) && Key(b) == Identity(candidate))) continue;
                Add(Identity(candidate), slot.Part.Title, isbn, slot.Part.Label is null ? $"{arc.Name} {slot.Part.Number}/{arc.Parts.Length}" : $"{arc.Name} · {slot.Part.Label}", selectedFormat);
                if (IdentifyNumber(candidate) is { } numbered) Add(Identity(candidate), slot.Part.Title, isbn, $"{numbered.Series.ShortName()} #{numbered.Number}", selectedFormat);
            }
            var unmatched = report.Unmatched.Count(book => series is null || book.Series == series);
            if (unmatched > 0) warnings.Add($"{arc.Name}: review {unmatched} unmatched owned titles.");
        }
        var uncertain = string.IsNullOrEmpty(arcId) ? owned.Count(b => (series is null || b.Series == series) && b.Kind == BookKind.Book && InFormat(b) && IdentifyNumber(b) is null) : 0;
        if (uncertain > 0) warnings.Add($"{uncertain} owned editions have no recognized series number. Review numbering; some may be unnumbered releases.");
        var result = items.Values.Select(item => item with { Formats = item.Formats.Length > 1 && item.OnWishlist
            ? item.Formats.Where(f => f != selectedFormat || selectedFormat is not ("Print" or "Any format")).ToArray() : item.Formats })
            .OrderByDescending(i => i.OnWishlist).ThenBy(i => i.Title, StringComparer.OrdinalIgnoreCase).ToArray();
        return new(result, warnings.ToArray());
    }
}
