using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using StarfleetLibrary.Accounts;
using StarfleetLibrary.Controls;
using StarfleetLibrary.Core;
using Windows.ApplicationModel.DataTransfer;

namespace StarfleetLibrary.Mobile;

public sealed partial class MainPage
{
    private async Task ShowFriendsAsync(AccountSession session)
    {
        using var http = AccountApi.Open(session);
        var api = new AccountApi(http);
        var notice = "";
        while (true)
        {
            var profile = await api.SharingAsync();
            var panel = new StackPanel { Spacing = 12 };
            var dialog = new ContentDialog
            {
                XamlRoot = XamlRoot, RequestedTheme = AppAppearance.Theme, Title = "Friends and sharing",
                CloseButtonText = "Done", Content = new ScrollViewer { Content = panel }
            };
            Func<Task>? selected = null;
            var status = Txt(notice, 14, "Accent");
            AutomationProperties.SetLiveSetting(status, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
            panel.Children.Add(status);
            notice = "";

            void Action(string label, Func<Task> run, bool primary = false) =>
                panel.Children.Add(Btn(label, (_, _) => { selected = run; dialog.Hide(); }, primary));
            void Section(string label) => panel.Children.Add(Txt(label, 18, "Text", true));
            void Copy(string label, string value) => panel.Children.Add(Btn(label, (_, _) =>
            {
                try
                {
                    var data = new DataPackage();
                    data.SetText(value);
                    Clipboard.SetContent(data);
                    status.Text = "Copied to the clipboard.";
                }
                catch { status.Text = "Select the text and use Copy."; }
            }));
            void Selectable(string value)
            {
                var text = Txt(value, 15, "Text");
                text.IsTextSelectionEnabled = true;
                panel.Children.Add(text);
            }

            Section("My friends");
            foreach (var friend in profile.Relationships.Where(person => person.Status == "friends"))
            {
                Action($"View {friend.DisplayName}’s collection", async () =>
                    await FriendCollectionDialog(await api.FriendCollectionAsync(friend.Id), session.Origin()).ShowAsync());
                Action($"Remove {friend.DisplayName}", async () =>
                {
                    if (await Confirm("Remove friend?", $"End your friendship with {friend.DisplayName}?", "Remove"))
                        await api.RemoveRelationshipAsync(friend.Id);
                });
            }
            if (!profile.Relationships.Any(person => person.Status == "friends"))
                panel.Children.Add(Txt("Accept a friend request to browse each other’s collections."));

            var requests = profile.Relationships.Where(person => person.Status is "incoming" or "outgoing").ToArray();
            if (requests.Length > 0) Section("Friend requests");
            foreach (var request in requests)
            {
                bool incoming = request.Status == "incoming";
                panel.Children.Add(Txt(request.DisplayName + (incoming ? " wants to be friends." : " · Request sent"), 15, "Text", true));
                if (incoming) Action("Accept", () => api.AcceptFriendAsync(request.Id), true);
                Action(incoming ? "Decline" : "Cancel request", () => api.RemoveRelationshipAsync(request.Id));
            }

            Section("Add a friend");
            panel.Children.Add(Txt("Give someone your friend code or enter theirs below."));
            Selectable(profile.FriendCode);
            Copy("Copy my friend code", profile.FriendCode);
            var code = Field(panel, "Their friend code", "");
            var send = Btn("Send friend request", (_, _) =>
            {
                selected = async () =>
                {
                    await api.RequestFriendAsync(code.Text.Trim());
                    notice = "Your friends and requests are up to date.";
                };
                dialog.Hide();
            }, true);
            send.IsEnabled = false;
            code.TextChanged += (_, _) => send.IsEnabled = !string.IsNullOrWhiteSpace(code.Text);
            panel.Children.Add(send);

            Section("Public collection");
            panel.Children.Add(Txt("Anyone with your public link can see your owned books and copy counts. Your wishlist, reading history, ratings and notes stay private."));
            if (profile.PublicToken is { } token)
            {
                var path = profile.PublicHandle is { Length: > 0 } handle
                    ? "u/" + Uri.EscapeDataString(handle)
                    : "?view=shared&public=" + Uri.EscapeDataString(token);
                var link = new Uri(session.Origin(), path).AbsoluteUri;
                Selectable(link);
                Copy("Copy public link", link);
                Action("Turn off public sharing", () => api.SetPublicSharingAsync(false));
            }
            else Action("Make collection public", () => api.SetPublicSharingAsync(true));

            var handleField = Field(panel, "Public handle", profile.PublicHandle ?? "");
            handleField.MaxLength = 30;
            panel.Children.Add(Txt("Choose 3–30 letters, numbers or single hyphens for your collection link."));
            Action("Save handle", async () =>
            {
                await api.SetPublicHandleAsync(handleField.Text.Trim());
                notice = "Public handle saved.";
            });
            if (profile.PublicHandle is not null)
                Action("Clear handle", () => api.SetPublicHandleAsync(null));

            await dialog.ShowAsync();
            if (selected is null) return;
            try { await selected(); }
            catch (Exception error) when (error is HttpRequestException or AccountRequestException or TaskCanceledException)
            {
                notice = error.Message;
            }
        }
    }

    private ContentDialog FriendCollectionDialog(SharedCollection collection, Uri origin)
    {
        var panel = new Grid { RowSpacing = 10, Height = Math.Clamp(ActualHeight * .55, 200, 540) };
        panel.RowDefinitions.Add(new() { Height = GridLength.Auto });
        panel.RowDefinitions.Add(new() { Height = GridLength.Auto });
        panel.RowDefinitions.Add(new() { Height = new(1, GridUnitType.Star) });
        var search = new TextBox { PlaceholderText = "Search title, author or ISBN" };
        AutomationProperties.SetName(search, "Search this collection");
        panel.Children.Add(search);
        var summary = Txt("");
        Grid.SetRow(summary, 1);
        panel.Children.Add(summary);
        var list = new ListView { ItemTemplate = (DataTemplate)Resources["ShelfCard"], SelectionMode = ListViewSelectionMode.None };
        Grid.SetRow(list, 2);
        panel.Children.Add(list);
        var rows = collection.Editions.Select(edition => new FriendEditionRow(edition, origin)).ToArray();
        void Filter()
        {
            var query = search.Text.Trim();
            var matches = rows.Where(row => row.Matches(query)).ToArray();
            list.ItemsSource = matches;
            var copies = matches.Sum(row => row.Edition.Count);
            summary.Text = copies == 0 ? (query.Length == 0 ? "No owned books to show." : "No matching books.")
                : copies == 1 ? "1 copy" : $"{copies} copies";
        }
        search.TextChanged += (_, _) => Filter();
        Filter();
        return new ContentDialog
        {
            XamlRoot = XamlRoot, RequestedTheme = AppAppearance.Theme, Title = collection.DisplayName + "’s collection",
            Content = panel, CloseButtonText = "Back to friends", DefaultButton = ContentDialogButton.Close
        };
    }
}

public sealed class FriendEditionRow(SharedEdition edition, Uri origin) : IShelfCard
{
    public SharedEdition Edition => edition;
    public string Title => edition.Metadata.Title;
    public string Authors => edition.Metadata.Authors;
    public string Label => edition.Metadata.Kind == BookKind.Comic ? "COMIC" : edition.Metadata.Series.DisplayName();
    public string Format => edition.Metadata.Format.DisplayName() + (edition.Count > 1 ? $" ×{edition.Count}" : "");
    public string AccessibleName => $"{Title}, {Authors}, {Format}";
    public ImageSource? Cover => edition.Metadata.CoverAssetId is { Length: 64 } hash && hash.All(char.IsAsciiHexDigit)
        ? new BitmapImage(new Uri(origin, "api/covers/" + hash)) : null;
    public bool Matches(string query) => Title.Contains(query, StringComparison.OrdinalIgnoreCase)
        || Authors.Contains(query, StringComparison.OrdinalIgnoreCase) || edition.Metadata.Isbn.Contains(query, StringComparison.OrdinalIgnoreCase);
}
