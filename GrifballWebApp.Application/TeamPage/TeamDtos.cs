using GrifballWebApp.Domain.League;

namespace GrifballWebApp.Application.TeamPage;

public class TeamDto
{
    public required string TeamName { get; set; }
    public required GrifballWebApp.Application.Seasons.SeasonInfoDto Season { get; set; }
    /// <summary>Wins and Losses are the source spreadsheet's (the season's matches are not in the app).</summary>
    public bool RecordFromSource { get; set; }
    /// <summary>The tiers whose title the team won.</summary>
    public string[] Titles { get; set; } = [];
    public required int Wins { get; set; }
    public required int Losses { get; set; }
    public required int TBD { get; set; }
    public required PlayerDto[] Players { get; set; }
    /// <summary>The players no longer on it, the last to leave first: one line for each time on the team.</summary>
    public FormerPlayerDto[] FormerPlayers { get; set; } = [];
    /// <summary>Staff change its roster here (Change roster) and players are traded: the season's draft is over, or the season has started. Never the archive's.</summary>
    public bool RosterOpen { get; set; }
    /// <summary>The draft board still works for the season: its draft is not over. Staff are told that using Change roster closes it for good.</summary>
    public bool DraftOpen { get; set; }
}

/// <summary>A time a player was on the team, now over, and why it ended: public, as is when.
/// Who made the change is the staff audit log's alone.</summary>
public class FormerPlayerDto
{
    public required int UserID { get; set; }
    public required string Gamertag { get; set; }
    /// <summary>When the player joined (UTC); null: not known.</summary>
    public DateTime? JoinedAt { get; set; }
    /// <summary>When the player left (UTC).</summary>
    public required DateTime LeftAt { get; set; }
    /// <summary>Why the player left: traded, quit the season early, banned or removed by staff. Public: who made the change is the staff audit log's.</summary>
    public required RosterLeave LeftBecause { get; set; }
}

public class PlayerDto
{
    public required int TeamPlayerID { get; set; }
    public required int UserID { get; set; }
    public required string Gamertag { get; set; }
    public required int? DraftCaptainOrder { get; set; }
    public required int? DraftRound { get; set; }
    /// <summary>What the team paid for the player in a bid draft; null: not bought.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? WinningBid { get; set; }
    /// <summary>The team's captain: its drafted captain, or the one its title names.</summary>
    public bool IsCaptain { get; set; }
    /// <summary>Where the player plays from.</summary>
    public string? Region { get; set; }
    /// <summary>When the player joined (UTC); null: not known.</summary>
    public DateTime? JoinedAt { get; set; }
    /// <summary>How the player joined; null: not known.</summary>
    public RosterJoin? JoinedBy { get; set; }
}

public class MatchDto
{
    public required int SeasonMatchID { get; set; }
    public required DateTime? ScheduledTime { get; set; }
    public required int BestOf { get; set; }
    public required int? Score { get; set; }
    public required SeasonMatchResult? Result { get; set; }
    public required int? OtherTeamID { get; set; }
    public required string? OtherTeamName { get; set; }
    public required int? OtherScore { get; set; }
    public required SeasonMatchResult? OtherResult { get; set; }
    /// <summary>A match of the playoff bracket, not of the regular season.</summary>
    public required bool Playoffs { get; set; }
    /// <summary>How many times an approved reschedule request moved the match.</summary>
    public required int TimesRescheduled { get; set; }
}
