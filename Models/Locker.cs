namespace EasyFortniteStats_ImageApi.Models;

public sealed class Locker
{
    public required string RequestId { get; set; }
    public required string Locale { get; set; }
    public required string PlayerName { get; set; }
    public required string UserName { get; set; }
    public required LockerItem[] Items { get; set; }
}

public sealed class LockerItem
{
    public required string Id { get; set; }
    public required string Name { get; set; }
    public required string Description { get; set; }
    public required string Rarity { get; set; }
    public required string RarityColor { get; set; }
    public string? ImageUrl { get; set; }
    public string? Marker { get; set; }
    public SourceType SourceType { get; set; }
    public required string Source { get; set; }
}

public enum SourceType
{
    VBucks = 1,
    BattlePassPaid = 2,
    BattlePassFree = 3,
    Other = 0
}
