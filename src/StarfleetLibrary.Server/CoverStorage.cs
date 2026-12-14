using System.Security.Cryptography;
using Azure;
using Azure.Identity;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Net.Http.Headers;
using StarfleetLibrary.Core;
using StarfleetLibrary.Server.Data;

namespace StarfleetLibrary.Server;

internal sealed class FirstPartyImage;

public sealed class CoverStorage
{
    public const int MaximumBytes = 5 * 1024 * 1024;
    internal const int MaximumEdge = 1600;
    internal const int PublisherMaximumEdge = 2560;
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

    private sealed record CoverChoice(string Id, int Width, int Height, int Bytes, string Source);

    public static async Task<bool> CanUseAsync(LibraryDatabase db, string id, Guid member, CancellationToken ct) =>
        await db.CoverUploads.AnyAsync(x => x.AssetId == id && x.MemberId == member, ct) ||
        await db.Definitions.AnyAsync(x => x.CoverAssetId == id && x.Version > 0 && !x.Withdrawn, ct) ||
        await db.Proposals.AnyAsync(x => x.CoverAssetId == id && x.State == ReviewState.Pending, ct);

    public async Task<CoverAsset> SaveAsync(Stream input, Guid member, LibraryDatabase db, CancellationToken ct, string? editOf = null)
    {
        var maximumEdge = MaximumEdge;
        if (editOf is not null)
        {
            // Preserve publisher resolution for edits without changing ordinary upload normalization.
            if (editOf.Length != 64 || !editOf.All(char.IsAsciiHexDigit) || !await CanUseAsync(db, editOf, member, ct))
                throw new CatalogException("The original cover is unavailable. Reopen the edition and try again.", 404);
            var original = await db.CoverAssets.FindAsync([editOf], ct)
                ?? throw new CatalogException("The original cover is unavailable. Reopen the edition and try again.", 404);
            maximumEdge = Math.Min(PublisherMaximumEdge, Math.Max(original.Width, original.Height));
        }
        var image = await UploadedImage.ReadAsync(input, maximumEdge, square: false, ct);
        return await SaveAsync(image, member, db, ct);
    }

    private async Task<CoverAsset> SaveAsync(UploadedImage image, Guid member, LibraryDatabase db, CancellationToken ct)
    {
        var (content, width, height) = image;
        var hash = Convert.ToHexString(SHA256.HashData(content)).ToLowerInvariant();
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
        if (context.GetEndpoint()?.Metadata.GetMetadata<FirstPartyImage>() is not null)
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

    public sealed record CoverQuery(string? Isbn, string? Title, string? Authors, string? Page);

    private static async Task<IResult> Choices(CoverQuery query, bool searchByTitle, HttpContext context, IHttpClientFactory clients,
        CoverStorage storage, LibraryDatabase db, CancellationToken ct)
    {
        var isbn = IsbnUtility.Canonical(query.Isbn);
        if (isbn == null && (!searchByTitle || !string.IsNullOrWhiteSpace(query.Isbn)))
            throw new CatalogException("Enter a valid ISBN.", field: "isbn");
        if (query.Title?.Length > 500) throw new CatalogException("Use a title of 500 characters or fewer.", field: "title");
        if (query.Authors?.Length > 1000) throw new CatalogException("Use author names of 1,000 characters or fewer.", field: "authors");
        if (searchByTitle && query.Page?.Length > 2000) throw new CatalogException("Use a publisher URL of 2,000 characters or fewer.", field: "officialSourceUrl");
        var title = query.Title?.Trim();
        if (isbn == null && (string.IsNullOrEmpty(title) || CatalogSearch.SearchKey(title).Length == 0))
            throw new CatalogException("Enter a title or a valid ISBN to find covers.", field: "title");
        var authors = string.IsNullOrWhiteSpace(query.Authors) ? null : query.Authors.Trim();
        using var client = clients.CreateClient("coverLookup");
        var result = await IsbnCoverLookup.FindChoicesAsync(client, isbn, title, query.Page, ct, searchByTitle, authors);
        var covers = new List<object>();
        foreach (var choice in result.Covers)
        {
            var asset = await storage.SaveAsync(choice.Image, AccountAuthentication.UserId(context.User), db, ct);
            covers.Add(searchByTitle ? new { asset.Id, asset.Width, asset.Height, asset.Bytes, choice.Source, choice.MatchType, choice.Title, choice.Authors, choice.Year }
                : new CoverChoice(asset.Id, asset.Width, asset.Height, asset.Bytes, choice.Source));
        }
        return Results.Ok(new { covers, result.Incomplete });
    }

    public static void Map(WebApplication app)
    {
        app.MapPost("/api/covers", async (string? editOf, HttpContext context, CoverStorage storage, LibraryDatabase db) =>
            Results.Ok(await storage.SaveAsync(context.Request.Body, AccountAuthentication.UserId(context.User), db, context.RequestAborted, editOf)))
            .RequireAuthorization().RequireRateLimiting("write");
        app.MapPost("/api/covers/isbn/{isbn}", async (string isbn, string? source, string? title, string? page,
            HttpContext context, IHttpClientFactory clients, CoverStorage storage, LibraryDatabase db) =>
        {
            var canonical = IsbnUtility.Canonical(isbn) ?? throw new CatalogException("Enter a valid ISBN first.", field: "isbn");
            if (source is not (null or "publisher")) throw new CatalogException("Choose an available cover source.");
            if (title?.Length > 500) throw new CatalogException("Use a title of 500 characters or fewer.", field: "title");
            using var client = clients.CreateClient("coverLookup");
            var (image, provider) = await IsbnCoverLookup.FindAsync(client, canonical, source == "publisher", title, page, context.RequestAborted);
            var asset = await storage.SaveAsync(image, AccountAuthentication.UserId(context.User), db, context.RequestAborted);
            return Results.Ok(new { asset.Id, asset.Width, asset.Height, asset.Bytes, source = provider });
        }).RequireAuthorization().RequireRateLimiting("write");
        app.MapPost("/api/covers/isbn/{isbn}/choices", (string isbn, string? title, string? page, HttpContext context, IHttpClientFactory clients,
            CoverStorage storage, LibraryDatabase db, CancellationToken ct) =>
            Choices(new(isbn, title, null, page), false, context, clients, storage, db, ct)).RequireAuthorization().RequireRateLimiting("write");
        app.MapPost("/api/covers/choices", (CoverQuery query, HttpContext context, IHttpClientFactory clients, CoverStorage storage,
            LibraryDatabase db, CancellationToken ct) => Choices(query, true, context, clients, storage, db, ct))
            .RequireAuthorization().RequireRateLimiting("write");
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
        }).WithName(ImageEndpoint).WithMetadata(new FirstPartyImage());
    }
}
