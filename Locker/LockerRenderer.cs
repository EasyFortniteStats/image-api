using EasyFortniteStats_ImageApi.Models;
using SkiaSharp;
using static EasyFortniteStats_ImageApi.ImageBranding;

namespace EasyFortniteStats_ImageApi;

internal sealed class LockerRenderer(SKCanvas canvas, LockerGrid grid, SKTypeface display, SKTypeface body)
    : IDisposable
{
    private static readonly SKColor Ice = new(189, 225, 255);
    private readonly SKPaint _fill = new() { IsAntialias = true };
    private readonly SKPaint _text = new() { IsAntialias = true };
    private readonly SKRoundRect _clip = new(SKRect.Create(grid.Card.Width, grid.Card.Height), CardRadius);
    private static readonly SKSamplingOptions Linear = new(SKFilterMode.Linear);
    private readonly SKPaint _symbol = new() { IsAntialias = true };
    private readonly SKFont _title = new(display, grid.WideCards ? 36 : 27);
    private readonly SKFont _description = new(body, grid.WideCards ? 17 : grid.PortraitLabelSize);
    private readonly SKFont _source = new(body, grid.WideCards ? 22 : grid.PortraitLabelSize);

    public static async Task Draw(SKBitmap bitmap, LockerGrid grid, Locker locker, SharedAssets assets,
        LockerArtwork artwork, CancellationToken token)
    {
        using var canvas = new SKCanvas(bitmap);
        canvas.Scale((float)bitmap.Width / grid.Width, (float)bitmap.Height / grid.Height);
        using var renderer = new LockerRenderer(canvas, grid,
            await assets.DisplayFont(), await assets.MediumFont());
        await renderer.DrawFrame(locker, assets);

        await renderer.DrawCards(locker, assets, artwork, 0, grid.Count, token);
    }

    private async Task DrawCards(Locker locker, SharedAssets assets, LockerArtwork artwork,
        int first, int end, CancellationToken token, bool sample = false)
    {
        var options = new ParallelOptions
        {
            MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount, 8, 16),
            CancellationToken = token
        };
        // Workers only own one decoded icon each. The shared canvas is serial,
        // and placement depends on the input index, never the download order.
        await Parallel.ForAsync(first, end, options, async (index, ct) =>
        {
            // Spread the quality sample across the inventory, including different item categories.
            var itemIndex = sample ? (int)((index + .5) * grid.Count / grid.Columns) : index;
            var item = locker.Items[itemIndex];
            using var icon = await artwork.Load(item, ct);
            var background = await assets.GetBitmap($"Assets/Images/Locker/RarityBackgrounds/{item.Rarity}.png");
            var source = assets.GetLockerIcon(item.SourceType);
            var marker = item.Marker is "og" or "exclusive" or "unique"
                ? await assets.GetBitmap($"Assets/Images/Locker/Markers/{item.Marker}.png")
                : null;
            ct.ThrowIfCancellationRequested();
            lock (canvas)
            {
                DrawCard(index, item, icon, background, source, marker);
            }
        });
    }

    public static async Task<SKData?> DrawExport(Stream output, bool preview, LockerGrid grid, Locker locker,
        SharedAssets assets, LockerArtwork artwork, CancellationToken token)
    {
        var info = grid.ImageInfo();
        var scaleX = (float)info.Width / grid.Width;
        var scaleY = (float)info.Height / grid.Height;
        var cardHeight = (int)Math.Ceiling(grid.Card.Height * scaleY);
        const int rows = LockerJpegWriter.StripHeight;
        // A card can extend below the strip. Keep the overflow instead of decoding it again.
        using var buffer = new SKBitmap(info.WithSize(info.Width, rows + cardHeight));
        using var canvas = new SKCanvas(buffer);
        using var renderer = new LockerRenderer(canvas, grid,
            await assets.DisplayFont(), await assets.MediumFont());
        var quality = 100;
        if (LockerEncoder.NeedsExportSample(info))
        {
            canvas.Save();
            canvas.Scale(scaleX, scaleY);
            canvas.Translate(0, -grid.Header);
            ImageBranding.DrawBackground(canvas, grid.Width, grid.Height);
            await renderer.DrawCards(locker, assets, artwork, 0, grid.Columns, token, sample: true);
            canvas.Restore();
            using var sample = Subset(buffer, cardHeight);
            quality = LockerEncoder.ExportQuality(sample, grid, token);
        }

        var divisor = LockerEncoder.PreviewDivisor(info);
        using var reduced = preview ? new SKBitmap(info.WithSize(info.Width / divisor, info.Height / divisor)) : null;
        using var thumbnail = reduced == null ? null : new SKCanvas(reduced);
        var jpeg = new LockerJpegWriter(output, info, quality);
        var first = 0;
        for (var top = 0; top < info.Height; top += rows)
        {
            token.ThrowIfCancellationRequested();
            var end = first;
            while (end < grid.Count && grid.Position(end).Y * scaleY < top + rows)
                end = Math.Min(grid.Count, end + grid.Columns);

            canvas.ResetMatrix();
            canvas.Translate(0, -top);
            canvas.Scale(scaleX, scaleY);

            // The previous strip already painted the first cardHeight scanlines.
            canvas.Save();
            if (top != 0)
                canvas.ClipRect(SKRect.Create(0, (top + cardHeight) / scaleY, grid.Width, rows / scaleY));
            var clip = canvas.LocalClipBounds;
            if (clip.Top < grid.Header || clip.Bottom >= grid.Height - grid.Footer)
                await renderer.DrawFrame(locker, assets);
            else
                ImageBranding.DrawBackground(canvas, grid.Width, grid.Height);
            canvas.Restore();

            await renderer.DrawCards(locker, assets, artwork, first, end, token);
            first = end;

            using var strip = Subset(buffer, Math.Min(rows, info.Height - top));
            jpeg.Write(strip, top);
            thumbnail?.DrawBitmap(strip, SKRect.Create(0, top / divisor, info.Width / divisor, strip.Height / divisor),
                ImageUtils.Resize);
            if (top + rows < info.Height)
            {
                buffer.GetPixelSpan()[(rows * buffer.RowBytes)..].CopyTo(buffer.GetPixelSpan());
                buffer.NotifyPixelsChanged();
            }
        }
        await output.FlushAsync(token);
        output.Position = 0;
        return reduced == null ? null : LockerEncoder.Preview(reduced, info, token);
    }

    private static SKBitmap Subset(SKBitmap buffer, int height)
    {
        var strip = new SKBitmap();
        if (buffer.ExtractSubset(strip, SKRectI.Create(buffer.Width, height))) return strip;
        strip.Dispose();
        throw new InvalidOperationException("Could not read locker rows.");
    }

    private async Task DrawFrame(Locker locker, SharedAssets assets)
    {
        var w = grid.Width;
        var h = grid.Height;
        var header = grid.Header;
        DrawBackground(canvas, w, h);

        var center = header / 2f;
        var margin = grid.Margin;
        var badge = header * .57f;
        var lockerIcon = await assets.GetBitmap("Assets/Images/Locker/Icon.png");
        using var filter = SKColorFilter.CreateBlendMode(Ink, SKBlendMode.SrcIn);
        canvas.Save();
        canvas.Translate(margin + badge * .13f, center);
        canvas.Skew(-.18f, 0);
        _fill.Color = Gold;
        DrawBadge(canvas, SKRect.Create(0, -badge / 2, badge, badge), _fill);
        canvas.Restore();
        _symbol.ColorFilter = filter;
        Icon(lockerIcon, margin + badge * .63f, center, badge * .76f);
        _symbol.ColorFilter = null;

        var start = margin + badge * 1.5f;
        await DrawIdentity(canvas, assets, locker.PlayerName, locker.UserName,
            start, center, w - start - margin, header * .52f);
        await DrawFooter(canvas, assets, w, h);
    }

    private void DrawCard(int index, LockerItem item, SKBitmap? icon, SKBitmap? background, SKBitmap? source,
        SKBitmap? marker)
    {
        var accent = SKColor.TryParse(item.RarityColor, out var color) ? color : Ice;
        canvas.Save();
        canvas.Translate(grid.Position(index));
        canvas.ClipRoundRect(_clip, antialias: true);
        if (background is null) Rect(0, 0, 256, 256, Ink);
        else canvas.DrawBitmap(background, 0, 0, Linear);

        var wide = grid.WideCards;
        var hasSource = source != null || !string.IsNullOrWhiteSpace(item.Source);
        var left = wide ? 262 : 10;
        var width = wide ? 202 : 236;
        _text.Color = SKColors.White;
        var (first, last) = new ImageText(item.Name, _title, _text).WrapTitle(width);
        var extra = first != null && !wide ? 23 : 0;
        DrawArtwork(icon, extra);
        // Keep account-specific markers out of the shared artwork cache.
        if (marker != null)
            canvas.DrawBitmap(marker, SKRect.Create(10, 10, 40f * marker.Width / marker.Height, 40), Linear);

        canvas.Save();
        if (wide)
        {
            canvas.Skew(-.095f, 0);
            Rect(248, 0, 280, 244, accent);
            Rect(254, 0, 280, 244, Ink);
        }
        else
        {
            canvas.Skew(0, -.04f);
            // The card clip trims both skewed rectangles at the bottom.
            Rect(0, 228 - extra, 256, grid.Card.Height, accent);
            Rect(0, 234 - extra, 256, grid.Card.Height, Ink);
        }
        canvas.Restore();

        var (y, descriptionOffset, barHeight) = (wide, grid.FullResolution) switch
        {
            (true, _) => (hasSource ? 87 : 115, 34, 0),
            (false, true) => (hasSource ? 250 : 265, 28, 32),
            _ => (hasSource ? 250 : 258, 23, 22)
        };
        var line = first == null ? _title.Size : wide ? 31 : 22;
        first?.Draw(canvas, left, y - line - 2, width, line, !wide);
        last.Draw(canvas, left, y, width, line, !wide);
        _text.Color = accent;
        new ImageText(item.Description, _description, _text)
            .Draw(canvas, left, y + descriptionOffset, width, _description.Size, !wide);
        if (hasSource)
        {
            if (wide) Rect(262, 145, 202, 1, Ice.WithAlpha(70));
            else Rect(0, grid.Card.Height - barHeight, 256, barHeight, SKColors.White.WithAlpha(18));
            DrawSource(item.Source, source, left, wide ? 175 : grid.Card.Height - barHeight / 2f, width);
        }
        canvas.Restore();
    }

    private void DrawArtwork(SKBitmap? icon, int extra)
    {
        if (icon is null)
        {
            using var font = new SKFont(display, 140);
            new ImageText("?", font, _text).Draw(canvas, 0, 116 - extra / 2f, 256, 140, true);
            return;
        }

        // Portraits run off the lower edge. Float isolated equipment and
        // emotes inside the stripe, without depending on localized type names.
        if (icon.GetPixel(128, 255).Alpha > 0)
            canvas.DrawBitmap(icon, 0, 0, Linear);
        else
            canvas.DrawBitmap(icon, grid.WideCards ? SKRect.Create(8, 10, 224, 224)
                : SKRect.Create(19 + extra / 2f, 2, 218 - extra, 218 - extra), Linear);
    }

    private void DrawSource(string value, SKBitmap? icon, float x, float y, float width)
    {
        _text.Color = SKColors.White;
        var text = new ImageText(value, _source, _text);
        var size = _source.Size;
        var gap = icon is null ? 0 : size * 1.52f;
        var length = Math.Min(width - gap, text.Width);
        if (!grid.WideCards) x += (width - length - gap) / 2;
        if (icon != null) canvas.DrawBitmap(icon, SKRect.Create(x, y - size * .6f, size * 1.2f, size * 1.2f), Linear);
        text.Draw(canvas, x + gap, y, length, size);
    }

    private void Rect(float x, float y, float width, float height, SKColor color)
    {
        _fill.Color = color;
        canvas.DrawRect(x, y, width, height, _fill);
    }

    private void Icon(SKBitmap? image, float x, float y, float width)
    {
        if (image is null) return;
        var height = image.Height * width / image.Width;
        canvas.DrawBitmap(image, SKRect.Create(x - width / 2, y - height / 2, width, height), ImageUtils.Logo, _symbol);
    }

    public void Dispose()
    {
        _title.Dispose();
        _description.Dispose();
        _source.Dispose();
        _clip.Dispose();
        _symbol.Dispose();
        _text.Dispose();
        _fill.Dispose();
    }
}
