using System.Security.Cryptography;
using System.Text.Json;
using AsyncKeyedLock;
using EasyFortniteStats_ImageApi.Models;
using Microsoft.Extensions.Caching.Memory;
using SkiaSharp;

namespace EasyFortniteStats_ImageApi;

public sealed class ShopRenderer(IHttpClientFactory clients, AsyncKeyedLocker<string> locks,
    SharedAssets assets, ILogger<ShopRenderer> logger) : IDisposable
{
    // Store managed pixels, never a shared disposable bitmap that eviction could free mid-draw.
    internal sealed record Artwork(byte[] Pixels, long Version);

    private readonly MemoryCache _cards = new(new MemoryCacheOptions { SizeLimit = 256L << 20 });
    private readonly MemoryCache _images = new(new MemoryCacheOptions { SizeLimit = 96L << 20 });
    private const int DownloadLimit = 8;
    private const int MaxBytes = 10_000_000;
    private readonly SemaphoreSlim _downloads = new(DownloadLimit);
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);
    private long _version;

    internal async Task<byte[]> Render(ShopImageRequest request, ShopGrid grid, SKEncodedImageFormat format,
        bool refresh, CancellationToken token)
    {
        // A full shop needs a large output canvas. Small sections can still render alongside it.
        using var slot = (long)grid.Width * grid.Height > 16_000_000
            ? await locks.LockAsync("shop:large", token)
            : null;
        var art = new Artwork[grid.Cards.Count];
        using var client = clients.CreateClient();
        var options = new ParallelOptions { MaxDegreeOfParallelism = DownloadLimit, CancellationToken = token };
        await Parallel.ForEachAsync(Enumerable.Range(0, art.Length), options, async (i, ct) =>
        {
            art[i] = await GetArtwork(grid.Cards[i], client, refresh, ct);
        });

        var background = string.IsNullOrWhiteSpace(request.BackgroundImagePath)
            ? null
            : new FileInfo(Path.Combine("data/images", request.BackgroundImagePath));

        // Do not retain ownership lists or personalized output. A failed download should be retried.
        if (request.OwnedOfferIds is { Count: > 0 } || art.Any(a => a.Version == 0) || background is { Exists: false })
            return await Draw(request, grid, art, background, format, token);

        // A forced asset refresh also invalidates other layouts and locales that used that card.
        var key = "shop:image:" + Hash(new
        {
            format,
            Request = (object)request,
            background?.LastWriteTimeUtc,
            background?.Length,
            Versions = art.Select(a => a.Version)
        });
        using (await locks.LockAsync(key, token))
        {
            if (!refresh && _images.TryGetValue(key, out byte[]? cached))
                return cached!;
            var bytes = await Draw(request, grid, art, background, format, token);
            return Store(_images, key, bytes, bytes.Length);
        }
    }

    private async Task<Artwork> GetArtwork(ShopGrid.Card card, HttpClient client, bool refresh, CancellationToken token)
    {
        var entry = card.Entry;
        var key = "shop:art:" + Hash(new
        {
            card.Width, card.Height, entry.ImageUrl, entry.FallbackImageUrl, entry.ImageType,
            entry.BackgroundColors, entry.TextBackgroundColor
        });
        using (await locks.LockAsync(key, token))
        {
            if (refresh)
                _cards.Remove(key);
            else if (_cards.TryGetValue(key, out Artwork? cached))
                return cached!;

            // Bound concurrently decoded originals across requests as well as within a single shop.
            await _downloads.WaitAsync(token);
            try
            {
                var primary = entry.ImageUrl ?? entry.FallbackImageUrl;
                using var image = await Download(client, primary, token);
                using var fallback = image is null && primary != entry.FallbackImageUrl
                    ? await Download(client, entry.FallbackImageUrl, token)
                    : null;
                token.ThrowIfCancellationRequested();
                var pixels = ShopArtwork.Draw(card, image ?? fallback, entry.ImageUrl == null || image == null);
                if (image is null)
                    return new Artwork(pixels, 0);

                var artwork = new Artwork(pixels, Interlocked.Increment(ref _version));
                return Store(_cards, key, artwork, pixels.Length);
            }
            finally
            {
                _downloads.Release();
            }
        }
    }

    private async Task<SKBitmap?> Download(HttpClient client, string url, CancellationToken token)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
            return null;
        try
        {
            var bytes = await client.GetByteArrayAsync(uri, token);
            using var stream = new MemoryStream(bytes, writable: false);
            return Decode(stream);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException ||
                                   ex is OperationCanceledException && !token.IsCancellationRequested)
        {
            logger.LogWarning("Shop image download from {Host} failed ({Reason})", uri.Host, ex.GetType().Name);
            return null;
        }
    }

    internal static SKBitmap? Decode(Stream stream)
    {
        using var codec = SKCodec.Create(stream);
        if (codec == null || (long)codec.Info.Width * codec.Info.Height > 16_777_216)
            return null;
        return SKBitmap.Decode(codec);
    }

    private async Task<byte[]> Draw(ShopImageRequest request, ShopGrid grid, Artwork[] art, FileInfo? background,
        SKEncodedImageFormat format, CancellationToken token)
    {
        var jpeg = format == SKEncodedImageFormat.Jpeg;
        // Bound the first canvas before allocating it. The actual byte check also covers
        // unusually detailed backgrounds and layouts with a high proportion of album art.
        var pixelBudget = jpeg ? 70_000_000d : 12_000_000d;
        var scale = Math.Min(1, Math.Sqrt(pixelBudget / ((double)grid.Width * grid.Height)));
        while (true)
        {
            token.ThrowIfCancellationRequested();
            var width = Math.Max(1, (int)Math.Round(grid.Width * scale));
            var height = Math.Max(1, (int)Math.Round(grid.Height * scale));
            using var bitmap = new SKBitmap(width, height);
            using var canvas = new SKCanvas(bitmap);
            canvas.Scale((float)width / grid.Width, (float)height / grid.Height);
            await new ShopCanvas(canvas, assets).Draw(request, grid, art, background, jpeg, token);
            token.ThrowIfCancellationRequested();
            using var pixels = bitmap.PeekPixels();
            using var encoded = (jpeg
                ? pixels.Encode(format, 89)
                : pixels.Encode(new SKPngEncoderOptions(SKPngEncoderFilterFlags.Sub | SKPngEncoderFilterFlags.Up, 3)))
                ?? throw new InvalidOperationException("Shop image encoding failed.");
            if (encoded.Size < MaxBytes)
                return encoded.ToArray();

            // Redraw text at the new size from the same cached cards. Leave room for
            // compression to vary as features become smaller.
            scale *= .92 * Math.Sqrt((double)MaxBytes / encoded.Size);
        }
    }

    private static string Hash(object value)
        => Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value)));

    private static T Store<T>(MemoryCache cache, string key, T value, int bytes)
        => cache.Set(key, value, new MemoryCacheEntryOptions { Size = bytes, AbsoluteExpirationRelativeToNow = Lifetime });

    public void Dispose()
    {
        _downloads.Dispose();
        _cards.Dispose();
        _images.Dispose();
    }
}
