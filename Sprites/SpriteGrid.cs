using EasyFortniteStats_ImageApi.Models;
using SkiaSharp;

namespace EasyFortniteStats_ImageApi;

internal sealed class SpriteGrid
{
    public const int Gap = 14;
    public const int CardWidth = 256;
    public const int CardHeight = 312;
    public const int Margin = 44;
    public readonly int Width;
    public readonly int Height;
    public readonly int Count;
    public readonly int Header;
    public readonly int Section;
    public readonly List<Row> Rows = [];

    internal sealed record Row(SpriteSeason Season, int Top, int Columns, float Scale, int Left)
    {
        public SKPoint Position(int index)
        {
            var row = index / Columns;
            var occupied = Math.Min(Columns, Season.Items.Length - row * Columns);
            return new SKPoint(
                Left + ((Columns - occupied) / 2f + index % Columns) * (CardWidth + Gap) * Scale,
                Top + row * (CardHeight + Gap) * Scale);
        }
    }

    public SpriteGrid(SpriteSeason[] seasons, bool anonymous)
    {
        Count = seasons.Sum(s => s.Items.Length);
        // Keep small seasons on one line. Balance larger collections for Discord's gallery.
        var max = seasons.Max(s => s.Items.Length);
        var minimum = seasons.Length == 1 ? 1 : Math.Min(max, 10);
        var columns = Math.Clamp((int)Math.Ceiling(Math.Sqrt(Count * 1.9)), minimum, max);
        columns = Math.Max(4, columns);
        Width = columns * (CardWidth + Gap) - Gap + 2 * Margin;
        Header = Math.Clamp(Width / 13, 144, 280);
        Section = anonymous ? 0 : Math.Clamp(Width / 25, 82, 144);
        var y = Header;
        foreach (var season in seasons)
        {
            var n = season.Items.Length;
            var rows = (n + columns - 1) / columns;
            var across = (n + rows - 1) / rows;
            var span = across * (CardWidth + Gap) - Gap;
            var scale = Math.Min(1.5f, (float)(Width - 2 * Margin) / span);
            y += Section;
            Rows.Add(new Row(season, y, across, scale, (int)Math.Round((Width - span * scale) / 2)));
            y += (int)Math.Ceiling((rows * (CardHeight + Gap) - Gap) * scale) + Gap;
        }
        Height = y + ImageBranding.FooterHeight(Width);
    }

    public SKImageInfo ImageInfo()
    {
        var scale = Math.Min(1, Math.Sqrt(18_000_000d / ((double)Width * Height)));
        return new SKImageInfo((int)(Width * scale), (int)(Height * scale),
            SKImageInfo.PlatformColorType, SKAlphaType.Opaque);
    }
}
