namespace StarfleetLibrary.Core;

public sealed record CatalogSeries(int Id, string Name, string Code, int Version = 1);

public sealed record CatalogReferenceData(CatalogSeries[] Series, StoryArc[] Arcs)
{
    // Used to initialize an empty catalog and by standalone tools without a database.
    private static readonly Lazy<CatalogReferenceData> initial = new(() => new(
        Enum.GetValues<TrekSeries>().Select(s => new CatalogSeries((int)s, s.DisplayName(), s.ShortName())).ToArray(),
        StoryArcs.Reference.ToArray()));

    public static CatalogReferenceData Seed => initial.Value;
    public CatalogSeries? FindSeries(TrekSeries id) => Series.FirstOrDefault(s => s.Id == (int)id);
    public StoryArc? FindArc(string id) => Arcs.FirstOrDefault(a => a.Id == id);
}
