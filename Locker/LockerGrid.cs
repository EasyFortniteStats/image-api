using SkiaSharp;

namespace EasyFortniteStats_ImageApi;

internal readonly record struct LockerGrid(int Count, int Columns)
{
    private const int Gap = 14;
    private static readonly SKSizeI Portrait = new(256, 308);
    private static readonly SKSizeI Landscape = new(480, 244);

    // One or four results can use a wider caption beside the artwork.
    public bool WideCards => Count is 1 or 4;
    public SKSizeI Card => WideCards ? Landscape : Portrait;
    private int Rows => (Count - 1) / Columns + 1;
    public int Margin => Math.Max(16, 5 * Columns);
    public int Width => Columns * (Card.Width + Gap) - Gap + 2 * Margin;
    public int Header => (int)(Width * .085f) + 22;
    public int Footer => ImageBranding.FooterHeight(Width);
    public int Height => Header + Rows * (Card.Height + Gap) - Gap + Footer;

    public static LockerGrid Create(int count)
    {
        if (count is 1 or 4) return new LockerGrid(count, count == 1 ? 1 : 2);

        // Maximize card size in a single Discord gallery slot. Aim just inside
        // the desktop container's ~566 x 350 box to favor narrower clients too.
        var best = new LockerGrid(count, 1);
        for (var columns = 2; columns <= count; columns++)
        {
            var grid = new LockerGrid(count, columns);
            if (grid.Width >= best.FitSize) break;
            if (grid.FitSize < best.FitSize) best = grid;
        }

        return best;
    }

    private float FitSize => Math.Max(Width, Height * 1.55f);

    public SKPoint Position(int index)
    {
        var row = index / Columns;
        var occupied = Math.Min(Columns, Count - row * Columns);
        var left = Margin + (Columns - occupied) * (Card.Width + Gap) / 2f;
        return new SKPoint(left + index % Columns * (Card.Width + Gap), Header + row * (Card.Height + Gap));
    }

    public SKImageInfo ImageInfo(bool fullResolution)
    {
        // Use 224px tiles for pages, but keep small filters at least 1132px
        // wide for high-density displays. Exports retain the native artwork.
        var tileScale = fullResolution ? 1f : 224f / Portrait.Width;
        var maxSide = fullResolution ? 10_000 : 6_144;
        var scale = Math.Min(Math.Max(tileScale, 1132f / Width), (float)maxSide / Math.Max(Width, Height));
        return new SKImageInfo((int)MathF.Round(Width * scale), (int)MathF.Round(Height * scale),
            SKImageInfo.PlatformColorType, SKAlphaType.Opaque);
    }
}
