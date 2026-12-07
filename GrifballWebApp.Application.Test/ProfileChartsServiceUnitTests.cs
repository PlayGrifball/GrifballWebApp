using GrifballWebApp.Application.Profile;
using GrifballWebApp.Application.Test.TestDoubles;
using GrifballWebApp.Domain.Halo;
using GrifballWebApp.Domain.LateLeague;
using GrifballWebApp.Domain.Players;
using GrifballWebApp.Domain.Shared;
using Microsoft.EntityFrameworkCore.Diagnostics;
using NSubstitute;

namespace GrifballWebApp.Application.Test;

/// <summary>ProfileChartsService against the fake IApplicationDbContext: the nights a player played on, and their MMR over time.</summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
internal sealed class ProfileChartsServiceUnitTests : ApplicationDbContextTests
{
    private const long AliceXuid = 10;
    private const long BobXuid = 20;

    private ProfileChartsService _service = null!;

    /// <summary>The audit stamps the app's context sets: an MMR change's time is when it was made (its CreatedAt).</summary>
    protected override IReadOnlyList<IInterceptor> Interceptors => [new AuditInterceptor(Substitute.For<ICurrentUserService>())];

    [SetUp]
    public async Task SetUp()
    {
        _service = new ProfileChartsService(Context);
        var alice = XboxUser.FromXbox(AliceXuid, "Alice");
        var bob = XboxUser.FromXbox(BobXuid, "Bob");
        Context.XboxUsers.AddRange(alice, bob);
        Context.Users.AddRange(
            User.Seed(userName: "alice", xboxUser: alice, id: 1, mmr: 1040),
            User.Seed(userName: "bob", xboxUser: bob, id: 2),
            User.Seed(userName: "noxbox", id: 3));
        await Context.SaveChangesAsync();
    }

    private void AddMatch(int number, DateTime start, params long[] xuids)
    {
        var match = Match.Seed(new Guid(number, 0, 0, new byte[8]), startTime: start, duration: TimeSpan.FromMinutes(10));
        match.AddTeam(0, 0, Outcomes.Won);
        foreach (var xuid in xuids)
            match.AddParticipant(0, xuid, new MatchParticipantStats { Kills = 1 }, []);
        Context.Matches.Add(match);
    }

    private static DateTime Utc(int month, int day, int hour) => new(2026, month, day, hour, 0, 0, DateTimeKind.Utc);

    [Test]
    public async Task GetActivityAsync_CountsTheGamesOfEachNight_InLeagueTime()
    {
        // 8 PM and 11 PM Eastern on Oct 1, 1 AM Eastern on Oct 2 (still Oct 1's night), and 9 PM Eastern on Oct 3; Bob's only
        AddMatch(1, Utc(10, 2, 0), AliceXuid, BobXuid);
        AddMatch(2, Utc(10, 2, 3), AliceXuid);
        AddMatch(3, Utc(10, 2, 5), AliceXuid);
        AddMatch(4, Utc(10, 4, 1), AliceXuid);
        AddMatch(5, Utc(10, 5, 1), BobXuid);
        await Context.SaveChangesAsync();

        var days = await _service.GetActivityAsync(1);

        Assert.That(days!.Select(d => (d.Date, d.Games)), Is.EqualTo(new[] { (new DateOnly(2026, 10, 1), 3), (new DateOnly(2026, 10, 3), 1) }));
    }

    [Test]
    public async Task GetActivityAsync_IsEmptyWithoutAnXboxAccount_AndNullForNoSuchUser()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(await _service.GetActivityAsync(3), Is.Empty);
            Assert.That(await _service.GetActivityAsync(99), Is.Null);
        }
    }

    [Test]
    public async Task GetMmrHistoryAsync_WorksBackFromTheMmrNow_ThroughGamesAndAdjustments()
    {
        // Alice is at 1040: +25 on Oct 1, an adjustment of +30 on Oct 2, -15 on Oct 3, so she started at 1000
        var first = MatchedMatch.Start([1], [2], Utc(10, 1, 1));
        first.RecordMmrChange(1, 25);
        first.RecordMmrChange(2, -25);
        var third = MatchedMatch.Start([2], [1], Utc(10, 3, 1));
        third.RecordMmrChange(1, -15);
        var unkept = MatchedMatch.Start([1], [2], Utc(9, 1, 1));
        Context.MatchedMatches.AddRange(first, third, unkept);
        var alice = Context.Users.Local.Single(u => u.Id == 1);
        Context.MmrAdjustments.Add(MmrAdjustment.Record(1, 30, 1025, 1055, "Missed a result", 2, Utc(10, 2, 1)));
        await Context.SaveChangesAsync();

        var history = await _service.GetMmrHistoryAsync(alice.Id);

        Assert.That(history, Is.Not.Null);
        using (Assert.EnterMultipleScope())
        {
            Assert.That((history!.Start, history.Current), Is.EqualTo((1000, 1040)));
            Assert.That(history.Points.Select(p => (p.At, p.Mmr, p.Change, p.Kind)), Is.EqualTo(new[]
            {
                (Utc(10, 1, 1), 1025, 25, MmrChangeKind.Game),
                (Utc(10, 2, 1), 1055, 30, MmrChangeKind.Adjustment),
                (Utc(10, 3, 1), 1040, -15, MmrChangeKind.Game),
            }));
        }
    }

    [Test]
    public async Task GetMmrHistoryAsync_StartsAgainFromAnAdjustmentsOwnValues_PastAChangeNotKept()
    {
        // A low-priority penalty took 20 before the adjustment, and isn't kept: the adjustment says it went 980 to 1010
        var game = MatchedMatch.Start([1], [2], Utc(10, 1, 1));
        game.RecordMmrChange(1, 25);
        Context.MatchedMatches.Add(game);
        Context.MmrAdjustments.Add(MmrAdjustment.Record(1, 30, 980, 1010, "Missed a result", 2, Utc(10, 2, 1)));
        var later = MatchedMatch.Start([1], [2], Utc(10, 3, 1));
        later.RecordMmrChange(1, 30);
        Context.MatchedMatches.Add(later);
        await Context.SaveChangesAsync();

        var history = await _service.GetMmrHistoryAsync(1);

        // From 1040 now: 1010 after the adjustment (its own after), 980 before it, so 955 before the first game
        Assert.That((history!.Start, string.Join(",", history.Points.Select(p => p.Mmr))), Is.EqualTo((955, "980,1010,1040")));
    }

    [Test]
    public async Task GetMmrHistoryAsync_DrawsALowPriorityForfeit_FromWhatWasKeptOfIt()
    {
        // Alice at 1040 goes on low priority: the forfeited game takes 20, kept as an MMR change
        var game = MatchedMatch.Start([1], [2], Utc(10, 1, 1));
        game.RecordMmrChange(1, 40);
        Context.MatchedMatches.Add(game);
        var alice = Context.Users.Local.Single(u => u.Id == 1);
        var forfeit = alice.SetLowPriority(2, new LateLeagueRules(KFactor: 32, WinThreshold: 3, BonusPerWin: 10, MaxBonus: 20, LossThreshold: 3, PenaltyPerLoss: 10, MaxPenalty: 20));
        Context.MmrChanges.Add(forfeit.MmrChange!);
        await Context.SaveChangesAsync();

        var history = await _service.GetMmrHistoryAsync(1);

        Assert.That(history!.Points.Select(p => (p.Mmr, p.Change, p.Kind)), Is.EqualTo(new[]
        {
            (1040, 40, MmrChangeKind.Game),
            (1020, -20, MmrChangeKind.LowPriority),
        }));
    }

    [Test]
    public async Task GetMmrHistoryAsync_StartsAndEndsAtTheMmrNow_WithoutChanges_AndIsNullForNoSuchUser()
    {
        var history = await _service.GetMmrHistoryAsync(2);

        using (Assert.EnterMultipleScope())
        {
            Assert.That((history!.Start, history.Current, history.Points.Count), Is.EqualTo((User.StartingMMR, User.StartingMMR, 0)));
            Assert.That(await _service.GetMmrHistoryAsync(99), Is.Null);
        }
    }
}
