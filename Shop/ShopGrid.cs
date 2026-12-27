using System.Diagnostics.CodeAnalysis;
using EasyFortniteStats_ImageApi.Models;

namespace EasyFortniteStats_ImageApi;

internal sealed record ShopGrid(int Width, int Height, string? Heading, List<ShopGrid.Label> Labels,
    List<ShopGrid.Card> Cards)
{
    internal sealed record Label(string Text, int X, int Y, int Width);
    internal sealed record Card(ShopEntry Entry, int X, int Y, int Width, int Height);
    private readonly record struct Row(int Width, string? Label);

    internal const int Margin = 80;
    internal const int Inset = 40;
    private const int TileWidth = 256;
    private const int TileHeight = 360;
    private const int Gap = 16;
    private const int ColumnGap = 64;
    private const int RowGap = 32;
    private const int LabelHeight = 66;
    private const int ColumnWidth = 4 * TileWidth + 3 * Gap;

    // A single Discord gallery image fits about 566 x 350 in a container.
    // Favor slightly narrower windows, as in the locker gallery.
    private const double GalleryAspect = 1.55;

    // Keep the header between 7% and 18% of the width, with or without a creator code.
    internal static int HeaderHeight(int width) => (int)Math.Round(Math.Clamp(338d, width * .07, width * .18));

    internal static bool TryCreate(ShopSection[] rows, bool full, string? heading,
        [NotNullWhen(true)] out ShopGrid? grid)
    {
        grid = null;
        if (rows.Length is < 1 or > 256)
            return false;

        var measured = new Row[rows.Length];
        for (var i = 0; i < rows.Length; i++)
        {
            var row = rows[i];
            if (row?.Entries is not { Length: > 0 and <= 8 })
                return false;
            var width = LayoutRow(row);
            if (width == 0)
                return false;
            var name = row.Name?.Trim();
            if (string.IsNullOrEmpty(name) || string.Equals(name, heading?.Trim(), StringComparison.OrdinalIgnoreCase))
                name = null;
            measured[i] = new Row(full ? ColumnWidth : width, name);
        }

        var padding = full ? Margin : Inset;
        // Full shops reserve a heading band above every row. Layouts need room for artwork overhang.
        var rowGap = full ? Gap : RowGap;
        var labels = new List<Label>();
        var cards = new List<Card>();

        // Minimize the downscaling required to fit the gallery. Measure actual occupied
        // columns and headings, then create the cards only for the winning arrangement.
        var best = Enumerable.Range(1, Math.Min(rows.Length, 16)).MinBy(columns =>
        {
            var (width, height) = Arrange(columns);
            // Prefer a narrower grid if one extra row avoids a mostly empty bottom edge.
            // Only score the extra height. The rendered canvas still hugs the cards.
            var remainder = rows.Length % columns;
            if (full && remainder > 0 && remainder * 2 < columns)
                height += TileHeight + LabelHeight + rowGap;
            return Math.Max(width, height * GalleryAspect);
        });
        var size = Arrange(best, place: true);
        grid = new ShopGrid(size.Width, size.Height, heading, labels, cards);
        return true;

        (int Width, int Height) Arrange(int columns, bool place = false)
        {
            var top = full
                ? HeaderHeight(2 * Margin + columns * ColumnWidth + (columns - 1) * ColumnGap)
                : string.IsNullOrWhiteSpace(heading) ? Inset : 124;
            var x = padding;
            var height = 0;
            var index = 0;
            string? group = null;
            for (var column = 0; column < columns; column++)
            {
                var count = rows.Length / columns + (column < rows.Length % columns ? 1 : 0);
                var width = 0;
                for (var i = 0; i < count; i++)
                    width = Math.Max(width, measured[index + i].Width);
                var y = top;
                for (var i = 0; i < count; i++, index++)
                {
                    var name = measured[index].Label;
                    group = name ?? group;
                    if (full && i == 0)
                        name = group;
                    if (place && name != null)
                        labels.Add(new Label(name, x, y, width));
                    if (full || name != null)
                        y += LabelHeight;
                    if (place)
                        LayoutRow(rows[index], cards, x, y);
                    y += TileHeight + rowGap;
                }
                x += width + ColumnGap;
                height = Math.Max(height, y - rowGap);
            }
            var totalWidth = x - ColumnGap + padding;
            return (totalWidth, height + ImageBranding.FooterHeight(totalWidth));
        }
    }

    private static int LayoutRow(ShopSection row, List<Card>? cards = null, int x = 0, int y = 0)
    {
        var halves = 0;
        foreach (var entry in row.Entries)
        {
            if (entry is null || entry.Size is not (0.5f or 1 or 2 or 3 or 4))
                return 0;
            var half = entry.Size == 0.5f;
            if (!half && halves % 2 != 0)
                halves++;
            var cardX = x + halves / 2 * (TileWidth + Gap);
            var cardY = y + halves % 2 * ((TileHeight + Gap) / 2);
            var cardWidth = Math.Max(1, (int)entry.Size) * (TileWidth + Gap) - Gap;
            halves += (int)(entry.Size * 2);
            if (halves > 8)
                return 0;
            cards?.Add(new Card(entry, cardX, cardY, cardWidth, half ? (TileHeight - Gap) / 2 : TileHeight));
        }
        return (halves + 1) / 2 * (TileWidth + Gap) - Gap;
    }
}
