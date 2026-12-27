using SkiaSharp;

namespace EasyFortniteStats_ImageApi;

internal static class ShopArtwork
{
    internal const int Overhang = 24;

    // Only artwork and its gradients live here. Prices, promotions and ownership are request-specific.
    internal static byte[] Draw(ShopGrid.Card card, SKBitmap? image, bool fallback)
    {
        var entry = card.Entry;
        var width = card.Width;
        var height = card.Height;
        var rect = SKRect.Create(width, height);
        using var bitmap = new SKBitmap(width, height + Overhang);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear();
        canvas.Translate(0, Overhang);
        using var corners = new SKRoundRect(rect, ImageBranding.CardRadius);
        using var fill = new SKPaintSafe { IsAntialias = true };
        var colors = entry.BackgroundColors;
        var blue = new SKColor(52, 136, 217);
        if (colors is { Length: 1 })
            fill.Color = Color(colors[0], blue);
        else if (colors is { Length: >= 2 })
        {
            // The feed supplies top, bottom, then optional middle.
            var start = Color(colors[0], blue);
            var end = Color(colors[1], blue);
            fill.Shader = SKShader.CreateLinearGradient(new(0, 0), new(0, height),
                colors.Length == 2 ? [start, end] : [start, Color(colors[2], blue), end], SKShaderTileMode.Clamp);
        }
        else
            fill.Shader = SKShader.CreateRadialGradient(new(rect.MidX, rect.MidY), Math.Max(width, height) * .6f,
                [new SKColor(129, 207, 250), blue], SKShaderTileMode.Clamp);
        canvas.DrawRoundRect(corners, fill);

        var fadeEnd = (float)height;
        if (image != null)
        {
            using var paint = new SKPaint { IsAntialias = true };
            canvas.Save();
            if (entry.ImageType == "track" && fallback)
            {
                var size = Math.Min(width - 20, height - 90);
                var cover = SKRect.Create((width - size) / 2f, 10, size, size);
                using var mask = new SKRoundRect(cover, 10);
                canvas.ClipRoundRect(mask, antialias: true);
                canvas.DrawBitmap(image, cover, ImageUtils.Resize, paint);
            }
            else
            {
                var (destination, overhang) = Placement(card, image, fallback);
                if (overhang)
                {
                    const int radius = ImageBranding.CardRadius;
                    using var mask = new SKRoundRect(new SKRect(0, -Overhang - radius, width, height), radius);
                    canvas.ClipRoundRect(mask, antialias: true);
                }
                else
                    canvas.ClipRoundRect(corners, antialias: true);

                if (!fallback && entry.Size >= 1)
                    fadeEnd = Math.Clamp(destination.Bottom, height - 60, height);
                canvas.DrawBitmap(image, destination, ImageUtils.Resize, paint);
            }
            canvas.Restore();
        }

        var shade = Color(entry.TextBackgroundColor, ImageBranding.Ink);
        // Some offers supply the same pastel for every stop, including the text backdrop.
        var brightness = .2126f * shade.Red + .7152f * shade.Green + .0722f * shade.Blue;
        if (brightness > 68)
        {
            var factor = 68 / brightness;
            shade = new SKColor((byte)(shade.Red * factor), (byte)(shade.Green * factor), (byte)(shade.Blue * factor));
        }
        using var shadow = new SKPaintSafe { IsAntialias = true };
        shadow.Shader = SKShader.CreateLinearGradient(new(0, fadeEnd), new(0, height - 146),
            [shade, shade.WithAlpha(205), shade.WithAlpha(0)], [0, .42f, 1], SKShaderTileMode.Clamp);
        canvas.DrawRoundRect(corners, shadow);
        return bitmap.GetPixelSpan().ToArray();
    }

    private static (SKRect Destination, bool Overhang) Placement(ShopGrid.Card card, SKBitmap image, bool fallback)
    {
        var width = card.Width;
        var height = card.Height;
        var entry = card.Entry;
        if (fallback || entry.Size == .5f)
        {
            var scale = Math.Min((float)width / image.Width, (height - 60f) / image.Height);
            return (SKRect.Create((width - image.Width * scale) / 2, (height - 60 - image.Height * scale) / 2,
                image.Width * scale, image.Height * scale), false);
        }

        var car = entry.ImageType == "car-bundle";
        if (car || image.GetPixel(0, 0).Alpha >= 192 || image.GetPixel(image.Width - 1, 0).Alpha >= 192)
        {
            var cover = Math.Max((float)width / image.Width, (float)height / image.Height);
            var w = image.Width * cover;
            var h = image.Height * cover;
            return (SKRect.Create((width - w) / 2, car ? (height - h) / 2 : 0, w, h), false);
        }

        var (bounds, backdrop) = Inspect(image);
        var legacy = entry.ImageType is null or "default";
        var portrait = entry.ImageType == "outfit" || legacy && entry.Size == 1 && bounds.Bottom == 1;
        var bundle = entry.ImageType == "bundle" || legacy && entry.Size >= 2;

        // The shop frames the original square, including its authored padding. Cropping to the
        // silhouette first makes related offers jump in scale as poses or background logos vary.
        var (size, top, overhang) = entry.Size switch
        {
            4 => (.88f * width, -.25f * height, true),
            3 => (.90f * width, -.29f * height, true),
            2 when entry.ImageType == "outfit" && bounds.Bottom == 1 => (1.25f * width, -.19f * height, true),
            2 when portrait || bundle => (1.09f * width, -.12f * height, true),
            1 when portrait && backdrop => (1.60f * height, -.025f * height, false),
            1 when portrait || bundle => (1.18f * height, -.12f * height, true),
            _ => entry.ImageType switch
            {
                "emote" => (.70f * height, .03f * height, false),
                "sidekick" => (.88f * height, 0f, false),
                "shoe" => (.80f * height, .02f * height, false),
                "pickaxe" => (.88f * height, -.18f * height, true),
                "wrap" => (.82f * height, -.14f * height, false),
                _ => (.78f * height, .03f * height, false)
            }
        };

        var scaleToFit = size / Math.Max(image.Width, image.Height);
        // Keep the outside items of a group and the tips of weapons in frame. Only a
        // portrait may intentionally crop at the sides, even on a single-column card.
        if (!portrait)
            scaleToFit = Math.Min(scaleToFit, (width - 16) / (image.Width * bounds.Width));
        if (entry.ImageType == "sidekick")
            scaleToFit = Math.Min(scaleToFit, (height - 110) / (image.Height * bounds.Height));
        var scaledWidth = image.Width * scaleToFit;
        var scaledHeight = image.Height * scaleToFit;
        var left = (width - scaledWidth) / 2;
        if (!portrait)
            left = Math.Clamp(left, 6 - bounds.Left * scaledWidth, width - 6 - bounds.Right * scaledWidth);
        if (!portrait && !bundle && entry.Size <= 2)
        {
            // Some equipment has most of its padding on just one side of the canvas.
            top = entry.ImageType == "sidekick"
                ? (height - 90) / 2f - bounds.MidY * scaledHeight
                : Math.Max(top, height * .30f - bounds.MidY * scaledHeight);
            if (!overhang)
                top = Math.Max(top, 6 - bounds.Top * scaledHeight);
        }
        if (overhang)
        {
            // Never cut a head off at the edge of the reserved space, or expose a flat source edge.
            overhang = bounds.Top > 0 && bounds.Top * scaledHeight + top < 0;
            top = bounds.Top == 0 ? 0 : Math.Max(top, 4 - Overhang - bounds.Top * scaledHeight);
        }
        return (SKRect.Create(left, top, scaledWidth, scaledHeight), overhang);
    }

    private static (SKRect Bounds, bool Backdrop) Inspect(SKBitmap image)
    {
        // Sample a small alpha mask once per cache miss instead of scanning a multi-megapixel source.
        const int size = 96;
        using var sample = image.Resize(new SKImageInfo(size, size, SKColorType.Rgba8888),
            new SKSamplingOptions(SKFilterMode.Linear));
        var pixels = sample.GetPixelSpan();
        int left = size, top = size, right = 0, bottom = 0, translucent = 0;
        var solidBase = false;
        const int band = size / 5;
        for (var y = 0; y < size; y++)
        for (var x = 0; x < size; x++)
        {
            var alpha = pixels[(y * size + x) * 4 + 3];
            if (y < band && alpha is >= 32 and < 192)
                translucent++;
            if (y == size - 1 && alpha >= 192)
                solidBase = true;
            if (alpha < 32)
                continue;
            left = Math.Min(left, x);
            top = Math.Min(top, y);
            right = Math.Max(right, x + 1);
            bottom = Math.Max(bottom, y + 1);
        }
        if (right <= left || bottom <= top)
            return (SKRect.Create(1, 1), false);
        var bounds = new SKRect((float)left / size, (float)top / size, (float)right / size, (float)bottom / size);
        // A broad translucent design above an opaque portrait belongs inside the rounded card.
        return (bounds, solidBase && translucent > size * band / 10);
    }

    internal static SKColor Color(string? hex, SKColor fallback)
    {
        if (string.IsNullOrWhiteSpace(hex))
            return fallback;
        var value = hex.TrimStart('#');
        if (value.Length == 8)
            value = value[6..] + value[..6]; // RGBA to Skia's ARGB
        return SKColor.TryParse(value, out var color) ? color : fallback;
    }
}
