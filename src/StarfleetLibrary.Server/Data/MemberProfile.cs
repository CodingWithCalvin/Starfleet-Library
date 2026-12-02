namespace StarfleetLibrary.Server.Data;

public sealed class MemberProfile
{
    public Guid MemberId { get; set; }
    public string Bio { get; set; } = "";
    public string Location { get; set; } = "";
    public string FavoriteSeries { get; set; } = "";
    public string AvatarSource { get; set; } = "initials";
    public byte[]? AvatarJpeg { get; set; }
    public Guid? AvatarVersion { get; set; }
    public Guid Revision { get; set; }
}
