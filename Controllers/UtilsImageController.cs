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
    public IActionResult GenerateProgressBar(ProgressBar progressBar)
    {
        if (!float.IsFinite(progressBar.Progress))
            return BadRequest("Progress must be a finite number.");

        if (progressBar.GradientColors is not [var first, var last] ||
            !SKColor.TryParse(first.AsSpan(), out var start) ||
            !SKColor.TryParse(last.AsSpan(), out var end))
            return BadRequest("Provide exactly two valid hexadecimal gradient colors.");

        logger.LogInformation("Progress bar request received");
        var data = ProgressBarRenderer.Render(progressBar.Progress, new ProgressTrack(start, end));
        return File(data.AsStream(true), "image/png");
    }

    [HttpPost("islandActivity")]
    public async Task<IActionResult> GenerateIslandActivity(IslandActivity request)
    {
        if (request.HourlyPeakPlayers.Any(value => value < 0) ||
            request.HourlyPeakPlayers.All(value => value is null) ||
            request.DayLabels.Any(label => string.IsNullOrWhiteSpace(label) || label.Length > 40))
            return BadRequest("Provide seven day labels and non-negative hourly peaks or null for missing hours.");

        var data = await IslandActivityRenderer.Render(request, assets);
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
