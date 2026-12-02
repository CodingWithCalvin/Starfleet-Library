using Microsoft.UI.Xaml.Media;
using StarfleetLibrary.Core;

namespace StarfleetLibrary.Controls;

public sealed class CoverFormatBadge(CoverFormatCount count)
{
    public string Label => count.Label.ToUpperInvariant();
    public SolidColorBrush Background { get; } = new(count.Format switch
    {
        BookFormat.Paperback => Windows.UI.Color.FromArgb(255, 140, 78, 34),
        BookFormat.Hardcover => Windows.UI.Color.FromArgb(255, 52, 75, 118),
        BookFormat.Ebook => Windows.UI.Color.FromArgb(255, 20, 112, 119),
        _ => Windows.UI.Color.FromArgb(255, 109, 72, 143)
    });
    public static CoverFormatBadge[] For(IEnumerable<Book> copies) => CoverGroups.FormatCounts(copies).Select(count => new CoverFormatBadge(count)).ToArray();
}
