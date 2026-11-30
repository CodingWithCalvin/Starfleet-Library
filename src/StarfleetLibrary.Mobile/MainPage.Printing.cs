using StarfleetLibrary.Core;
using StarfleetLibrary.Controls;

namespace StarfleetLibrary.Mobile;

public sealed partial class MainPage
{
    private Book[] printableWishlist = [];
    private string WishlistPrintScope => string.Join(" · ", new[] {
        shelfSeries == 0 ? "All series" : ((TrekSeries)(shelfSeries - 1)).DisplayName(),
        shelfArc == 0 ? "All story arcs" : StoryArcs.Reference[shelfArc - 1].Name,
        format == 0 ? "All formats" : ((BookFormat)(format - 1)).DisplayName(),
        type == 0 ? "Books & comics" : type == 1 ? "Books only" : "Comics only",
        string.IsNullOrWhiteSpace(query) ? "" : "Search: " + query }.Where(s => s.Length > 0));

    private async Task PrintShoppingAsync(Func<ShoppingPrintDocument> create)
    {
        try { await ShoppingPrinter.ShowAsync(create()); }
        catch (Exception error) { SyncStatus.Content = "Could not prepare printing. " + error.Message; }
    }
}
