using GrifballWebApp.Domain.League;

namespace GrifballWebApp.Application.MatchPlanner;

/// <summary>What a season's calendar shows: its matches that have a time, the playoffs' too, and its own dates.</summary>
public class SeasonCalendarDto
{
    /// <summary>The season's own dates; null for one imported from the historical archive, whose dates are only its matches'.</summary>
    public required SeasonCalendarDatesDto? Dates { get; set; }
    /// <summary>The matches that have a time, soonest first. A BYE is never played, so it is not one.</summary>
    public required List<CalendarMatchDto> Matches { get; set; }
}

/// <summary>When a season's signups, draft and play begin and end.</summary>
public class SeasonCalendarDatesDto
{
    public required DateTime SignupsOpen { get; set; }
    public required DateTime SignupsClose { get; set; }
    public required DateTime DraftStart { get; set; }
    public required DateTime SeasonStart { get; set; }
    public required DateTime SeasonEnd { get; set; }
}

/// <summary>A match on a season's calendar. A side whose team is not known yet (a bracket slot) has no team.</summary>
public class CalendarMatchDto
{
    public required int SeasonMatchID { get; set; }
    public required DateTime Time { get; set; }
    /// <summary>A match of the playoff bracket, not of the regular season.</summary>
    public required bool Playoffs { get; set; }
    public required int? HomeTeamID { get; set; }
    public required string? HomeTeamName { get; set; }
    public required int? HomeScore { get; set; }
    public required SeasonMatchResult? HomeResult { get; set; }
    public required int? AwayTeamID { get; set; }
    public required string? AwayTeamName { get; set; }
    public required int? AwayScore { get; set; }
    public required SeasonMatchResult? AwayResult { get; set; }
    /// <summary>How many times an approved reschedule request moved the match.</summary>
    public required int TimesRescheduled { get; set; }
}
