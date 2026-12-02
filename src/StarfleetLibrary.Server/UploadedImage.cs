using SkiaSharp;

namespace StarfleetLibrary.Server;

internal sealed record UploadedImage(byte[] Jpeg, int Width, int Height)
{
    internal static async Task<UploadedImage> ReadAsync(Stream input, int maximumEdge, bool square, CancellationToken ct, bool allowGif = false)
    {
        using var bytes = new MemoryStream();
        var buffer = new byte[65536];
        int length;
        while ((length = await input.ReadAsync(buffer, ct)) > 0)
        {
            if (bytes.Length + length > CoverStorage.MaximumBytes)
                throw new CatalogException("Choose an image of 5 MB or less.", 413);
            bytes.Write(buffer, 0, length);
        }
        using var encoded = SKData.CreateCopy(bytes.ToArray());
        using var codec = SKCodec.Create(encoded);
        if (codec is null || (codec.EncodedFormat is not (SKEncodedImageFormat.Jpeg or SKEncodedImageFormat.Png or SKEncodedImageFormat.Webp) &&
            !(allowGif && codec.EncodedFormat == SKEncodedImageFormat.Gif)))
            throw new CatalogException("Choose a JPEG, PNG or WebP image.");
        if (codec.Info.Width < 20 || codec.Info.Height < 20 || (long)codec.Info.Width * codec.Info.Height > 16000000)
            throw new CatalogException("Choose an image between 20 pixels and 16 megapixels.");
        using var decoded = new SKBitmap(new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Rgba8888, SKAlphaType.Premul));
        if (codec.GetPixels(decoded.Info, decoded.GetPixels()) != SKCodecResult.Success)
            throw new CatalogException("The image could not be decoded completely.");

        var source = SKRect.Create(decoded.Width, decoded.Height);
        if (square)
        {
            var edge = Math.Min(decoded.Width, decoded.Height);
            source = SKRect.Create((decoded.Width - edge) / 2f, (decoded.Height - edge) / 2f, edge, edge);
        }
        var scale = Math.Min(1d, maximumEdge / Math.Max((double)source.Width, source.Height));
        var width = Math.Max(1, (int)(source.Width * scale));
        var height = Math.Max(1, (int)(source.Height * scale));
        using var normalized = new SKBitmap(width, height);
        using (var canvas = new SKCanvas(normalized))
        {
            canvas.Clear(SKColors.White);
            if (square) OrientSquare(canvas, codec.EncodedOrigin, width / 2f);
            canvas.DrawBitmap(decoded, source, SKRect.Create(width, height));
        }
        // Encoding a fresh bitmap strips the original metadata, including camera location.
        using var jpeg = normalized.Encode(SKEncodedImageFormat.Jpeg, 90);
        return new(jpeg.ToArray(), width, height);
    }

    private static void OrientSquare(SKCanvas canvas, SKEncodedOrigin origin, float center)
    {
        canvas.Translate(center, center);
        var rotation = origin switch
        {
            SKEncodedOrigin.BottomRight or SKEncodedOrigin.BottomLeft => 180,
            SKEncodedOrigin.RightTop or SKEncodedOrigin.RightBottom => 90,
            SKEncodedOrigin.LeftBottom or SKEncodedOrigin.LeftTop => -90,
            _ => 0
        };
        canvas.RotateDegrees(rotation);
        if (origin is SKEncodedOrigin.TopRight or SKEncodedOrigin.BottomLeft or SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightBottom)
            canvas.Scale(-1, 1);
        canvas.Translate(-center, -center);
    }
}
