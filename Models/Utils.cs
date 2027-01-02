using System.ComponentModel.DataAnnotations;

namespace EasyFortniteStats_ImageApi.Models;

public class ProgressBar
{
    public float Progress { get; set; }
    [Required, Length(2, 2)] public required string[] GradientColors { get; set; }
}

public class Drop
{
    public required string Locale { get; set; }
    public string? LocationName { get; set; }
    public int X { get; set; }
    public int Y { get; set; }
}

public class IslandActivity
{
    [Required, Length(168, 168)] public required int?[] HourlyPeakPlayers { get; set; }
    [Required, Length(7, 7)] public required string[] DayLabels { get; set; }
    [Required, MaxLength(100)] public required string Title { get; set; }
    [Required, MaxLength(60)] public required string Period { get; set; }
}
