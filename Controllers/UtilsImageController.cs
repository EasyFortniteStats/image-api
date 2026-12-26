using EasyFortniteStats_ImageApi.Models;
using Microsoft.AspNetCore.Mvc;
using SkiaSharp;

namespace EasyFortniteStats_ImageApi.Controllers;

[ApiController]
[Route("utils")]
public class UtilsImageController(SharedAssets assets, ILogger<UtilsImageController> logger) : ControllerBase
{
    [HttpGet("collectGarbage")]
    public IActionResult CollectGarbage()
    {
        GC.Collect();
        return NoContent();
    }

    [HttpPost("progressBar")]
    public async Task<IActionResult> GenerateProgressBar(ProgressBar progressBar)
    {
        if (!float.IsFinite(progressBar.Progress))
            return BadRequest("Progress must be a finite number.");

        ProgressTrack? customTrack = null;
        if (progressBar.GradientColors is { } colors)
        {
            if (colors.Length < 2 ||
                !SKColor.TryParse(colors[0].AsSpan(), out var start) ||
                !SKColor.TryParse(colors[1].AsSpan(), out var end))
                return BadRequest("Provide two valid hexadecimal gradient colors.");
            customTrack = new ProgressTrack(start, end);
        }

        logger.LogInformation("Progress bar request received");
        var data = await ProgressBarRenderer.Render(progressBar, customTrack, assets);
        return File(data.AsStream(true), "image/png");
    }

    [HttpPost("drop")]
    public async Task<IActionResult> GenerateDropImage(Drop drop)
    {
        if (string.IsNullOrWhiteSpace(drop.Locale) || drop.Locale.AsSpan().ContainsAny('/', '\\', '\0'))
            return BadRequest("Provide a map locale.");

        logger.LogInformation("Drop image request received | Locale = {DropLocale}", drop.Locale);
        var data = await DropRenderer.Render(drop, assets);
        return data is null
            ? BadRequest("Map file is missing or could not be decoded.")
            : File(data.AsStream(true), "image/jpeg");
    }
}
