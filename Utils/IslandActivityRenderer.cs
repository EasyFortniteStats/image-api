using System.Globalization;
using EasyFortniteStats_ImageApi.Models;
using SkiaSharp;

namespace EasyFortniteStats_ImageApi;

internal static class IslandActivityRenderer
{
    private const int Scale = 3;
    private const float Left = 44, Right = 418, Top = 53, Bottom = 158;
    private static readonly SKColor Highlight = new(120, 230, 255);
    private static readonly SKColor Background = new(32, 35, 45);

    public static async Task<SKData> Render(IslandActivity request, SharedAssets assets)
    {
        var values = request.HourlyPeakPlayers;
        var peak = values.Max()!.Value;
        // Choose three equal intervals with readable ticks at any player count.
        var unit = Math.Pow(10, Math.Floor(Math.Log10(Math.Max(1, peak / 3d))));
        var step = unit * ((peak / unit) switch { <= 3 => 1, <= 6 => 2, <= 15 => 5, _ => 10 });
        float X(int hour) => Left + (Right - Left) * hour / values.Length;
        float Y(int count) => Bottom - (float)(count / (3 * step)) * (Bottom - Top);

        using var bitmap = new SKBitmap(436 * Scale, 192 * Scale);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(Background);
        canvas.Scale(Scale);
        using var regular = new SKFont(await assets.RegularFont(), 11);
        using var bold = new SKFont(await assets.BoldFont(), 14);
        using var ink = new SKPaint { IsAntialias = true, Color = new(243, 245, 252) };
        new ImageText(request.Title, bold, ink).Draw(canvas, 14, 18, 262, 17);
        ink.Color = new(185, 193, 213);
        var period = new ImageText(request.Period, regular, ink);
        var width = Math.Min(130, period.Width);
        period.Draw(canvas, Right - width, 18, width, 14);

        using var grid = new SKPaint { Color = new(57, 64, 80), StrokeWidth = .8f, IsAntialias = true };
        for (var i = 0; i <= 3; i++)
        {
            var y = Bottom - (Bottom - Top) * i / 3;
            canvas.DrawLine(Left, y, Right, y, grid);
            var label = Tick(step * i);
            canvas.DrawText(label, Left - 8, y + 4, SKTextAlign.Right, regular, ink);
        }

        using var dash = SKPathEffect.CreateDash([2f, 3f], 0);
        grid.PathEffect = dash;
        ink.Color = new(198, 204, 219);
        for (var day = 0; day < 7; day++)
        {
            var x = X(day * 24);
            canvas.DrawLine(x, Top, x, Bottom, grid);
            new ImageText(request.DayLabels[day], regular, ink)
                .Draw(canvas, x + 1, 173, (Right - Left) / 7 - 2, 14, centered: true);
        }

        using var shade = SKShader.CreateLinearGradient(new(0, Top), new(0, Bottom),
            [new(87, 212, 255, 107), new(100, 116, 255, 8)], SKShaderTileMode.Clamp);
        using var gradient = SKShader.CreateLinearGradient(new(Left, 0), new(Right, 0),
            new SKColor[] { new(134, 154, 255), new(102, 223, 255), new(122, 163, 255) },
            [0, .42f, 1], SKShaderTileMode.Clamp);
        using var fill = new SKPaint { Shader = shade, IsAntialias = true };
        using var line = new SKPaint
        {
            Shader = gradient, IsAntialias = true, Style = SKPaintStyle.Stroke,
            StrokeCap = SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round, StrokeWidth = 2.1f
        };
        // Epic suppresses low-traffic hours. Never join separate runs across a gap.
        using var builder = new SKPathBuilder();
        for (var i = 0; i < values.Length; i++)
        {
            if (values[i] is not { } first) continue;
            var start = X(i);
            builder.MoveTo(start, Y(first));
            while (i + 1 < values.Length && values[i + 1] is { } next)
                builder.LineTo(X(++i), Y(next));
            using var stroke = builder.Snapshot();
            builder.LineTo(X(i), Bottom);
            builder.LineTo(start, Bottom);
            builder.Close();
            using var area = builder.Detach();
            canvas.DrawPath(area, fill);
            if (start == X(i)) canvas.DrawPoint(start, Y(first), line);
            else canvas.DrawPath(stroke, line);
        }

        var peakX = X(Array.IndexOf(values, peak));
        var peakY = Y(peak);
        ink.Color = Background;
        canvas.DrawCircle(peakX, peakY, 4.75f, ink);
        ink.Color = Highlight;
        canvas.DrawCircle(peakX, peakY, 3.25f, ink);
        bold.Size = 12;
        var text = peak.ToString("N0", CultureInfo.InvariantCulture);
        var half = bold.MeasureText(text, ink) / 2;
        canvas.DrawText(text, Math.Clamp(peakX, Left + half, 430 - half), peakY - 10,
            SKTextAlign.Center, bold, ink);
        return ImageUtils.EncodePng(bitmap, gradientsOnly: true);
    }

    private static string Tick(double count) => count switch
    {
        >= 1_000_000_000 => FormattableString.Invariant($"{count / 1_000_000_000:0.#}B"),
        >= 1_000_000 => FormattableString.Invariant($"{count / 1_000_000:0.#}M"),
        >= 1_000 => FormattableString.Invariant($"{count / 1_000:0.#}k"),
        _ => count.ToString(CultureInfo.InvariantCulture)
    };
}
