using GrifballWebApp.Domain.Players;
using GrifballWebApp.Server.Commands;

namespace GrifballWebApp.Server.Test;

/// <summary>What /admin lowpriority set tells the staff member each change did (<see cref="LowPriorityCommandsHandler.Said"/>).</summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class LowPriorityCommandsHandlerUnitTests
{
    [TestCase(LowPriorityResult.Given, 3, 20, "On low priority for 3 games. The game forfeited going on it cost 20 MMR.")]
    [TestCase(LowPriorityResult.Given, 1, 20, "On low priority for 1 game. The game forfeited going on it cost 20 MMR.")]
    [TestCase(LowPriorityResult.Changed, 5, 0, "Now on low priority for 5 games (no further forfeit).")]
    [TestCase(LowPriorityResult.Lifted, 0, 0, "Taken off low priority.")]
    [TestCase(LowPriorityResult.Unchanged, 0, 0, "Not on low priority.")]
    [TestCase(LowPriorityResult.Unchanged, 4, 0, "Already on low priority for 4 games.")]
    public void Said_EachResult(LowPriorityResult result, int games, int forfeited, string expected)
        => Assert.That(LowPriorityCommandsHandler.Said(new LowPriorityChange(result, forfeited), games), Is.EqualTo(expected));

    [Test]
    public void ListText_ALongList_FitsAMessage_AndSaysHowManyMoreAreOnTheSite()
    {
        var players = Enumerable.Range(1, 80)
            .Select(i => new GrifballWebApp.Application.Matchmaking.LowPriorityPlayerDto { UserID = i, Name = $"A Long Gamertag Number {i:D3}", GamesLeft = 12 })
            .ToList();

        var text = LowPriorityCommandsHandler.ListText(players);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(text, Has.Length.LessThanOrEqualTo(2000));
            Assert.That(text, Does.StartWith("On low priority:\n- A Long Gamertag Number 001: 12 games left"));
            Assert.That(text, Does.Match(@"…and \d+ more on the site$"));
        }
    }

    [Test]
    public void SetReply_SaysNoSuchPlayer_WhenThereWasNone_ElseWhatChanged()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(LowPriorityCommandsHandler.SetReply(null, 3), Is.EqualTo(PlayerCommandsHandler.NoSuchPlayer));
            Assert.That(LowPriorityCommandsHandler.SetReply(new LowPriorityChange(LowPriorityResult.Lifted, 0), 0), Is.EqualTo("Taken off low priority."));
        }
    }
}
