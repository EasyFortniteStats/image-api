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

    internal sealed record Row(SpriteSeason Season, int Top, int Columns, float Scale, int Left,
        bool Timeline = false, SpriteFamilies? Families = null)
    {
        public int Bottom => Top + CardRowsHeight(Season, Columns);

        public SKPoint Position(int index)
        {
            if (Families != null) return Families.Positions[index];
            var row = index / Columns;
            var occupied = Math.Min(Columns, Season.Items.Length - row * Columns);
            return new SKPoint(
                Left + ((Timeline ? 0 : (Columns - occupied) / 2f) + index % Columns) * (CardWidth + Gap) * Scale,
                Top + row * (CardHeight + Gap) * Scale);
        }
    }

    public const int TimelineLeft = 548;
    private const int DayGap = 30;

    private static int CardRowsHeight(SpriteSeason group, int columns) =>
        ((group.Items.Length + columns - 1) / columns) * (CardHeight + Gap) - Gap;

    private static int PanelWidth(int columns) => TimelineLeft + columns * (CardWidth + Gap) + Margin;

    private static (int Columns, int Split) FitCalendar(SpriteSeason[][] days)
    {
        // As in the locker, maximize the card scale inside a Discord gallery slot.
        // Read down the left timeline first. Never split a date between timelines.
        var best = float.MaxValue;
        var result = (Columns: 1, Split: days.Length);
        var largest = days.Max(day => day.Max(group => group.Items.Length));
        for (var columns = 1; columns <= largest; columns++)
        {
            var panel = PanelWidth(columns);
            if (panel >= best) break;
            var heights = days.Select(day => day.Sum(group => CardRowsHeight(group, columns) + 2 * Gap) + DayGap).ToArray();
            var total = heights.Sum();
            var left = 0;
            for (var i = 1; i <= days.Length; i++)
            {
                left += heights[i - 1];
                var width = i == days.Length ? panel : 2 * panel;
                var height = width / 12 + Gap + Math.Max(left, total - left) - DayGap + ImageBranding.FooterHeight(width);
                var fit = Math.Max(width, height * 1.55f);
                if (fit >= best) continue;
                best = fit;
                result = (columns, i);
            }
        }
        return result;
    }

    internal static int HeaderHeight(int width) => Math.Clamp(width / 13, 144, 280);
    internal static int SectionHeight(int width, bool hide) => hide ? 0 : Math.Clamp(width / 25, 82, 144);

    public SpriteGrid(Sprites request)
    {
        var seasons = request.Seasons;
        var hideSections = request.PlayerName == null;
        Count = seasons.Sum(s => s.Items.Sum(i => i.Unrevealed ? 0 : 1 + i.Additional));
        if (request.Calendar)
        {
            var days = seasons.GroupBy(group => group.Date).Select(day => day.ToArray()).ToArray();
            var (across, split) = FitCalendar(days);
            var panel = PanelWidth(across);
            Width = split == days.Length ? panel : 2 * panel;
            Header = Width / 12;
            var top = Header + Gap;
            for (var i = 0; i < days.Length; i++)
            {
                if (i == split) top = Header + Gap;
                else if (i > 0) top += DayGap;
                foreach (var group in days[i])
                {
                    Rows.Add(new Row(group, top, across, 1, TimelineLeft + (i < split ? 0 : panel), true));
                    top = Rows[^1].Bottom + 2 * Gap;
                }
            }
            Height = Rows.Max(row => row.Bottom) + 2 * Gap + ImageBranding.FooterHeight(Width);
            return;
        }
        if (request.Deck && seasons.Any(s => s.Items.Any(i => i.DexNumber != null)))
        {
            var sections = seasons.Select(s => new SpriteFamilies(s.Items)).ToArray();
            if (sections.Any(s => s.Panels.Any(p => p.Count > 1)))
            {
                Width = SpriteFamilies.FitWidth(sections, hideSections);
                Header = HeaderHeight(Width);
                Section = SectionHeight(Width, hideSections);
                var top = Header;
                for (var i = 0; i < seasons.Length; i++)
                {
                    top += Section;
                    Rows.Add(new Row(seasons[i], top, 1, 1, Margin, Families: sections[i]));
                    top = sections[i].Layout(Width, top);
                }
                Height = top + ImageBranding.FooterHeight(Width);
                return;
            }
        }
        // Keep small seasons on one line. Balance larger collections for Discord's gallery.
        var max = seasons.Max(s => s.Items.Length);
        var minimum = seasons.Length == 1 ? 1 : Math.Min(max, 10);
        var columns = Math.Clamp((int)Math.Ceiling(Math.Sqrt(Count * 1.9)), minimum, max);
        columns = Math.Max(4, columns);
        Width = columns * (CardWidth + Gap) - Gap + 2 * Margin;
        Header = HeaderHeight(Width);
        Section = SectionHeight(Width, hideSections);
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
