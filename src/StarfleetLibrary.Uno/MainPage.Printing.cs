using StarfleetLibrary.Core;
using StarfleetLibrary.Controls;

namespace StarfleetLibrary.Uno;

public sealed partial class MainPage
{
    private Book[] printableWishlist = [];
    private string WishlistPrintScope => string.Join(" · ", new[] {
        seriesFilter == 0 ? "All series" : ((TrekSeries)(seriesFilter - 1)).DisplayName(),
        arcFilter == 0 ? "All story arcs" : StoryArcs.Reference[arcFilter - 1].Name,
        formatFilter == 0 ? "All formats" : ((BookFormat)(formatFilter - 1)).DisplayName(),
        store.Preferences.Type == 0 ? "Books & comics" : store.Preferences.Type == 1 ? "Books only" : "Comics only",
        statusFilter == 0 ? "" : ((ReadingStatus)(statusFilter - 1)).DisplayName(),
        string.IsNullOrWhiteSpace(search) ? "" : "Search: " + search }.Where(s => s.Length > 0));

    private async Task PrintShoppingAsync(Func<ShoppingPrintDocument> create)
    {
        try { await ShoppingPrinter.ShowAsync(create()); ShowNotice("Printable page opened. Choose Print / Save as PDF in your browser."); }
        catch (Exception error) { ShowNotice("Could not prepare printing. " + error.Message, true); }
    }
}
