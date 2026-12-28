using SkiaSharp;

namespace EasyFortniteStats_ImageApi;

internal readonly record struct ProgressTrack(SKColor Start, SKColor End)
{
    public static readonly ProgressTrack BattlePass = new(ImageBranding.Gold, new(255, 167, 53));
    public static readonly ProgressTrack Rank = new(new(44, 178, 255), new(107, 249, 255));

    public void Draw(SKCanvas canvas, float x, float centerY, float width, float progress,
        float height = 12, SKColor? background = null)
    {
        var radius = height / 2;
        var top = centerY - radius;
        using var track = new SKPaint { Color = background ?? SKColors.White.WithAlpha(76), IsAntialias = true };
        canvas.DrawRoundRect(x, top, width, height, radius, radius, track);
        if (progress <= 0) return;

        // Keep even the first XP visible as a single display pixel.
        var fill = Math.Clamp(width * progress, 1, width);
        using var gradient = SKShader.CreateLinearGradient(new(x, centerY), new(x + fill, centerY),
            [Start, End], SKShaderTileMode.Clamp);
        using var paint = new SKPaint { IsAntialias = true, Shader = gradient };
        // Grow a dot inside the rounded end until the fill can span the track height.
        if (fill < height)
            canvas.DrawCircle(x + fill / 2, centerY, fill / 2, paint);
        else
            canvas.DrawRoundRect(x, top, fill, height, radius, radius, paint);
    }
}
