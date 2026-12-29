using AsyncKeyedLock;
using EasyFortniteStats_ImageApi.Models;
using Microsoft.AspNetCore.Mvc;
using SkiaSharp;

namespace EasyFortniteStats_ImageApi.Controllers;

[ApiController]
[Route("sprites")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class SpritesImageController(AsyncKeyedLocker<string> locks, SharedAssets assets) : ControllerBase
{
    [HttpPost]
    public async Task<IActionResult> Post(Sprites request, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(request.PlayerName)) request.PlayerName = null;
        var anonymous = request.PlayerName == null;
        if (anonymous) request.UserName = null;
        if (request.Calendar && !request.Deck)
            return BadRequest("Calendar groups require deck mode.");
        if (!request.Calendar && anonymous && (!request.Deck || request.Seasons.Length != 1))
            return BadRequest("A public deck must contain one season.");
        if (!request.Deck && request.Seasons.Length > 8)
            return BadRequest("Provide up to eight seasons for an inventory.");
        if (request.Seasons.Any(s => s is null || string.IsNullOrWhiteSpace(s.Name) ||
                s.Items.Any(i => i is null || string.IsNullOrWhiteSpace(i.Name))) ||
            request.Seasons.Sum(s => s.Items.Length) > 512)
            return BadRequest("Provide up to 512 Sprite variants grouped by season.");
        if (request.Seasons.Any(s => request.Calendar
                ? s.Items.Any(i => i.InRotation == s.Upcoming)
                : s.Upcoming || s.Date != null))
            return BadRequest("Calendar groups must separate active and upcoming Sprites.");
        foreach (var card in request.Seasons.SelectMany(s => s.Items))
        {
            if (card.GroupFound != null || card.GroupMastered != null)
            {
                if (!request.Calendar || anonymous || card.Unrevealed || card.Additional == 0 ||
                    card.GroupFound is not int found || card.GroupMastered is not int mastered ||
                    mastered > found || found > card.Additional + 1 || (card.Found && found == 0))
                    return BadRequest("Invalid grouped Sprite progress.");
            }
            if (card.Unrevealed && (!request.Calendar || card.InRotation || card.Found))
                return BadRequest("Unrevealed Sprites can only be upcoming calendar entries.");
            if (card.Found && anonymous)
                return BadRequest("Only personalized decks can show found Sprites.");
            if (card.LevelProgress is { } level && !level.IsValidFor(card))
                return BadRequest("Provide within-level XP for levels 1–4 or only the level at the cap.");
            if (!card.Found && (!request.Deck || card.Mastered == true || card.Xp != null ||
                                card.Stamps != null || card.Starter || card.Equipped))
                return BadRequest("Only found Sprites can have progress.");
        }

        if (request.DeckTotals is { } totals &&
            (!request.Deck || anonymous || !totals.Includes(SpriteDeckTotals.FromCards(request.Seasons.SelectMany(s => s.Items)))))
            return BadRequest("Deck totals must include all visible variants in a personalized deck.");

        // Bound peak raster memory independently of the locker and shop queues.
        using var slot = await locks.LockAsync("sprites", token);
        var grid = new SpriteGrid(request.Seasons, anonymous, request.Calendar);
        using var bitmap = new SKBitmap(grid.ImageInfo());
        using var canvas = new SKCanvas(bitmap);
        canvas.Scale((float)bitmap.Width / grid.Width, (float)bitmap.Height / grid.Height);
        using var renderer = new SpriteRenderer(canvas, grid, assets, await assets.DisplayFont(), await assets.MediumFont());
        await renderer.Draw(request, token);
        for (var quality = 96; quality >= 48; quality -= 6)
        {
            token.ThrowIfCancellationRequested();
            var data = bitmap.Encode(SKEncodedImageFormat.Jpeg, quality);
            if (data.Size < 10_000_000) return File(data.AsStream(true), "image/jpeg");
            data.Dispose();
        }
        return Problem("Sprite image exceeds the Discord upload limit.");
    }
}
