using SkiaSharp;

namespace EasyFortniteStats_ImageApi;

internal static class ImageBranding
{
    private const string Domain = "EasyFnStats.com";
    public static readonly SKColor Ink = new(8, 24, 64);
    public static readonly SKColor Gold = new(255, 230, 76);
    public static readonly SKColor Mint = new(115, 255, 207);
    public const int CardRadius = 18;

    public static void ClipFrame(SKCanvas canvas, SKRect bounds)
    {
        using var frame = new SKRoundRect(bounds, CardRadius * 2);
        canvas.ClipRoundRect(frame, antialias: true);
    }

    public static void DrawBadge(SKCanvas canvas, SKRect bounds, SKPaint paint)
    {
        var radius = bounds.Height * .22f;
        canvas.DrawRoundRect(bounds, radius, radius, paint);
    }

    public static int FooterHeight(int width) => Math.Max(32, (int)Math.Round(width * 80d / 1505));

    public static void DrawBackground(SKCanvas canvas, int width, int height)
    {
        // Each row has one color. Evaluate it once, even on a full locker export.
        using var column = new SKBitmap(1, height, true);
        using var gradient = SKShader.CreateLinearGradient(SKPoint.Empty, new(0, height),
            [new SKColor(13, 116, 219), new SKColor(16, 79, 196), new SKColor(14, 36, 111)],
            SKShaderTileMode.Clamp);
        using var paint = new SKPaint { Shader = gradient };
        using (var strip = new SKCanvas(column))
            strip.DrawPaint(paint);

        column.SetImmutable();
        canvas.DrawBitmap(column, SKRect.Create(width, height), SKSamplingOptions.Default);
    }

    public static async ValueTask DrawFooter(SKCanvas canvas, SharedAssets assets, int width, int height)
    {
        var band = FooterHeight(width);
        var top = height - band;
        var y = top + band / 2f;
        using var fade = SKShader.CreateLinearGradient(new(0, top), new(0, height),
            [Ink.WithAlpha(0), Ink.WithAlpha(172), Ink.WithAlpha(208)], [0, .33f, 1], SKShaderTileMode.Clamp);
        using var paint = new SKPaint { IsAntialias = true, Shader = fade };
        canvas.DrawRect(0, top, width, band, paint);
        paint.Shader = null;
        paint.Color = SKColors.White;

        var logo = await assets.GetBitmap(ImageAssets.Logo);
        var logoSize = band * .575f;
        var inset = logo == null ? 0 : logoSize + band * .175f;
        using var font = new SKFont(await assets.MediumFont(), band * .4125f);
        var domain = new ImageText(Domain, font, paint);
        var left = (width - domain.Width - inset) / 2;
        if (logo != null)
        {
            var rect = SKRect.Create(left, y - logoSize / 2, logoSize, logoSize);
            using var clip = new SKRoundRect(rect, logoSize * .2f);
            canvas.Save();
            canvas.ClipRoundRect(clip, antialias: true);
            canvas.DrawBitmap(logo, rect, ImageUtils.Logo);
            canvas.Restore();
        }
        domain.Draw(canvas, left + inset, y, domain.Width, band);
    }

    public static async ValueTask<bool> DrawIdentity(SKCanvas canvas, SharedAssets assets, string playerName,
        string? userName, float x, float centerY, float width, float size, bool verified = false)
    {
        using var paint = new SKPaint { IsAntialias = true, Color = SKColors.White };
        using var titleFont = new SKFont(await assets.DisplayFont(), size);
        using var handleFont = new SKFont(await assets.MediumFont(), size * .5f);
        var player = new ImageText(playerName, titleFont, paint);
        var check = verified ? await assets.GetBitmap(ImageAssets.Verified) : null;
        var checkSpace = check == null ? 0 : size;
        var handle = new ImageText(userName ?? "", handleFont, paint);
        var badgeWidth = Math.Min(width, handle.Width + size * 1.08f);
        var gap = size * .28f;
        var wrap = handle.Width > 0 && player.Width * .84f + checkSpace + gap + badgeWidth > width;
        var available = width - checkSpace - (wrap || handle.Width == 0 ? 0 : gap + badgeWidth);
        var nameY = wrap ? centerY - size * .44f : centerY;
        var end = x + player.Draw(canvas, x, nameY, available, size * (wrap ? .83f : 1.12f));
        if (check != null)
            DrawIcon(canvas, check, end + checkSpace / 2, nameY, size * .61f);

        if (handle.Width == 0) return false;
        var left = wrap ? x : end + checkSpace + gap;
        var y = wrap ? centerY + size * .48f : centerY;
        var height = size * (wrap ? .72f : .86f);
        paint.Color = new SKColor(88, 101, 242);
        DrawBadge(canvas, SKRect.Create(left, y - height / 2, badgeWidth, height), paint);
        var discord = await assets.GetBitmap(ImageAssets.Discord);
        if (discord != null) DrawIcon(canvas, discord, left + size * .43f, y, size * .54f);
        paint.Color = SKColors.White;
        handle.Draw(canvas, left + size * .84f, y, badgeWidth - size * 1.08f, height * .9f);
        return wrap;
    }

    private static void DrawIcon(SKCanvas canvas, SKBitmap icon, float x, float y, float width)
    {
        var height = icon.Height * width / icon.Width;
        canvas.DrawBitmap(icon, SKRect.Create(x - width / 2, y - height / 2, width, height), ImageUtils.Logo);
    }
}
