using AsyncKeyedLock;
using EasyFortniteStats_ImageApi.Models;
using Microsoft.AspNetCore.Mvc;
using SkiaSharp;

namespace EasyFortniteStats_ImageApi.Controllers;

[ApiController]
[Route("locker")]
public class AccountImageController(
    IHttpClientFactory clientFactory,
    AsyncKeyedLocker<string> namedLock,
    SharedAssets assets,
    ILogger<AccountImageController> logger)
    : ControllerBase
{
    [HttpPost]
    public async Task<IActionResult> Post(Locker locker, [FromQuery] bool? lossless,
        [FromQuery] bool preview, CancellationToken cancellationToken)
    {
        var count = locker.Items.Length;
        if (count == 0 || locker.Items.Any(item => item is null ||
                item.Id.AsSpan().ContainsAny('/', '\\') || item.Rarity.AsSpan().ContainsAny('/', '\\')))
            return BadRequest();

        logger.LogInformation("Locker image request | Locale = {Locale} | Items = {Items} | Preview = {Preview}",
            locker.Locale, count, preview);

        // An export can run alongside a normal page without queuing behind it.
        var export = preview || count > 500;
        var fullResolution = export || lossless == true;
        using var slot = await namedLock.LockAsync(export ? "locker:export" : "locker:page", cancellationToken);
        using var client = clientFactory.CreateClient();
        var grid = LockerGrid.Create(count);
        using var parts = preview ? new MultipartContent("mixed") : null;
        using (var bitmap = new SKBitmap(grid.ImageInfo(fullResolution)))
        {
            var artwork = new LockerArtwork(client, namedLock, logger);
            await LockerRenderer.Draw(bitmap, grid, locker, assets, artwork, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();

            var data = fullResolution
                ? bitmap.Encode(SKEncodedImageFormat.Jpeg, 100)
                : EncodePage(bitmap, count, cancellationToken);
            if (parts is null) return File(data.AsStream(true), "image/jpeg");

            parts.Add(JpegPart(data));
            cancellationToken.ThrowIfCancellationRequested();
            parts.Add(JpegPart(Preview(bitmap)));
        }

        // Release the full raster before waiting for the client to read the JPEGs.
        Response.ContentType = parts.Headers.ContentType!.ToString();
        await parts.CopyToAsync(Response.Body, cancellationToken);
        return new EmptyResult();
    }

    private static SKData Preview(SKBitmap bitmap)
    {
        const int longestSide = 1600;
        var scale = (double)longestSide / Math.Max(bitmap.Width, bitmap.Height);
        if (scale >= 1) return bitmap.Encode(SKEncodedImageFormat.Jpeg, 85);

        var info = new SKImageInfo((int)Math.Round(bitmap.Width * scale), (int)Math.Round(bitmap.Height * scale));
        using var thumbnail = bitmap.Resize(info, ImageUtils.Resize);
        return thumbnail.Encode(SKEncodedImageFormat.Jpeg, 85);
    }

    private static SKData EncodePage(SKBitmap bitmap, int count, CancellationToken token)
    {
        // Busy artwork can exceed Discord's upload budget even at the same item count.
        var quality = count switch { <= 400 => 96, <= 425 => 95, <= 475 => 94, _ => 93 };
        while (true)
        {
            token.ThrowIfCancellationRequested();
            var data = bitmap.Encode(SKEncodedImageFormat.Jpeg, quality);
            if (data.Size < 10_000_000 || quality <= 60) return data;
            data.Dispose();
            quality -= 6;
        }
    }

    private static StreamContent JpegPart(SKData data)
    {
        var part = new StreamContent(data.AsStream(true));
        part.Headers.ContentType = new("image/jpeg");
        return part;
    }
}
