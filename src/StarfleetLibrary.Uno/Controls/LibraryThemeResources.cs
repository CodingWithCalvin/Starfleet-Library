using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace StarfleetLibrary.Controls;

public sealed partial class LibraryThemeResources : ResourceDictionary
{
    public LibraryThemeResources()
    {
        ThemeDictionaries["Light"] = Create(false);
        ThemeDictionaries["Dark"] = Create(true);
        ThemeDictionaries["Default"] = Create(true);
    }

    private static ResourceDictionary Create(bool dark)
    {
        var resources = new ResourceDictionary();
        foreach (var role in LibraryPalette.Colors.Keys)
            resources["Library" + role + "Brush"] = new SolidColorBrush(AppAppearance.ParseColor(LibraryPalette.Color(role, dark)));
        // Cover both the closed selection and popup states. Native pickers must not
        // inherit a foreground from a different theme than their surface.
        foreach (var state in new[] { "", "PointerOver", "Pressed", "Focused" })
        {
            resources["ComboBoxForeground" + state] = resources["LibraryTextBrush"];
            resources["ComboBoxBackground" + state] = resources["LibrarySurfaceBrush"];
            resources["ComboBoxBorderBrush" + state] = resources["LibraryBorderBrush"];
            resources["ComboBoxDropDownGlyphForeground" + state] = resources["LibraryTextBrush"];
        }
        resources["ComboBoxDropDownBackground"] = resources["LibrarySurfaceBrush"];
        resources["ComboBoxItemForeground"] = resources["LibraryTextBrush"];
        resources["ComboBoxItemForegroundSelected"] = resources["LibraryTextBrush"];
        resources["ComboBoxItemBackgroundSelected"] = resources["LibraryAccentSubtleBrush"];
        return resources;
    }
}
