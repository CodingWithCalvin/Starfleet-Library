namespace StarfleetLibrary.Accounts;

/// <summary>Keeps the original local library separate from every signed-in account.</summary>
public sealed class AccountWorkspace
{
    public string Root { get; }
    private string ModePath => Path.Combine(Root, "library-mode.txt");
    public bool IsEnabled { get; private set; }
    public AccountLibrary? Library { get; private set; }
    public AccountWorkspace(string root, bool hasOriginalLibrary)
    {
        Root = root;
        IsEnabled = File.Exists(ModePath) ? File.ReadAllText(ModePath) != "local" : !hasOriginalLibrary;
    }
    public void Restore(AccountSession? session)
    {
        if (session is not null && (IsEnabled || !File.Exists(ModePath))) Activate(session);
    }
    public void Activate(AccountSession session)
    {
        var library = new AccountLibrary(Root, session);
        SaveMode("account"); Library = library; IsEnabled = true;
    }
    public void SignOut() { SaveMode("account"); Library = null; IsEnabled = true; }
    public void UseOriginalLibrary() { SaveMode("local"); Library = null; IsEnabled = false; }
    public AccountLibrary RequireLibrary() => Library ?? throw new InvalidOperationException("Sign in to your library account first.");
    private void SaveMode(string value)
    {
        Directory.CreateDirectory(Root); File.WriteAllText(ModePath + ".tmp", value); File.Move(ModePath + ".tmp", ModePath, true);
    }
}
