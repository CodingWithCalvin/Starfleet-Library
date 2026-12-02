using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace StarfleetLibrary.Sync;

public static class ConnectionCode
{
    public const string Prefix = "starfleet-v1:";
    public const int MaximumLength = 8192;

    public static string Encode(PrivateSyncSettings settings)
    {
        settings.Validate();
        return Prefix + Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(settings, PrivateJson.Context.PrivateSyncSettings));
    }

    public static PrivateSyncSettings Parse(string code)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(code) || code.Length > MaximumLength) throw new FormatException();
            var value = code.Trim();
            if (value.StartsWith(Prefix, StringComparison.Ordinal))
                value = Encoding.UTF8.GetString(Convert.FromBase64String(value[Prefix.Length..]));
            else if (!value.StartsWith('{')) throw new FormatException();
            var settings = JsonSerializer.Deserialize(value, PrivateJson.Context.PrivateSyncSettings) ?? throw new FormatException();
            if (string.IsNullOrWhiteSpace(settings.DeviceToken) || string.IsNullOrWhiteSpace(settings.EncryptionKey)) throw new FormatException();
            settings.Validate();
            return settings;
        }
        catch (Exception error) when (error is FormatException or JsonException or InvalidDataException or ArgumentException)
        {
            throw new InvalidDataException("This connection code is incomplete or invalid. Scan the QR code for your original library or copy its entire saved connection code.", error);
        }
    }

    // Never display raw network/JSON exception messages: they can include private input.
    public static string ConnectionError(Exception error) => error switch
    {
        HttpRequestException { StatusCode: HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden } =>
            "The library service rejected this connection. Check that your saved connection code is current and try again.",
        HttpRequestException { StatusCode: HttpStatusCode.NotFound } =>
            "The library service was not found at this address. Check that private sync works on the desktop.",
        HttpRequestException { StatusCode: HttpStatusCode.TooManyRequests } =>
            "The service is receiving too many requests. Wait a minute, then try again.",
        HttpRequestException { StatusCode: { } status } =>
            $"The library service returned HTTP {(int)status}. Try again, or check Sync now on the desktop.",
        HttpRequestException => "Could not reach the library service. Check your internet connection and try again.",
        OperationCanceledException => "The library connection timed out. Check your internet connection and try again.",
        CryptographicException => "The code could not unlock this library. Check the connection code for your original library.",
        InvalidDataException or JsonException => "The service returned an unreadable library. Check Sync now on the desktop.",
        _ => $"Could not connect ({error.GetType().Name}). Try again and report this error if it continues."
    };
}
