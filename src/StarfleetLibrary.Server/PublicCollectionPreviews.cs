using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using StarfleetLibrary.Server.Data;

namespace StarfleetLibrary.Server;

internal sealed class PublicCollectionPreviews(IWebHostEnvironment environment, IConfiguration configuration) : IDisposable
{
    private const string Html = "text/html; charset=utf-8";
    private readonly MemoryCache cards = new(new MemoryCacheOptions { SizeLimit = 8 * 1024 * 1024 });
    private readonly SemaphoreSlim rendering = new(2);
    private sealed record Shelf(Guid OwnerId, string Name, string Token, string? Handle);
    private sealed record CardInputs(string Name, int EditionCount, string[] Covers, string Version);

    internal static void Map(WebApplication app)
    {
        string[] methods = [HttpMethods.Get, HttpMethods.Head];
        app.MapMethods("/", methods, (HttpContext ctx, PublicCollectionPreviews previews, LibraryDatabase db) =>
        {
            var query = ctx.Request.Query;
            if (query["public"].Count == 1 && !query.ContainsKey("friend") && !query.ContainsKey("auth") &&
                (!query.ContainsKey("view") || query["view"].ToString() == "shared"))
                return previews.Page(ctx, db, null, query["public"].ToString());
            return Task.FromResult(previews.Shell());
        });
        app.MapMethods("/u/{handle}", methods, (string handle, HttpContext ctx, PublicCollectionPreviews previews, LibraryDatabase db) =>
            SharingEndpoints.NormalizeHandle(handle) is null ? Task.FromResult<IResult>(Results.NotFound()) : previews.Page(ctx, db, handle, null));
        app.MapMethods("/api/public/collections/{token}/preview.jpg", methods,
            (string token, HttpContext ctx, PublicCollectionPreviews previews, LibraryDatabase db, CoverStorage storage) =>
                previews.Image(ctx, db, storage, token));
    }

    private IResult Shell()
    {
        var file = environment.WebRootFileProvider.GetFileInfo("index.html");
        return Results.Stream(file.CreateReadStream(), Html, lastModified: file.LastModified);
    }

    private static IQueryable<Shelf> PublicShelf(LibraryDatabase db, string? handle, string? token) =>
        from m in SharingEndpoints.PublicOwners(db, handle, token)
        join p in db.SharingProfiles on m.Id equals p.MemberId
        select new Shelf(m.Id, m.DisplayName, p.PublicToken!, p.PublicHandle);

    private static async Task<CardInputs> ReadCardInputs(LibraryDatabase db, Shelf shelf, CancellationToken ct)
    {
        var editions = SharingEndpoints.ShareableEditions(db, shelf.OwnerId);
        var count = await editions.CountAsync(ct);
        var covers = await editions.Where(x => x.Edition.CoverAssetId != null)
            .GroupBy(x => x.Edition.CoverAssetId!).OrderBy(g => g.Min(x => x.Edition.Title)).ThenBy(g => g.Key)
            .Select(g => g.Key).Take(3).ToArrayAsync(ct);
        var name = SharingEndpoints.DisplayName(shelf.Name);
        var inputs = JsonSerializer.SerializeToUtf8Bytes(new { design = 1, shelf.Token, name, count, covers });
        var version = Convert.ToHexStringLower(SHA256.HashData(inputs).AsSpan(0, 12));
        return new CardInputs(name, count, covers, version);
    }

    private string? Origin(HttpRequest request)
    {
        if (configuration["Site:Origin"] is { Length: > 0 } origin) return origin.TrimEnd('/');
        if ((environment.IsDevelopment() || environment.IsEnvironment("Testing")) &&
            request.Host.Host is "localhost" or "127.0.0.1" or "[::1]")
            return $"{request.Scheme}://{request.Host}";
        return null;
    }

    private async Task<IResult> Page(HttpContext ctx, LibraryDatabase db, string? handle, string? token)
    {
        ctx.Response.Headers.CacheControl = "private, no-store";
        var origin = Origin(ctx.Request);
        if (origin is null) return Shell();
        var ct = ctx.RequestAborted;
        var shelf = await PublicShelf(db, handle, token).SingleOrDefaultAsync(ct);
        if (shelf is null) return Shell();
        var card = await ReadCardInputs(db, shelf, ct);
        var title = WebUtility.HtmlEncode($"{card.Name}’s Star Trek collection");
        var description = card.EditionCount == 1 ? "Browse 1 edition on Starfleet Library." : $"Browse {card.EditionCount:N0} editions on Starfleet Library.";
        var url = WebUtility.HtmlEncode(origin + (shelf.Handle is null ? "/?view=shared&public=" + shelf.Token : "/u/" + shelf.Handle));
        var imageUrl = WebUtility.HtmlEncode($"{origin}/api/public/collections/{shelf.Token}/preview.jpg?v={card.Version}");
        var alt = WebUtility.HtmlEncode($"Collection preview for {card.Name} on Starfleet Library");
        var tags = $"""
            <link rel="canonical" href="{url}">
            <meta property="og:type" content="website">
            <meta property="og:site_name" content="Starfleet Library">
            <meta property="og:title" content="{title}">
            <meta property="og:description" content="{description}">
            <meta property="og:url" content="{url}">
            <meta property="og:image" content="{imageUrl}">
            <meta property="og:image:type" content="image/jpeg">
            <meta property="og:image:width" content="{CollectionPreviewCard.Width}">
            <meta property="og:image:height" content="{CollectionPreviewCard.Height}">
            <meta property="og:image:alt" content="{alt}">
            <meta name="twitter:card" content="summary_large_image">
            <meta name="twitter:title" content="{title}">
            <meta name="twitter:description" content="{description}">
            <meta name="twitter:image" content="{imageUrl}">
            <meta name="twitter:image:alt" content="{alt}">
            """;
        using var reader = new StreamReader(environment.WebRootFileProvider.GetFileInfo("index.html").CreateReadStream());
        var html = (await reader.ReadToEndAsync(ct)).Replace("</head>", tags + "\n</head>", StringComparison.Ordinal);
        if (!await SharingEndpoints.PublicOwners(db, null, shelf.Token).AnyAsync(m => m.Id == shelf.OwnerId &&
            db.SharingProfiles.Any(p => p.MemberId == m.Id && p.PublicHandle == shelf.Handle), ct))
            return Shell();
        if (HttpMethods.IsHead(ctx.Request.Method))
        {
            ctx.Response.ContentType = Html;
            ctx.Response.ContentLength = Encoding.UTF8.GetByteCount(html);
            return Results.Empty;
        }
        return Results.Content(html, Html, Encoding.UTF8);
    }

    private async Task<IResult> Image(HttpContext ctx, LibraryDatabase db, CoverStorage storage, string token)
    {
        ctx.Response.Headers.CacheControl = "private, no-store";
        var ct = ctx.RequestAborted;
        var shelf = await PublicShelf(db, null, token).SingleOrDefaultAsync(ct);
        if (shelf is null) return Results.NotFound();
        var card = await ReadCardInputs(db, shelf, ct);
        if (ctx.Request.Query.TryGetValue("v", out var requestedVersion) && requestedVersion.ToString() != card.Version)
            return Results.NotFound();
        if (!cards.TryGetValue(card.Version, out byte[]? jpeg) || jpeg is null)
        {
            await rendering.WaitAsync(ct);
            try
            {
                if (!cards.TryGetValue(card.Version, out jpeg) || jpeg is null)
                {
                    jpeg = await CollectionPreviewCard.RenderAsync(card.Name, card.EditionCount, card.Covers, storage, environment, ct);
                    cards.Set(card.Version, jpeg, new MemoryCacheEntryOptions().SetSize(jpeg.Length).SetAbsoluteExpiration(TimeSpan.FromMinutes(5)));
                }
            }
            finally { rendering.Release(); }
        }
        // Rendering may involve blob reads. Recheck the audience even when responding from our image cache.
        if (!await SharingEndpoints.PublicOwners(db, null, token).AnyAsync(m => m.Id == shelf.OwnerId, ct))
            return Results.NotFound();
        if (HttpMethods.IsHead(ctx.Request.Method))
        {
            ctx.Response.ContentType = "image/jpeg";
            ctx.Response.ContentLength = jpeg.Length;
            return Results.Empty;
        }
        return Results.Bytes(jpeg, "image/jpeg");
    }

    public void Dispose()
    {
        rendering.Dispose();
        cards.Dispose();
    }
}
