namespace StarfleetLibrary.Mobile.Services;
public static class NativeScanner
{
    public static Task<string?> ScanAsync(bool connectionCode = false)
    {
#if __IOS__
        return Platforms.iOS.BarcodeScanner.ScanAsync(connectionCode);
#else
        return Task.FromResult<string?>("manual");
#endif
    }
}
