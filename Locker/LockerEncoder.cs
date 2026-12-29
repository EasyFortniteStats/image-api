using SkiaSharp;

namespace EasyFortniteStats_ImageApi;

internal static class LockerEncoder
{
    private const int UploadLimit = 20_000_000;
    private const int ExportTarget = 50_000_000;
    private const int MinPageQuality = 90;
    private const int PreviewSide = 1600;

    public static bool NeedsExportSample(SKImageInfo info) => (long)info.Width * info.Height >= ExportTarget / 2;

    public static SKData Page(SKBitmap bitmap, int count, CancellationToken token)
    {
        const SKJpegEncoderDownsample color = SKJpegEncoderDownsample.Downsample420;
        var start = count switch { <= 200 => 100, <= 400 => 98, _ => 97 };
        var quality = start == 100 ? 100 : EstimateQuality(bitmap, start, MinPageQuality, UploadLimit,
            static (sample, q) => Encode(sample, q, color), token);
        // Aiming one step high checks the upper boundary without keeping a second fitting JPEG.
        return Upload(bitmap, Math.Min(100, quality + 1), color, token);
    }

    public static int PreviewDivisor(SKImageInfo info)
    {
        // Integer strip boundaries keep the resize filter from clamping across a visible seam.
        var divisor = 1;
        while (Math.Max(info.Width, info.Height) >= 2 * PreviewSide * divisor) divisor *= 2;
        return divisor;
    }

    public static SKData Preview(SKBitmap reduced, SKImageInfo original, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var scale = Math.Min(1, (double)PreviewSide / Math.Max(original.Width, original.Height));
        var info = original.WithSize((int)Math.Round(original.Width * scale), (int)Math.Round(original.Height * scale));
        using var preview = reduced.Info.Size == info.Size ? null : reduced.Resize(info, ImageUtils.Resize)
            ?? throw new InvalidOperationException("Locker preview resize failed.");
        return Upload(preview ?? reduced, 100, SKJpegEncoderDownsample.Downsample444, token);
    }

    public static int ExportQuality(SKBitmap sample, LockerGrid grid, CancellationToken token)
    {
        var start = grid.Count switch { <= 500 => 100, <= 1500 => 90, _ => 75 };
        var budget = (long)ExportTarget * grid.Columns / grid.Count;
        return FindQuality(sample, start, 70, budget, LockerExportJpeg.Encode, token);
    }

    private static SKData Upload(SKBitmap bitmap, int quality, SKJpegEncoderDownsample color, CancellationToken token)
    {
        var scale = 1d;
        while (true)
        {
            token.ThrowIfCancellationRequested();
            using var smaller = scale < 1 ? Resize(bitmap, scale) : null;
            var data = TryUpload(smaller ?? bitmap, quality, color, token, out var size);
            if (data != null) return data;

            // Even the lowest page quality was too large. Always resize from the original.
            scale *= .96 * Math.Sqrt((double)UploadLimit / size);
            quality = MinPageQuality;
        }
    }

    private static SKData? TryUpload(SKBitmap bitmap, int start, SKJpegEncoderDownsample color,
        CancellationToken token, out long size)
    {
        var low = MinPageQuality;
        var high = 100;
        var quality = start;
        SKData? best = null;
        try
        {
            do
            {
                token.ThrowIfCancellationRequested();
                var data = Encode(bitmap, quality, color);
                size = data.Size;
                if (size < UploadLimit)
                {
                    best?.Dispose();
                    best = data;
                    low = quality + 1;
                }
                else
                {
                    data.Dispose();
                    high = quality - 1;
                }

                // Check the adjacent quality first, then bisect if the estimate missed by more.
                quality = quality == start ? (best == null ? high : low) : (low + high) / 2;
            } while (low <= high);
            return best;
        }
        catch
        {
            best?.Dispose();
            throw;
        }
    }

    private static int EstimateQuality(SKBitmap bitmap, int start, int minimum, int target,
        Func<SKBitmap, int, SKData> encode, CancellationToken token)
    {
        if ((long)bitmap.Width * bitmap.Height < target / 2) return 100;

        // Sample full-height JPEG blocks across the grid. Vary their offsets to avoid repeating the same
        // part of every card when the column count is a multiple of the number of strips.
        const int strips = 16;
        const int block = 16;
        using var sample = new SKBitmap(strips * block, bitmap.Height, true);
        using var pixels = bitmap.PeekPixels();
        var random = new Random(0);
        var columns = bitmap.Width / block;
        using var destination = sample.PeekPixels();
        for (var i = 0; i < strips; i++)
        {
            var x = random.Next(i * columns / strips, (i + 1) * columns / strips) * block;
            using var strip = destination.ExtractSubset(SKRectI.Create(i * block, 0, block, sample.Height));
            if (strip == null || !pixels.ReadPixels(strip, x, 0))
                throw new InvalidOperationException("Could not sample locker artwork.");
        }

        return FindQuality(sample, start, minimum, (long)target * sample.Width / bitmap.Width, encode, token);
    }

    private static int FindQuality(SKBitmap sample, int start, int minimum, long budget,
        Func<SKBitmap, int, SKData> encode, CancellationToken token)
    {
        var low = minimum;
        var high = 100;
        var quality = start;
        var nearest = start;
        var error = long.MaxValue;
        while (low <= high)
        {
            token.ThrowIfCancellationRequested();
            using var data = encode(sample, quality);
            var difference = Math.Abs(data.Size - budget);
            if (difference < error)
            {
                nearest = quality;
                error = difference;
            }
            if (data.Size < budget) low = quality + 1;
            else high = quality - 1;
            quality = (low + high) / 2;
        }
        return nearest;
    }

    private static SKBitmap Resize(SKBitmap bitmap, double scale)
    {
        var info = new SKImageInfo(Math.Max(1, (int)Math.Round(bitmap.Width * scale)),
            Math.Max(1, (int)Math.Round(bitmap.Height * scale)));
        return bitmap.Resize(info, ImageUtils.Resize) ?? throw new InvalidOperationException("Locker resize failed.");
    }

    private static SKData Encode(SKBitmap bitmap, int quality, SKJpegEncoderDownsample color)
    {
        using var pixels = bitmap.PeekPixels();
        return pixels.Encode(new SKJpegEncoderOptions(quality, color, SKJpegEncoderAlphaOption.Ignore))
            ?? throw new InvalidOperationException("Locker JPEG encoding failed.");
    }
}
