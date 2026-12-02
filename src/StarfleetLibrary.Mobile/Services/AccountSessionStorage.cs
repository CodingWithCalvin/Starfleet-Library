using System.Text;
using System.Text.Json;
using StarfleetLibrary.Accounts;
using Foundation;
using Security;

namespace StarfleetLibrary.Controls;

public static class AccountSessionStorage
{
    public static async Task<AccountSession?> ReadAsync()
    {
        string? json;
        using var query = Query();
        using var record = SecKeyChain.QueryAsRecord(query, out var status);
        if (status == SecStatusCode.ItemNotFound) return null;
        if (status != SecStatusCode.Success) throw new InvalidOperationException("Unlock your iPhone to read your saved sign-in.");
        json = record?.ValueData is { } data ? Encoding.UTF8.GetString(data.ToArray()) : null;
        await Task.CompletedTask;
        if (json is null) return null;
        var session = JsonSerializer.Deserialize(json, AccountJson.Default.AccountSession) ?? throw new InvalidDataException("The saved sign-in could not be read.");
        _ = session.Origin(); return session;
    }
    public static async Task SaveAsync(AccountSession session)
    {
        _ = session.Origin(); var json = JsonSerializer.Serialize(session, AccountJson.Default.AccountSession);
        using var query = Query(); using var data = NSData.FromString(json);
        using var record = new SecRecord(SecKind.GenericPassword) { Service = query.Service, Account = query.Account,
            ValueData = data, Accessible = SecAccessible.WhenUnlockedThisDeviceOnly, Synchronizable = false };
        var status = SecKeyChain.Add(record);
        if (status == SecStatusCode.DuplicateItem) { using var update = new SecRecord { ValueData = data }; status = SecKeyChain.Update(query, update); }
        if (status != SecStatusCode.Success) throw new InvalidOperationException("The sign-in could not be saved securely. Unlock your iPhone and retry.");
        await Task.CompletedTask;
    }
    public static Task DeleteAsync()
    {
        using var query = Query(); var status = SecKeyChain.Remove(query);
        if (status is not (SecStatusCode.Success or SecStatusCode.ItemNotFound)) throw new InvalidOperationException("Your saved sign-in could not be removed. Unlock your iPhone and retry.");
        return Task.CompletedTask;
    }
    private static SecRecord Query() => new(SecKind.GenericPassword) { Service = "com.calvin.starfleetlibrary.account", Account = "session", Synchronizable = false };
}
