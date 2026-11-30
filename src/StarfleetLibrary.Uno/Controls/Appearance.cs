using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI.ViewManagement;

namespace StarfleetLibrary.Controls;

public enum AppearanceMode { System, Light, Dark }

public static class AppAppearance
{
    private static readonly Dictionary<string, SolidColorBrush> brushes = [];
    private static readonly UISettings systemSettings = new();
    private static FrameworkElement? root;
    private static string? preferencePath;
    public static AppearanceMode Mode { get; private set; }
    public static ElementTheme Theme => IsDark ? ElementTheme.Dark : ElementTheme.Light;
    private static bool IsDark;

    public static void Initialize(string path)
    {
        preferencePath = path;
        try { Mode = Enum.TryParse<AppearanceMode>(File.ReadAllText(path), out var saved) && Enum.IsDefined(saved) ? saved : AppearanceMode.System; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { Mode = AppearanceMode.System; }
        // CI checks startup overrides against the opposite simulator OS theme.
        if (Environment.GetEnvironmentVariable("STARFLEET_CI_SMOKE") == "1" &&
            Enum.TryParse<AppearanceMode>(Environment.GetEnvironmentVariable("STARFLEET_CI_APPEARANCE"), true, out var preview) && Enum.IsDefined(preview))
            Mode = preview;
#if __IOS__
        // Native iOS themes the whole application, not an individual page. This
        // supported application property must be set before App.xaml is loaded.
        if (Mode != AppearanceMode.System)
            Application.Current.RequestedTheme = Mode == AppearanceMode.Dark ? ApplicationTheme.Dark : ApplicationTheme.Light;
#endif
        UpdateBrushes(Mode == AppearanceMode.Dark || Mode == AppearanceMode.System && SystemIsDark());
    }

    public static void Attach(FrameworkElement element)
    {
        root = element;
#if !__IOS__
        root.RequestedTheme = Mode switch { AppearanceMode.Dark => ElementTheme.Dark, AppearanceMode.Light => ElementTheme.Light, _ => ElementTheme.Default };
#endif
        root.ActualThemeChanged += (_, _) => Refresh();
        root.Loaded += (_, _) => ApplyTheme();
        systemSettings.ColorValuesChanged += (_, _) => root.DispatcherQueue.TryEnqueue(Refresh);
        Refresh();
    }

    public static void Save(AppearanceMode mode)
    {
        if (preferencePath is null) throw new InvalidOperationException("Appearance settings are not ready.");
        Directory.CreateDirectory(Path.GetDirectoryName(preferencePath)!);
        File.WriteAllText(preferencePath + ".tmp", mode.ToString());
        File.Move(preferencePath + ".tmp", preferencePath, true);
        Mode = mode;
        ApplyTheme();
    }

    private static void ApplyTheme()
    {
#if __IOS__
        // Native iOS supports application-wide changes through XamlRoot.Content.
        // MainPage sits inside a Frame; setting RequestedTheme on the page alone
        // does not update the application's resources or native controls.
        var themeRoot = root?.XamlRoot?.Content as FrameworkElement;
#else
        var themeRoot = root;
#endif
        if (themeRoot is not null)
            themeRoot.RequestedTheme = Mode switch { AppearanceMode.Dark => ElementTheme.Dark, AppearanceMode.Light => ElementTheme.Light, _ => ElementTheme.Default };
        Refresh();
    }

    private static bool SystemIsDark() => systemSettings.GetColorValue(UIColorType.Background).R < 128;
    private static void Refresh()
    {
#if __IOS__
        UpdateBrushes(Application.Current.RequestedTheme == ApplicationTheme.Dark);
#else
        UpdateBrushes(root?.ActualTheme == ElementTheme.Dark || root is null && SystemIsDark());
#endif
    }

    private static void UpdateBrushes(bool dark)
    {
        IsDark = dark;
        foreach (var (role, brush) in brushes) brush.Color = ParseColor(LibraryPalette.Color(role, dark));
    }

    public static SolidColorBrush Brush(string role)
    {
        if (!brushes.TryGetValue(role, out var brush)) brushes[role] = brush = new(ParseColor(LibraryPalette.Color(role, IsDark)));
        return brush;
    }

    public static ComboBox StylePicker(ComboBox picker)
    {
        picker.Foreground = Brush("Text"); picker.Background = Brush("Surface"); picker.BorderBrush = Brush("Border");
        var itemStyle = new Style(typeof(ComboBoxItem));
        itemStyle.Setters.Add(new Setter(Control.ForegroundProperty, Brush("Text")));
        picker.ItemContainerStyle = itemStyle;
        return picker;
    }

    public static Windows.UI.Color ParseColor(string hex)
    {
        hex = hex.TrimStart('#');
        var alpha = hex.Length == 8 ? Convert.ToByte(hex[..2], 16) : (byte)255;
        if (hex.Length == 8) hex = hex[2..];
        return Windows.UI.Color.FromArgb(alpha, Convert.ToByte(hex[..2], 16), Convert.ToByte(hex[2..4], 16), Convert.ToByte(hex[4..6], 16));
    }
}
