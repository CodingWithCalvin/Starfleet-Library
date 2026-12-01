using Microsoft.UI.Xaml.Automation;
using StarfleetLibrary.Core;
using StarfleetLibrary.Controls;

namespace StarfleetLibrary.Uno;

public sealed partial class MainPage
{
    private async Task EditBookAsync(Book original, bool isNew)
    {
        if (store.Accounts.IsEnabled)
        {
            if (isNew) { await AddAccountBookAsync(original.Isbn); return; }
            var edited = await StarfleetLibrary.Controls.AccountDialogs.EditCopyAsync(XamlRoot, original);
            if (edited is not null) await SaveAndShowAsync(edited, original);
            return;
        }
        if (store.IsReadOnly) { ShowNotice("This library is read only. " + store.LoadError, true); return; }
        var form = new StackPanel { Spacing = 16, Width = Math.Max(280, Math.Min(640, ActualWidth - 160)) };
        var title = Field("Title", "BookTitle", original.Title);
        var authors = Field("Authors", "BookAuthors", original.Authors);
        var isbn = Field("ISBN (optional)", "BookIsbn", original.Isbn);
        var year = Field("Publication year", "BookYear", original.PublicationYear);
        var publisher = Field("Publisher", "BookPublisher", original.Publisher);
        var edition = Field("Edition", "BookEdition", original.Edition);
        var number = Field("Book number", "BookNumber", original.BookNumber);
        var cover = Field("Cover image URL (optional)", "BookCoverUrl", original.CoverUrl ?? "");
        var notes = Field("Notes", "BookNotes", original.Notes); notes.AcceptsReturn = true; notes.TextWrapping = TextWrapping.Wrap; notes.Height = 120;
        var seriesValues = Enum.GetValues<TrekSeries>();
        var series = Picker("BookSeries", seriesValues.Select(v => v.DisplayName()), Array.IndexOf(seriesValues, BookClassification.MainSeries(original)), "Main series");
        var arcEditor = new StoryArcEditor(original);
        var kind = Picker("BookKind", ["Book", "COMIC"], (int)original.Kind, "Type");
        void UpdateArcHint() => arcEditor.UpdateSuggestion(original with { Title = title.Text, Isbn = isbn.Text, Series = seriesValues[series.SelectedIndex], Kind = (BookKind)kind.SelectedIndex });
        title.TextChanged += (_, _) => UpdateArcHint(); isbn.TextChanged += (_, _) => UpdateArcHint();
        series.SelectionChanged += (_, _) => UpdateArcHint(); kind.SelectionChanged += (_, _) => UpdateArcHint();
        var format = Picker("BookFormat", Enum.GetValues<BookFormat>().Select(v => v.DisplayName()), (int)original.Format, "Your copy's format");
        var ownership = Picker("BookOwnership", ["Owned", "Wishlist"], (int)original.Ownership, "Collection");
        var status = Picker("BookStatus", Enum.GetValues<ReadingStatus>().Select(v => v.DisplayName()), (int)original.ReadingStatus, "Reading status");
        var rating = Picker("BookRating", ["Not rated", "★", "★★", "★★★", "★★★★", "★★★★★"], original.Rating, "Rating");
        var pages = Number("Total pages (0 if unknown)", "BookPages", original.PageCount);
        var current = Number("Current page", "BookCurrentPage", original.CurrentPage);
        var finished = new CalendarDatePicker { Header = "Date finished (optional)", Date = original.FinishedAt, PlaceholderText = "No date recorded", HorizontalAlignment = HorizontalAlignment.Stretch };
        AutomationProperties.SetAutomationId(finished, "BookFinishedDate");
        var feedback = new InfoBar { IsOpen = false, IsClosable = false };
        form.Children.Add(Text(isNew ? "Make room for a new adventure." : "Update this edition and its reading log.", 14));
        form.Children.Add(feedback);
        form.Children.Add(isbn);
        form.Children.Add(format);
        var lookupButton = ActionButton("Fill details from ISBN", (_, _) => { });
        lookupButton.Click += async (_, _) =>
        {
            lookupButton.IsEnabled = false; feedback.IsOpen = false;
            try
            {
                var found = await lookup.FindAsync(isbn.Text);
                title.Text = found.Title; authors.Text = found.Authors; publisher.Text = found.Publisher;
                year.Text = found.PublicationYear; pages.Value = found.PageCount; cover.Text = found.CoverUrl ?? "";
                isbn.Text = found.Isbn; series.SelectedIndex = Array.IndexOf(seriesValues, found.Series);
                if (found.BookNumber.Length > 0) number.Text = found.BookNumber;
                feedback.Severity = InfoBarSeverity.Informational;
                feedback.Message = found.BookNumber.Length > 0 ? $"Found {found.Series.ShortName()} #{found.BookNumber}. Review the edition before saving." : "Metadata filled. No reliable book number was found; enter it from the cover if this is a numbered book.";
                feedback.IsOpen = true;
            }
            catch (Exception ex) { feedback.Severity = InfoBarSeverity.Error; feedback.Message = ex.Message; feedback.IsOpen = true; }
            finally { lookupButton.IsEnabled = true; }
        };
        form.Children.Add(lookupButton);
        Book SearchDraft() => original with { Title = title.Text, Authors = authors.Text, Isbn = isbn.Text, Format = (BookFormat)format.SelectedIndex, Publisher = publisher.Text, PublicationYear = year.Text };
        var isbnSearch = new EditionSearchPanel(http, covers, original, true, candidate =>
        {
            isbn.Text = candidate.Isbn;
            feedback.Severity = InfoBarSeverity.Informational; feedback.Message = "ISBN selected. Review the edition and save; use Fill details from ISBN if you also want metadata."; feedback.IsOpen = true;
        });
        var isbnExpander = new Expander { Header = "Find ISBN by title / author", Content = isbnSearch, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch };
        format.SelectionChanged += (_, _) => isbnSearch.SetQuery(SearchDraft());
        isbnExpander.Expanding += (_, _) => isbnSearch.SetQuery(SearchDraft());
        form.Children.Add(isbnExpander);
        form.Children.Add(title); form.Children.Add(authors);
        form.Children.Add(Pair(year, number));
        form.Children.Add(Pair(series, kind)); form.Children.Add(ownership);
        form.Children.Add(arcEditor);
        form.Children.Add(Pair(publisher, edition));
        form.Children.Add(Text("Reading log", 20, "Text", true));
        form.Children.Add(Pair(status, rating)); form.Children.Add(Pair(pages, current)); form.Children.Add(finished);
        var clearDate = ActionButton("Clear finished date", (_, _) => finished.Date = null); form.Children.Add(clearDate);
        form.Children.Add(Text("Artwork & notes", 20, "Text", true));
        form.Children.Add(cover);
        form.Children.Add(Text("Search by title even without an ISBN, or paste a direct image URL. A saved URL takes priority over Calibre artwork; the Calibre library is unchanged.", 12));
        var preview = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Left };
        preview.Content = CoverImage(original, 90, 134);
        var coverSearch = new EditionSearchPanel(http, covers, original, false, candidate =>
        {
            cover.Text = candidate.ImageUrl;
            preview.Content = CoverImage(SearchDraft() with { CoverUrl = candidate.ImageUrl }, 90, 134);
        });
        var coverExpander = new Expander { Header = "Find a replacement cover", Content = coverSearch, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch };
        format.SelectionChanged += (_, _) => coverSearch.SetQuery(SearchDraft());
        coverExpander.Expanding += (_, _) => coverSearch.SetQuery(SearchDraft());
        form.Children.Add(coverExpander);
        form.Children.Add(ActionButton("Preview cover", (_, _) =>
        {
            if (!string.IsNullOrWhiteSpace(cover.Text) && !BookCover.IsWebUrl(cover.Text))
            { feedback.Message = "Use an http or https image URL, or leave it blank for imported artwork / ISBN lookup."; feedback.Severity = InfoBarSeverity.Error; feedback.IsOpen = true; return; }
            preview.Content = CoverImage(original with { Isbn = isbn.Text.Trim(), CoverUrl = string.IsNullOrWhiteSpace(cover.Text) ? null : cover.Text.Trim() }, 90, 134);
        }));
        form.Children.Add(preview); form.Children.Add(notes);

        var scroll = new ScrollViewer { Content = form, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, MaxHeight = Math.Max(240, ActualHeight - 240) };
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot, Title = isNew ? "Add an edition" : "Edit edition", Content = scroll,
            PrimaryButtonText = isNew ? "Add to library" : "Save changes", CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.None, RequestedTheme = AppAppearance.Theme
        };
        dialog.Resources["ContentDialogMaxWidth"] = 740d;
        string? acknowledgedDuplicate = null;
        Book? saved = null;
        dialog.PrimaryButtonClick += async (_, args) =>
        {
            args.Cancel = true;
            var deferral = args.GetDeferral();
            try
            {
                feedback.IsOpen = false;
                if (new[] { pages.Value, current.Value }.Any(v => double.IsNaN(v) || v != Math.Truncate(v))) throw new InvalidOperationException("Page counts must be whole numbers.");
                if (!string.IsNullOrWhiteSpace(cover.Text) && !BookCover.IsWebUrl(cover.Text)) throw new InvalidOperationException("Use an http or https cover URL, or leave it empty.");
                var readingStatus = (ReadingStatus)status.SelectedIndex;
                var book = original with
                {
                    Title = title.Text.Trim(), Authors = authors.Text.Trim(), Isbn = IsbnUtility.Normalize(isbn.Text),
                    PublicationYear = year.Text.Trim(), Publisher = publisher.Text.Trim(), Edition = edition.Text.Trim(), BookNumber = number.Text.Trim(),
                    Series = seriesValues[series.SelectedIndex], Kind = (BookKind)kind.SelectedIndex, Format = (BookFormat)format.SelectedIndex,
                    StoryArcId = arcEditor.ArcId, StoryArcPart = arcEditor.Part,
                    Ownership = (OwnershipStatus)ownership.SelectedIndex, ReadingStatus = readingStatus,
                    PageCount = (int)pages.Value, CurrentPage = (int)current.Value, Rating = rating.SelectedIndex,
                    FinishedAt = readingStatus == ReadingStatus.Finished ? finished.Date : null,
                    CoverUrl = string.IsNullOrWhiteSpace(cover.Text) ? null : cover.Text.Trim(), Notes = notes.Text
                };
                if (book.ValidationError is { } error) throw new InvalidOperationException(error);
                var duplicates = CatalogMatcher.ExactMatches(book.Isbn, store.Books).Where(b => b.Id != book.Id).ToArray();
                var key = IsbnUtility.Canonical(book.Isbn);
                if (duplicates.Length > 0 && acknowledgedDuplicate != key)
                {
                    acknowledgedDuplicate = key;
                    feedback.Severity = InfoBarSeverity.Warning;
                    feedback.Message = $"You already have {duplicates.Length} edition(s) with this ISBN. Save again to keep a separate copy.";
                    feedback.IsOpen = true;
                    dialog.PrimaryButtonText = "Save separate copy";
                    scroll.ChangeView(null, 0, null);
                    return;
                }
                await store.SaveAsync(book, isNew ? null : original);
                saved = book;
                args.Cancel = false;
            }
            catch (Exception ex)
            {
                feedback.Message = ex.Message; feedback.Severity = InfoBarSeverity.Error; feedback.IsOpen = true;
                scroll.ChangeView(null, 0, null);
            }
            finally { deferral.Complete(); }
        };
        SizeChangedEventHandler resized = (_, _) =>
        {
            form.Width = Math.Max(280, Math.Min(640, ActualWidth - 160));
            scroll.MaxHeight = Math.Max(240, ActualHeight - 240);
        };
        SizeChanged += resized;
        try { await dialog.ShowAsync(); }
        finally { SizeChanged -= resized; isbnSearch.CancelSearch(); coverSearch.CancelSearch(); }
        if (saved is not null) { rows.Remove(saved.Id); ShowDetail(saved); ShowNotice(isNew ? "Edition added to your library." : "Edition updated."); }
    }

    private static TextBox Field(string label, string id, string value)
    {
        var field = new TextBox { Header = label, Text = value, HorizontalAlignment = HorizontalAlignment.Stretch };
        AutomationProperties.SetAutomationId(field, id); return field;
    }
    private static NumberBox Number(string label, string id, int value)
    {
        var field = new NumberBox { Header = label, Value = value, Minimum = 0, Maximum = int.MaxValue, SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact };
        AutomationProperties.SetAutomationId(field, id); return field;
    }
    private static Grid Pair(FrameworkElement left, FrameworkElement right)
    {
        var grid = new Grid { ColumnSpacing = 16 };
        grid.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) }); grid.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        grid.Children.Add(left); Grid.SetColumn(right, 1); grid.Children.Add(right); return grid;
    }
}
