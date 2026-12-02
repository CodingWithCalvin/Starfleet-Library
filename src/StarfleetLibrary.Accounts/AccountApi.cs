using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization.Metadata;
using StarfleetLibrary.Core;

namespace StarfleetLibrary.Accounts;

public sealed class AccountRequestException(string message, HttpStatusCode status) : Exception(message)
{
    public HttpStatusCode Status { get; } = status;
}

public sealed class AccountApi(HttpClient http)
{
    public static Uri DefaultOrigin { get; } = new("https://starfleetlibrary.app/");
    public static HttpClient Open(AccountSession session)
    {
        var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { BaseAddress = session.Origin(), Timeout = TimeSpan.FromSeconds(30) };
        client.DefaultRequestHeaders.Authorization = new("Bearer", session.Token); return client;
    }
    public Task<AccountProfile> ProfileAsync(CancellationToken ct = default) => Get("api/account", AccountJson.Default.AccountProfile, ct);
    public Task<SharingProfile> SharingAsync(CancellationToken ct = default) => Get("api/sharing", AccountJson.Default.SharingProfile, ct);
    public Task<SharedCollection> FriendCollectionAsync(Guid relationshipId, CancellationToken ct = default) =>
        Get($"api/sharing/relationships/{relationshipId}/collection", AccountJson.Default.SharedCollection, ct);
    public async Task RequestFriendAsync(string friendCode, CancellationToken ct = default)
    {
        using var response = await http.PostAsJsonAsync("api/sharing/requests", new FriendRequest(friendCode), AccountJson.Default.FriendRequest, ct);
        await Check(response, ct);
    }
    public async Task AcceptFriendAsync(Guid relationshipId, CancellationToken ct = default)
    {
        using var response = await http.PostAsync($"api/sharing/relationships/{relationshipId}/accept", null, ct);
        await Check(response, ct);
    }
    public async Task RemoveRelationshipAsync(Guid relationshipId, CancellationToken ct = default)
    {
        using var response = await http.DeleteAsync($"api/sharing/relationships/{relationshipId}", ct);
        await Check(response, ct);
    }
    public async Task SetPublicSharingAsync(bool enabled, CancellationToken ct = default)
    {
        using var response = await http.PutAsJsonAsync("api/sharing/public", new PublicSharingRequest(enabled), AccountJson.Default.PublicSharingRequest, ct);
        await Check(response, ct);
    }
    public async Task SetPublicHandleAsync(string? handle, CancellationToken ct = default)
    {
        using var response = await http.PutAsJsonAsync("api/sharing/handle", new PublicHandleRequest(handle), AccountJson.Default.PublicHandleRequest, ct);
        await Check(response, ct);
    }
    public Task<CollectionSnapshot> CollectionAsync(CancellationToken ct = default) => Get("api/collection", AccountJson.Default.CollectionSnapshot, ct);
    public Task<CatalogEdition> EditionAsync(Guid id, CancellationToken ct = default) => Get("api/catalog/" + id, AccountJson.Default.CatalogEdition, ct);
    public Task<CollectionCopy> SaveAsync(CollectionCopy copy, CancellationToken ct = default) => Post("api/collection", copy, AccountJson.Default.CollectionCopy, AccountJson.Default.CollectionCopy, ct);
    public Task<CatalogProposal[]> ProposalsAsync(bool mine, CancellationToken ct = default) => Get("api/proposals?mine=" + mine.ToString().ToLowerInvariant(), AccountJson.Default.CatalogProposalArray, ct);
    public Task<ProposalReceipt> SubmitAsync(ProposalRequest proposal, CancellationToken ct = default) => Post("api/proposals", proposal, AccountJson.Default.ProposalRequest, AccountJson.Default.ProposalReceipt, ct);
    public async Task<CatalogEdition[]> SearchAsync(string search, CancellationToken ct = default)
    {
        var results = new List<CatalogEdition>(); var total = 1;
        while (results.Count < total)
        {
            var page = await Get($"api/catalog?q={Uri.EscapeDataString(search)}&skip={results.Count}", AccountJson.Default.CatalogPage, ct);
            total = page.Total; if (page.Editions.Length == 0) break; results.AddRange(page.Editions);
        }
        return results.ToArray();
    }
    public async Task SignOutAsync(CancellationToken ct = default)
    {
        using var response = await http.PostAsync("api/account/signout", null, ct); await Check(response, ct);
    }
    public async Task<byte[]> CoverAsync(string hash, CancellationToken ct = default)
    {
        if (hash.Length != 64 || hash.Any(c => !char.IsAsciiHexDigit(c))) throw new InvalidDataException("Invalid cover identifier.");
        using var response = await http.GetAsync("api/covers/" + hash, ct); await Check(response, ct);
        var bytes = await response.Content.ReadAsByteArrayAsync(ct);
        if (!Convert.ToHexString(SHA256.HashData(bytes)).Equals(hash, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("The cover download is incomplete. Retry synchronization.");
        return bytes;
    }
    public static async Task<AccountSession> SignInAsync(Uri origin, string platform, Func<Uri, string, Task> openBrowser, CancellationToken ct)
    {
        if (origin.Scheme != "https" || origin.AbsolutePath != "/" || origin.UserInfo.Length != 0 || origin.Query.Length != 0 || origin.Fragment.Length != 0)
            throw new InvalidDataException("Use the library service's HTTPS origin.");
        using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { BaseAddress = origin, Timeout = TimeSpan.FromSeconds(30) };
        var verifier = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var challenge = Convert.ToBase64String(SHA256.HashData(Encoding.ASCII.GetBytes(verifier))).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var api = new AccountApi(http);
        var start = await api.Post("api/native/start", new NativeStartRequest(platform.ToLowerInvariant(), challenge), AccountJson.Default.NativeStartRequest, AccountJson.Default.NativeStartResponse, ct);
        var verification = new Uri(origin, start.VerificationPath);
        if (verification.GetLeftPart(UriPartial.Authority) != origin.GetLeftPart(UriPartial.Authority) || verification.AbsolutePath != "/")
            throw new InvalidDataException("The service returned an invalid sign-in address.");
        await openBrowser(verification, start.Id.ToString("N")[..8].ToUpperInvariant());
        var until = DateTimeOffset.UtcNow.AddSeconds(Math.Clamp(start.ExpiresIn, 1, 300));
        while (DateTimeOffset.UtcNow < until)
        {
            await Task.Delay(TimeSpan.FromSeconds(2), ct);
            using var response = await http.PostAsJsonAsync("api/native/exchange", new NativeExchangeRequest(start.Id, verifier), AccountJson.Default.NativeExchangeRequest, ct);
            if (response.StatusCode == HttpStatusCode.Accepted) continue;
            await Check(response, ct);
            var result = await response.Content.ReadFromJsonAsync(AccountJson.Default.NativeExchangeResponse, ct) ?? throw new InvalidDataException("Empty sign-in response.");
            var session = new AccountSession(origin.AbsoluteUri, result.Token, result.ExpiresAt, result.Member); _ = session.Origin(); return session;
        }
        throw new TimeoutException("Sign-in expired. Start again in the app.");
    }
    private async Task<T> Get<T>(string path, JsonTypeInfo<T> type, CancellationToken ct)
    {
        using var response = await http.GetAsync(path, ct); await Check(response, ct);
        return await response.Content.ReadFromJsonAsync(type, ct) ?? throw new InvalidDataException("The service returned an empty response.");
    }
    private async Task<TResponse> Post<TRequest, TResponse>(string path, TRequest value, JsonTypeInfo<TRequest> requestType, JsonTypeInfo<TResponse> responseType, CancellationToken ct)
    {
        using var response = await http.PostAsJsonAsync(path, value, requestType, ct); await Check(response, ct);
        return await response.Content.ReadFromJsonAsync(responseType, ct) ?? throw new InvalidDataException("The service returned an empty response.");
    }
    private static async Task Check(HttpResponseMessage response, CancellationToken ct)
    {
        if (response.IsSuccessStatusCode) return;
        ApiProblem? error = null;
        try { error = await response.Content.ReadFromJsonAsync(AccountJson.Default.ApiProblem, ct); }
        catch (System.Text.Json.JsonException) { }
        throw new AccountRequestException(error?.Error ?? (response.StatusCode == HttpStatusCode.Unauthorized ? "Your session expired. Sign in again to sync your saved changes." : "The library service is unavailable. Your changes remain saved on this device."), response.StatusCode);
    }
}
