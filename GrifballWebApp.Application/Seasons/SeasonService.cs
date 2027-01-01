using GrifballWebApp.Application.Database;
using GrifballWebApp.Domain.League;
using GrifballWebApp.Domain.Players;
using GrifballWebApp.Domain.Shared;
using Microsoft.EntityFrameworkCore;
using System.Linq.Expressions;
using GrifballWebApp.Application.Dtos;
using GrifballWebApp.Application.Extensions;
using GrifballWebApp.Application.Queries;
using GrifballWebApp.Application.QueryableExtensions;
using GrifballWebApp.Application.Sorting;
using GrifballWebApp.Application.Stats;
using GrifballWebApp.Application.TeamStandings;

namespace GrifballWebApp.Application.Seasons;

public class SeasonService
{
    private readonly IApplicationDbContext _context;
    private readonly TimeProvider _time;
    private readonly SeasonStatsService _stats;
    private readonly SeasonVisibility _visibility;
    public SeasonService(IApplicationDbContext context, SeasonStatsService stats, SeasonVisibility visibility, TimeProvider? time = null)
    {
        _visibility = visibility;
        _time = time ?? TimeProvider.System;
        _context = context;
        _stats = stats;
    }

    public Task<int> GetCurrentSeasonID(CancellationToken ct = default)
    {
        return _context.Seasons
            .Where(Season.RunningAt(_time.GetUtcNow().UtcDateTime))
            .Select(season => season.SeasonID)
            .FirstOrDefaultAsync(ct);
    }

    /// <summary>
    /// The season a page, command or tool means when it names none, for <paramref name="purpose"/>, among those
    /// <paramref name="viewer"/> may see (<see cref="SeasonVisibility.Visible"/>): the running one, the one that ended last
    /// and the next to start, in the purpose's order. A season not announced yet is never a player's or a signed-out
    /// caller's. 0 when there is none.
    /// </summary>
    public async Task<int> GetDefaultSeasonID(SeasonPurpose purpose, SeasonViewer viewer, CancellationToken ct = default)
    {
        var now = _time.GetUtcNow().UtcDateTime;
        Func<Task<int>> running = () => GetCurrentSeasonID(ct);
        Func<Task<int>> endedLast = () => _context.Seasons.Where(Season.StartedAt(now))
            .OrderByDescending(x => x.SeasonStart).ThenByDescending(x => x.SeasonID).Select(x => x.SeasonID).FirstOrDefaultAsync(ct);
        Func<Task<int>> next = () => _visibility.Visible(viewer).Where(Season.NotStartedAt(now))
            .OrderBy(x => x.SeasonStart).ThenBy(x => x.SeasonID).Select(x => x.SeasonID).FirstOrDefaultAsync(ct);
        var order = purpose switch
        {
            SeasonPurpose.Upcoming => new[] { next, running, endedLast },
            SeasonPurpose.Active => [running, next, endedLast],
            _ => [running, endedLast, next],
        };
        foreach (var find in order)
        {
            if (await find() is var id and not 0)
                return id;
        }
        return 0;
    }

    public Task<string?> GetSeasonName(int seasonID, CancellationToken ct = default)
    {
        return _context.Seasons
            .Where(season => season.SeasonID == seasonID)
            .Select(season => season.SeasonName)
            .FirstOrDefaultAsync(ct);
    }

    /// <summary>Whether the season was imported from the historical archive: it is over, and a match of it without a result or a
    /// time has none on record rather than one to come.</summary>
    public Task<bool> IsImported(int seasonID, CancellationToken ct = default)
        => _context.Seasons.Where(Season.ImportedFromArchive).AnyAsync(s => s.SeasonID == seasonID, ct);

    /// <summary>The season's page header: what it is, its champions and how much data of each kind it has. Null when
    /// there is no such season.</summary>
    public async Task<SeasonSummaryDto?> GetSeasonSummary(int seasonID, CancellationToken ct = default)
    {
        var summary = await _context.Seasons.AsNoTracking()
            .Where(s => s.SeasonID == seasonID)
            .Select(SeasonInfoDto.Select(_time.GetUtcNow().UtcDateTime, s => new SeasonSummaryDto
            {
                TeamCount = s.Teams.Count,
                SignupCount = s.SeasonSignups.Count,
                MatchCount = s.SeasonMatches.Count(m => m.BracketMatch == null),
                BracketMatchCount = s.SeasonMatches.Count(m => m.BracketMatch != null),
                ScheduledBracketMatchCount = s.SeasonMatches.Count(m => m.BracketMatch != null && m.ScheduledTime != null
                    && m.HomeTeamResult != SeasonMatchResult.Bye && m.AwayTeamResult != SeasonMatchResult.Bye),
            }))
            .AsSplitQuery()
            .FirstOrDefaultAsync(ct);
        if (summary is null)
            return null;
        summary.Champions = (await GetChampions([seasonID], ct)).GetValueOrDefault(seasonID) ?? [];
        summary.Awards = await GetAwards(seasonID, ct);
        // Whether the players are voting on awards now: the page links to the ballot
        var voting = await _context.Seasons.AsNoTracking().Where(s => s.SeasonID == seasonID)
            .Select(s => new { s.AwardVotingOpenedAt, s.AwardVotingClosesAt, s.AwardVotingClosedAt }).FirstAsync(ct);
        summary.AwardVotingOpen = voting.AwardVotingOpenedAt is not null && voting.AwardVotingClosedAt is null && _time.GetUtcNow().UtcDateTime < voting.AwardVotingClosesAt;
        summary.AwardVotingClosesAt = summary.AwardVotingOpen ? voting.AwardVotingClosesAt : null;
        summary.PlayerStatCount = (await _stats.GetAsync(seasonID: seasonID, ct: ct)).Count;
        summary.HasRules = await _context.SeasonRules.AsNoTracking().AnyAsync(r => r.SeasonID == seasonID && r.PublishedAt != null, ct);
        return summary;
    }

    /// <summary>A team's player as <see cref="GetSeasonTeams"/> reads them.</summary>
    private sealed class RosterRow
    {
        public int TeamPlayerID { get; init; }
        public int UserID { get; init; }
        public string? Gamertag { get; init; }
        public string? Discord { get; init; }
        public string? DisplayName { get; init; }
        public string? UserName { get; init; }
        public int? DraftCaptainOrder { get; init; }
        public int? DraftRound { get; init; }
        public int? DraftPick { get; init; }
        public int? WinningBid { get; init; }
        public bool IsCaptain { get; init; }
        public string? Region { get; init; }
    }

    private static readonly Expression<Func<TeamPlayer, RosterRow>> RosterRowOf = tp => new RosterRow
    {
        TeamPlayerID = tp.TeamPlayerID,
        UserID = tp.UserID,
        Gamertag = tp.User.XboxUser != null ? tp.User.XboxUser.Gamertag : null,
        Discord = tp.User.DiscordUser != null ? tp.User.DiscordUser.DiscordUsername : null,
        DisplayName = tp.User.DisplayName,
        UserName = tp.User.UserName,
        DraftCaptainOrder = tp.DraftCaptainOrder,
        DraftRound = tp.DraftRound,
        DraftPick = tp.DraftPick,
        WinningBid = tp.WinningBid,
        IsCaptain = tp.CaptainTeam != null || tp.DraftCaptainOrder != null || (tp.Team.CaptainID != null && tp.Team.CaptainID == tp.TeamPlayerID),
        Region = tp.User.Region != null ? tp.User.Region.RegionName : null,
    };

    /// <summary>
    /// The season's teams and their rosters: records (calculated from matches or from source sheets), championship titles,
    /// and players (captains first, draft order). Null when there is no such season.
    /// </summary>
    public async Task<List<SeasonTeamDto>?> GetSeasonTeams(int seasonID, CancellationToken ct = default)
    {
        var seasonExists = await _context.Seasons.AnyAsync(s => s.SeasonID == seasonID, ct);
        if (!seasonExists)
            return null;

        var rawTeams = await _context.Teams
            .AsNoTracking()
            .AsSplitQuery()
            .Where(t => t.SeasonID == seasonID)
            .Select(ModelRules.Inline((Team t) => new
            {
                t.TeamID,
                t.TeamName,
                // Unplayed matches: none for a team whose record is its source spreadsheet's
                TBD = t.Apply(Team.HasArchivedRecord)
                    ? 0
                    : t.HomeMatches.AsQueryable().Count(SeasonMatch.Undecided) + t.AwayMatches.AsQueryable().Count(SeasonMatch.Undecided),
                Titles = t.PlayerChampionships.Select(c => c.Tier).Distinct().ToList(),
                CaptainOrder = t.Captain != null ? t.Captain.DraftCaptainOrder : t.TeamPlayers.Where(tp => tp.DraftCaptainOrder != null).Select(tp => tp.DraftCaptainOrder).FirstOrDefault(),
                Players = t.TeamPlayers.AsQueryable().Select(RosterRowOf).ToList(),
            }))
            .ToListAsync(ct);

        // Counted as the standings and the team page count it
        var records = await _context.Teams
            .AsNoTracking()
            .AsSplitQuery()
            .Where(t => t.SeasonID == seasonID)
            .Select(TeamRecord.Of)
            .ToDictionaryAsync(r => r.TeamID, ct);

        var result = rawTeams.Select(t => new SeasonTeamDto
        {
            TeamID = t.TeamID,
            TeamName = t.TeamName,
            Wins = records[t.TeamID].Wins,
            Losses = records[t.TeamID].Losses,
            TBD = t.TBD,
            RecordFromSource = records[t.TeamID].FromSource,
            Titles = t.Titles,
            DraftCaptainOrder = t.CaptainOrder,
            Players = t.Players.Select(p => new SeasonTeamMemberDto
            {
                TeamPlayerID = p.TeamPlayerID,
                UserID = p.UserID,
                Gamertag = UserNames.Pick(p.Gamertag, p.Discord, p.DisplayName, p.UserName),
                IsCaptain = p.IsCaptain,
                DraftCaptainOrder = p.DraftCaptainOrder,
                DraftRound = p.DraftRound,
                DraftPick = p.DraftPick,
                WinningBid = p.WinningBid,
                Region = p.Region,
            })
            .OrderBy(p => p.IsCaptain ? 0 : 1)
            .ThenBy(p => p.DraftRound ?? int.MaxValue)
            .ThenBy(p => p.DraftPick ?? int.MaxValue)
            .ThenBy(p => p.Gamertag)
            .ToList(),
        })
        .OrderBy(t => t.Titles.Count > 0 ? 0 : 1)
        .ThenByDescending(t => t.Wins)
        .ThenBy(t => t.Losses)
        .ThenBy(t => t.DraftCaptainOrder ?? int.MaxValue)
        .ThenBy(t => t.TeamName)
        .ToList();

        return result;
    }

    /// <summary>Every player's stats of the season (regular season and playoffs, each team), most goals first:
    /// from its games where it has them, otherwise the totals stored for it (<see cref="SeasonStatsService"/>). Each row
    /// has the player's averages over the rows the client puts together (both phases on its team; every team in its phase;
    /// the whole season), which the client can't count (they need betrayals). Counted over every team's rows, whatever
    /// <paramref name="teamID"/> keeps.</summary>
    public async Task<List<SeasonPlayerStatDto>> GetSeasonPlayerStats(int seasonID, int? teamID = null, CancellationToken ct = default)
    {
        var lines = await _stats.GetAsync(seasonID: seasonID, ct: ct);
        var onTeam = AveragesBy(lines, l => (l.UserID, l.TeamID));
        var inPhase = AveragesBy(lines, l => (l.UserID, l.IsPlayoffs));
        var inSeason = AveragesBy(lines, l => l.UserID);
        return lines.Where(l => teamID is null || l.TeamID == teamID).Select(l =>
            {
                var row = SeasonPlayerStatDto.From<SeasonPlayerStatDto>(l);
                var team = onTeam[(l.UserID, l.TeamID)];
                var phase = inPhase[(l.UserID, l.IsPlayoffs)];
                var season = inSeason[l.UserID];
                (row.AllPhasesBattingAverage, row.AllPhasesScoringAverage, row.AllPhasesCombinedAverage) = (team?.Batting, team?.Scoring, team?.Combined);
                (row.PlayerPhaseBattingAverage, row.PlayerPhaseScoringAverage, row.PlayerPhaseCombinedAverage) = (phase?.Batting, phase?.Scoring, phase?.Combined);
                (row.PlayerSeasonBattingAverage, row.PlayerSeasonScoringAverage, row.PlayerSeasonCombinedAverage) = (season?.Batting, season?.Scoring, season?.Combined);
                return row;
            })
            .OrderByDescending(s => s.Goals)
            .ThenByDescending(s => s.Kills)
            .ThenBy(s => s.Gamertag)
            .ThenBy(s => s.IsPlayoffs)
            .ToList();
    }

    /// <summary>grifball.com's averages of each group of lines (<see cref="StatMath.GrifballComAveragesOver"/>).</summary>
    private static Dictionary<TKey, (decimal Batting, decimal Scoring, decimal Combined)?> AveragesBy<TKey>(List<SeasonStatLine> lines, Func<SeasonStatLine, TKey> key)
        where TKey : notnull
        => lines.GroupBy(key).ToDictionary(g => g.Key, g => StatMath.GrifballComAveragesOver(g.ToList()));

    /// <summary>
    /// The season list: every season <paramref name="viewer"/> may see (<see cref="SeasonVisibility.Visible"/>: started or
    /// announced; staff, the ones not announced yet too), imported or played in the app alike, filtered by league, game,
    /// format, year and whether it has ended. Latest end first unless sorted otherwise.
    /// </summary>
    public async Task<PaginationResult<SeasonListItemDto>> GetSeasons(SeasonListFilter filter, SeasonViewer viewer = SeasonViewer.Public, CancellationToken ct = default)
    {
        var now = _time.GetUtcNow().UtcDateTime;
        var seasons = _visibility.Visible(viewer);
        if (filter.LeagueID is not null)
            seasons = seasons.Where(s => s.LeagueID == filter.LeagueID);
        if (filter.GameVersionID is not null)
            seasons = seasons.Where(s => s.GameVersionID == filter.GameVersionID);
        if (filter.Ended is bool ended)
            seasons = seasons.Where(ended ? Season.EndedAt(now) : Season.NotEndedAt(now));
        if (filter.Format is not null)
            seasons = seasons.Where(s => s.Format == filter.Format);
        if (filter.Year is int year)
            seasons = seasons.Where(s => s.SeasonStart.Year == year);

        var query = seasons.Select(SeasonInfoDto.Select(now, s => new SeasonListItemDto { TeamCount = s.Teams.Count }));
        query = filter.SortColumn is null || filter.SortDirection is null or SortDirection.None
            ? query.OrderByDescending(s => s.End).ThenByDescending(s => s.SeasonID)
            : query.OrderBy(filter);
        var page = await query.PaginationResult(filter, ct);

        var ids = page.Results.Select(s => s.SeasonID).ToList();
        // A season's players: its rosters' (those who left too), its stats' and its games' (a player can have stats without a team)
        var rostered = await _context.Teams.Memberships().Where(tp => ids.Contains(tp.SeasonID))
            .Select(tp => new { tp.SeasonID, tp.UserID }).ToListAsync(ct);
        var withStats = await _context.PlayerSeasonStats.AsNoTracking().Where(s => ids.Contains(s.SeasonID))
            .Select(s => new { s.SeasonID, s.UserID }).ToListAsync(ct);
        var inGames = await PlayerGameStatsQuery.Query(_context).Where(g => ids.Contains(g.SeasonID))
            .Select(g => new { g.SeasonID, g.UserID }).Distinct().ToListAsync(ct);
        var players = rostered.Concat(withStats).Concat(inGames).Distinct().GroupBy(p => p.SeasonID).ToDictionary(g => g.Key, g => g.Count());
        var champions = await GetChampions(ids, ct);
        var teams = (await _context.Teams.AsNoTracking().Where(t => ids.Contains(t.SeasonID))
                .Select(t => new { t.SeasonID, t.TeamName }).ToListAsync(ct))
            .GroupBy(t => t.SeasonID)
            .ToDictionary(g => g.Key, g => g.Select(t => t.TeamName).Order(StringComparer.OrdinalIgnoreCase).ToList());
        foreach (var season in page.Results)
        {
            season.PlayerCount = players.GetValueOrDefault(season.SeasonID);
            season.Champions = champions.GetValueOrDefault(season.SeasonID) ?? [];
            season.TeamNames = teams.GetValueOrDefault(season.SeasonID) ?? [];
        }
        return page;
    }

    /// <summary>The season's published awards (those staff still prepare are theirs alone, <see cref="SeasonAwardService"/>): the archive's in
    /// its source's order, then the ones staff gave in theirs, each with its winners.</summary>
    private async Task<List<SeasonAwardDto>> GetAwards(int seasonID, CancellationToken ct)
    {
        var awards = await _context.Seasons.Awards()
            .Where(a => a.SeasonID == seasonID && !a.IsDraft)
            .OrderBy(a => a.GivenByStaff).ThenBy(a => a.Position).ThenBy(a => a.SeasonAwardID)
            .Select(a => new { a.Name, a.Position, Winner = new SeasonAwardWinnerDto { UserID = a.UserID, TeamID = a.TeamID, Name = a.WinnerName, TeamName = a.Team != null ? a.Team.TeamName : null, Value = a.Value } })
            .ToListAsync(ct);
        return awards.GroupBy(a => a.Name, StringComparer.OrdinalIgnoreCase)
            .Select(award => new SeasonAwardDto { Name = award.First().Name, Winners = award.Select(a => a.Winner).ToList() })
            .ToList();
    }

    /// <summary>The seasons' champions, by season: each tier's team and the players who hold its title, captain first.</summary>
    private async Task<Dictionary<int, List<SeasonChampionDto>>> GetChampions(List<int> seasonIDs, CancellationToken ct)
    {
        var titles = await _context.Seasons.Championships()
            .Where(c => seasonIDs.Contains(c.SeasonID))
            .Select(c => new { c.SeasonID, c.Tier, c.TeamID, c.Team.TeamName, c.UserID, c.GamertagUsed, c.IsCaptain, c.PlayerChampionshipID })
            .ToListAsync(ct);
        return titles.GroupBy(c => c.SeasonID).ToDictionary(
            season => season.Key,
            season => season.GroupBy(c => new { c.Tier, c.TeamID, c.TeamName })
                .OrderBy(t => t.Min(c => c.PlayerChampionshipID))
                .Select(t => new SeasonChampionDto
                {
                    Tier = t.Key.Tier,
                    TeamID = t.Key.TeamID,
                    TeamName = t.Key.TeamName,
                    Roster = t.OrderByDescending(c => c.IsCaptain).ThenBy(c => c.PlayerChampionshipID)
                        .Select(c => new ChampionPlayerDto { UserID = c.UserID, Gamertag = c.GamertagUsed, IsCaptain = c.IsCaptain })
                        .ToList(),
                })
                .ToList());
    }
}
