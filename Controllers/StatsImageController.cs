using EasyFortniteStats_ImageApi.Models;
using Microsoft.AspNetCore.Mvc;
using SkiaSharp;

namespace EasyFortniteStats_ImageApi.Controllers;

[ApiController]
[Route("stats")]
public class StatsImageController(
    SharedAssets assets, ILogger<StatsImageController> logger)
    : ControllerBase
{
    [HttpPost]
    public async Task<IActionResult> Post(Stats stats, StatsType type = StatsType.Normal)
    {
        logger.LogInformation("Stats image request received | Name = {PlayerName} | Type = {Type}", stats.PlayerName, type);
        if (type == StatsType.Normal && stats.Teams is null)
            return BadRequest("Normal stats type requested but no team stats were provided.");
        if (type == StatsType.Competitive && stats.Competitive is null)
            return BadRequest("Competitive stats type requested but no competitive stats were provided.");

        var inputs = stats.InputTypes ?? [stats.InputType ?? "global"];
        if (inputs.Length is < 1 or > 3 || inputs.Distinct().Count() != inputs.Length ||
            inputs.Any(id => id is not ("keyboardmouse" or "gamepad" or "touch" or "global")) ||
            (inputs.Length > 1 && inputs.Contains("global")))
            return BadRequest("Choose global or a combination of keyboardmouse, gamepad and touch.");
        if (stats.TimeWindow is not ("lifetime" or "season"))
            return BadRequest("Choose lifetime or season.");
        if (stats.BackgroundImagePath is { Length: > 0 } path &&
            (Path.IsPathRooted(path) || path.Contains("..") || path.Contains('\\')))
            return BadRequest("Invalid background image path.");

        var info = StatsRenderer.ImageInfo(type);
        using var bitmap = new SKBitmap(info);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Transparent);
        using var clip = new SKRoundRect(info.Rect, 36);
        canvas.ClipRoundRect(clip, antialias: true);
        var hasArtwork = DrawBackground(canvas, info, stats.BackgroundImagePath);
        using var backdrop = hasArtwork ? BlurArtwork(bitmap) : null;
        await new StatsRenderer(canvas, stats, type, assets, backdrop).Draw(inputs);
        var data = ImageUtils.EncodePng(bitmap, gradientsOnly: !hasArtwork);
        return File(data.AsStream(true), "image/png");
    }

    // Blur the artwork once at quarter resolution, before adding any text.
    // The shader samples the same image coordinates under every rounded panel.
    private static SKPaintSafe BlurArtwork(SKBitmap source)
    {
        var info = new SKImageInfo(source.Width / 4, source.Height / 4);
        using var small = source.Resize(info, ImageUtils.Resize);
        using var blurred = new SKBitmap(info);
        using (var canvas = new SKCanvas(blurred))
        using (var filter = SKImageFilter.CreateBlur(3, 3, SKShaderTileMode.Clamp))
        using (var paint = new SKPaint { ImageFilter = filter })
            canvas.DrawBitmap(small, 0, 0, SKSamplingOptions.Default, paint);

        blurred.SetImmutable();
        var scale = SKMatrix.CreateScale((float)source.Width / info.Width, (float)source.Height / info.Height);
        return new SKPaintSafe
        {
            IsAntialias = true,
            Shader = blurred.ToShader(SKShaderTileMode.Clamp, SKShaderTileMode.Clamp,
                new SKSamplingOptions(SKFilterMode.Linear), scale)
        };
    }

    private static bool DrawBackground(SKCanvas canvas, SKImageInfo info, string? path)
    {
        using var background = LoadBackground(path, info);
        if (background is null || background.AlphaType != SKAlphaType.Opaque)
            ImageBranding.DrawBackground(canvas, info.Width, info.Height);
        if (background is null) return false;

        var scale = Math.Max((float)info.Width / background.Width, (float)info.Height / background.Height);
        var width = background.Width * scale;
        var height = background.Height * scale;
        canvas.DrawBitmap(background, SKRect.Create((info.Width - width) / 2, (info.Height - height) / 2,
            width, height), ImageUtils.Resize);
        return true;
    }

    private static SKBitmap? LoadBackground(string? path, SKImageInfo target)
    {
        if (string.IsNullOrEmpty(path)) return null;
        var file = Path.Combine("data/images", path);
        if (!System.IO.File.Exists(file)) return null;
        // A small uploaded file can still expand to a large bitmap. Request a
        // sampled decode for large JPEGs and enforce a 64 MiB pixel budget.
        using var codec = SKCodec.Create(file);
        if (codec is null) return null;
        const int maxPixels = 16 * 1024 * 1024;
        var info = codec.Info;
        if ((long)info.Width * info.Height > maxPixels)
        {
            var scale = Math.Max((float)target.Width / info.Width, (float)target.Height / info.Height);
            var size = codec.GetScaledDimensions(Math.Min(scale, 1));
            if ((long)size.Width * size.Height > maxPixels) return null;
            info = info.WithSize(size);
        }
        return SKBitmap.Decode(codec, info.WithColorType(SKImageInfo.PlatformColorType));
    }
}
