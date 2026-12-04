using GrifballWebApp.Domain.LateLeague;
using GrifballWebApp.Domain.Players;
using GrifballWebApp.Domain.Shared;
using System.Reflection;

namespace GrifballWebApp.Domain.Test;

/// <summary>
/// A spot in the Late League queue as an aggregate (#347): joined through <see cref="QueuedPlayer.Join"/> by
/// the rules of <see cref="QueuedPlayer.CheckJoin"/>, put back at the front through <see cref="QueuedPlayer.PutBackAtFront"/>,
/// and matched out through <see cref="QueuedPlayer.MatchUp"/>.
/// </summary>
[TestFixture]
[Parallelizable(ParallelScope.All)]
public class QueuedPlayerAggregateTests
{
    private static readonly DateTime Now = new(2026, 11, 8, 12, 0, 0, DateTimeKind.Utc);
    private static readonly int[] sourceArray = new[] { 5, 3, 1, 6, 2, 4, 7 };
    private static readonly int[] expected = new[] { 1, 2, 3 };
    private static readonly int[] expectedArray = new[] { 4, 5, 6 };
    private static readonly int[] expectedArray0 = new[] { 3, 1, 2 };
    private static readonly int[] expectedArray1 = new[] { 3, 2 };
    private static readonly int[][] RoomForAll = [[3, 4], [5, 6], [1, 2]];
    private static readonly int[][] NoRoom = [[3, 4, 5, 6]];
    private static readonly int[][] OneSpotShort = [[3, 4, 5, 6, 1]];
    private static readonly int[] ExpectedMatchOrder = [2, 3, 4, 1];
    private static readonly bool[] ExpectedLowPriorityFlags = [false, false, false, true];

    [TestCase(false, false, false, QueueJoinResult.NoGamertag)]
    [TestCase(false, true, true, QueueJoinResult.NoGamertag)]
    [TestCase(true, true, false, QueueJoinResult.InMatch)]
    [TestCase(true, true, true, QueueJoinResult.InMatch)]
    [TestCase(true, false, true, QueueJoinResult.AlreadyInQueue)]
    [TestCase(true, false, false, QueueJoinResult.Joined)]
    public void CheckJoin_NeedsAGamertag_NoMatch_AndNoSpotYet(bool hasGamertag, bool inMatch, bool inQueue, QueueJoinResult expected)
        => Assert.That(QueuedPlayer.CheckJoin(hasGamertag, inMatch, inQueue), Is.EqualTo(expected));

    [Test]
    public void Join_IsTheUsersSpot_FromThen()
    {
        var join = QueuedPlayer.Join(4, hasGamertag: true, inMatch: false, inQueue: false, Now);
        var spot = join.Spot!;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(join.Result, Is.EqualTo(QueueJoinResult.Joined));
            Assert.That(spot.UserID, Is.EqualTo(4));
            Assert.That(spot.JoinedAt, Is.EqualTo(Now));
            Assert.That(spot.IsOf(4), Is.True);
            Assert.That(spot.IsOf(5), Is.False);
            Assert.That(QueuedPlayer.Of(4).Compile()(spot), Is.True);
            Assert.That(QueuedPlayer.Of(5).Compile()(spot), Is.False);
        }
    }

    [TestCase(false, false, false, QueueJoinResult.NoGamertag)]
    [TestCase(true, true, false, QueueJoinResult.InMatch)]
    [TestCase(true, false, true, QueueJoinResult.AlreadyInQueue)]
    public void Join_Refused_GivesNoSpot(bool hasGamertag, bool inMatch, bool inQueue, QueueJoinResult expected)
    {
        var join = QueuedPlayer.Join(4, hasGamertag, inMatch, inQueue, Now);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(join.Result, Is.EqualTo(expected));
            Assert.That(join.Spot, Is.Null);
        }
    }

    // No public path into the queue skips the rules: the app gets a spot only from Join (checked) and PutBackAtFront (a
    // canceled match's players), and has no constructor or setter to make one itself
    [Test]
    public void ASpot_ComesOnlyFromJoin_OrPutBackAtFront()
    {
        static bool MakesSpots(Type t) => t == typeof(QueuedPlayer) || t == typeof(QueueJoin) || typeof(IEnumerable<QueuedPlayer>).IsAssignableFrom(t);
        var makers = typeof(QueuedPlayer).GetMethods(BindingFlags.Public | BindingFlags.Static)
            .Where(m => MakesSpots(m.ReturnType))
            // MatchOrder only orders the spots it is given
            .Where(m => m.Name != nameof(QueuedPlayer.MatchOrder))
            .Select(m => m.Name)
            .ToList();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(makers, Is.EquivalentTo(new[] { nameof(QueuedPlayer.Join), nameof(QueuedPlayer.PutBackAtFront) }));
            Assert.That(typeof(QueuedPlayer).GetConstructors(BindingFlags.Public | BindingFlags.Instance), Is.Empty);
            Assert.That(typeof(QueuedPlayer).GetProperties().Where(p => p.DeclaringType == typeof(QueuedPlayer) && p.SetMethod?.IsPublic == true), Is.Empty);
        }
    }

    [Test]
    public void MatchOrder_PutsLowPriorityLast_ThenLongestQueuedFirst()
    {
        var rules = new LateLeagueRules(KFactor: 32, WinThreshold: 3, BonusPerWin: 10, MaxBonus: 20, LossThreshold: 3, PenaltyPerLoss: 10, MaxPenalty: 20);
        var users = Enumerable.Range(1, 4).Select(id => User.Seed(id: id)).ToList();
        users[0].SetLowPriority(1, rules); // Joined first, but low priority
        var queue = users.Select(u => QueuedPlayer.Seed(u, Now.AddMinutes(u.Id))).Reverse().ToList();

        var ordered = QueuedPlayer.MatchOrder(queue).ToList();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(ordered.Select(x => x.UserID), Is.EqualTo(ExpectedMatchOrder));
            Assert.That(ordered.Select(x => x.IsLowPriority), Is.EqualTo(ExpectedLowPriorityFlags));
        }
    }

    [TestCase(0)]
    [TestCase(-1)]
    public void Join_RefusesNoUser(int userId)
        => Assert.That(() => QueuedPlayer.Join(userId, hasGamertag: true, inMatch: false, inQueue: false, Now), Throws.InstanceOf<ArgumentOutOfRangeException>());

    [Test]
    public void MatchUp_TakesWholeMatches_LongestQueuedFirst()
    {
        // Joined out of key order: the order is the join time's
        var queue = sourceArray.Select(id => QueuedPlayer.Seed(id, Now.AddMinutes(id))).Reverse().ToList();

        var matches = QueuedPlayer.MatchUp(queue, 3);

        Assert.That(matches.Select(m => m.Select(x => x.UserID)), Is.EqualTo(new[] { expected, expectedArray }), "7 waits for two more");
    }

    [Test]
    public void MatchUp_LowPriority_WaitsBehindEveryoneElse()
    {
        var rules = new LateLeagueRules(KFactor: 32, WinThreshold: 3, BonusPerWin: 10, MaxBonus: 20, LossThreshold: 3, PenaltyPerLoss: 10, MaxPenalty: 20);
        // 1 and 2 joined first, on low priority; 3 to 6 after
        var users = Enumerable.Range(1, 6).Select(id => User.Seed(id: id)).ToList();
        users[0].SetLowPriority(2, rules);
        users[1].SetLowPriority(1, rules);
        var queue = users.Select(u => QueuedPlayer.Seed(u, Now.AddMinutes(u.Id))).ToList();

        var two = QueuedPlayer.MatchUp(queue, 2);
        var four = QueuedPlayer.MatchUp(queue, 4);
        var five = QueuedPlayer.MatchUp(queue, 5);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(two.Select(m => m.Select(x => x.UserID)), Is.EqualTo(RoomForAll), "Room for all: they play, last");
            Assert.That(four.Select(m => m.Select(x => x.UserID)), Is.EqualTo(NoRoom), "No room: they wait");
            Assert.That(five.Select(m => m.Select(x => x.UserID)), Is.EqualTo(OneSpotShort), "A spot short: the longest queued of them fills it");
        }
    }

    [TestCase(0)]
    [TestCase(-2)]
    [TestCase(5)]
    public void MatchUp_TooFewPlayers_OrNoMatchSize_MatchesNobody(int playersPerMatch)
    {
        var queue = Enumerable.Range(1, 4).Select(id => QueuedPlayer.Seed(id, Now)).ToList();

        Assert.That(QueuedPlayer.MatchUp(queue, playersPerMatch), Is.Empty);
    }

    [Test]
    public void PutBackAtFront_EmptyQueue_EndsASecondBeforeTheMatchBegan()
    {
        var back = QueuedPlayer.PutBackAtFront([3, 1, 2], Now, []);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(back.Select(x => x.UserID), Is.EqualTo(expectedArray0));
            Assert.That(back.Select(x => x.JoinedAt), Is.EqualTo(new[] { Now.AddSeconds(-3), Now.AddSeconds(-2), Now.AddSeconds(-1) }));
        }
    }

    [Test]
    public void PutBackAtFront_GoesAheadOfSomeoneQueuedBeforeTheMatchBegan()
    {
        var earlier = Now.AddMinutes(-10);
        var back = QueuedPlayer.PutBackAtFront([3, 1], Now, [QueuedPlayer.Seed(9, earlier), QueuedPlayer.Seed(8, Now.AddMinutes(5))]);

        Assert.That(back.Select(x => x.JoinedAt), Is.EqualTo(new[] { earlier.AddSeconds(-2), earlier.AddSeconds(-1) }));
    }

    [Test]
    public void PutBackAtFront_LeavesOutThoseQueuedAgain_AndTheSamePlayerTwice()
    {
        var back = QueuedPlayer.PutBackAtFront([3, 1, 3, 2], Now, [QueuedPlayer.Seed(1, Now.AddMinutes(1))]);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(back.Select(x => x.UserID), Is.EqualTo(expectedArray1));
            Assert.That(back.Select(x => x.JoinedAt), Is.EqualTo(new[] { Now.AddSeconds(-2), Now.AddSeconds(-1) }));
        }
    }

    [Test]
    public void IsPlayingIn_AMatchStillPlayed_NotOnceKicked()
    {
        var match = MatchedMatch.Start([1, 2], [3, 4]);
        match.HomeTeam.Players.Single(x => x.UserID == 2).Kick();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(QueuedPlayer.Seed(1, Now).IsPlayingIn([match]), Is.True);
            Assert.That(QueuedPlayer.Seed(4, Now).IsPlayingIn([match]), Is.True);
            Assert.That(QueuedPlayer.Seed(2, Now).IsPlayingIn([match]), Is.False, "Kicked");
            Assert.That(QueuedPlayer.Seed(5, Now).IsPlayingIn([match]), Is.False);
            Assert.That(QueuedPlayer.Seed(1, Now).IsPlayingIn([]), Is.False);
        }
    }

    [Test]
    public void IsPlayingIn_NotAMatchOver()
    {
        var match = MatchedMatch.Start([1, 2], [3, 4]);
        match.Cancel();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(match.IsStillPlaying(1), Is.False);
            Assert.That(QueuedPlayer.Seed(1, Now).IsPlayingIn([match]), Is.False, "Canceled");
        }
    }
}
