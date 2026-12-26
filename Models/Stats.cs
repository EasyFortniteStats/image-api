namespace EasyFortniteStats_ImageApi.Models;

public enum StatsType
{
    Normal = 0,
    Competitive = 1,
}

public class Stats
{
    public required string PlayerName { get; set; }
    public string[]? InputTypes { get; set; }
    public string TimeWindow { get; set; } = "lifetime";
    public string? SeasonLabel { get; set; }
    public bool IsVerified { get; set; }
    public string? UserName { get; set; }
    public string? BackgroundImagePath { get; set; }
    public required Playtime Playtime { get; set; }
    public float BattlePassLevel { get; set; }
    public required string[] BattlePassLevelBarColors { get; set; }
    public CompetitiveStats? Competitive { get; set; }
    public required StatsEntry Overall { get; set; }
    public required StatsEntry Solo { get; set; }
    public required StatsEntry Duos { get; set; }
    public required StatsEntry Trios { get; set; }
    public required StatsEntry Squads { get; set; }
    public StatsEntry? Teams { get; set; }

    // Older bot processes send a single input during rolling updates.
    public string? InputType { get; set; }
}

public class CompetitiveStats
{
    public RankedStatsEntry? Rank { get; set; }
    public string? Earnings { get; set; }
    public string? EpicPowerRanking { get; set; }
    public string? TrackerPowerRanking { get; set; }

    // Older clients only supplied Fortnite Tracker points.
    public string? PowerRanking { get; set; }

    // Both entries from the previous bot contain the same combined rank.
    public RankedStatsEntry[]? RankedStatsEntries { get; set; }
}

public class RankedStatsEntry
{
    public int CurrentDivision { get; set; }
    public required string CurrentDivisionName { get; set; }
    public int HighestDivision { get; set; }
    public required string HighestDivisionName { get; set; }
    public float Progress { get; set; }
    public string? Ranking { get; set; }

    public bool IsUnranked => CurrentDivision == 0 && HighestDivision == 0 && Progress == 0;
}

public class StatsEntry
{
    public required string MatchesPlayed { get; set; }
    public required string Wins { get; set; }
    public required string WinRatio { get; set; }
    public required string Kills { get; set; }
    public required string KD { get; set; }
    public string? Top25 { get; set; }
    public string? Top12 { get; set; }
    public string? Top6 { get; set; }
}

public class Playtime
{
    public required string Days { get; set; }
    public required string Hours { get; set; }
    public required string Minutes { get; set; }
}
