using EasyFortniteStats_ImageApi.Models;
using SkiaSharp;

namespace EasyFortniteStats_ImageApi;

internal sealed class ShopCanvas(SKCanvas canvas, SharedAssets assets)
{
    private static readonly SKColor Mint = new(115, 255, 207);
    private SKTypeface _display = null!;
    private SKTypeface _medium = null!;
    private SKTypeface _bold = null!;
    private SKBitmap _vbucks = null!;

    internal async Task Draw(ShopImageRequest request, ShopGrid grid, ShopRenderer.Artwork[] art,
        FileInfo? background, bool opaque, CancellationToken token)
    {
        _display = await assets.DisplayFont();
        _medium = await assets.MediumFont();
        _bold = await assets.BoldFont();
        _vbucks = (await assets.GetBitmap("Assets/Images/Shop/vbucks_icon.png"))!;

        Background(grid, background, opaque, request.Background.IsSection);
        if (request is Models.Shop shop)
            Header(shop, grid.Width);
        else if (!string.IsNullOrWhiteSpace(grid.Heading))
            Heading(grid.Heading, ShopGrid.Inset, 60, 55, grid.Width - 2 * ShopGrid.Inset);

        foreach (var label in grid.Labels)
            Heading(label.Text, label.X, label.Y + 18, 40, label.Width);

        for (var i = 0; i < grid.Cards.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            var card = grid.Cards[i];
            var owned = request.OwnedOfferIds?.Contains(card.Entry.Id) == true;
            canvas.Save();
            canvas.Translate(card.X, card.Y);
            if (owned)
            {
                using var outline = new SKPaint { Color = Mint, IsAntialias = true };
                const int radius = ShopArtwork.Radius + 3;
                canvas.DrawRoundRect(-3, -3, card.Width + 6, card.Height + 6, radius, radius, outline);
            }
            using var image = SKImage.FromPixelCopy(
                new SKImageInfo(card.Width, card.Height + ShopArtwork.Overhang), art[i].Pixels);
            canvas.DrawImage(image, 0, -ShopArtwork.Overhang, ImageUtils.Resize);
            Details(card, owned, request.OwnedLabel);
            canvas.Restore();
        }

        await ImageBranding.DrawFooter(canvas, assets, grid.Width, grid.Height);
    }

    private void Background(ShopGrid grid, FileInfo? file, bool opaque, bool sectionArt)
    {
        var bounds = SKRect.Create(grid.Width, grid.Height);
        canvas.Clear();
        if (!opaque)
        {
            using var mask = new SKRoundRect(bounds, 36);
            canvas.ClipRoundRect(mask, antialias: true);
        }
        ImageBranding.DrawBackground(canvas, grid.Width, grid.Height);
        if (file is not { Exists: true })
            return;

        try
        {
            using var stream = file.OpenRead();
            using var image = ShopRenderer.Decode(stream);
            if (image == null)
                return;
            var scale = Math.Max(bounds.Width / image.Width, bounds.Height / image.Height);
            var width = image.Width * scale;
            var height = image.Height * scale;
            canvas.DrawBitmap(image, SKRect.Create(bounds.MidX - width / 2, bounds.MidY - height / 2, width, height),
                ImageUtils.Resize);
            // Epic's artwork already sits behind white text. Keep stronger shading for arbitrary uploads.
            using var paint = new SKPaintSafe();
            paint.Shader = SKShader.CreateLinearGradient(new(0, 0), new(0, bounds.Height),
                sectionArt
                    ? [new SKColor(4, 14, 42, 115), new SKColor(4, 14, 42, 48)]
                    : [new SKColor(4, 14, 42, 155), new SKColor(4, 14, 42, 76)],
                SKShaderTileMode.Clamp);
            canvas.DrawRect(bounds, paint);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The bot may have removed the background since the request was sent.
        }
    }

    private void Header(Models.Shop shop, int width)
    {
        const int x = ShopGrid.Margin;
        var available = width - 2 * x;
        var height = ShopGrid.HeaderHeight(width);
        float titleWidth = available;
        if (shop.CreatorCode?.Trim() is { Length: > 0 } value &&
            shop.CreatorCodeTitle?.Trim() is { Length: > 0 } label)
        {
            titleWidth = available * .52f;
            CreatorCode(label.ToUpperInvariant(), value, width - x, available * .36f, height);
        }

        Heading(shop.Title, x, height * .38f, height * .52f, titleWidth);
        using var paint = White();
        using var date = new SKFont(_medium, height * .18f);
        Fit(date, shop.Date, titleWidth);
        canvas.DrawAlignedText(shop.Date, new SKPoint(x, height * .76f), date, paint,
            verticalAlignment: VerticalTextAlignment.Center);
    }

    private void CreatorCode(string label, string value, float right, float width, float header)
    {
        // Keep the badge compact even on a shop with only one column.
        var height = Math.Min(header, width * .30f);
        var top = (header - height) / 2;

        // The localized label and the code have independent font sizes.
        using var code = new SKFont(_display, height * .33f);
        var inset = Math.Min(height * .13f, width * .055f);
        Fit(code, value, width - 2 * inset);
        var boxWidth = Math.Min(width, Math.Max(height * 2, code.MeasureText(value) + 2 * inset));
        var box = SKRect.Create(right - boxWidth, top + height * .41f, boxWidth, height * .40f);

        using var paint = White();
        using var title = new SKFont(_bold, height * .20f);
        using var ad = new SKFont(_bold, height * .18f);
        var adWidth = ad.MeasureText("#AD") + height * .10f;
        var gap = height * .065f;
        Fit(title, label, box.Width - adWidth - gap);
        var labelWidth = title.MeasureText(label);
        var left = box.MidX - (labelWidth + gap + adWidth) / 2;
        var center = top + height * .26f;
        canvas.DrawAlignedText(label, new SKPoint(left, center), title, paint,
            verticalAlignment: VerticalTextAlignment.Center);
        var tag = SKRect.Create(left + labelWidth + gap, center - height * .11f, adWidth, height * .22f);
        paint.Color = new SKColor(213, 6, 90);
        canvas.DrawRoundRect(tag, height * .03f, height * .03f, paint);
        paint.Color = SKColors.White;
        canvas.DrawAlignedText("#AD", tag, ad, paint, SKTextAlign.Center, VerticalTextAlignment.Center);

        paint.Color = new SKColor(255, 227, 67);
        canvas.DrawRoundRect(box, height * .06f, height * .06f, paint);
        paint.Color = new SKColor(8, 24, 64);
        canvas.DrawAlignedText(value, box, code, paint, SKTextAlign.Center, VerticalTextAlignment.Center);
    }

    private void Heading(string label, float x, float center, float size, float width)
    {
        var title = label.Trim().ToUpperInvariant();
        using var font = new SKFont(_display, size);
        using var paint = White();
        Fit(font, title, width - 8);
        canvas.DrawAlignedText(title, new SKPoint(x, center), font, paint, verticalAlignment: VerticalTextAlignment.Center);
    }

    private void Details(ShopGrid.Card card, bool owned, string? ownedLabel)
    {
        const int x = 15;
        var entry = card.Entry;
        var maxWidth = card.Width - x * 2;
        var bottom = card.Height;
        using var paint = White();
        using var name = new SKFont(_medium, 25);
        var (first, last) = new ImageText(entry.Name, name, paint).WrapTitle(maxWidth);
        var nameY = bottom - (first == null ? 50 : 78);
        first?.Draw(canvas, x, nameY - 9, maxWidth, name.Size);
        last.Draw(canvas, x, bottom - 59, maxWidth, name.Size);

        if (owned)
        {
            Owned(card, string.IsNullOrWhiteSpace(ownedLabel) ? "Owned" : ownedLabel);
        }
        else
        {
            if (entry.Banner != null)
                Banner(entry.Banner, x, nameY - 55, maxWidth);
            Price(entry, x, bottom - 25, maxWidth);
        }

        if (entry.IsSpecial)
        {
            using var plus = new SKFont(_bold, 32);
            canvas.DrawAlignedText("+", new SKPoint(card.Width - x, bottom - 24), plus, paint,
                SKTextAlign.Right, VerticalTextAlignment.Center);
        }
    }

    private void Price(ShopEntry entry, int x, int center, int width)
    {
        using var price = new SKFont(_medium, 21);
        using var paint = White();
        var discount = entry.RegularPrice != entry.FinalPrice;
        var textWidth = width - 28 - (entry.IsSpecial ? 28 : 0);
        Fit(price, discount ? entry.FinalPrice + "  " + entry.RegularPrice : entry.FinalPrice, textWidth);
        canvas.DrawBitmap(_vbucks, x, center - _vbucks.Height / 2f, ImageUtils.Resize);
        x += 28;
        var baseline = center + price.Size * .36f;
        canvas.DrawText(entry.FinalPrice, x, baseline, SKTextAlign.Left, price, paint);
        if (!discount)
            return;
        var oldX = x + price.MeasureText(entry.FinalPrice) + 10;
        paint.Color = SKColors.White.WithAlpha(175);
        canvas.DrawText(entry.RegularPrice, oldX, baseline, SKTextAlign.Left, price, paint);
        paint.StrokeWidth = 2;
        canvas.DrawLine(oldX - 2, center + 2, oldX + price.MeasureText(entry.RegularPrice) + 2, center - 2, paint);
    }

    private void Owned(ShopGrid.Card card, string label)
    {
        using var accent = new SKPaint { Color = Mint, IsAntialias = true, StrokeWidth = 3 };
        var y = card.Height - 25;
        canvas.DrawCircle(26, y, 11, accent);
        accent.Color = new SKColor(7, 45, 59);
        accent.StrokeCap = SKStrokeCap.Round;
        canvas.DrawLine(21, y, 25, y + 4, accent);
        canvas.DrawLine(25, y + 4, 31, y - 4, accent);
        using var text = new SKFont(_bold, 21);
        accent.Color = Mint;
        var value = label.ToUpperInvariant();
        Fit(text, value, card.Width - 86);
        canvas.DrawAlignedText(value, new SKPoint(44, y), text, accent, verticalAlignment: VerticalTextAlignment.Center);
    }

    private void Banner(ShopEntryBanner banner, float x, float y, int width)
    {
        using var font = new SKFont(_display, 16);
        using var paint = White();
        var label = Ellipsis(font, banner.Text.ToUpperInvariant(), width - 24);
        var length = font.MeasureText(label) + 18;
        paint.Color = ShopArtwork.Color(banner.Colors[0], SKColors.White);
        canvas.Save();
        canvas.Translate(x + 5, y);
        canvas.Skew(-.19f, 0);
        canvas.DrawRoundRect(0, 0, length, 26, 6, 6, paint);
        canvas.Restore();
        paint.Color = ShopArtwork.Color(banner.Colors[1], SKColors.Black);
        canvas.DrawAlignedText(label, new SKPoint(x + 2 + length / 2, y + 13), font, paint,
            SKTextAlign.Center, VerticalTextAlignment.Center);
    }

    private static SKPaint White() => new() { IsAntialias = true, Color = SKColors.White };

    private static void Fit(SKFont font, string text, float width)
    {
        var measured = font.MeasureText(text);
        if (measured > width)
            font.Size *= width / measured;
    }

    private static string Ellipsis(SKFont font, string value, float width)
    {
        if (font.MeasureText(value) <= width)
            return value;
        var length = font.BreakText(value, Math.Max(0, width - font.MeasureText("…")));
        return value[..length].TrimEnd() + "…";
    }
}
