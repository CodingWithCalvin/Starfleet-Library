using System.Security.Cryptography;
using Azure;
using Azure.Identity;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Net.Http.Headers;
using SkiaSharp;
using StarfleetLibrary.Core;
using StarfleetLibrary.Server.Data;

namespace StarfleetLibrary.Server;

public sealed class CoverStorage
{
    public const int MaximumBytes = 5 * 1024 * 1024;
    private const string ImageEndpoint = "ReadCoverImage";
    private readonly BlobContainerClient? container;
    private readonly string? localDirectory;
    public CoverStorage(IConfiguration config, IWebHostEnvironment environment)
    {
        if (config["Covers:ServiceUri"] is { Length: > 0 } uri)
            container = new BlobServiceClient(new Uri(uri), new ManagedIdentityCredential(ManagedIdentityId.SystemAssigned)).GetBlobContainerClient("covers");
        else if (environment.IsDevelopment() || environment.IsEnvironment("Testing"))
        {
            localDirectory = config["Covers:LocalDirectory"] ?? Path.Combine(environment.ContentRootPath, "work", "covers");
            Directory.CreateDirectory(localDirectory);
        }
        else throw new InvalidOperationException("Configure Azure cover storage before starting the service.");
    }

    public static async Task<bool> CanUseAsync(LibraryDatabase db, string id, Guid member, CancellationToken ct) =>
        await db.CoverUploads.AnyAsync(x => x.AssetId == id && x.MemberId == member, ct) ||
        await db.Definitions.AnyAsync(x => x.CoverAssetId == id && x.Version > 0 && !x.Withdrawn, ct) ||
        await db.Proposals.AnyAsync(x => x.CoverAssetId == id && x.State == ReviewState.Pending, ct);

    public async Task<CoverAsset> SaveAsync(Stream input, Guid member, LibraryDatabase db, CancellationToken ct)
    {
        using var bytes = new MemoryStream();
        var buffer = new byte[65536];
        int length;
        while ((length = await input.ReadAsync(buffer, ct)) > 0)
        {
            if (bytes.Length + length > MaximumBytes) throw new CatalogException("Choose an image smaller than 5 MB.", 413);
            bytes.Write(buffer, 0, length);
        }
        using var encoded = SKData.CreateCopy(bytes.ToArray());
        using var codec = SKCodec.Create(encoded);
        if (codec is null || codec.EncodedFormat is not (SKEncodedImageFormat.Jpeg or SKEncodedImageFormat.Png or SKEncodedImageFormat.Webp))
            throw new CatalogException("Upload a JPEG, PNG or WebP cover image.");
        if (codec.Info.Width < 20 || codec.Info.Height < 20 || (long)codec.Info.Width * codec.Info.Height > 16000000)
            throw new CatalogException("Choose an image between 20 pixels and 16 megapixels.");
        using var decoded = new SKBitmap(new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Rgba8888, SKAlphaType.Premul));
        if (codec.GetPixels(decoded.Info, decoded.GetPixels()) != SKCodecResult.Success)
            throw new CatalogException("The image could not be decoded completely.");
        var scale = Math.Min(1d, 1600d / Math.Max(decoded.Width, decoded.Height));
        var width = Math.Max(1, (int)(decoded.Width * scale)); var height = Math.Max(1, (int)(decoded.Height * scale));
        using var normalized = new SKBitmap(width, height);
        using (var canvas = new SKCanvas(normalized))
        {
            canvas.Clear(SKColors.White);
            canvas.DrawBitmap(decoded, new SKRect(0, 0, width, height));
        }
        // Re-encoding strips EXIF/location data and rejects active SVG/HTML payloads.
        using var jpeg = normalized.Encode(SKEncodedImageFormat.Jpeg, 90);
        var content = jpeg.ToArray(); var hash = Convert.ToHexString(SHA256.HashData(content)).ToLowerInvariant();
        var asset = await db.CoverAssets.FindAsync([hash], ct);
        if (asset is null)
        {
            if (container is not null)
            {
                try { await container.GetBlobClient(hash + ".jpg").UploadAsync(new BinaryData(content), new BlobUploadOptions
                    { HttpHeaders = new() { ContentType = "image/jpeg" }, Conditions = new() { IfNoneMatch = ETag.All } }, ct); }
                catch (RequestFailedException error) when (error.Status is 409 or 412) { /* Identical immutable content already uploaded. */ }
            }
            else await File.WriteAllBytesAsync(Path.Combine(localDirectory!, hash + ".jpg"), content, ct);
            asset = new() { Id = hash, Width = width, Height = height, Bytes = content.Length }; db.CoverAssets.Add(asset);
        }
        if (!await db.CoverUploads.AnyAsync(x => x.MemberId == member && x.AssetId == hash, ct)) db.CoverUploads.Add(new() { MemberId = member, AssetId = hash });
        await db.SaveChangesAsync(ct); return asset;
    }

    public async Task<Stream> ReadAsync(string id, CancellationToken ct) => container is not null
        ? (await container.GetBlobClient(id + ".jpg").DownloadStreamingAsync(cancellationToken: ct)).Value.Content
        : File.OpenRead(Path.Combine(localDirectory!, id + ".jpg"));

    public static async Task ProtectImageRequests(HttpContext context, RequestDelegate next)
    {
        if (context.GetEndpoint()?.Metadata.GetMetadata<IEndpointNameMetadata>()?.EndpointName == ImageEndpoint)
        {
            context.Response.Headers["Cross-Origin-Resource-Policy"] = "same-origin";
            context.Response.Headers["X-Robots-Tag"] = "noindex";
            context.Response.Headers.CacheControl = "private, no-store";
            if (!IsFirstPartyImage(context.Request))
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            }
        }
        await next(context);
    }

    private static bool IsFirstPartyImage(HttpRequest request)
    {
        var headers = request.Headers;
        var site = headers["Sec-Fetch-Site"].ToString().ToLowerInvariant();
        var destination = headers["Sec-Fetch-Dest"].ToString().ToLowerInvariant();
        var mode = headers["Sec-Fetch-Mode"].ToString().ToLowerInvariant();
        if (headers.ContainsKey("Sec-Fetch-User") ||
            headers.ContainsKey("Sec-Fetch-Site") && site != "same-origin" ||
            headers.ContainsKey("Sec-Fetch-Dest") && destination != "image" ||
            headers.ContainsKey("Sec-Fetch-Mode") && mode is not ("no-cors" or "cors" or "same-origin"))
            return false;

        var hasReferrer = headers.ContainsKey(HeaderNames.Referer);
        if (hasReferrer && !MatchesOrigin(request, HeaderNames.Referer) ||
            headers.ContainsKey(HeaderNames.Origin) && !MatchesOrigin(request, HeaderNames.Origin))
            return false;

        var hasImageContext = site == "same-origin" && destination == "image";
        if (!hasImageContext && !hasReferrer) return false;
        if (!headers.ContainsKey(HeaderNames.Accept)) return hasImageContext;
        if (!MediaTypeHeaderValue.TryParseStrictList(headers.Accept, out var types)) return false;
        var accepted = types.Where(type => type.Quality != 0);
        if (accepted.Any(type => type.MediaType.Equals("text/html", StringComparison.OrdinalIgnoreCase) ||
            type.MediaType.Equals("application/xhtml+xml", StringComparison.OrdinalIgnoreCase))) return false;
        // Browsers without Fetch Metadata need both a first-party referrer and an explicit image Accept.
        return accepted.Any(type => type.Type.Equals("image", StringComparison.OrdinalIgnoreCase) ||
            hasImageContext && type.MediaType.Equals("*/*", StringComparison.OrdinalIgnoreCase));
    }

    private static bool MatchesOrigin(HttpRequest request, string header)
    {
        var values = request.Headers[header];
        if (values.Count != 1 || values[0] is not { } value || value.Contains(',') ||
            !Uri.TryCreate(value, UriKind.Absolute, out var source) || !source.IsWellFormedOriginalString() ||
            source.UserInfo.Length != 0 || source.Fragment.Length != 0 ||
            header == HeaderNames.Origin && (source.AbsolutePath != "/" || source.Query.Length != 0))
            return false;
        return Uri.TryCreate($"{request.Scheme}://{request.Host.ToUriComponent()}", UriKind.Absolute, out var target) &&
            Uri.Compare(source, target, UriComponents.SchemeAndServer, UriFormat.UriEscaped, StringComparison.OrdinalIgnoreCase) == 0;
    }

    public static void Map(WebApplication app)
    {
        app.MapPost("/api/covers", async (HttpContext context, CoverStorage storage, LibraryDatabase db) =>
            Results.Ok(await storage.SaveAsync(context.Request.Body, AccountAuthentication.UserId(context.User), db, context.RequestAborted)))
            .RequireAuthorization().RequireRateLimiting("write");
        app.MapPost("/api/covers/isbn/{isbn}", async (string isbn, HttpContext context, IHttpClientFactory clients, CoverStorage storage, LibraryDatabase db) =>
        {
            var canonical = IsbnUtility.Canonical(isbn) ?? throw new CatalogException("Enter a valid ISBN first.");
            using var client = clients.CreateClient("coverLookup");
            using var response = await client.GetAsync($"https://covers.openlibrary.org/b/isbn/{canonical}-L.jpg?default=false", HttpCompletionOption.ResponseHeadersRead, context.RequestAborted);
            if (!response.IsSuccessStatusCode) throw new CatalogException("No cover was found for this ISBN. Upload an image instead.", 404);
            await using var stream = await response.Content.ReadAsStreamAsync(context.RequestAborted);
            return Results.Ok(await storage.SaveAsync(stream, AccountAuthentication.UserId(context.User), db, context.RequestAborted));
        }).RequireAuthorization().RequireRateLimiting("write");
        app.MapMethods("/api/covers/{id}", [HttpMethods.Get, HttpMethods.Head], async (string id, HttpContext context, LibraryDatabase db, CoverStorage storage) =>
        {
            if (id.Length != 64 || id.Any(c => !char.IsAsciiHexDigit(c))) return Results.NotFound();
            var ct = context.RequestAborted;
            var published = await db.Definitions.AnyAsync(x => x.CoverAssetId == id && x.Version > 0 && !x.Withdrawn, ct);
            if (!published && (context.User.Identity?.IsAuthenticated != true ||
                !await CanUseAsync(db, id, AccountAuthentication.UserId(context.User), ct))) return Results.NotFound();
            var bytes = await db.CoverAssets.Where(x => x.Id == id).Select(x => (int?)x.Bytes).SingleOrDefaultAsync(ct);
            if (bytes is null) return Results.NotFound();
            if (HttpMethods.IsHead(context.Request.Method))
            {
                context.Response.ContentType = "image/jpeg";
                context.Response.ContentLength = bytes;
                return Results.Empty;
            }
            return Results.Stream(await storage.ReadAsync(id, ct), "image/jpeg");
        }).WithName(ImageEndpoint);
    }
}
