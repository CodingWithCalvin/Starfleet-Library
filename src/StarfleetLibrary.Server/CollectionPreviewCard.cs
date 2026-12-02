using System.Globalization;
using Azure;
using SkiaSharp;

namespace StarfleetLibrary.Server;

internal static class CollectionPreviewCard
{
    public const int Width = 1200;
    public const int Height = 630;
    private static readonly SKSamplingOptions Sampling = new(SKFilterMode.Linear, SKMipmapMode.Linear);

    public static async Task<byte[]> RenderAsync(string displayName, int editionCount, IReadOnlyList<string> coverIds,
        CoverStorage storage, IWebHostEnvironment environment, CancellationToken ct)
    {
        using var bitmap = new SKBitmap(Width, Height);
        using var canvas = new SKCanvas(bitmap);
        using var paint = new SKPaint { IsAntialias = true };
        using var background = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(Width, Height),
            [new SKColor(12, 23, 39), new SKColor(22, 49, 69)], null, SKShaderTileMode.Clamp);
        paint.Shader = background;
        canvas.DrawRect(SKRect.Create(Width, Height), paint);
        paint.Shader = null;
        paint.Color = new SKColor(45, 72, 87);
        paint.Style = SKPaintStyle.Stroke;
        paint.StrokeWidth = 2;
        foreach (var radius in new[] { 182, 242, 308 })
            canvas.DrawCircle(939, 310, radius, paint);
        paint.Style = SKPaintStyle.Fill;

        using var logoStream = environment.WebRootFileProvider.GetFileInfo("email/starfleet-library.png").CreateReadStream();
        using var logo = SKImage.FromEncodedData(logoStream);
        using var fontStream = environment.WebRootFileProvider
            .GetFileInfo("vendor/barlow-semi-condensed/BarlowSemiCondensed-SemiBold.ttf").CreateReadStream();
        using var face = SKTypeface.FromStream(fontStream);
        using var font = new SKFont(face, 32) { Edging = SKFontEdging.Antialias };
        canvas.DrawImage(logo, SKRect.Create(55, 47, 74, 74), Sampling);
        var gold = new SKColor(237, 197, 124);
        paint.Color = gold;
        canvas.DrawText("STARFLEET LIBRARY", 146, 95, font, paint);

        font.Size = 76;
        var owner = displayName + "’s";
        // Platforms also receive the complete Unicode name in og:title. Use a readable heading
        // on the artwork when the bundled typeface cannot represent the reader’s script.
        if (!font.ContainsGlyphs(owner)) owner = "Public";
        const float textWidth = 522;
        var measured = font.MeasureText(owner);
        if (measured > textWidth)
            font.Size = Math.Max(40f, font.Size * textWidth / measured);
        paint.Color = new SKColor(248, 247, 239);
        canvas.DrawText(FitName(owner, font, textWidth), 64, 280, font, paint);
        font.Size = 76;
        canvas.DrawText("collection", 64, 363, font, paint);
        paint.Color = gold;
        canvas.DrawRect(66, 414, 43, 3, paint);
        font.Size = 34;
        paint.Color = new SKColor(210, 223, 231);
        canvas.DrawText(editionCount == 1 ? "1 edition" : $"{editionCount:N0} editions", 64, 473, font, paint);
        font.Size = 25;
        canvas.DrawText("starfleetlibrary.app", 64, 565, font, paint);

        var covers = new List<SKImage>(3);
        try
        {
            foreach (var id in coverIds.Take(3))
            {
                try
                {
                    await using var stream = await storage.ReadAsync(id, ct);
                    using var buffer = new MemoryStream();
                    await stream.CopyToAsync(buffer, ct);
                    buffer.Position = 0;
                    if (SKImage.FromEncodedData(buffer) is { } cover) covers.Add(cover);
                }
                catch (Exception error) when (error is IOException or RequestFailedException)
                {
                    // A missing cover still has a shareable collection page.
                }
            }

            if (covers.Count == 0)
                canvas.DrawImage(logo, SKRect.Create(799, 170, 280, 280), Sampling);
            for (var i = 0; i < covers.Count; i++)
            {
                var offset = i - (covers.Count - 1) / 2f;
                var center = 910 + offset * 153;
                DrawCover(canvas, covers[i], center, 310 + Math.Abs(offset) * 14, offset * 7, covers.Count, paint);
            }
        }
        finally
        {
            foreach (var cover in covers) cover.Dispose();
        }

        using var jpeg = bitmap.Encode(SKEncodedImageFormat.Jpeg, 88);
        return jpeg.ToArray();
    }

    private static string FitName(string name, SKFont font, float maxWidth)
    {
        if (font.MeasureText(name) <= maxWidth) return name;
        var boundaries = StringInfo.ParseCombiningCharacters(name);
        for (var i = boundaries.Length - 1; i > 0; i--)
        {
            var shortened = name[..boundaries[i]].TrimEnd() + "…";
            if (font.MeasureText(shortened) <= maxWidth) return shortened;
        }
        return "…";
    }

    private static void DrawCover(SKCanvas canvas, SKImage image, float x, float y, float angle, int count, SKPaint paint)
    {
        var scale = Math.Min((count == 1 ? 255f : 188f) / image.Width, 348f / image.Height);
        var width = image.Width * scale;
        var height = image.Height * scale;
        var rect = SKRect.Create(-width / 2, -height / 2, width, height);
        canvas.Save();
        canvas.Translate(x, y);
        canvas.RotateDegrees(angle);
        paint.Color = new SKColor(6, 14, 24, 150);
        canvas.DrawRect(SKRect.Create(rect.Left + 8, rect.Top + 9, width + 2, height + 2), paint);
        paint.Color = new SKColor(144, 155, 157);
        canvas.DrawRect(SKRect.Create(rect.Left - 1, rect.Top - 1, width + 2, height + 2), paint);
        canvas.DrawImage(image, rect, Sampling);
        canvas.Restore();
    }
}
