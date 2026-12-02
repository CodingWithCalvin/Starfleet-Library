namespace StarfleetLibrary.Mobile.Services;
public static class NativeScanner
{
    public static Task<string?> ScanAsync(bool connectionCode = false)
    {
        return Platforms.iOS.BarcodeScanner.ScanAsync(connectionCode);
    }
}
