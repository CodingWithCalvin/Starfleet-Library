using StarfleetLibrary.Controls;

namespace StarfleetLibrary.Mobile;

public sealed partial class MainPage
{
    private async void AppearanceClicked(object sender, RoutedEventArgs args)
    {
        var choice = Pick(["System", "Light", "Dark"], (int)AppAppearance.Mode);
        choice.Header = "Appearance";
        var panel = new StackPanel { Spacing = 16 };
        panel.Children.Add(Txt("System follows your iPhone's light or dark appearance. This preference is saved only on this device."));
        panel.Children.Add(choice);
        panel.Children.Add(Txt("Changes apply immediately.", 13));
        var dialog = new ContentDialog { XamlRoot = XamlRoot, RequestedTheme = AppAppearance.Theme, Title = "Appearance", Content = panel, PrimaryButtonText = "Apply", CloseButtonText = "Cancel" };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        try
        {
            AppAppearance.Save((AppearanceMode)choice.SelectedIndex);
        }
        catch { await Message("Your appearance preference could not be saved. Please try again."); }
    }
}
