using GrifballWebApp.Server.Commands;

namespace GrifballWebApp.Server.Test;

/// <summary>/admin strike give's checks of its options (<see cref="LateLeagueStaffCommandsHandler.StrikeInputProblem"/>).</summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class LateLeagueStaffCommandsHandlerTextUnitTests
{
    [TestCase("Left a match", 0, 0, false)]
    [TestCase("Left a match", 6, 0, false)]
    [TestCase("Left a match", 0, 3, false)]
    [TestCase("Left a match", 0, 0, true)]
    public void StrikeInputProblem_OneBanOrNone_IsFine(string reason, int hours, int days, bool untilLifted)
        => Assert.That(LateLeagueStaffCommandsHandler.StrikeInputProblem(reason, hours, days, untilLifted), Is.Null);

    [TestCase(6, 3, false)]
    [TestCase(6, 0, true)]
    [TestCase(-1, 0, false)]
    [TestCase(0, -2, false)]
    public void StrikeInputProblem_MoreThanOneBanOrANegative_IsRefused(int hours, int days, bool untilLifted)
        => Assert.That(LateLeagueStaffCommandsHandler.StrikeInputProblem("Left a match", hours, days, untilLifted), Is.EqualTo(LateLeagueStaffCommandsHandler.OneBanOnly));

    [TestCase("")]
    [TestCase("   ")]
    public void StrikeInputProblem_NoReason_IsRefused(string reason)
        => Assert.That(LateLeagueStaffCommandsHandler.StrikeInputProblem(reason, 0, 0, false), Does.StartWith("Give a reason of 1 to"));
}
