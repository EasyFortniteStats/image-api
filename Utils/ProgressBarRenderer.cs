using EasyFortniteStats_ImageApi.Models;
using SkiaSharp;

namespace EasyFortniteStats_ImageApi;

internal static class ProgressBarRenderer
{
    // Render at twice the desktop gallery width for high-density screens.
    private const int Width = 566;
    private const int Scale = 2;
    private const int Padding = 16;
    private const int ContentWidth = Width - 2 * Padding;
    private const int LabelHeight = 32;
    private const int InlineHeight = 56;
    private const int StackedHeight = 80;
    private static readonly SKColor Background = new(10, 36, 88);

    public static async ValueTask<SKData> Render(ProgressBar request, ProgressTrack? customTrack, SharedAssets assets)
    {
        var barText = request.BarText?.Trim() ?? "";
        var stacked = barText.Length > 0;
        var height = stacked ? StackedHeight : InlineHeight;
        var track = customTrack ?? (stacked ? ProgressTrack.BattlePass : ProgressTrack.Rank);

        using var font = new SKFont(await assets.MediumFont(), 28);
        using var bitmap = new SKBitmap(Width * Scale, height * Scale);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Transparent);
        canvas.Scale(Scale);
        using var paint = new SKPaint { IsAntialias = true, Color = Background };
        canvas.DrawRoundRect(0, 0, Width, height, 12, 12, paint);

        paint.Color = SKColors.White;
        var label = new ImageText(request.Text, font, paint);
        var labelSpace = stacked ? 100 : 80;
        var labelWidth = Math.Min(label.Width, labelSpace);
        var labelY = stacked ? 26 : InlineHeight / 2;
        label.Draw(canvas, Width - Padding - labelWidth, labelY, labelWidth, LabelHeight);

        if (stacked)
        {
            new ImageText(barText, font, paint).Draw(canvas, Padding, labelY,
                ContentWidth - labelSpace - 24, LabelHeight);
            track.Draw(canvas, Padding, 59, ContentWidth, request.Progress);
        }
        else
        {
            track.Draw(canvas, Padding, labelY, ContentWidth - labelSpace - 14, request.Progress);
        }

        return ImageUtils.EncodePng(bitmap, gradientsOnly: true);
    }
}
