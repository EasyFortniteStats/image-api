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
    public async Task<IActionResult> Post(Locker locker, [FromQuery] bool? lossless,
        [FromQuery] bool preview, CancellationToken cancellationToken)
    {
        logger.LogInformation(
            "Locker image request received | Name = {PlayerName} | Locale = {Locale} | Items = {Items}",
            locker.PlayerName, locker.Locale, locker.Items.Length);

        if (locker.Items.Length == 0) return BadRequest();

        // Keep a page slot available while a large export is in progress.
        var full = preview || locker.Items.Length > 500;
        var slot = full ? "locker:export" : "locker:page";
        using (locker)
        using (await namedLock.LockAsync(slot, cancellationToken).ConfigureAwait(false))
        {
            using var lockerBitmap = await GenerateImage(locker, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();

            // Only regular locker pages use item-count-based compression.
            var quality = full || lossless == true
                ? 100
                : QualityMapping.First(x => locker.Items.Length <= x.Count).Quality;
            var data = lockerBitmap.Encode(SKEncodedImageFormat.Jpeg, quality);
            if (!preview) return File(data.AsStream(true), "image/jpeg");

            // Send both sizes from one render without buffering another copy of the full JPEG.
            using var parts = new MultipartContent("mixed");
            parts.Add(JpegPart(data));
            var scale = Math.Min(1f, 1600f / Math.Max(lockerBitmap.Width, lockerBitmap.Height));
            using var thumbnail = lockerBitmap.Resize(new SKImageInfo(
                (int)(lockerBitmap.Width * scale), (int)(lockerBitmap.Height * scale)), SKFilterQuality.Medium);
            parts.Add(JpegPart(thumbnail.Encode(SKEncodedImageFormat.Jpeg, 85)));
            Response.ContentType = parts.Headers.ContentType!.ToString();
            await parts.CopyToAsync(Response.Body, cancellationToken);
            return new EmptyResult();
        }
    }

    private static StreamContent JpegPart(SKData data)
    {
        var part = new StreamContent(data.AsStream(true));
        part.Headers.ContentType = new("image/jpeg");
        return part;
    }

    private async Task<SKBitmap> GenerateImage(Locker locker, CancellationToken token)
    {
        // Calculate rows and columns based on locker.Items count
        // Columns and Rows should be equal
        // min value is 5
        var columns = Math.Max((int)Math.Ceiling(Math.Sqrt(locker.Items.Length)), 5);
        var rows = locker.Items.Length / columns + (locker.Items.Length % columns == 0 ? 0 : 1);

        var uiResizingFactor = (float)(1 + rows * 0.15);
        var nameFontSize = (int)(64 * uiResizingFactor);
        var footerSpace = (int)(80 * uiResizingFactor);
        var imageInfo = new SKImageInfo(
            50 + 256 * columns + 25 * (columns - 1) + 50,
            50 + nameFontSize + 50 + rows * 313 + (rows - 1) * 25 + footerSpace);
        // Keep the output below 400 MiB even for a complete collection.
        var scale = Math.Min(1f, 10000f / Math.Max(imageInfo.Width, imageInfo.Height));
        var bitmap = new SKBitmap((int)(imageInfo.Width * scale), (int)(imageInfo.Height * scale));
        try
        {
            await DrawLocker(locker, token, bitmap, scale, imageInfo, uiResizingFactor, nameFontSize, columns, footerSpace);
            return bitmap;
        }
        catch
        {
            bitmap.Dispose();
            throw;
        }
    }

    private async Task DrawLocker(Locker locker, CancellationToken token, SKBitmap bitmap, float scale,
        SKImageInfo imageInfo, float uiResizingFactor, int nameFontSize, int columns, int footerSpace)
    {
        using var canvas = new SKCanvas(bitmap);
        canvas.Scale(scale);

        using var backgroundPaint = new SKPaintSafe();
        backgroundPaint.IsAntialias = true;
        backgroundPaint.Shader = SKShader.CreateLinearGradient(
            new SKPoint((float)imageInfo.Width / 2, 0),
            new SKPoint((float)imageInfo.Width / 2, imageInfo.Height),
            [new SKColor(44, 154, 234), new SKColor(14, 53, 147)],
            [0.0f, 1.0f],
            SKShaderTileMode.Repeat);

        canvas.DrawRect(0, 0, imageInfo.Width, imageInfo.Height, backgroundPaint);

        var segoeFont = await assets.GetFont("Assets/Fonts/Segoe.ttf"); // don't dispose

        var iconBitmap = await assets.GetBitmap("Assets/Images/Locker/Icon.png"); // don't dispose
        var resize = (int)(50 * uiResizingFactor);
        using var drawIconPaint = new SKPaint();
        drawIconPaint.IsAntialias = true;
        drawIconPaint.FilterQuality = SKFilterQuality.High;
        canvas.DrawBitmap(iconBitmap, SKRect.Create(50, 50, resize, resize), drawIconPaint);

        using var splitPaint = new SKPaint();
        splitPaint.IsAntialias = true;
        splitPaint.Color = SKColors.White;

        var splitWidth = 5 * uiResizingFactor;
        var splitR = 3 * uiResizingFactor;
        canvas.DrawRoundRect(50 + resize + splitWidth, 57, splitWidth, 50 * uiResizingFactor, splitR, splitR,
            splitPaint);

        using var namePaint = new SKPaint();
        namePaint.IsAntialias = true;
        namePaint.Color = SKColors.White;
        namePaint.Typeface = segoeFont;
        namePaint.TextSize = nameFontSize;
        namePaint.FilterQuality = SKFilterQuality.Medium;

        canvas.DrawAlignedText(locker.PlayerName, new SKPoint(50 + resize + splitWidth * 3, 58), namePaint);

        using var discordBoxBitmap = await ImageUtils.GenerateDiscordBox(assets, locker.UserName, uiResizingFactor);
        canvas.DrawBitmap(discordBoxBitmap, imageInfo.Width - 50 - discordBoxBitmap.Width, 39);

        using var cardPaint = new SKPaint { FilterQuality = SKFilterQuality.Medium };
        var index = 0;
        using var client = clientFactory.CreateClient();
        Directory.CreateDirectory(BASE_ITEM_IMAGE_PATH);
        foreach (var batch in locker.Items.Chunk(64))
        {
            await GenerateItemCards(batch, client, token);
            foreach (var item in batch)
            {
                canvas.DrawBitmap(item.Image, 50 + 281 * (index % columns),
                    100 + nameFontSize + 338 * (index / columns), cardPaint);
                item.Dispose();
                item.Image = null;
                index++;
            }
        }

        // Load Footer.svg file as a stream
        using var footerBitmap = await GenerateFooter(uiResizingFactor);
        canvas.DrawBitmap(footerBitmap, (imageInfo.Width - footerBitmap.Width) / 2.0f,
            imageInfo.Height - (footerSpace + footerBitmap.Height) / 2.0f);
    }

    private async Task GenerateItemCards(LockerItem[] items, HttpClient client, CancellationToken cancellationToken)
    {
        var options = new ParallelOptions
        {
            MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount, 8, 16),
            CancellationToken = cancellationToken
        };
        await Parallel.ForEachAsync(items, options, async (item, token) =>
        {
            var filePath = Path.Combine(BASE_ITEM_IMAGE_PATH, $"{item.Id}.png");
            var fileExists = System.IO.File.Exists(filePath);

            byte[]? itemImageBytes = null;
            if (fileExists)
            {
                itemImageBytes = await System.IO.File.ReadAllBytesAsync(filePath, token);
            }
            else if (item.ImageUrl is not null)
            {
                try
                {
                    var imageUrl = changeUrlImageSize(item.ImageUrl, 256);
                    itemImageBytes = await client.GetByteArrayAsync(imageUrl, token);
                }
                catch (HttpRequestException e) when (e.StatusCode is HttpStatusCode.NotFound)
                {
                    try
                    {
                        itemImageBytes = await client.GetByteArrayAsync(item.ImageUrl, token);
                    }
                    catch (HttpRequestException e2)
                    {
                        logger.LogWarning(
                            "Failed to download image with status {HttpStatusCode} for {ItemName} ({ItemImageUrl}) ",
                            e2.StatusCode, item.Name, item.ImageUrl);
                    }
                }
                catch (HttpRequestException e)
                {
                    logger.LogWarning(
                        "Failed to download image with status {HttpStatusCode} for {ItemName} ({ItemImageUrl}) ",
                        e.StatusCode, item.Name, item.ImageUrl);
                }
            }

            if (itemImageBytes is not null)
            {
                var itemImageRaw = SKBitmap.Decode(itemImageBytes);
                if (itemImageRaw is null)
                {
                    logger.LogWarning("Image data for {ItemName} ({ItemId}) could not be decoded", item.Name, item.Id);
                    item.Image = await GenerateItemCard(item, null);
                    return;
                }

                SKBitmap? itemImage;
                if (itemImageRaw.Width != 256 || itemImageRaw.Height != 256)
                {
                    fileExists = false;
                    try
                    {
                        itemImage = itemImageRaw.Resize(new SKImageInfo(256, 256), SKFilterQuality.Medium);
                    }
                    finally
                    {
                        itemImageRaw.Dispose();
                    }
                }
                else
                {
                    // Transfer ownership; itemImage is disposed after the card has been generated.
                    itemImage = itemImageRaw;
                }

                if (itemImage is null)
                {
                    logger.LogWarning("Image for {ItemName} ({ItemId}) could not be resized", item.Name, item.Id);
                    item.Image = await GenerateItemCard(item, null);
                    return;
                }

                using (itemImage)
                {
                    if (!fileExists)
                    {
                        using var data = itemImage.Encode(SKEncodedImageFormat.Png, 100);
                        var temporary = $"{filePath}.{Guid.NewGuid():N}.tmp";
                        try
                        {
                            await using (var stream = System.IO.File.Create(temporary))
                            {
                                await data.AsStream().CopyToAsync(stream, token);
                            }
                            System.IO.File.Move(temporary, filePath, overwrite: true);
                        }
                        finally
                        {
                            System.IO.File.Delete(temporary);
                        }
                    }

                    item.Image = await GenerateItemCard(item, itemImage);
                }

                return;
            }

            item.Image = await GenerateItemCard(item, null);
        });
    }

    private async Task<SKBitmap> GenerateItemCard(LockerItem lockerItem, SKBitmap? itemImage)
    {
        var imageInfo = new SKImageInfo(256, 313);
        var bitmap = new SKBitmap(imageInfo);
        using var canvas = new SKCanvas(bitmap);

        var rarityBackground =
            await assets.GetBitmap($"Assets/Images/Locker/RarityBackgrounds/{lockerItem.Rarity}.png");
        canvas.DrawBitmap(rarityBackground, SKPoint.Empty);

        if (itemImage is not null)
        {
            canvas.DrawBitmap(itemImage, SKPoint.Empty);
        }
        else
        {
            using var questionmarkPaint = new SKPaint();
            questionmarkPaint.IsAntialias = true;
            questionmarkPaint.Color = SKColors.White;
            questionmarkPaint.Typeface = await assets.GetFont("Assets/Fonts/Fortnite-86Bold.otf");
            questionmarkPaint.TextSize = 256.0f;
            questionmarkPaint.TextAlign = SKTextAlign.Center;

            canvas.DrawAlignedText(
                "?",
                imageInfo.Rect,
                questionmarkPaint,
                SKTextAlign.Center,
                VerticalTextAlignment.Center);
        }

        var typeIcon = lockerItem.SourceType != SourceType.Other
            ? await assets.GetBitmap($"Assets/Images/Locker/Source/{lockerItem.SourceType}.png")
            : null;
        using var overlayImage = ImageUtils.GenerateItemCardOverlay(imageInfo.Width, typeIcon);
        canvas.DrawBitmap(overlayImage, new SKPoint(0, imageInfo.Height - overlayImage.Height));

        using var rarityStripe =
            ImageUtils.GenerateRarityStripe(imageInfo.Width, SKColor.Parse(lockerItem.RarityColor));
        canvas.DrawBitmap(rarityStripe,
            new SKPoint(0, imageInfo.Height - overlayImage.Height - rarityStripe.Height + 5));
        // TODO: Fix Transparency issues

        var fortniteFont = await assets.GetFont("Assets/Fonts/Fortnite.ttf"); // don't dispose

        using var namePaint = new SKPaint();
        namePaint.IsAntialias = true;
        namePaint.TextSize = 18.0f;
        namePaint.Color = SKColors.White;
        namePaint.Typeface = fortniteFont;
        namePaint.TextAlign = SKTextAlign.Center;

        canvas.DrawAlignedText(
            lockerItem.Name,
            new SKPoint(bitmap.Width / 2f, bitmap.Height - 59),
            namePaint,
            SKTextAlign.Center);

        using var descriptionPaint = new SKPaint();
        descriptionPaint.IsAntialias = true;
        descriptionPaint.TextSize = 15.0f;
        descriptionPaint.Color = SKColor.Parse(lockerItem.RarityColor);
        descriptionPaint.Typeface = fortniteFont;
        descriptionPaint.TextAlign = SKTextAlign.Center;

        canvas.DrawAlignedText(
            lockerItem.Description,
            new SKPoint(bitmap.Width / 2f, bitmap.Height - 42),
            descriptionPaint,
            SKTextAlign.Center);

        using var sourcePaint = new SKPaint();
        sourcePaint.IsAntialias = true;
        sourcePaint.TextSize = 15.0f;
        sourcePaint.Color = SKColors.White;
        sourcePaint.Typeface = fortniteFont;
        sourcePaint.TextAlign = SKTextAlign.Right;

        var fontOffset = lockerItem.SourceType == SourceType.Other ? 10 : 42;

        canvas.DrawAlignedText(
            lockerItem.Source,
            new SKPoint(bitmap.Width - fontOffset, bitmap.Height - 7),
            sourcePaint,
            SKTextAlign.Right,
            VerticalTextAlignment.Bottom);

        return bitmap;
    }

    private async Task<SKBitmap> GenerateFooter(float resizeFactor)
    {
        var poppinsFont = await assets.GetFont("Assets/Fonts/Poppins.ttf"); // don't dispose

        using var textPaint = new SKPaint();
        textPaint.IsAntialias = true;
        textPaint.TextSize = 40.0f * resizeFactor;
        textPaint.Color = SKColors.White;
        textPaint.Typeface = poppinsFont;

        //var text = "EasyFnStats.com".ToUpper();
        const string text = "EASYFNSTATS.COM";

        var textBounds = new SKRect();
        textPaint.MeasureText(text, ref textBounds);

        var imageInfo = new SKImageInfo((int)((50 + 10 + 5 + 10) * resizeFactor + textBounds.Width),
            (int)(50 * resizeFactor));
        var bitmap = new SKBitmap(imageInfo);
        using var canvas = new SKCanvas(bitmap);

        var logoBitmap = await assets.GetBitmap("Assets/Images/Logo.png"); // don't dispose

        using var drawLogoPaint = new SKPaint();
        drawLogoPaint.IsAntialias = true;
        drawLogoPaint.FilterQuality = SKFilterQuality.High;
        canvas.DrawBitmap(logoBitmap, SKRect.Create(0, 0, imageInfo.Height, imageInfo.Height), drawLogoPaint);

        var splitR = 3 * resizeFactor;

        using var splitPaint = new SKPaint();
        splitPaint.IsAntialias = true;
        splitPaint.Color = SKColors.White;
        canvas.DrawRoundRect((50 + 10) * resizeFactor, (imageInfo.Height - 40 * resizeFactor) / 2, 5 * resizeFactor,
            40 * resizeFactor, splitR, splitR, splitPaint);

        canvas.DrawAlignedText(
            text,
            new SKPoint((50 + 10 + 5 + 10) * resizeFactor, imageInfo.Height / 2f),
            textPaint,
            verticalAlignment: VerticalTextAlignment.Center);

        return bitmap;
    }

    private static string changeUrlImageSize(string originalUrl, int size)
    {
        var uri = new Uri(originalUrl);

        if (!uri.Host.Equals("fortnite-api.com", StringComparison.OrdinalIgnoreCase)) return originalUrl;

        var extension = uri.AbsolutePath.LastIndexOf('.');
        if (extension <= uri.AbsolutePath.LastIndexOf('/')) return originalUrl;
        return new UriBuilder(uri) { Path = uri.AbsolutePath.Insert(extension, $"_{size}") }.Uri.AbsoluteUri;
    }
}
