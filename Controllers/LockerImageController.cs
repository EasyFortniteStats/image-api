using System.Net;
using AsyncKeyedLock;
using EasyFortniteStats_ImageApi.Models;
using Microsoft.AspNetCore.Mvc;
using SkiaSharp;

// ReSharper disable InconsistentNaming
namespace EasyFortniteStats_ImageApi.Controllers;

[ApiController]
[Route("locker")]
public class AccountImageController(
    IHttpClientFactory clientFactory,
    AsyncKeyedLocker<string> namedLock,
    SharedAssets assets,
    ILogger<AccountImageController> logger)
    : ControllerBase
{
    private const string BASE_ITEM_IMAGE_PATH = "data/images/locker/items";

    private static readonly IReadOnlyList<(int Count, int Quality)> QualityMapping = new List<(int, int)>
    {
        (250, 100),
        (300, 98),
        (325, 98),
        (350, 97),
        (400, 96),
        (425, 95),
        (450, 94),
        (475, 94),
        (500, 93),
    };

    [HttpPost]
    public async Task<IActionResult> Post(Locker locker, [FromQuery] bool? lossless, CancellationToken cancellationToken)
    {
        logger.LogInformation(
            "Locker image request received | Name = {PlayerName} | Locale = {Locale} | Items = {Items}",
            locker.PlayerName, locker.Locale, locker.Items.Length);

        var quality = lossless == true
            ? 100
            : QualityMapping.FirstOrDefault(x => locker.Items.Length <= x.Count, QualityMapping[^1]).Quality;
        var columns = Math.Max((int)Math.Ceiling(Math.Sqrt(locker.Items.Length)), 5);
        var rows = (locker.Items.Length + columns - 1) / columns;

        var uiResizingFactor = (float)(1 + rows * 0.15);
        var nameFontSize = (int)(64 * uiResizingFactor);
        var footerSpace = (int)(80 * uiResizingFactor);
        var imageInfo = new SKImageInfo(
            50 + 256 * columns + 25 * (columns - 1) + 50,
            50 + nameFontSize + 50 + rows * 313 + (rows - 1) * 25 + footerSpace,
            SKImageInfo.PlatformColorType, SKAlphaType.Opaque);
        using var bitmap = new SKBitmap(imageInfo);
        using var canvas = new SKCanvas(bitmap);

        DrawBackground(canvas, imageInfo);

        var segoeFont = await assets.GetFont("Assets/Fonts/Segoe.ttf"); // don't dispose

        var iconBitmap = await assets.GetBitmap("Assets/Images/Locker/Icon.png"); // don't dispose
        var resize = (int)(50 * uiResizingFactor);
        canvas.DrawBitmap(iconBitmap, SKRect.Create(50, 50, resize, resize), ImageUtils.Logo);

        using var splitPaint = new SKPaint();
        splitPaint.IsAntialias = true;
        splitPaint.Color = SKColors.White;

        var splitWidth = 5 * uiResizingFactor;
        var splitR = 3 * uiResizingFactor;
        canvas.DrawRoundRect(50 + resize + splitWidth, 57, splitWidth, 50 * uiResizingFactor, splitR, splitR,
            splitPaint);

        using var nameFont = new SKFont(segoeFont, nameFontSize);
        canvas.DrawAlignedText(locker.PlayerName, new SKPoint(50 + resize + splitWidth * 3, 58), nameFont, splitPaint);

        using var discordBoxBitmap = await ImageUtils.GenerateDiscordBox(assets, locker.UserName, uiResizingFactor);
        canvas.DrawBitmap(discordBoxBitmap, imageInfo.Width - 50 - discordBoxBitmap.Width, 39, SKSamplingOptions.Default);

        await DrawCards(locker, canvas, columns, 100 + nameFontSize, cancellationToken);

        using var footerBitmap = await GenerateFooter(uiResizingFactor);
        canvas.DrawBitmap(footerBitmap, (imageInfo.Width - footerBitmap.Width) / 2.0f,
            imageInfo.Height - (footerSpace + footerBitmap.Height) / 2.0f, SKSamplingOptions.Default);

        var data = bitmap.Encode(SKEncodedImageFormat.Jpeg, quality);
        return File(data.AsStream(true), "image/jpeg");
    }

    private static void DrawBackground(SKCanvas canvas, SKImageInfo info)
    {
        // Every pixel in a row has the same color. Evaluate the gradient once per row.
        using var column = new SKBitmap(1, info.Height, true);
        using var paint = new SKPaintSafe();
        paint.Shader = SKShader.CreateLinearGradient(
            SKPoint.Empty, new SKPoint(0, info.Height),
            [new SKColor(44, 154, 234), new SKColor(14, 53, 147)],
            [0, 1], SKShaderTileMode.Repeat);
        using (var gradient = new SKCanvas(column))
            gradient.DrawPaint(paint);

        column.SetImmutable();
        canvas.DrawBitmap(column, info.Rect, SKSamplingOptions.Default);
    }

    private async Task DrawCards(Locker locker, SKCanvas canvas, int columns, int top, CancellationToken token)
    {
        var options = new ParallelOptions
        {
            MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 2),
            CancellationToken = token
        };
        using var client = clientFactory.CreateClient();
        var font = await assets.GetFont("Assets/Fonts/Fortnite.ttf");
        var gate = new Lock();
        await Parallel.ForEachAsync(Enumerable.Range(0, locker.Items.Length), options, async (index, cancellation) =>
        {
            var item = locker.Items[index];
            using var image = await LoadItemImage(item, client, cancellation);
            using var card = new SKBitmap(256, 313);
            using (var cardCanvas = new SKCanvas(card))
                await DrawCard(cardCanvas, item, image, font);

            // Workers own their cards. Only the final composite touches the shared canvas.
            card.SetImmutable();
            lock (gate)
                canvas.DrawBitmap(card, 50 + index % columns * 281, top + index / columns * 338, SKSamplingOptions.Default);
        });
    }

    private async Task<SKBitmap?> LoadItemImage(LockerItem item, HttpClient client, CancellationToken token)
    {
        var path = Path.Combine(BASE_ITEM_IMAGE_PATH, $"{item.Id}.png");
        var cached = System.IO.File.Exists(path);
        using var held = cached ? null : await namedLock.LockAsync($"locker_item_{item.Id}", token);
        cached = cached || System.IO.File.Exists(path);
        SKBitmap? image;
        if (cached)
        {
            image = SKBitmap.Decode(path);
        }
        else if (item.ImageUrl != null)
        {
            try
            {
                var url = ChangeUrlImageSize(item.ImageUrl, 256);
                byte[] bytes;
                try
                {
                    bytes = await client.GetByteArrayAsync(url, token);
                }
                catch (HttpRequestException e) when (e.StatusCode == HttpStatusCode.NotFound && url != item.ImageUrl)
                {
                    bytes = await client.GetByteArrayAsync(item.ImageUrl, token);
                }
                image = ImageUtils.DecodeArtwork(bytes);
            }
            catch (HttpRequestException e)
            {
                logger.LogWarning("Failed to download image with status {Status} for {ItemId}", e.StatusCode, item.Id);
                return null;
            }
        }
        else
        {
            return null;
        }

        if (image is { Width: not 256 } or { Height: not 256 })
        {
            using var original = image;
            image = original.Resize(new SKImageInfo(256, 256), ImageUtils.Resize);
            cached = false;
        }
        if (image == null)
        {
            logger.LogWarning("Could not decode or resize image for {ItemId}", item.Id);
            return null;
        }
        image.SetImmutable();
        if (cached) return image;

        try
        {
            Directory.CreateDirectory(BASE_ITEM_IMAGE_PATH);
            using var data = ImageUtils.EncodePng(image);
            await CacheImage(path, data, token);
            return image;
        }
        catch
        {
            image.Dispose();
            throw;
        }
    }

    private static async Task CacheImage(string path, SKData data, CancellationToken token)
    {
        // Readers in other processes should never observe a partially written PNG.
        var temporary = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            using var stream = data.AsStream();
            await using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, true))
                await stream.CopyToAsync(file, token);
            System.IO.File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            System.IO.File.Delete(temporary);
        }
    }

    private async Task DrawCard(SKCanvas canvas, LockerItem item, SKBitmap? image, SKTypeface typeface)
    {
        var background = await assets.GetBitmap($"Assets/Images/Locker/RarityBackgrounds/{item.Rarity}.png");
        canvas.DrawBitmap(background, SKPoint.Empty, SKSamplingOptions.Default);

        using var paint = new SKPaint { IsAntialias = true, Color = SKColors.White };
        if (image != null)
        {
            canvas.DrawBitmap(image, SKPoint.Empty, SKSamplingOptions.Default);
        }
        else
        {
            using var fallback = new SKFont(await assets.GetFont("Assets/Fonts/Fortnite-86Bold.otf"), 256);
            canvas.DrawAlignedText("?", SKRect.Create(256, 313), fallback, paint, SKTextAlign.Center,
                VerticalTextAlignment.Center);
        }

        var overlay = await assets.GetLockerOverlay(item.SourceType);
        canvas.DrawBitmap(overlay, 0, 313 - overlay.Height, SKSamplingOptions.Default);
        var color = SKColor.Parse(item.RarityColor);
        ImageUtils.DrawRarityStripe(canvas, 256, 313 - overlay.Height - 9, color);

        using var font = new SKFont(typeface, 18);
        canvas.DrawAlignedText(item.Name, new SKPoint(128, 313 - 59), font, paint, SKTextAlign.Center);
        font.Size = 15;
        paint.Color = color;
        canvas.DrawAlignedText(item.Description, new SKPoint(128, 313 - 42), font, paint, SKTextAlign.Center);
        paint.Color = SKColors.White;
        var offset = item.SourceType == SourceType.Other ? 10 : 42;
        canvas.DrawAlignedText(item.Source, new SKPoint(256 - offset, 313 - 7), font, paint, SKTextAlign.Right,
            VerticalTextAlignment.Bottom);
    }

    private async Task<SKBitmap> GenerateFooter(float resizeFactor)
    {
        var poppinsFont = await assets.GetFont("Assets/Fonts/Poppins.ttf"); // don't dispose

        using var textPaint = new SKPaint { IsAntialias = true, Color = SKColors.White };
        using var font = new SKFont(poppinsFont, 40 * resizeFactor);
        const string text = "EASYFNSTATS.COM";

        font.MeasureText(text, out var textBounds, textPaint);

        var imageInfo = new SKImageInfo((int)((50 + 10 + 5 + 10) * resizeFactor + textBounds.Width),
            (int)(50 * resizeFactor));
        var bitmap = new SKBitmap(imageInfo);
        using var canvas = new SKCanvas(bitmap);

        var logoBitmap = await assets.GetBitmap("Assets/Images/Logo.png"); // don't dispose

        canvas.DrawBitmap(logoBitmap, SKRect.Create(0, 0, imageInfo.Height, imageInfo.Height), ImageUtils.Logo);

        var splitR = 3 * resizeFactor;

        canvas.DrawRoundRect(60 * resizeFactor, (imageInfo.Height - 40 * resizeFactor) / 2, 5 * resizeFactor,
            40 * resizeFactor, splitR, splitR, textPaint);

        canvas.DrawText(text, 75 * resizeFactor, imageInfo.Height / 2f - textBounds.MidY,
            SKTextAlign.Left, font, textPaint);

        return bitmap;
    }

    private static string ChangeUrlImageSize(string originalUrl, int size)
    {
        var uri = new Uri(originalUrl);

        if (!uri.Host.Equals("fortnite-api.com", StringComparison.OrdinalIgnoreCase)) return originalUrl;

        var dot = uri.AbsolutePath.LastIndexOf('.');
        if (dot <= uri.AbsolutePath.LastIndexOf('/')) return originalUrl;
        return new UriBuilder(uri) { Path = uri.AbsolutePath.Insert(dot, $"_{size}") }.Uri.AbsoluteUri;
    }
}
