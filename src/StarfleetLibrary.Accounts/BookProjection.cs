using StarfleetLibrary.Core;

namespace StarfleetLibrary.Accounts;

public static class BookProjection
{
    public static Book Project(CatalogEdition edition, CollectionCopy copy, Uri origin)
    {
        var m = edition.Metadata;
        return new Book { Id = copy.Id, DefinitionId = edition.Id, WorkId = edition.WorkId, DefinitionVersion = edition.Version, CopyRevision = copy.Revision,
            Title = m.Title, Authors = m.Authors, Isbn = m.Isbn, Publisher = m.Publisher, PublicationYear = m.PublicationYear, Edition = m.Edition,
            Format = m.Format, Kind = m.Kind, Series = m.Series, BookNumber = m.BookNumber, StoryArcId = m.StoryArcId, StoryArcPart = m.StoryArcPart, PageCount = m.PageCount,
            CoverUrl = m.CoverAssetId is null ? null : new Uri(origin, "api/covers/" + m.CoverAssetId).AbsoluteUri,
            Ownership = copy.Ownership, ReadingStatus = copy.ReadingStatus, CurrentPage = copy.CurrentPage, Rating = copy.Rating,
            Notes = copy.Notes, AddedAt = copy.AddedAt, FinishedAt = copy.FinishedAt };
    }
    public static CollectionCopy Copy(Book book) => new() { Id = book.Id, EditionId = book.DefinitionId ?? throw new InvalidOperationException("Choose an approved edition from the shared catalog."),
        Revision = book.CopyRevision, Ownership = book.Ownership, ReadingStatus = book.ReadingStatus, CurrentPage = book.CurrentPage, Rating = book.Rating,
        Notes = book.Notes, AddedAt = book.AddedAt, FinishedAt = book.FinishedAt };
    public static bool SameMetadata(Book a, Book b) => a.DefinitionId == b.DefinitionId && a.Title == b.Title && a.Authors == b.Authors && a.Isbn == b.Isbn &&
        a.Publisher == b.Publisher && a.PublicationYear == b.PublicationYear && a.Edition == b.Edition && a.Format == b.Format && a.Kind == b.Kind &&
        a.Series == b.Series && a.BookNumber == b.BookNumber && a.StoryArcId == b.StoryArcId && a.StoryArcPart == b.StoryArcPart && a.PageCount == b.PageCount && a.CoverUrl == b.CoverUrl;
}
