using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace StarfleetLibrary.Server;

internal static partial class SimonSchusterCoverLookup
{
    private const string ImageHost = "d28hgpri8am2if.cloudfront.net";
    private const int MaximumPageBytes = 2 * 1024 * 1024;

    internal static async Task<UploadedImage?> FindAsync(HttpClient client, string isbn, string? title, string? publisherPage, CancellationToken ct)
    {
        var slugs = new[] { PublisherTitleSlug(publisherPage, isbn), TitleSlug(title) };
        foreach (var slug in slugs.Where(value => value.Length > 0).Distinct())
        {
            // S&S publishes each high-resolution file under the edition ISBN, including in the filename.
            var candidate = new Uri($"https://{ImageHost}/book_images/onix/cvr{isbn}/{slug}-{isbn}_hr.jpg");
            if (await DownloadAsync(client, candidate, fromPage: false, ct) is { } image) return image;
        }

        // Catalog titles can differ from the filename. The publisher's book page links the actual download.
        var page = new Uri($"https://www.simonandschuster.com/books/{isbn}");
        for (var redirects = 0; redirects <= 3; redirects++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, page);
            request.Headers.Accept.ParseAdd("text/html");
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone) return null;
            if (response.StatusCode is HttpStatusCode.MovedPermanently or HttpStatusCode.Found or HttpStatusCode.SeeOther
                or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect)
            {
                if (response.Headers.Location is not { } location || !Uri.TryCreate(page, location, out var next) ||
                    !IsHttps(next) || next.Host is not ("www.simonandschuster.com" or "simonandschuster.com") ||
                    !next.AbsolutePath.StartsWith("/books/", StringComparison.Ordinal))
                    throw new HttpRequestException("Unexpected publisher book page redirect.");
                if (!next.AbsolutePath.TrimEnd('/').EndsWith("/" + isbn, StringComparison.Ordinal)) return null;
                page = next;
                continue;
            }

            response.EnsureSuccessStatusCode();
            await response.Content.LoadIntoBufferAsync(MaximumPageBytes, ct);
            var html = await response.Content.ReadAsStringAsync(ct);
            foreach (Match link in Href().Matches(html))
            {
                ct.ThrowIfCancellationRequested();
                var value = WebUtility.HtmlDecode(link.Groups["href"].Value);
                if (!Uri.TryCreate(page, value, out var asset) || !IsHttps(asset) || asset.Host != ImageHost ||
                    asset.Query.Length != 0 || !asset.AbsolutePath.StartsWith($"/book_images/onix/cvr{isbn}/", StringComparison.Ordinal) ||
                    !asset.AbsolutePath.EndsWith($"-{isbn}_hr.jpg", StringComparison.OrdinalIgnoreCase) ||
                    asset.Segments.Length != 5) continue;
                return await DownloadAsync(client, asset, fromPage: true, ct);
            }
            return null;
        }
        throw new HttpRequestException("Too many publisher book page redirects.");
    }

    private static async Task<UploadedImage?> DownloadAsync(HttpClient client, Uri asset, bool fromPage, CancellationToken ct)
    {
        using var response = await client.GetAsync(asset, HttpCompletionOption.ResponseHeadersRead, ct);
        // The CDN returns 403 for a missing object. The product page can still list a different filename.
        if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone ||
            response.StatusCode == HttpStatusCode.Forbidden && !fromPage) return null;
        response.EnsureSuccessStatusCode();
        return await IsbnCoverLookup.ReadRemoteImageAsync(response, ct, CoverStorage.PublisherMaximumEdge);
    }

    private static bool IsHttps(Uri uri) => uri.Scheme == Uri.UriSchemeHttps && uri.IsDefaultPort &&
        uri.UserInfo.Length == 0 && uri.Fragment.Length == 0;

    private static string PublisherTitleSlug(string? source, string isbn)
    {
        // A saved publisher URL supplies a title hint only. Network requests always use fixed provider hosts.
        if (!Uri.TryCreate(source, UriKind.Absolute, out var page) || !IsHttps(page) ||
            page.Host is not ("www.simonandschuster.com" or "simonandschuster.com") || page.Query.Length != 0) return "";
        var segments = page.Segments;
        if (segments.Length < 5 || segments[1] != "books/" || segments[^1].TrimEnd('/') != isbn) return "";
        var title = Uri.UnescapeDataString(segments[2].TrimEnd('/'));
        return title.IndexOfAny(['/', '\\', '?', '#']) >= 0 ? "" : TitleSlug(title);
    }

    private static string TitleSlug(string? title)
    {
        if (string.IsNullOrWhiteSpace(title) || title.Length > 500) return "";
        var slug = new StringBuilder();
        var pendingDash = false;
        foreach (var c in title.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark || c is '\'' or '’') continue;
            if (!char.IsAsciiLetterOrDigit(c)) { pendingDash = slug.Length > 0; continue; }
            if (pendingDash) slug.Append('-');
            slug.Append(char.ToLowerInvariant(c));
            pendingDash = false;
        }
        return slug.ToString();
    }

    [GeneratedRegex("""\shref\s*=\s*(?:"(?<href>[^"]+)"|'(?<href>[^']+)')""",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex Href();
}
