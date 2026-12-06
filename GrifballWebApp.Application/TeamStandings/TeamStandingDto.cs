namespace GrifballWebApp.Application.TeamStandings;

public record TeamStandingDto
{
    public required int TeamID { get; set; }
    public required string TeamName { get; set; }
    public required int Wins { get; set; }
    public required int Losses { get; set; }
    /// <summary>The record is the source spreadsheet's: the season's matches are not in the app.</summary>
    public bool RecordFromSource { get; set; }
    /// <summary>The team's final place (1 for the champion) as the source spreadsheet gives it; null when it gives none.</summary>
    public int? Finish { get; set; }
}

/// <summary>A season's standings week by week: each team's place and wins at the end of every week of its regular season.</summary>
public class StandingsRaceDto
{
    /// <summary>The weeks of the regular season with a decided match, by number from the season's start (1: its first week).</summary>
    public List<int> Weeks { get; set; } = [];
    /// <summary>The season's teams, in their final order.</summary>
    public List<StandingsRaceTeamDto> Teams { get; set; } = [];
}

/// <summary>A team's place (1 the top) and wins after each week of <see cref="StandingsRaceDto.Weeks"/>.</summary>
public class StandingsRaceTeamDto
{
    public int TeamID { get; set; }
    public required string TeamName { get; set; }
    public List<int> Places { get; set; } = [];
    public List<int> Wins { get; set; } = [];
}
