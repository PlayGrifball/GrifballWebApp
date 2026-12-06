using GrifballWebApp.Application.Database;
using GrifballWebApp.Domain.League;

using Microsoft.EntityFrameworkCore;

namespace GrifballWebApp.Application.TeamStandings;

public class TeamStandingsService
{
    private readonly IApplicationDbContext _context;
    public TeamStandingsService(IApplicationDbContext context)
    {
        _context = context;
    }

    /// <summary>A team's record and where its source spreadsheet placed it.</summary>
    private sealed class StandingRecord : TeamRecord
    {
        public int? Rank { get; init; }
        public int? Finish { get; init; }
    }

    /// <summary>
    /// The season's teams by their records, most wins first; a season whose source spreadsheet ranks its teams in one table
    /// (each rank once, at least half its teams ranked) in the sheet's order, its tiebreakers included, the teams it doesn't
    /// rank last. Several divisions' tables rank from 1st each, and a sheet that seeds only a few teams (or ties two)
    /// doesn't order the season: those keep the records' order. A tournament whose sheet gives where its teams finished is
    /// in that order (its ranks are the seeds going into its bracket, not a result).
    /// </summary>
    public async Task<TeamStandingDto[]> GetTeamStandings(int seasonID, CancellationToken ct = default)
    {
        var records = await _context.Teams
            .AsNoTracking().AsSplitQuery()
            .Where(t => t.SeasonID == seasonID)
            .Select(TeamRecord.Select(t => new StandingRecord { Rank = t.ArchivedRank, Finish = t.ArchivedFinish }))
            .ToArrayAsync(ct);
        var tournament = await _context.Seasons.AnyAsync(s => s.SeasonID == seasonID && s.Format == SeasonFormat.Tournament, ct);
        var ranks = records.Select(r => r.Rank).OfType<int>().ToList();
        var bySheet = ranks.Count > 0 && ranks.Count * 2 >= records.Length && ranks.Distinct().Count() == ranks.Count;
        var ordered = (tournament && records.Any(r => r.Finish is not null)) switch
        {
            true => records.OrderBy(r => r.Finish ?? int.MaxValue).ThenByDescending(r => r.Wins).ThenBy(r => r.Losses),
            false when bySheet => records.OrderBy(r => r.Rank ?? int.MaxValue).ThenByDescending(r => r.Wins).ThenBy(r => r.Losses),
            _ => records.OrderByDescending(r => r.Wins).ThenBy(r => r.Losses),
        };
        return ordered.Select(r => new TeamStandingDto
        {
            TeamID = r.TeamID,
            TeamName = r.TeamName,
            Wins = r.Wins,
            Losses = r.Losses,
            RecordFromSource = r.FromSource,
            Finish = r.Finish,
        }).ToArray();
    }

    /// <summary>
    /// The season's standings after each week of its regular season (not its bracket), from its decided matches: a week is
    /// seven days from the season's start, a match is in the week it was scheduled for, and the teams are placed by wins,
    /// then losses, then name, as the standings place them (a forfeit a loss). Empty for a season without such a match (one
    /// whose records come from its spreadsheet).
    /// </summary>
    public async Task<StandingsRaceDto> GetRaceAsync(int seasonID, CancellationToken ct = default)
    {
        var start = await _context.Seasons.AsNoTracking().Where(s => s.SeasonID == seasonID).Select(s => (DateTime?)s.SeasonStart).FirstOrDefaultAsync(ct);
        if (start is null)
            return new StandingsRaceDto();
        var teams = await _context.Teams.AsNoTracking()
            .Where(t => t.SeasonID == seasonID)
            .Select(t => new { t.TeamID, t.TeamName })
            .ToListAsync(ct);
        var matches = await _context.SeasonMatches.AsNoTracking()
            .Where(m => m.SeasonID == seasonID && m.BracketMatch == null && m.ScheduledTime != null
                && m.HomeTeamID != null && m.AwayTeamID != null && m.HomeTeamResult != null && m.AwayTeamResult != null)
            .Select(m => new { Time = m.ScheduledTime!.Value, Home = m.HomeTeamID!.Value, Away = m.AwayTeamID!.Value, m.HomeTeamResult, m.AwayTeamResult })
            .ToListAsync(ct);
        if (matches.Count == 0)
            return new StandingsRaceDto();

        static bool Won(SeasonMatchResult? r) => r == SeasonMatchResult.Won;
        static bool Lost(SeasonMatchResult? r) => r is SeasonMatchResult.Loss or SeasonMatchResult.Forfeit;
        var weekOf = matches.ToLookup(m => Math.Max(1, (int)Math.Floor((m.Time - start.Value).TotalDays / 7) + 1));
        var weeks = weekOf.Select(w => w.Key).Order().ToList();
        var wins = teams.ToDictionary(t => t.TeamID, _ => 0);
        var losses = teams.ToDictionary(t => t.TeamID, _ => 0);
        var race = teams.ToDictionary(t => t.TeamID, t => new StandingsRaceTeamDto { TeamID = t.TeamID, TeamName = t.TeamName });
        foreach (var week in weeks)
        {
            foreach (var m in weekOf[week])
            {
                if (wins.ContainsKey(m.Home))
                {
                    wins[m.Home] += Won(m.HomeTeamResult) ? 1 : 0;
                    losses[m.Home] += Lost(m.HomeTeamResult) ? 1 : 0;
                }
                if (wins.ContainsKey(m.Away))
                {
                    wins[m.Away] += Won(m.AwayTeamResult) ? 1 : 0;
                    losses[m.Away] += Lost(m.AwayTeamResult) ? 1 : 0;
                }
            }
            var placed = teams.OrderByDescending(t => wins[t.TeamID]).ThenBy(t => losses[t.TeamID]).ThenBy(t => t.TeamName, StringComparer.OrdinalIgnoreCase).ToList();
            for (var i = 0; i < placed.Count; i++)
            {
                var team = race[placed[i].TeamID];
                team.Places.Add(i + 1);
                team.Wins.Add(wins[placed[i].TeamID]);
            }
        }
        return new StandingsRaceDto { Weeks = weeks, Teams = race.Values.OrderBy(t => t.Places[^1]).ToList() };
    }
}
