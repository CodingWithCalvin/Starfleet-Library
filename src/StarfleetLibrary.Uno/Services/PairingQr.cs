using QRCoder;
using StarfleetLibrary.Sync;

namespace StarfleetLibrary.Uno.Services;

public static class PairingQr
{
    // Generate locally in memory: connection credentials never go to an image service.
    public static byte[] Create(PrivateSyncSettings settings) =>
        PngByteQRCodeHelper.GetQRCode(ConnectionCode.Encode(settings), QRCodeGenerator.ECCLevel.M, 6);
}
