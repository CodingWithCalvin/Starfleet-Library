using StarfleetLibrary.Controls;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Media.Imaging;
using StarfleetLibrary.Sync;
using StarfleetLibrary.Uno.Services;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage.Streams;

namespace StarfleetLibrary.Uno;

public sealed partial class MainPage
{
    private async Task ShowPairingAsync()
    {
        try
        {
            var settings = await SyncAccess.ReadAsync();
            if (settings is null) { ShowNotice("Connect your private library service first."); return; }
            var code = ConnectionCode.Encode(settings);
            var panel = new StackPanel { Spacing = 12, MaxWidth = 440 };
            panel.Children.Add(Text("On your iPhone, tap Connect your library, then Scan QR code. Point the camera at this screen.", 14, "Text"));
            var bitmap = new BitmapImage();
            using (var stream = new InMemoryRandomAccessStream())
            {
                using var writer = new DataWriter(stream);
                writer.WriteBytes(PairingQr.Create(settings));
                await writer.StoreAsync(); writer.DetachStream(); stream.Seek(0);
                await bitmap.SetSourceAsync(stream);
            }
            var qr = new Image { Source = bitmap, Width = 360, Height = 360, HorizontalAlignment = HorizontalAlignment.Center };
            AutomationProperties.SetName(qr, "Private library pairing QR code");
            panel.Children.Add(qr);
            panel.Children.Add(Text("Library service: " + settings.Validate().Host, 12));
            panel.Children.Add(Text("Keep this QR code private. It gives access to your library.", 12, "Warning", true));
            var manual = new StackPanel { Spacing = 10 };
            var field = new TextBox { Text = code, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, MaxHeight = 110, Header = "Private connection code" };
            manual.Children.Add(field);
            var copyStatus = Text("", 12);
            manual.Children.Add(ActionButton("Copy connection code", (_, _) =>
            {
                try
                {
                    var data = new DataPackage(); data.SetText(code); Clipboard.SetContent(data);
                    copyStatus.Text = "Connection code copied.";
                }
                catch { copyStatus.Text = "Could not copy. Select the code above and press Ctrl+C."; }
            }));
            manual.Children.Add(copyStatus);
            panel.Children.Add(new Expander { Header = "Copy or show the connection code", Content = manual, HorizontalAlignment = HorizontalAlignment.Stretch });
            await new ContentDialog
            {
                XamlRoot = XamlRoot, Title = "Connect iPhone", RequestedTheme = AppAppearance.Theme,
                Content = new ScrollViewer { Content = panel, MaxHeight = Math.Max(280, ActualHeight - 200), HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled },
                CloseButtonText = "Done"
            }.ShowAsync();
        }
        catch (Exception error) { ShowNotice("Could not prepare pairing. " + error.Message, true); }
    }
}
