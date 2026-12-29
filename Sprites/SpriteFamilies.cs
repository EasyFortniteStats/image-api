using EasyFortniteStats_ImageApi.Models;
using SkiaSharp;
using static EasyFortniteStats_ImageApi.SpriteGrid;

namespace EasyFortniteStats_ImageApi;

// A family is one unbroken strip of cards. The bot sends them in dex order, base first.
internal sealed class SpriteFamilies
{
    public const int Caption = 64;
    private const int Spacing = 24;
    private const int LineHeight = Caption + CardHeight + Gap + Spacing;
    public readonly List<Panel> Panels = [];
    public readonly SKPoint[] Positions;

    internal sealed record Panel(int Start, int Count)
    {
        public int Width => Count * (CardWidth + Gap) + Gap;
    }

    public SpriteFamilies(SpriteCard[] items)
    {
        Positions = new SKPoint[items.Length];
        for (var start = 0; start < items.Length;)
        {
            var end = start + 1;
            var first = items[start];
            if (first.DexNumber is { } dex && !string.IsNullOrWhiteSpace(first.FamilyName))
                while (end < items.Length && items[end].DexNumber == dex) end++;
            Panels.Add(new Panel(start, end - start));
            start = end;
        }
    }

    // Pack whole families, then center the last line and any shorter lines.
    public int Layout(int width, int? top = null)
    {
        var y = top ?? 0;
        for (var i = 0; i < Panels.Count;)
        {
            var start = i;
            var span = Panels[i++].Width;
            while (i < Panels.Count && span + Spacing + Panels[i].Width <= width - 2 * Margin)
                span += Spacing + Panels[i++].Width;

            if (top.HasValue)
            {
                var x = (width - span) / 2 + Gap;
                for (var j = start; j < i; j++)
                {
                    var panel = Panels[j];
                    for (var k = 0; k < panel.Count; k++)
                        Positions[panel.Start + k] = new SKPoint(x + k * (CardWidth + Gap), y + Caption);
                    x += panel.Width + Spacing;
                }
            }
            y += LineHeight;
        }
        return y;
    }

    public static int FitWidth(SpriteFamilies[] sections, bool hideSections)
    {
        // Minimize the larger dimension at Discord gallery scale, including the branding.
        var width = Math.Max(4 * (CardWidth + Gap), sections.Max(s => s.Panels.Max(p => p.Width))) + 2 * Margin;
        var best = width;
        var fit = float.MaxValue;
        for (; width < fit; width += Gap)
        {
            var height = HeaderHeight(width) + ImageBranding.FooterHeight(width)
                + sections.Length * SectionHeight(width, hideSections) + sections.Sum(s => s.Layout(width));
            var size = Math.Max(width, height * 1.55f);
            if (size >= fit) continue;
            best = width;
            fit = size;
        }
        return best;
    }
}
