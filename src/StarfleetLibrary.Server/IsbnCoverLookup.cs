using System.Net;
using System.Text.RegularExpressions;

namespace StarfleetLibrary.Server;

internal static partial class IsbnCoverLookup
{
    internal static async Task<(UploadedImage Image, string Source)> FindAsync(
        HttpClient client, string isbn, bool publisherOnly, string? title, string? publisherPage, CancellationToken ct)
    {
        const string prh = "Penguin Random House";
        Uri publisherImage = new($"https://images.penguinrandomhouse.com/cover/{isbn}?alt=none");
        (string Name, Func<CancellationToken, Task<UploadedImage?>> Read)[] sources = publisherOnly
            ? [("Simon & Schuster", token => SimonSchusterCoverLookup.FindAsync(client, isbn, title, publisherPage, token)),
               (prh, token => FetchAsync(client, new Uri($"https://images.penguinrandomhouse.com/cover/m/{isbn}?alt=none"), token, CoverStorage.PublisherMaximumEdge)),
               (prh, token => FetchAsync(client, publisherImage, token))]
            : [("Open Library", token => FetchAsync(client, new Uri($"https://covers.openlibrary.org/b/isbn/{isbn}-L.jpg?default=false"), token)),
               (prh, token => FetchAsync(client, publisherImage, token))];
        var unavailable = false;
        foreach (var source in sources)
        {
            ct.ThrowIfCancellationRequested();
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
            deadline.CancelAfter(TimeSpan.FromSeconds(10));
            try
            {
                if (await source.Read(deadline.Token) is { } image) return (image, source.Name);
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException or TimeoutException or CatalogException)
            {
                ct.ThrowIfCancellationRequested();
                unavailable = true;
            }
        }
        if (unavailable) throw new CatalogException("A cover provider could not complete the search. Try again or upload a cover.", 503);
        throw new CatalogException(publisherOnly ? "No publisher cover was found for this ISBN. Try Find Covers to search other sources, or upload a cover."
            : "No cover was found for this ISBN. You can upload one.", 404);
    }

    private static async Task<UploadedImage?> FetchAsync(HttpClient client, Uri source, CancellationToken ct, int maximumEdge = CoverStorage.MaximumEdge, ISet<long>? fetchedLibraryIds = null)
    {
        var url = source;
        long? previousId = null;
        for (var redirects = 0; redirects <= 4; redirects++)
        {
            if (fetchedLibraryIds != null && url.Host == "covers.openlibrary.org" && LibraryImageId().Match(url.AbsolutePath) is { Success: true } match &&
                long.TryParse(match.Groups[1].Value, out var id))
            {
                if (id != previousId && !fetchedLibraryIds.Add(id)) return null;
                previousId = id;
            }
            using var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
            if (response.StatusCode is HttpStatusCode.MovedPermanently or HttpStatusCode.Found or HttpStatusCode.SeeOther
                or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect)
            {
                if (source.Host != "covers.openlibrary.org" || response.Headers.Location is not { } location ||
                    !Uri.TryCreate(url, location, out var next) || !IsLibraryCover(next))
                    throw new HttpRequestException("Unexpected cover redirect.");
                url = next;
                continue;
            }
            if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone) return null;
            response.EnsureSuccessStatusCode();
            return await ReadRemoteImageAsync(response, ct, maximumEdge);
        }
        throw new HttpRequestException("Too many cover redirects.");
    }

    internal static async Task<UploadedImage> ReadRemoteImageAsync(HttpResponseMessage response, CancellationToken ct, int maximumEdge = CoverStorage.MaximumEdge)
    {
        if (response.Content.Headers.ContentLength > CoverStorage.MaximumBytes)
            throw new HttpRequestException("Cover provider returned an oversized image.");
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        return await UploadedImage.ReadAsync(stream, maximumEdge, square: false, ct);
    }

    private static bool IsLibraryCover(Uri url)
    {
        if (url.Scheme != Uri.UriSchemeHttps || !url.IsDefaultPort || url.UserInfo.Length != 0 || url.Fragment.Length != 0) return false;
        if (url.Host == "covers.openlibrary.org") return url.AbsolutePath.StartsWith("/b/", StringComparison.Ordinal);
        // The library stores older and newer covers in different Internet Archive ZIP collections.
        if (url.Host == "archive.org") return ArchiveCoverPath().IsMatch(url.AbsolutePath);
        return ArchiveMirror().IsMatch(url.Host) && url.AbsolutePath == "/view_archive.php";
    }

    [GeneratedRegex(@"^/b/id/([0-9]+)-L\.jpg$", RegexOptions.CultureInvariant)]
    private static partial Regex LibraryImageId();

    [GeneratedRegex(@"^/download/(?:olcovers[0-9]+|[sml]_covers_[0-9]+)/", RegexOptions.CultureInvariant)]
    private static partial Regex ArchiveCoverPath();

    [GeneratedRegex(@"^(?:ia|dn)[0-9]+\.[a-z]{2}\.archive\.org$", RegexOptions.CultureInvariant)]
    private static partial Regex ArchiveMirror();
}
