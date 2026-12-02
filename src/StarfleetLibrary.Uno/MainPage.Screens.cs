using StarfleetLibrary.Controls;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Media.Imaging;
using StarfleetLibrary.Core;
using Windows.Storage.Pickers;

namespace StarfleetLibrary.Uno;

public sealed partial class MainPage
{
    private void ShowDetail(Book book)
    {
        var current = store.Books.FirstOrDefault(b => b.Id == book.Id);
        if (current is null) { ShowNotice("This edition is no longer in your library.", true); return; }
        book = current;
        OpenDetails();
        PageTitle.Text = "Between the covers";
        PageSubtitle.Text = "Edition details and your reading journey.";
        var stack = new StackPanel { Spacing = 20 };
        var hero = new Grid { ColumnSpacing = 26 };
        hero.ColumnDefinitions.Add(new() { Width = new(148) });
        hero.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        hero.Children.Add(CoverImage(book, 148, 220));
        var title = new StackPanel { Spacing = 12, VerticalAlignment = VerticalAlignment.Center };
        title.Children.Add(Text(book.CatalogLabel(), 12, "Accent", true));
        title.Children.Add(Text(book.Title, 26, "Text", true));
        title.Children.Add(Text(book.Authors, 16));
        if (StoryArcs.Label(book) is { Length: > 0 } arcLabel) title.Children.Add(Text(arcLabel, 13, "Accent"));
        title.Children.Add(Text(Row(book).EditionLine, 13));
        title.Children.Add(Text($"{book.Ownership.DisplayName()}  ·  {book.ReadingStatus.DisplayName()}", 13, "Accent"));
        var copies = CoverGroups.CopiesOf(book, store.Books).OrderBy(copy => copy.AddedAt).ThenBy(copy => copy.Id).ToArray();
        if (copies.Length > 1)
        {
            var copyPicker = new ComboBox
            {
                Header = $"{copies.Length} copies · View a copy",
                ItemsSource = copies.Select(CoverGroups.CopyLabel).ToArray(),
                SelectedIndex = Array.FindIndex(copies, copy => copy.Id == book.Id),
                HorizontalAlignment = HorizontalAlignment.Stretch
            };
            AutomationProperties.SetName(copyPicker, "View a copy");
            AppAppearance.StylePicker(copyPicker);
            copyPicker.SelectionChanged += (_, _) => { if (copyPicker.SelectedIndex >= 0) ShowDetail(copies[copyPicker.SelectedIndex]); };
            title.Children.Add(copyPicker);
        }
        var edit = ActionButton(store.Accounts.IsEnabled ? "Edit your copy" : "Edit details", async (_, _) => await EditBookAsync(book, false), true);
        edit.IsEnabled = !store.IsReadOnly;
        title.Children.Add(edit);
        var findCover = ActionButton("Find a cover", async (_, _) =>
        {
            var url = await Controls.CoverSearchDialog.ChooseAsync(XamlRoot, http, covers, book);
            if (url is null) return;
            try
            {
                var updated = book with { CoverUrl = url };
                await store.SaveAsync(updated, book); rows.Remove(book.Id); ShowDetail(updated); ShowNotice("Cover updated. It will sync with your library.");
            }
            catch (Exception ex) { ShowNotice(ex.Message, true); }
        });
        findCover.IsEnabled = !store.IsReadOnly;
        if (store.Accounts.Library is { } account)
            title.Children.Add(ActionButton("Propose book or cover correction", async (_, _) => await AccountDialogs.OpenDefinitionAsync(account, book.DefinitionId)));
        else title.Children.Add(findCover);
        Grid.SetColumn(title, 1); hero.Children.Add(title);
        stack.Children.Add(Surface(hero));

        var reading = new StackPanel { Spacing = 14 };
        reading.Children.Add(Text("Your reading journey", 20, "Text", true));
        reading.Children.Add(Text(book.FinishedAt is { } date ? $"Finished {date.LocalDateTime:MMMM d, yyyy}" : book.ReadingStatus == ReadingStatus.Finished ? "Finished · date not recorded" : book.PageCount > 0 ? $"Page {book.CurrentPage:N0} of {book.PageCount:N0} · {book.Progress:P0}" : "Total page count is not recorded."));
        reading.Children.Add(new ProgressBar { Value = book.Progress * 100, Maximum = 100, Height = 5, Foreground = Brush("Accent") });
        var progress = new NumberBox { Header = "Current page", Value = book.CurrentPage, Minimum = 0, Maximum = book.PageCount > 0 ? book.PageCount : int.MaxValue, SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact, Width = 160, HorizontalAlignment = HorizontalAlignment.Left };
        AutomationProperties.SetAutomationId(progress, "ProgressPage");
        reading.Children.Add(progress);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        var save = ActionButton("Save progress", async (_, _) =>
        {
            if (double.IsNaN(progress.Value) || progress.Value != Math.Truncate(progress.Value)) { ShowNotice("Enter a whole page number.", true); return; }
            await SaveAndShowAsync(book with { CurrentPage = (int)progress.Value, ReadingStatus = progress.Value > 0 ? ReadingStatus.Reading : ReadingStatus.Unread, FinishedAt = null }, book);
        });
        var finish = ActionButton(book.ReadingStatus == ReadingStatus.Finished ? "Mark unread" : "Mark finished", async (_, _) =>
            await SaveAndShowAsync(book.ReadingStatus == ReadingStatus.Finished
                ? book with { ReadingStatus = ReadingStatus.Unread, CurrentPage = 0, FinishedAt = null }
                : book with { ReadingStatus = ReadingStatus.Finished, CurrentPage = book.PageCount > 0 ? book.PageCount : book.CurrentPage, FinishedAt = DateTimeOffset.Now }, book));
        save.IsEnabled = finish.IsEnabled = !store.IsReadOnly;
        actions.Children.Add(save); actions.Children.Add(finish); reading.Children.Add(actions);
        if (book.Rating > 0) reading.Children.Add(Text(new string('★', book.Rating) + new string('☆', 5 - book.Rating), 22, "Warning"));
        stack.Children.Add(Surface(reading));

        var edition = new StackPanel { Spacing = 12 };
        edition.Children.Add(Text("About this edition", 20, "Text", true));
        foreach (var pair in new[] { ("Main series", BookClassification.MainSeries(book).DisplayName()), ("Type", book.Kind == BookKind.Comic ? "COMIC" : "Book"), ("Book number", book.BookNumber), ("ISBN", book.Isbn), ("Publisher", book.Publisher), ("Year", book.PublicationYear), ("Edition", book.Edition), ("Added", book.AddedAt.LocalDateTime.ToString("MMMM d, yyyy")) })
            if (!string.IsNullOrWhiteSpace(pair.Item2))
            {
                var line = new Grid { ColumnSpacing = 16 };
                line.ColumnDefinitions.Add(new() { Width = new(110) }); line.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
                line.Children.Add(Text(pair.Item1, 13));
                var value = Text(pair.Item2, 14, "Text"); value.IsTextSelectionEnabled = true;
                Grid.SetColumn(value, 1); line.Children.Add(value); edition.Children.Add(line);
            }
        stack.Children.Add(Surface(edition));
        if (!string.IsNullOrWhiteSpace(book.Notes))
        {
            var notes = new StackPanel { Spacing = 12 };
            notes.Children.Add(Text("Notes", 20, "Text", true));
            var noteText = Text(book.Notes); noteText.IsTextSelectionEnabled = true;
            notes.Children.Add(noteText); stack.Children.Add(Surface(notes));
        }
        var delete = ActionButton("Remove from library", async (_, _) =>
        {
            if (!await ConfirmAsync("Remove this edition?", $"Remove “{book.Title}” and its reading log from your library?", "Remove")) return;
            try { await store.DeleteAsync(book.Id, book); rows.Remove(book.Id); ReturnFromDetails(); ShowNotice("Edition removed."); }
            catch (Exception ex) { ShowNotice(ex.Message, true); }
        });
        delete.IsEnabled = !store.IsReadOnly;
        stack.Children.Add(delete);
        DetailBody.Children.Add(new ScrollViewer { Content = stack, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, HorizontalContentAlignment = HorizontalAlignment.Stretch });
    }

    private UIElement CoverImage(Book book, double width, double height)
    {
        var panel = new Grid { Width = width, Height = height, CornerRadius = new(6), Background = Brush("SurfaceMuted"), VerticalAlignment = VerticalAlignment.Top };
        panel.Children.Add(new FontIcon { Glyph = "\uE8F1", FontSize = 36, Foreground = Brush("Faint") });
        var row = Row(book);
        var image = new Image { DataContext = row, Stretch = Microsoft.UI.Xaml.Media.Stretch.Uniform };
        image.SetBinding(Image.SourceProperty, new Microsoft.UI.Xaml.Data.Binding { Path = new("Cover") });
        image.Loaded += CoverLoaded;
        panel.Children.Add(image);
        return panel;
    }

    private async Task SaveAndShowAsync(Book book, Book expected)
    {
        try { await store.SaveAsync(book, expected); ShowDetail(book); ShowNotice("Reading log updated."); }
        catch (Exception ex) { ShowNotice(ex.Message, true); }
    }

    private async Task<bool> ConfirmAsync(string title, string message, string action)
    {
        var dialog = new ContentDialog { XamlRoot = XamlRoot, Title = title, Content = Text(message, 14, "Text"), PrimaryButtonText = action, CloseButtonText = "Cancel", DefaultButton = ContentDialogButton.Close, RequestedTheme = AppAppearance.Theme };
        return await dialog.ShowAsync() == ContentDialogResult.Primary;
    }

    private void ShowLookup()
    {
        if (store.Accounts.IsEnabled) { ShowAccountCatalog(); return; }
        var stack = new StackPanel { Spacing = 20 };
        var form = new StackPanel { Spacing = 16 };
        form.Children.Add(Text("An ISBN is all you need", 22, "Text", true));
        form.Children.Add(Text("Find edition details from Open Library, or see whether you already own a copy."));
        var isbn = new TextBox { Header = "ISBN-10 or ISBN-13", PlaceholderText = "978…", MaxWidth = 420, HorizontalAlignment = HorizontalAlignment.Stretch };
        AutomationProperties.SetAutomationId(isbn, "LookupIsbn");
        form.Children.Add(isbn);
        var feedback = Text("");
        var matchesPanel = new StackPanel { Spacing = 12 };
        Button? find = null;
        find = ActionButton("Look up edition", async (_, _) =>
        {
            matchesPanel.Children.Clear();
            if (!IsbnUtility.IsValid(isbn.Text)) { feedback.Text = "Enter a valid ISBN-10 or ISBN-13."; return; }
            var matches = CatalogMatcher.ExactMatches(isbn.Text, store.Books);
            if (matches.Count > 0)
            {
                feedback.Text = $"{matches.Count} matching edition(s) already in your library.";
                foreach (var match in matches)
                    matchesPanel.Children.Add(ActionButton($"{match.Title} · {match.Format.DisplayName()} · {match.Ownership.DisplayName()}", (_, _) => ShowDetail(match)));
                matchesPanel.Children.Add(ActionButton("Add a separate copy", async (_, _) => await EditBookAsync(matches[0] with { Id = Guid.NewGuid(), AddedAt = DateTimeOffset.Now, CurrentPage = 0, ReadingStatus = ReadingStatus.Unread, FinishedAt = null, Rating = 0 }, true)));
                return;
            }
            find!.IsEnabled = false;
            feedback.Text = "Searching Open Library…";
            try
            {
                var found = await lookup.FindAsync(isbn.Text);
                feedback.Text = $"Found: {found.Title} · {found.Authors}. Review the metadata before saving.";
                var editions = CatalogMatcher.PossibleOtherEditions(found, store.Books);
                if (editions.Count > 0) feedback.Text += $" You also have {editions.Count} possible other edition(s).";
                var add = ActionButton("Review and add", async (_, _) => await EditBookAsync(found, true), true);
                add.IsEnabled = !store.IsReadOnly; matchesPanel.Children.Add(add);
            }
            catch (Exception ex)
            {
                feedback.Text = ex.Message;
                matchesPanel.Children.Add(ActionButton("Enter details manually", async (_, _) => await EditBookAsync(new Book { Isbn = IsbnUtility.Normalize(isbn.Text) }, true)));
            }
            finally { find.IsEnabled = true; }
        }, true);
        form.Children.Add(find); form.Children.Add(feedback); form.Children.Add(matchesPanel);
        stack.Children.Add(Surface(form));
        stack.Children.Add(Text("Open Library is a general book database. Review the title, series, format and cover before adding an edition. ISBNs are sent only when you request a lookup."));
        ScrollBody(stack);
    }

    private void ShowInsights()
    {
        var all = store.Books;
        var owned = all.Where(b => b.Ownership == OwnershipStatus.Owned).ToArray();
        var stack = new StackPanel { Spacing = 20 };
        var stats = new Grid { ColumnSpacing = 16, RowSpacing = 16 };
        stats.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) }); stats.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        stats.RowDefinitions.Add(new()); stats.RowDefinitions.Add(new());
        var values = new[] { ("ON YOUR SHELVES", owned.Length, "Books and comics, all editions"), ("STORIES FINISHED", owned.Count(b => b.ReadingStatus == ReadingStatus.Finished), "Every finished edition counts"), ("READING NOW", owned.Count(b => b.ReadingStatus == ReadingStatus.Reading), "Your current adventures"), ("ON THE WISHLIST", all.Count(b => b.Ownership == OwnershipStatus.Wishlist), "Something to look forward to") };
        for (int i = 0; i < values.Length; i++)
        {
            var stat = new StackPanel { Spacing = 8 };
            stat.Children.Add(Text(values[i].Item1, 10, "Accent", true)); stat.Children.Add(Text(values[i].Item2.ToString("N0"), 36, "Text", true)); stat.Children.Add(Text(values[i].Item3, 12));
            var card = Surface(stat); Grid.SetColumn(card, i % 2); Grid.SetRow(card, i / 2); stats.Children.Add(card);
        }
        stack.Children.Add(stats);
        var series = new StackPanel { Spacing = 16 };
        series.Children.Add(Text("Explore your universe", 22, "Text", true));
        series.Children.Add(Text($"{owned.Count(b => b.Kind == BookKind.Book)} books  ·  {owned.Count(b => b.Kind == BookKind.Comic)} comics  ·  {owned.Count(b => b.Format == BookFormat.Ebook)} e-books"));
        foreach (var group in owned.GroupBy(b => b.Series).OrderByDescending(g => g.Count()))
        {
            var row = new StackPanel { Spacing = 7 };
            row.Children.Add(Text($"{group.Key.DisplayName()}  ·  {group.Count()} editions / {group.Count(b => b.ReadingStatus == ReadingStatus.Finished)} finished", 13, "Text"));
            row.Children.Add(new ProgressBar { Value = group.Count(), Maximum = Math.Max(1, owned.Length), Height = 5, Foreground = Brush("Accent") });
            series.Children.Add(row);
        }
        stack.Children.Add(Surface(series));
        var finished = new StackPanel { Spacing = 12 };
        finished.Children.Add(Text("Finished stories", 22, "Text", true));
        foreach (var book in owned.Where(b => b.ReadingStatus == ReadingStatus.Finished).OrderByDescending(b => b.FinishedAt))
        {
            var button = ActionButton($"{book.Title}  ·  {(book.FinishedAt?.LocalDateTime.ToString("MMM d, yyyy") ?? "Date not recorded")}", (_, _) => ShowDetail(book));
            button.HorizontalAlignment = HorizontalAlignment.Stretch; button.HorizontalContentAlignment = HorizontalAlignment.Left;
            button.Content = Text((string)button.Content, 14, "Text"); finished.Children.Add(button);
        }
        if (!owned.Any(b => b.ReadingStatus == ReadingStatus.Finished)) finished.Children.Add(Text("Your completed books will appear here."));
        stack.Children.Add(Surface(finished));
        ScrollBody(stack);
    }

    private void ShowSettings()
    {
        var stack = new StackPanel { Spacing = 20 };
        var appearance = new StackPanel { Spacing = 12 };
        stack.Children.Add(Surface(AccountSettings()));
        appearance.Children.Add(Text("Appearance", 22, "Text", true));
        appearance.Children.Add(Text("Choose light or dark, or follow this device's system setting."));
        var theme = Picker("Appearance", ["System", "Light", "Dark"], (int)AppAppearance.Mode);
        theme.SelectionChanged += (_, _) =>
        {
            if (theme.SelectedIndex < 0) return;
            try { AppAppearance.Save((AppearanceMode)theme.SelectedIndex); }
            catch { ShowNotice("Your appearance preference could not be saved. Please try again.", true); }
        };
        appearance.Children.Add(theme); stack.Children.Add(Surface(appearance));
        var backup = new StackPanel { Spacing = 14 };
        backup.Children.Add(Text("Keep your library safe", 22, "Text", true));
        backup.Children.Add(Text("Export a backup of every edition, note and reading log. Image files are stored separately; backups include cover URLs, but do not embed local artwork."));
        var export = ActionButton("Export catalog backup", async (_, _) => await ExportAsync(), true);
        export.IsEnabled = !store.IsReadOnly; backup.Children.Add(export);
        var transfer = ActionButton("Export library with covers", async (_, _) => await ExportTransferAsync());
        transfer.IsEnabled = !store.IsReadOnly; backup.Children.Add(transfer);
        backup.Children.Add(Text("Use the ZIP export to import your original collection into your online account. It includes local covers, separate copies, wishlist entries, notes and reading progress.", 12));
        var restore = ActionButton("Restore from backup", async (_, _) => await RestoreAsync()); restore.IsEnabled = !store.IsReadOnly && !store.Accounts.IsEnabled; backup.Children.Add(restore);
        backup.Children.Add(Text("Restoring replaces this library after confirmation. A copy of the current library is saved in the Backups folder first. Changes also sync to your connected devices.", 12));
        stack.Children.Add(Surface(backup));
        if (!store.Accounts.IsEnabled) stack.Children.Add(Surface(SyncSettings()));
        var local = new StackPanel { Spacing = 14 };
        local.Children.Add(Text("A library of your own", 22, "Text", true));
        local.Children.Add(Text($"{store.Books.Count} editions stored on this PC. Private sync keeps your collection and wishlist available on your connected devices."));
        local.Children.Add(ActionButton("Open library folder", async (_, _) =>
        {
            try { await Windows.System.Launcher.LaunchFolderPathAsync(store.Root); }
            catch (Exception ex) { ShowNotice(ex.Message, true); }
        }));
        stack.Children.Add(Surface(local));
        var about = new StackPanel { Spacing = 12 };
        about.Children.Add(Text("Starfleet Library", 22, "Text", true));
        about.Children.Add(Text("Your personal Star Trek library"));
        about.Children.Add(Text("A local copy stays on this device. When private sync is connected, editions and cover images are shared with your iPhone."));
        stack.Children.Add(Surface(about));
        var danger = new StackPanel { Spacing = 12 };
        danger.Children.Add(Text("Delete Library", 22, "Danger", true));
        danger.Children.Add(Text("Warning: this removes every book and comic from your collection and wishlist, including notes and reading history.", 14, "Danger", true));
        danger.Children.Add(Text("When sync is connected, these deletions also reach your other devices and the web library. A local backup is saved first; restoring it is a separate action.", 14, "Danger"));
        var clear = ActionButton("Delete Library", async (_, _) =>
        {
            if (!await ConfirmDeleteLibraryAsync()) return;
            try { await store.ReplaceAsync([]); rows.Clear(); Navigate("Collection"); ShowNotice("Library deleted. A backup is in your Backups folder. Connected devices will receive these deletions."); }
            catch (Exception ex) { ShowNotice(ex.Message, true); }
        });
        clear.Style = DeleteButtonStyle();
        clear.Background = Brush("DangerFill"); clear.Foreground = Brush("OnFill"); clear.BorderBrush = Brush("Danger");
        AutomationProperties.SetAutomationId(clear, "DeleteLibrary");
        clear.IsEnabled = !store.IsReadOnly && store.Books.Count > 0 && !store.Accounts.IsEnabled; danger.Children.Add(clear);
        if (store.Accounts.IsEnabled) danger.Children.Add(Text("Remove individual copies from their details. Bulk deletion is unavailable for account libraries.", 14, "Danger"));
        var dangerCard = Surface(danger); dangerCard.Background = Brush("DangerSurface"); dangerCard.BorderBrush = Brush("Danger"); dangerCard.BorderThickness = new Thickness(2);
        stack.Children.Add(dangerCard);
        ScrollBody(stack);
    }

    private static Style DeleteButtonStyle()
    {
        var style = new Style(typeof(Button));
        style.Setters.Add(new Setter(Control.BackgroundProperty, Brush("DangerFill")));
        style.Setters.Add(new Setter(Control.ForegroundProperty, Brush("OnFill")));
        style.Setters.Add(new Setter(Control.BorderBrushProperty, Brush("Danger")));
        return style;
    }

    private async Task<bool> ConfirmDeleteLibraryAsync()
    {
        var panel = new StackPanel { Spacing = 14, MaxWidth = 440 };
        panel.Children.Add(Text($"Delete all {store.Books.Count} editions?", 20, "Danger", true));
        panel.Children.Add(Text("Your collection, wishlist, notes and reading history will be removed. When sync is connected, the deletions also apply to your other devices and the web library.", 14, "Danger", true));
        panel.Children.Add(Text("A backup is saved on this PC before deletion. You would need to restore that backup to recover the library.", 14));
        var input = new TextBox { Header = "Type DELETE to confirm", PlaceholderText = "DELETE", MaxLength = 6 };
        panel.Children.Add(input);
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot, Title = "Warning: Delete Library", RequestedTheme = AppAppearance.Theme,
            Content = panel, PrimaryButtonText = "Delete Library", PrimaryButtonStyle = DeleteButtonStyle(),
            CloseButtonText = "Cancel", DefaultButton = ContentDialogButton.Close, IsPrimaryButtonEnabled = false
        };
        input.TextChanged += (_, _) => dialog.IsPrimaryButtonEnabled = input.Text.Equals("DELETE", StringComparison.Ordinal);
        return await dialog.ShowAsync() == ContentDialogResult.Primary;
    }

    private async Task ExportAsync()
    {
        try
        {
            var picker = new FileSavePicker { SuggestedFileName = $"Starfleet-Library-{DateTime.Now:yyyy-MM-dd}", SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
            picker.FileTypeChoices.Add("Library backup", new List<string> { ".json" });
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow));
            var file = await picker.PickSaveFileAsync();
            if (file is null) return;
            await File.WriteAllBytesAsync(file.Path, CatalogBackup.Encode(store.Books));
            ShowNotice($"Exported {store.Books.Count} editions to {file.Name}.");
        }
        catch (Exception ex) { ShowNotice("Backup failed. " + ex.Message, true); }
    }

    private async Task ExportTransferAsync()
    {
        try
        {
            var picker = new FileSavePicker { SuggestedFileName = $"Starfleet-Library-Transfer-{DateTime.Now:yyyy-MM-dd}", SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
            picker.FileTypeChoices.Add("Library with cover images", new List<string> { ".zip" });
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow));
            var file = await picker.PickSaveFileAsync(); if (file is null) return;
            ShowNotice("Preparing your collection and cover images…");
            var results = await CatalogTransfer.WritePartsAsync(part =>
            {
                var path = part == 0 ? file.Path : Path.Combine(Path.GetDirectoryName(file.Path)!, Path.GetFileNameWithoutExtension(file.Path) + $"-part{part + 1}-{Guid.NewGuid():N}.zip");
                return Task.FromResult<Stream>(new FileStream(path, part == 0 ? FileMode.Create : FileMode.CreateNew, FileAccess.Write));
            }, store.Books, (book, _) => covers.GetAsync(book));
            var missing = results.Sum(r => r.MissingCovers);
            ShowNotice($"Exported {results.Sum(r => r.Books)} copies and {results.Sum(r => r.Covers)} covers in {results.Count} ZIP file(s), starting with {file.Name}." +
                (results.Count > 1 ? " Upload each ZIP; the additional parts are in the same folder." : "") +
                (missing > 0 ? $" {missing} covers were unavailable; their book records are included." : ""));
        }
        catch (Exception error) { ShowNotice("The transfer export could not be completed. " + error.Message, true); }
    }

    private async Task RestoreAsync()
    {
        try
        {
            var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
            picker.FileTypeFilter.Add(".json");
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow));
            var file = await picker.PickSingleFileAsync();
            if (file is null) return;
            var restored = await new CatalogRepository(file.Path).LoadAsync();
            if (!await ConfirmAsync("Restore this catalog?", $"Replace {store.Books.Count} editions with {restored.Count} editions from {file.Name}? A backup of this catalog will be saved first.", "Restore")) return;
            await store.ReplaceAsync(restored);
            rows.Clear(); Navigate("Collection"); ShowNotice($"Restored {restored.Count} editions.");
        }
        catch (Exception ex) { ShowNotice("Restore failed. " + ex.Message, true); }
    }
}
