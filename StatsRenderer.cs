using EasyFortniteStats_ImageApi.Models;
using SkiaSharp;

namespace EasyFortniteStats_ImageApi;

internal sealed class StatsRenderer(SKCanvas canvas, Stats stats, StatsType type, SharedAssets assets,
    SKPaint? backdrop)
{
    private const int Width = 1505;
    private const int Margin = 40;
    private const int HeaderHeight = 208;
    private const int BubbleHeight = 240;
    private const int BubbleGap = 24;
    private const int TeamsHeight = 148;
    private static readonly int FooterHeight = ImageBranding.FooterHeight(Width);

    // Default reserves one more row for Teams.
    public static SKImageInfo ImageInfo(StatsType type) => new(Width,
        HeaderHeight + 2 * BubbleHeight + BubbleGap + FooterHeight +
        (type == StatsType.Normal ? BubbleGap + TeamsHeight : 0));

    private static readonly SKColor Ink = new(8, 24, 64);
    private static readonly SKColor Gold = new(255, 227, 76);
    private static readonly SKColor Ice = new(206, 234, 255);
    private static readonly SKColor White = SKColors.White;
    private static readonly string[] Labels = ["Games", "Wins", "Win rate", "Kills", "K/D"];
    private readonly bool _competitive = type == StatsType.Competitive;

    private SKTypeface _display = null!;
    private SKTypeface _bold = null!;
    private SKTypeface _medium = null!;

    private record Mode(string Name, SKBitmap? Icon, StatsEntry Entry, string? Placement = null, string? Count = null)
    {
        public string[] Values => [Entry.MatchesPlayed, Entry.Wins, Entry.WinRatio + "%", Entry.Kills, Entry.KD];
    }

    public async Task Draw(string[] inputs)
    {
        _display = await assets.DisplayFont();
        _bold = await assets.MediumFont();
        _medium = await assets.RegularFont();

        var modes = new List<Mode>
        {
            new("Overall", null, stats.Overall),
            new("Solo", await Icon("PlaylistIcons/solo"), stats.Solo, "Top 25", stats.Solo.Top25),
            new("Duos", await Icon("PlaylistIcons/duos"), stats.Duos, "Top 12", stats.Duos.Top12),
            new("Trios", await Icon("PlaylistIcons/trios"), stats.Trios, "Top 6", stats.Trios.Top6),
            new("Squads", await Icon("PlaylistIcons/squads"), stats.Squads, "Top 6", stats.Squads.Top6)
        };
        if (!_competitive)
            modes.Add(new("Teams", await Icon("PlaylistIcons/teams"), stats.Teams!));

        ShadeHeader(HeaderHeight);
        await Identity(inputs, 56, HeaderHeight / 2f, _competitive ? 520 : 544);
        Divider(_competitive ? 598 : 630, HeaderHeight / 2f);
        await Summary(HeaderHeight / 2f);

        var area = new SKRect(Margin, HeaderHeight, Width - Margin, canvas.DeviceClipBounds.Height - FooterHeight);
        DrawBubbles(modes, area);
        await ImageBranding.DrawFooter(canvas, assets, Width, canvas.DeviceClipBounds.Height);
    }

    private void ShadeHeader(float height)
    {
        canvas.Save();
        canvas.ClipRect(SKRect.Create(Width, height + 66));
        Gradient(new SKPoint(0, 0), new SKPoint(0, height + 66),
            [Ink.WithAlpha(184), Ink.WithAlpha(157), Ink.WithAlpha(0)], [0, .6f, 1]);
        canvas.Restore();
    }

    private void Divider(float x, float y) => Rect(x, y - 45, 2, 90, Ice.WithAlpha(78));

    private async Task Identity(string[] inputs, float x, float center, float width)
    {
        var wrap = await ImageBranding.DrawIdentity(canvas, assets, stats.PlayerName,
            stats.IsVerified ? stats.UserName : null, x, center - 32, width, 56, stats.IsVerified);
        var y = center + (wrap ? 62 : 42);
        var mode = _competitive ? "Competitive" : "Battle Royale";
        var window = stats.TimeWindow == "season" ? stats.SeasonLabel ?? "This season" : "Lifetime";
        var labelWidth = width - inputs.Length * 40 - 37;
        var label = Text($"{mode}  /  {window}", x, y, 30, _bold, White, labelWidth);
        var cursor = x + label + 20;
        Rect(cursor, y - 14, 2, 28, Ice.WithAlpha(135));
        foreach (var input in inputs)
        {
            Bitmap(await Icon($"InputTypes/{input}"), cursor + 35, y, 34);
            cursor += 40;
        }
    }

    private async Task Summary(float y)
    {
        if (_competitive)
        {
            var competitive = stats.Competitive!;
            await Rank(competitive.Rank ?? competitive.RankedStatsEntries?.FirstOrDefault(), 609, y, 258);
            Divider(885, y);
            Metric("Earnings", competitive.Earnings, 907, y, 169);
            Divider(1098, y);
            PowerRanking(true, competitive.EpicPowerRanking, y - 33);
            PowerRanking(false, competitive.TrackerPowerRanking ?? competitive.PowerRanking, y + 33);
        }
        else
        {
            const float x = 650, width = 800, split = x + width * .48f;
            Divider(split, y);
            Bitmap(await assets.GetBitmap("Assets/Images/Locker/Source/BattlePassPaid.png"), x + 65, y, 101);
            BattlePass(x + 140, y, split - x - 170);
            var time = stats.Playtime;
            Metric("Playtime", $"{time.Days}d {time.Hours}h {time.Minutes}m", split + 44, y, x + width - split - 52);
        }
    }

    private void PowerRanking(bool epic, string? value, float y)
    {
        using var paint = new SKPaint { IsAntialias = true };
        void Shape(SKColor color, params SKPoint[] points)
        {
            using var builder = new SKPathBuilder();
            builder.AddPoly(points, true);
            using var path = builder.Detach();
            paint.Color = color;
            canvas.DrawPath(path, paint);
        }

        canvas.Save();
        canvas.Translate(1136, y);
        canvas.Scale(.5f);
        if (epic)
        {
            Shape(new(255, 187, 20), new(-28, 0), new(10, -50), new(21, -16), new(2, 2), new(1, -16));
            Shape(new(158, 95, 255), new(28, 0), new(-10, 50), new(-21, 16), new(-2, -2), new(-1, 16));
        }
        else
        {
            Shape(new(148, 0, 198), new(0, -50), new(0, 50), new(-43, 25), new(-43, -25));
            Shape(new(105, 0, 150), new(-.7f, -50), new(43, -25), new(43, 25), new(-.7f, 50));
            Shape(new(255, 245, 106), new(6, -40), new(-20, 10), new(-2, 10), new(-2, 40), new(22, -9), new(6, -9));
        }
        canvas.Restore();

        Text(epic ? "Epic PR" : "Tracker PR", 1172, y, 25, _medium, Ice, 126);
        Text(string.IsNullOrWhiteSpace(value) ? "—" : value, 1460, y, 36, _bold, White, 145, SKTextAlign.Right);
    }

    private void Metric(string title, string? value, float x, float y, float width)
    {
        Text(title, x, y - 30, 27, _medium, Ice, width);
        Text(string.IsNullOrWhiteSpace(value) ? "—" : value, x, y + 27, 42, _bold, White, width);
    }

    private async Task Rank(RankedStatsEntry? rank, float x, float y, float width)
    {
        var unranked = rank is null || rank.IsUnranked;
        var division = unranked ? "Unranked" : rank!.CurrentDivision.ToString();
        Bitmap(await Icon($"DivisionIcons/{division}"), x + 46, y, 100);
        x += 105;
        width -= 105;
        Text(rank?.CurrentDivisionName ?? "Unranked", x, unranked ? y : y - 28, 36, _display, White, width);
        if (unranked)
            return;
        if (rank!.Ranking is { } position)
        {
            Text(position, x, y + 28, 33, _bold, Gold, width);
            return;
        }
        var fraction = Math.Clamp(rank.Progress, 0, 1);
        Bar(x, y + 24, width - 74, fraction, new SKColor(44, 178, 255), new SKColor(107, 249, 255));
        Text($"{(int)(fraction * 100)}%", x + width, y + 24, 27, _bold, White, 64, SKTextAlign.Right);
    }

    private void BattlePass(float x, float y, float width)
    {
        Text("Battle Pass level", x, y - 30, 27, _medium, Ice, width);
        var level = (int)stats.BattlePassLevel;
        var advance = Text(level.ToString(), x, y + 27, 42, _bold, White, width / 2);
        var colors = stats.BattlePassLevelBarColors;
        Bar(x + advance + 22, y + 27, width - advance - 22, stats.BattlePassLevel - level,
            colors.Length >= 2 && SKColor.TryParse(colors[0], out var start) ? start : Gold,
            colors.Length >= 2 && SKColor.TryParse(colors[1], out var end) ? end : Gold);
    }

    private void DrawBubbles(List<Mode> modes, SKRect area)
    {
        const float overallWidth = 394;
        var left = area.Left + overallWidth + BubbleGap;
        var width = (area.Right - left - BubbleGap) / 2;
        OverallBubble(SKRect.Create(area.Left, area.Top, overallWidth, area.Height), modes[0]);
        for (var i = 0; i < 4; i++)
        {
            var x = left + i % 2 * (width + BubbleGap);
            var y = area.Top + i / 2 * (BubbleHeight + BubbleGap);
            ModeBubble(SKRect.Create(x, y, width, BubbleHeight), modes[i + 1], 3);
        }
        if (!_competitive)
            ModeBubble(SKRect.Create(left, area.Bottom - TeamsHeight, area.Right - left, TeamsHeight), modes[^1], 5);
    }

    private void Bubble(SKRect area, Mode mode, bool overall = false)
    {
        var panel = SKRect.Create(area.Left, area.Top + 20, area.Width, area.Height - 20);
        if (backdrop is not null)
            canvas.DrawRoundRect(panel, 30, 30, backdrop);

        using var paint = new SKPaint { IsAntialias = true, Color = Ink.WithAlpha(overall ? (byte)204 : (byte)169) };
        canvas.DrawRoundRect(panel, 30, 30, paint);

        // The title straddles the top edge like the original stats image.
        var left = area.Left + 23;
        using var label = new SKFont(_display, 32);
        var width = label.MeasureText(mode.Name) + 86;
        paint.Color = overall ? Gold : new SKColor(26, 102, 222);
        canvas.DrawRoundRect(left, area.Top, width, 50, 25, 25, paint);
        if (overall)
            Crown(left + 32, area.Top + 25, 32, Ink);
        else
            Bitmap(mode.Icon, left + 32, area.Top + 25, 32);
        Text(mode.Name, left + 61, area.Top + 25, 32, _display, overall ? Ink : White, width - 82);
    }

    private void OverallBubble(SKRect area, Mode mode)
    {
        Bubble(area, mode, overall: true);
        var winY = area.Top + area.Height * .27f;
        Text(mode.Entry.Wins, area.MidX, winY, _competitive ? 88 : 104, _display, Gold, area.Width - 64, SKTextAlign.Center);
        Text("Wins", area.MidX, area.Top + area.Height * .41f, 34, _bold, Gold, 160, SKTextAlign.Center);
        Rect(area.Left + 28, area.MidY, area.Width - 56, 2, Ice.WithAlpha(66));
        int[] columns = [0, 2, 3, 4];
        var values = mode.Values;
        for (var i = 0; i < columns.Length; i++)
        {
            var x = area.Left + area.Width * (i % 2 == 0 ? .26f : .74f);
            var y = area.Top + area.Height * (i < 2 ? .625f : .86f);
            BubbleStat(Labels[columns[i]], values[columns[i]], x, y, 156, _competitive ? 39 : 42);
        }
    }

    private void ModeBubble(SKRect area, Mode mode, int columns)
    {
        Bubble(area, mode);
        var values = mode.Values;
        var columnWidth = (area.Width - 24) / columns;
        var rows = columns == 3 ? 2 : 1;
        var rowHeight = (area.Height - 56) / rows;
        for (var i = 0; i < rows * columns; i++)
        {
            var x = area.Left + 12 + (i % columns + .5f) * columnWidth;
            var y = area.Top + 52 + (i / columns + .5f) * rowHeight;
            var placement = i == values.Length;
            BubbleStat(placement ? mode.Placement! : Labels[i], placement ? mode.Count ?? "—" : values[i],
                x, y, columnWidth - 26, 34);
        }
    }

    private void BubbleStat(string label, string value, float x, float y, float width, float size)
    {
        Text(label, x, y - 21, 25, _medium, Ice, width, SKTextAlign.Center);
        Text(value, x, y + 17, size, _bold, White, width, SKTextAlign.Center);
    }

    private ValueTask<SKBitmap?> Icon(string path) => assets.GetBitmap($"Assets/Images/Stats/{path}.png");

    private void Bitmap(SKBitmap? bitmap, float x, float y, float size)
    {
        if (bitmap is null) return;
        var scale = size / Math.Max(bitmap.Width, bitmap.Height);
        var w = bitmap.Width * scale;
        var h = bitmap.Height * scale;
        canvas.DrawBitmap(bitmap, SKRect.Create(x - w / 2, y - h / 2, w, h), ImageUtils.Resize);
    }

    private float Text(string text, float x, float y, float size, SKTypeface font, SKColor color,
        float maxWidth = float.MaxValue, SKTextAlign align = SKTextAlign.Left)
    {
        using var paint = new SKPaint { IsAntialias = true, Color = color };
        using var face = new SKFont(font, size) { Subpixel = true };
        face.MeasureText(text, out var ink, paint);
        if (ink.IsEmpty) return 0;
        // Keep long counters at the same cap height until modest condensation
        // is exhausted. Measure actual ink, including italic overhangs.
        var scaleX = Math.Min(1, maxWidth / ink.Width);
        var scaleY = Math.Min(1, scaleX / .8f);
        var width = ink.Width * scaleX;
        var left = align == SKTextAlign.Center ? x - width / 2 : align == SKTextAlign.Right ? x - width : x;
        face.MeasureText("H", out var caps, paint);
        canvas.Save();
        canvas.Translate(left, y);
        canvas.Scale(scaleX, scaleY);
        canvas.DrawText(text, -ink.Left, -caps.MidY, SKTextAlign.Left, face, paint);
        canvas.Restore();
        return width;
    }

    private void Rect(float x, float y, float width, float height, SKColor color)
    {
        using var paint = new SKPaint { Color = color };
        canvas.DrawRect(x, y, width, height, paint);
    }

    private void Gradient(SKPoint a, SKPoint b, SKColor[] colors, float[] stops)
    {
        using var paint = new SKPaintSafe
        {
            Shader = SKShader.CreateLinearGradient(a, b, colors, stops, SKShaderTileMode.Clamp)
        };
        canvas.DrawPaint(paint);
    }

    private void Bar(float x, float y, float width, float progress, SKColor start, SKColor end)
    {
        using var track = new SKPaint { Color = White.WithAlpha(76), IsAntialias = true };
        canvas.DrawRoundRect(x, y - 6, width, 12, 6, 6, track);
        if (progress <= 0) return;
        var fill = width * Math.Min(progress, 1);
        using var paint = new SKPaintSafe
        {
            IsAntialias = true,
            Shader = SKShader.CreateLinearGradient(new SKPoint(x, y), new SKPoint(x + fill, y),
                [start, end], [0, 1], SKShaderTileMode.Clamp)
        };
        canvas.DrawRoundRect(x, y - 6, fill, 12, 6, 6, paint);
    }

    private void Crown(float x, float y, float size, SKColor color)
    {
        canvas.Save();
        canvas.Translate(x - size / 2, y - size * .39f);
        canvas.Scale(size / 100);
        using var paint = new SKPaint { IsAntialias = true, Color = color };
        using var builder = new SKPathBuilder();
        builder.AddPoly([new(0, 12), new(30, 34), new(50, 0), new(70, 34), new(100, 12),
            new(87, 60), new(13, 60)], true);
        using var path = builder.Detach();
        canvas.DrawPath(path, paint);
        canvas.DrawRoundRect(14, 66, 72, 10, 3, 3, paint);
        canvas.Restore();
    }
}
