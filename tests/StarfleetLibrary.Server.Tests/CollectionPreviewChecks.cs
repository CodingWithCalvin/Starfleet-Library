using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using SkiaSharp;
using StarfleetLibrary.Core;
using StarfleetLibrary.Server.Data;

namespace StarfleetLibrary.Server.Tests;

internal static class CollectionPreviewChecks
{
    private const string Origin = "https://library.example";

    internal static async Task Run(LibraryDatabase db, Func<Member, Task<HttpClient>> signIn, HttpClient visitor,
        Guid ownedEdition, Guid wishedEdition)
    {
        const string name = "Spock’s \"Science\" & <Fiction>";
        const string handle = "public-preview-test";
        const string bio = "Personal shelf biography, private";
        const string notes = "Personal inscription, private";
        var member = new Member { DisplayName = name };
        db.Members.Add(member);
        await db.SaveChangesAsync();
        using var owner = await signIn(member);
        (await owner.PutAsJsonAsync("/api/account/profile", new { displayName = name, bio })).EnsureSuccessStatusCode();
        foreach (var copy in new[] { new CollectionCopy { EditionId = ownedEdition, Notes = notes }, new CollectionCopy { EditionId = ownedEdition },
                     new CollectionCopy { EditionId = wishedEdition, Ownership = OwnershipStatus.Wishlist } })
            (await owner.PostAsJsonAsync("/api/collection", copy)).EnsureSuccessStatusCode();
        using var publicState = await owner.PutAsJsonAsync("/api/sharing/public", new { enabled = true });
        publicState.EnsureSuccessStatusCode();
        var token = (await publicState.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("publicToken").GetString();
        var tokenPath = "/?view=shared&public=" + token;
        var handlePath = "/u/" + handle;

        async Task<Uri> CheckPublic(string requestPath, string canonical)
        {
            using var response = await visitor.GetAsync(requestPath);
            response.EnsureSuccessStatusCode();
            Check(response.Content.Headers.ContentType?.MediaType == "text/html" && response.Headers.CacheControl?.NoStore == true,
                "A shared collection page must serve uncached HTML.");
            var html = await response.Content.ReadAsStringAsync();
            var head = html[..html.IndexOf("</head>", StringComparison.OrdinalIgnoreCase)];
            Check(!head.Contains("<Fiction>") && !html.Contains(bio) && !html.Contains(notes), "The share page leaked raw markup or private details.");
            var tags = SocialTags(head);
            Check(tags["og:title"].Contains(name, StringComparison.Ordinal), "The preview title did not preserve the member's display name as text.");
            Check(tags["og:url"] == Origin + canonical && tags["twitter:card"] == "summary_large_image",
                "Sharing returned the wrong canonical URL or social card type.");
            Check(Regex.IsMatch(tags["og:description"], @"\b1\b") && tags["og:image:width"] == "1200" && tags["og:image:height"] == "630",
                "The preview metadata should describe one distinct owned edition and a 1200×630 image.");
            var image = new Uri(tags["og:image"], UriKind.Absolute);
            Check(image.GetLeftPart(UriPartial.Authority) == Origin && !image.PathAndQuery.Contains("/covers/"),
                "The share image needs an absolute first-party URL separate from individual book covers.");
            return image;
        }
        async Task CheckUnpersonalized(string path)
        {
            using var response = await visitor.GetAsync(path);
            var html = await response.Content.ReadAsStringAsync();
            Check(!html.Contains("public-preview-test", StringComparison.OrdinalIgnoreCase) && !html.Contains(token!, StringComparison.OrdinalIgnoreCase)
                && !html.Contains("Spock", StringComparison.Ordinal) && !html.Contains(bio), "Private or unavailable pages retained shelf-specific social data.");
        }

        var image = await CheckPublic(tokenPath, tokenPath);
        (await owner.PutAsJsonAsync("/api/sharing/handle", new { handle })).EnsureSuccessStatusCode();
        Check(await CheckPublic(handlePath, handlePath) == image && await CheckPublic("/?public=" + token, handlePath) == image,
            "Named and token share links produced different images for the same collection.");
        using (var response = await visitor.GetAsync(image.PathAndQuery))
        {
            response.EnsureSuccessStatusCode();
            Check(response.Content.Headers.ContentType?.MediaType == "image/jpeg" && response.Headers.CacheControl?.NoStore == true,
                "A public social preview should be a fresh JPEG available to an anonymous crawler.");
            var bytes = await response.Content.ReadAsByteArrayAsync();
            using var bitmap = SKBitmap.Decode(bytes);
            Check(bytes is [0xff, 0xd8, ..] && bitmap is { Width: 1200, Height: 630 }, "The preview does not decode as a 1200×630 JPEG.");
        }
        foreach (var path in new[] { handlePath, image.PathAndQuery })
        {
            using var request = new HttpRequestMessage(HttpMethod.Head, path);
            using var head = await visitor.SendAsync(request);
            Check(head.StatusCode == HttpStatusCode.OK && (await head.Content.ReadAsByteArrayAsync()).Length == 0, "A crawler HEAD request returned a body or failed.");
        }
        await CheckUnpersonalized("/?view=collection");
        await CheckUnpersonalized("/?view=shared&friend=" + Guid.NewGuid());
        (await owner.PutAsJsonAsync("/api/account/profile", new { displayName = name, bio = "Another private biography" })).EnsureSuccessStatusCode();
        Check(await CheckPublic(handlePath, handlePath) == image, "Changing an unshared bio exposed that edit through the preview URL.");
        var row = db.Members.Where(m => m.Id == member.Id);
        await row.ExecuteUpdateAsync(set => set.SetProperty(m => m.DisplayName, "legacy@example.test"));
        var redacted = await visitor.GetStringAsync(handlePath);
        Check(!redacted.Contains("legacy@example.test") && SocialTags(redacted)["og:title"].Contains("Library member"),
            "A share card exposed an email address used as a display name.");
        var updatedImage = new Uri(SocialTags(redacted)["og:image"], UriKind.Absolute);
        Check(updatedImage.GetLeftPart(UriPartial.Path) == image.GetLeftPart(UriPartial.Path) &&
            updatedImage.Query.Length > 0 && updatedImage.Query != image.Query,
            "Changing the public display name did not version the share image.");
        Check((await visitor.GetAsync(image.PathAndQuery)).StatusCode == HttpStatusCode.NotFound,
            "The previous image version remained available after the shelf name changed.");
        image = updatedImage;
        Check((await visitor.GetAsync(image.PathAndQuery)).StatusCode == HttpStatusCode.OK, "The new image version was unavailable.");
        await row.ExecuteUpdateAsync(set => set.SetProperty(m => m.DisplayName, "different@example.test"));
        var samePublicName = SocialTags(await visitor.GetStringAsync(handlePath));
        Check(samePublicName["og:image"] == image.AbsoluteUri, "The image URL exposed a change between two redacted email addresses.");
        await row.ExecuteUpdateAsync(set => set.SetProperty(m => m.Suspended, true));
        try
        {
            await CheckUnpersonalized(handlePath);
            Check((await visitor.GetAsync(image.PathAndQuery)).StatusCode == HttpStatusCode.NotFound, "Suspension left the share preview available.");
        }
        finally { await row.ExecuteUpdateAsync(set => set.SetProperty(m => m.Suspended, false)); }
        (await owner.PutAsJsonAsync("/api/sharing/public", new { enabled = false })).EnsureSuccessStatusCode();
        await CheckUnpersonalized(handlePath);
        await CheckUnpersonalized(tokenPath);
        Check((await visitor.GetAsync(image.PathAndQuery)).StatusCode == HttpStatusCode.NotFound, "A revoked preview URL still served the collection image.");
        (await owner.PutAsJsonAsync("/api/sharing/public", new { enabled = true })).EnsureSuccessStatusCode();
        Check((await visitor.GetAsync(image.PathAndQuery)).StatusCode == HttpStatusCode.NotFound, "A re-published collection revived a revoked preview.");
    }

    private static Dictionary<string, string> SocialTags(string html)
    {
        var tags = new Dictionary<string, string>();
        foreach (Match tag in Regex.Matches(html, @"<meta\b[^>]*>", RegexOptions.IgnoreCase))
        {
            var attributes = Regex.Matches(tag.Value, """([\w:-]+)\s*=\s*["'](.*?)["'](?=\s|/?>)""")
                .ToDictionary(m => m.Groups[1].Value, m => WebUtility.HtmlDecode(m.Groups[2].Value), StringComparer.OrdinalIgnoreCase);
            var key = attributes.GetValueOrDefault("property") ?? attributes.GetValueOrDefault("name");
            if (key is not null && (key.StartsWith("og:") || key.StartsWith("twitter:"))) tags.Add(key, attributes["content"]);
        }
        return tags;
    }

    private static void Check(bool correct, string message)
    {
        if (!correct) throw new InvalidOperationException(message);
    }
}
