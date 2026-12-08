using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using StarfleetLibrary.Core;

namespace StarfleetLibrary.Server;

internal static partial class IsbnCoverLookup
{
    internal sealed record Choice(UploadedImage Image, string Source, string MatchType, string? Title, string? Authors, int? Year);
    private sealed record LibraryCover(long Id, string MatchType, string? Title = null, string? Authors = null, int? Year = null);
    internal sealed record Choices(List<Choice> Covers, bool Incomplete);

    internal static async Task<Choices> FindChoicesAsync(HttpClient client, string? isbn, string? title, string? publisherPage, CancellationToken ct,
        bool searchByTitle = false, string? authors = null)
    {
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
        budget.CancelAfter(TimeSpan.FromSeconds(18));

        async Task<(T? Value, bool Incomplete)> Attempt<T>(Func<CancellationToken, Task<T?>> read, int seconds = 5, bool enabled = true) where T : class
        {
            if (!enabled) return (null, false);
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(budget.Token);
            deadline.CancelAfter(TimeSpan.FromSeconds(seconds));
            try
            {
                deadline.Token.ThrowIfCancellationRequested();
                return (await read(deadline.Token), false);
            }
            catch (Exception e) when (e is HttpRequestException or IOException or OperationCanceledException or TimeoutException or JsonException or CatalogException)
            {
                ct.ThrowIfCancellationRequested();
                return (null, true);
            }
        }

        async Task<(UploadedImage? Value, bool Incomplete)> PenguinRandomHouse()
        {
            if (isbn is null) return (null, false);
            var large = await Attempt(token => FetchAsync(client, new Uri($"https://images.penguinrandomhouse.com/cover/m/{isbn}?alt=none"),
                token, CoverStorage.PublisherMaximumEdge));
            if (large.Value != null) return large;
            var standard = await Attempt(token => FetchAsync(client, new Uri($"https://images.penguinrandomhouse.com/cover/{isbn}?alt=none"), token));
            return (standard.Value, large.Incomplete || standard.Incomplete);
        }

        var hasIsbn = isbn != null;
        var hasTitle = searchByTitle && !string.IsNullOrWhiteSpace(title);
        var simon = Attempt(token => SimonSchusterCoverLookup.FindAsync(client, isbn!, title, publisherPage, token), seconds: 10, enabled: hasIsbn);
        var penguin = PenguinRandomHouse();
        var fetched = new HashSet<long>();
        var library = Attempt(token => FetchAsync(client, new Uri($"https://covers.openlibrary.org/b/isbn/{isbn}-L.jpg?default=false"), token, fetchedLibraryIds: fetched), enabled: hasIsbn);
        var editionIds = Attempt<long[]>(token => EditionCoverIdsAsync(client, isbn!, token), seconds: 8, enabled: hasIsbn);
        var byAuthor = Attempt<LibraryCover[]>(token => WorkCoversAsync(client, title!, authors, token), seconds: 10, enabled: hasTitle && !string.IsNullOrWhiteSpace(authors));
        var byTitle = Attempt<LibraryCover[]>(token => WorkCoversAsync(client, title!, null, token), seconds: 10, enabled: hasTitle);
        await Task.WhenAll(simon, penguin, library, editionIds, byAuthor, byTitle);

        var covers = new List<Choice>();
        var ids = await editionIds;
        var authorMatches = await byAuthor;
        var titleMatches = await byTitle;
        var incomplete = ids.Incomplete || authorMatches.Incomplete || titleMatches.Incomplete;
        static int Rank(string type) => type == "isbn" ? 0 : type == "titleAuthor" ? 1 : 2;
        void Add((UploadedImage? Value, bool Incomplete) result, string source, LibraryCover? match = null)
        {
            incomplete |= result.Incomplete;
            if (result.Value is not { } image) return;
            var candidate = new Choice(image, source, match?.MatchType ?? "isbn", match?.Title, match?.Authors, match?.Year);
            var duplicate = covers.FindIndex(c => c.Image.Jpeg.AsSpan().SequenceEqual(image.Jpeg));
            if (duplicate < 0) covers.Add(candidate);
            else if (Rank(candidate.MatchType) < Rank(covers[duplicate].MatchType)) covers[duplicate] = candidate;
        }

        Add(await simon, "Simon & Schuster");
        Add(await penguin, "Penguin Random House");
        Add(await library, "Open Library");

        var exact = (ids.Value ?? []).Select(id => new LibraryCover(id, "isbn")).ToArray();
        var known = exact.Select(c => c.Id).ToHashSet();
        var authored = (authorMatches.Value ?? []).Where(c => known.Add(c.Id)).ToArray();
        var titleOnly = (titleMatches.Value ?? []).Where(c => known.Add(c.Id)).ToArray();
        var alternatives = authored.Take(1).Concat(titleOnly.Take(1)).Concat(authored.Skip(1)).Concat(titleOnly.Skip(1)).ToArray();

        async Task Fill(IEnumerable<LibraryCover> matches, int limit)
        {
            foreach (var match in matches)
            {
                if (covers.Count >= limit) break;
                if (fetched.Contains(match.Id)) continue;
                var url = new Uri($"https://covers.openlibrary.org/b/id/{match.Id}-L.jpg?default=false");
                Add(await Attempt(token => FetchAsync(client, url, token, fetchedLibraryIds: fetched)), "Open Library", match);
            }
        }

        const int maximum = 6;
        // Keep room for two distinct work-cover alternatives even when the exact edition lists many images.
        await Fill(exact, alternatives.Length > 0 ? maximum - 2 : maximum);
        await Fill(alternatives, Math.Min(maximum, covers.Count + 2));
        await Fill(exact, maximum);
        await Fill(alternatives, maximum);
        ct.ThrowIfCancellationRequested();
        if (covers.Count != 0) return new(covers.OrderBy(c => Rank(c.MatchType)).ToList(), incomplete);
        if (incomplete) throw new CatalogException("A cover provider could not complete the search. Try again or upload a cover.", 503);
        throw new CatalogException(hasTitle ? "No matching covers were found. You can upload one." : "No cover was found for this ISBN. You can upload one.", 404);
    }

    private static async Task<long[]?> EditionCoverIdsAsync(HttpClient client, string isbn, CancellationToken ct)
    {
        var url = new Uri($"https://openlibrary.org/isbn/{isbn}.json");
        for (var redirects = 0; redirects <= 3; redirects++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Accept.ParseAdd("application/json");
            using var response = await OpenLibraryMetadata.SendAsync(client, request, ct);
            if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone) return [];
            if (response.StatusCode is HttpStatusCode.MovedPermanently or HttpStatusCode.Found or HttpStatusCode.SeeOther
                or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect)
            {
                if (response.Headers.Location is not { } location || !Uri.TryCreate(url, location, out var next) ||
                    next.Scheme != "https" || next.Host != "openlibrary.org" || !next.IsDefaultPort || next.UserInfo.Length != 0 ||
                    next.Fragment.Length != 0 || next.Query.Length != 0 || !EditionJsonPath().IsMatch(next.AbsolutePath))
                    throw new HttpRequestException("Unexpected edition metadata redirect.");
                url = next;
                continue;
            }
            response.EnsureSuccessStatusCode();
            await response.Content.LoadIntoBufferAsync(256 * 1024, ct);
            using var document = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(ct));
            var edition = document.RootElement;
            if (edition.ValueKind != JsonValueKind.Object) throw new JsonException("Invalid edition metadata.");
            // Skip records that combine the ISBNs of separate editions.
            var matched = false;
            foreach (var field in new[] { "isbn_10", "isbn_13" })
            {
                if (!edition.TryGetProperty(field, out var numbers)) continue;
                if (numbers.ValueKind != JsonValueKind.Array) return [];
                foreach (var number in numbers.EnumerateArray())
                {
                    if (number.ValueKind != JsonValueKind.String || IsbnUtility.Canonical(number.GetString()) != isbn) return [];
                    matched = true;
                }
            }
            if (!matched || !edition.TryGetProperty("covers", out var covers) || covers.ValueKind != JsonValueKind.Array) return [];
            return covers.EnumerateArray().Select(v => v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var id) ? id : 0)
                .Where(id => id > 0).Distinct().Take(8).ToArray();
        }
        throw new HttpRequestException("Too many edition metadata redirects.");
    }

    [GeneratedRegex(@"^/books/OL[0-9]+M(?:/[^/]+)?\.json$", RegexOptions.CultureInvariant)]
    private static partial Regex EditionJsonPath();
}
