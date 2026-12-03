using GrifballWebApp.Domain.LateLeague;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using NSubstitute;
using GrifballWebApp.Application.Matchmaking;

namespace GrifballWebApp.Server.Test;

/// <summary>QueueMembershipTests's unit tests: no database, host, file or network. Its other tests stay in
/// GrifballWebApp.Integration.Test.</summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class QueueMembershipUnitTests
{
    [Test]
    public void Messages_AreTheDiscordButtonsOnes()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(QueueMessages.For(QueueJoinResult.NoGamertag), Is.EqualTo("You need a gamertag first: use /verify"));
            Assert.That(QueueMessages.For(QueueJoinResult.AlreadyInQueue), Is.EqualTo("You are already in the Late League queue!"));
            Assert.That(QueueMessages.For(QueueJoinResult.InMatch), Is.EqualTo("You are already in a Late League match!"));
            Assert.That(QueueMessages.For(QueueJoinResult.Joined), Is.EqualTo("You have joined the Late League queue! 🎉"));
            Assert.That(QueueMessages.For(QueueLeaveResult.NotInQueue), Is.EqualTo("You are not in the Late League queue."));
            Assert.That(QueueMessages.For(QueueLeaveResult.Left), Is.EqualTo("You have left the Late League queue"));
        }
    }

    [Test]
    public void Messages_OfAJoinOutcome_NameTheBan_OrLowPriority_OnlyWhenThereIsOne()
    {
        var ban = new QueueBan(null, "Trolling");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(QueueMessages.For(new QueueJoinOutcome(QueueJoinResult.Banned, 0, Ban: ban)), Is.EqualTo("You are banned from the Late League queue until staff lift it. Reason: Trolling"));
            Assert.That(QueueMessages.For(new QueueJoinOutcome(QueueJoinResult.Banned, 0)), Is.EqualTo("You are banned from the Late League queue."));
            Assert.That(QueueMessages.For(new QueueJoinOutcome(QueueJoinResult.Joined, 2, LowPriorityGames: 1, Ban: ban)), Does.EndWith("for 1 more game: players who aren't are matched first."));
            Assert.That(QueueMessages.For(new QueueJoinOutcome(QueueJoinResult.Joined, 2)), Is.EqualTo("You have joined the Late League queue! 🎉"));
            Assert.That(QueueMessages.For(new QueueJoinOutcome(QueueJoinResult.InMatch, 0, Ban: ban)), Is.EqualTo("You are already in a Late League match!"));
        }
    }
}
