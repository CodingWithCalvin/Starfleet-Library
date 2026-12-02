using Microsoft.UI.Xaml.Media;
using StarfleetLibrary.Accounts;
using StarfleetLibrary.Controls;
using StarfleetLibrary.Core;

namespace StarfleetLibrary.Mobile;

// Included only with AppearanceSmokeTest=true. The runner drives this through the
// simulator's app container; the device IPA contains neither this code nor hook.
public sealed partial class MainPage
{
    private async Task RunAppearanceSmokeAsync()
    {
        if (Environment.GetEnvironmentVariable("STARFLEET_CI_APPEARANCE_LIVE") != "1") return;
        PaletteChecks.Run();
        await CheckFriendCollectionAsync();
        store.Accounts.UseOriginalLibrary();
        var directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "appearance-smoke");
        Directory.CreateDirectory(directory);
        var request = Path.Combine(directory, "request");
        var result = Path.Combine(directory, "result");
        shelf = OwnershipStatus.Wishlist; query = "Genesis"; type = 1; format = 1; covers = true;
        ShowShelf();
        SyncStatus.Content = "Appearance check · local test data";
        string? lastStep = null;
        Task? filterPopup = null;
        while (true)
        {
            await Task.Delay(100);
            if (!File.Exists(request)) continue;
            var parts = File.ReadAllText(request).Trim().Split(':');
            if (parts.Length != 5 || parts[0] == lastStep) continue;
            lastStep = parts[0];
            try
            {
                if (filterPopup is not null)
                {
                    var before = (type, format, shelfSeries, shelfArc, numberedSeries, numberedArc, numberedFormat, firstNumber, lastNumber, onlyMissingNumbers, startedArcsOnly);
                    var firstPicker = Visuals(filterDialog!).OfType<ComboBox>().First();
                    firstPicker.SelectedIndex = (firstPicker.SelectedIndex + 1) % firstPicker.Items.Count;
                    filterDialog!.Hide(); await filterPopup; filterPopup = null;
                    Check(before == (type, format, shelfSeries, shelfArc, numberedSeries, numberedArc, numberedFormat, firstNumber, lastNumber, onlyMissingNumbers, startedArcsOnly), "Cancelling filters changed the results");
                }
                if (parts[3] == "filters") ShowShelf();
                if (parts[3] is "guide" or "guidefilters") ShowNumbering();
                if (parts[3] == "editor")
                {
                    ShowEditor(new Book { Title = "Unsaved appearance draft", Ownership = OwnershipStatus.Wishlist }, true);
                    await Task.Delay(500);
                }
                var xamlRoot = XamlRoot ?? throw new InvalidOperationException("The page is not attached to a window");
                var windowContent = xamlRoot.Content;
                var screen = Body.Children[0];
                var savedState = (shelf, query, type, format, shelfSeries, shelfArc, covers, editing, detail, numbering);
                var textFields = Visuals(Body).OfType<TextBox>().Select(box => (box, box.Text)).ToArray();
                var pickers = Visuals(Body).OfType<ComboBox>().Select(box => (box, box.SelectedIndex)).ToArray();
                var textBrush = AppAppearance.Brush("Text");
                var expected = Enum.Parse<ElementTheme>(parts[2]);
                if (parts[1] != "observe")
                {
                    AppAppearance.Save(Enum.Parse<AppearanceMode>(parts[1]));
                    Check(AppAppearance.Theme == expected, "Manual appearance did not apply immediately");
                }
                if (parts[4] != "none")
                {
                    // simctl returns before a busy hosted simulator delivers its OS
                    // change. Wait for UIKit itself, independently of our palette.
                    var osStyle = Enum.Parse<UIKit.UIUserInterfaceStyle>(parts[4]);
                    var deadline = DateTime.UtcNow.AddSeconds(60);
                    while (((UIKit.UIView)this).Window?.WindowScene?.TraitCollection.UserInterfaceStyle != osStyle && DateTime.UtcNow < deadline)
                        await Task.Delay(100);
                    Check(((UIKit.UIView)this).Window?.WindowScene?.TraitCollection.UserInterfaceStyle == osStyle, "Simulator did not deliver its OS appearance change");
                }
                await Task.Delay(500);
                Check(AppAppearance.Theme == expected, "C# palette did not switch");
                Check(Application.Current.RequestedTheme.ToString() == expected.ToString(), "Application theme did not switch");
                Check(ReferenceEquals(windowContent, xamlRoot.Content) && ReferenceEquals(screen, Body.Children[0]), "Screen was rebuilt");
                Check(savedState == (shelf, query, type, format, shelfSeries, shelfArc, covers, editing, detail, numbering), "Navigation or filters changed");
                Check(textFields.All(field => field.box.Text == field.Text), "Search or unsaved draft changed");
                Check((editing ? pickers.Length >= 2 : pickers.Length == (numbering ? 1 : 0)) && pickers.All(field => field.box.SelectedIndex == field.SelectedIndex), "Filters are expanded or picker selections changed");
                var dark = expected == ElementTheme.Dark;
                CheckColor(Background, "Background", dark); // An existing XAML ThemeResource.
                Check(ReferenceEquals(textBrush, AppAppearance.Brush("Text")), "Existing C# brushes were replaced");
                CheckColor(textBrush, "Text", dark);
                foreach (var (picker, _) in pickers)
                {
                    CheckColor(picker.Foreground, "Text", dark);
                    CheckColor(picker.Background, "Surface", dark);
                }
                Check(File.ReadAllText(Path.Combine(Windows.Storage.ApplicationData.Current.LocalFolder.Path, "appearance.txt")) == AppAppearance.Mode.ToString(), "Preference was not persisted");
                if (parts[3] is "filters" or "guidefilters")
                {
                    filterPopup = numbering ? ShowNumberedFiltersAsync() : ShowShelfFiltersAsync();
                    var deadline = DateTime.UtcNow.AddSeconds(10);
                    while (filterDialog?.IsLoaded != true && DateTime.UtcNow < deadline) await Task.Delay(100);
                    Check(filterDialog?.IsLoaded == true, "Filter popup did not open");
                    var popupPickers = Visuals(filterDialog!).OfType<ComboBox>().ToArray();
                    var expectedPickers = numbering ? 3 + (buyingGuideView ? 0 : 1) + (storyArcView || buyingGuideView ? 1 : 0) : 4;
                    Check(popupPickers.Length == expectedPickers, "Filter popup is missing selectors");
                    foreach (var picker in popupPickers)
                    {
                        CheckColor(picker.Foreground, "Text", dark);
                        CheckColor(picker.Background, "Surface", dark);
                    }
                }
                File.WriteAllText(result, $"{lastStep}:PASS");
                Console.WriteLine($"STARFLEET_APPEARANCE_PASS {lastStep} {AppAppearance.Mode} {expected}");
            }
            catch (Exception error)
            {
                File.WriteAllText(result, $"{lastStep}:FAIL {error.Message}");
                Console.WriteLine($"STARFLEET_APPEARANCE_FAIL {lastStep} {error}");
                return;
            }
        }
    }

    private async Task CheckFriendCollectionAsync()
    {
        var edition = new SharedEdition(Guid.NewGuid(), Guid.NewGuid(),
            new EditionMetadata { Title = "The Genesis Wave", Authors = "John Vornholt", Isbn = "9780671047238" }, 2);
        var dialog = FriendCollectionDialog(new SharedCollection("Test reader", [edition]), new Uri("https://library.example/"));
        var showing = dialog.ShowAsync();
        try
        {
            var deadline = DateTime.UtcNow.AddSeconds(15);
            while (!dialog.IsLoaded && DateTime.UtcNow < deadline) await Task.Delay(100);
            var grid = (Grid)dialog.Content;
            var listView = grid.Children.OfType<ListView>().Single();
            var search = grid.Children.OfType<TextBox>().Single();
            var count = grid.Children.OfType<TextBlock>().Single();
            Check(dialog.IsLoaded && listView.Items.Count == 1 && count.Text == "2 copies", "Shared collection copy count is incorrect");
            while (!Visuals(listView).OfType<TextBlock>().Any(t => t.Text == edition.Metadata.Title) && DateTime.UtcNow < deadline)
                await Task.Delay(100);
            Check(Visuals(listView).OfType<TextBlock>().Any(t => t.Text == "Paperback ×2"), "Shared edition details did not render");
            search.Text = "not present";
            Check(listView.Items.Count == 0, "Shared collection search did not filter");
            search.Text = edition.Metadata.Isbn;
            Check(listView.Items.Count == 1, "Shared ISBN search failed");
            Console.WriteLine("STARFLEET_FRIEND_COLLECTION_PASS");
        }
        finally { dialog.Hide(); await showing; }
    }

    private static IEnumerable<DependencyObject> Visuals(DependencyObject parent)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            yield return child;
            foreach (var descendant in Visuals(child)) yield return descendant;
        }
    }

    private static void Check(bool success, string message)
    {
        if (!success) throw new InvalidOperationException(message);
    }

    private static void CheckColor(Brush brush, string role, bool dark) =>
        Check(brush is SolidColorBrush color && color.Color == AppAppearance.ParseColor(LibraryPalette.Color(role, dark)), $"{role} brush did not switch");
}
