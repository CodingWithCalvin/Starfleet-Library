using System.Text.Json;
using System.Text.RegularExpressions;

namespace StarfleetLibrary.Core;

public sealed record CoverCandidate(string Title, string Authors, string Edition, string Isbn, string ImageUrl, string SourceUrl, BookFormat? Format = null);
public sealed record CoverSearchResult(CoverCandidate[] Covers, string? Notice = null);
public sealed record TitleLookupEdition(string Title, string Authors, string Isbn, string Publisher, string PublicationYear,
    BookFormat? SuggestedFormat, string MetadataSource);
public sealed record EditionSearchResult(CoverCandidate[] Covers, TitleLookupEdition[] Editions, bool Incomplete)
{
    public string Notice => Incomplete ? "Some editions could not be loaded. You can retry the search."
        : "Showing editions from the first four matching works. Refine the title or author if needed.";
}

/// <summary>Finds Open Library editions and artwork by title or ISBN.</summary>
public sealed class CoverSearch(HttpClient client)
{
    private static readonly SemaphoreSlim Requests = new(1, 1);
    private static DateTimeOffset nextRequest;
    private const int Limit = 18;

    public async Task<CoverSearchResult> SearchAsync(string title, string authors, string? isbn = null, CancellationToken ct = default)
    {
        var canonical = string.IsNullOrWhiteSpace(isbn) ? null : IsbnUtility.Canonical(isbn)
            ?? throw new ArgumentException("Enter a valid ISBN, or search by title instead.");
        if (canonical is null && string.IsNullOrWhiteSpace(title)) throw new ArgumentException("Enter a title to search for covers.");
        var covers = new Dictionary<string, CoverCandidate>();
        if (canonical is not null)
        {
            var key = "ISBN:" + canonical;
            using var exact = await GetJsonAsync("https://openlibrary.org/api/books?bibkeys=" + Uri.EscapeDataString(key) + "&format=json&jscmd=data", ct);
            if (exact.RootElement.TryGetProperty(key, out var book) && book.ValueKind == JsonValueKind.Object &&
                book.TryGetProperty("cover", out var art) && art.ValueKind == JsonValueKind.Object)
            {
                var url = Text(art, "large");
                if (url.Length == 0) url = Text(art, "medium");
                if (Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Host == "covers.openlibrary.org" && uri.Scheme is "http" or "https")
                {
                    url = new UriBuilder(uri) { Scheme = "https", Port = -1 }.Uri.AbsoluteUri;
                    covers[url] = new(Text(book, "title"), Names(book), "ISBN match · " + Text(book, "publish_date"), canonical, url, "https://openlibrary.org/isbn/" + canonical);
                }
            }
            if (covers.Count > 0) return new(covers.Values.ToArray(), "ISBN match found. Search by title for other editions and alternate artwork.");
            return new([], "No cover found for this ISBN. Try title and author search for other editions.");
        }

        var editions = await FindEditionsAsync(title, authors, ct);
        return new(editions.Covers.Where(c => c.ImageUrl.Length > 0).DistinctBy(c => c.ImageUrl).Take(Limit).ToArray(), editions.Notice);
    }

    // Include editions without artwork: their ISBNs are still useful for identifying a copy.
    public async Task<EditionSearchResult> FindEditionsAsync(string title, string authors, CancellationToken ct = default, TimeSpan? timeLimit = null)
    {
        if (string.IsNullOrWhiteSpace(title)) throw new ArgumentException("Enter a title to search for editions.");
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        if (timeLimit is { } limit) deadline.CancelAfter(limit);
        var candidates = new List<CoverCandidate>();
        var matches = new Dictionary<string, (TitleLookupEdition Edition, bool CombinedRecord)>();
        var query = "title=" + Uri.EscapeDataString(title.Trim()) +
            (string.IsNullOrWhiteSpace(authors) ? "" : "&author=" + Uri.EscapeDataString(authors.Trim()));
        using var search = await GetJsonAsync("https://openlibrary.org/search.json?" + query + "&fields=key,title,author_name,cover_i,first_publish_year&limit=8", deadline.Token);
        if (!search.RootElement.TryGetProperty("docs", out var docs) || docs.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("Open Library returned an unreadable search result. Try again.");
        var incomplete = false;
        var workCount = 0;
        foreach (var doc in docs.EnumerateArray())
        {
            if (deadline.IsCancellationRequested) { incomplete = true; break; }
            if (doc.ValueKind != JsonValueKind.Object) continue;
            var name = Text(doc, "title");
            var author = Strings(doc, "author_name");
            var key = Text(doc, "key");
            if (!key.StartsWith('/')) key = "/works/" + key;
            if (!Regex.IsMatch(key, @"^/works/OL\d+W$")) continue;
            var source = "https://openlibrary.org" + key;
            if (doc.TryGetProperty("cover_i", out var coverId) && coverId.TryGetInt64Safe(out var id))
                candidates.Add(new(name, author, "Open Library · " + Text(doc, "first_publish_year"), "", ImageUrl(id), source));
            // Keep the search bounded even for works with hundreds of editions.
            if (workCount++ >= 4) continue;
            try
            {
                using var editions = await GetJsonAsync(source + "/editions.json?limit=50", deadline.Token);
                if (!editions.RootElement.TryGetProperty("entries", out var entries) || entries.ValueKind != JsonValueKind.Array)
                    throw new InvalidDataException("Open Library returned an unreadable editions list.");
                foreach (var edition in entries.EnumerateArray().Take(50))
                {
                    if (edition.ValueKind != JsonValueKind.Object) continue;
                    var editionKey = Text(edition, "key");
                    var editionSource = Regex.IsMatch(editionKey, @"^/books/OL\d+M$") ? "https://openlibrary.org" + editionKey : source;
                    var isbns = EditionIsbns(edition).Distinct().ToArray();
                    var editionIsbn = isbns.FirstOrDefault() ?? "";
                    var format = Text(edition, "physical_format");
                    var publisher = Strings(edition, "publishers");
                    var date = Text(edition, "publish_date");
                    var description = string.Join(" · ", new[] { date, format.Length > 0 ? format : "Format not listed", publisher }.Where(v => v.Length > 0));
                    var editionTitle = Text(edition, "title");
                    if (string.IsNullOrWhiteSpace(editionTitle)) editionTitle = name;
                    var suggestedFormat = ParseFormat(format);
                    if (!string.IsNullOrWhiteSpace(editionTitle) && (isbns.Length > 0 || editionSource != source))
                    {
                        // A combined record does not tie its binding, imprint, or date to any one ISBN.
                        var combined = isbns.Length > 1;
                        var year = combined ? "" : Regex.Match(date, @"\b(?:18|19|20|21)\d{2}\b").Value;
                        foreach (var isbn in isbns.DefaultIfEmpty(""))
                        {
                            var identity = isbn.Length > 0 ? isbn : editionKey;
                            if (!matches.TryGetValue(identity, out var prior) || (prior.CombinedRecord && !combined))
                                matches[identity] = (new(editionTitle, author, isbn, combined ? "" : publisher,
                                    year, combined ? null : suggestedFormat, "Open Library"), combined);
                        }
                    }
                    var imageUrls = edition.TryGetProperty("covers", out var ids) && ids.ValueKind == JsonValueKind.Array
                        ? ids.EnumerateArray().Select(value => value.TryGetInt64Safe(out var cover) ? ImageUrl(cover) : "").Where(value => value.Length > 0).Distinct().ToArray() : [];
                    foreach (var image in imageUrls.Length > 0 ? imageUrls : [""])
                        candidates.Add(new(editionTitle, author, description, editionIsbn, image, editionSource, suggestedFormat));
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or InvalidDataException or JsonException or OperationCanceledException && !ct.IsCancellationRequested)
            { incomplete = true; }
        }
        ct.ThrowIfCancellationRequested();
        return new(candidates.OrderByDescending(c => c.Isbn.Length > 0).DistinctBy(c => (c.SourceUrl, c.Isbn, c.ImageUrl)).ToArray(),
            matches.Values.Select(m => m.Edition).ToArray(), incomplete);
    }

    public static BookFormat? ParseFormat(string value)
    {
        var format = Regex.Replace(value.ToLowerInvariant(), "[^a-z0-9]+", " ").Trim();
        if (Regex.IsMatch(format, @"\b(audio|audiobook|mp3|cassette)\b")) return BookFormat.Audiobook;
        if (Regex.IsMatch(format, @"\b(ebook|e book|epub|electronic|kindle|pdf|mobi|digital book)\b")) return BookFormat.Ebook;
        if (Regex.IsMatch(format, @"\b(hardcover|hardback|hard cover)\b")) return BookFormat.Hardcover;
        if (Regex.IsMatch(format, @"\b(paperback|softcover|softback|soft cover|mass market)\b")) return BookFormat.Paperback;
        return null;
    }
    public static CoverCandidate[] EditionsForFormat(IEnumerable<CoverCandidate> candidates, BookFormat format) => candidates
        .Where(c => IsbnUtility.IsValid(c.Isbn)).OrderBy(c => c.Format == format ? 0 : c.Format is null ? 1 : 2)
        .DistinctBy(c => c.Isbn).ToArray();

    private async Task<JsonDocument> GetJsonAsync(string url, CancellationToken ct)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(25));
        await Requests.WaitAsync(deadline.Token);
        try
        {
            var delay = nextRequest - DateTimeOffset.UtcNow;
            if (delay > TimeSpan.Zero) await Task.Delay(delay, deadline.Token);
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Accept.ParseAdd("application/json");
            request.Headers.UserAgent.ParseAdd("StarfleetLibrary/1.0 (+https://github.com/CodingWithCalvin/Starfleet-Library)");
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token);
            if (!response.IsSuccessStatusCode) throw new HttpRequestException($"Open Library is unavailable (HTTP {(int)response.StatusCode}). Try again shortly or use web search.");
            const int maxBytes = 2 * 1024 * 1024;
            if (response.Content.Headers.ContentLength > maxBytes) throw new InvalidDataException("The cover search response was too large. Narrow your search.");
            await using var stream = await response.Content.ReadAsStreamAsync(deadline.Token);
            using var buffer = new MemoryStream();
            var chunk = new byte[16384];
            int read;
            while ((read = await stream.ReadAsync(chunk, deadline.Token)) > 0)
            {
                if (buffer.Length + read > maxBytes) throw new InvalidDataException("The cover search response was too large. Narrow your search.");
                buffer.Write(chunk, 0, read);
            }
            var json = JsonDocument.Parse(buffer.ToArray());
            if (json.RootElement.ValueKind == JsonValueKind.Object) return json;
            json.Dispose();
            throw new InvalidDataException("Open Library returned an unreadable response. Try again.");
        }
        finally { nextRequest = DateTimeOffset.UtcNow.AddSeconds(1); Requests.Release(); }
    }

    private static string Text(JsonElement item, string key) => item.TryGetProperty(key, out var value) && value.ValueKind is JsonValueKind.String or JsonValueKind.Number ? value.ToString() : "";
    private static string Strings(JsonElement item, string key) => item.TryGetProperty(key, out var values) && values.ValueKind == JsonValueKind.Array ? string.Join(", ", values.EnumerateArray().Where(v => v.ValueKind == JsonValueKind.String).Select(v => v.GetString())) : "";
    private static string ImageUrl(long id) => id > 0 ? $"https://covers.openlibrary.org/b/id/{id}-L.jpg?default=false" : "";
    private static IEnumerable<string> EditionIsbns(JsonElement edition)
    {
        foreach (var key in new[] { "isbn_13", "isbn_10" })
            if (edition.TryGetProperty(key, out var values) && values.ValueKind == JsonValueKind.Array)
                foreach (var value in values.EnumerateArray())
                    if (value.ValueKind == JsonValueKind.String && IsbnUtility.Canonical(value.GetString()) is { } isbn)
                        yield return isbn;
    }
    private static string Names(JsonElement item) => item.TryGetProperty("authors", out var values) && values.ValueKind == JsonValueKind.Array ? string.Join(", ", values.EnumerateArray().Where(v => v.ValueKind == JsonValueKind.Object).Select(v => Text(v, "name"))) : "";
}

internal static class CoverJson
{
    internal static bool TryGetInt64Safe(this JsonElement element, out long value)
    {
        value = 0;
        return element.ValueKind == JsonValueKind.Number && element.TryGetInt64(out value);
    }
}
