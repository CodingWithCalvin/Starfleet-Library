namespace StarfleetLibrary.Core;

public static class CatalogAuthors
{
    public static string Standardize(string authors) => authors.Contains(';')
        ? string.Join(", ", authors.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        : authors.Trim();
}
