namespace StarfleetLibrary.Server.Data;

public sealed class SeriesEntry
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string NameKey { get; set; } = "";
    public string Code { get; set; } = "";
    public string TitlePrefixes { get; set; } = "[]";
    public int Version { get; set; } = 1;
}

public sealed class ArcEntry
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string NameKey { get; set; } = "";
    public int Version { get; set; } = 1;
    public string ReadingList { get; set; } = "";
    public List<ArcSeries> Memberships { get; set; } = [];
}

public sealed class ArcSeries
{
    public string ArcId { get; set; } = "";
    public int SeriesId { get; set; }
    public int Position { get; set; }
}
