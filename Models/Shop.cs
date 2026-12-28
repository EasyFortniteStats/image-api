using System.ComponentModel.DataAnnotations;

namespace EasyFortniteStats_ImageApi.Models;

public abstract class ShopImageRequest
{
    public string? BackgroundImagePath { get; init; }
    public HashSet<string>? OwnedOfferIds { get; init; }
    public string? OwnedLabel { get; init; }

    internal (string? Path, bool IsSection) Background =>
        this is ShopLayout layout && string.IsNullOrWhiteSpace(BackgroundImagePath)
            ? (layout.SectionBackgroundPath, true)
            : (BackgroundImagePath, false);
}

public sealed class Shop : ShopImageRequest
{
    public required string Date { get; init; }
    public required string Title { get; init; }
    public string? CreatorCodeTitle { get; init; }
    public string? CreatorCode { get; init; }
    public required ShopSection[] Sections { get; init; }
}

public sealed class ShopLayout : ShopImageRequest
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public string? SectionBackgroundPath { get; init; }
    public required ShopSection[] Sections { get; init; }
}

public sealed record ShopSection(string Id, string? Name, ShopEntry[] Entries);

public sealed class ShopEntry
{
    public required string Id { get; init; }
    public required string RegularPrice { get; init; }
    public required string FinalPrice { get; init; }
    public ShopEntryBanner? Banner { get; init; }
    public ShopTimer? Timer { get; init; }
    public float Size { get; init; }
    public string[]? BackgroundColors { get; init; }
    public string? TextBackgroundColor { get; init; }
    public required string Name { get; init; }
    public string? ImageType { get; init; }
    public string? ImageUrl { get; init; }
    public required string FallbackImageUrl { get; init; }
    public bool IsSpecial { get; init; }
}

public sealed record ShopEntryBanner(string Text, [MinLength(2)] string[] Colors);

public sealed record ShopTimer(string Text, bool LeavesNextReset);
