using SkiaSharp;
using static EasyFortniteStats_ImageApi.ImageBranding;

namespace EasyFortniteStats_ImageApi;

internal static class OwnershipFrame
{
    public const int StripHeight = 40;
    private const int Border = 4;
    public const int LabelOffset = (StripHeight - Border) / 2;

    public static void DrawMissing(SKCanvas canvas, int width, int bottom, SKTypeface display, string label)
    {
        // The card is already clipped. Keep the bright outer frame exclusive to owned items.
        var slate = new SKColor(44, 64, 99);
        using var paint = new SKPaint { Color = slate, IsAntialias = true };
        canvas.DrawRect(0, bottom - StripHeight, width, StripHeight, paint);
        paint.Color = new SKColor(212, 228, 250);
        var y = bottom - StripHeight / 2;
        var x = DrawLabel(canvas, width, y, display, label, 12, paint);
        paint.Style = SKPaintStyle.Stroke;
        paint.StrokeWidth = 4;
        canvas.DrawRoundRect(x + 7, y - 12, 14, 18, 7, 7, paint);
        paint.Style = SKPaintStyle.Fill;
        canvas.DrawRoundRect(x + 2, y - 3, 24, 17, 4, 4, paint);
        paint.Color = slate;
        canvas.DrawCircle(x + 14, y + 4, 3, paint);
        canvas.DrawRect(x + 12, y + 4, 4, 6, paint);
    }

    // Draw the border and strip in one pass so there is no seam at the bottom corners.
    // Leave the canvas clipped for the artwork, including any overhang above the card.
    public static void DrawAndClip(SKCanvas canvas, int width, int bottom, SKTypeface face, string label,
        bool mastered = false, SKBitmap? masteryCrown = null, int inset = 12, string? value = null)
    {
        var fill = mastered ? Gold : Mint;
        using var paint = new SKPaint { Color = fill, IsAntialias = true };
        const int radius = CardRadius + Border;
        canvas.DrawRoundRect(-Border, -Border, width + 2 * Border, bottom + 2 * Border, radius, radius, paint);

        paint.Color = Ink;
        var y = bottom - LabelOffset;
        var x = DrawLabel(canvas, width, y, face, label, inset, paint, value);

        if (mastered && masteryCrown != null)
        {
            // Tighten the soft alpha mask to keep all three points sharp at card size.
            using var tint = SKColorFilter.CreateColorMatrix([
                0, 0, 0, 0, Ink.Red / 255f,
                0, 0, 0, 0, Ink.Green / 255f,
                0, 0, 0, 0, Ink.Blue / 255f,
                0, 0, 0, 4, -1
            ]);
            paint.ColorFilter = tint;
            canvas.DrawBitmap(masteryCrown, SKRect.Create(x - 6, y - 19, 40, 40), ImageUtils.Resize, paint);
        }
        else
        {
            canvas.DrawCircle(x + 14, y, 14, paint);
            paint.Color = fill;
            paint.StrokeCap = SKStrokeCap.Round;
            paint.StrokeWidth = 4;
            canvas.DrawLine(x + 7, y, x + 12, y + 5, paint);
            canvas.DrawLine(x + 12, y + 5, x + 21, y - 6, paint);
        }

        canvas.ClipRect(SKRect.Create(0, bottom - StripHeight, width, StripHeight), SKClipOperation.Difference);
    }

    private static float DrawLabel(SKCanvas canvas, int width, int y, SKTypeface face, string label,
        int inset, SKPaint paint, string? value = null)
    {
        using var font = new SKFont(face, value == null ? 25 : 20);
        var text = new ImageText(label.ToUpperInvariant(), font, paint);
        const int iconSpace = 36;
        var available = width - 2 * inset - iconSpace;
        if (value != null)
        {
            var detail = new ImageText(value, font, paint);
            var detailWidth = Math.Min(detail.Width, available * .62f);
            text.Draw(canvas, inset + iconSpace, y, available - detailWidth - 10, 22);
            detail.Draw(canvas, width - inset - detailWidth, y, detailWidth, 22);
            return inset;
        }
        var length = Math.Min(text.Width, available);
        var x = (width - length - iconSpace) / 2;
        text.Draw(canvas, x + iconSpace, y, length, 26, true);
        return x;
    }
}
