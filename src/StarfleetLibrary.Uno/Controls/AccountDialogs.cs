using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using StarfleetLibrary.Accounts;
using StarfleetLibrary.Core;

namespace StarfleetLibrary.Controls;

public static class AccountDialogs
{
    private static TextBlock Text(string value) => new() { Text = value, TextWrapping = TextWrapping.Wrap, Foreground = AppAppearance.Brush("Text") };
    private static ComboBox Pick(string title, string[] values, int index) => AppAppearance.StylePicker(new() { Header = title, ItemsSource = values, SelectedIndex = index, HorizontalAlignment = HorizontalAlignment.Stretch });
    private static ContentDialog Dialog(XamlRoot root, string title, UIElement content) => new()
    { XamlRoot = root, RequestedTheme = AppAppearance.Theme, Title = title, Content = new ScrollViewer { Content = content, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled }, CloseButtonText = "Cancel" };

    public static async Task<AccountSession?> SignInAsync(XamlRoot root)
    {
        using var cancellation = new CancellationTokenSource();
        var status = Text("Opening secure sign-in in your browser…");
        var panel = new StackPanel { Spacing = 16 }; panel.Children.Add(status);
        var dialog = Dialog(root, "Sign in to Starfleet Library", panel);
        AccountSession? session = null;
        Task? pending = null;
        dialog.Opened += (_, _) => pending = Run();
        dialog.Closed += (_, _) => cancellation.Cancel();
        async Task Run()
        {
            try
            {
                session = await AccountApi.SignInAsync(AccountApi.DefaultOrigin,
#if __IOS__
                    "iPhone",
#else
                    "Windows",
#endif
                    async (url, code) =>
                    {
                        status.Text = $"Sign in in your browser and approve the connection showing {code}. Then return here.\n\nUse the same account as the website to see your collection and wishlist.";
                        if (!await Windows.System.Launcher.LaunchUriAsync(url)) throw new InvalidOperationException("The browser could not be opened. Close this dialog and retry.");
                    }, cancellation.Token);
                dialog.Hide();
            }
            catch (OperationCanceledException) { }
            catch (Exception error) { status.Text = error.Message; }
        }
        await dialog.ShowAsync(); cancellation.Cancel(); if (pending is not null) await pending;
        return session;
    }

    public static async Task<Book?> EditCopyAsync(XamlRoot root, Book book)
    {
        var panel = new StackPanel { Spacing = 12, MinWidth = 240 };
        panel.Children.Add(Text(book.Title + "\n" + book.Format.DisplayName() + " · " + book.Isbn));
        panel.Children.Add(Text("These details are private to your account. Changes to the shared book or its cover need community review."));
        var ownership = Pick("Shelf", ["Collection", "Wishlist"], (int)book.Ownership);
        var reading = Pick("Reading status", Enum.GetValues<ReadingStatus>().Select(x => x.DisplayName()).ToArray(), (int)book.ReadingStatus);
        var page = new NumberBox { Header = "Current page", Minimum = 0, Maximum = int.MaxValue, Value = book.CurrentPage };
        var rating = Pick("Rating", ["Unrated", "1 star", "2 stars", "3 stars", "4 stars", "5 stars"], book.Rating);
        var notes = new TextBox { Header = "Private notes", Text = book.Notes, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 100, MaxLength = 20000 };
        foreach (var control in new UIElement[] { ownership, reading, page, rating, notes }) panel.Children.Add(control);
        var error = Text(""); panel.Children.Add(error);
        var dialog = Dialog(root, "Edit your copy", panel); dialog.PrimaryButtonText = "Save copy";
        Book? result = null;
        dialog.PrimaryButtonClick += (_, args) =>
        {
            if (!double.IsFinite(page.Value) || page.Value != Math.Truncate(page.Value)) { error.Text = "Enter a whole page number."; args.Cancel = true; return; }
            result = book with { Ownership = (OwnershipStatus)ownership.SelectedIndex, ReadingStatus = (ReadingStatus)reading.SelectedIndex,
                CurrentPage = (int)page.Value, Rating = rating.SelectedIndex, Notes = notes.Text,
                FinishedAt = reading.SelectedIndex == (int)ReadingStatus.Finished ? book.FinishedAt ?? DateTimeOffset.Now : null };
            if (BookProjection.Copy(result).ValidationError is { } message) { error.Text = message; args.Cancel = true; result = null; }
        };
        return await dialog.ShowAsync() == ContentDialogResult.Primary ? result : null;
    }

    public static async Task<CatalogEdition?> ChooseEditionAsync(XamlRoot root, AccountLibrary library, OwnershipStatus shelf, string query = "")
    {
        using var http = AccountApi.Open(library.Session); var api = new AccountApi(http);
        using var cancellation = new CancellationTokenSource();
        var panel = new StackPanel { Spacing = 12, MinWidth = 240 };
        var search = new TextBox { Header = "Title or ISBN", Text = query, PlaceholderText = "Find an approved edition" };
        var status = Text("Choose the edition that matches your copy, including its format.");
        var results = new StackPanel { Spacing = 10 }; CatalogEdition? selected = null;
        var find = new Button { Content = "Search catalog", HorizontalAlignment = HorizontalAlignment.Stretch };
        panel.Children.Add(search); panel.Children.Add(find); panel.Children.Add(status); panel.Children.Add(results);
        var contribute = new HyperlinkButton { Content = "Missing book or incorrect details? Submit for review", NavigateUri = new Uri(library.Session.Origin(), "?view=catalog"), HorizontalAlignment = HorizontalAlignment.Stretch };
        panel.Children.Add(contribute);
        var dialog = Dialog(root, "Add to " + (shelf == OwnershipStatus.Wishlist ? "Wishlist" : "Collection"), panel);
        dialog.PrimaryButtonText = "Add selected edition"; dialog.IsPrimaryButtonEnabled = false;
        dialog.Closed += (_, _) => cancellation.Cancel();
        async Task Search()
        {
            find.IsEnabled = false; selected = null; dialog.IsPrimaryButtonEnabled = false; results.Children.Clear(); status.Text = "Searching approved editions…";
            try
            {
                var editions = await api.SearchAsync(search.Text.Trim(), cancellation.Token);
                status.Text = editions.Length == 0 ? "No approved editions match. Submit a definition on the website; it must be approved before you can add it." : "Select the correct format and ISBN.";
                foreach (var edition in editions)
                {
                    var m = edition.Metadata; var count = library.Books.Count(b => b.DefinitionId == edition.Id);
                    var button = new Button { Content = Text($"{m.Title}\n{m.Authors}\n{m.Format.DisplayName()} · {m.Isbn}\n{count} copies already in your library"), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left };
                    button.Click += (_, _) => { selected = edition; status.Text = $"Selected: {m.Title} · {m.Format.DisplayName()} · {m.Isbn}"; dialog.IsPrimaryButtonEnabled = true; };
                    results.Children.Add(button);
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception error) { status.Text = error.Message; }
            finally { find.IsEnabled = true; }
        }
        find.Click += async (_, _) => await Search();
        dialog.Opened += async (_, _) => { if (query.Length > 0) await Search(); };
        return await dialog.ShowAsync() == ContentDialogResult.Primary ? selected : null;
    }

    public static async Task ReviewConflictsAsync(XamlRoot root, AccountLibrary library)
    {
        foreach (var conflict in library.Conflicts)
        {
            string Describe(CollectionCopy? copy) => copy is null || copy.Deleted ? "Removed" : $"{copy.Ownership.DisplayName()} · {copy.ReadingStatus.DisplayName()} · Page {copy.CurrentPage}\nRating: {copy.Rating}\n{copy.Notes}";
            var title = library.Editions.FirstOrDefault(e => e.Id == conflict.Local.EditionId)?.Metadata.Title ?? "Copy changed";
            var dialog = Dialog(root, title, Text(conflict.Reason + "\n\nTHIS DEVICE\n" + Describe(conflict.Local) + "\n\nOTHER DEVICE\n" + Describe(conflict.Remote)));
            dialog.PrimaryButtonText = "Keep this device's version"; dialog.SecondaryButtonText = "Use other version"; dialog.CloseButtonText = "Later";
            var result = await dialog.ShowAsync(); if (result == ContentDialogResult.None) return;
            await library.ResolveAsync(conflict, result == ContentDialogResult.Primary);
        }
    }
    public static async Task<bool> OpenDefinitionAsync(AccountLibrary library, Guid? id = null) => await Windows.System.Launcher.LaunchUriAsync(
        new Uri(library.Session.Origin(), id is null ? "?view=catalog" : "?view=catalog&definition=" + id));
}
