using System.Globalization;
using GrifballWebApp.Domain.LateLeague;

namespace GrifballWebApp.Application.LateLeague;

/// <summary>How a Late League event's metric and values are written for people: the Discord posts and replies.</summary>
public static class LateLeagueEventText
{
    /// <summary>A metric's short name.</summary>
    public static string MetricLabel(LateLeagueEventMetric metric) => metric switch
    {
        LateLeagueEventMetric.Wins => "Wins",
        LateLeagueEventMetric.WinPercent => "Win %",
        LateLeagueEventMetric.Goals => "Goals",
        LateLeagueEventMetric.Kills => "Kills",
        LateLeagueEventMetric.CarrierKills => "Stops",
        LateLeagueEventMetric.KdRatio => "K/D",
        LateLeagueEventMetric.MmrGained => "MMR gained",
        LateLeagueEventMetric.Medal => "Medal",
        _ => metric.ToString(),
    };

    /// <summary>What the event ranks by: its metric, and the medal's name for a medal event.</summary>
    public static string Ranks(LateLeagueEventDto e)
        => e.Metric is LateLeagueEventMetric.Medal ? $"{MetricLabel(e.Metric)}: {e.MedalName ?? "unknown medal"}" : MetricLabel(e.Metric);

    /// <summary>The minimum games, in words.</summary>
    public static string MinimumGames(int minGames) => minGames switch
    {
        0 => "no minimum games",
        1 => "a minimum of 1 game",
        _ => $"a minimum of {minGames} games",
    };

    /// <summary>A standing's value as its metric shows it: a percent, a ratio, a signed MMR, or a count.</summary>
    public static string FormatValue(LateLeagueEventMetric metric, decimal value) => metric switch
    {
        LateLeagueEventMetric.WinPercent => value.ToString("0.#", CultureInfo.InvariantCulture) + "%",
        LateLeagueEventMetric.KdRatio => value.ToString("0.00", CultureInfo.InvariantCulture),
        LateLeagueEventMetric.MmrGained => value.ToString("+0;-0;0", CultureInfo.InvariantCulture),
        _ => value.ToString("0", CultureInfo.InvariantCulture),
    };
}
