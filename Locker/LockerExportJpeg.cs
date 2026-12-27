using System.Runtime.InteropServices;
using SkiaSharp;

namespace EasyFortniteStats_ImageApi;

// TurboJPEG's single-pass encoder avoids keeping a second, full-image set of JPEG coefficients
// in memory. At 16,000 px with 4:4:4 color, that extra storage can approach one GiB.
internal static class LockerExportJpeg
{
    private const int Rgbx = 2, Bgrx = 3, Subsampling444 = 0, AccurateDct = 4096;

    public static SKData Encode(SKBitmap bitmap, int quality)
    {
        var format = bitmap.ColorType switch
        {
            SKColorType.Bgra8888 => Bgrx,
            SKColorType.Rgba8888 => Rgbx,
            _ => throw new ArgumentException("Expected 32-bit locker pixels.", nameof(bitmap))
        };
        var handle = InitCompress();
        if (handle == IntPtr.Zero) throw new InvalidOperationException("JPEG compressor unavailable.");

        var buffer = IntPtr.Zero;
        CULong size = default;
        try
        {
            if (Compress(handle, bitmap.GetPixels(), bitmap.Width, bitmap.RowBytes, bitmap.Height,
                    format, ref buffer, ref size, Subsampling444, quality, AccurateDct) != 0)
                throw new InvalidOperationException("Locker JPEG encoding failed.");

            // Let the strip writer read the native buffer directly and release it after each strip.
            var data = SKData.Create(buffer, checked((int)size.Value), static (ptr, _) => Free(ptr));
            buffer = IntPtr.Zero;
            return data;
        }
        finally
        {
            GC.KeepAlive(bitmap);
            if (buffer != IntPtr.Zero) Free(buffer);
            Destroy(handle);
        }
    }

    [DllImport("turbojpeg", EntryPoint = "tjInitCompress", CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr InitCompress();

    [DllImport("turbojpeg", EntryPoint = "tjCompress2", CallingConvention = CallingConvention.Cdecl)]
    private static extern int Compress(IntPtr handle, IntPtr pixels, int width, int pitch, int height,
        int format, ref IntPtr buffer, ref CULong size, int subsampling, int quality, int flags);

    [DllImport("turbojpeg", EntryPoint = "tjFree", CallingConvention = CallingConvention.Cdecl)]
    private static extern void Free(IntPtr buffer);

    [DllImport("turbojpeg", EntryPoint = "tjDestroy", CallingConvention = CallingConvention.Cdecl)]
    private static extern int Destroy(IntPtr handle);
}
