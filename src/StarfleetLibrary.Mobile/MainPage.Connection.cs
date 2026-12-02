using StarfleetLibrary.Sync;

namespace StarfleetLibrary.Mobile;

public sealed partial class MainPage
{
    private bool pairing;

    private async Task PairLibraryAsync(string? scannedCode = null)
    {
        if (pairing) return;
        pairing = true;
        var connected = false;
        try
        {
            if (scannedCode is null)
            {
                var choice = await new ContentDialog
                {
                    XamlRoot = XamlRoot, Title = "Connect your library",
                    Content = Txt("Scan the connection QR code for your original library or paste your saved private connection code to access its collection and wishlist.\n\nYour connection stays private between your devices and your library service."),
                    PrimaryButtonText = "Scan QR code", SecondaryButtonText = "Paste code", CloseButtonText = "Cancel"
                }.ShowAsync();
                if (choice == ContentDialogResult.None) return;
                if (choice == ContentDialogResult.Primary)
                {
                    try { scannedCode = await Services.NativeScanner.ScanAsync(connectionCode: true); }
                    catch (Exception error) { await Message(error.Message); return; }
                    if (scannedCode is null) return;
                    if (scannedCode == "manual") scannedCode = null;
                }
            }

            PrivateSyncSettings? scannedSettings = null;
            if (scannedCode is not null)
            {
                try { scannedSettings = ConnectionCode.Parse(scannedCode); }
                catch (InvalidDataException error) { await Message(error.Message); return; }
            }
            var input = new PasswordBox
            {
                Header = "Private connection code", PlaceholderText = "Paste your original library connection code",
                MinWidth = 260, MaxLength = ConnectionCode.MaximumLength,
                Visibility = scannedSettings is null ? Visibility.Visible : Visibility.Collapsed
            };
            var status = Txt(scannedSettings is null
                ? "Paste the whole connection code. You can also cancel and choose Scan QR code to avoid copying it."
                : $"QR code scanned.\n\nLibrary service: {scannedSettings.Validate().Host}\n\nConnect to download your collection and wishlist?", 14);
            var panel = new StackPanel { Spacing = 16 }; panel.Children.Add(status); panel.Children.Add(input);
            var scroll = new ScrollViewer { Content = panel, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
            global::Uno.Toolkit.UI.SafeArea.SetInsets(scroll, global::Uno.Toolkit.UI.SafeArea.InsetMask.SoftInput);
            var dialog = new ContentDialog { XamlRoot = XamlRoot, Title = "Connect your library", Content = scroll, PrimaryButtonText = "Connect", CloseButtonText = "Cancel" };
            dialog.PrimaryButtonClick += async (_, args) =>
            {
                args.Cancel = true;
                var deferral = args.GetDeferral();
                var stage = "code";
                input.IsEnabled = false;
                try
                {
                    var settings = scannedSettings ?? ConnectionCode.Parse(input.Password);
                    stage = "connection"; status.Text = "Checking access and unlocking your library…";
                    using var client = settings.CreateClient();
                    await new SyncClient(client).GetAsync();
                    stage = "save"; status.Text = "Saving the connection securely on this iPhone…";
                    await Services.PrivateConnection.SaveAsync(settings);
                    args.Cancel = false;
                }
                catch (Exception error)
                {
                    status.Text = stage == "code" && error is InvalidDataException ? error.Message
                        : stage == "save" && error is InvalidOperationException ? error.Message
                        : stage == "save" ? $"The library is reachable, but this phone could not save the connection ({error.GetType().Name}). Retry with the phone unlocked."
                        : ConnectionCode.ConnectionError(error);
                }
                finally { input.IsEnabled = true; deferral.Complete(); }
            };
            connected = await dialog.ShowAsync() == ContentDialogResult.Primary;
        }
        finally { pairing = false; }
        if (connected) await SyncAsync();
    }
}
