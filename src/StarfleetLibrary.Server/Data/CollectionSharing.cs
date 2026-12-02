namespace StarfleetLibrary.Server.Data;

public sealed class SharingProfile
{
    public Guid MemberId { get; set; }
    public string FriendCode { get; set; } = "";
    public string? PublicToken { get; set; }
    public string? PublicHandle { get; set; }
}

public sealed class Friendship
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid FirstMemberId { get; set; }
    public Guid SecondMemberId { get; set; }
    public bool FirstRequested { get; set; }
    public bool Accepted { get; set; }
}
