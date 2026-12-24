using Microsoft.Extensions.Caching.Memory;
using SkiaSharp;

namespace EasyFortniteStats_ImageApi;

/// <summary>Shares immutable pixels while giving each request its own disposable Skia handle.</summary>
internal sealed class CachedBitmap : IDisposable
{
    private static readonly MemoryCacheEntryOptions Options = new MemoryCacheEntryOptions
        {
            AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(10)
        }
        .RegisterPostEvictionCallback(static (_, value, _, _) => ((CachedBitmap?)value)?.Dispose());

    private readonly Lock _gate = new();
    private SKBitmap? _bitmap;

    private CachedBitmap(SKBitmap source)
    {
        source.SetImmutable();
        _bitmap = Share(source);
    }

    public static void Store(IMemoryCache cache, string key, SKBitmap source) =>
        cache.Set(key, new CachedBitmap(source), Options);

    public static SKBitmap? Get(IMemoryCache cache, string key)
    {
        if (cache.Get<CachedBitmap>(key) is not { } entry) return null;

        // Eviction can run between the lookup and acquisition of the native pixel reference.
        lock (entry._gate)
            return entry._bitmap is { } bitmap ? Share(bitmap) : null;
    }

    private static SKBitmap Share(SKBitmap source)
    {
        var view = new SKBitmap();
        if (source.ExtractSubset(view, source.Info.Rect)) return view;
        view.Dispose();
        throw new InvalidOperationException("Could not share the cached bitmap.");
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _bitmap?.Dispose();
            _bitmap = null;
        }
    }
}
