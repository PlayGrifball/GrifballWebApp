using GrifballWebApp.Application.LateLeague;
using GrifballWebApp.Domain.LateLeague;

namespace GrifballWebApp.Application.Test;

/// <summary>How a Late League event's metric and values are written for the Discord posts and replies.</summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class LateLeagueEventTextTests
{
    [TestCase(LateLeagueEventMetric.Wins, "Wins")]
    [TestCase(LateLeagueEventMetric.WinPercent, "Win %")]
    [TestCase(LateLeagueEventMetric.Goals, "Goals")]
    [TestCase(LateLeagueEventMetric.Kills, "Kills")]
    [TestCase(LateLeagueEventMetric.CarrierKills, "Stops")]
    [TestCase(LateLeagueEventMetric.KdRatio, "K/D")]
    [TestCase(LateLeagueEventMetric.MmrGained, "MMR gained")]
    [TestCase(LateLeagueEventMetric.Medal, "Medal")]
    [TestCase((LateLeagueEventMetric)99, "99")]
    public void MetricLabel_IsShort(LateLeagueEventMetric metric, string label)
        => Assert.That(LateLeagueEventText.MetricLabel(metric), Is.EqualTo(label));

    [Test]
    public void Ranks_NamesTheMedalOfAMedalEvent()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(LateLeagueEventText.Ranks(new LateLeagueEventDto { Metric = LateLeagueEventMetric.Medal, MedalName = "Killionaire" }), Is.EqualTo("Medal: Killionaire"));
            Assert.That(LateLeagueEventText.Ranks(new LateLeagueEventDto { Metric = LateLeagueEventMetric.Medal }), Is.EqualTo("Medal: unknown medal"));
            Assert.That(LateLeagueEventText.Ranks(new LateLeagueEventDto { Metric = LateLeagueEventMetric.Kills }), Is.EqualTo("Kills"));
        }
    }

    [TestCase(0, "no minimum games")]
    [TestCase(1, "a minimum of 1 game")]
    [TestCase(10, "a minimum of 10 games")]
    public void MinimumGames_IsInWords(int minGames, string words)
        => Assert.That(LateLeagueEventText.MinimumGames(minGames), Is.EqualTo(words));

    [TestCase(LateLeagueEventMetric.WinPercent, 66.7, "66.7%")]
    [TestCase(LateLeagueEventMetric.WinPercent, 50, "50%")]
    [TestCase(LateLeagueEventMetric.KdRatio, 1.5, "1.50")]
    [TestCase(LateLeagueEventMetric.MmrGained, 32, "+32")]
    [TestCase(LateLeagueEventMetric.MmrGained, -12, "-12")]
    [TestCase(LateLeagueEventMetric.MmrGained, 0, "0")]
    [TestCase(LateLeagueEventMetric.Wins, 7, "7")]
    public void FormatValue_IsAsTheMetricShowsIt(LateLeagueEventMetric metric, double value, string text)
        => Assert.That(LateLeagueEventText.FormatValue(metric, (decimal)value), Is.EqualTo(text));
}
