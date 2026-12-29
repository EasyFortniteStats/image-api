using System.Buffers.Binary;
using SkiaSharp;

namespace EasyFortniteStats_ImageApi;

// Each 4:4:4 block is 8x8. One 256-row strip at the 16k width cap is 64,000 blocks,
// just below the JPEG restart interval's 16-bit limit. Restart markers reset the DC
// predictors, so each strip can be encoded independently with the same baseline tables.
internal sealed class LockerJpegWriter(Stream output, SKImageInfo info, int quality)
{
    public const int StripHeight = 256;
    private byte[]? _header;

    public void Write(SKBitmap strip, int top)
    {
        using var encoded = LockerExportJpeg.Encode(strip, quality);
        var bytes = encoded.AsSpan();
        var (frame, scan, data) = ReadHeader(bytes);
        if (strip.Width != info.Width || strip.Height != Math.Min(StripHeight, info.Height - top)
            || bytes[^2] != 0xff || bytes[^1] != 0xd9)
            throw new InvalidDataException("Incomplete locker JPEG strip.");

        // Only the frame height can differ for the last strip. Reject unexpected
        // encoder changes (e.g. optimized Huffman tables) before sending a response.
        var header = bytes[..data].ToArray();
        BinaryPrimitives.WriteUInt16BigEndian(header.AsSpan(frame + 5), checked((ushort)info.Height));
        if (top == 0)
        {
            _header = header;
            output.Write(header.AsSpan(0, scan));
            Span<byte> restart = [0xff, 0xdd, 0, 4, 0, 0];
            var blocks = ((info.Width + 7) / 8) * (StripHeight / 8);
            BinaryPrimitives.WriteUInt16BigEndian(restart[4..], checked((ushort)blocks));
            output.Write(restart);
            output.Write(header.AsSpan(scan));
        }
        else
        {
            if (!header.AsSpan().SequenceEqual(_header))
                throw new InvalidDataException("Incompatible locker JPEG strips.");
            // RST0 through RST7 cycle between intervals. Only the last scan ends in EOI.
            output.Write([0xff, (byte)(0xd0 + (top / StripHeight - 1) % 8)]);
        }
        output.Write(top + strip.Height == info.Height ? bytes[data..] : bytes[data..^2]);
    }

    private static (int Frame, int Scan, int Data) ReadHeader(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < 4 || bytes[0] != 0xff || bytes[1] != 0xd8)
            throw new InvalidDataException("Missing locker JPEG start marker.");
        var frame = -1;
        var offset = 2; // SOI
        while (offset + 4 <= bytes.Length && bytes[offset] == 0xff)
        {
            var length = BinaryPrimitives.ReadUInt16BigEndian(bytes[(offset + 2)..]);
            var next = offset + 2 + length;
            if (length < 2 || next > bytes.Length - 2) break;
            switch (bytes[offset + 1])
            {
                // Three components, each with a 1x1 sampling factor.
                case 0xc0 when length == 17 && bytes[offset + 9] == 3 && bytes[offset + 11] == 0x11
                    && bytes[offset + 14] == 0x11 && bytes[offset + 17] == 0x11:
                    frame = offset;
                    break;
                case 0xda when frame >= 0 && length == 12 && bytes[offset + 4] == 3: // interleaved scan
                    return (frame, offset, next);
                case 0xdd: // unexpected nested restart interval
                    throw new InvalidDataException("Unexpected JPEG restart interval.");
            }
            offset = next;
        }
        throw new InvalidDataException("Expected a baseline 4:4:4 locker JPEG.");
    }
}
