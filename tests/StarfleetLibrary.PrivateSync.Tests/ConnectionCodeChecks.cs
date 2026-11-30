using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using StarfleetLibrary.Sync;

internal static class ConnectionCodeChecks
{
    public static void Run()
    {
        var settings = new PrivateSyncSettings("https://library.example/", Guid.NewGuid(), Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)), Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)));
        var code = ConnectionCode.Encode(settings);
        Check(ConnectionCode.Parse(code) == settings, "Pairing export round-trips every credential");
        Check(code.Length < 600, "Ordinary pairing data fits one QR code");
        var wrapped = ConnectionCode.Prefix + string.Join("\r\n", code[ConnectionCode.Prefix.Length..].Chunk(50).Select(chars => new string(chars)));
        Check(ConnectionCode.Parse(" \n" + wrapped + "\n ") == settings, "Wrapped and pasted codes retain their exact credentials");
        Check(ConnectionCode.Parse(JsonSerializer.Serialize(settings, PrivateJson.Context.PrivateSyncSettings)) == settings, "Existing raw JSON connections remain readable");
        foreach (var invalid in new[] { "", "123456789", "https://example.com", "starfleet-v1:broken", code[..^7], "{}", "null", new string('x', ConnectionCode.MaximumLength + 1),
            ConnectionCode.Prefix + Convert.ToBase64String(Encoding.UTF8.GetBytes("{\"deviceToken\":\"private-test-value\"}")),
            JsonSerializer.Serialize(settings with { ServerUrl = "https://retired.chatgpt.site/" }, PrivateJson.Context.PrivateSyncSettings),
            JsonSerializer.Serialize(settings with { EncryptionKey = "" }, PrivateJson.Context.PrivateSyncSettings) })
        {
            try { ConnectionCode.Parse(invalid); throw new Exception("Invalid pairing data was accepted."); }
            catch (InvalidDataException error) { Check(!error.Message.Contains("private-test-value") && !error.Message.Contains(settings.DeviceToken), "Invalid code errors omit credentials"); }
        }
        Check(ConnectionCode.ConnectionError(new HttpRequestException("private-test-value", null, HttpStatusCode.Unauthorized)).Contains("rejected"), "Access rejection is distinct from a bad code");
        Check(ConnectionCode.ConnectionError(new CryptographicException("private-test-value")).Contains("unlock"), "Wrong encryption key reports an unlock failure");
        Check(ConnectionCode.ConnectionError(new TaskCanceledException()).Contains("timed out"), "Timeouts have an actionable message");
        foreach (var error in new Exception[] { new HttpRequestException("private-test-value"), new JsonException("private-test-value"), new InvalidOperationException("private-test-value") })
            Check(!ConnectionCode.ConnectionError(error).Contains("private-test-value"), "Connection diagnostics omit raw exception data");
        Console.WriteLine("PASS Pairing codes preserve credentials, accept pasted line breaks, reject invalid input and report safe errors");
    }

    private static void Check(bool valid, string message) { if (!valid) throw new Exception(message); }
}
