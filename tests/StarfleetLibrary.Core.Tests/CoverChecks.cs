using StarfleetLibrary.Core;

static class CoverChecks
{
    private static readonly Book Book = new() { CoverUrl = "https://example.invalid/cover" };

    public static void Sources()
    {
        Check.Equal("https://example.invalid/cover", BookCover.Source(Book with { Isbn = "0306406152" })!.AbsoluteUri);
        Check.Equal("https://covers.openlibrary.org/b/isbn/9780306406157-M.jpg?default=false",
            BookCover.Source(new Book { Isbn = "0-306-40615-2" })!.AbsoluteUri);
        Check.Equal<Uri?>(null, BookCover.Source(new Book { Isbn = "invalid", CoverUrl = "file:///private/image.jpg" }));
        Check.Equal<Uri?>(null, BookCover.Source(new Book()));
        Check.True(BookCover.IsWebUrl(" https://example.invalid/cover.png "));
        Check.False(BookCover.IsWebUrl("data:image/png;base64,aGVsbG8="));
        Check.False(BookCover.IsWebUrl("relative.jpg"));
    }
}
