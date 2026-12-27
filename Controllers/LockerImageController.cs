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

        var fullResolution = preview || count > 500 || lossless == true;
        var slot = fullResolution ? RenderSlots.Large : RenderSlots.LockerPage;
        var grid = LockerGrid.Create(count, fullResolution);
        using var parts = preview ? new MultipartContent("mixed") : null;
        using (await namedLock.LockAsync(slot, cancellationToken))
        using (var client = clientFactory.CreateClient())
        using (var bitmap = new SKBitmap(grid.ImageInfo()))
        {
            var artwork = new LockerArtwork(client, namedLock, logger);
            await LockerRenderer.Draw(bitmap, grid, locker, assets, artwork, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();

            var data = fullResolution
                ? LockerEncoder.Export(bitmap, count, cancellationToken)
                : LockerEncoder.Page(bitmap, count, cancellationToken);
            if (parts is null) return File(data.AsStream(true), "image/jpeg");

            parts.Add(JpegPart(data));
            parts.Add(JpegPart(LockerEncoder.Preview(bitmap, cancellationToken)));
        }

        // Release the raster and the render slot before waiting for the client to read the JPEGs.
        Response.ContentType = parts.Headers.ContentType!.ToString();
        await parts.CopyToAsync(Response.Body, cancellationToken);
        return new EmptyResult();
    }

    private static StreamContent JpegPart(SKData data)
    {
        var part = new StreamContent(data.AsStream(true));
        part.Headers.ContentType = new("image/jpeg");
        return part;
    }
}
