using GrifballWebApp.Application.Stats;
using GrifballWebApp.Domain.LateLeague;

namespace GrifballWebApp.Application.LateLeague;

/// <summary>A player's totals over an event's window: what any metric ranks by.</summary>
public sealed record LateLeagueEventPlayer(int UserID, string Gamertag, int Games, int Wins, int Losses, long Goals, int Kills, int Deaths,
    int CarrierKills, int MmrGained, int Medals);

/// <summary>How a Late League event orders its players: by its metric, the players below its minimum games after those ranked.</summary>
public static class LateLeagueEventStandings
{
    /// <summary>The value a metric ranks a player by. Kills over deaths is the kills when there are no deaths (one that never
    /// died is ahead of one with the same kills who did).</summary>
    public static decimal ValueOf(LateLeagueEventMetric metric, LateLeagueEventPlayer p) => metric switch
    {
        LateLeagueEventMetric.Wins => p.Wins,
        LateLeagueEventMetric.WinPercent => StatMath.WinPercent(p.Wins, p.Games) ?? 0m,
        LateLeagueEventMetric.Goals => p.Goals,
        LateLeagueEventMetric.Kills => p.Kills,
        LateLeagueEventMetric.CarrierKills => p.CarrierKills,
        LateLeagueEventMetric.KdRatio => StatMath.KdRatio(p.Kills, p.Deaths) ?? p.Kills,
        LateLeagueEventMetric.MmrGained => p.MmrGained,
        LateLeagueEventMetric.Medal => p.Medals,
        _ => throw new ArgumentOutOfRangeException(nameof(metric), metric, "Not a metric"),
    };

    /// <summary>
    /// The standings: the players with at least <paramref name="minGames"/> games ranked by value, highest first, those with the
    /// same value sharing a rank (1, 1, 3) and ordered by games played (fewest first), then name; then the others, unranked, in
    /// the same order.
    /// </summary>
    public static List<LateLeagueEventStandingDto> Rank(IEnumerable<LateLeagueEventPlayer> players, LateLeagueEventMetric metric, int minGames)
    {
        var lines = players
            .Select(p => (Player: p, Value: ValueOf(metric, p)))
            .OrderByDescending(x => x.Value)
            .ThenBy(x => x.Player.Games)
            .ThenBy(x => x.Player.Gamertag, StringComparer.OrdinalIgnoreCase)
            .ThenBy(x => x.Player.UserID)
            .ToList();
        var ranked = lines.Where(x => x.Player.Games >= minGames).ToList();
        var unranked = lines.Where(x => x.Player.Games < minGames);
        var standings = new List<LateLeagueEventStandingDto>();
        for (var i = 0; i < ranked.Count; i++)
        {
            // Tied with the player above: their rank; else one more than the players ahead
            var rank = i > 0 && ranked[i].Value == ranked[i - 1].Value ? standings[i - 1].Rank!.Value : i + 1;
            standings.Add(Line(ranked[i].Player, ranked[i].Value, rank));
        }
        standings.AddRange(unranked.Select(x => Line(x.Player, x.Value, null)));
        return standings;
    }

    private static LateLeagueEventStandingDto Line(LateLeagueEventPlayer p, decimal value, int? rank) => new()
    {
        Rank = rank,
        UserID = p.UserID,
        Gamertag = p.Gamertag,
        Games = p.Games,
        Wins = p.Wins,
        Losses = p.Losses,
        Value = value,
    };
}
