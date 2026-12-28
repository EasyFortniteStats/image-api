using SkiaSharp;

namespace EasyFortniteStats_ImageApi;

internal static class ProgressBarRenderer
{
    // Render at twice the desktop gallery width for high-density screens.
    private const int Width = 566;
    private const int Height = 9;
    private const int Scale = 2;
    private static readonly SKColor TrackBackground = new(134, 137, 156, 87);

    public static SKData Render(float progress, ProgressTrack track)
    {
        using var bitmap = new SKBitmap(Width * Scale, Height * Scale);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Transparent);
        canvas.Scale(Scale);
        track.Draw(canvas, 0, Height / 2f, Width, progress, Height, TrackBackground);

        return ImageUtils.EncodePng(bitmap, gradientsOnly: true);
    }
}
