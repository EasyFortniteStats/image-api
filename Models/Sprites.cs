using System.ComponentModel.DataAnnotations;

namespace EasyFortniteStats_ImageApi.Models;

public sealed class Sprites
{
    public bool Deck { get; set; }
    public SpriteDeckTotals? DeckTotals { get; set; }
    [MaxLength(128)] public string? PlayerName { get; set; }
    [MaxLength(128)] public string? UserName { get; set; }
    [MaxLength(32)] public string Locale { get; set; } = "en";
    [MaxLength(80)] public string? Title { get; set; }
    [MaxLength(64)] public string OwnedLabel { get; set; } = "Owned";
    [MaxLength(64)] public string MissingLabel { get; set; } = "Missing";
    [MaxLength(64)] public string FoundLabel { get; set; } = "Found";
    [MaxLength(64)] public string MasteredLabel { get; set; } = "Mastered";
    [MaxLength(64)] public string LevelLabel { get; set; } = "Lvl";
    [MaxLength(64)] public string Starter { get; set; } = "Starter";
    [MaxLength(64)] public string Equipped { get; set; } = "Equipped";
    [MaxLength(64)] public string FirstEdition { get; set; } = "First Edition";
    [MaxLength(64)] public string VictoryRoyale { get; set; } = "Victory Royale";
    [Length(1, 8)] public required SpriteSeason[] Seasons { get; set; }
}

public sealed class SpriteDeckTotals
{
    [Range(1, 512)] public required int Total { get; set; }
    [Range(0, 512)] public required int Found { get; set; }
    [Range(0, 512)] public required int Mastered { get; set; }
    [Range(0, 512)] public required int Unmastered { get; set; }

    internal int Unknown => Found - Mastered - Unmastered;

    internal static SpriteDeckTotals FromCards(IEnumerable<SpriteCard> cards)
    {
        var items = cards.ToArray();
        return new SpriteDeckTotals
        {
            Total = items.Length,
            Found = items.Count(i => i.Count > 0),
            Mastered = items.Count(i => i.Mastered == true),
            Unmastered = items.Count(i => i.Count > 0 && i.Mastered == false)
        };
    }

    internal bool Includes(SpriteDeckTotals visible) =>
        Total - Found >= visible.Total - visible.Found &&
        Mastered >= visible.Mastered && Unmastered >= visible.Unmastered && Unknown >= visible.Unknown;
}

public sealed class SpriteSeason
{
    [MaxLength(80)] public required string Name { get; set; }
    [MaxLength(128)] public string? Points { get; set; }
    [MinLength(1)] public required SpriteCard[] Items { get; set; }
}

public sealed class SpriteCard
{
    [MaxLength(256)] public required string Name { get; set; }
    [MaxLength(32)] public string? Rarity { get; set; }
    [MaxLength(256_000)] public byte[]? Image { get; set; }
    [Range(0, int.MaxValue)] public int Count { get; set; }
    public bool? Mastered { get; set; }
    [Range(0, int.MaxValue)] public int? Xp { get; set; }
    public SpriteLevelProgress? LevelProgress { get; set; }
    [Range(0, int.MaxValue)] public int? Stamps { get; set; }
    public bool Starter { get; set; }
    public bool Equipped { get; set; }
}

public sealed class SpriteLevelProgress
{
    [Range(1, 5)] public required int Level { get; set; }
    [Range(0, int.MaxValue)] public int? Earned { get; set; }
    [Range(1, int.MaxValue)] public int? Required { get; set; }

    internal bool IsValidFor(SpriteCard card) =>
        card.Count > 0 && card.Xp is { } xp && card.Mastered is { } mastered &&
        (Level == 5
            ? mastered && Earned == null && Required == null
            : Earned <= xp && Earned < Required);
}
