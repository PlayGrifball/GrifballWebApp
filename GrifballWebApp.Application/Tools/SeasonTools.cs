using System.ComponentModel;
using GrifballWebApp.Application.Availability;
using GrifballWebApp.Application.Brackets;
using GrifballWebApp.Application.Dtos;
using GrifballWebApp.Application.Grades;
using GrifballWebApp.Application.MatchPlanner;
using GrifballWebApp.Application.Seasons;
using GrifballWebApp.Application.Signups;
using GrifballWebApp.Application.TeamStandings;
using GrifballWebApp.Domain.League;

namespace GrifballWebApp.Application.Tools;

/// <summary>A season's schedule: the matches with a time, and those still waiting for one.</summary>
public sealed record SeasonScheduleDto(List<ScheduledMatchDto> Scheduled, List<UnscheduledMatchDto> Unscheduled);

/// <summary>A winning team in <see cref="SeasonTools.ListSeasons"/>: <c>get_team</c> has its players.</summary>
public sealed record SeasonWinner(string Tier, int TeamID, string TeamName);

/// <summary>
/// A season in <see cref="SeasonTools.ListSeasons"/>: enough to pick one and say who won it. The season list page's rows carry every team's name and
/// each champion's roster too, which filled a small chat model's context with one page.
/// </summary>
public sealed record SeasonRow(int SeasonID, string SeasonName, string LeagueName, string? GameVersionName, string? Division, SeasonFormat Format,
    DateTime Start, DateTime End, bool HasEnded, int TeamCount, int PlayerCount, List<SeasonWinner> Champions)
{
    public static SeasonRow Of(SeasonListItemDto season) => new(season.SeasonID, season.SeasonName, season.LeagueName, season.GameVersionName,
        season.Division, season.Format, season.Start, season.End, season.HasEnded, season.TeamCount, season.PlayerCount,
        [.. season.Champions.Select(c => new SeasonWinner(c.Tier, c.TeamID, c.TeamName))]);
}

/// <summary>
/// Seasons: what the season pages show, open to everyone on the site, as the caller sees them: a season not announced yet
/// is a commissioner's or sysadmin's alone (<see cref="SeasonVisibility"/>). A season left out is the one its purpose means
/// (<see cref="SeasonService.GetDefaultSeasonID"/>).
/// </summary>
public class SeasonTools
{
    private const int PageSize = 10;

    private readonly ToolCaller _caller;
    private readonly SeasonService _seasons;
    private readonly SeasonVisibility _visibility;
    private readonly TeamStandingsService _standings;
    private readonly MatchPlannerService _matchPlanner;
    private readonly GradesService _grades;
    private readonly SignupsService _signups;
    private readonly IBracketService _brackets;
    private readonly Draft.DraftHelperService _draft;
    private readonly AvailabilityService _availability;

    public SeasonTools(ToolCaller caller, SeasonService seasons, SeasonVisibility visibility, TeamStandingsService standings,
        MatchPlannerService matchPlanner, GradesService grades, SignupsService signups, IBracketService brackets, Draft.DraftHelperService draft,
        AvailabilityService availability)
    {
        _availability = availability;
        _draft = draft;
        _caller = caller;
        _seasons = seasons;
        _visibility = visibility;
        _standings = standings;
        _matchPlanner = matchPlanner;
        _grades = grades;
        _signups = signups;
        _brackets = brackets;
    }

    /// <summary>The refusal when no season is named and none is running or announced.</summary>
    public const string NoSeasonYet = "No season is running or announced yet.";

    /// <summary>
    /// The season asked for, if the caller may see it (one not announced yet is no season to anyone but staff), or the one
    /// <paramref name="purpose"/> means: the slash commands' default too. A <see cref="ToolException"/> when there is none.
    /// </summary>
    private async Task<int> SeasonOrDefault(int? seasonID, SeasonPurpose purpose, CancellationToken ct)
    {
        if (seasonID is int id)
            return await _visibility.CanSeeSeason(id, _caller.Viewer, ct) ? id : throw new ToolException($"There is no season {id}: list_seasons has their IDs.");
        var season = await _seasons.GetDefaultSeasonID(purpose, _caller.Viewer, ct);
        return season != 0 ? season : throw new ToolException(NoSeasonYet);
    }

    [Description("Lists the league's seasons, latest end date first, 10 to a page: each one's ID, name, league, game, dates, whether it has ended and the teams that won it.")]
    public async Task<PaginationResult<SeasonRow>> ListSeasons([Description("The page, from 1.")] int page = 1, CancellationToken ct = default)
    {
        var seasons = await _seasons.GetSeasons(new SeasonListFilter { PageNumber = page, PageSize = PageSize }, _caller.Viewer, ct);
        return new PaginationResult<SeasonRow> { TotalCount = seasons.TotalCount, Results = [.. seasons.Results.Select(SeasonRow.Of)] };
    }

    [Description("A season's summary: its league, format, dates, how many teams, signups and matches it has, and its champions.")]
    public async Task<SeasonSummaryDto> GetSeason([Description("The season's ID; left out, the running season, else the one that ended last.")] int? seasonID = null, CancellationToken ct = default)
        => (await _seasons.GetSeasonSummary(await SeasonOrDefault(seasonID, SeasonPurpose.Current, ct), ct))!;

    [Description("A season's standings: each team's wins and losses, best first.")]
    public async Task<TeamStandingDto[]> GetSeasonStandings([Description("The season's ID; left out, the running season, else the one that ended last.")] int? seasonID = null, CancellationToken ct = default)
        => await _standings.GetTeamStandings(await SeasonOrDefault(seasonID, SeasonPurpose.Current, ct), ct);

    [Description("A season's schedule: its matches with a time (and whether each is complete), and those not scheduled yet.")]
    public async Task<SeasonScheduleDto> GetSeasonSchedule([Description("The season's ID; left out, the running season, else the one that ended last.")] int? seasonID = null, CancellationToken ct = default)
    {
        var id = await SeasonOrDefault(seasonID, SeasonPurpose.Current, ct);
        return new SeasonScheduleDto(await _matchPlanner.GetScheduledMatches(id, ct), await _matchPlanner.GetUnscheduledMatches(id, ct));
    }

    [Description("Each player's stats in a season (goals, kills, deaths, wins, K/D and more), or one team's players only.")]
    public async Task<List<SeasonPlayerStatDto>> GetSeasonPlayerStats(
        [Description("The season's ID; left out, the running season, else the one that ended last.")] int? seasonID = null,
        [Description("Only this team's players; left out, every player.")] int? teamID = null,
        CancellationToken ct = default)
        => await _seasons.GetSeasonPlayerStats(await SeasonOrDefault(seasonID, SeasonPurpose.Current, ct), teamID, ct);

    [Description("A season's player grades: each player's totals, per-minute rates and letter grades.")]
    public async Task<GradesDto> GetSeasonGrades([Description("The season's ID; left out, the running season, else the one that ended last.")] int? seasonID = null, CancellationToken ct = default)
        => await _grades.GetGrades(await SeasonOrDefault(seasonID, SeasonPurpose.Current, ct), ct);

    [Description("The times a season's matches can be played, as /availability show gives them: each day of the week and its times, in league time (US Eastern). Players pick theirs on the signup form.")]
    public async Task<Availability.TimeslotDto[]> GetSeasonAvailability([Description("The season's ID; left out, the next season to start, else the running one.")] int? seasonID = null, CancellationToken ct = default)
        => [.. (await _availability.GetSeasonAvailability(await SeasonOrDefault(seasonID, SeasonPurpose.Upcoming, ct), ct)).OrderBy(t => t.DayOfWeek).ThenBy(t => t.Time)];

    [Description("Who signed up for a season, and whether each will captain.")]
    public async Task<List<SignupResponseDto>> GetSeasonSignups([Description("The season's ID; left out, the next season to start, else the running one.")] int? seasonID = null, CancellationToken ct = default)
        => await _signups.GetSignups(await SeasonOrDefault(seasonID, SeasonPurpose.Upcoming, ct), ct);

    [Description("The draft's suggested picks for a team (the one on deck unless one is named), best first: each player's score (0 to 1) and "
        + "why, from how they have played against the rest of the pool, the team's short timeslots they can play, and the captain's region.")]
    public async Task<Draft.DraftSuggestions> SuggestDraftPicks(
        [Description("The season's ID; left out, the next season to start, else the running one.")] int? seasonID = null,
        [Description("The team's ID (get_season_standings lists them); left out, the team on deck.")] int? teamID = null,
        [Description("How many, 1 to 10; left out, 5.")] int count = Draft.DraftHelperService.DefaultSuggestions,
        CancellationToken ct = default)
        => await _draft.SuggestAsync(await SeasonOrDefault(seasonID, SeasonPurpose.Upcoming, ct), teamID, Math.Clamp(count, 1, 10), ct)
            ?? throw new ToolException("There is no team to suggest picks for: the season has no captains yet, or no such team.");

    [Description("A season's playoff bracket: its winners' and losers' rounds, each match's teams and result, and the grand final.")]
    public async Task<BracketDto> GetSeasonBracket([Description("The season's ID; left out, the running season, else the one that ended last.")] int? seasonID = null, CancellationToken ct = default)
        => await _brackets.GetBracketsAsync(await SeasonOrDefault(seasonID, SeasonPurpose.Current, ct), ct);
}
