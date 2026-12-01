using StarfleetLibrary.Accounts;
using StarfleetLibrary.Controls;
using StarfleetLibrary.Core;

namespace StarfleetLibrary.Uno;

public sealed partial class MainPage
{
    private bool accountConnecting;
    private async Task InitializeAccountAsync()
    {
        try
        {
            store.Accounts.Restore(await AccountSessionStorage.ReadAsync(store.Root));
            if (!File.Exists(Path.Combine(store.Root, "library-mode.txt")) && store.Books.Count == 0 && !store.IsReadOnly) store.Accounts.SignOut();
        }
        catch (Exception error) { syncMessage = "Saved sign-in could not be opened: " + error.Message; }
    }
    private StackPanel AccountSettings()
    {
        var panel = new StackPanel { Spacing = 14 };
        var account = store.Accounts.Library;
        panel.Children.Add(Text("Your library account", 22, "Text", true));
        panel.Children.Add(Text(account is null ? "Sign in with the same provider on the website, Windows and iPhone. Your collection and wishlist follow your account." : $"Signed in as {account.Session.Member.DisplayName}. {account.PendingCount} changes waiting to sync."));
        panel.Children.Add(ActionButton(account is null ? "Sign in" : "Sign in again / change account", async (_, _) => await SignInAccountAsync(), true));
        if (account is not null)
        {
            syncStatus = Text(syncMessage); panel.Children.Add(syncStatus);
            panel.Children.Add(ActionButton("Sync now / review changes", async (_, _) => await SyncLibraryAsync(true)));
            panel.Children.Add(ActionButton("Community catalog and approvals", async (_, _) => await AccountDialogs.OpenDefinitionAsync(account)));
            panel.Children.Add(ActionButton("Import original collection", async (_, _) => await Windows.System.Launcher.LaunchUriAsync(new Uri(account.Session.Origin(), "?view=import"))));
            panel.Children.Add(ActionButton("Sign out", async (_, _) =>
            {
                if (syncRunning || accountConnecting) { ShowNotice("Wait for synchronization to finish before signing out."); return; }
                if (!await ConfirmAsync("Sign out?", $"{account.PendingCount} unsent changes will remain saved for this account on this PC. Sign in to the same account to resume them.", "Sign out")) return;
                try
                {
                    using var client = AccountApi.Open(account.Session);
                    try { await new AccountApi(client).SignOutAsync(); } catch (Exception error) when (error is HttpRequestException or AccountRequestException or TaskCanceledException) { }
                    await AccountSessionStorage.DeleteAsync(store.Root); store.Accounts.SignOut(); rows.Clear(); Navigate("Settings"); AddBookButton.IsEnabled = false;
                }
                catch (Exception error) { ShowNotice(error.Message, true); }
            }));
        }
        if (store.Accounts.IsEnabled)
        {
            panel.Children.Add(Text("Your original local collection remains separate. Open it to export a backup, then import that file into your account on the website."));
            panel.Children.Add(ActionButton("Open original local library", (_, _) =>
            {
                if (syncRunning || accountConnecting) { ShowNotice("Wait for synchronization to finish before switching libraries."); return; }
                store.Accounts.UseOriginalLibrary(); rows.Clear(); AddBookButton.IsEnabled = !store.IsReadOnly; Navigate("Collection");
            }));
        }
        return panel;
    }
    private async Task SignInAccountAsync()
    {
        if (syncRunning || accountConnecting) { ShowNotice("Wait for synchronization to finish, then try again."); return; }
        accountConnecting = true;
        try
        {
            var session = await AccountDialogs.SignInAsync(XamlRoot); if (session is null) return;
            await AccountSessionStorage.SaveAsync(store.Root, session); store.Accounts.Activate(session);
            rows.Clear(); AddBookButton.IsEnabled = !store.IsReadOnly; Navigate("Collection");
        }
        catch (Exception error) { ShowNotice(error.Message, true); }
        finally { accountConnecting = false; }
        await SyncLibraryAsync(false);
    }
    private async Task SyncAccountAsync(bool review)
    {
        var account = store.Accounts.RequireLibrary();
        using var client = AccountApi.Open(account.Session); var api = new AccountApi(client);
        syncMessage = "Syncing your account…"; UpdateSyncStatus();
        await account.SyncAsync(api);
        if (review && account.Conflicts.Length > 0) { await AccountDialogs.ReviewConflictsAsync(XamlRoot, account); await account.SyncAsync(api); }
        syncMessage = account.Conflicts.Length > 0 ? $"{account.Conflicts.Length} changes need review. Open Settings → Sync now." : $"Synced {DateTime.Now:t} · {account.Session.Member.DisplayName}";
        rows.Clear();
        if (!detailOpen && section == "Missing books") RefreshNumberedBooks();
        if (!detailOpen && section is "Collection" or "Wishlist" or "Reading now") { var offset = CaptureBodyScroll(); RefreshResults(); RestoreBodyScroll(offset); }
    }
    private async Task AddAccountBookAsync(string query = "")
    {
        try
        {
            var account = store.Accounts.RequireLibrary();
            var shelf = section == "Wishlist" ? OwnershipStatus.Wishlist : OwnershipStatus.Owned;
            var edition = await AccountDialogs.ChooseEditionAsync(XamlRoot, account, shelf, query);
            if (edition is null) return;
            await account.AddAsync(edition, shelf); Navigate(shelf == OwnershipStatus.Wishlist ? "Wishlist" : "Collection"); await SyncLibraryAsync(false);
        }
        catch (Exception error) { ShowNotice(error.Message, true); }
    }
    private void ShowAccountCatalog()
    {
        var panel = new StackPanel { Spacing = 16 };
        panel.Children.Add(Text("Choose an approved edition", 22, "Text", true));
        panel.Children.Add(Text("Search the community catalog by title or ISBN. Check the format before adding a separate copy to your collection or wishlist."));
        panel.Children.Add(ActionButton("Search book catalog", async (_, _) => await AddAccountBookAsync(), true));
        if (store.Accounts.Library is { } account) panel.Children.Add(ActionButton("Submit or review book definitions", async (_, _) => await AccountDialogs.OpenDefinitionAsync(account)));
        else panel.Children.Add(ActionButton("Sign in", async (_, _) => await SignInAccountAsync()));
        ScrollBody(panel);
    }
}
