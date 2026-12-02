using StarfleetLibrary.Accounts;
using StarfleetLibrary.Controls;
using StarfleetLibrary.Core;

namespace StarfleetLibrary.Mobile;

public sealed partial class MainPage
{
    private bool accountConnecting;
    private async Task InitializeAccountAsync()
    {
        try { store.Accounts.Restore(await AccountSessionStorage.ReadAsync()); }
        catch (Exception error) { SyncStatus.Content = "Saved sign-in could not be opened: " + error.Message; }
    }
    private async void AccountClicked(object sender, RoutedEventArgs e)
    {
        if (await LeaveEditor()) await ShowAccountMenuAsync();
    }
    private async Task ShowAccountMenuAsync()
    {
        if (accountConnecting || syncing || pairing) return;
        var account = store.Accounts.Library;
        var panel = new StackPanel { Spacing = 14 };
        panel.Children.Add(Txt(account is null ? "Use your library email and password to sync your collection and wishlist." : $"Signed in as {account.Session.Member.DisplayName}\n{account.PendingCount} changes waiting to sync."));
        var action = "";
        var dialog = new ContentDialog { XamlRoot = XamlRoot, RequestedTheme = AppAppearance.Theme, Title = "Library account", Content = new ScrollViewer { Content = panel }, CloseButtonText = "Close" };
        void Add(string name, string choice) => panel.Children.Add(Btn(name, (_, _) => { action = choice; dialog.Hide(); }));
        Add(account is null ? "Sign in" : "Sign in again / change account", "signin");
        if (account is not null)
        {
            Add("Friends and sharing", "friends");
            Add("Sync now / review changes", "sync"); Add("Community catalog and reviews", "catalog"); Add("Sign out", "signout");
        }
        if (store.Accounts.IsEnabled) Add("Open original paired library", "local");
        else panel.Children.Add(Txt("The original paired library stays separate. Signing in downloads only your account's collection."));
        await dialog.ShowAsync();
        try
        {
            switch (action)
            {
                case "signin": await SignInAccountAsync(); break;
                case "sync":
                    if (account is not null) await AccountDialogs.ReviewConflictsAsync(XamlRoot, account);
                    await SyncAsync(); break;
                case "catalog": if (account is not null) await AccountDialogs.OpenDefinitionAsync(account); break;
                case "friends" when account is not null: await ShowFriendsAsync(account.Session); break;
                case "local": store.Accounts.UseOriginalLibrary(); ShowShelf(); await SyncAsync(); break;
                case "signout" when account is not null:
                    if (!await Confirm("Sign out?", $"{account.PendingCount} unsent changes stay saved for this account on this iPhone. Sign in to the same account to resume them.", "Sign out")) return;
                    using (var client = AccountApi.Open(account.Session))
                    {
                        try { await new AccountApi(client).SignOutAsync(); } catch (Exception error) when (error is HttpRequestException or AccountRequestException or TaskCanceledException) { }
                    }
                    await AccountSessionStorage.DeleteAsync(); store.Accounts.SignOut(); ShowShelf(); SyncStatus.Content = "Sign in to your library · Tap here"; break;
            }
        }
        catch (Exception error) { await Message(error.Message); }
    }
    private async Task SignInAccountAsync()
    {
        accountConnecting = true;
        try
        {
            var session = await AccountDialogs.SignInAsync(XamlRoot); if (session is null) return;
            await AccountSessionStorage.SaveAsync(session); store.Accounts.Activate(session); ShowShelf();
        }
        finally { accountConnecting = false; }
        await SyncAsync();
    }
    private async Task SyncAccountAsync()
    {
        var account = store.Accounts.Library;
        if (account is null) { SyncStatus.Content = "Sign in to your library · Tap here"; return; }
        using var client = AccountApi.Open(account.Session); await account.SyncAsync(new AccountApi(client));
        SyncStatus.Content = account.Conflicts.Length > 0 ? $"{account.Conflicts.Length} changes need review · Tap here" : $"Synced {DateTime.Now:t} · {account.Session.Member.DisplayName}";
        if (!editing && !detail && !scanning) { if (numbering) RefreshNumbering(); else Refresh(); }
    }
    private async Task AddAccountBookAsync(string query = "")
    {
        editing = true;
        try
        {
            var account = store.Accounts.RequireLibrary();
            var edition = await AccountDialogs.ChooseEditionAsync(XamlRoot, account, shelf, query);
            if (edition is null) return;
            await account.AddAsync(edition, shelf); ShowShelf(); await SyncAsync();
        }
        catch (Exception error) { await Message(error.Message); }
        finally { editing = false; }
    }
    private async Task EditAccountCopyAsync(Book original, bool isNew)
    {
        if (isNew) { await AddAccountBookAsync(original.Isbn); return; }
        editing = true;
        try { var edited = await AccountDialogs.EditCopyAsync(XamlRoot, original); if (edited is not null && await Save(edited, original)) ShowDetail(edited); }
        catch (Exception error) { await Message(error.Message); }
        finally { editing = false; }
    }
}
