using System.ComponentModel;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using StarfleetLibrary.Core;
using StarfleetLibrary.Controls;

namespace StarfleetLibrary.Uno;

public sealed class BookRow(Book book, CoverImageCache cache) : INotifyPropertyChanged
{
    public Book Book { get; } = book;
    private Book[] copies = [book];
    public string CopyCountLabel => $"{copies.Length} copies";
    public CoverFormatBadge[] FormatBadges => CoverFormatBadge.For(copies);
    public void SetCopies(Book[] value)
    {
        if (copies.SequenceEqual(value)) return;
        copies = value;
        retryAfter = default;
        foreach (var property in new[] { nameof(CopyCountLabel), nameof(FormatBadges), nameof(AccessibleName) })
            PropertyChanged?.Invoke(this, new(property));
    }
    public string Title => Book.Title;
    public string Authors => string.IsNullOrWhiteSpace(Book.Authors) ? "Unknown author" : Book.Authors;
    public string Label => Book.CatalogLabel();
    public string Series => BookClassification.MainSeries(Book).ShortName();
    public string Kind => Book.Kind == BookKind.Comic ? "COMIC" : "BOOK";
    public string Format => Book.Format.DisplayName();
    public string Year => Book.PublicationYear;
    public string Status => Book.ReadingStatus.DisplayName();
    public double Progress => Book.Progress * 100;
    public string EditionLine => string.Join("  ·  ", new[] { Format, Year, Book.Edition }.Where(s => !string.IsNullOrWhiteSpace(s)));
    public string AccessibleName => $"Open {Title}, {Authors}, {Label}, {string.Join(", ", CoverGroups.FormatCounts(copies).Select(count => count.Label))}" + (copies.Length > 1 ? $", {CopyCountLabel}" : $", {Status}");
    public ImageSource? Cover { get; private set; }
    public event PropertyChangedEventHandler? PropertyChanged;
    private bool loading;
    private DateTimeOffset retryAfter;
    public async Task LoadCoverAsync()
    {
        if (Cover is not null || loading || DateTimeOffset.UtcNow < retryAfter) return;
        loading = true;
        try
        {
            string? path = null;
            foreach (var copy in copies)
            {
                path = await cache.GetAsync(copy);
                if (path is not null) break;
            }
            if (path is not null)
            {
                Cover = new BitmapImage(new Uri(path));
                PropertyChanged?.Invoke(this, new(nameof(Cover)));
            }
            else retryAfter = DateTimeOffset.UtcNow.AddSeconds(30);
        }
        finally { loading = false; }
    }
}
