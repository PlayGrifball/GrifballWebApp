using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.CompilerServices;
using GrifballWebApp.Application.Seasons;
using GrifballWebApp.Application.Database;
using GrifballWebApp.Domain.League;
using GrifballWebApp.Domain.Players;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Hybrid;
using GrifballWebApp.Application.Extensions;
using GrifballWebApp.Application.Historical;
using GrifballWebApp.Application.LateLeague;
using GrifballWebApp.Application.Profile;
using GrifballWebApp.Application.Queries;
using GrifballWebApp.Application.Search;
using GrifballWebApp.Application.Stats;
using GrifballWebApp.Application.TeamPage;

namespace GrifballWebApp.Application.Leaderboards;

/// <summary>A format a leaderboard can count: the seasons of a season format, or Late League matchmaking.</summary>
public enum LeaderboardFilter
{
    LeagueSeason = 1,
    Tournament = 2,
    LateLeague = 3,
}

/// <summary>All-time leaderboards over every season, imported from the historical archive or played in the app alike, and
/// Late League (matchmaking), which has no titles. Every board counts the formats asked for: any of them, none asked for
/// all of them.</summary>
public class LeaderboardsService
{
    private const int PlayersShown = 100;
    private const int CardPlayersShown = 50;
    private const int MinRateGames = 50;
    private const int TeamsShown = 100;
    /// <summary>How many of each board's top players the charts have the careers of.</summary>
    public const int ChartLeadersShown = 15;
    private static readonly LeaderboardFilter[] AllFormats = [LeaderboardFilter.LeagueSeason, LeaderboardFilter.Tournament, LeaderboardFilter.LateLeague];

    private readonly IApplicationDbContext _context;
    private readonly SeasonStatsService _stats;
    private readonly MatchmakingStatsService _matchmaking;
    private readonly HybridCache _cache;
    private readonly ILeaderboardsGeneration _generation;
    private readonly QuickSearchService _search;

    public LeaderboardsService(IApplicationDbContext context, SeasonStatsService stats, MatchmakingStatsService matchmaking, HybridCache cache,
        ILeaderboardsGeneration generation)
    {
        _context = context;
        _stats = stats;
        _matchmaking = matchmaking;
        _cache = cache;
        _generation = generation;
        // For its player search, which reads no seasons
        _search = new QuickSearchService(context, new SeasonVisibility(context));
    }

    /// <param name="formats">The formats counted, titles and stats alike; null or none: every format.</param>
    /// <param name="ct">Cancels the read; a computation for the cache, once started, finishes (see Cached).</param>
    public async Task<LeaderboardsDto> GetAsync(IReadOnlyCollection<LeaderboardFilter>? formats, CancellationToken ct = default)
    {
        var scope = Scope(formats);
        // Titles and stats change when a result is reported or an import runs: LeaderboardsCacheInvalidation makes a new
        // generation then, and the expiry bounds anything it misses
        return await Cached("boards", scope, token => Compute(scope, token), ct);
    }

    /// <summary>
    /// The value cached under the current generation's key (<see cref="LeaderboardsCache.Key"/>), else computed once
    /// however many ask for it at the same time, and cached for <see cref="LeaderboardsCache.Expiration"/>. Scaled out,
    /// the host's HybridCache keeps it in Redis too (its <c>AddAppDistributedCache</c>) and the generation is Redis's, so
    /// every pod reads the same entries. A Redis that can't be read or written is skipped (logged), and the value
    /// computed, as with no Redis.
    /// <para>
    /// A computation runs on the first asker's database context, and those who ask meanwhile wait for it: so it isn't
    /// canceled by the first asker leaving (its context would go with it, under the others), only computed and kept.
    /// </para>
    /// <para>
    /// Once a new generation's entry is read, the one before it (of the same boards and formats) is removed, here and in
    /// Redis, so a stream of changes (an import) doesn't keep a copy of every generation until they expire.
    /// </para>
    /// </summary>
    private async Task<T> Cached<T>(string kind, LeaderboardFilter[] scope, Func<CancellationToken, Task<T>> compute, CancellationToken ct)
    {
        var generation = await _generation.CurrentAsync(ct);
        var value = await _cache.GetOrCreateAsync(LeaderboardsCache.Key(generation, kind, ScopeKey(scope)), compute,
            static async (compute, token) => await compute(token), LeaderboardsCache.Entry, cancellationToken: CancellationToken.None);
        await ForgetEarlierGeneration(kind, ScopeKey(scope), generation);
        return value;
    }

    /// <summary>The generation each entry (kind and formats) was last read at, per cache: so a test's cache is its own.</summary>
    private static readonly ConditionalWeakTable<HybridCache, ConcurrentDictionary<string, long>> LastRead = new();

    private async Task ForgetEarlierGeneration(string kind, string scopeKey, long generation)
    {
        var lastRead = LastRead.GetOrCreateValue(_cache);
        var entry = $"{kind}:{scopeKey}";
        var previous = lastRead.GetValueOrDefault(entry, generation);
        lastRead[entry] = generation;
        if (previous != generation)
            await _cache.RemoveAsync(LeaderboardsCache.Key(previous, kind, scopeKey), CancellationToken.None);
    }

    /// <summary>The formats asked for, each once and in order (an unknown one ignored); none: every format.</summary>
    private static LeaderboardFilter[] Scope(IEnumerable<LeaderboardFilter>? formats)
    {
        var chosen = formats?.Where(AllFormats.Contains).Distinct().Order().ToArray() ?? [];
        return chosen.Length == 0 ? AllFormats : chosen;
    }

    /// <summary>The cache key of a scope: "all", or its formats ("LeagueSeason+LateLeague").</summary>
    private static string ScopeKey(LeaderboardFilter[] scope) => scope.Length == AllFormats.Length ? "all" : string.Join('+', scope);

    /// <summary>The season formats of a scope, whose seasons' titles and stats it counts.</summary>
    private static List<SeasonFormat> SeasonFormats(LeaderboardFilter[] scope) => scope
        .Select(f => f switch
        {
            LeaderboardFilter.LeagueSeason => SeasonFormat.LeagueSeason,
            LeaderboardFilter.Tournament => SeasonFormat.Tournament,
            _ => (SeasonFormat?)null,
        })
        .OfType<SeasonFormat>()
        .ToList();

    /// <summary>A player's rank on every board: the user with this ID, or else the player a gamertag (current or past) is of.</summary>
    /// <param name="query">A gamertag, current or past, looked up when <paramref name="userId"/> is null.</param>
    /// <param name="userId">The player's user ID; null: the player <paramref name="query"/> names.</param>
    /// <param name="formats">The formats counted, titles and stats alike; null or none: every format.</param>
    /// <param name="ct">Cancels the reads, and a computation for the cache.</param>
    public async Task<PlayerAllTimeRankDto?> GetPlayerRankAsync(string? query, int? userId, IReadOnlyCollection<LeaderboardFilter>? formats, CancellationToken ct = default)
    {
        int? targetUserId = userId;
        string? matchedAlias = null;

        if (targetUserId == null)
        {
            if (string.IsNullOrWhiteSpace(query))
                return null;

            (targetUserId, matchedAlias) = await FindPlayer(query.Trim(), ct);
        }

        if (targetUserId == null)
            return null;

        var targetId = targetUserId.Value;

        // Only the columns needed (the shown name's), never the whole user with its credentials
        var targetUser = await _context.Users.AsNoTracking()
            .Where(u => u.Id == targetId)
            .Select(u => new
            {
                u.XboxUserID,
                u.IsDummyUser,
                Gamertag = u.XboxUser != null ? u.XboxUser.Gamertag : null,
                Discord = u.DiscordUser != null ? u.DiscordUser.DiscordUsername : null,
                u.DisplayName,
                u.UserName,
            })
            .FirstOrDefaultAsync(ct);

        if (targetUser == null)
            return null;

        var primaryGamertag = UserNames.Pick(targetUser.Gamertag, targetUser.Discord, targetUser.DisplayName, targetUser.UserName);

        if (matchedAlias != null && matchedAlias.Equals(primaryGamertag, StringComparison.OrdinalIgnoreCase))
            matchedAlias = null;

        var pastGamertags = targetUser.XboxUserID == null ? [] :
            await _context.XboxUsers.PastGamertags()
                .Where(h => h.XboxUserID == targetUser.XboxUserID && h.NormalizedGamertag != HistoricalKeys.Normalize(primaryGamertag))
                .Select(h => h.Gamertag)
                .Distinct()
                .ToListAsync(ct);

        var scope = Scope(formats);
        var careers = await GetCareersAsync(scope, ct);
        var rings = await GetRingCountsAsync(scope, ct);
        var career = careers.ByUser.GetValueOrDefault(targetId);
        var kills = career?.Kills ?? 0;
        var playerRings = rings.Counts.GetValueOrDefault(targetId);

        return new PlayerAllTimeRankDto
        {
            UserID = targetId,
            Gamertag = primaryGamertag,
            MatchedAlias = matchedAlias,
            PastGamertags = pastGamertags,
            IsDummyUser = targetUser.IsDummyUser,
            // The tile shows the count of titles already: nothing to add to it
            Rings = RankOn(playerRings, null, rings.Ranked),
            Goals = RankOn(career?.Goals ?? 0, PerGame(career?.GoalsPerGame), careers.GoalsRanked),
            Kills = RankOn(kills, career?.KdRatio is decimal kd ? $"{kd} K/D" : null, careers.KillsRanked),
            GamesPlayed = RankOn(career?.GamesPlayed ?? 0, Seasons(career?.SeasonsCount ?? 0), careers.GamesPlayedRanked),
            CarrierStops = RankOn(career?.CarrierKills ?? 0, PerGame(career?.StopsPerGame), careers.StopsRanked),
        };
    }

    /// <summary>
    /// The player a name is of, by the toolbar search's rules (<see cref="QuickSearchService"/>): the one whose name or past
    /// gamertag it is (ignoring case), else the only player found. None when several are: two players can share a name,
    /// and the suggestions say which is which. The alias is the past gamertag matched.
    /// </summary>
    private async Task<(int? UserID, string? Alias)> FindPlayer(string clean, CancellationToken ct)
    {
        var found = await _search.SearchPlayersAsync(clean, SearchLimitFor(clean), ct);
        var exact = found.Where(p => Is(p.Name) || Is(p.MatchedName) || Is(p.PastGamertag)).ToList();
        var player = exact.Count == 1 ? exact[0] : exact.Count == 0 && found.Length == 1 ? found[0] : null;
        return (player?.UserID, player?.PastGamertag);

        bool Is(string? name) => string.Equals(name, clean, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The player suggestions: up to <see cref="QuickSearchService.ManyLimit"/> once 3+ characters are typed, else
    /// <see cref="QuickSearchService.Limit"/>.</summary>
    public Task<QuickSearchPlayerDto[]> SearchPlayersAsync(string query, CancellationToken ct = default)
        => _search.SearchPlayersAsync(query, SearchLimitFor(query), ct);

    private static int SearchLimitFor(string query) => query.Trim().Length >= 3 ? QuickSearchService.ManyLimit : QuickSearchService.Limit;

    /// <summary>Every player's career totals across games, of the scope's formats: its season formats' seasons, and Late
    /// League's games when it has Late League.</summary>
    private async Task<Careers> GetCareersAsync(LeaderboardFilter[] scope, CancellationToken ct)
    {
        var data = await Cached("careers", scope, async token =>
        {
            var names = await NamesAsync(token);
            var stats = await LinesAsync(scope, token);

            var careers = new List<PlayerCareer>();
            foreach (var player in stats.GroupBy(s => s.UserID))
            {
                var lines = player.ToList();
                var name = names.GetValueOrDefault(player.Key) ?? lines[0].Gamertag;
                careers.Add(new PlayerCareer(player.Key, name, CareerTotals.AcrossGames(lines), ExtraTotals(lines)));
            }

            return new CareersData(names, careers);
        }, ct);
        return new Careers(data.Names, data.AcrossGames);
    }

    /// <summary>The names the app shows for users (gamertag, Discord name, display name), by user ID.</summary>
    private async Task<Dictionary<int, string?>> NamesAsync(CancellationToken ct) => (await _context.Users.AsNoTracking()
        .Select(u => new { u.Id, Gamertag = u.XboxUser != null ? u.XboxUser.Gamertag : null, Discord = u.DiscordUser != null ? u.DiscordUser.DiscordUsername : null, u.DisplayName, u.UserName })
        .ToListAsync(ct))
        .ToDictionary(u => u.Id, u => (string?)UserNames.Pick(u.Gamertag, u.Discord, u.DisplayName, u.UserName));

    /// <summary>
    /// Every stat line of the scope's formats: each season's, from its games or its stored totals (never both for a player's
    /// phase of a season), and Late League's when the scope has it, as a profile totals them.
    /// </summary>
    private async Task<List<StatLine>> LinesAsync(LeaderboardFilter[] scope, CancellationToken ct)
    {
        var seasonFormats = SeasonFormats(scope);
        var stats = new List<StatLine>();
        if (seasonFormats.Count > 0)
            stats.AddRange((await _stats.GetAsync(ct: ct)).Where(s => seasonFormats.Contains(s.Season.Format)));
        if (scope.Contains(LeaderboardFilter.LateLeague))
            stats.AddRange(await _matchmaking.GetAsync(ct: ct));
        return stats;
    }

    /// <summary>
    /// What the leaderboards' and profiles' charts draw: the league as a whole (every line of the formats as one career, so
    /// its per-game rates are the average player's), by game and across games, and the careers by game of the players at
    /// the top of the goals, kills, games and carrier stops boards (<see cref="ChartLeadersShown"/> of each).
    /// </summary>
    /// <param name="formats">The formats counted; null or none: every format.</param>
    /// <param name="ct">Cancels the read; a computation for the cache, once started, finishes (see Cached).</param>
    public async Task<LeaderboardChartsDto> GetChartsAsync(IReadOnlyCollection<LeaderboardFilter>? formats, CancellationToken ct = default)
    {
        var scope = Scope(formats);
        return await Cached("charts", scope, async token =>
        {
            var names = await NamesAsync(token);
            var lines = await LinesAsync(scope, token);
            var players = lines
                .GroupBy(l => l.UserID)
                .Select(g => (UserID: g.Key, Lines: g.ToList(), Totals: CareerTotals.AcrossGames(g)))
                .ToList();
            var top = new HashSet<int>();
            foreach (var value in new Func<GameCareerSummaryDto, long>[] { c => c.Goals ?? 0, c => c.Kills, c => c.GamesPlayed, c => c.CarrierKills ?? 0 })
                top.UnionWith(players
                    .Where(p => value(p.Totals) > 0)
                    .OrderByDescending(p => value(p.Totals))
                    .ThenBy(p => p.UserID)
                    .Take(ChartLeadersShown)
                    .Select(p => p.UserID));

            return new LeaderboardChartsDto
            {
                League = lines.Count > 0 ? CareerTotals.AcrossGames(lines) : null,
                LeagueByGame = CareerTotals.ByGame(lines),
                Leaders = players
                    .Where(p => top.Contains(p.UserID))
                    .OrderBy(p => p.UserID)
                    .Select(p => new PlayerByGameDto
                    {
                        UserID = p.UserID,
                        // The name the app shows for them; a user with none (a bare login) by their stats' gamertag
                        Gamertag = names.GetValueOrDefault(p.UserID) is { Length: > 0 } name ? name : p.Lines[0].Gamertag,
                        ByGame = CareerTotals.ByGame(p.Lines),
                    })
                    .ToList(),
            };
        }, ct);
    }

    /// <summary>Each player's career across every format (the boards' "all", cached as they are) and their titles, by user ID.</summary>
    public async Task<IReadOnlyDictionary<int, PlayerCareerSummary>> CareersAsync(CancellationToken ct = default)
    {
        var careers = await GetCareersAsync(AllFormats, ct);
        var rings = await GetRingCountsAsync(AllFormats, ct);
        return careers.ByUser.ToDictionary(c => c.Key, c => new PlayerCareerSummary(c.Value, rings.Counts.GetValueOrDefault(c.Key)));
    }

    /// <summary>How many titles each player holds, of seasons of the scope's season formats.</summary>
    private async Task<RingCounts> GetRingCountsAsync(LeaderboardFilter[] scope, CancellationToken ct)
    {
        var seasonFormats = SeasonFormats(scope);
        return await Cached("rings", scope, async token =>
        {
            var counts = await _context.Seasons.Championships()
                .Where(c => seasonFormats.Contains(c.Season.Format))
                .GroupBy(c => c.UserID)
                .Select(g => new { UserID = g.Key, Count = g.Count() })
                .ToDictionaryAsync(g => g.UserID, g => g.Count, token);
            return new RingCounts(counts, RankedDescending(counts.Values.Select(v => (long)v)));
        }, ct);
    }

    /// <summary>
    /// A player's rank on a board, ranked as the boards rank it: one more than the number ahead (ties share a
    /// rank), of everyone on the board. A player with none of the stat isn't on the board, so has no rank.
    /// </summary>
    private static MetricRankDetail RankOn(long playerValue, string? secondary, List<long> ranked) => new()
    {
        Rank = playerValue > 0 ? ranked.Count(v => v > playerValue) + 1 : null,
        TotalRanked = ranked.Count,
        StatValue = playerValue,
        SecondaryText = playerValue > 0 ? secondary : null,
    };

    /// <summary>A per-game rate for the spotlight secondary text.</summary>
    private static string? PerGame(decimal? perGame) => perGame.HasValue ? $"{perGame} / G" : null;

    /// <summary>How many seasons a career spans: "1 Season", "3 Seasons".</summary>
    private static string Seasons(int count) => count == 1 ? "1 Season" : $"{count} Seasons";

    /// <summary>The values on a board, most first: only a value above zero is on it.</summary>
    private static List<long> RankedDescending(IEnumerable<long> values) => values.Where(v => v > 0).OrderByDescending(v => v).ToList();

    private async Task<LeaderboardsDto> Compute(LeaderboardFilter[] scope, CancellationToken ct)
    {
        var careers = await GetCareersAsync(scope, ct);

        // The titles counted: of the scope's season formats (Late League has none)
        var seasonFormats = SeasonFormats(scope);
        var titles = _context.Seasons.Championships().Where(c => seasonFormats.Contains(c.Season.Format));

        // Who holds the most titles: counted in the database, the top players' titles then loaded
        var top = await titles
            .GroupBy(c => c.UserID)
            .Select(g => new { UserID = g.Key, Count = g.Count() })
            .OrderByDescending(g => g.Count)
            .ThenBy(g => g.UserID)
            .Take(PlayersShown)
            .ToListAsync(ct);
        var topIDs = top.Select(t => t.UserID).ToList();
        var topTitles = await titles
            .Where(c => topIDs.Contains(c.UserID))
            .Select(c => new { c.UserID, c.GamertagUsed, c.SeasonID, c.Season.SeasonName, c.Season.SeasonStart, c.Tier, c.TeamID })
            .ToListAsync(ct);
        var ringLeaders = top.Select(t =>
        {
            var held = topTitles.Where(c => c.UserID == t.UserID).OrderBy(c => c.SeasonStart).ToList();
            return new RingLeaderDto
            {
                UserID = t.UserID,
                Gamertag = careers.Names.GetValueOrDefault(t.UserID) ?? held.Last().GamertagUsed,
                RingsCount = t.Count,
                Titles = held.DistinctBy(c => (c.SeasonID, c.Tier)).Select(c => new TitleDto { SeasonID = c.SeasonID, SeasonName = c.SeasonName, Tier = c.Tier, TeamID = c.TeamID }).ToList(),
            };
        })
            .OrderByDescending(r => r.RingsCount)
            .ThenBy(r => r.Gamertag)
            .ToList();
        AssignRanks(ringLeaders, r => r.RingsCount);

        // A team is one season's: a dynasty is a franchise with titles, keyed as its franchise page keys it (the teams of
        // one league that carried a name from season to season; a placeholder name is its season's team alone). Only
        // title-winning teams are loaded.
        var champions = await _context.Teams.AsNoTracking()
            .Where(t => seasonFormats.Contains(t.Season.Format) && t.PlayerChampionships.Any())
            .Select(t => new
            {
                t.TeamID,
                t.TeamName,
                t.SeasonID,
                t.Season.LeagueID,
                t.Season.SeasonName,
                t.Season.SeasonStart,
                Tiers = t.PlayerChampionships.Select(c => c.Tier).Distinct().ToList(),
            })
            .ToListAsync(ct);
        var dynasties = champions
            .GroupBy(t => FranchiseKey.Of(t.TeamID, t.LeagueID, t.TeamName))
            .Select(g =>
            {
                var latest = g.MaxBy(t => t.SeasonStart)!;
                var teamTitles = g.OrderBy(t => t.SeasonStart).SelectMany(t => t.Tiers.Select(tier => new TitleDto { SeasonID = t.SeasonID, SeasonName = t.SeasonName, Tier = tier, TeamID = t.TeamID }))
                    .DistinctBy(t => (t.SeasonID, t.Tier)).ToList();
                return new DynastyDto
                {
                    TeamName = latest.TeamName,
                    LatestTeamID = latest.TeamID,
                    LatestSeasonID = latest.SeasonID,
                    ChampionshipsCount = teamTitles.Count,
                    SeasonsActive = g.Select(t => t.SeasonID).Distinct().Count(),
                    Titles = teamTitles,
                };
            })
            .OrderByDescending(t => t.ChampionshipsCount)
            .ThenBy(t => t.TeamName)
            .Take(TeamsShown)
            .ToList();
        AssignRanks(dynasties, d => d.ChampionshipsCount);

        return new LeaderboardsDto
        {
            RingLeaders = ringLeaders,
            Dynasties = dynasties,
            GoalLeaders = Leaders(careers.AcrossGames, c => c.Goals ?? 0, c => c.GoalsPerGame, c => $"{c.GamesPlayed} GP"),
            KillLeaders = Leaders(careers.AcrossGames, c => c.Kills, c => StatMath.PerGame(c.Kills, c.GamesWithStats), c => c.KdRatio is decimal kd ? $"{kd} K/D" : null),
            GamesPlayedLeaders = Leaders(careers.AcrossGames, c => c.GamesPlayed, _ => null, c => Seasons(c.SeasonsCount)),
            CarrierStopLeaders = Leaders(careers.AcrossGames, c => c.CarrierKills ?? 0, c => c.StopsPerGame, c => $"{c.GamesPlayed} GP"),
            StatBoards = BuildStatBoards(careers.AcrossGames),
        };
    }

    /// <summary>Ranks a board sorted most first, in standard competition ranking: ties share a rank, and the next rank skips
    /// as many places as were tied (1, 1, 3).</summary>
    private static void AssignRanks<T>(List<T> list, Func<T, decimal> getValue) where T : IRanked
    {
        var rank = 1;
        for (var i = 0; i < list.Count; i++)
        {
            if (i > 0 && getValue(list[i]) < getValue(list[i - 1]))
                rank = i + 1;
            list[i].Rank = rank;
        }
    }

    private sealed record StatBoardSpec(
        string Id,
        string Title,
        bool IsRate,
        Func<PlayerCareer, decimal?> Value,
        Func<decimal, string> Format);

    private static readonly StatBoardSpec[] StatBoardSpecs =
    [
        new("goals", "Goals", false, p => Positive(p.Totals.Goals), IntText),
        new("goalsPerGame", "Goals / Game", true, p => MinGames(p.Totals.GamesWithStats, p.Totals.GoalsPerGame), RateText),
        new("kills", "Kills", false, p => Positive(p.Totals.Kills), IntText),
        new("killsPerGame", "Kills / Game", true, p => MinGames(p.Totals.GamesWithStats, StatMath.PerGame(p.Totals.Kills, p.Totals.GamesWithStats)), RateText),
        new("kdRatio", "K/D", true, p => MinGames(p.Totals.GamesWithStats, p.Totals.KdRatio), DecimalText),
        new("kdSpread", "K/D Spread (+/-)", false, p => MinGames(p.Totals.GamesWithStats, p.Totals.KdSpread, 1), SpreadText),
        new("carrierKills", "Carrier stops", false, p => Positive(p.Totals.CarrierKills), IntText),
        new("stopsPerGame", "Stops / Game", true, p => MinGames(p.Extra?.StopGames ?? p.Totals.GamesWithStats, p.Totals.StopsPerGame), RateText),
        new("assists", "Assists", false, p => Positive(p.Totals.Assists), IntText),
        new("gamesPlayed", "Games played", false, p => Positive(p.Totals.GamesPlayed), IntText),
        new("wins", "Wins", false, p => Positive(p.Totals.Wins), IntText),
        new("winPercent", "Win %", true, p => MinGames(p.Totals.GamesPlayed, p.Totals.WinPercent), PercentText),
        new("sprees", "Sprees", false, p => Positive(p.Extra?.Sprees), IntText),
        new("multiKills", "MultiKills", false, p => Positive(p.Extra?.MultiKills), IntText),
        new("exterminations", "Exterminations", false, p => Positive(p.Extra?.Exterminations), IntText),
        new("punches", "Punches", false, p => Positive(p.Extra?.Punches), IntText),
        new("swordKills", "Sword kills", false, p => Positive(p.Extra?.SwordKills), IntText),
        new("grabs", "Grabs", false, p => Positive(p.Extra?.Grabs), IntText),
        new("battingAverage", "Batting avg", true, p => GrabRate(p.Extra, e => e.BattingAverage), DecimalText),
        new("scoringAverage", "Scoring avg", true, p => GrabRate(p.Extra, e => e.ScoringAverage), DecimalText),
        new("combinedAverage", "Combined avg", true, p => GrabRate(p.Extra, e => e.CombinedAverage), DecimalText),
    ];

    private static List<StatLeaderboardDto> BuildStatBoards(List<PlayerCareer> players)
    {
        var boards = new List<StatLeaderboardDto>(StatBoardSpecs.Length);
        foreach (var spec in StatBoardSpecs)
        {
            var board = BuildOneStatBoard(spec, players);
            if (board is not null)
                boards.Add(board);
        }
        return boards;
    }

    private static StatLeaderboardDto? BuildOneStatBoard(StatBoardSpec spec, List<PlayerCareer> players)
    {
        var rows = players
            .Select(p => (Player: p, Value: spec.Value(p)))
            .Where(x => x.Value.HasValue)
            .OrderByDescending(x => x.Value!.Value)
            .ThenByDescending(x => x.Player.Totals.Goals.GetValueOrDefault())
            .ThenByDescending(x => x.Player.Totals.Kills)
            .ThenBy(x => x.Player.Gamertag, StringComparer.Ordinal)
            .Take(CardPlayersShown)
            .Select(x => new StatLeaderRowDto
            {
                UserID = x.Player.UserID,
                Gamertag = x.Player.Gamertag,
                Value = x.Value!.Value,
                ValueText = spec.Format(x.Value.Value),
                GamesPlayed = x.Player.Totals.GamesPlayed,
                GamesDecidedByVote = x.Player.Totals.GamesDecidedByVote,
                SeasonsCount = x.Player.Totals.SeasonsCount,
            })
            .ToList();

        if (rows.Count == 0 || rows.All(r => r.Value == 0))
            return null;

        AssignRanks(rows, r => r.Value);
        return new StatLeaderboardDto
        {
            Id = spec.Id,
            Title = spec.Title,
            IsRate = spec.IsRate,
            Leaders = rows,
        };
    }

    private static decimal? Positive(long? val) => val is > 0 ? val.Value : null;
    private static decimal? MinGames(int games, decimal? val, int min = MinRateGames) => games >= min ? val : null;
    private static decimal? GrabRate(PlayerBoardMetrics? extra, Func<PlayerBoardMetrics, decimal?> pick) =>
        extra is { GrabGames: >= MinRateGames } ? pick(extra) : null;
    private static string IntText(decimal val) => ((long)val).ToString(CultureInfo.InvariantCulture);
    private static string RateText(decimal val) => val.ToString("0.00", CultureInfo.InvariantCulture);
    private static string DecimalText(decimal val) => val.ToString(CultureInfo.InvariantCulture);
    private static string PercentText(decimal val) => $"{val.ToString(CultureInfo.InvariantCulture)}%";
    private static string SpreadText(decimal val) => val > 0 ? $"+{(long)val}" : ((long)val).ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// All-time card totals beyond <see cref="CareerTotals.AcrossGames"/>: intentionally aggregates sprees, multi-kills,
    /// exterminations, punches, sword kills, and grabs across the selected formats' games. Grab averages only include lines
    /// whose own averages match their totals (<see cref="StatMath.HasItsOwnAverages"/>), so partial-grab match lines and
    /// sheets with unrecorded betrayals don't skew Scoring/Batting avg or inflate <c>GrabGames</c>.
    /// </summary>
    private static PlayerBoardMetrics ExtraTotals(List<StatLine> lines)
    {
        var stopGames = lines.Where(s => s.RecordsCarrierKills).Sum(s => s.GamesWithStats);
        int? punches = lines.Any(s => s.Punches.HasValue) ? lines.Sum(s => s.Punches ?? 0) : null;
        int? swordKills = lines.Any(s => s.SwordKills.HasValue) ? lines.Sum(s => s.SwordKills ?? 0) : null;
        var grabLines = lines.Where(s => s.Grabs.HasValue).ToList();
        int? grabs = grabLines.Count > 0 ? grabLines.Sum(s => s.Grabs!.Value) : null;
        var averageLines = lines.Where(StatMath.HasItsOwnAverages).ToList();
        var grabGames = averageLines.Sum(s => s.GamesWithStats);
        decimal? bat = null, score = null, comb = null;
        if (averageLines.Sum(s => s.Grabs ?? 0) > 0 && StatMath.GrifballComAveragesOver(averageLines) is { } averages)
            (bat, score, comb) = averages;
        return new PlayerBoardMetrics(
            lines.Sum(s => s.Sprees),
            lines.Sum(s => s.MultiKills),
            lines.Sum(s => s.Exterminations),
            stopGames,
            punches,
            swordKills,
            grabs,
            grabGames,
            bat,
            score,
            comb);
    }

    private static List<MetricLeaderDto> Leaders(List<PlayerCareer> players, Func<GameCareerSummaryDto, long> value,
        Func<GameCareerSummaryDto, decimal?> perGame, Func<GameCareerSummaryDto, string?> secondary)
    {
        var leaders = players
            .Where(p => value(p.Totals) > 0)
            .OrderByDescending(p => value(p.Totals))
            .ThenBy(p => p.Gamertag)
            .Take(PlayersShown)
            .Select(p => new MetricLeaderDto
            {
                UserID = p.UserID,
                Gamertag = p.Gamertag,
                GameVersionName = null,
                StatValue = value(p.Totals),
                GamesPlayed = p.Totals.GamesPlayed,
                GamesDecidedByVote = p.Totals.GamesDecidedByVote,
                PerGame = perGame(p.Totals),
                SeasonsCount = p.Totals.SeasonsCount,
                SecondaryStat = secondary(p.Totals),
            })
            .ToList();
        AssignRanks(leaders, m => m.StatValue);
        return leaders;
    }

    private sealed record PlayerBoardMetrics(
        int Sprees,
        int MultiKills,
        int Exterminations,
        int StopGames,
        int? Punches,
        int? SwordKills,
        int? Grabs,
        int GrabGames,
        decimal? BattingAverage,
        decimal? ScoringAverage,
        decimal? CombinedAverage);

    private sealed record PlayerCareer(int UserID, string Gamertag, GameCareerSummaryDto Totals, PlayerBoardMetrics? Extra = null);

    /// <summary>What <see cref="Careers"/> is made from, as it is cached: its lookups and rankings are made again on reading.</summary>
    private sealed record CareersData(Dictionary<int, string?> Names, List<PlayerCareer> AcrossGames);

    /// <summary>Every player's totals across games, and each board's values for ranking a player on it.</summary>
    private sealed class Careers(Dictionary<int, string?> names, List<PlayerCareer> acrossGames)
    {
        public Dictionary<int, string?> Names { get; } = names;
        public List<PlayerCareer> AcrossGames { get; } = acrossGames;
        public Dictionary<int, GameCareerSummaryDto> ByUser { get; } = acrossGames.ToDictionary(c => c.UserID, c => c.Totals);
        public List<long> GoalsRanked { get; } = RankedDescending(acrossGames.Select(c => (long)(c.Totals.Goals ?? 0)));
        public List<long> KillsRanked { get; } = RankedDescending(acrossGames.Select(c => (long)c.Totals.Kills));
        public List<long> GamesPlayedRanked { get; } = RankedDescending(acrossGames.Select(c => (long)c.Totals.GamesPlayed));
        public List<long> StopsRanked { get; } = RankedDescending(acrossGames.Select(c => (long)(c.Totals.CarrierKills ?? 0)));
    }

    private sealed record RingCounts(Dictionary<int, int> Counts, List<long> Ranked);
}

/// <summary>A player's career across every format (<see cref="LeaderboardsService.CareersAsync"/>), and the titles they hold.</summary>
public sealed record PlayerCareerSummary(GameCareerSummaryDto Totals, int Titles);
