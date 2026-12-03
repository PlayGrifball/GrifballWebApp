using GrifballWebApp.Domain.LateLeague;
using Microsoft.EntityFrameworkCore;

namespace GrifballWebApp.Domain.Test;

public partial class EntityConfigurationUnitTests
{
    [Test]
    public void LateLeagueEventConfiguration_ItsOwnTable_WithHistory_AndTheRulesTheDatabaseCanHold()
    {
        var entity = Configured(new LateLeagueEventConfiguration());

        using (Assert.EnterMultipleScope())
        {
            Assert.That(TableOf(entity), Is.EqualTo(("Matchmaking", "LateLeagueEvents")));
            Assert.That(entity.IsTemporal(), Is.True, "What an event said before each edit");
            Assert.That(KeyOf(entity), Is.EqualTo(new List<string> { nameof(LateLeagueEvent.LateLeagueEventID) }));
            Assert.That((NullableOf(entity, nameof(LateLeagueEvent.Name)), MaxLengthOf(entity, nameof(LateLeagueEvent.Name))),
                Is.EqualTo(((bool?)false, (int?)LateLeagueEvent.NameMaxLength)));
            Assert.That(MaxLengthOf(entity, nameof(LateLeagueEvent.Description)), Is.EqualTo(LateLeagueEvent.DescriptionMaxLength));
            Assert.That(IndexIsUnique(entity, nameof(LateLeagueEvent.StartsAt)), Is.False);
            Assert.That(entity.FindCheckConstraint("CK_Matchmaking_LateLeagueEvents_EndsAfterStart")!.Sql, Is.EqualTo("StartsAt < EndsAt"));
            Assert.That(entity.FindCheckConstraint("CK_Matchmaking_LateLeagueEvents_MetricKnown")!.Sql, Is.EqualTo("Metric BETWEEN 1 AND 8"));
            Assert.That(entity.FindCheckConstraint("CK_Matchmaking_LateLeagueEvents_MinGamesInRange")!.Sql, Is.EqualTo("MinGames BETWEEN 0 AND 100"));
            Assert.That(entity.FindCheckConstraint("CK_Matchmaking_LateLeagueEvents_WinPercentNeedsMinGames")!.Sql, Is.EqualTo("Metric <> 2 OR MinGames >= 1"));
            Assert.That(entity.FindCheckConstraint("CK_Matchmaking_LateLeagueEvents_MedalOnlyForMedalMetric")!.Sql,
                Is.EqualTo("(Metric = 8 AND MedalID IS NOT NULL) OR (Metric <> 8 AND MedalID IS NULL)"));
        }
    }
}
