using GrifballWebApp.Application.Database;
using GrifballWebApp.Application.Stats;
using GrifballWebApp.Domain.LateLeague;
using Microsoft.EntityFrameworkCore;

namespace GrifballWebApp.Application.LateLeague;

/// <summary>
/// Late League events: time-boxed leaderboards over the queue's games. Everyone reads them, upcoming ones too; staff (the
/// controller's role check) make, change and delete them. A player's place is worked out from the games when it is read: the
/// queue's matches (in no matchmaking season) played to a result that started in the event's window, totalled as the
/// Late League stats are (<see cref="PlayerGameStatsQuery.Matchmaking"/>), so a game decided by vote counts as a game, a win or a loss only.
/// </summary>
public class LateLeagueEventService
{
    /// <summary>The most events the autocomplete offers (Discord's limit).</summary>
    public const int AutocompleteLimit = 25;

    private readonly IApplicationDbContext _context;
    private readonly TimeProvider _time;

    public LateLeagueEventService(IApplicationDbContext context, TimeProvider? time = null)
    {
        _context = context;
        _time = time ?? TimeProvider.System;
    }

    /// <summary>The events: the current ones, the upcoming ones soonest first, the past ones latest first.</summary>
    public async Task<LateLeagueEventListDto> ListAsync(CancellationToken ct = default)
    {
        var now = _time.GetUtcNow().UtcDateTime;
        var events = await _context.LateLeagueEvents.AsNoTracking().ToListAsync(ct);
        var medals = await MedalNamesAsync(events.Select(e => e.MedalID), ct);
        LateLeagueEventDto Dto(LateLeagueEvent e) => LateLeagueEventDto.From(e, e.MedalID is long id ? medals.GetValueOrDefault(id) : null, now);
        return new LateLeagueEventListDto
        {
            Current = events.Where(e => LateLeagueEventDto.PhaseOf(e, now) == LateLeagueEventPhase.Current)
                .OrderBy(e => e.EndsAt).ThenBy(e => e.LateLeagueEventID).Select(Dto).ToList(),
            Upcoming = events.Where(e => LateLeagueEventDto.PhaseOf(e, now) == LateLeagueEventPhase.Upcoming)
                .OrderBy(e => e.StartsAt).ThenBy(e => e.LateLeagueEventID).Select(Dto).ToList(),
            Past = events.Where(e => LateLeagueEventDto.PhaseOf(e, now) == LateLeagueEventPhase.Past)
                .OrderByDescending(e => e.EndsAt).ThenByDescending(e => e.LateLeagueEventID).Select(Dto).ToList(),
        };
    }

    /// <summary>An event and its standings; null when there is no such event.</summary>
    public async Task<LateLeagueEventDetailDto?> GetAsync(int lateLeagueEventID, CancellationToken ct = default)
    {
        var e = await _context.LateLeagueEvents.AsNoTracking().FirstOrDefaultAsync(x => x.LateLeagueEventID == lateLeagueEventID, ct);
        if (e is null)
            return null;
        return new LateLeagueEventDetailDto { Event = await DtoAsync(e, ct), Standings = await StandingsAsync(e, ct) };
    }

    /// <summary>
    /// The event a command means when none is named: the current one (the one that started last, when several run), else the
    /// latest to have ended, else the next to start; null when there are none.
    /// </summary>
    public async Task<int?> GetDefaultEventIDAsync(CancellationToken ct = default)
    {
        var list = await ListAsync(ct);
        return (list.Current.OrderByDescending(e => e.StartsAt).FirstOrDefault()
            ?? list.Past.FirstOrDefault()
            ?? list.Upcoming.FirstOrDefault())?.LateLeagueEventID;
    }

    /// <summary>The events a command's autocomplete offers: those that have started, current ones then past ones latest first,
    /// whose name has <paramref name="text"/>; at most <see cref="AutocompleteLimit"/>.</summary>
    public async Task<List<LateLeagueEventDto>> AutocompleteAsync(string? text, CancellationToken ct = default)
    {
        var list = await ListAsync(ct);
        return list.Current.OrderByDescending(e => e.StartsAt).Concat(list.Past)
            .Where(e => string.IsNullOrWhiteSpace(text) || e.Name.Contains(text.Trim(), StringComparison.OrdinalIgnoreCase))
            .Take(AutocompleteLimit)
            .ToList();
    }

    /// <summary>The Halo medals a medal event may count, by name.</summary>
    public Task<List<LateLeagueEventMedalDto>> MedalsAsync(CancellationToken ct = default)
        => _context.Medals.AsNoTracking().OrderBy(m => m.MedalName).ThenBy(m => m.MedalID)
            .Select(m => new LateLeagueEventMedalDto { MedalID = m.MedalID, MedalName = m.MedalName }).ToListAsync(ct);

    /// <summary>Makes an event. Refused (<see cref="LateLeagueEventRuleException"/>) as <see cref="LateLeagueEvent.Create"/> refuses,
    /// and for a medal no medal of Halo's is.</summary>
    public async Task<LateLeagueEventDto> CreateAsync(SaveLateLeagueEventRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        await RequireMedalAsync(request.MedalID, ct);
        var e = LateLeagueEvent.Create(request.Name, request.Description, request.StartsAt, request.EndsAt, request.Metric, request.MinGames, request.MedalID);
        _context.LateLeagueEvents.Add(e);
        await _context.SaveChangesAsync(ct);
        return await DtoAsync(e, ct);
    }

    /// <summary>Changes an event; null when there is no such event. Refused as <see cref="LateLeagueEvent.Edit"/> refuses.</summary>
    public async Task<LateLeagueEventDto?> EditAsync(int lateLeagueEventID, SaveLateLeagueEventRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var e = await _context.LateLeagueEvents.FirstOrDefaultAsync(x => x.LateLeagueEventID == lateLeagueEventID, ct);
        if (e is null)
            return null;
        await RequireMedalAsync(request.MedalID, ct);
        e.Edit(request.Name, request.Description, request.StartsAt, request.EndsAt, request.Metric, request.MinGames, request.MedalID, _time.GetUtcNow().UtcDateTime);
        await _context.SaveChangesAsync(ct);
        return await DtoAsync(e, ct);
    }

    /// <summary>Deletes an event that has not started; false when there is no such event. Refused (<see cref="LateLeagueEventRuleException"/>) once it has.</summary>
    public async Task<bool> DeleteAsync(int lateLeagueEventID, CancellationToken ct = default)
    {
        var e = await _context.LateLeagueEvents.FirstOrDefaultAsync(x => x.LateLeagueEventID == lateLeagueEventID, ct);
        if (e is null)
            return false;
        e.Remove(_time.GetUtcNow().UtcDateTime);
        _context.LateLeagueEvents.Remove(e);
        await _context.SaveChangesAsync(ct);
        return true;
    }

    private async Task RequireMedalAsync(long? medalID, CancellationToken ct)
    {
        if (medalID is long id && !await _context.Medals.AnyAsync(m => m.MedalID == id, ct))
            throw new LateLeagueEventRuleException("There is no such medal.");
    }

    private async Task<Dictionary<long, string>> MedalNamesAsync(IEnumerable<long?> medalIDs, CancellationToken ct)
    {
        var ids = medalIDs.OfType<long>().Distinct().ToList();
        if (ids.Count == 0)
            return new Dictionary<long, string>();
        return await _context.Medals.AsNoTracking().Where(m => ids.Contains(m.MedalID)).ToDictionaryAsync(m => m.MedalID, m => m.MedalName, ct);
    }

    private async Task<LateLeagueEventDto> DtoAsync(LateLeagueEvent e, CancellationToken ct)
    {
        var name = e.MedalID is long id ? (await MedalNamesAsync([id], ct)).GetValueOrDefault(id) : null;
        return LateLeagueEventDto.From(e, name, _time.GetUtcNow().UtcDateTime);
    }

    /// <summary>The event's players with their totals, ranked by its metric.</summary>
    private async Task<List<LateLeagueEventStandingDto>> StandingsAsync(LateLeagueEvent e, CancellationToken ct)
    {
        var start = e.StartsAt;
        var end = e.EndsAt;
        // The queue's games (in no matchmaking season) played to a result that started in the window
        var ids = _context.MatchedMatches
            .Where(m => m.MatchmakingSeasonID == null && m.StartedAt >= start && m.StartedAt < end)
            .Where(MatchedMatch.PlayedToAResult)
            .Select(m => m.Id);

        var totals = await GameTotals.Of(PlayerGameStatsQuery.Matchmaking(_context, ids)).ToListAsync(ct);
        var mmr = e.Metric is LateLeagueEventMetric.MmrGained ? await MmrGainedAsync(ids, ct) : new Dictionary<int, int>();
        var medals = e is { Metric: LateLeagueEventMetric.Medal, MedalID: long medalID } ? await MedalsEarnedAsync(ids, medalID, ct) : new Dictionary<int, int>();

        var players = totals.Select(t => new LateLeagueEventPlayer(t.UserID, t.Gamertag, t.Played, t.Wins, t.Losses, t.Goals, t.Kills, t.Deaths,
            t.CarrierKills, mmr.GetValueOrDefault(t.UserID), medals.GetValueOrDefault(t.UserID)));
        return LateLeagueEventStandings.Rank(players, e.Metric, e.MinGames);
    }

    /// <summary>Each player's MMR gained in the matches, as their games changed it (a game with none recorded adds nothing).</summary>
    private async Task<Dictionary<int, int>> MmrGainedAsync(IQueryable<int> matchIDs, CancellationToken ct)
    {
        var matches = _context.MatchedMatches.Where(m => matchIDs.Contains(m.Id));
        var home = await matches.SelectMany(m => m.HomeTeam.Players).GroupBy(p => p.UserID)
            .Select(g => new { UserID = g.Key, Change = g.Sum(p => p.MmrChange ?? 0) }).ToListAsync(ct);
        var away = await matches.SelectMany(m => m.AwayTeam.Players).GroupBy(p => p.UserID)
            .Select(g => new { UserID = g.Key, Change = g.Sum(p => p.MmrChange ?? 0) }).ToListAsync(ct);
        return home.Concat(away).GroupBy(x => x.UserID).ToDictionary(g => g.Key, g => g.Sum(x => x.Change));
    }

    /// <summary>How many times each player earned the medal in the matches' Halo games.</summary>
    private async Task<Dictionary<int, int>> MedalsEarnedAsync(IQueryable<int> matchIDs, long medalID, CancellationToken ct)
    {
        // Through the participants (their XboxUserID index finds the games), as the commendations are read
        var earned = await _context.HaloMatchParticipants.AsNoTracking()
            .Where(p => p.XboxUser.User != null && p.MatchTeam.Match.MatchedMatch != null && matchIDs.Contains(p.MatchTeam.Match.MatchedMatch.Id))
            .SelectMany(p => p.MedalEarned)
            .Where(m => m.MedalID == medalID)
            .Select(m => new { UserID = m.MatchParticipant.XboxUser.User!.Id, m.Count })
            .ToListAsync(ct);
        return earned.GroupBy(x => x.UserID).ToDictionary(g => g.Key, g => g.Sum(x => x.Count));
    }
}
