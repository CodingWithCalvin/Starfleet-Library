namespace StarfleetLibrary.Server.Data;

public sealed class MemberProfile
{
    public Guid MemberId { get; set; }
    public string Bio { get; set; } = "";
    public string Location { get; set; } = "";
    public string FavoriteSeries { get; set; } = "";
    public bool ShareBio { get; set; }
    public bool ShareLocation { get; set; }
    public bool ShareFavoriteSeries { get; set; }
    public bool ShareAvatar { get; set; }
    public bool UseTitanNumbering { get; set; }
    public bool PreferredPublisherOnly { get; set; }
    public int[]? CompleteSeries { get; set; } = [];
    public bool? IncludeNumberedGaps { get; set; }
    public bool? IncludeStoryGaps { get; set; }
    public bool? IncludeComics { get; set; }
    public string? CollectionFormat { get; set; }
    public string AvatarSource { get; set; } = "initials";
    public byte[]? AvatarJpeg { get; set; }
    public Guid? AvatarVersion { get; set; }
    public Guid Revision { get; set; }
}
