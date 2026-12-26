namespace EasyFortniteStats_ImageApi.Models;

public class ProgressBar
{
    public float Progress { get; set; }
    public required string Text { get; set; }
    public string? BarText { get; set; }
    public string[]? GradientColors { get; set; }
}

public class Drop
{
    public required string Locale { get; set; }
    public string? LocationName { get; set; }
    public int X { get; set; }
    public int Y { get; set; }
}
