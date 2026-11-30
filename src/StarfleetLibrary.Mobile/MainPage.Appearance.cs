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
#if __IOS__
        panel.Children.Add(Txt("Close and reopen Starfleet Library to apply a different appearance.", 13));
#endif
        var dialog = new ContentDialog { XamlRoot = XamlRoot, RequestedTheme = AppAppearance.Theme, Title = "Appearance", Content = panel, PrimaryButtonText = "Save", CloseButtonText = "Cancel" };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        try
        {
            var applied = AppAppearance.Save((AppearanceMode)choice.SelectedIndex);
            if (!applied)
                await new ContentDialog { XamlRoot = XamlRoot, Title = "Appearance saved", Content = Txt("Close and reopen Starfleet Library to use the new appearance. Your books and connection will stay saved."), CloseButtonText = "Done" }.ShowAsync();
        }
        catch { await Message("Your appearance preference could not be saved. Please try again."); }
    }
}
