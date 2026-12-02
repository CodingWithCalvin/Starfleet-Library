namespace StarfleetLibrary.Controls;

// Shared by the native apps. Text and surface roles stay separate from fixed badge colors.
public static class LibraryPalette
{
    public static readonly IReadOnlyDictionary<string, (string Light, string Dark)> Colors =
        new Dictionary<string, (string, string)>
        {
            ["Background"] = ("#F4F6F9", "#0C1421"),
            ["Surface"] = ("#FFFFFF", "#162234"),
            ["SurfaceMuted"] = ("#E4E9EF", "#233248"),
            ["Text"] = ("#17243B", "#EDF3FA"),
            ["Muted"] = ("#596A7C", "#B2C0D2"),
            ["Faint"] = ("#617087", "#A0B1C7"),
            ["Accent"] = ("#147077", "#7CD9D7"),
            ["AccentFill"] = ("#147077", "#126A70"),
            ["AccentSubtle"] = ("#E5F1F0", "#193B43"),
            ["Border"] = ("#CCD6E1", "#41556D"),
            ["Warning"] = ("#83520A", "#F5C77D"),
            ["WarningSurface"] = ("#FFF0E5", "#392B20"),
            ["Danger"] = ("#B42318", "#FFB4AC"),
            ["DangerSurface"] = ("#FFF3F2", "#3A2228"),
            ["DangerFill"] = ("#B42318", "#B42318"),
            ["OnFill"] = ("#FFFFFF", "#FFFFFF"),
            ["Sidebar"] = ("#101D32", "#101D32"),
            ["SidebarText"] = ("#E7EDF7", "#E7EDF7"),
            ["SidebarSelected"] = ("#293C55", "#293C55"),
            ["SidebarLine"] = ("#2A3A50", "#2A3A50"),
            ["Transparent"] = ("#00101D32", "#00101D32")
        };

    public static string Color(string role, bool dark) => dark ? Colors[role].Dark : Colors[role].Light;
}
