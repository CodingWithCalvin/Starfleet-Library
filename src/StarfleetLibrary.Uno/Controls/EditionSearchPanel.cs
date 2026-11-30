using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using StarfleetLibrary.Core;

namespace StarfleetLibrary.Controls;

/// <summary>Shared Windows/iPhone search UI. Selection only changes the editor's draft.</summary>
public sealed partial class EditionSearchPanel : StackPanel
{
    private readonly CoverSearch search;
    private readonly CoverImageCache cache;
    private readonly bool isbnMode;
    private readonly Action<CoverCandidate> choose;
    private readonly TextBox title, author, isbn, direct;
    private readonly TextBlock status = Label("");
    private readonly TextBlock description = Label("");
    private readonly StackPanel results = new() { Spacing = 16 };
    private readonly Button searchTitle, searchIsbn, previewUrl, cancel;
    private CancellationTokenSource? pending;
    private int generation;
    private BookFormat copyFormat;

    public EditionSearchPanel(HttpClient http, CoverImageCache cache, Book book, bool isbnMode, Action<CoverCandidate> choose)
    {
        this.cache = cache; this.isbnMode = isbnMode; this.choose = choose;
        search = new(http); Spacing = 12;
        SetDescription(book); Children.Add(description);
        title = Field("Search title", book.Title); author = Field("Search author (optional)", book.Authors);
        isbn = Field("Search ISBN (optional)", book.Isbn); direct = Field("Direct image URL", "");
        Children.Add(title); Children.Add(author);
        searchTitle = Button(isbnMode ? "Find ISBNs by title / author" : "Search covers by title / author", async () => await FindAsync(false));
        Children.Add(searchTitle);
        var publisherSearch = Button("Find at publisher · Simon & Schuster", FindAtPublisherAsync);
        AutomationProperties.SetAutomationId(publisherSearch, isbnMode ? "FindIsbnAtPublisher" : "FindCoverAtPublisher");
        Children.Add(publisherSearch);
        Children.Add(Label("Opens a browser search of Simon & Schuster book pages using the title, author and your copy's format."));
        searchIsbn = Button("Search covers by ISBN", async () => await FindAsync(true));
        previewUrl = Button("Preview image URL", async () =>
        {
            if (!BookCover.IsWebUrl(direct.Text)) { status.Text = "Paste a direct http or https image URL."; return; }
            Stop(); results.Children.Clear(); status.Text = "Loading preview…";
            AddResult(new(title.Text, author.Text, "Custom image", "", direct.Text.Trim(), ""), generation);
        });
        if (!isbnMode)
        {
            Children.Add(new Expander
            {
                Header = "Search by ISBN or paste an image URL", HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Content = new StackPanel { Spacing = 10, Children = { isbn, searchIsbn, direct, previewUrl } }
            });
        }
        Children.Add(Button("Search the web", async () =>
        {
            var query = string.Join(" ", new[] { title.Text, author.Text, isbnMode ? "ISBN " + copyFormat.DisplayName() : "book cover" });
            var url = (isbnMode ? "https://www.bing.com/search?q=" : "https://www.bing.com/images/search?q=") + Uri.EscapeDataString(query);
            try { if (!await Windows.System.Launcher.LaunchUriAsync(new Uri(url))) status.Text = "Could not open the browser."; }
            catch { status.Text = "Could not open the browser. You can still search Open Library here."; }
        }));
        Children.Add(new HyperlinkButton { Content = "Results from Open Library", NavigateUri = new("https://openlibrary.org"), HorizontalAlignment = HorizontalAlignment.Left });
        cancel = Button("Cancel search", () => { Stop(); status.Text = "Search canceled."; return Task.CompletedTask; });
        cancel.Visibility = Visibility.Collapsed; Children.Add(cancel);
        AutomationProperties.SetLiveSetting(status, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
        Children.Add(status);
        Children.Add(new ScrollViewer { Content = results, MaxHeight = 430, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, HorizontalContentAlignment = HorizontalAlignment.Stretch });
        Unloaded += (_, _) => Stop();
    }

    public void SetQuery(Book book)
    {
        if (book.Format != copyFormat) { Stop(); results.Children.Clear(); status.Text = "Copy format changed. Search again for matching editions."; }
        title.Text = book.Title; author.Text = book.Authors; isbn.Text = book.Isbn; SetDescription(book);
    }
    private void SetDescription(Book book)
    {
        copyFormat = book.Format;
        description.Text = isbnMode
            ? "Your copy: " + string.Join(" · ", new[] { book.Format.DisplayName(), book.Publisher, book.PublicationYear }.Where(v => !string.IsNullOrWhiteSpace(v))) + ". ISBNs identify editions. Leave ISBN blank if yours isn't listed; title matching still works. Selecting an ISBN keeps your copy's format."
            : "Search for artwork even without an ISBN or saved URL. Choose a preview, then save to replace the app's cover. Other book details stay unchanged.";
    }

    private async Task FindAtPublisherAsync()
    {
        // Prefer the title: an imported print ISBN must not constrain an ebook search.
        var searchTitle = title.Text.Trim();
        if (searchTitle.Length == 0) searchTitle = IsbnUtility.Canonical(isbn.Text) ?? "";
        if (searchTitle.Length == 0) { status.Text = "Enter a title or a valid ISBN to find the publisher's edition."; return; }
        var format = copyFormat switch
        {
            BookFormat.Ebook => "eBook",
            BookFormat.Paperback => "Paperback",
            BookFormat.Hardcover => "Hardcover",
            _ => "Audio"
        };
        var query = string.Join(" ", new[] { "site:www.simonandschuster.com/books/", searchTitle, author.Text.Trim(), format }.Where(value => value.Length > 0));
        var url = new Uri("https://www.bing.com/search?q=" + Uri.EscapeDataString(query));
        Stop();
        try
        {
            if (!await Windows.System.Launcher.LaunchUriAsync(url)) { status.Text = "Could not open the browser. Try again or use the ISBN search above."; return; }
            status.Text = isbnMode
                ? $"Publisher search opened for {copyFormat.DisplayName()}. Check the format on the book page, then paste its ISBN into the edition's ISBN field and save."
                : "Publisher search opened. On the book page, use Resources and Downloads → Book Cover Image. Paste the image link into Direct image URL, then preview and choose the cover.";
        }
        catch { status.Text = "Could not open the browser. Try again or use the Open Library search above."; }
    }

    private async Task FindAsync(bool byIsbn)
    {
        Stop(); results.Children.Clear();
        var run = generation;
        using var cancellation = new CancellationTokenSource(); pending = cancellation;
        searchTitle.IsEnabled = searchIsbn.IsEnabled = previewUrl.IsEnabled = false; cancel.Visibility = Visibility.Visible;
        status.Text = "Searching Open Library…";
        try
        {
            if (byIsbn && !IsbnUtility.IsValid(isbn.Text)) throw new ArgumentException("Enter a valid ISBN, or search by title instead.");
            var response = isbnMode ? await search.FindEditionsAsync(title.Text, author.Text, cancellation.Token)
                : await search.SearchAsync(title.Text, author.Text, byIsbn ? isbn.Text : null, cancellation.Token);
            if (run != generation) return;
            var items = isbnMode ? CoverSearch.EditionsForFormat(response.Covers, copyFormat) : response.Covers;
            status.Text = (items.Length == 0 ? "No matches found. Try a shorter title, remove the author, or use web search." : $"{items.Length} {(isbnMode ? "editions" : "covers")} found. Choose the one that matches your copy.")
                + (response.Notice is null ? "" : "\n" + response.Notice);
            if (isbnMode && !items.Any(c => c.Format == copyFormat))
                status.Text += $"\nNo confirmed {copyFormat.DisplayName()} editions in these results. Missing format information does not mean paperback. You can leave ISBN blank and still save your book.";
            foreach (var candidate in items) AddResult(candidate, run);
        }
        catch (OperationCanceledException) { if (run == generation) status.Text = "Search timed out. Try again or narrow the search."; }
        catch (Exception ex) { if (run == generation) status.Text = ex.Message; }
        finally
        {
            if (ReferenceEquals(pending, cancellation)) pending = null;
            if (run == generation) { searchTitle.IsEnabled = searchIsbn.IsEnabled = previewUrl.IsEnabled = true; cancel.Visibility = Visibility.Collapsed; }
        }
    }

    private void AddResult(CoverCandidate candidate, int run)
    {
        var row = new Grid { ColumnSpacing = 12, Padding = new(0, 4, 0, 12) };
        row.ColumnDefinitions.Add(new() { Width = new(isbnMode ? 0 : 100) });
        row.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        var content = new StackPanel { Spacing = 6 };
        content.Children.Add(Label(candidate.Title, true)); content.Children.Add(Label(candidate.Authors));
        content.Children.Add(Label(candidate.Edition));
        if (isbnMode) content.Children.Add(Label(candidate.Format is null ? "Format unknown — verify at the source" : candidate.Format == copyFormat
            ? "Matches your copy's format: " + copyFormat.DisplayName()
            : $"Different format: listed as {candidate.Format.Value.DisplayName()}; your copy is {copyFormat.DisplayName()}", true));
        if (candidate.Isbn.Length > 0) content.Children.Add(Label("ISBN " + candidate.Isbn, true));
        if (BookCover.IsWebUrl(candidate.SourceUrl)) content.Children.Add(new HyperlinkButton { Content = "View edition at source", NavigateUri = new(candidate.SourceUrl), Padding = new(0), HorizontalAlignment = HorizontalAlignment.Left });
        var use = Button(isbnMode ? "Use this ISBN" : "Use this cover", () =>
        {
            choose(candidate);
            status.Text = isbnMode ? $"ISBN {candidate.Isbn} selected. Your copy remains {copyFormat.DisplayName()}. Save the edition to keep it." : "Cover selected. Save to keep this artwork.";
            return Task.CompletedTask;
        });
        content.Children.Add(use); Grid.SetColumn(content, 1); row.Children.Add(content); results.Children.Add(row);
        if (isbnMode) return;
        use.IsEnabled = false;
        var placeholder = Label("Loading cover…");
        var frame = new Grid { Width = 100, Height = 150, VerticalAlignment = VerticalAlignment.Top };
        var image = new Image { Stretch = Stretch.Uniform };
        frame.Children.Add(placeholder); frame.Children.Add(image); row.Children.Add(frame);
        image.ImageOpened += (_, _) => { if (run == generation) { placeholder.Visibility = Visibility.Collapsed; use.IsEnabled = true; } };
        image.ImageFailed += (_, _) => { placeholder.Text = "Image unavailable"; use.IsEnabled = false; };
        _ = LoadAsync();
        async Task LoadAsync()
        {
            var path = await cache.GetUrlAsync(candidate.ImageUrl);
            if (run != generation) return;
            if (path is null) { placeholder.Text = "Image unavailable"; return; }
            try { image.Source = new BitmapImage(new Uri(path)); }
            catch { placeholder.Text = "Image unavailable"; }
        }
    }

    private void Stop()
    {
        generation++; pending?.Cancel(); pending = null;
        searchTitle.IsEnabled = searchIsbn.IsEnabled = previewUrl.IsEnabled = true; cancel.Visibility = Visibility.Collapsed;
    }
    public void CancelSearch() => Stop();
    private static TextBlock Label(string text, bool bold = false) => new() { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 13, FontWeight = bold ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal };
    private static TextBox Field(string label, string value) { var box = new TextBox { Header = label, Text = value, HorizontalAlignment = HorizontalAlignment.Stretch }; AutomationProperties.SetName(box, label); return box; }
    private static Button Button(string label, Func<Task> action) { var button = new Button { Content = Label(label, true), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center, MinHeight = 42 }; button.Click += async (_, _) => await action(); return button; }
}

public static class CoverSearchDialog
{
    public static async Task<string?> ChooseAsync(XamlRoot root, HttpClient http, CoverImageCache cache, Book book)
    {
        string? selected = null;
        var dialog = new ContentDialog { XamlRoot = root, Title = "Find a cover", PrimaryButtonText = "Save cover", CloseButtonText = "Cancel", IsPrimaryButtonEnabled = false, RequestedTheme = AppAppearance.Theme };
        var panel = new EditionSearchPanel(http, cache, book, false, candidate => { selected = candidate.ImageUrl; dialog.IsPrimaryButtonEnabled = true; });
        var scroll = new ScrollViewer { Content = panel, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        void Resize() { panel.Width = Math.Max(240, Math.Min(620, root.Size.Width - 100)); scroll.MaxHeight = Math.Max(220, root.Size.Height - 200); }
        void Changed(XamlRoot _, XamlRootChangedEventArgs __) => Resize();
        Resize(); root.Changed += Changed; dialog.Content = scroll; dialog.Resources["ContentDialogMaxWidth"] = 720d;
        try { return await dialog.ShowAsync() == ContentDialogResult.Primary ? selected : null; }
        finally { root.Changed -= Changed; panel.CancelSearch(); }
    }
}
