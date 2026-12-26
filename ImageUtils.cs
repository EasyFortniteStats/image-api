using SkiaSharp;

namespace EasyFortniteStats_ImageApi;

public static class ImageUtils
{
    public static readonly SKSamplingOptions Resize = new(SKFilterMode.Linear, SKMipmapMode.Nearest);
    public static readonly SKSamplingOptions Logo = new(SKCubicResampler.Mitchell);

    public static SKBitmap? DecodeArtwork(byte[] bytes)
    {
        // SkiaSharp's byte-array overload can pass a null codec to Decode for invalid artwork.
        using var stream = new MemoryStream(bytes, writable: false);
        using var codec = SKCodec.Create(stream);
        return codec is null ? null : SKBitmap.Decode(codec);
    }

    public static SKData EncodePng(SKBitmap bitmap, bool gradientsOnly = false)
    {
        // A single row filter avoids the cost of trying all five. Flat UI uses fewer bytes unfiltered.
        var filter = gradientsOnly ? SKPngEncoderFilterFlags.None : SKPngEncoderFilterFlags.Paeth;
        using var pixels = bitmap.PeekPixels();
        return pixels.Encode(new SKPngEncoderOptions(filter, 5))
            ?? throw new InvalidOperationException("PNG encoding failed.");
    }

    public static SKColor ParseColor(string hexString)
    {
        var span = hexString.AsSpan();
        var offset = span[0] == '#' ? 1 : 0;

        if (hexString.Length - offset == 8)
        {
            hexString = string.Concat(span.Slice(6 + offset, 2), span.Slice(0 + offset, 6));
        }
        return SKColor.Parse(hexString);
    }
}
