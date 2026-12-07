namespace StarfleetLibrary.Core;

public static class PublisherNames
{
    public static IReadOnlyDictionary<string, string> PickerLabels { get; } = new Dictionary<string, string>
    {
        ["DK"] = "DK (Dorling Kindersley)",
    };

    // Full labels only. Pocket Star and other imprints are separate publishers in the catalog.
    public static IReadOnlyDictionary<string, string> Aliases { get; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["Pocket"] = "Pocket Books",
        ["Pocket Books"] = "Pocket Books",
        ["Pocket Books/Star Trek"] = "Pocket Books",
        ["Pocket Books / Star Trek"] = "Pocket Books",
        ["Pocket Books / Simon & Schuster"] = "Pocket Books",
        ["Pocket Books/Simon & Schuster"] = "Pocket Books",
        ["Pocket Books, Pocket Books/Star Trek"] = "Pocket Books",
        ["Pocket Books, Star Trek"] = "Pocket Books",
        ["Pioneer Books"] = "Pioneer Books",
        ["Pioneer, Las Vegas, NV: Pioneer Books, In, Brand: Las Vegas, NV: Pioneer Books, In"] = "Pioneer Books",
        ["DK"] = "DK",
        ["Dorling Kindersley"] = "DK",
        ["DK (Dorling Kindersley)"] = "DK",
    };

    public static string Standardize(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return string.Empty;
        var trimmed = string.Join(' ', name.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return Aliases.GetValueOrDefault(trimmed, trimmed);
    }
}
