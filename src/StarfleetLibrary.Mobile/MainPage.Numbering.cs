using StarfleetLibrary.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.ApplicationModel.DataTransfer;
using StarfleetLibrary.Core;

namespace StarfleetLibrary.Mobile;

public sealed partial class MainPage
{
    private bool numbering, onlyMissingNumbers = true, storyArcView, startedArcsOnly = true;
    private bool buyingGuideView = true;
    private int numberedSeries = -1, numberedArc, numberedFormat;
    private TrekSeries? NumberedSeries => numberedSeries < 0 ? null : (TrekSeries)numberedSeries;
    private string? NumberedArc => numberedArc == 0 ? null : StoryArcs.Reference[numberedArc - 1].Id;
    private string firstNumber = "1", lastNumber = "63";
    private StackPanel? numberedResults;

    private void ReturnToShelf() { if (numbering) ShowNumbering(); else ShowShelf(); }

    private void ShowNumbering()
    {
        numbering = true; editing = detail = false; list = null;
        Heading.Text = "Missing books";
        var panel = PagePanel("Back to " + (shelf == OwnershipStatus.Owned ? "collection" : "wishlist"), (_, _) => ShowShelf());
        var view = Pick(["Buying guide", "Numbered series", "Story arcs"], buyingGuideView ? 0 : storyArcView ? 2 : 1);
        Label(panel, "View", view);
        view.SelectionChanged += (_, _) => { buyingGuideView = view.SelectedIndex == 0; storyArcView = view.SelectedIndex == 2; ShowNumbering(); };
        var series = Pick(new[] { "All series" }.Concat(Enum.GetValues<TrekSeries>().Select(value => value.DisplayName())).ToArray(), numberedSeries + 1);
        Label(panel, "Main series", series);
        var arcPicker = Pick(new[] { "All story arcs" }.Concat(StoryArcs.Reference.Select(a => a.Name)).ToArray(), numberedArc);
        Label(panel, "Story arc / collection", arcPicker);
        CheckBox? startedToggle = null;
        arcPicker.SelectionChanged += (_, _) => { numberedArc = arcPicker.SelectedIndex; if (startedToggle is not null) startedToggle.IsEnabled = numberedArc == 0; RefreshNumbering(); };
        var formatPicker = Pick(["Print books", "Any format", "Paperback", "Hardcover", "E-book", "Audiobook"], numberedFormat);
        Label(panel, "Format", formatPicker);
        var options = new StackPanel { Spacing = 12 };
        var optionParent = buyingGuideView ? options : panel;
        if (buyingGuideView) panel.Children.Add(new Expander { Header = "Range & options", Content = options, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch });
        var range = new Grid { ColumnSpacing = 12 };
        range.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        range.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        var startPanel = new StackPanel { Spacing = 8 }; var endPanel = new StackPanel { Spacing = 8 };
        var first = Field(startPanel, "First number", firstNumber); var last = Field(endPanel, "Last number", lastNumber);
        first.IsEnabled = last.IsEnabled = numberedSeries >= 0;
        first.InputScope = new() { Names = { new InputScopeName { NameValue = InputScopeNameValue.Number } } };
        last.InputScope = new() { Names = { new InputScopeName { NameValue = InputScopeNameValue.Number } } };
        range.Children.Add(startPanel); Grid.SetColumn(endPanel, 1); range.Children.Add(endPanel); if (!storyArcView) optionParent.Children.Add(range);
        optionParent.Children.Add(Txt(buyingGuideView ? "Wishlist + missing numbers + story-arc parts. All series checks numbered runs you have started; choose a main series to set its range. Selecting an arc includes it even if unstarted. ISBNs are edition references; reprints may differ." : storyArcView ? "Complete your multi-part stories. Print books counts paperbacks and hardcovers; an ebook omnibus won't fill a print gap." : "Print books counts paperbacks and hardcovers. Classic Pocket Books ranges are suggested; adjust for your numbering scheme. Only saved book numbers count; comics are excluded.", 12));
        var missing = new CheckBox { Content = storyArcView ? "Only missing parts" : "Only missing numbers", IsChecked = onlyMissingNumbers };
        missing.Click += (_, _) => { onlyMissingNumbers = missing.IsChecked == true; RefreshNumbering(); }; if (!buyingGuideView) panel.Children.Add(missing);
        if (storyArcView || buyingGuideView)
        {
            var started = new CheckBox { Content = "Only sets I own in this format (all-arcs view)", IsChecked = startedArcsOnly, IsEnabled = numberedArc == 0 }; startedToggle = started;
            started.Click += (_, _) => { startedArcsOnly = started.IsChecked == true; RefreshNumbering(); }; optionParent.Children.Add(started);
        }
        if (buyingGuideView) panel.Children.Add(Btn("Copy buying guide", (_, _) =>
        {
            var guide = BuildBuyingGuide(); var data = new DataPackage();
            data.SetText($"{(NumberedSeries?.DisplayName() ?? "All series")}\n\n" + guide.ShoppingList + "\n\n" + string.Join("\n", guide.Warnings));
            try { Clipboard.SetContent(data); SyncStatus.Content = "Buying guide copied."; }
            catch { SyncStatus.Content = "Could not copy the buying guide."; }
        }));
        numberedResults = new StackPanel { Spacing = 14 }; panel.Children.Add(numberedResults);
        panel.Children.Insert(panel.Children.Count - 1, Btn(buyingGuideView ? "Print buying guide" : "Print missing books", async (_, _) => await PrintShoppingAsync(() =>
            ShoppingPrint.Missing(store.Books, buyingGuideView ? "buying" : storyArcView ? "arcs" : "numbers", NumberedSeries,
                numberedFormat <= 1 ? null : (BookFormat)(numberedFormat - 2), int.TryParse(firstNumber, out var printFirst) ? printFirst : 0,
                int.TryParse(lastNumber, out var printLast) ? printLast : 0, numberedFormat == 0, startedArcsOnly, NumberedArc))));
        series.SelectionChanged += (_, _) =>
        {
            numberedSeries = series.SelectedIndex - 1; first.IsEnabled = last.IsEnabled = numberedSeries >= 0;
            var end = (numberedSeries < 0 ? 0 : NumberedBooks.SuggestedEnd(store.Books, (TrekSeries)numberedSeries));
            first.Text = firstNumber = "1"; last.Text = lastNumber = end > 0 ? end.ToString() : ""; RefreshNumbering();
        };
        formatPicker.SelectionChanged += (_, _) => { numberedFormat = formatPicker.SelectedIndex; RefreshNumbering(); };
        first.TextChanged += (_, _) => { firstNumber = first.Text; RefreshNumbering(); };
        last.TextChanged += (_, _) => { lastNumber = last.Text; RefreshNumbering(); };
        RefreshNumbering();
    }

    private void RefreshNumbering()
    {
        if (!numbering || editing || detail || numberedResults is null) return;
        numberedResults.Children.Clear();
        if (buyingGuideView) { ShowBuyingGuide(); return; }
        if (storyArcView) { ShowStoryArcResults(); return; }
        if (numberedSeries < 0) { numberedResults.Children.Add(Txt("Choose a main series to review its numbered run. All series is available in Buying guide and Story arcs.")); return; }
        if (NumberedBooks.ParseNumber(firstNumber) is not { } first || NumberedBooks.ParseNumber(lastNumber) is not { } last || last < first)
        { numberedResults.Children.Add(Txt("Choose a whole-number range between 1 and 1000. Some series have no standard numbered run.")); return; }
        var report = NumberedBooks.Analyze(store.Books, (TrekSeries)numberedSeries, numberedFormat <= 1 ? null : (BookFormat)(numberedFormat - 2), first, last, physicalOnly: numberedFormat == 0, arcId: NumberedArc);
        numberedResults.Children.Add(Txt($"{report.MissingCount} missing · {report.OwnedCount} of {report.Slots.Length} numbers recorded as owned", 20, "Text", true));
        if (report.NeedsNumber.Length > 0)
            numberedResults.Children.Add(Txt($"{report.NeedsNumber.Length} owned editions have blank or invalid numbers. Review these below before treating this as a complete shopping list.", 13, "Warning"));
        if (report.OutsideRange.Length > 0) numberedResults.Children.Add(Txt($"{report.OutsideRange.Length} numbered copies are outside this range.", 12));
        var missing = Txt(report.Slots.Length == 0 ? "No numbered volumes match this series, arc and range." : report.MissingCount > 0 ? report.MissingNumbers : "Every matching number in this range is recorded as owned.", 16, "Text");
        missing.IsTextSelectionEnabled = true; numberedResults.Children.Add(missing);
        if (!onlyMissingNumbers || report.Slots.Any(slot => slot.Missing && (slot.Wishlist.Length > 0 || slot.OtherFormats.Length > 0)))
            foreach (var slot in report.Slots.Where(slot => !onlyMissingNumbers || slot.Missing && (slot.Wishlist.Length > 0 || slot.OtherFormats.Length > 0)))
                numberedResults.Children.Add(Txt($"#{slot.Number} · {slot.Status}" + (slot.OtherFormats.Length > 0 ? " · Owned in another format" : ""), 14, slot.Missing ? "Warning" : "Accent"));
        if (report.NeedsNumber.Length > 0)
        {
            numberedResults.Children.Add(Txt("Review numbering", 20, "Text", true));
            numberedResults.Children.Add(Txt("Tap an edition to fill its number, or use ISBN lookup. Leave unnumbered releases blank.", 12));
            foreach (var book in report.NeedsNumber.OrderBy(book => book.Title))
                numberedResults.Children.Add(Btn($"{book.Title}\n{book.Format.DisplayName()} · {book.Isbn}", (_, _) => ShowEditor(book, false)));
        }
    }

    private BuyingGuideReport BuildBuyingGuide() => BuyingGuide.Build(store.Books, NumberedSeries,
        numberedFormat <= 1 ? null : (BookFormat)(numberedFormat - 2), NumberedBooks.ParseNumber(firstNumber) ?? 0,
        NumberedBooks.ParseNumber(lastNumber) ?? 0, numberedFormat == 0, startedArcsOnly, NumberedArc);

    private void ShowBuyingGuide()
    {
        var report = BuildBuyingGuide();
        numberedResults!.Children.Add(Txt($"{report.Items.Length} books to look for", 20, "Text", true));
        if (report.Warnings.Length > 0) numberedResults.Children.Add(new Expander { Header = "Matching notes", Content = Txt(string.Join("\n", report.Warnings), 12, "Warning"), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch });
        if (report.Items.Length == 0) numberedResults.Children.Add(Txt("No books needed for these filters."));
        foreach (var item in report.Items)
        {
            var row = new StackPanel { Spacing = 4 };
            row.Children.Add(Txt(item.Title, 16, "Text", true));
            row.Children.Add(Txt(item.Identification + " · " + item.FormatLabel, 12, "Accent"));
            if (item.Isbn.Length > 0) { var isbn = Txt("ISBN " + item.Isbn, 12); isbn.IsTextSelectionEnabled = true; row.Children.Add(isbn); }
            numberedResults.Children.Add(new Border { Child = row, Padding = new(0, 0, 0, 12), BorderThickness = new(0, 0, 0, 1), BorderBrush = Brush("Border") });
        }
    }

    private void ShowStoryArcResults()
    {
        var reports = StoryArcs.Reference.Where(arc => (NumberedSeries is null || arc.Series.Contains(NumberedSeries.Value)) && (NumberedArc is null || arc.Id == NumberedArc))
            .Select(arc => StoryArcs.Analyze(store.Books, arc, numberedFormat <= 1 ? null : (BookFormat)(numberedFormat - 2), physicalOnly: numberedFormat == 0, series: NumberedSeries))
            .Where(report => report.Slots.Length > 0 && (NumberedArc is not null || !startedArcsOnly || report.OwnedCount > 0 || report.Unmatched.Length > 0)).ToArray();
        var missing = reports.Sum(report => report.Slots.Count(slot => slot.Missing));
        numberedResults!.Children.Add(Txt($"{missing} missing {(missing == 1 ? "part" : "parts")} across {reports.Length} story {(reports.Length == 1 ? "arc" : "arcs")}", 20, "Text", true));
        numberedResults.Children.Add(Txt("Matches use saved arc assignments, known ISBNs or exact title variants.", 12));
        if (reports.Length == 0) numberedResults.Children.Add(Txt("No supported sets match these filters. Turn off 'Only sets I own in this format' or change the series or format."));
        foreach (var report in reports)
        {
            numberedResults.Children.Add(Txt($"{report.Arc.Name} · {report.OwnedCount} of {report.Slots.Length} parts owned", 19, "Text", true));
            foreach (var slot in report.Slots.Where(slot => !onlyMissingNumbers || slot.Missing))
            {
                numberedResults.Children.Add(Txt($"{StoryArcs.PartLabel(slot.Part)}: {slot.Part.Title}", 16, "Text", true));
                numberedResults.Children.Add(Txt(slot.Status + (slot.OtherFormats.Length > 0 ? " · Also owned in " + string.Join(", ", slot.OtherFormats.Select(book => book.Format.DisplayName()).Distinct()) : ""), 12, slot.Missing ? "Warning" : "Accent"));
            }
            if (report.OwnedCount == report.Slots.Length) numberedResults.Children.Add(Txt("Complete in this format.", 14, "Accent"));
            if (report.Unmatched.Length > 0) numberedResults.Children.Add(Txt("Review unmatched titles: " + string.Join(" · ", report.Unmatched.Select(book => book.Title)), 12, "Warning"));
        }
    }
}
