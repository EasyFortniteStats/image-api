using System.Collections.Concurrent;
using AsyncKeyedLock;
using EasyFortniteStats_ImageApi.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using SkiaSharp;

// ReSharper disable InconsistentNaming
namespace EasyFortniteStats_ImageApi.Controllers;

[ApiController]
[Route("shop")]
public class ShopImageController(
    IMemoryCache cache,
    IHttpClientFactory clientFactory,
    AsyncKeyedLocker<string> namedLock,
    SharedAssets assets,
    ILogger<ShopImageController> logger)
    : ControllerBase
{
    // Constants
    private const int HORIZONTAL_PADDING = 100;
    private const int BOTTOM_PADDING = 100;
    private const int HEADER_HEIGHT = 450;
    private const int COLUMN_SPACE = 100;
    private const int CARDS_PER_SECTION = 4;
    private const int CARD_WIDTH = 256;
    private const int CARD_HEIGHT = 408;
    private const int CARD_SPACE = 24;
    private const int CARD_PADDING = 12;
    private const int SECTION_WIDTH = CARDS_PER_SECTION * CARD_WIDTH + (CARDS_PER_SECTION - 1) * CARD_SPACE;
    private const int SECTION_HEIGHT = CARD_HEIGHT + 57;

    private const float TITLE_FONT_SIZE = 200f;
    private const float DATE_FONT_SIZE = 50f;
    private const float SECTION_NAME_FONT_SIZE = 43f;
    private const float ENTRY_NAME_FONT_SIZE = 27f;
    private const float ENTRY_PRICE_FONT_SIZE = 21f;

    [HttpPost]
    public async Task<IActionResult> Shop([FromBody] Shop shop, [FromQuery] bool? forceNew, CancellationToken cancellationToken)
    {
        logger.LogInformation("Item Shop image request received");
        using var template = await Localize(shop.Sections, shop, $"shop_locale_{shop.GetLocaleTemplateHash()}",
            forceNew == true, cancellationToken);
        using var image = new SKBitmap(template.Info);
        await DrawShopImage(shop, template, image);
        return File(ImageUtils.EncodePng(image).AsStream(true), "image/png");
    }

    [HttpPost("section")]
    public async Task<IActionResult> ShopSection(
        [FromBody] ShopSection section, [FromQuery] string? locale, [FromQuery] bool? isNewShop,
        CancellationToken cancellationToken)
    {
        logger.LogInformation("Item Shop section image request received | Locale = {Locale} | Section = {SectionId}",
            locale, section.Id);
        var key = $"section_locale_{locale ?? "en"}_{section.GetLocaleTemplateHash()}";
        using var image = await Localize([section], null, key, isNewShop == true, cancellationToken);
        return File(ImageUtils.EncodePng(image).AsStream(true), "image/png");
    }

    private async Task<SKBitmap> Localize(ShopSection[] sections, Shop? shop, string key, bool refresh,
        CancellationToken token)
    {
        if (!refresh && CachedBitmap.Get(cache, key) is { } cached) return cached;
        using var held = await namedLock.LockAsync(key, token);
        if (!refresh && CachedBitmap.Get(cache, key) is { } existing) return existing;

        var baseKey = shop is null ? $"section_{sections[0].GetTemplateHash()}" : $"shop_{shop.GetTemplateHash()}";
        using var template = await GetBaseTemplate(sections, shop is null, baseKey, refresh, token);
        var localized = template.Copy();
        try
        {
            await DrawLabels(localized, sections, shop);
            CachedBitmap.Store(cache, key, localized);
            return localized;
        }
        catch
        {
            localized.Dispose();
            throw;
        }
    }

    private async Task<SKBitmap> GetBaseTemplate(ShopSection[] sections, bool singleSection, string key,
        bool refresh, CancellationToken token)
    {
        using var held = await namedLock.LockAsync(key, token);
        if (!refresh && CachedBitmap.Get(cache, key) is { } cached) return cached;

        var layout = GetLayout(sections.Length, singleSection);
        var images = new ConcurrentDictionary<string, SKBitmap>(StringComparer.Ordinal);
        var bitmap = new SKBitmap(layout.Width, layout.Height);
        try
        {
            await PrefetchImages(sections, images, token);
            using (var canvas = new SKCanvas(bitmap))
            {
                foreach (var (section, x, y) in Positions(sections, layout.Rows, singleSection))
                {
                    canvas.Save();
                    canvas.Translate(x, y);
                    canvas.ClipRect(SKRect.Create(SECTION_WIDTH, SECTION_HEIGHT));
                    foreach (var (entry, rect) in Cards(section))
                    {
                        using var card = new SKBitmap((int)rect.Width, (int)rect.Height);
                        await DrawItemCard(card, entry, images[entry.ImageUrl ?? entry.FallbackImageUrl]);
                        card.SetImmutable();
                        using var clip = new SKRoundRect(rect, 20);
                        canvas.Save();
                        canvas.ClipRoundRect(clip, antialias: true);
                        canvas.DrawBitmap(card, rect.Left, rect.Top, SKSamplingOptions.Default);
                        canvas.Restore();
                    }
                    canvas.Restore();
                }
            }

            CachedBitmap.Store(cache, key, bitmap);
            return bitmap;
        }
        catch
        {
            bitmap.Dispose();
            throw;
        }
        finally
        {
            foreach (var image in images.Values)
                image.Dispose();
        }
    }

    private static (int Width, int Height, int Rows) GetLayout(int count, bool singleSection)
    {
        if (singleSection) return (SECTION_WIDTH, SECTION_HEIGHT, 1);

        var best = float.MaxValue;
        (int, int, int) layout = default;
        for (var columns = 2; columns <= 15; columns++)
        {
            var width = HORIZONTAL_PADDING * 2 + columns * SECTION_WIDTH + (columns - 1) * COLUMN_SPACE;
            var rows = (count + columns - 1) / columns;
            var height = HEADER_HEIGHT + rows * SECTION_HEIGHT + (rows - 1) * CARD_SPACE + BOTTOM_PADDING;
            var diff = Math.Abs((float)width / height - 1);
            if (diff >= best) break;
            best = diff;
            layout = (width, height, rows);
        }
        return layout;
    }

    private static IEnumerable<(ShopSection Section, int X, int Y)> Positions(
        ShopSection[] sections, int rows, bool singleSection)
    {
        for (var i = 0; i < sections.Length; i++)
        {
            var x = singleSection ? 0 : HORIZONTAL_PADDING + i / rows * (SECTION_WIDTH + COLUMN_SPACE);
            var y = singleSection ? 0 : HEADER_HEIGHT + i % rows * (SECTION_HEIGHT + CARD_SPACE);
            yield return (sections[i], x, y);
        }
    }

    private static IEnumerable<(ShopEntry Entry, SKRect Rect)> Cards(ShopSection section)
    {
        var position = 0f;
        foreach (var entry in section.Entries)
        {
            if (entry.Size >= 1) position = MathF.Ceiling(position);
            var x = (int)position * (CARD_WIDTH + CARD_SPACE);
            var y = SECTION_HEIGHT - CARD_HEIGHT + (position % 1 == 0 ? 0 : (CARD_HEIGHT + CARD_SPACE) / 2);
            var cells = (int)MathF.Ceiling(entry.Size);
            var width = cells * CARD_WIDTH + (cells - 1) * CARD_SPACE;
            var height = entry.Size % 1 == 0 ? CARD_HEIGHT : (CARD_HEIGHT - CARD_SPACE) / 2;
            yield return (entry, SKRect.Create(x, y, width, height));
            position += entry.Size;
        }
    }

    private async Task PrefetchImages(ShopSection[] sections, ConcurrentDictionary<string, SKBitmap> images,
        CancellationToken cancellationToken)
    {
        var urls = sections.SelectMany(x => x.Entries).Select(x => x.ImageUrl ?? x.FallbackImageUrl).Distinct();
        var options = new ParallelOptions
        {
            MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 2),
            CancellationToken = cancellationToken
        };
        using var client = clientFactory.CreateClient();
        await Parallel.ForEachAsync(urls, options, async (url, token) =>
        {
            var key = $"shop_image_{url}";
            using var held = await namedLock.LockAsync(key, token);
            if (CachedBitmap.Get(cache, key) is { } cached)
            {
                images[url] = cached;
                return;
            }

            try
            {
                var bytes = await client.GetByteArrayAsync(url, token);
                var bitmap = ImageUtils.DecodeArtwork(bytes) ?? throw new InvalidDataException("Invalid shop image.");
                images[url] = bitmap;
                CachedBitmap.Store(cache, key, bitmap);
            }
            catch (Exception error) when (error is HttpRequestException or InvalidDataException ||
                                          error is TaskCanceledException && !token.IsCancellationRequested)
            {
                images[url] = new SKBitmap(1, 1);
            }
        });
    }

    private async Task DrawShopImage(Shop shop, SKBitmap templateBitmap, SKBitmap bitmap)
    {
        var imageInfo = bitmap.Info;
        using var canvas = new SKCanvas(bitmap);

        var backgroundBitmap = await assets.GetBitmap("data/images/{0}", shop.BackgroundImagePath); // don't dispose
        if (backgroundBitmap is null)
        {
            using var paint = new SKPaintSafe();
            paint.IsAntialias = true;
            paint.IsDither = true;
            paint.Shader = SKShader.CreateLinearGradient(
                new SKPoint((float)imageInfo.Width / 2, 0),
                new SKPoint((float)imageInfo.Width / 2, imageInfo.Height),
                [new SKColor(44, 154, 234), new SKColor(14, 53, 147)],
                [0.0f, 1.0f],
                SKShaderTileMode.Repeat);

            canvas.DrawRoundRect(0, 0, imageInfo.Width, imageInfo.Height, 50, 50, paint);
        }
        else
        {
            using var clip = new SKRoundRect(imageInfo.Rect, 50);
            canvas.Save();
            canvas.ClipRoundRect(clip, antialias: true);
            canvas.DrawBitmap(backgroundBitmap, imageInfo.Rect, ImageUtils.Resize);
            canvas.Restore();
        }

        canvas.DrawBitmap(templateBitmap, 0, 0, SKSamplingOptions.Default);

        if (shop is { CreatorCode: not null, CreatorCodeTitle: not null })
        {
            using var font = new SKFont(await assets.GetFont("Assets/Fonts/Fortnite-86Bold.otf"), TITLE_FONT_SIZE);
            var shopTitleWidth = font.MeasureText(shop.Title);
            var maxBoxWidth = imageInfo.Width - 3 * HORIZONTAL_PADDING - shopTitleWidth;
            if (maxBoxWidth > 0)
            {
                using var creatorCodeBoxBitmap =
                    await GenerateCreatorCodeBox(shop.CreatorCodeTitle, shop.CreatorCode, maxBoxWidth);
                canvas.DrawBitmap(creatorCodeBoxBitmap, imageInfo.Width - 100 - creatorCodeBoxBitmap.Width, 100, SKSamplingOptions.Default);
            }

            var adBannerBitmap = await assets.GetBitmap("Assets/Images/Shop/ad_banner.png"); // don't dispose
            canvas.DrawBitmap(adBannerBitmap, imageInfo.Width - 100 - 50 - adBannerBitmap!.Width,
                100 - adBannerBitmap.Height / 2f, SKSamplingOptions.Default);
        }
    }

    private async Task DrawLabels(SKBitmap bitmap, ShopSection[] sections, Shop? shop)
    {
        using var canvas = new SKCanvas(bitmap);
        using var white = new SKPaint { IsAntialias = true, Color = SKColors.White };
        var boldItalic = await assets.GetFont("Assets/Fonts/Fortnite-86BoldItalic.otf");
        if (shop != null)
        {
            using var titleFont = new SKFont(await assets.GetFont("Assets/Fonts/Fortnite-86Bold.otf"), TITLE_FONT_SIZE);
            using var dateFont = new SKFont(boldItalic, DATE_FONT_SIZE);
            var titleWidth = titleFont.MeasureText(shop.Title, out var bounds, white);
            canvas.DrawText(shop.Title, HORIZONTAL_PADDING, 50 - bounds.Top, SKTextAlign.Left, titleFont, white);
            var dateX = HORIZONTAL_PADDING + Math.Max(titleWidth, dateFont.MeasureText(shop.Date, white)) / 2;
            canvas.DrawAlignedText(shop.Date, new SKPoint(dateX, 313), dateFont, white, SKTextAlign.Center);
        }

        using var bannerFont = new SKFont(await assets.GetFont("Assets/Fonts/Fortnite-76BoldItalic.otf"), 17);
        var medium = await assets.GetFont("Assets/Fonts/Fortnite-75Medium.otf");
        using var sectionFont = new SKFont(boldItalic, SECTION_NAME_FONT_SIZE);
        using var nameFont = new SKFont(medium, ENTRY_NAME_FONT_SIZE);
        using var priceFont = new SKFont(medium, ENTRY_PRICE_FONT_SIZE);
        using var oldPricePaint = new SKPaint { IsAntialias = true, StrokeWidth = 2, Color = SKColors.White.WithAlpha(153) };
        var descent = priceFont.Metrics.Descent;
        var layout = GetLayout(sections.Length, shop is null);
        foreach (var (section, x, y) in Positions(sections, layout.Rows, shop is null))
        {
            if (section.Name != null)
                canvas.DrawAlignedText(section.Name, new SKPoint(x, y), sectionFont, white);

            foreach (var (entry, rect) in Cards(section))
            {
                var left = x + rect.Left;
                var bottom = y + rect.Bottom;
                var lines = SplitNameText(entry.Name, (int)rect.Width - 2 * CARD_PADDING, nameFont, white);
                for (var i = 0; i < lines.Length; i++)
                {
                    var anchor = new SKPoint(left + 13, bottom - 72 - (lines.Length - 1 - i) * 33);
                    canvas.DrawAlignedText(lines[i], anchor, nameFont, white);
                }

                var priceX = left + 13 + 22 + 8;
                var baseline = bottom - 8 - descent;
                canvas.DrawText(entry.FinalPrice, priceX, baseline, SKTextAlign.Left, priceFont, white);
                if (entry.FinalPrice != entry.RegularPrice)
                {
                    var oldX = priceX + priceFont.MeasureText(entry.FinalPrice, white) + 9;
                    var width = priceFont.MeasureText(entry.RegularPrice, oldPricePaint);
                    canvas.DrawText(entry.RegularPrice, oldX, baseline, SKTextAlign.Left, priceFont, oldPricePaint);
                    canvas.DrawLine(oldX - 4, baseline - 9, oldX + width + 2, baseline - 6, oldPricePaint);
                }

                if (entry.Banner != null)
                {
                    DrawBanner(canvas, entry.Banner, left + 8, y + rect.Top + 8, rect.Width - 16, bannerFont);
                }
            }
        }
    }

    private async Task<SKBitmap> GenerateCreatorCodeBox(string creatorCodeTitle, string creatorCode, float maxWidth)
    {
        creatorCodeTitle = $" {creatorCodeTitle} · ";
        creatorCode = $"{creatorCode} ";

        using var font = new SKFont(await assets.GetFont("Assets/Fonts/Fortnite-76Bold.otf"), 100);
        using var titlePaint = new SKPaint { IsAntialias = true, Color = SKColors.Black };
        using var codePaint = new SKPaint { IsAntialias = true, Color = new SKColor(178, 165, 255) };
        float Measure() => font.MeasureText(creatorCodeTitle, titlePaint) + font.MeasureText(creatorCode, codePaint);
        var width = Measure();
        while (width > maxWidth && font.Size > 1)
        {
            font.Size--;
            width = Measure();
        }

        var height = font.Size + 50;
        var imageInfo = new SKImageInfo((int)width, (int)height);
        var bitmap = new SKBitmap(imageInfo);
        using var canvas = new SKCanvas(bitmap);

        using var boxPaint = new SKPaint();
        boxPaint.IsAntialias = true;
        boxPaint.Color = SKColors.White;
        boxPaint.Style = SKPaintStyle.Fill;
        canvas.DrawRoundRect(new SKRect(0, 0, imageInfo.Width, imageInfo.Height), 100, 100, boxPaint);

        var y = (imageInfo.Height - font.Spacing) / 2 - font.Metrics.Ascent;

        canvas.DrawText(creatorCodeTitle, 0, y, SKTextAlign.Left, font, titlePaint);
        canvas.DrawText(creatorCode, imageInfo.Width, y, SKTextAlign.Right, font, codePaint);

        return bitmap;
    }

    private static void DrawBanner(SKCanvas canvas, ShopEntryBanner banner, float x, float y, float maxWidth,
        SKFont font)
    {
        using var paint = new SKPaint { IsAntialias = true, Color = SKColor.Parse(banner.Colors[0]) };
        var text = Ellipsize(banner.Text, maxWidth - 26, font, paint);
        font.MeasureText(text, out var bounds, paint);
        canvas.DrawRoundRect(x, y, Math.Min(26 + (int)bounds.Width, maxWidth), 34, 20, 20, paint);
        paint.Color = SKColor.Parse(banner.Colors[1]);
        canvas.DrawText(text, x + 13, y + 17 - bounds.MidY, SKTextAlign.Left, font, paint);
    }

    private async Task DrawItemCard(SKBitmap bitmap, ShopEntry shopEntry, SKBitmap image)
    {
        var imageInfo = bitmap.Info;
        using var canvas = new SKCanvas(bitmap);

        if (shopEntry.BackgroundColors != null)
        {
            using var backgroundGradientPaint = new SKPaintSafe();
            backgroundGradientPaint.IsAntialias = true;
            backgroundGradientPaint.IsDither = true;
            switch (shopEntry.BackgroundColors.Length)
            {
                case 1:
                    backgroundGradientPaint.Color = ImageUtils.ParseColor(shopEntry.BackgroundColors[0]);
                    break;
                case 2:
                    backgroundGradientPaint.Shader = SKShader.CreateLinearGradient(
                        new SKPoint(0, 0),
                        new SKPoint(0, imageInfo.Height),
                        [
                            ImageUtils.ParseColor(shopEntry.BackgroundColors[0]),
                            ImageUtils.ParseColor(shopEntry.BackgroundColors[1])
                        ],
                        [0.0f, 1.0f],
                        SKShaderTileMode.Clamp);
                    break;
                case 3:
                    backgroundGradientPaint.Shader = SKShader.CreateLinearGradient(
                        new SKPoint(0, 0),
                        new SKPoint(0, imageInfo.Height),
                        [
                            ImageUtils.ParseColor(shopEntry.BackgroundColors[0]),
                            ImageUtils.ParseColor(shopEntry.BackgroundColors[2]), // maybe fix this order in payload?
                            ImageUtils.ParseColor(shopEntry.BackgroundColors[1]),
                        ],
                        [0.0f, 0.5f, 1.0f],
                        SKShaderTileMode.Clamp);
                    break;
            }
            canvas.DrawRect(0, 0, imageInfo.Width, imageInfo.Height, backgroundGradientPaint);
        }
        else if (shopEntry.ImageType == "track")
        {
            using var backgroundPaint = new SKPaint();
            backgroundPaint.Color = SKColors.Black.WithAlpha((int)(.3f * 255));
            canvas.DrawRect(0, 0, imageInfo.Width, imageInfo.Height, backgroundPaint);
        }
        else if (shopEntry.ImageUrl == null)
        {
            // Draw radial gradient and paste resizedImageBitmap on it
            using var gradientPaint = new SKPaintSafe();
            gradientPaint.IsAntialias = true;
            gradientPaint.Shader = SKShader.CreateRadialGradient(
                new SKPoint(imageInfo.Rect.MidX, imageInfo.Rect.MidY),
                MathF.Sqrt(MathF.Pow(imageInfo.Rect.MidX, 2) + MathF.Pow(imageInfo.Rect.MidY, 2)),
                [new SKColor(129, 207, 250), new SKColor(52, 136, 217)],
                SKShaderTileMode.Clamp);

            canvas.DrawRect(0, 0, imageInfo.Width, imageInfo.Height, gradientPaint);
        }

        // Scale image down to fit the card
        if (shopEntry is { ImageType: "track", ImageUrl: null })
        {
            var coverRect = SKRect.Create(10, 10, 236, 236);

            using var clip = new SKRoundRect(coverRect, 10);
            canvas.Save();
            canvas.ClipRoundRect(clip, antialias: true);
            canvas.DrawBitmap(image, coverRect, ImageUtils.Resize);
            canvas.Restore();
        }
        else
        {
            var scale = Math.Max(imageInfo.Width / (float)image.Width, imageInfo.Height / (float)image.Height);
            var width = image.Width * scale;
            var height = image.Height * scale;
            var x = (imageInfo.Width - width) / 2;
            var y = shopEntry.ImageType == "car-bundle" ? (imageInfo.Height - height) / 2
                : shopEntry.Size >= 3f ? -height * .08f : 0f;
            canvas.DrawBitmap(image, SKRect.Create(x, y, width, height), ImageUtils.Resize);
        }

        if (shopEntry.TextBackgroundColor != null || shopEntry.ImageType == "track")
        {
            var color = shopEntry.TextBackgroundColor is { } hex
                ? ImageUtils.ParseColor(hex)
                : SKColors.Black.WithAlpha(204);
            var stop = shopEntry.TextBackgroundColor != null ? .7f : .6f;
            using var shadow = new SKPaintSafe { IsAntialias = true, IsDither = true };
            shadow.Shader = SKShader.CreateLinearGradient(
                new SKPoint(imageInfo.Width / 2f, imageInfo.Height),
                new SKPoint(imageInfo.Width / 2f, imageInfo.Height * stop),
                [color, color.WithAlpha(0)], [0, 1], SKShaderTileMode.Clamp);
            canvas.DrawRect(imageInfo.Rect, shadow);
        }

        // Draw V-Bucks icon
        var vbucksBitmap = await assets.GetBitmap("Assets/Images/Shop/vbucks_icon.png"); // don't dispose
        canvas.DrawBitmap(vbucksBitmap, 13, imageInfo.Height - vbucksBitmap!.Height - 11, SKSamplingOptions.Default);

        if (shopEntry.IsSpecial)
        {
            using var paint = new SKPaint { IsAntialias = true, Color = SKColors.White };
            using var font = new SKFont(await assets.GetFont("Assets/Fonts/Fortnite-74Regular.otf"), 35);
            canvas.DrawText("+", imageInfo.Width - 18, imageInfo.Height - font.Metrics.Descent + 3,
                SKTextAlign.Right, font, paint);
        }
    }

    private static string[] SplitNameText(string text, int maxWidth, SKFont font, SKPaint paint)
    {
        var count = font.BreakText(text, maxWidth, paint);
        if (count >= text.Length) return [text];

        var boundary = text.AsSpan(0, count).LastIndexOf(' ');
        if (boundary <= 0) boundary = count;
        return [text[..boundary], Ellipsize(text[boundary..].TrimStart(), maxWidth, font, paint)];
    }

    private static string Ellipsize(string text, float maxWidth, SKFont font, SKPaint paint)
    {
        if (font.MeasureText(text, paint) <= maxWidth) return text;
        const string suffix = "...";
        var count = font.BreakText(text, Math.Max(0, maxWidth - font.MeasureText(suffix, paint)), paint);
        return string.Concat(text.AsSpan(0, count).TrimEnd(), suffix);
    }
}
