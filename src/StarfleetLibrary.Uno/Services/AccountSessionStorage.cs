using System.Text;
using System.Text.Json;
using StarfleetLibrary.Accounts;
#if __IOS__
using Foundation;
using Security;
#else
using Windows.Security.Cryptography;
using Windows.Security.Cryptography.DataProtection;
#endif

namespace StarfleetLibrary.Controls;

public static class AccountSessionStorage
{
    public static async Task<AccountSession?> ReadAsync(string root)
    {
        string? json;
#if __IOS__
        using var query = Query();
        using var record = SecKeyChain.QueryAsRecord(query, out var status);
        if (status == SecStatusCode.ItemNotFound) return null;
        if (status != SecStatusCode.Success) throw new InvalidOperationException("Unlock your iPhone to read your saved sign-in.");
        json = record?.ValueData is { } data ? Encoding.UTF8.GetString(data.ToArray()) : null;
        await Task.CompletedTask;
#else
        var path = Path.Combine(root, "account-session.bin");
        if (!File.Exists(path)) return null;
        var clear = await new DataProtectionProvider().UnprotectAsync(CryptographicBuffer.CreateFromByteArray(await File.ReadAllBytesAsync(path)));
        json = CryptographicBuffer.ConvertBinaryToString(BinaryStringEncoding.Utf8, clear);
#endif
        if (json is null) return null;
        var session = JsonSerializer.Deserialize(json, AccountJson.Default.AccountSession) ?? throw new InvalidDataException("The saved sign-in could not be read.");
        _ = session.Origin(); return session;
    }
    public static async Task SaveAsync(string root, AccountSession session)
    {
        _ = session.Origin(); var json = JsonSerializer.Serialize(session, AccountJson.Default.AccountSession);
#if __IOS__
        using var query = Query(); using var data = NSData.FromString(json);
        using var record = new SecRecord(SecKind.GenericPassword) { Service = query.Service, Account = query.Account,
            ValueData = data, Accessible = SecAccessible.WhenUnlockedThisDeviceOnly, Synchronizable = false };
        var status = SecKeyChain.Add(record);
        if (status == SecStatusCode.DuplicateItem) { using var update = new SecRecord { ValueData = data }; status = SecKeyChain.Update(query, update); }
        if (status != SecStatusCode.Success) throw new InvalidOperationException("The sign-in could not be saved securely. Unlock your iPhone and retry.");
        await Task.CompletedTask;
#else
        var encrypted = await new DataProtectionProvider("LOCAL=user").ProtectAsync(CryptographicBuffer.ConvertStringToBinary(json, BinaryStringEncoding.Utf8));
        CryptographicBuffer.CopyToByteArray(encrypted, out var bytes); Directory.CreateDirectory(root);
        var path = Path.Combine(root, "account-session.bin"); await File.WriteAllBytesAsync(path + ".tmp", bytes); File.Move(path + ".tmp", path, true);
#endif
    }
    public static Task DeleteAsync(string root)
    {
#if __IOS__
        using var query = Query(); var status = SecKeyChain.Remove(query);
        if (status is not (SecStatusCode.Success or SecStatusCode.ItemNotFound)) throw new InvalidOperationException("Your saved sign-in could not be removed. Unlock your iPhone and retry.");
#else
        File.Delete(Path.Combine(root, "account-session.bin"));
#endif
        return Task.CompletedTask;
    }
#if __IOS__
    private static SecRecord Query() => new(SecKind.GenericPassword) { Service = "com.calvin.starfleetlibrary.account", Account = "session", Synchronizable = false };
#endif
}
