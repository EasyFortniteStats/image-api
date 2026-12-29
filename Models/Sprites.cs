using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace EasyFortniteStats_ImageApi.Models;

public sealed class Sprites
{
    public bool Deck { get; set; }
    public bool Calendar { get; set; }
    [MaxLength(64)] public string AvailableLabel { get; set; } = "Scheduled";
    public SpriteDeckTotals? DeckTotals { get; set; }
    [MaxLength(128)] public string? PlayerName { get; set; }
    [MaxLength(128)] public string? UserName { get; set; }
    [MaxLength(32)] public string Locale { get; set; } = "en";
    [MaxLength(80)] public string? Title { get; set; }
    [MaxLength(64)] public string OwnedLabel { get; set; } = "Found";
    [MaxLength(64)] public string SummonLabel { get; set; } = "Summon";
    [MaxLength(64)] public string MissingLabel { get; set; } = "Missing";
    [MaxLength(64)] public string FoundLabel { get; set; } = "Found";
    [MaxLength(64)] public string MasteredLabel { get; set; } = "Mastered";
    [MaxLength(64)] public string LevelLabel { get; set; } = "Lvl";
    [MaxLength(64)] public string Starter { get; set; } = "Starter";
    [MaxLength(64)] public string Equipped { get; set; } = "Equipped";
    [MaxLength(64)] public string FirstEdition { get; set; } = "First Edition";
    [MaxLength(64)] public string VictoryRoyale { get; set; } = "Victory Royale";
    [Length(1, 32)] public required SpriteSeason[] Seasons { get; set; }
}

public sealed class SpriteDeckTotals
{
    [Range(0, 512)] public required int Total { get; set; }
    [Range(0, 512)] public required int Found { get; set; }
    [Range(0, 512)] public required int Mastered { get; set; }
    [Range(0, 512)] public required int Unmastered { get; set; }

    internal int Unknown => Found - Mastered - Unmastered;

    internal static SpriteDeckTotals FromCards(IEnumerable<SpriteCard> cards)
    {
        var items = cards.Where(i => !i.Unrevealed).ToArray();
        return new SpriteDeckTotals
        {
            Total = items.Length,
            Found = items.Count(i => i.Found),
            Mastered = items.Count(i => i.Mastered == true),
            Unmastered = items.Count(i => i.Found && i.Mastered == false)
        };
    }

    internal bool Includes(SpriteDeckTotals visible) =>
        Total - Found >= visible.Total - visible.Found &&
        Mastered >= visible.Mastered && Unmastered >= visible.Unmastered && Unknown >= visible.Unknown;
}

public sealed class SpriteSeason
{
    public DateOnly? Date { get; set; }
    public bool Upcoming { get; set; }
    [MaxLength(80)] public required string Name { get; set; }
    [MaxLength(128)] public string? Points { get; set; }
    [MinLength(1)] public required SpriteCard[] Items { get; set; }
}

public enum SpriteState { Missing = 0, Discovered = 1, InStash = 2 }

public sealed class SpriteCard
{
    [MaxLength(256)] public required string Name { get; set; }
    [Range(1, int.MaxValue)] public int? DexNumber { get; set; }
    [MaxLength(256)] public string? FamilyName { get; set; }
    [MaxLength(256)] public string? VariantLabel { get; set; }
    [MaxLength(32)] public string? Rarity { get; set; }
    [MaxLength(256_000)] public byte[]? Image { get; set; }
    // Keep the inventory wire name for existing clients.
    [JsonPropertyName("count"), EnumDataType(typeof(SpriteState))]
    public SpriteState State { get; set; }
    internal bool Found => State is SpriteState.Discovered or SpriteState.InStash;
    public bool? Mastered { get; set; }
    [Range(0, int.MaxValue)] public int? Xp { get; set; }
    public SpriteLevelProgress? LevelProgress { get; set; }
    [Range(0, int.MaxValue)] public int? Stamps { get; set; }
    public bool Starter { get; set; }
    public bool Equipped { get; set; }
    [Range(0, 512)] public int? GroupFound { get; set; }
    [Range(0, 512)] public int? GroupMastered { get; set; }
    public bool Unrevealed { get; set; }
    [Range(0, 512)] public int Additional { get; set; }
    public bool InRotation { get; set; }
    internal bool NeedsSummon => InRotation && State == SpriteState.Discovered && !Equipped;
}

public sealed class SpriteLevelProgress
{
    [Range(1, 5)] public required int Level { get; set; }
    [Range(0, int.MaxValue)] public int? Earned { get; set; }
    [Range(1, int.MaxValue)] public int? Required { get; set; }

    internal bool IsValidFor(SpriteCard card) =>
        card.Found && card.Xp is { } xp && card.Mastered is { } mastered &&
        (Level == 5
            ? mastered && Earned == null && Required == null
            : Earned <= xp && Earned < Required);
}
