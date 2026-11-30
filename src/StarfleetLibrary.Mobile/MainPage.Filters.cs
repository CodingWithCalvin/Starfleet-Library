using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Input;
using StarfleetLibrary.Controls;
using StarfleetLibrary.Core;

namespace StarfleetLibrary.Mobile;

public sealed partial class MainPage
{
    private Button? shelfFilterButton, numberedFilterButton;
    private ContentDialog? filterDialog;

    private static Grid ActionRow(params UIElement[] actions)
    {
        var row = new Grid { ColumnSpacing = 8 };
        for (var i = 0; i < actions.Length; i++)
        {
            row.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
            Grid.SetColumn(actions[i], i); row.Children.Add(actions[i]);
        }
        return row;
    }

    private async Task ShowFiltersAsync(string title, StackPanel panel, Action apply, Action reset, string resetLabel = "Clear all")
    {
        if (filterDialog is not null) return;
        var scroll = new ScrollViewer
        {
            Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            MaxHeight = Math.Max(160, (XamlRoot?.Size.Height ?? 700) - 260)
        };
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot, RequestedTheme = AppAppearance.Theme, Title = title, Content = scroll,
            PrimaryButtonText = "Apply", SecondaryButtonText = resetLabel, CloseButtonText = "Cancel"
        };
        // Reset changes the draft; Cancel still leaves the current results alone.
        dialog.SecondaryButtonClick += (_, args) => { args.Cancel = true; reset(); };
        filterDialog = dialog;
        try { if (await dialog.ShowAsync() == ContentDialogResult.Primary) apply(); }
        finally { filterDialog = null; }
    }

    private async Task ShowShelfFiltersAsync()
    {
        var panel = new StackPanel { Spacing = 12 };
        var types = Pick(["All types", "Books", "Comics"], type); Label(panel, "Type", types);
        var formats = Pick(["All formats", "Paperback", "Hardcover", "E-book", "Audiobook"], format); Label(panel, "Format", formats);
        var series = Pick(new[] { "All series" }.Concat(Enum.GetValues<TrekSeries>().Select(s => s.DisplayName())).ToArray(), shelfSeries); Label(panel, "Main series", series);
        var arc = Pick(new[] { "All story arcs" }.Concat(StoryArcs.Reference.Select(a => a.Name)).ToArray(), shelfArc); Label(panel, "Story arc / collection", arc);
        await ShowFiltersAsync(shelf == OwnershipStatus.Owned ? "Filter collection" : "Filter wishlist", panel, () =>
        {
            type = types.SelectedIndex; format = formats.SelectedIndex; shelfSeries = series.SelectedIndex; shelfArc = arc.SelectedIndex;
            UpdateShelfFilterButton(); Refresh();
        }, () => { types.SelectedIndex = formats.SelectedIndex = series.SelectedIndex = arc.SelectedIndex = 0; });
    }

    private void UpdateShelfFilterButton() => UpdateFilterButton(shelfFilterButton,
        (type > 0 ? 1 : 0) + (format > 0 ? 1 : 0) + (shelfSeries > 0 ? 1 : 0) + (shelfArc > 0 ? 1 : 0),
        WishlistPrintScope);

    private static void UpdateFilterButton(Button? button, int active, string summary)
    {
        if (button is null) return;
        button.Content = Txt(active == 0 ? "Filters" : $"Filters · {active}", 14, active > 0 ? "Accent" : "Text", true);
        button.Background = Brush(active > 0 ? "AccentSubtle" : "Surface");
        AutomationProperties.SetName(button, $"Filters, {active} active");
        AutomationProperties.SetHelpText(button, summary);
        ToolTipService.SetToolTip(button, summary);
    }

    private async Task ShowNumberedFiltersAsync()
    {
        var panel = new StackPanel { Spacing = 12 };
        var series = Pick(new[] { "All series" }.Concat(Enum.GetValues<TrekSeries>().Select(s => s.DisplayName())).ToArray(), numberedSeries + 1); Label(panel, "Main series", series);
        var arc = Pick(new[] { "All story arcs" }.Concat(StoryArcs.Reference.Select(a => a.Name)).ToArray(), numberedArc); Label(panel, "Story arc / collection", arc);
        var formats = Pick(["Print books", "Any format", "Paperback", "Hardcover", "E-book", "Audiobook"], numberedFormat); Label(panel, "Format", formats);
        var firstPanel = new StackPanel { Spacing = 8 }; var lastPanel = new StackPanel { Spacing = 8 };
        var first = Field(firstPanel, "First number", firstNumber); var last = Field(lastPanel, "Last number", lastNumber);
        first.IsEnabled = last.IsEnabled = numberedSeries >= 0;
        first.InputScope = new() { Names = { new InputScopeName { NameValue = InputScopeNameValue.Number } } };
        last.InputScope = new() { Names = { new InputScopeName { NameValue = InputScopeNameValue.Number } } };
        if (!storyArcView) panel.Children.Add(ActionRow(firstPanel, lastPanel));
        var missing = new CheckBox { Content = Txt(storyArcView ? "Only missing parts" : "Only missing numbers", 14, "Text"), IsChecked = onlyMissingNumbers };
        if (!buyingGuideView) panel.Children.Add(missing);
        var started = new CheckBox { Content = Txt("Only sets I own in this format (all-arcs view)", 14, "Text"), IsChecked = startedArcsOnly, IsEnabled = numberedArc == 0 };
        if (storyArcView || buyingGuideView) panel.Children.Add(started);
        panel.Children.Add(Txt(buyingGuideView ? "Wishlist + missing numbers + story-arc parts. All series checks numbered runs you have started; choose a main series to set its range. Selecting an arc includes it even if unstarted. ISBNs are edition references; reprints may differ." : storyArcView ? "Print books counts paperbacks and hardcovers; an ebook omnibus won't fill a print gap." : "Classic Pocket Books ranges are suggested; adjust for your numbering scheme. Only saved book numbers count; comics are excluded.", 12));
        series.SelectionChanged += (_, _) =>
        {
            first.IsEnabled = last.IsEnabled = series.SelectedIndex > 0;
            var end = series.SelectedIndex == 0 ? 0 : NumberedBooks.SuggestedEnd(store.Books, (TrekSeries)(series.SelectedIndex - 1));
            first.Text = "1"; last.Text = end > 0 ? end.ToString() : "";
        };
        arc.SelectionChanged += (_, _) => started.IsEnabled = arc.SelectedIndex == 0;
        await ShowFiltersAsync("Filter missing books", panel, () =>
        {
            numberedSeries = series.SelectedIndex - 1; numberedArc = arc.SelectedIndex; numberedFormat = formats.SelectedIndex;
            firstNumber = first.Text; lastNumber = last.Text;
            onlyMissingNumbers = missing.IsChecked == true; startedArcsOnly = started.IsChecked == true;
            UpdateNumberedFilterButton(); RefreshNumbering();
        }, () =>
        {
            series.SelectedIndex = arc.SelectedIndex = formats.SelectedIndex = 0;
            first.Text = "1"; last.Text = "63"; missing.IsChecked = started.IsChecked = true;
        }, "Reset");
    }

    private void UpdateNumberedFilterButton() => UpdateFilterButton(numberedFilterButton,
        (numberedSeries >= 0 ? 1 : 0) + (numberedArc > 0 ? 1 : 0) + (numberedFormat != 1 ? 1 : 0) +
        (!buyingGuideView && onlyMissingNumbers ? 1 : 0) + ((buyingGuideView || storyArcView) && numberedArc == 0 && startedArcsOnly ? 1 : 0),
        string.Join(" · ", NumberedSeries?.DisplayName() ?? "All series", numberedArc == 0 ? "All story arcs" : StoryArcs.Reference[numberedArc - 1].Name,
            numberedFormat == 0 ? "Print books" : numberedFormat == 1 ? "Any format" : ((BookFormat)(numberedFormat - 2)).DisplayName()));
}
