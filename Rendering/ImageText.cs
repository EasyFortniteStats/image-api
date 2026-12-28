using System.Globalization;
using SkiaSharp;
using Topten.RichTextKit;

namespace EasyFortniteStats_ImageApi;

// Measure the same ink that will be painted, including the overhang of italic titles.
internal readonly struct ImageText
{
    private sealed class GameFont(SKTypeface face) : FontMapper
    {
        public override SKTypeface TypefaceFromStyle(IStyle style, bool ignoreFontVariants) => face;
    }

    private readonly string _value;
    private readonly SKFont _font;
    private readonly SKPaint _paint;
    private readonly TextBlock? _shaped;
    private readonly SKRect _bounds;

    public ImageText(string value, SKFont font, SKPaint paint)
    {
        _value = value.ReplaceLineEndings(" ").Trim();
        _font = font;
        _paint = paint;
        // Keep the many short Latin labels on a locker page on Skia's fast path.
        if (!_value.AsSpan().ContainsAnyExceptInRange(' ', '~'))
        {
            font.MeasureText(_value, out _bounds, paint);
            return;
        }

        _shaped = new TextBlock { FontMapper = new GameFont(font.Typeface) };
        _shaped.AddText(_value.Normalize(), new Style { FontSize = font.Size, TextColor = paint.Color });
        var extra = _shaped.MeasuredOverhang;
        _bounds = new SKRect(-extra.Left, -extra.Top, _shaped.MeasuredWidth + extra.Right,
            _shaped.MeasuredHeight + extra.Bottom);
    }

    public float Width => _bounds.Width;

    public float Draw(SKCanvas canvas, float x, float centerY, float width, float height, bool centered = false)
    {
        if (_bounds.IsEmpty || width <= 0) return 0;
        var scaleY = Math.Min(1, Math.Min(height / _bounds.Height, width / (Width * .78f)));
        var scaleX = Math.Min(scaleY, width / Width);
        if (centered) x += (width - Width * scaleX) / 2;
        canvas.Save();
        canvas.Translate(x, centerY);
        canvas.Scale(scaleX, scaleY);
        if (_shaped == null)
            canvas.DrawText(_value, -_bounds.Left, -_bounds.MidY, SKTextAlign.Left, _font, _paint);
        else
            _shaped.Paint(canvas, new SKPoint(-_bounds.Left, -_bounds.MidY));
        canvas.Restore();
        return Width * scaleX;
    }

    public (ImageText? First, ImageText Last) WrapTitle(float width)
    {
        if (Width <= width * 1.22f) return (null, this);

        // Balance the two lines at a nearby word break. A long unbroken name
        // can split between graphemes, never inside an emoji or combining mark.
        var starts = StringInfo.ParseCombiningCharacters(_value);
        if (starts.Length < 2) return (null, this);
        var middle = starts.Length / 2;
        var split = starts[middle];
        for (var i = 0; i <= starts.Length / 4; i++)
        {
            if (CanBreak(_value, starts[middle - i]))
            {
                split = starts[middle - i];
                break;
            }
            if (CanBreak(_value, starts[middle + i]))
            {
                split = starts[middle + i];
                break;
            }
        }
        return (new ImageText(_value[..split], _font, _paint), new ImageText(_value[split..], _font, _paint));

        static bool CanBreak(string title, int index) =>
            char.IsWhiteSpace(title[index]) || (index > 0 && title[index - 1] == '-');
    }
}
