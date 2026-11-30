using StarfleetLibrary.Controls;

internal static class PaletteChecks
{
    public static void Run()
    {
        foreach (var dark in new[] { false, true })
        foreach (var pair in new (string Text, string Surface)[]
        {
            ("Text", "Background"), ("Text", "Surface"), ("Text", "SurfaceMuted"), ("Text", "AccentSubtle"),
            ("Muted", "Background"), ("Muted", "Surface"), ("Muted", "SurfaceMuted"),
            ("Accent", "Surface"), ("Accent", "AccentSubtle"), ("OnFill", "AccentFill"),
            ("Warning", "Surface"), ("Warning", "WarningSurface"),
            ("Danger", "Surface"), ("Danger", "DangerSurface"), ("OnFill", "DangerFill")
        })
        {
            var foreground = Luminance(LibraryPalette.Color(pair.Text, dark));
            var background = Luminance(LibraryPalette.Color(pair.Surface, dark));
            var ratio = (Math.Max(foreground, background) + .05) / (Math.Min(foreground, background) + .05);
            if (ratio < 4.5) throw new Exception($"{(dark ? "Dark" : "Light")} {pair.Text}/{pair.Surface}: {ratio:F2}:1 contrast, needs 4.5:1.");
        }
    }

    private static double Luminance(string hex)
    {
        double Channel(int offset)
        {
            var value = Convert.ToByte(hex.Substring(offset, 2), 16) / 255d;
            return value <= .04045 ? value / 12.92 : Math.Pow((value + .055) / 1.055, 2.4);
        }
        return .2126 * Channel(1) + .7152 * Channel(3) + .0722 * Channel(5);
    }
}
