using StarfleetLibrary.Core;

internal static class ShoppingPrintChecks
{
    public static void Documents()
    {
        var wish = new Book { Title = "A <script> & a book", Authors = "An Author", Series = TrekSeries.NextGeneration, BookNumber = "12", Ownership = OwnershipStatus.Wishlist,
            Format = BookFormat.Hardcover, Notes = "PRIVATE-NOTE", CoverUrl = "https://private.invalid/SECRET", Rating = 5 };
        var before = CatalogBackup.Encode([wish]);
        var wishlist = ShoppingPrint.Wishlist([wish, wish with { Ownership = OwnershipStatus.Owned }], "TNG & Hardcover");
        Check.Equal(1, wishlist.Rows.Length); Check.True(wishlist.Rows[0].Identification.Contains("#12"));
        var html = wishlist.ToHtml();
        Check.True(html.Contains("A &lt;script&gt; &amp; a book")); Check.True(html.Contains("TNG &amp; Hardcover"));
        Check.False(html.Contains("PRIVATE-NOTE")); Check.False(html.Contains("SECRET")); Check.False(html.Contains("<script>"));
        Check.False(wishlist.ToHtml(false).Contains("onclick="));
        Check.True(ShoppingPrint.Wishlist([], "All series").ToHtml().Contains("No books match these filters."));
        Check.True(before.SequenceEqual(CatalogBackup.Encode([wish])));

        var owned = new Book { Title = "Behind Enemy Lines", Series = TrekSeries.NextGeneration, Format = BookFormat.Paperback, Isbn = "9780671024994" };
        var ebook = new Book { Title = "The Dominion War: Book 3", Series = TrekSeries.NextGeneration, Format = BookFormat.Ebook };
        foreach (var mode in new[] { "arcs", "buying" })
        {
            var report = ShoppingPrint.Missing([owned, ebook], mode, TrekSeries.NextGeneration, null, 1, 63, true, true, "dominion-war");
            Check.Equal(1, report.Rows.Length); Check.Equal("Tunnel Through the Stars", report.Rows[0].Title);
            Check.True(report.Scope.Contains("The Dominion War")); Check.True(report.Notes.Any(note => note.Contains("reference editions")));
        }
        var first = new Book { Title = "Ghost Ship", Series = TrekSeries.NextGeneration, BookNumber = "1", Format = BookFormat.Paperback };
        var numbered = ShoppingPrint.Missing([first], "numbers", TrekSeries.NextGeneration, BookFormat.Paperback, 1, 3, false, true, null);
        Check.Equal(new[] { "TNG #2", "TNG #3" }, numbered.Rows.Select(row => row.Identification).ToArray(), true);
        Check.Equal("The Peacekeepers", numbered.Rows[0].Title);
        Check.Throws(() => ShoppingPrint.Missing([], "numbers", null, null, 1, 3, true, true, null));
        Check.Throws(() => ShoppingPrint.Missing([], "numbers", TrekSeries.NextGeneration, null, 3, 1, true, true, null));
    }
}
