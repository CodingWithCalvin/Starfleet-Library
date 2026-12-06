using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace StarfleetLibrary.Core;

public sealed record IsbnLookupResult(Book Book, BookFormat? SuggestedFormat, string? OfficialSourceUrl, string MetadataSource);

public sealed class IsbnNotFoundException() : InvalidOperationException("No matching edition was found for this ISBN. You can enter its details manually.");

/// <summary>General ISBN metadata, not proof that a title belongs to Star Trek.</summary>
public sealed class ISBNLookup(HttpClient client, HttpClient publisherClient, HttpClient? googleBooksClient = null,
    string? googleBooksApiKey = null, HttpClient? k10PlusClient = null)
{
    public async Task<Book> FindAsync(string isbn, CancellationToken ct = default) => (await FindEditionAsync(isbn, ct)).Book;

    public async Task<IsbnLookupResult> FindEditionAsync(string isbn, CancellationToken ct = default)
    {
        var canonical = IsbnUtility.Canonical(isbn)
            ?? throw new ArgumentException("Enter a valid ISBN-10 or ISBN-13.", nameof(isbn));
        var failures = new List<Exception>();
        async Task<IsbnLookupResult?> TrySource(Func<CancellationToken, Task<IsbnLookupResult?>> lookup, int seconds)
        {
            ct.ThrowIfCancellationRequested();
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(seconds));
            try
            {
                var result = await lookup(timeout.Token);
                ct.ThrowIfCancellationRequested();
                return result;
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException or JsonException or OperationCanceledException or TimeoutException)
            {
                ct.ThrowIfCancellationRequested();
                failures.Add(ex);
                return null;
            }
        }

        var found = await TrySource(token => FindInOpenLibraryAsync(canonical, token), 6);
        if (found is not null) return found;
        if (googleBooksClient is not null && !string.IsNullOrWhiteSpace(googleBooksApiKey))
        {
            found = await TrySource(async token => FromEdition(canonical,
                await GoogleBooksIsbnLookup.FindAsync(googleBooksClient, canonical, googleBooksApiKey, token), "Google Books", official: false), 4);
            if (found is not null) return found;
        }
        found = await TrySource(async token => FromEdition(canonical,
            await PublisherIsbnLookup.FindAsync(publisherClient, canonical, token), "Penguin Random House", official: true), 7);
        if (found is not null) return found;
        found = await TrySource(async token => FromEdition(canonical,
            await K10PlusCatalog.FindByIsbnAsync(k10PlusClient ?? publisherClient, canonical, token), "K10plus", official: false), 4);
        if (found is not null) return found;
        ct.ThrowIfCancellationRequested();
        if (failures.Count != 0)
        {
            if (failures.All(error => error is OperationCanceledException or TimeoutException))
                throw new TimeoutException("An ISBN lookup timed out. Try again or enter the details manually.", failures[0]);
            throw new HttpRequestException("An ISBN lookup source was unavailable. Try again or enter the details manually.", new AggregateException(failures));
        }
        throw new IsbnNotFoundException();
    }

    private static IsbnLookupResult? FromEdition(string isbn, IsbnEditionMetadata? edition, string source, bool official)
    {
        if (edition is null) return null;
        var reference = NumberedBooks.FindByIsbn(isbn);
        var book = new Book
        {
            Isbn = isbn, Title = edition.Title, Authors = edition.Authors, Publisher = edition.Publisher,
            PublicationYear = edition.PublicationYear, PageCount = edition.PageCount, CoverUrl = edition.CoverUrl,
            Series = reference?.Series ?? InferSeries(edition.Title),
            BookNumber = reference?.Number.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? ""
        };
        if (edition.Format is { } format) book.Format = format;
        return new(book, edition.Format, official ? edition.SourceUrl : null, source);
    }

    private async Task<IsbnLookupResult?> FindInOpenLibraryAsync(string canonical, CancellationToken ct)
    {
        var key = $"ISBN:{canonical}";
        var url = $"https://openlibrary.org/api/books?bibkeys={Uri.EscapeDataString(key)}&format=json&jscmd=data";
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Accept.ParseAdd("application/json");
        request.Headers.UserAgent.ParseAdd("StarfleetLibrary/1.0");
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone) return null;
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var json = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
        if (json.RootElement.ValueKind != JsonValueKind.Object) throw new JsonException("Invalid Open Library result.");
        if (!json.RootElement.TryGetProperty(key, out var entry)) return null;
        var title = Text(entry, "title");
        if (string.IsNullOrWhiteSpace(title) || ConflictingIsbns(entry, canonical)) return null;
        var date = Text(entry, "publish_date");
        var year = Regex.Match(date, @"\b(?:18|19|20|21)\d{2}\b").Value;
        var pages = entry.TryGetProperty("number_of_pages", out var pageValue) && pageValue.ValueKind == JsonValueKind.Number && pageValue.TryGetInt32(out var count)
            ? Math.Max(0, count) : 0;
        string? cover = null;
        if (entry.TryGetProperty("cover", out var covers) && covers.ValueKind == JsonValueKind.Object)
        {
            var value = Text(covers, "large");
            if (value.Length == 0) value = Text(covers, "medium");
            if (Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http")
                cover = new UriBuilder(uri) { Scheme = "https", Port = -1 }.Uri.AbsoluteUri;
        }
        ct.ThrowIfCancellationRequested();
        var reference = NumberedBooks.FindByIsbn(canonical);
        var numbering = reference is not null ? (reference.Series, reference.Number) : await ReadNumberingAsync(canonical, ct);
        var book = new Book
        {
            Title = title,
            Authors = Names(entry, "authors"),
            Isbn = canonical,
            Publisher = Names(entry, "publishers"),
            PublicationYear = year,
            PageCount = pages,
            Series = numbering?.Item1 ?? InferSeries($"{title} {Text(entry, "subtitle")}"),
            BookNumber = numbering?.Item2.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "",
            CoverUrl = cover
        };
        return new(book, null, null, "Open Library");
    }

    private static bool ConflictingIsbns(JsonElement book, string isbn)
    {
        if (!book.TryGetProperty("identifiers", out var identifiers) || identifiers.ValueKind != JsonValueKind.Object) return false;
        foreach (var field in identifiers.EnumerateObject())
        {
            if (field.Name is not ("isbn_10" or "isbn_13") || field.Value.ValueKind != JsonValueKind.Array) continue;
            foreach (var id in field.Value.EnumerateArray())
                if (id.ValueKind == JsonValueKind.String && IsbnUtility.Canonical(id.GetString()) is { } listed && listed != isbn)
                    return true;
        }
        return false;
    }

    private async Task<(TrekSeries, int)?> ReadNumberingAsync(string isbn, CancellationToken ct)
    {
        // Optional edition metadata must not discard a successful title/author lookup.
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(4));
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"https://openlibrary.org/isbn/{isbn}.json");
            request.Headers.UserAgent.ParseAdd("StarfleetLibrary/1.0");
            using var response = await client.SendAsync(request, timeout.Token);
            if (!response.IsSuccessStatusCode) return null;
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(timeout.Token));
            if (json.RootElement.ValueKind != JsonValueKind.Object || !json.RootElement.TryGetProperty("series", out var values)) return null;
            var series = values.ValueKind == JsonValueKind.String ? new[] { values.GetString()! } :
                values.ValueKind == JsonValueKind.Array ? values.EnumerateArray().Where(value => value.ValueKind == JsonValueKind.String).Select(value => value.GetString()!).ToArray() : [];
            return NumberedBooks.FromSeriesMetadata(series);
        }
        catch (Exception error) when (error is HttpRequestException or JsonException or OperationCanceledException) { return null; }
    }

    private static string Text(JsonElement value, string property) =>
        value.ValueKind == JsonValueKind.Object && value.TryGetProperty(property, out var text) && text.ValueKind == JsonValueKind.String
            ? text.GetString()?.Trim() ?? "" : "";

    private static string Names(JsonElement value, string property) =>
        value.TryGetProperty(property, out var list) && list.ValueKind == JsonValueKind.Array
            ? string.Join(", ", list.EnumerateArray().Select(item => Text(item, "name")).Where(name => name.Length > 0)) : "";

    private static TrekSeries InferSeries(string value)
    {
        var title = value.ToLowerInvariant();
        if (title.Contains("next generation")) return TrekSeries.NextGeneration;
        if (title.Contains("deep space nine") || title.Contains("deep space 9")) return TrekSeries.DeepSpaceNine;
        if (title.Contains("voyager")) return TrekSeries.Voyager;
        if (title.Contains("discovery")) return TrekSeries.Discovery;
        if (title.Contains("strange new worlds")) return TrekSeries.StrangeNewWorlds;
        if (title.Contains("picard")) return TrekSeries.Picard;
        if (title.Contains("enterprise")) return TrekSeries.Enterprise;
        if (title.Contains("original series")) return TrekSeries.OriginalSeries;
        return BookClassification.MainSeries(new Book { Title = value });
    }
}

