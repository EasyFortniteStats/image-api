using SkiaSharp;

namespace EasyFortniteStats_ImageApi;

public static class ImageUtils
{
    public static readonly SKSamplingOptions Resize = new(SKFilterMode.Linear, SKMipmapMode.Nearest);
    public static readonly SKSamplingOptions Logo = new(SKCubicResampler.Mitchell);

    public static SKBitmap? DecodeArtwork(byte[] bytes)
    {
        // SkiaSharp's byte-array overload can pass a null codec to Decode for invalid artwork.
        using var stream = new MemoryStream(bytes, writable: false);
        using var codec = SKCodec.Create(stream);
        return codec is null ? null : SKBitmap.Decode(codec);
    }

    public static SKData EncodePng(SKBitmap bitmap, bool gradientsOnly = false)
    {
        // A single row filter avoids the cost of trying all five. Flat UI uses fewer bytes unfiltered.
        var filter = gradientsOnly ? SKPngEncoderFilterFlags.None : SKPngEncoderFilterFlags.Paeth;
        using var pixels = bitmap.PeekPixels();
        return pixels.Encode(new SKPngEncoderOptions(filter, 5))
            ?? throw new InvalidOperationException("PNG encoding failed.");
    }

    public static async Task<SKBitmap> GenerateDiscordBox(SharedAssets assets, string username,
        float resizeFactor = 1.0f)
    {
        var segoeFont = await assets.GetFont("Assets/Fonts/Segoe.ttf"); // don't dispose

        using var paint = new SKPaint { IsAntialias = true, Color = SKColors.White };
        using var font = new SKFont(segoeFont, 25 * resizeFactor);
        font.MeasureText(username, out var discordTagTextBounds, paint);

        var imageInfo = new SKImageInfo(
            (int)Math.Min(discordTagTextBounds.Width + (10 + 2 * 15 + 50) * resizeFactor, 459 * resizeFactor),
            (int)(62 * resizeFactor));
        var bitmap = new SKBitmap(imageInfo);
        using var canvas = new SKCanvas(bitmap);

        var discordBoxR = 15 * resizeFactor;
        using var discordBoxPaint = new SKPaint();
        discordBoxPaint.IsAntialias = true;
        discordBoxPaint.Color = new SKColor(88, 101, 242);
        canvas.DrawRoundRect(0, 0, imageInfo.Width, imageInfo.Height, discordBoxR, discordBoxR, discordBoxPaint);

        var logoResizeWidth = (int)(50 * resizeFactor);
        var discordLogoBitmap = await assets.GetBitmap("Assets/Images/DiscordLogo.png"); // don't dispose
        // get height with the same aspect ratio
        var logoResizeHeight = (int)(discordLogoBitmap!.Height * (logoResizeWidth / (float)discordLogoBitmap.Width));
        var logoX = (int)(10f * resizeFactor);
        var logoY = (int)((imageInfo.Height - logoResizeHeight) / 2f);

        canvas.DrawBitmap(discordLogoBitmap, SKRect.Create(logoX, logoY, logoResizeWidth, logoResizeHeight), Logo);

        while (font.Size > 1 && discordTagTextBounds.Width + 90 * resizeFactor > imageInfo.Width)
        {
            font.Size--;
            font.MeasureText(username, out discordTagTextBounds, paint);
        }

        canvas.DrawText(username, 25 * resizeFactor + logoResizeWidth,
            imageInfo.Height / 2f - discordTagTextBounds.MidY, SKTextAlign.Left, font, paint);

        return bitmap;
    }

    private static SKBitmap RotateBitmap(SKBitmap bitmap, float angle)
    {
        var radians = MathF.PI * angle / 180;
        var sine = MathF.Abs(MathF.Sin(radians));
        var cosine = MathF.Abs(MathF.Cos(radians));
        int originalWidth = bitmap.Width, originalHeight = bitmap.Height;
        var rotatedWidth = (int)(cosine * originalWidth + sine * originalHeight);
        var rotatedHeight = (int)(cosine * originalHeight + sine * originalWidth);

        var rotatedBitmap = new SKBitmap(rotatedWidth, rotatedHeight);
        using var rotatedCanvas = new SKCanvas(rotatedBitmap);
        rotatedCanvas.Clear();
        rotatedCanvas.Translate(rotatedWidth / 2f, rotatedHeight / 2f);
        rotatedCanvas.RotateDegrees(-angle);
        rotatedCanvas.Translate(-originalWidth / 2f, -originalHeight / 2f);
        rotatedCanvas.DrawBitmap(bitmap, SKPoint.Empty, SKSamplingOptions.Default);

        return rotatedBitmap;
    }

    public static void DrawRarityStripe(SKCanvas canvas, int width, int top, SKColor color)
    {
        using var paint = new SKPaint { IsAntialias = true, Color = color };
        using var builder = new SKPathBuilder();
        builder.MoveTo(0, top + 9);
        builder.LineTo(width, top);
        builder.LineTo(width, top + 8);
        builder.LineTo(0, top + 14);
        builder.Close();
        using var path = builder.Detach();
        canvas.DrawPath(path, paint);
    }

    public static SKBitmap GenerateItemCardOverlay(int width, SKBitmap? icon = null)
    {
        var imageInfo = new SKImageInfo(width, 65);
        var bitmap = new SKBitmap(imageInfo);
        using var canvas = new SKCanvas(bitmap);

        using (var paint = new SKPaint())
        {
            paint.IsAntialias = true;
            paint.Color = new SKColor(14, 14, 14);
            paint.Style = SKPaintStyle.Fill;

            canvas.DrawRect(0, 0, imageInfo.Width, imageInfo.Height, paint);
        }

        if (icon is not null)
        {
            using var rotatedVbucksBitmap = RotateBitmap(icon, -20);
            using var resizedVBucksBitmap = rotatedVbucksBitmap.Resize(new SKImageInfo(47, 47), Resize);

            canvas.DrawBitmap(resizedVBucksBitmap, new SKPoint(imageInfo.Width - 45, imageInfo.Height - 35), SKSamplingOptions.Default);
        }

        using (var paint = new SKPaint())
        {
            paint.IsAntialias = true;
            paint.Color = new SKColor(30, 30, 30);
            paint.Style = SKPaintStyle.Fill;

            using var pathBuilder = new SKPathBuilder();
            pathBuilder.MoveTo(0, imageInfo.Height - 29);
            pathBuilder.LineTo(imageInfo.Width, imageInfo.Height - 29);
            pathBuilder.LineTo(imageInfo.Width, imageInfo.Height - 25);
            pathBuilder.LineTo(0, imageInfo.Height - 24);
            pathBuilder.Close();
            using var path = pathBuilder.Detach();

            canvas.DrawPath(path, paint);

            canvas.DrawRect(0, 0, imageInfo.Width, imageInfo.Height - 29, paint);
        }

        return bitmap;
    }

    public static SKColor ParseColor(string hexString)
    {
        var span = hexString.AsSpan();
        var offset = span[0] == '#' ? 1 : 0;

        if (hexString.Length - offset == 8)
        {
            hexString = string.Concat(span.Slice(6 + offset, 2), span.Slice(0 + offset, 6));
        }
        return SKColor.Parse(hexString);
    }
}
