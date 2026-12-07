namespace StarfleetLibrary.Core;

public static class OpenLibraryMetadata
{
    private static readonly SemaphoreSlim Starts = new(1, 1);
    private static DateTimeOffset nextStart;

    /// <summary>Space metadata request starts one second apart while allowing responses to overlap.</summary>
    public static async Task<HttpResponseMessage> SendAsync(HttpClient client, HttpRequestMessage request, CancellationToken ct)
    {
        await Starts.WaitAsync(ct);
        Task<HttpResponseMessage> response;
        try
        {
            var wait = nextStart - DateTimeOffset.UtcNow;
            if (wait > TimeSpan.Zero) await Task.Delay(wait, ct);
            nextStart = DateTimeOffset.UtcNow.AddSeconds(1);
            response = client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        }
        finally { Starts.Release(); }
        return await response;
    }
}
