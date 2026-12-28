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

    internal sealed record Row(SpriteSeason Season, int Top, int Columns, float Scale, int Left, bool Timeline = false)
    {
        public int Bottom => Top + ((Season.Items.Length + Columns - 1) / Columns) * (CardHeight + Gap) - Gap;

        public SKPoint Position(int index)
        {
            var row = index / Columns;
            var occupied = Math.Min(Columns, Season.Items.Length - row * Columns);
            return new SKPoint(
                Left + ((Timeline ? 0 : (Columns - occupied) / 2f) + index % Columns) * (CardWidth + Gap) * Scale,
                Top + row * (CardHeight + Gap) * Scale);
        }
    }

    public const int TimelineLeft = 548;

    public SpriteGrid(SpriteSeason[] seasons, bool hideSections, bool calendar)
    {
        Count = seasons.Sum(s => s.Items.Sum(i => i.Unrevealed ? 0 : 1 + i.Additional));
        if (calendar)
        {
            var largest = seasons.Max(s => s.Items.Length);
            var across = Math.Clamp(largest, 4, largest > 16 ? 12 : 7);
            Width = TimelineLeft + across * (CardWidth + Gap) + Margin;
            Header = Width / 12;
            var top = Header + Gap;
            foreach (var group in seasons)
            {
                if (Rows.Count > 0 && Rows[^1].Season.Date != group.Date) top += 30;
                var row = new Row(group, top, across, 1, TimelineLeft, true);
                Rows.Add(row);
                top = row.Bottom + 2 * Gap;
            }
            Height = top + ImageBranding.FooterHeight(Width);
            return;
        }
        // Keep small seasons on one line. Balance larger collections for Discord's gallery.
        var max = seasons.Max(s => s.Items.Length);
        var minimum = seasons.Length == 1 ? 1 : Math.Min(max, 10);
        var columns = Math.Clamp((int)Math.Ceiling(Math.Sqrt(Count * 1.9)), minimum, max);
        columns = Math.Max(4, columns);
        Width = columns * (CardWidth + Gap) - Gap + 2 * Margin;
        Header = Math.Clamp(Width / 13, 144, 280);
        Section = hideSections ? 0 : Math.Clamp(Width / 25, 82, 144);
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
