using EasyFortniteStats_ImageApi.Models;
using SkiaSharp;

namespace EasyFortniteStats_ImageApi;

internal static class DropRenderer
{
    // A 3:2 gallery image keeps the full island square and uses the rest for a close-up.
    private const int MapSize = 960;
    private const int DetailWidth = MapSize / 2;
    private const int Width = MapSize + DetailWidth;
    private const float DetailZoom = 3;
    private const float MarkerSize = 116;

    // Barrier Bay terrain span and center offsets, in Fortnite world units.
    private const float WorldSize = 300_000;
    private const float WorldOffsetX = 8_500;
    private const float WorldOffsetY = 500;

    private static readonly SKColor Ink = new(8, 24, 64);
    private static readonly SKColor Gold = new(255, 227, 76);

    public static async ValueTask<SKData?> Render(Drop request, SharedAssets assets)
    {
        // The bot replaces the map on shared storage as the island changes.
        var path = Path.Combine("data", "images", "map", request.Locale + ".png");
        if (!File.Exists(path)) return null;
        using var codec = SKCodec.Create(path);
        if (codec is null) return null;
        using var terrain = SKBitmap.Decode(codec);
        if (terrain is null) return null;

        var marker = await assets.GetBitmap(ImageAssets.DropMarker)
            ?? throw new InvalidOperationException("Could not load the drop marker.");
        var target = Project(request.X, request.Y);
        using var bitmap = new SKBitmap(Width, MapSize, true);
        using var canvas = new SKCanvas(bitmap);
        canvas.DrawBitmap(terrain, SKRect.Create(MapSize, MapSize), ImageUtils.Resize);
        DrawDetail(canvas, terrain, target);
        if (!string.IsNullOrWhiteSpace(request.LocationName))
            DrawTitle(canvas, request.LocationName, await assets.DisplayFont(), target);
        DrawMarker(canvas, marker, target);
        await ImageBranding.DrawFooter(canvas, assets, bitmap.Width, bitmap.Height);
        return bitmap.Encode(SKEncodedImageFormat.Jpeg, 90);
    }

    // The positions of the text on Fortnite-API's labeled map differ from the terrain.
    private static SKPoint Project(int x, int y)
    {
        return new SKPoint(
            MapSize * (.5f + (x - WorldOffsetX) / WorldSize),
            MapSize * (.5f + (y - WorldOffsetY) / WorldSize));
    }

    private static void DrawDetail(SKCanvas canvas, SKBitmap terrain, SKPoint target)
    {
        // On the coast the crop stops at the map edge, so the ring moves with the terrain.
        const float side = MapSize * DetailZoom;
        var left = Math.Clamp(target.X * DetailZoom - DetailWidth / 2, 0, side - DetailWidth);
        var top = Math.Clamp(target.Y * DetailZoom - MapSize / 2, 0, side - MapSize);
        var center = new SKPoint(MapSize + target.X * DetailZoom - left, target.Y * DetailZoom - top);

        canvas.Save();
        canvas.ClipRect(SKRect.Create(MapSize, 0, DetailWidth, MapSize));
        canvas.DrawBitmap(terrain, SKRect.Create(MapSize - left, -top, side, side), ImageUtils.Resize);
        using var ring = new SKPaint { IsAntialias = true, Color = Ink };
        canvas.DrawRect(MapSize, 0, 6, MapSize, ring);
        ring.Style = SKPaintStyle.Stroke;
        ring.StrokeWidth = 12;
        canvas.DrawCircle(center, 64, ring);
        ring.Color = Gold;
        ring.StrokeWidth = 6;
        canvas.DrawCircle(center, 64, ring);
        canvas.Restore();
    }

    private static void DrawTitle(SKCanvas canvas, string name, SKTypeface face, SKPoint target)
    {
        const float left = 36;
        const float maxWidth = Width - 2 * left;
        const float topCenter = 66;
        const float titleHeight = 76;
        using var font = new SKFont(face, 64);
        using var paint = new SKPaint { Color = SKColors.White, IsAntialias = true };
        var title = new ImageText(name.ToUpperInvariant(), font, paint);

        // Leave room for both the pin above the target and the outer ring.
        var below = target.Y - MarkerSize < topCenter + titleHeight / 2 &&
                    target.X - MarkerSize / 2 < left + Math.Min(title.Width, maxWidth);
        var top = below ? 710 : 0;
        var bottom = below ? MapSize : 185;
        using var fade = SKShader.CreateLinearGradient(new(0, top), new(0, bottom),
            below ? [Ink.WithAlpha(0), Ink.WithAlpha(199), Ink.WithAlpha(217)]
                  : [Ink.WithAlpha(209), Ink.WithAlpha(168), Ink.WithAlpha(0)],
            [0, below ? .5f : .45f, 1], SKShaderTileMode.Clamp);
        using var background = new SKPaint { Shader = fade };
        canvas.DrawRect(0, top, Width, bottom - top, background);
        title.Draw(canvas, left, below ? 820 : topCenter, maxWidth, titleHeight);
    }

    private static void DrawMarker(SKCanvas canvas, SKBitmap marker, SKPoint target)
    {
        using var paint = new SKPaint { Color = Ink.WithAlpha(46), IsAntialias = true };
        canvas.DrawCircle(target, 50, paint);
        paint.Style = SKPaintStyle.Stroke;
        paint.StrokeWidth = 4;
        paint.Color = SKColors.White.WithAlpha(217);
        canvas.DrawCircle(target, 50, paint);
        paint.StrokeWidth = 5;
        paint.Color = Gold;
        canvas.DrawCircle(target, 31, paint);

        // The visible tip is at row 124 of the 128px marker, above its transparent padding.
        var bounds = SKRect.Create(target.X - MarkerSize / 2, target.Y - MarkerSize * 124 / 128,
            MarkerSize, MarkerSize);
        using var shadow = SKImageFilter.CreateDropShadow(0, 4, 3.5f, 3.5f, Ink.WithAlpha(166));
        using var pin = new SKPaint { ImageFilter = shadow, IsAntialias = true };
        canvas.DrawBitmap(marker, bounds, ImageUtils.Logo, pin);
    }
}
