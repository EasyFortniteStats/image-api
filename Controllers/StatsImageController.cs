using AsyncKeyedLock;
using EasyFortniteStats_ImageApi.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using SkiaSharp;

// ReSharper disable InconsistentNaming
namespace EasyFortniteStats_ImageApi.Controllers;

[ApiController]
[Route("stats")]
public class StatsImageController(IMemoryCache cache, AsyncKeyedLocker<string> namedLock, SharedAssets assets, ILogger<StatsImageController> logger)
    : ControllerBase
{
    private static readonly MemoryCacheEntryOptions TemplateCacheOptions = new()
    {
        SlidingExpiration = TimeSpan.FromMinutes(10)
    };

    [HttpPost]
    public async Task<IActionResult> Post(Stats stats, StatsType type = StatsType.Normal)
    {
        logger.LogInformation("Stats image request received | Name = {PlayerName} | Type = {Type}", stats.PlayerName, type);
        if (type == StatsType.Normal && stats.Teams is null)
            return BadRequest("Normal stats type requested but no team stats were provided.");
        if (type == StatsType.Competitive && stats.Competitive is null)
            return BadRequest("Competitive stats type requested but no competitive stats were provided.");

        using var bitmap = await GetTemplateCopy(stats, type);
        await DrawStats(stats, type, bitmap);
        var data = ImageUtils.EncodePng(bitmap, gradientsOnly: stats.BackgroundImagePath is null);
        return File(data.AsStream(true), "image/png");
    }

    private async Task<SKBitmap> GetTemplateCopy(Stats stats, StatsType type)
    {
        // Only the two built-in templates stay decoded. Keep the per-background cache compressed.
        if (stats.BackgroundImagePath is null)
        {
            var key = $"stats_{type}";
            using var cached = CachedBitmap.Get(cache, key);
            if (cached != null) return cached.Copy();

            using var held = await namedLock.LockAsync(key);
            using var existing = CachedBitmap.Get(cache, key);
            if (existing != null) return existing.Copy();

            using var template = await GenerateTemplate(stats, type);
            CachedBitmap.Store(cache, key, template);
            return template.Copy();
        }

        var customKey = $"stats_{type}_{stats.BackgroundImagePath}";
        var png = cache.Get<byte[]>(customKey);
        if (png == null)
        {
            using var held = await namedLock.LockAsync(customKey);
            png = cache.Get<byte[]>(customKey);
            if (png == null)
            {
                using var template = await GenerateTemplate(stats, type);
                using var encoded = ImageUtils.EncodePng(template);
                png = encoded.ToArray();
                cache.Set(customKey, png, TemplateCacheOptions);
            }
        }

        // Always start from the same premultiplied pixels, including on the first request.
        return SKBitmap.Decode(png) ?? throw new InvalidOperationException("Invalid stats template.");
    }

    private async Task<SKBitmap> GenerateTemplate(Stats stats, StatsType type)
    {
        var imageInfo = type == StatsType.Competitive
            ? new SKImageInfo(1505, 624)
            : new SKImageInfo(1505, 777);

        var bitmap = new SKBitmap(imageInfo);
        using var canvas = new SKCanvas(bitmap);

        var customBackgroundBitmap =
            await assets.GetBitmap("data/images/{0}",
                stats.BackgroundImagePath); // don't dispose TODO: Clear caching on bg change
        if (customBackgroundBitmap is null)
        {
            using var backgroundPaint = new SKPaintSafe();
            backgroundPaint.IsAntialias = true;
            backgroundPaint.Shader = SKShader.CreateRadialGradient(
                new SKPoint(imageInfo.Rect.MidX, imageInfo.Rect.MidY),
                MathF.Sqrt(MathF.Pow(imageInfo.Rect.MidX, 2) + MathF.Pow(imageInfo.Rect.MidY, 2)),
                [new SKColor(41, 165, 224), new SKColor(9, 66, 180)],
                SKShaderTileMode.Clamp);

            canvas.DrawRoundRect(0, 0, imageInfo.Width, imageInfo.Height, 50, 50, backgroundPaint);
        }
        else
        {
            using var clip = new SKRoundRect(imageInfo.Rect, 50);
            canvas.Save();
            canvas.ClipRoundRect(clip, antialias: true);
            canvas.DrawBitmap(customBackgroundBitmap, imageInfo.Rect, ImageUtils.Resize);
            canvas.Restore();
        }

        using var nameSplit = new SKPaint();
        nameSplit.IsAntialias = true;
        nameSplit.Color = SKColors.Gray;

        canvas.DrawRoundRect(134, 57, 5, 50, 3, 3, nameSplit);

        using var boxPaint = new SKPaint();
        boxPaint.IsAntialias = true;
        boxPaint.Color = SKColors.White.WithAlpha((int)(.2 * 255));

        var fortniteFont = await assets.GetFont("Assets/Fonts/Fortnite.ttf"); // don't dispose
        var segoeFont = await assets.GetFont("Assets/Fonts/Segoe.ttf"); // don't dispose

        using var white = new SKPaint { IsAntialias = true, Color = SKColors.White };
        using var boxFont = new SKFont(fortniteFont, 50);
        using var titlePaint = new SKPaint { IsAntialias = true, Color = SKColors.LightGray };
        using var titleFont = new SKFont(segoeFont, 20);

        if (type == StatsType.Competitive)
        {
            using var overallFont = new SKFont(fortniteFont, 25);
            using var overallBoxRect = new SKRoundRect(SKRect.Create(50, 159, 437, 415), 30);
            DrawBlurredRoundRect(bitmap, overallBoxRect);
            canvas.DrawRoundRect(overallBoxRect, boxPaint);

            var upperBoxRect = SKRect.Create(49, 159, 437, 158);
            using var upperBox = new SKRoundRect(upperBoxRect);
            upperBox.SetRectRadii(upperBoxRect,
                [new SKPoint(30, 30), new SKPoint(30, 30), new SKPoint(0, 0), new SKPoint(0, 0)]);
            canvas.DrawRoundRect(upperBox, boxPaint);

            using var splitPaint = new SKPaint();
            splitPaint.IsAntialias = true;
            splitPaint.Color = SKColors.White.WithAlpha((int)(.5 * 255));
            canvas.DrawRoundRect(267, 192, 1, 77, 1, 1, splitPaint);

            var buildLogo = await assets.GetBitmap("Assets/Images/Stats/BuildLogo.png"); // don't dispose
            canvas.DrawBitmap(buildLogo, new SKPoint(115, 277), SKSamplingOptions.Default);

            var zeroBuildLogo = await assets.GetBitmap("Assets/Images/Stats/ZeroBuildLogo.png"); // don't dispose
            canvas.DrawBitmap(zeroBuildLogo, new SKPoint(317, 277), SKSamplingOptions.Default);
            canvas.DrawAlignedText("OVERALL", new SKPoint(211, 305), overallFont, white);
            canvas.DrawAlignedText("Earnings", new SKPoint(70, 338), titleFont, titlePaint);
            canvas.DrawAlignedText("Power Ranking", new SKPoint(250, 338), titleFont, titlePaint);
            canvas.DrawAlignedText("Games", new SKPoint(70, 414), titleFont, titlePaint);
            canvas.DrawAlignedText("Wins", new SKPoint(231, 414), titleFont, titlePaint);
            canvas.DrawAlignedText("Win%", new SKPoint(370, 414), titleFont, titlePaint);
            canvas.DrawAlignedText("Kills", new SKPoint(70, 491), titleFont, titlePaint);
            canvas.DrawAlignedText("K/D", new SKPoint(231, 491), titleFont, titlePaint);
        }
        else
        {
            using var overallBoxRect = new SKRoundRect(SKRect.Create(50, 159, 437, 568), 30);
            DrawBlurredRoundRect(bitmap, overallBoxRect);
            canvas.DrawRoundRect(overallBoxRect, boxPaint);
            canvas.DrawAlignedText("OVERALL", new SKPoint(60, 134), boxFont, white);
            canvas.DrawAlignedText("Games", new SKPoint(70, 184), titleFont, titlePaint);
            canvas.DrawAlignedText("Wins", new SKPoint(231, 184), titleFont, titlePaint);
            canvas.DrawAlignedText("Win%", new SKPoint(370, 184), titleFont, titlePaint);
            canvas.DrawAlignedText("Kills", new SKPoint(70, 261), titleFont, titlePaint);
            canvas.DrawAlignedText("K/D", new SKPoint(231, 261), titleFont, titlePaint);
            canvas.DrawAlignedText("Playtime since Season 7", new SKPoint(70, 338), titleFont, titlePaint);
            canvas.DrawAlignedText("days", new SKPoint(70, 397), titleFont, titlePaint);
            canvas.DrawAlignedText("hours", new SKPoint(147, 397), titleFont, titlePaint);
            canvas.DrawAlignedText("minutes", new SKPoint(231, 397), titleFont, titlePaint);
            canvas.DrawAlignedText("BattlePass Level", new SKPoint(70, 442), titleFont, titlePaint);

            using var battlePassBarBackgroundPaint = new SKPaint();
            battlePassBarBackgroundPaint.IsAntialias = true;
            battlePassBarBackgroundPaint.Color = SKColors.White.WithAlpha((int)(.3 * 255));
            canvas.DrawRoundRect(158, 483, 309, 20, 10, 10, battlePassBarBackgroundPaint);
        }

        async Task DrawPlaylist(string title, string icon, int x, int y, int iconX, string placement)
        {
            using var box = new SKRoundRect(SKRect.Create(x, y, 459, 185), 30);
            DrawBlurredRoundRect(bitmap, box);
            canvas.DrawRoundRect(box, boxPaint);
            canvas.DrawAlignedText(title, new SKPoint(x + 10, y - 25), boxFont, white);
            var logo = await assets.GetBitmap($"Assets/Images/Stats/PlaylistIcons/{icon}.png");
            canvas.DrawBitmap(logo, iconX, y - 25, SKSamplingOptions.Default);
            canvas.DrawAlignedText("Games", new SKPoint(x + 20, y + 25), titleFont, titlePaint);
            canvas.DrawAlignedText("Wins", new SKPoint(x + 181, y + 25), titleFont, titlePaint);
            canvas.DrawAlignedText("Win%", new SKPoint(x + 320, y + 25), titleFont, titlePaint);
            canvas.DrawAlignedText("Kills", new SKPoint(x + 20, y + 102), titleFont, titlePaint);
            canvas.DrawAlignedText("K/D", new SKPoint(x + 181, y + 102), titleFont, titlePaint);
            canvas.DrawAlignedText(placement, new SKPoint(x + 320, y + 102), titleFont, titlePaint);
        }

        await DrawPlaylist("SOLO", "solo", 517, 159, 648, "Top 25");
        await DrawPlaylist("DUOS", "duos", 996, 159, 1133, "Top 12");
        await DrawPlaylist("TRIOS", "trios", 517, 389, 663, "Top 6");
        await DrawPlaylist("SQUADS", "squads", 996, 389, 1191, "Top 6");

        if (type == StatsType.Normal)
        {
            // Teams
            using var teamsBoxRect = new SKRoundRect(SKRect.Create(517, 619, 938, 108), 30);
            DrawBlurredRoundRect(bitmap, teamsBoxRect);
            canvas.DrawRoundRect(teamsBoxRect, boxPaint);
            canvas.DrawAlignedText("TEAMS", new SKPoint(527, 594), boxFont, white);

            var teamsIcon = await assets.GetBitmap("Assets/Images/Stats/PlaylistIcons/teams.png"); // don't dispose
            canvas.DrawBitmap(teamsIcon, new SKPoint(683, 594), SKSamplingOptions.Default);
            canvas.DrawAlignedText("Games", new SKPoint(537, 644), titleFont, titlePaint);
            canvas.DrawAlignedText("Wins", new SKPoint(698, 644), titleFont, titlePaint);
            canvas.DrawAlignedText("Win%", new SKPoint(837, 644), titleFont, titlePaint);
            canvas.DrawAlignedText("Kills", new SKPoint(954, 644), titleFont, titlePaint);
            canvas.DrawAlignedText("K/D", new SKPoint(1115, 644), titleFont, titlePaint);
        }

        return bitmap;
    }

    private async Task DrawStats(Stats stats, StatsType type, SKBitmap bitmap)
    {
        using var canvas = new SKCanvas(bitmap);
        var fortniteFont = await assets.GetFont("Assets/Fonts/Fortnite.ttf");
        var segoeFont = await assets.GetFont("Assets/Fonts/Segoe.ttf");
        using var white = new SKPaint { IsAntialias = true, Color = SKColors.White };
        using var nameFont = new SKFont(segoeFont, 64);
        using var valueFont = new SKFont(fortniteFont, 35);

        void DrawValues(StatsEntry entry, int x, int y, string? placement = null)
        {
            canvas.DrawAlignedText(entry.MatchesPlayed, new SKPoint(x, y), valueFont, white);
            canvas.DrawAlignedText(entry.Wins, new SKPoint(x + 161, y), valueFont, white);
            canvas.DrawAlignedText(entry.WinRatio, new SKPoint(x + 300, y), valueFont, white);
            canvas.DrawAlignedText(entry.Kills, new SKPoint(x, y + 77), valueFont, white);
            canvas.DrawAlignedText(entry.KD, new SKPoint(x + 161, y + 77), valueFont, white);
            if (placement != null)
                canvas.DrawAlignedText(placement, new SKPoint(x + 300, y + 77), valueFont, white);
        }

        var inputIcon =
            await assets.GetBitmap($"Assets/Images/Stats/InputTypes/{stats.InputType}.png"); // don't dispose
        canvas.DrawBitmap(inputIcon, 50, 50, SKSamplingOptions.Default);

        var playerNameWidth = nameFont.MeasureText(stats.PlayerName, out var nameBounds, white);
        canvas.DrawText(stats.PlayerName, 159, 58 - nameBounds.Top, SKTextAlign.Left, nameFont, white);

        if (stats.IsVerified)
        {
            var verifiedIcon = await assets.GetBitmap("Assets/Images/Stats/Verified.png"); // don't dispose
            canvas.DrawBitmap(verifiedIcon, 159 + playerNameWidth + 5, 47, SKSamplingOptions.Default);

            using var discordBoxBitmap = await ImageUtils.GenerateDiscordBox(assets, stats.UserName ?? "???#0000");
            canvas.DrawBitmap(discordBoxBitmap, bitmap.Width - 50 - discordBoxBitmap.Width, 39, SKSamplingOptions.Default);
        }

        if (type == StatsType.Competitive)
        {
            using var rankProgressPaint = new SKPaint { IsAntialias = true, Color = SKColors.White.WithAlpha(178) };
            using var rankProgressFont = new SKFont(segoeFont, 16);
            using var rankingFont = new SKFont(fortniteFont, 20);
            foreach (var rankedStatsEntry in stats.Competitive!.RankedStatsEntries)
            {
                var x = rankedStatsEntry.RankingType == RankedType.BatteRoyale ? 151 : 379;
                var divisionAssetName = rankedStatsEntry.isUnranked()
                    ? "Unranked"
                    : rankedStatsEntry.CurrentDivision.ToString();
                var divisionIconBitmap =
                    await assets.GetBitmap(
                        $"Assets/Images/Stats/DivisionIcons/{divisionAssetName}.png"); // don't dispose
                canvas.DrawBitmap(divisionIconBitmap, x - divisionIconBitmap!.Width / 2f, 109, SKSamplingOptions.Default);
                canvas.DrawAlignedText(
                    rankedStatsEntry.CurrentDivisionName,
                    new SKPoint(x, 206), valueFont,
                    white,
                    SKTextAlign.Center);

                if (rankedStatsEntry.Ranking is null)
                {
                    const int maxBarWidth = 130, barHeight = 6;
                    var progressText = $"{(int)(rankedStatsEntry.Progress * 100)}%";
                    var progressTextWidth = rankProgressFont.MeasureText(progressText, rankProgressPaint);
                    var barX = x - progressTextWidth / 2f - maxBarWidth / 2f;

                    using var barBackgroundPaint = new SKPaint();
                    barBackgroundPaint.IsAntialias = true;
                    barBackgroundPaint.Color = SKColors.White.WithAlpha((int)(.2 * 255));
                    canvas.DrawRoundRect(barX, 250, maxBarWidth, barHeight, 10, 10, barBackgroundPaint);

                    var rankProgressBarWidth = (int)(maxBarWidth * rankedStatsEntry.Progress);
                    if (rankProgressBarWidth > 0)
                    {
                        rankProgressBarWidth = Math.Max(rankProgressBarWidth, barHeight);
                        using var battlePassBarPaint = new SKPaintSafe();
                        battlePassBarPaint.IsAntialias = true;
                        battlePassBarPaint.Shader = SKShader.CreateLinearGradient(
                            new SKPoint(barX, 0),
                            new SKPoint(barX + rankProgressBarWidth, 0),
                            [
                                SKColor.Parse(stats.BattlePassLevelBarColors[0]),
                                SKColor.Parse(stats.BattlePassLevelBarColors[1])
                            ],
                            [0, 1],
                            SKShaderTileMode.Repeat);
                        canvas.DrawRoundRect(barX, 250, rankProgressBarWidth, barHeight, 10, 10, battlePassBarPaint);
                    }

                    canvas.DrawAlignedText(progressText, new SKPoint(barX + maxBarWidth + 7, 247), rankProgressFont, rankProgressPaint);
                }
                else
                {
                    canvas.DrawAlignedText(
                        rankedStatsEntry.Ranking,
                        new SKPoint(x, 245), rankingFont,
                        white,
                        SKTextAlign.Center);
                }
            }

            canvas.DrawAlignedText(stats.Competitive.Earnings, new SKPoint(70, 365), valueFont, white);
            canvas.DrawAlignedText(stats.Competitive.PowerRanking, new SKPoint(250, 365), valueFont, white);

            DrawValues(stats.Overall, 70, 441);
        }
        else
        {
            DrawValues(stats.Overall, 70, 211);
            canvas.DrawAlignedText(stats.Playtime.Days, new SKPoint(70, 369), valueFont, white);
            canvas.DrawAlignedText(stats.Playtime.Hours, new SKPoint(147, 369), valueFont, white);
            canvas.DrawAlignedText(stats.Playtime.Minutes, new SKPoint(213, 369), valueFont, white);

            var battlePassLevel = ((int)stats.BattlePassLevel).ToString();
            canvas.DrawAlignedText(battlePassLevel, new SKPoint(70, 479), valueFont, white);

            const int maxBarWidth = 309, barHeight = 20;

            var battlePassBarWidth = (int)(maxBarWidth * (stats.BattlePassLevel - (int)stats.BattlePassLevel));
            if (battlePassBarWidth > 0)
            {
                battlePassBarWidth = Math.Max(battlePassBarWidth, barHeight);
                using var battlePassBarPaint = new SKPaintSafe();
                battlePassBarPaint.IsAntialias = true;
                battlePassBarPaint.Shader = SKShader.CreateLinearGradient(
                    new SKPoint(158, 0),
                    new SKPoint(158 + battlePassBarWidth, 0),
                    [
                        SKColor.Parse(stats.BattlePassLevelBarColors[0]),
                        SKColor.Parse(stats.BattlePassLevelBarColors[1])
                    ],
                    [0, 1],
                    SKShaderTileMode.Repeat);

                canvas.DrawRoundRect(158, 483, battlePassBarWidth, barHeight, 10, 10, battlePassBarPaint);
            }
        }

        DrawValues(stats.Solo, 537, 211, stats.Solo.Top25);
        DrawValues(stats.Duos, 1016, 211, stats.Duos.Top12);
        DrawValues(stats.Trios, 537, 441, stats.Trios.Top6);
        DrawValues(stats.Squads, 1016, 441, stats.Squads.Top6);

        if (type == StatsType.Normal && stats.Teams is not null)
        {
            canvas.DrawAlignedText(stats.Teams.MatchesPlayed, new SKPoint(537, 671), valueFont, white);
            canvas.DrawAlignedText(stats.Teams.Wins, new SKPoint(698, 671), valueFont, white);
            canvas.DrawAlignedText(stats.Teams.WinRatio, new SKPoint(837, 671), valueFont, white);
            canvas.DrawAlignedText(stats.Teams.Kills, new SKPoint(954, 671), valueFont, white);
            canvas.DrawAlignedText(stats.Teams.KD, new SKPoint(1115, 671), valueFont, white);
        }
    }

    private static readonly SKImageFilter _blurredFilter = SKImageFilter.CreateBlur(5, 5);

    private static void DrawBlurredRoundRect(SKBitmap bitmap, SKRoundRect rect)
    {
        using var canvas = new SKCanvas(bitmap);

        canvas.ClipRoundRect(rect, antialias: true);

        using var paint = new SKPaint();
        paint.IsAntialias = true;
        paint.ImageFilter = _blurredFilter;

        canvas.DrawBitmap(bitmap, 0, 0, SKSamplingOptions.Default, paint);
    }
}
