using System.Globalization;
using EasyFortniteStats_ImageApi.Models;
using SkiaSharp;
using static EasyFortniteStats_ImageApi.ImageBranding;
using static EasyFortniteStats_ImageApi.SpriteGrid;

namespace EasyFortniteStats_ImageApi;

internal sealed class SpriteRenderer(SKCanvas canvas, SpriteGrid grid, SharedAssets assets, SKTypeface display,
    SKTypeface medium) : IDisposable
{
    private static readonly SKColor Ice = new(193, 230, 255);
    private readonly SKPaintSafe _missingTint = new()
    {
        Shader = SKShader.CreateRadialGradient(new(CardWidth / 2f, 105), 172,
            [new SKColor(107, 126, 155, 232), new SKColor(35, 51, 79, 226)], SKShaderTileMode.Clamp)
    };
    // The locker asset set has no Mythic card. Use the Sprite palette's gold gradient.
    private readonly SKPaintSafe _mythic = new()
    {
        Shader = SKShader.CreateLinearGradient(SKPoint.Empty, new(0, CardHeight),
            [new SKColor(229, 199, 79), new SKColor(191, 147, 35), new SKColor(124, 93, 38)],
            SKShaderTileMode.Clamp)
    };
    private readonly SKPaint _paint = new() { IsAntialias = true };
    private readonly SKRoundRect _clip = new(SKRect.Create(CardWidth, CardHeight), CardRadius);
    private readonly SKFont _title = new(display, 28);
    private SKBitmap? _masteryCrown;
    private SKBitmap? _dust;
    private SKBitmap? _question;

    public async Task Draw(Sprites request, CancellationToken token)
    {
        CultureInfo locale;
        try { locale = CultureInfo.GetCultureInfo(request.Locale); }
        catch (CultureNotFoundException) { locale = CultureInfo.InvariantCulture; }
        if (request.Seasons.Any(s => s.Items.Any(i => i.Mastered == true)))
            _masteryCrown = await assets.GetBitmap("Assets/Images/Sprites/T_UI_SpriteExtraction_Crown_Icon.png");
        if (request.Seasons.Any(s => s.Items.Any(i => i.NeedsSummon)))
            _dust = await assets.GetBitmap("Assets/Images/Sprites/T_UI_SpriteExtraction_SpriteDust_Color_128.png");
        if (request.Seasons.Any(s => s.Items.Any(i => i.Unrevealed)))
            _question = await assets.GetBitmap("Assets/Images/Sprites/T_UI_IconLibrary_questionmark_128.png");
        DrawBackground(canvas, grid.Width, grid.Height);
        await DrawHeader(request);
        await DrawFooter(canvas, assets, grid.Width, grid.Height);
        if (request.Calendar) await DrawTimeline(locale);
        var options = new ParallelOptions { MaxDegreeOfParallelism = 6, CancellationToken = token };
        foreach (var row in grid.Rows)
        {
            if (grid.Section > 0) DrawSection(row);
            if (row.Families != null) DrawFamilies(row.Season.Items, row.Families, locale);
            // A deck keeps its dex order as the player collects more variants.
            var items = request.Deck ? row.Season.Items : row.Season.Items
                .OrderByDescending(item => item.Equipped)
                .ThenByDescending(item => item.Xp)
                .ThenBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
                .ToArray();
            await Parallel.ForAsync(0, items.Length, options, async (i, ct) =>
            {
                var item = items[i];
                using var icon = Decode(item.Image);
                var (rarity, accent) = Rarity(item.Rarity);
                var background = rarity == null ? null :
                    await assets.GetBitmap($"Assets/Images/Locker/RarityBackgrounds/{rarity}.png");
                ct.ThrowIfCancellationRequested();
                lock (this)
                {
                    canvas.Save();
                    canvas.Translate(row.Position(i));
                    canvas.Scale(row.Scale);
                    var name = row.Families != null ? item.VariantLabel ?? item.Name : item.Name;
                    DrawCard(request, item, name, icon, background, accent, locale);
                    canvas.Restore();
                }
            });
        }
    }

    private static SKBitmap? Decode(byte[]? data)
    {
        if (data is not { Length: > 0 }) return null;
        using var stream = new MemoryStream(data, writable: false);
        using var codec = SKCodec.Create(stream);
        if (codec == null || codec.Info.Width > 1024 || codec.Info.Height > 1024) return null;
        return SKBitmap.Decode(codec);
    }

    private static (string?, SKColor) Rarity(string? rarity) => rarity switch
    {
        "mythic" => (null, Gold),
        "legendary" => ("legendary", new SKColor(255, 180, 77)),
        "epic" => ("epic", new SKColor(223, 148, 255)),
        "rare" => ("rare", new SKColor(97, 227, 255)),
        "uncommon" => ("uncommon", new SKColor(156, 240, 92)),
        _ => ("common", Ice)
    };

    private async Task DrawHeader(Sprites request)
    {
        var w = grid.Width;
        var center = grid.Header * .54f;
        var size = Math.Min(grid.Header * .49f, w * .046f);
        var identity = request.PlayerName ?? (request.Calendar ? request.Title ?? "Sprite calendar" : request.Seasons[0].Name);
        await DrawIdentity(canvas, assets, identity, request.UserName,
            Margin, center, w * .48f - Margin, size);
        var stamps = request.Seasons.Any(s => s.Items.Any(i => (i.Stamps.GetValueOrDefault() & 3) != 0));
        var legend = stamps || _dust != null;
        if (legend) center -= size * .29f;
        using var font = new SKFont(display, size * .85f);
        var box = size * 1.18f;
        var end = w - Margin - box * .1f;
        var left = end;
        if (request.PlayerName != null)
        {
            var totals = request.DeckTotals ?? SpriteDeckTotals.FromCards(request.Seasons.SelectMany(s => s.Items));
            var total = request.Deck ? $"/{totals.Total}" : "";
            var progress = totals.Unknown > 0
                ? (totals.Mastered == 0 ? "—" : $"{totals.Mastered}+")
                : $"{totals.Mastered}{total}";
            left = Counter(left, center, box, Gold, progress, request.MasteredLabel);
            left = Counter(left, center, box, Mint, $"{totals.Found}{total}", request.FoundLabel);
        }
        else
            left = Counter(left, center, box, Gold, grid.Count.ToString());
        _paint.Color = SKColors.White;
        var heading = request.Title ?? (request.Deck ? "Sprite deck" : "Sprite collection");
        if (request.Calendar && request.PlayerName == null) heading = request.AvailableLabel;
        var title = new ImageText(heading.ToUpperInvariant(), font, _paint);
        var length = Math.Min(title.Width, left - w * .5f);
        title.Draw(canvas, left - length, center, length, size);
        if (!legend) return;
        using var fontSmall = new SKFont(medium, size * .34f);
        var x = Math.Max(w * .5f, left - Math.Max(length, size * 7));
        var y = center + size * .88f;
        var gap = size * .68f;
        if (stamps)
        {
            var limit = (end - x) / (_dust == null ? 2 : 3) - gap * 1.5f;
            void Entry(int flag, string label)
            {
                Stamp(flag, x, y, size * .012f);
                x += Text(label, fontSmall, Ice, x + gap, y, limit) + gap * 1.5f;
            }
            Entry(1, request.FirstEdition);
            Entry(2, request.VictoryRoyale);
        }
        if (_dust != null)
        {
            canvas.DrawBitmap(_dust, SKRect.Create(x, y - gap / 2, gap, gap), ImageUtils.Resize);
            Text(request.SummonLabel, fontSmall, Ice, x + gap, y, end - x - gap);
        }
    }

    private float Counter(float right, float center, float height, SKColor color, string count, string? label = null)
    {
        using var font = new SKFont(display, height * (label == null ? .72f : .48f));
        var width = label == null ? Math.Max(height, font.MeasureText(count) + height * .38f) : height * 1.76f;
        var left = right - width;
        canvas.Save();
        canvas.Translate(left, center);
        canvas.Skew(-.16f, 0);
        _paint.Color = color;
        DrawBadge(canvas, SKRect.Create(0, -height / 2, width, height), _paint);
        canvas.Restore();
        if (label != null)
        {
            using var caption = new SKFont(medium, height * .26f);
            Text(label.ToUpperInvariant(), caption, Ink, left + width * .12f, center - height * .24f, width * .8f, true);
            center += height * .14f;
            left -= height * .02f;
        }
        Text(count, font, Ink, left + width * .06f, center, width * .88f, true);
        return left - height * .26f;
    }

    private async Task DrawTimeline(CultureInfo locale)
    {
        var dateIcon = await assets.GetBitmap("Assets/Images/Sprites/T_UI_SpriteCalendar_DateIcon.png");
        var timer = await assets.GetBitmap("Assets/Images/Shop/timer_icon.png");
        using var dateFont = new SKFont(display, 38);
        using var dayFont = new SKFont(display, 68);
        using var label = new SKFont(display, 48);
        using var small = new SKFont(medium, 33);
        const int shaft = 126;
        var right = TimelineLeft + grid.Rows[0].Columns * (CardWidth + Gap);
        using var upcoming = SKShader.CreateLinearGradient(new(TimelineLeft, 0), new(right, 0),
            [new SKColor(5, 102, 110), new SKColor(15, 58, 103)], SKShaderTileMode.Clamp);
        using var leaving = SKShader.CreateLinearGradient(new(TimelineLeft, 0), new(right, 0),
            [new SKColor(135, 44, 75), new SKColor(47, 42, 102)], SKShaderTileMode.Clamp);
        var previous = 0f;
        var offset = 0;
        foreach (var day in grid.Rows.GroupBy(r => r.Season.Date))
        {
            var first = day.First();
            if (first.Left != TimelineLeft + offset)
            {
                offset = first.Left - TimelineLeft;
                previous = 0;
            }
            canvas.Save();
            canvas.Translate(offset, 0);
            var top = first.Top - Gap;
            var bottom = day.Last().Bottom + Gap;
            var center = (top + bottom) / 2f;
            _paint.Color = Ink.WithAlpha(180);
            canvas.DrawRoundRect(238, top, right - 238, bottom - top, 24, 24, _paint);
            if (day.Key is { } date)
            {
                if (previous > 0)
                {
                    _paint.Color = Ice.WithAlpha(130);
                    canvas.DrawRect(shaft - 2, previous + 125, 4, center - previous - 250, _paint);
                }
                previous = center;
                Text(date.ToString("MMM yyyy", locale).ToUpper(locale), dateFont, SKColors.White, 22, center - 92, 208, true);
                if (dateIcon != null) canvas.DrawBitmap(dateIcon, SKRect.Create(shaft - 65, center - 65, 130, 130), ImageUtils.Resize);
                Text(date.Day.ToString(locale), dayFont, dateIcon == null ? SKColors.White : Ink, 66, center + 12, 120, true);
                Text(date.ToString("dddd", locale).ToUpper(locale), small, Ice, 19, center + 97, 214, true);
            }
            foreach (var row in day)
            {
                var y = (row.Top + row.Bottom) / 2f;
                var color = row.Season.Upcoming ? Mint : new SKColor(255, 133, 125);
                _paint.Color = SKColors.White;
                _paint.Shader = row.Season.Upcoming ? upcoming : leaving;
                canvas.DrawRoundRect(246, row.Top - 6, right - 254, row.Bottom - row.Top + 12, 18, 18, _paint);
                _paint.Shader = null;
                _paint.Color = color;
                canvas.DrawRoundRect(246, row.Top + 6, 12, row.Bottom - row.Top - 12, 6, 6, _paint);
                var time = row.Season.Points;
                var centerY = string.IsNullOrEmpty(time) ? y : y - 29;
                DrawBadge(canvas, SKRect.Create(269, centerY - 38, 265, 76), _paint);
                Text(row.Season.Name.ToUpper(locale), label, Ink, 279, centerY, 245, true);
                if (!string.IsNullOrEmpty(time))
                {
                    if (timer != null) canvas.DrawBitmap(timer, SKRect.Create(285, y + 24, 42, 42), ImageUtils.Resize);
                    Text(time, small, SKColors.White, 335, y + 45, 196);
                }
            }
            canvas.Restore();
        }
    }

    private void DrawSection(Row row)
    {
        var y = row.Top - grid.Section * .51f;
        using var name = new SKFont(display, grid.Section * .48f);
        var start = Margin + Text(row.Season.Name.ToUpperInvariant(), name, Gold,
            Margin, y, grid.Width * .45f) + 26;
        var end = grid.Width - Margin;
        if (row.Season.Points is { Length: > 0 } points)
        {
            using var font = new SKFont(medium, grid.Section * .34f);
            _paint.Color = SKColors.White;
            var text = new ImageText(points, font, _paint);
            var width = Math.Min(text.Width, grid.Width * .42f);
            text.Draw(canvas, end - width, y, width, font.Size);
            end -= (int)width + 26;
        }
        _paint.Color = Ice.WithAlpha(100);
        canvas.DrawRect(start, y - 1, end - start, 2, _paint);
    }

    private void DrawFamilies(SpriteCard[] items, SpriteFamilies families, CultureInfo locale)
    {
        using var title = new SKFont(display, 40);
        using var compact = new SKFont(display, 31);
        using var number = new SKFont(medium, 30);
        foreach (var panel in families.Panels)
        {
            var item = items[panel.Start];
            var point = families.Positions[panel.Start];
            var y = point.Y - SpriteFamilies.Caption;
            _paint.Color = Ink.WithAlpha(175);
            canvas.DrawRoundRect(point.X - Gap, y, panel.Width, SpriteFamilies.Caption + CardHeight + Gap, 27, 27, _paint);
            var center = y + SpriteFamilies.Caption / 2f;
            var x = point.X + 8;
            var end = point.X + panel.Width - 2 * Gap - 8;
            var name = (item.FamilyName ?? item.Name).ToUpper(locale);
            if (panel.Count == 1)
            {
                _paint.Color = SKColors.White;
                var (first, last) = new ImageText(name, compact, _paint).WrapTitle(end - x);
                first?.Draw(canvas, x, center - 13, end - x, 24, true);
                last.Draw(canvas, x, first == null ? center : center + 13, end - x, 24, true);
                continue;
            }
            if (item.DexNumber is { } dex)
                x += Text($"#{dex:000}", number, Ice, x, center, 92) + 18;
            Text(name, title, SKColors.White, x, center, end - x);
        }
    }

    private void DrawCard(Sprites request, SpriteCard item, string name, SKBitmap? icon, SKBitmap? background,
        SKColor accent, CultureInfo locale)
    {
        var missing = !item.Unrevealed && !(item.GroupFound > 0 || item.Found) && request.PlayerName != null;
        if (item.Unrevealed)
        {
            icon = _question;
            background = null;
            accent = Mint;
        }
        if (item.GroupFound is > 0)
        {
            var complete = item.GroupMastered == item.Additional + 1;
            var count = complete ? item.GroupMastered : item.GroupFound;
            var label = complete ? request.MasteredLabel : request.FoundLabel;
            OwnershipFrame.DrawAndClip(canvas, CardWidth, CardHeight, display,
                $"{count}/{item.Additional + 1} {label}", complete, _masteryCrown);
        }
        else if (item.Found)
        {
            var mastered = item.Mastered == true;
            var label = item.LevelProgress is { } level
                ? $"{request.LevelLabel} {level.Level}"
                : mastered ? request.MasteredLabel : request.OwnedLabel;
            var xp = item.LevelProgress switch
            {
                { Earned: { } earned, Required: { } required } =>
                    $"{earned.ToString("N0", locale)}/{required.ToString("N0", locale)} XP",
                null when request.Deck => null,
                _ => item.Xp is { } total ? $"{total.ToString("N0", locale)} XP" : null
            };
            OwnershipFrame.DrawAndClip(canvas, CardWidth, CardHeight, xp == null ? display : medium,
                label, mastered, _masteryCrown, value: xp);
        }
        canvas.ClipRoundRect(_clip, antialias: true);
        _paint.Color = Ink;
        canvas.DrawRect(0, 0, CardWidth, CardHeight, item.Rarity == "mythic" ? _mythic : _paint);
        if (background != null) canvas.DrawBitmap(background, 0, 0, SKSamplingOptions.Default);
        if (item.Unrevealed)
        {
            _paint.Color = new SKColor(72, 107, 181);
            canvas.DrawRect(0, 0, CardWidth, CardHeight, _paint);
        }
        if (missing) canvas.DrawRect(0, 0, CardWidth, CardHeight, _missingTint);

        _paint.Color = SKColors.White;
        var (first, last) = new ImageText(name, _title, _paint).WrapTitle(236);
        var nameY = request.PlayerName == null || item.Unrevealed ? 268 : CardHeight - OwnershipFrame.StripHeight - 25;
        var extra = (first == null ? 0 : 25) + Math.Max(0, 253 - nameY);
        if (icon == null)
        {
            using var placeholder = new SKFont(display, 110);
            Text("?", placeholder, SKColors.White, 0, 109 - extra / 2f, CardWidth, true);
        }
        else
        {
            var size = item.Unrevealed ? 148 : (item.Starter || item.Equipped ? 190 : 222) - extra;
            if (missing) _paint.Color = SKColors.White.WithAlpha(215);
            canvas.DrawBitmap(icon, SKRect.Create((CardWidth - size) / 2f, item.Unrevealed ? 32 : 1, size, size), ImageUtils.Resize,
                missing ? _paint : null);
        }

        canvas.Save();
        canvas.Skew(0, -.04f);
        _paint.Color = missing ? accent.WithAlpha(140) : accent;
        canvas.DrawRect(0, 225 - extra, CardWidth, 6, _paint);
        _paint.Color = Ink;
        canvas.DrawRect(0, 230 - extra, CardWidth, CardHeight, _paint);
        canvas.Restore();
        _paint.Color = SKColors.White;
        first?.Draw(canvas, 10, nameY - 26, 236, 24, true);
        last.Draw(canvas, 10, nameY, 236, 25, true);
        if (missing)
            OwnershipFrame.DrawMissing(canvas, CardWidth, CardHeight, display, request.MissingLabel);

        if (item.NeedsSummon && _dust != null)
        {
            _paint.Color = Ink.WithAlpha(190);
            canvas.DrawCircle(30, 30, 20, _paint);
            canvas.DrawBitmap(_dust, SKRect.Create(13, 13, 34, 34), ImageUtils.Resize);
        }
        if (item.Starter || item.Equipped)
        {
            var status = (item.Starter, item.Equipped) switch
            {
                (true, true) => $"{request.Starter} + {request.Equipped}",
                (true, _) => request.Starter,
                _ => request.Equipped
            };
            Tag(status.ToUpperInvariant(), 10, 181 - extra, Gold, Ink);
        }
        if (item.Additional > 0)
            Tag($"+{item.Additional}", 178, 181 - extra, Ice, Ink);
        var stamps = item.Stamps ?? 0;
        if ((stamps & 1) != 0) Stamp(1, 202, 31, 1);
        if ((stamps & 2) != 0) Stamp(2, 202, (stamps & 1) == 0 ? 31 : 78, 1);
    }

    private void Stamp(int flag, float left, float center, float scale)
    {
        canvas.Save();
        canvas.Translate(left, center - 22 * scale);
        canvas.Scale(scale);
        using var builder = new SKPathBuilder();
        builder.AddPoly([new(22, 0), new(43, 10), new(40, 33), new(22, 45), new(4, 33), new(1, 10)], true);
        using var shield = builder.Detach();
        _paint.Color = Ink;
        canvas.DrawPath(shield, _paint);
        _paint.Color = flag == 1 ? Ice : Gold;
        _paint.Style = SKPaintStyle.Stroke;
        _paint.StrokeWidth = 3;
        canvas.DrawPath(shield, _paint);
        _paint.Style = SKPaintStyle.Fill;
        if (flag == 1)
            Text("1", _title, Ice, 8, 22, 28, true);
        else
        {
            _paint.Style = SKPaintStyle.Stroke;
            canvas.DrawRoundRect(10, 14, 24, 10, 4, 4, _paint);
            _paint.Style = SKPaintStyle.Fill;
            canvas.DrawRoundRect(15, 11, 14, 17, 5, 5, _paint);
            canvas.DrawRect(15, 11, 14, 6, _paint);
            canvas.DrawRect(20, 26, 4, 5, _paint);
            canvas.DrawRect(15, 30, 14, 3, _paint);
        }
        canvas.Restore();
    }

    private void Tag(string value, float x, float y, SKColor background, SKColor color)
    {
        using var font = new SKFont(display, 23);
        var width = Math.Min(232, font.MeasureText(value) + 24);
        _paint.Color = background;
        DrawBadge(canvas, SKRect.Create(x, y, width, 34), _paint);
        Text(value, font, color, x + 7, y + 17, width - 14, true);
    }

    private float Text(string value, SKFont font, SKColor color, float x, float y, float width, bool centered = false)
    {
        _paint.Color = color;
        return new ImageText(value, font, _paint).Draw(canvas, x, y, width, font.Size, centered);
    }

    public void Dispose()
    {
        _missingTint.Dispose();
        _mythic.Dispose();
        _title.Dispose();
        _clip.Dispose();
        _paint.Dispose();
    }
}
