using GrifballWebApp.Domain.LateLeague;
using static GrifballWebApp.Domain.Test.MatchedMatchStatusTestData;

namespace GrifballWebApp.Domain.Test;

/// <summary>A match keeps what it did to each player's MMR (gained positive, lost negative), for the Late League events.</summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
public class MatchedMmrChangeUnitTests
{
    [Test]
    public void RecordMmrChange_IsKeptOnThePlayer_OfEitherSide()
    {
        var match = FourPlayers();

        var home = match.RecordMmrChange(1, 25);
        var away = match.RecordMmrChange(3, -18);

        using (Assert.EnterMultipleScope())
        {
            Assert.That((home, away), Is.EqualTo((true, true)));
            Assert.That(match.Players.ToDictionary(p => p.UserID, p => p.MmrChange),
                Is.EqualTo(new Dictionary<int, int?> { [1] = 25, [2] = null, [3] = -18, [4] = null }));
        }
    }

    [Test]
    public void RecordMmrChange_ForAUserNotInTheMatch_ChangesNothing()
    {
        var match = FourPlayers();

        var recorded = match.RecordMmrChange(99, 25);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(recorded, Is.False);
            Assert.That(match.Players.Select(p => p.MmrChange), Is.All.Null);
        }
    }

    [Test]
    public void AGameBeforeItWasKept_HasNoChange()
        => Assert.That(FourPlayers().Players.Select(p => p.MmrChange), Is.All.Null);
}
