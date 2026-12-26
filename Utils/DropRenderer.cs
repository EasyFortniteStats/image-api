using EasyFortniteStats_ImageApi.Models;
using SkiaSharp;

namespace EasyFortniteStats_ImageApi;

internal static class DropRenderer
{
    // The title and marker use a 960 × 960 layout scaled to the source bitmap.
    private const float LayoutSize = 960;

    // Barrier Bay terrain span and center offsets, in Fortnite world units.
    private const float WorldSize = 300_000;
    private const float WorldOffsetX = 8_500;
    private const float WorldOffsetY = 500;

    private static readonly SKColor Ink = new(8, 24, 64);

    public static async ValueTask<SKData?> Render(Drop request, SharedAssets assets)
    {
        // The bot replaces the map on shared storage as the island changes.
        var path = Path.Combine("data", "images", "map", request.Locale + ".png");
        if (!File.Exists(path)) return null;
        using var codec = SKCodec.Create(path);
        if (codec is null) return null;
        using var bitmap = SKBitmap.Decode(codec);
        if (bitmap is null) return null;

        var marker = await assets.GetBitmap(ImageAssets.DropMarker)
            ?? throw new InvalidOperationException("Could not load the drop marker.");
        var target = Project(request.X, request.Y);
        using var canvas = new SKCanvas(bitmap);
        canvas.Save();
        canvas.Scale(bitmap.Width / LayoutSize, bitmap.Height / LayoutSize);
        if (!string.IsNullOrWhiteSpace(request.LocationName))
            DrawTitle(canvas, request.LocationName, await assets.DisplayFont(), target);
        DrawMarker(canvas, marker, target);
        canvas.Restore();
        await ImageBranding.DrawFooter(canvas, assets, bitmap.Width, bitmap.Height);
        return bitmap.Encode(SKEncodedImageFormat.Jpeg, 100);
    }

    // The positions of the text on Fortnite-API's labeled map differ from the terrain.
    private static SKPoint Project(int x, int y)
    {
        return new SKPoint(
            LayoutSize * (.5f + (x - WorldOffsetX) / WorldSize),
            LayoutSize * (.5f + (y - WorldOffsetY) / WorldSize));
    }

    private static void DrawTitle(SKCanvas canvas, string name, SKTypeface face, SKPoint target)
    {
        const float left = 36;
        const float maxWidth = 874;
        using var font = new SKFont(face, 44);
        using var paint = new SKPaint { Color = SKColors.White, IsAntialias = true };
        var title = new ImageText(name.ToUpperInvariant(), font, paint);

        // Leave room for both the pin above the target and the outer ring.
        var below = target.Y < 202 && target.X < left + Math.Min(title.Width, maxWidth) + 54;
        var top = below ? 772 : 0;
        var bottom = below ? LayoutSize : 154;
        using var fade = SKShader.CreateLinearGradient(new(0, top), new(0, bottom),
            below ? [Ink.WithAlpha(0), Ink.WithAlpha(199), Ink.WithAlpha(217)]
                  : [Ink.WithAlpha(209), Ink.WithAlpha(168), Ink.WithAlpha(0)],
            [0, below ? .5f : .45f, 1], SKShaderTileMode.Clamp);
        using var background = new SKPaint { Shader = fade };
        canvas.DrawRect(0, top, LayoutSize, bottom - top, background);
        title.Draw(canvas, left, below ? 864 : 52, maxWidth, 56);
    }

    private static void DrawMarker(SKCanvas canvas, SKBitmap marker, SKPoint target)
    {
        using var paint = new SKPaint { Color = Ink.WithAlpha(46), IsAntialias = true };
        canvas.DrawCircle(target, 50, paint);
        paint.Style = SKPaintStyle.Stroke;
        paint.StrokeWidth = 2;
        paint.Color = SKColors.White.WithAlpha(217);
        canvas.DrawCircle(target, 50, paint);
        paint.StrokeWidth = 3;
        paint.Color = new SKColor(255, 227, 76);
        canvas.DrawCircle(target, 31, paint);

        // The visible tip is at row 124 of the 128px marker, above its transparent padding.
        const float markerSize = 104;
        var bounds = SKRect.Create(target.X - markerSize / 2, target.Y - markerSize * 124 / 128,
            markerSize, markerSize);
        using var shadow = SKImageFilter.CreateDropShadow(0, 4, 3.5f, 3.5f, Ink.WithAlpha(166));
        using var pin = new SKPaint { ImageFilter = shadow, IsAntialias = true };
        canvas.DrawBitmap(marker, bounds, ImageUtils.Logo, pin);
    }
}
