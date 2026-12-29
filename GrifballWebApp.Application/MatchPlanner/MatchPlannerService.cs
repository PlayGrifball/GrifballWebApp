using GrifballWebApp.Application.Database;
using GrifballWebApp.Application.EventOrganizer;
using GrifballWebApp.Domain.League;
using GrifballWebApp.Domain.Players;
using Microsoft.EntityFrameworkCore;
using System.Linq;
using GrifballWebApp.Application.Queries;

namespace GrifballWebApp.Application.MatchPlanner;

public class MatchPlannerService
{
    private readonly IApplicationDbContext _grifballContext;
    public MatchPlannerService(IApplicationDbContext grifballContext)
    {
        _grifballContext = grifballContext;
    }

    /// <summary>What making a season's matches again is told while one has been played.</summary>
    public const string PlayedMatches = "This season's matches have been played: making them again would delete their results. Undo or remove them first.";

    public async Task CreateSeasonMatches(int seasonID, int homeMatchesPerTeam, int bestOf, CancellationToken ct = default)
    {
        using var t = await _grifballContext.Database.BeginTransactionAsync(ct);
        var regularSeason = _grifballContext.SeasonMatches.Where(x => x.SeasonID == seasonID && x.BracketMatch == null);
        // The matches are made again from scratch: never over ones already played, whose results would go with them
        if (await regularSeason.AnyAsync(SeasonMatch.Played, ct))
            throw new SeasonRefusedException(PlayedMatches, StatusCodes.Status409Conflict);
        await _grifballContext.RecordedGames.DeleteManualForAsync(regularSeason, ct);
        // Each match gone says so (its page hears of it), with the save below
        foreach (var gone in await regularSeason.ToListAsync(ct))
            gone.Cancel();
        await regularSeason.ExecuteDeleteAsync(ct);

        var teams = await _grifballContext.Teams.Where(t => t.SeasonID == seasonID).ToListAsync(ct);

        var newMatches = new List<SeasonMatch>();

        // Each team should have 1 home game against the other teams
        foreach (var homeTeam in teams)
        {
            for (int i = 1; i <= homeMatchesPerTeam; i++)
            {
                foreach (var awayTeam in teams.Where(team => team != homeTeam))
                {
                    var newMatch = SeasonMatch.Between(seasonID, homeTeam.TeamID, awayTeam.TeamID, bestOf);
                    newMatches.Add(newMatch);
                }
            }
        }


        _grifballContext.SeasonMatches.AddRange(newMatches);
        await _grifballContext.SaveChangesAsync(ct);

        await t.CommitAsync(ct);
    }

    public async Task<List<UnscheduledMatchDto>> GetUnscheduledMatches(int seasonID, CancellationToken ct = default)
    {
        var seasonMatches = await _grifballContext.SeasonMatches.AsSplitQuery().AsNoTracking()
            .Include(x => x.HomeTeam!.Captain.User.XboxUser)
            .Include(x => x.AwayTeam!.Captain.User.XboxUser)
            .Include(x => x.HomeTeam!.Captain.User.DiscordUser)
            .Include(x => x.AwayTeam!.Captain.User.DiscordUser)
            .Where(sm => sm.SeasonID == seasonID && sm.BracketMatch == null && sm.ScheduledTime == null)
            .ToListAsync(ct);

        var ordered = seasonMatches
            .OrderBy(x => TeamLabel(x.HomeTeam))
            .ThenBy(x => TeamLabel(x.AwayTeam))
            .Select(x => new UnscheduledMatchDto()
            {
                SeasonMatchID = x.SeasonMatchID,
                HomeCaptain = CaptainName(x.HomeTeam),
                AwayCaptain = CaptainName(x.AwayTeam),
                HomeTeam = TeamLabel(x.HomeTeam),
                AwayTeam = TeamLabel(x.AwayTeam),
                Complete = x.IsDecided,
            });
        return ordered.ToList();
    }

    public async Task<List<ScheduledMatchDto>> GetScheduledMatches(int seasonID, CancellationToken ct = default)
    {
        var seasonMatches = await _grifballContext.SeasonMatches.AsSplitQuery().AsNoTracking()
            .Include(x => x.HomeTeam!.Captain.User.XboxUser)
            .Include(x => x.AwayTeam!.Captain.User.XboxUser)
            .Include(x => x.HomeTeam!.Captain.User.DiscordUser)
            .Include(x => x.AwayTeam!.Captain.User.DiscordUser)
            .Where(sm => sm.SeasonID == seasonID && sm.BracketMatch == null && sm.ScheduledTime != null)
            .ToListAsync(ct);

        var ordered = seasonMatches
            .OrderBy(x => x.ScheduledTime)
            .Select(x => new ScheduledMatchDto()
            {
                SeasonMatchID = x.SeasonMatchID,
                HomeCaptain = CaptainName(x.HomeTeam),
                AwayCaptain = CaptainName(x.AwayTeam),
                HomeTeam = TeamLabel(x.HomeTeam),
                AwayTeam = TeamLabel(x.AwayTeam),
                Complete = x.IsDecided,
                Time = x.ScheduledTime ?? throw new Exception("No time on season match")
            });
        return ordered.ToList();
    }

    /// <summary>
    /// The season's calendar: every match with a time, the playoffs' too (unlike <see cref="GetScheduledMatches"/>), and the
    /// season's own dates. Empty for a season that isn't there.
    /// </summary>
    public async Task<SeasonCalendarDto> GetSeasonCalendar(int seasonID, CancellationToken ct = default)
    {
        var dates = await _grifballContext.Seasons.AsNoTracking()
            .Where(s => s.SeasonID == seasonID && s.HistoricalSourceID == null)
            .Select(s => new SeasonCalendarDatesDto
            {
                SignupsOpen = s.SignupsOpen,
                SignupsClose = s.SignupsClose,
                DraftStart = s.DraftStart,
                SeasonStart = s.SeasonStart,
                SeasonEnd = s.SeasonEnd,
            })
            .FirstOrDefaultAsync(ct);
        var matches = await _grifballContext.SeasonMatches.AsNoTracking()
            .Where(m => m.SeasonID == seasonID && m.ScheduledTime != null)
            .Where(m => m.HomeTeamResult != SeasonMatchResult.Bye && m.AwayTeamResult != SeasonMatchResult.Bye)
            .OrderBy(m => m.ScheduledTime)
            .ThenBy(m => m.SeasonMatchID)
            .Select(m => new CalendarMatchDto
            {
                SeasonMatchID = m.SeasonMatchID,
                Time = m.ScheduledTime!.Value,
                Playoffs = m.BracketMatch != null,
                HomeTeamID = m.HomeTeamID,
                HomeTeamName = m.HomeTeam!.TeamName,
                HomeScore = m.HomeTeamScore,
                HomeResult = m.HomeTeamResult,
                AwayTeamID = m.AwayTeamID,
                AwayTeamName = m.AwayTeam!.TeamName,
                AwayScore = m.AwayTeamScore,
                AwayResult = m.AwayTeamResult,
                TimesRescheduled = m.Reschedules.AsQueryable().Count(MatchReschedule.MovedItsMatch),
            })
            .ToListAsync(ct);
        return new SeasonCalendarDto { Dates = dates, Matches = matches };
    }

    /// <summary>
    /// What the app calls a captain elsewhere (TeamService): gamertag, else Discord name, display name or user name. A captain
    /// without an Xbox account used to make the whole list fail. Empty for a team not known (<see cref="UnknownTeam"/>).
    /// </summary>
    private static string CaptainName(Team? team)
    {
        var user = team?.Captain?.User;
        return user?.XboxUser?.Gamertag ?? user?.DiscordUser?.DiscordUsername ?? user?.DisplayName ?? user?.UserName ?? "";
    }

    /// <summary>What a side without a team is called: a regular match is made with both, so only an imported one lacks a team,
    /// which its source didn't tell.</summary>
    public const string UnknownTeam = "Unknown team";

    /// <summary>A team as the schedule shows it: "Asking Alexandra (Hells Angel cx)"; a team without a captain (most imported
    /// seasons) or named after its captain is its name alone.</summary>
    private static string TeamLabel(Team? team)
    {
        if (team is null)
            return UnknownTeam;
        var captain = CaptainName(team);
        return captain.Length == 0 || team.TeamName.Contains(captain, StringComparison.OrdinalIgnoreCase) ? team.TeamName : $"{team.TeamName} ({captain})";
    }

    /// <summary>
    /// Staff set a match's time (or clear it): set, whatever the season's rules say, and what is wrong with it returned as
    /// warnings (<see cref="Scheduling.ScheduleChecker"/>); none for a time cleared, or a match without both teams. Null when
    /// there's no such match.
    /// </summary>
    public async Task<IReadOnlyList<Scheduling.ScheduleConflict>?> UpdateMatchTime(UpdateMatchTimeDto dto, CancellationToken ct = default)
    {
        var seasonMatch = await _grifballContext.SeasonMatches.Where(x => x.SeasonMatchID == dto.SeasonMatchID).FirstOrDefaultAsync(ct);

        if (seasonMatch is null)
            return null;

        var conflicts = dto.Time is { } time
            ? await new Scheduling.SchedulingService(_grifballContext, TimeProvider.System).CheckAsync(seasonMatch.SeasonMatchID, time, ct) ?? []
            : [];
        seasonMatch.ScheduleAt(dto.Time);

        await _grifballContext.SaveChangesAsync(ct);
        return conflicts;
    }
}
