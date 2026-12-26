using EasyFortniteStats_ImageApi.Models;
using Microsoft.AspNetCore.Mvc;
using SkiaSharp;

namespace EasyFortniteStats_ImageApi.Controllers;

[ApiController]
[Route("shop")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class ShopImageController(ShopRenderer renderer) : ControllerBase
{
    [HttpPost]
    public Task<IActionResult> Shop([FromBody] Shop shop, [FromQuery] bool forceNew, CancellationToken token)
        => Render(shop, shop.Sections, null, forceNew, token);

    [HttpPost("layout")]
    public Task<IActionResult> Layout([FromBody] ShopLayout layout, [FromQuery] bool forceNew,
        [FromQuery] bool isNewShop, CancellationToken token)
        => Render(layout, layout.Sections, layout.Name, forceNew || isNewShop, token);

    private async Task<IActionResult> Render(ShopImageRequest request, ShopSection[] rows, string? heading,
        bool refresh, CancellationToken token)
    {
        if (!ShopGrid.TryCreate(rows, request is Models.Shop, heading, out var grid))
            return BadRequest("Provide 1–256 nonempty rows of up to four tiles. Valid sizes are 0.5, 1, 2, 3 and 4.");

        var background = request.BackgroundImagePath;
        if (!string.IsNullOrWhiteSpace(background))
        {
            var root = Path.GetFullPath("data/images") + Path.DirectorySeparatorChar;
            if (background.Contains('\0') || Path.IsPathRooted(background) ||
                !Path.GetFullPath(background, root).StartsWith(root, StringComparison.Ordinal))
                return BadRequest("Background paths must be relative to data/images.");
        }

        // Old clients and wildcard requests expect PNG. Only opt in to JPEG explicitly.
        var preferred = Request.GetTypedHeaders().Accept?
            .Where(a => a.Quality is null or > 0)
            .OrderByDescending(a => a.Quality ?? 1)
            .FirstOrDefault(a => a.MediaType.Value?.ToLowerInvariant() is "image/png" or "image/jpeg");
        var jpeg = string.Equals(preferred?.MediaType.Value, "image/jpeg", StringComparison.OrdinalIgnoreCase);
        var format = jpeg ? SKEncodedImageFormat.Jpeg : SKEncodedImageFormat.Png;
        Response.Headers.Vary = "Accept";
        return File(await renderer.Render(request, grid, format, refresh, token), jpeg ? "image/jpeg" : "image/png");
    }
}
