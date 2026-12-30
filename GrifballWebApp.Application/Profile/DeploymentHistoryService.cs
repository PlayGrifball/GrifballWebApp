using GrifballWebApp.Application.Database;
using GrifballWebApp.Domain.League;
using GrifballWebApp.Domain.Shared;
using Microsoft.EntityFrameworkCore;
using GrifballWebApp.Application.Seasons;
using GrifballWebApp.Application.TeamStandings;

namespace GrifballWebApp.Application.Profile;

/// <summary>A player's deployment history: every team they were rostered on, with its season, record and finish.</summary>
public class DeploymentHistoryService
{
    private readonly IApplicationDbContext _context;
    private readonly TimeProvider _time;

    public DeploymentHistoryService(IApplicationDbContext context, TimeProvider? time = null)
    {
        _time = time ?? TimeProvider.System;
        _context = context;
    }

    /// <summary>The user's teams, newest season first; null when there is no such user.</summary>
    public async Task<List<DeploymentHistoryDto>?> GetAsync(int userID, CancellationToken ct = default)
    {
        // Each team is one deployment, however often the player left it and came back
        var teams = await _context.Teams
            .AsNoTracking()
            .Where(t => t.TeamPlayers.Any(tp => tp.UserID == userID) || t.FormerPlayers.Any(tp => tp.UserID == userID))
            .Select(TeamRecord.Select(t => new DeploymentRow
            {
                SeasonID = t.SeasonID,
                IsCaptain = t.Apply(Team.CaptainedBy(userID)),
                IsOnTeam = t.TeamPlayers.Any(tp => tp.UserID == userID),
                LastLeftAt = t.FormerPlayers.Where(tp => tp.UserID == userID).Max(tp => (DateTime?)tp.LeftAt),
                ChampionshipTiers = t.PlayerChampionships.Select(c => c.Tier).Distinct().ToList(),
                OwnTiers = t.PlayerChampionships.Where(c => c.UserID == userID).Select(c => c.Tier).Distinct().ToList(),
                PlayedPlayoffs = t.HomeMatches.Any(m => m.BracketMatch != null)
                    || t.AwayMatches.Any(m => m.BracketMatch != null)
                    || t.PlayerSeasonStats.Any(s => s.IsPlayoffs),
            }))
            .ToListAsync(ct);
        // A player on no team still has a profile; only a user who does not exist has none
        if (teams.Count == 0)
            return await _context.Users.AnyAsync(u => u.Id == userID, ct) ? [] : null;

        var seasons = await SeasonInfoDto.LoadAsync(_context, teams.Select(t => t.SeasonID), _time.GetUtcNow().UtcDateTime, ct);

        return teams
            .Select(team =>
            {
                var season = seasons[team.SeasonID];
                var tiers = (team.IsOnTeam ? team.ChampionshipTiers : team.OwnTiers).Order(StringComparer.OrdinalIgnoreCase).ToList();
                return new DeploymentHistoryDto
                {
                    Season = season,
                    TeamID = team.TeamID,
                    TeamName = team.TeamName,
                    IsCaptain = team.IsCaptain,
                    Wins = team.Wins,
                    Losses = team.Losses,
                    RecordFromSource = team.FromSource,
                    Finish = FinishOf(season.Format, tiers.Count > 0, team.IsOnTeam && team.PlayedPlayoffs, season.HasEnded),
                    LeftAt = team.IsOnTeam ? null : team.LastLeftAt,
                    ChampionshipTiers = tiers,
                };
            })
            .OrderByDescending(d => d.Season.Start)
            .ThenByDescending(d => d.Season.SeasonID)
            .ThenBy(d => d.TeamName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// The best a team did: a title, then playoffs; otherwise the regular season once the season is over. A tournament is
    /// only a bracket, so no team in it played a regular season and its bracket is not "playoffs": a team without a title
    /// is eliminated once it is over.
    /// </summary>
    public static DeploymentFinish FinishOf(SeasonFormat format, bool champion, bool playedPlayoffs, bool seasonEnded) => (format, champion, playedPlayoffs, seasonEnded) switch
    {
        (_, true, _, _) => DeploymentFinish.Champion,
        (SeasonFormat.Tournament, _, _, true) => DeploymentFinish.Eliminated,
        (SeasonFormat.Tournament, _, _, false) => DeploymentFinish.InProgress,
        (_, _, true, _) => DeploymentFinish.Playoffs,
        (_, _, _, true) => DeploymentFinish.RegularSeason,
        _ => DeploymentFinish.InProgress,
    };

    /// <summary>A team of the player's: its record and what the deployment line needs besides.</summary>
    private sealed class DeploymentRow : TeamRecord
    {
        public int SeasonID { get; set; }
        public bool IsCaptain { get; set; }
        public bool IsOnTeam { get; set; }
        public DateTime? LastLeftAt { get; set; }
        public List<string> ChampionshipTiers { get; set; } = [];
        public List<string> OwnTiers { get; set; } = [];
        public bool PlayedPlayoffs { get; set; }
    }
}
