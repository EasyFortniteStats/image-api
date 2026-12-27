using SkiaSharp;

namespace EasyFortniteStats_ImageApi;

internal readonly record struct ProgressTrack(SKColor Start, SKColor End)
{
    public static readonly ProgressTrack BattlePass = new(ImageBranding.Gold, new(255, 167, 53));
    public static readonly ProgressTrack Rank = new(new(44, 178, 255), new(107, 249, 255));

    public void Draw(SKCanvas canvas, float x, float centerY, float width, float progress)
    {
        const float radius = 6;
        var top = centerY - radius;
        using var track = new SKPaint { Color = SKColors.White.WithAlpha(76), IsAntialias = true };
        canvas.DrawRoundRect(x, top, width, radius * 2, radius, radius, track);
        if (progress <= 0) return;

        var fill = width * Math.Min(progress, 1);
        using var gradient = SKShader.CreateLinearGradient(new(x, centerY), new(x + fill, centerY),
            [Start, End], SKShaderTileMode.Clamp);
        using var paint = new SKPaint { IsAntialias = true, Shader = gradient };
        canvas.DrawRoundRect(x, top, fill, radius * 2, radius, radius, paint);
    }
}
