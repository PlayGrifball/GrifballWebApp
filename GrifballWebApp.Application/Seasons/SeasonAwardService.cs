using System.Globalization;
using GrifballWebApp.Application.Database;
using GrifballWebApp.Application.EventOrganizer;
using GrifballWebApp.Application.Queries;
using GrifballWebApp.Application.Stats;
using GrifballWebApp.Domain.League;
using GrifballWebApp.Domain.Players;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace GrifballWebApp.Application.Seasons;

/// <summary>
/// The awards staff give a season (#885): a name, winners (a player, a team, or a player of a team), a value, their order.
/// Prepared as drafts only staff see, then published to the season's page and the winners' profiles. The rules are the
/// season's (<see cref="Season.GiveAward"/>); this finds who and what the request names, saves, and words a refusal. The
/// site's editor, <c>/admin awards</c> and the agents' tools all call it. Staff only: its callers check the role.
/// </summary>
public class SeasonAwardService
{
    /// <summary>The most winners an award is given with (a top 10, a whole team).</summary>
    public const int MostWinners = 25;
    /// <summary>The most winners a suggestion lists when the leaders tie.</summary>
    private const int MostTied = 5;

    private readonly IApplicationDbContext _context;
    private readonly SeasonStatsService _stats;
    private readonly IDatabaseLocks _locks;

    private readonly TimeProvider _time;

    public SeasonAwardService(IApplicationDbContext context, SeasonStatsService stats, IDatabaseLocks locks, TimeProvider? time = null)
    {
        _time = time ?? TimeProvider.System;
        _context = context;
        _stats = stats;
        _locks = locks;
    }

    /// <summary>The season's awards as staff see them, drafts too: the archive's first, then the ones staff gave in their order.</summary>
    public async Task<List<StaffSeasonAwardDto>> GetAsync(int seasonID, CancellationToken ct = default)
    {
        await RequireSeason(seasonID, ct);
        var rows = await _context.Seasons.Awards()
            .Where(a => a.SeasonID == seasonID)
            .OrderBy(a => a.GivenByStaff).ThenBy(a => a.Position).ThenBy(a => a.SeasonAwardID)
            .Select(a => new
            {
                a.Name,
                a.GivenByStaff,
                a.IsDraft,
                Winner = new SeasonAwardWinnerDto { UserID = a.UserID, TeamID = a.TeamID, Name = a.WinnerName, TeamName = a.Team != null ? a.Team.TeamName : null, Value = a.Value },
            })
            .ToListAsync(ct);
        // A reopened vote's new result waits as a draft beside the announced award of the same name
        return [.. rows.GroupBy(r => (Name: r.Name.ToUpperInvariant(), r.GivenByStaff, r.IsDraft))
            .Select(g => new StaffSeasonAwardDto
            {
                Name = g.First().Name,
                GivenByStaff = g.Key.GivenByStaff,
                IsPublished = !g.First().IsDraft,
                Winners = [.. g.Select(r => r.Winner)],
            })];
    }

    /// <summary>Gives the season an award, as a draft.</summary>
    public async Task GiveAsync(int seasonID, SeasonAwardRequestDto request, CancellationToken ct = default)
    {
        await using var transaction = await LockAsync(seasonID, ct);
        var season = await LoadSeason(seasonID, ct);
        var winners = await WinnersAsync(season, request, ct);
        Require(season.GiveAward(request.Name, winners), request.Name);
        await _context.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    /// <summary>Changes the award <paramref name="name"/> staff gave to <paramref name="request"/>: its name and winners.</summary>
    public async Task ChangeAsync(int seasonID, string name, SeasonAwardRequestDto request, CancellationToken ct = default)
    {
        await using var transaction = await LockAsync(seasonID, ct);
        var season = await LoadSeason(seasonID, ct);
        var winners = await WinnersAsync(season, request, ct);
        Require(season.ChangeAward(name, request.Name, winners), request.Name);
        await _context.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    /// <summary>Takes the award <paramref name="name"/> staff gave away.</summary>
    public async Task RemoveAsync(int seasonID, string name, CancellationToken ct = default)
    {
        await using var transaction = await LockAsync(seasonID, ct);
        var season = await LoadSeason(seasonID, ct);
        Require(season.RemoveAward(name), name);
        await _context.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    /// <summary>Puts the awards staff gave in this order.</summary>
    public async Task ArrangeAsync(int seasonID, IReadOnlyList<string> names, CancellationToken ct = default)
    {
        await using var transaction = await LockAsync(seasonID, ct);
        var season = await LoadSeason(seasonID, ct);
        Require(season.ArrangeAwards(names), string.Join(", ", names));
        await _context.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    /// <summary>Publishes the drafts named (all of them when none are); the names it published.</summary>
    public async Task<List<string>> PublishAsync(int seasonID, IReadOnlyCollection<string>? names, CancellationToken ct = default)
    {
        await using var transaction = await LockAsync(seasonID, ct);
        var season = await LoadSeason(seasonID, ct);
        var published = season.PublishAwards(_time.GetUtcNow().UtcDateTime, names)
            ?? throw new SeasonRefusedException(NotOverYet(season));
        await _context.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return [.. published];
    }

    /// <summary>Takes the published awards named (all of staff's when none are) back to drafts; the names it took back.</summary>
    public async Task<List<string>> WithdrawAsync(int seasonID, IReadOnlyCollection<string>? names, CancellationToken ct = default)
    {
        await using var transaction = await LockAsync(seasonID, ct);
        var season = await LoadSeason(seasonID, ct);
        var taken = season.WithdrawAwards(names);
        await _context.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return [.. taken];
    }

    /// <summary>A transaction holding the season's row: staff's changes, and a count of the votes, of one season run one after the other.</summary>
    private async Task<IDbContextTransaction> LockAsync(int seasonID, CancellationToken ct)
    {
        var transaction = await _context.Database.BeginTransactionAsync(ct);
        await _locks.LockSeasonRowAsync(seasonID, ct);
        // What was read before the lock may have changed until now, and EF gives a tracked row back as it was
        _context.ChangeTracker.Clear();
        return transaction;
    }

    private async Task RequireSeason(int seasonID, CancellationToken ct)
    {
        if (!await _context.Seasons.AnyAsync(s => s.SeasonID == seasonID, ct))
            throw new SeasonRefusedException(NoSuchSeason, StatusCodes.Status404NotFound);
    }

    private async Task<Season> LoadSeason(int seasonID, CancellationToken ct)
        => await _context.Seasons.WithVoting().Include(s => s.PlayerChampionships).FirstOrDefaultAsync(s => s.SeasonID == seasonID, ct)
            ?? throw new SeasonRefusedException(NoSuchSeason, StatusCodes.Status404NotFound);

    public const string NoSuchSeason = "There is no such season";

    /// <summary>What staff are told when they open the vote, or publish an award, before the season is over (<see cref="Season.IsOverAt"/>).</summary>
    internal static string NotOverYet(Season season)
        => string.Create(CultureInfo.InvariantCulture, $"Awards come after the season: this unlocks once its final is decided, or on its end date ({season.SeasonEnd:MMM d, yyyy}).");

    /// <summary>The winners a request names, each with the name they are listed by: a player's gamertag, a team's name.</summary>
    private async Task<List<SeasonAwardWinner>> WinnersAsync(Season season, SeasonAwardRequestDto request, CancellationToken ct)
    {
        if (request.Winners.Count > MostWinners)
            throw new SeasonRefusedException($"An award has up to {MostWinners} winners.");
        var userIDs = request.Winners.Where(w => w.UserID is not null).Select(w => w.UserID!.Value).Distinct().ToList();
        var names = await _context.Users.AsNoTracking().Where(u => userIDs.Contains(u.Id)).Select(User.Named).ToListAsync(ct);
        var teamIDs = request.Winners.Where(w => w.TeamID is not null).Select(w => w.TeamID!.Value).Distinct().ToList();
        var teams = await _context.Teams.Where(t => teamIDs.Contains(t.TeamID)).ToListAsync(ct);

        var winners = new List<SeasonAwardWinner>();
        foreach (var winner in request.Winners)
        {
            Team? team = null;
            if (winner.TeamID is int teamID)
                team = teams.Find(t => t.TeamID == teamID) ?? throw new SeasonRefusedException("There is no such team.");
            string? name;
            if (winner.UserID is int userID)
                name = names.Find(n => n.UserID == userID)?.Name ?? throw new SeasonRefusedException("There is no such player, or no name to list them by.");
            else
                name = team?.TeamName;
            // A winner that is neither (no player and no team) is the season's to refuse, with the rest
            winners.Add(new SeasonAwardWinner(request.Name, name ?? "", winner.UserID, team, winner.Value));
        }
        return winners;
    }

    private static void Require(SeasonAwardResult result, string name)
    {
        var refusal = result switch
        {
            SeasonAwardResult.Done => null,
            SeasonAwardResult.NameNeeded => "An award needs a name.",
            SeasonAwardResult.WinnersNeeded => "An award needs at least one winner.",
            SeasonAwardResult.WinnerUnknown => "Each winner is a player, a team, or a player of a team.",
            SeasonAwardResult.TeamOfAnotherSeason => "A winner's team isn't one of this season's.",
            SeasonAwardResult.DuplicateWinner => "A winner is listed twice for one award.",
            SeasonAwardResult.NameTaken => $"The season has an award called {name.Trim()} already.",
            _ => $"Staff gave no award called {name.Trim()} (the archive's can't be changed here).",
        };
        if (refusal is not null)
            throw new SeasonRefusedException(refusal, result is SeasonAwardResult.NoSuchAward ? StatusCodes.Status404NotFound : StatusCodes.Status400BadRequest);
    }

    // Suggestions: the leaders of the stats the season already counts, under the names the league's past seasons gave awards by

    /// <summary>A stat an award may follow: how the leaders are chosen, and the words of the archive's names that mean it.</summary>
    private sealed record Metric(string Label, string[] Words, string[] NotWords, Func<IReadOnlyCollection<SeasonStatLine>, decimal> Total, string Format = "0", bool NeedsMostGames = false);

    private static readonly string[] NotOneGameOrTeam = ["(one game)", "one game", "team", "record", "career"];

    private static readonly Metric[] Metrics =
    [
        new("Goals", ["goal"], NotOneGameOrTeam, l => l.Sum(x => x.Goals)),
        new("Kills", ["kill"], [.. NotOneGameOrTeam, "carrier", "spree", "multi", "hammer", "sword"], l => l.Sum(x => x.Kills)),
        new("Assists", ["assist"], NotOneGameOrTeam, l => l.Sum(x => x.Assists)),
        new("Carrier kills", ["carrier"], NotOneGameOrTeam, l => l.Sum(x => x.CarrierKills)),
        new("Sprees", ["spree"], NotOneGameOrTeam, l => l.Sum(x => x.Sprees)),
        new("K/D", ["k/d", "kd ", "kd)", "ratio"], NotOneGameOrTeam, l => l.Sum(x => x.Deaths) is > 0 and var deaths ? Math.Round((decimal)l.Sum(x => x.Kills) / deaths, 2) : l.Sum(x => x.Kills),
            Format: "0.00", NeedsMostGames: true),
    ];

    /// <summary>The games a player played in the season, over their lines.</summary>
    private static int GamesOf(IEnumerable<SeasonStatLine> lines)
    {
        var games = 0;
        foreach (var line in lines)
            games += line.GamesPlayed;
        return games;
    }

    /// <summary>
    /// What the season's leaders could be given, for the stats it counts (regular season games): each under the name a past
    /// season of the same league gave an award for that stat by in the archive (the most used one), never a name made up, so a
    /// stat the past awards never named has no suggestion. Awards the season has (by name) are left out. Staff decide.
    /// </summary>
    public async Task<List<SuggestedSeasonAwardDto>> SuggestAsync(int seasonID, CancellationToken ct = default)
    {
        var leagueID = await _context.Seasons.AsNoTracking().Where(s => s.SeasonID == seasonID).Select(s => (int?)s.LeagueID).FirstOrDefaultAsync(ct)
            ?? throw new SeasonRefusedException(NoSuchSeason, StatusCodes.Status404NotFound);
        var pastNames = (await _context.Seasons.Awards()
                .Where(a => !a.GivenByStaff && a.SeasonID != seasonID && a.Season.LeagueID == leagueID)
                .GroupBy(a => a.Name)
                .Select(g => new { Name = g.Key, Count = g.Count() })
                .ToListAsync(ct))
            .OrderByDescending(n => n.Count).ThenBy(n => n.Name, StringComparer.OrdinalIgnoreCase).ToList();
        if (pastNames.Count == 0)
            return [];
        var given = (await _context.Seasons.Awards().Where(a => a.SeasonID == seasonID).Select(a => a.Name).Distinct().ToListAsync(ct))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var players = (await _stats.GetAsync(seasonID, ct: ct)).Where(l => !l.IsPlayoffs).GroupBy(l => l.UserID).ToList();
        if (players.Count == 0)
            return [];
        var mostGames = players.Select(GamesOf).Max();

        var suggestions = new List<SuggestedSeasonAwardDto>();
        foreach (var metric in Metrics)
        {
            var name = pastNames.Find(n => metric.Words.Any(w => n.Name.Contains(w, StringComparison.OrdinalIgnoreCase))
                && !metric.NotWords.Any(w => n.Name.Contains(w, StringComparison.OrdinalIgnoreCase)))?.Name;
            if (name is null || given.Contains(name) || suggestions.Exists(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase)))
                continue;
            var ranked = players
                .Where(p => !metric.NeedsMostGames || GamesOf(p) * 2 >= mostGames)
                .Select(p => (Lines: p, Total: metric.Total(p.ToList())))
                .Where(p => p.Total > 0)
                .OrderByDescending(p => p.Total).ToList();
            if (ranked.Count == 0)
                continue;
            var leaders = ranked.TakeWhile(p => p.Total == ranked[0].Total).Take(MostTied).ToList();
            var shown = ranked[0].Total.ToString(metric.Format, CultureInfo.InvariantCulture);
            suggestions.Add(new SuggestedSeasonAwardDto
            {
                Name = name,
                Basis = $"{metric.Label} in the regular season: {shown}",
                Winners = [.. leaders.Select(p =>
                {
                    var main = p.Lines.OrderByDescending(l => l.GamesPlayed).First();
                    return new SeasonAwardWinnerDto { UserID = p.Lines.Key, TeamID = main.TeamID, Name = main.Gamertag, TeamName = main.TeamName, Value = shown };
                })],
            });
        }
        return suggestions;
    }
}
