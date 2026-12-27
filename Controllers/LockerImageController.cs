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
        {
            var artwork = new LockerArtwork(client, namedLock, logger);
            if (!fullResolution)
            {
                using var bitmap = new SKBitmap(grid.ImageInfo());
                await LockerRenderer.Draw(bitmap, grid, locker, assets, artwork, cancellationToken);
                var data = LockerEncoder.Page(bitmap, count, cancellationToken);
                return File(data.AsStream(true), "image/jpeg");
            }

            // Only the compressed JPEG goes to disk. MVC or the multipart response owns it on success.
            var original = CreateExportStream();
            try
            {
                var thumbnail = await LockerRenderer.DrawExport(original, preview, grid, locker, assets, artwork,
                    cancellationToken);
                if (parts is null) return File(original, "image/jpeg");
                parts.Add(JpegPart(original));
                parts.Add(JpegPart(thumbnail!.AsStream(true)));
            }
            catch
            {
                await original.DisposeAsync();
                throw;
            }
        }

        // Release the raster and the render slot before waiting for the client to read the JPEGs.
        Response.ContentType = parts.Headers.ContentType!.ToString();
        await parts.CopyToAsync(Response.Body, cancellationToken);
        return new EmptyResult();
    }

    private static FileStream CreateExportStream()
    {
        var options = new FileStreamOptions
        {
            Mode = FileMode.CreateNew,
            Access = FileAccess.ReadWrite,
            Share = FileShare.None,
            Options = FileOptions.DeleteOnClose | FileOptions.SequentialScan | FileOptions.Asynchronous
        };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        return new FileStream(Path.Combine(Path.GetTempPath(), Path.GetRandomFileName()), options);
    }

    private static StreamContent JpegPart(Stream stream)
    {
        var part = new StreamContent(stream);
        part.Headers.ContentType = new("image/jpeg");
        return part;
    }
}
