using System.Net;

namespace StarfleetLibrary.Server.Tests;

internal static class CoverChecks
{
    internal static Task<HttpResponseMessage> Image(HttpClient client, string id, bool legacy = false) =>
        ImageAt(client, "/api/covers/" + id, legacy);

    internal static async Task<HttpResponseMessage> ImageAt(HttpClient client, string path, bool legacy = false)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Accept.ParseAdd("image/webp, image/jpeg, image/*");
        if (legacy)
            request.Headers.Referrer = new Uri(client.BaseAddress!, "/");
        else
        {
            request.Headers.Add("Sec-Fetch-Site", "same-origin");
            request.Headers.Add("Sec-Fetch-Mode", "no-cors");
            request.Headers.Add("Sec-Fetch-Dest", "image");
        }
        return await client.SendAsync(request);
    }

    internal static async Task CheckDirectAccess(HttpClient client, string id)
    {
        var url = "/api/covers/" + id;
        using var raw = await client.GetAsync(url);
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Add("Sec-Fetch-Dest", "document");
        request.Headers.Add("Sec-Fetch-Site", "none");
        request.Headers.Add("Sec-Fetch-Mode", "navigate");
        using var navigation = await client.SendAsync(request);
        using var crossSiteRequest = new HttpRequestMessage(HttpMethod.Get, url);
        crossSiteRequest.Headers.Add("Sec-Fetch-Site", "cross-site");
        crossSiteRequest.Headers.Add("Sec-Fetch-Dest", "image");
        crossSiteRequest.Headers.Add("Sec-Fetch-Mode", "no-cors");
        crossSiteRequest.Headers.Accept.ParseAdd("image/*");
        using var crossSiteImage = await client.SendAsync(crossSiteRequest);
        foreach (var response in new[] { raw, navigation, crossSiteImage })
        {
            if (response.StatusCode != HttpStatusCode.Forbidden || response.Content.Headers.ContentType?.MediaType == "image/jpeg")
                throw new InvalidOperationException("The cover URL returned artwork or did not reject direct access.");
            CheckImageHeaders(response);
        }
    }

    internal static void CheckImageHeaders(HttpResponseMessage response)
    {
        if (response.Headers.CacheControl is not { Private: true, NoStore: true }
            || !response.Headers.TryGetValues("Cross-Origin-Resource-Policy", out var policy) || policy.Single() != "same-origin")
            throw new InvalidOperationException("Cover responses must restrict cross-origin use and prevent stored responses.");
    }
}
