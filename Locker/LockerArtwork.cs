using System.Net;
using AsyncKeyedLock;
using EasyFortniteStats_ImageApi.Models;
using SkiaSharp;

namespace EasyFortniteStats_ImageApi;

internal sealed class LockerArtwork(HttpClient client, AsyncKeyedLocker<string> namedLock, ILogger logger)
{
    private const string DirectoryPath = "data/images/locker/items";

    public async ValueTask<SKBitmap?> Load(LockerItem item, CancellationToken token)
    {
        var path = Path.Combine(DirectoryPath, $"{item.Id}.png");
        var cached = File.Exists(path);
        using var held = cached ? null : await namedLock.LockAsync($"locker_item_{item.Id}", token);
        cached = cached || File.Exists(path);
        SKBitmap? image;
        if (cached)
        {
            image = SKBitmap.Decode(path);
        }
        else if (item.ImageUrl != null)
        {
            try
            {
                var url = ChangeUrlImageSize(item.ImageUrl, 256);
                byte[] bytes;
                try
                {
                    bytes = await client.GetByteArrayAsync(url, token);
                }
                catch (HttpRequestException e) when (e.StatusCode == HttpStatusCode.NotFound && url != item.ImageUrl)
                {
                    bytes = await client.GetByteArrayAsync(item.ImageUrl, token);
                }
                image = ImageUtils.DecodeArtwork(bytes);
            }
            catch (HttpRequestException e)
            {
                logger.LogWarning("Failed to download image with status {Status} for {ItemId}", e.StatusCode, item.Id);
                return null;
            }
        }
        else
        {
            return null;
        }

        if (image is { Width: not 256 } or { Height: not 256 })
        {
            using var original = image;
            image = original.Resize(new SKImageInfo(256, 256), ImageUtils.Resize);
            cached = false;
        }
        if (image == null)
        {
            logger.LogWarning("Could not decode or resize image for {ItemId}", item.Id);
            return null;
        }
        image.SetImmutable();
        if (cached) return image;

        try
        {
            Directory.CreateDirectory(DirectoryPath);
            using var data = ImageUtils.EncodePng(image);
            await CacheImage(path, data, token);
            return image;
        }
        catch
        {
            image.Dispose();
            throw;
        }
    }

    private static async Task CacheImage(string path, SKData data, CancellationToken token)
    {
        // Readers in other processes should never observe a partially written PNG.
        var temporary = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            using var stream = data.AsStream();
            await using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, true))
                await stream.CopyToAsync(file, token);
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    private static string ChangeUrlImageSize(string originalUrl, int size)
    {
        var uri = new Uri(originalUrl);

        if (!uri.Host.Equals("fortnite-api.com", StringComparison.OrdinalIgnoreCase)) return originalUrl;

        var dot = uri.AbsolutePath.LastIndexOf('.');
        if (dot <= uri.AbsolutePath.LastIndexOf('/')) return originalUrl;
        return new UriBuilder(uri) { Path = uri.AbsolutePath.Insert(dot, $"_{size}") }.Uri.AbsoluteUri;
    }
}
