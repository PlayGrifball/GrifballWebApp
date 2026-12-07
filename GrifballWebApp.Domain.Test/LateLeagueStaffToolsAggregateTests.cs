using GrifballWebApp.Domain.LateLeague;
using GrifballWebApp.Domain.Players;
using GrifballWebApp.Domain.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Conventions;
using static GrifballWebApp.Domain.Test.MatchedMatchStatusTestData;

namespace GrifballWebApp.Domain.Test;

/// <summary>Late League's staff tools as aggregates: ending a match by staff, swapping players, strikes with queue bans, and MMR adjustments.</summary>
[TestFixture]
[Parallelizable(ParallelScope.All)]
public class LateLeagueStaffToolsAggregateTests
{
    private static readonly DateTime Now = new(2026, 12, 2, 12, 0, 0, DateTimeKind.Utc);
    private static readonly int[] OnlyTheOtherVote = [2];
    private static readonly int[] HomeAfterTheSwap = [2, 4];
    private static readonly int[] AwayAfterTheSwap = [3, 1];
    private static readonly int[] StillInHome = [1, 2];
    private static readonly int[] StillInAway = [3];
    private static readonly int[] AwayWon = [3, 4];
    private static readonly int[] HomeLost = [1, 2];
    private static readonly int[] EveryPlayer = [1, 2, 3, 4];
    private static readonly string[] StrikeChecks = ["CK_Matchmaking_PlayerStrikes_BanHasItsEnd", "CK_Matchmaking_PlayerStrikes_LiftedByWhom"];

    private static IReadOnlyList<IDomainEvent> Events(object aggregate) => ((IHasDomainEvents)aggregate).DomainEvents;

    // The match

    [Test]
    public void DecideByStaff_EndsTheMatchWithTheWinner_AndCountsItAsPlayedToAResult()
    {
        var match = FourPlayers();

        match.DecideByStaff(MatchedSide.Away);

        using (Assert.EnterMultipleScope())
        {
            Assert.That((match.Status, match.WinnerSide, match.MatchID), Is.EqualTo((MatchedMatchStatus.StaffDecided, (MatchedSide?)MatchedSide.Away, (Guid?)null)));
            Assert.That(MatchedMatch.PlayedToAResult.Compile()(match), Is.True, "A game played, as a vote-decided one is");
            Assert.That(MatchedMatch.DecidedWithoutAMatch.Compile()(match), Is.True);
            Assert.That(MatchedMatch.DecidedByVote.Compile()(match), Is.False, "Not by vote");
            Assert.That(match.VoteWinners().Select(p => p.UserID), Is.EqualTo(AwayWon));
            Assert.That(match.VoteLosers().Select(p => p.UserID), Is.EqualTo(HomeLost));
            Assert.That(Events(match).OfType<LateLeagueMatchDecided>().Single().UserIDs, Is.EquivalentTo(EveryPlayer));
        }
    }

    [Test]
    public void DecideByStaff_KickedPlayersNeitherWinNorLose_AndAnEndedMatchIsRefused()
    {
        var match = MatchedMatch.Start([1, 2], [3, 4]);
        match.VoteToKick(1, 4);
        match.VoteToKick(2, 4);
        match.VoteToKick(3, 4);

        match.DecideByStaff(MatchedSide.Home);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(match.VoteWinners().Select(p => p.UserID), Is.EqualTo(StillInHome));
            Assert.That(match.VoteLosers().Select(p => p.UserID), Is.EqualTo(StillInAway), "4 was kicked: no loss for them");
            Assert.That(() => match.DecideByStaff(MatchedSide.Away), Throws.InvalidOperationException);
            Assert.That(() => match.Cancel(), Throws.InvalidOperationException);
            Assert.That(() => FourPlayers().Canceled().DecideByStaff(MatchedSide.Home), Throws.InvalidOperationException);
        }
    }

    [Test]
    public void SwapPlayers_MovesEachToTheOthersSide_AndRaisesTheSwap()
    {
        var match = FourPlayers();
        ((IHasDomainEvents)match).ClearDomainEvents();

        var result = match.SwapPlayers(1, 4);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.EqualTo(SwapResult.Swapped));
            Assert.That(match.HomeTeam.Players.Select(p => p.UserID), Is.EquivalentTo(HomeAfterTheSwap));
            Assert.That(match.AwayTeam.Players.Select(p => p.UserID), Is.EquivalentTo(AwayAfterTheSwap));
            Assert.That(Events(match), Is.EqualTo(new IDomainEvent[] { new LateLeaguePlayersSwapped(match, 1, 4) }));
        }
    }

    [Test]
    public void SwapPlayers_ClearsTheSwappedPlayersVotes_AndKeepsTheOthers()
    {
        var match = FourPlayers();
        match.VoteForWinner(1, WinnerVote.Home);
        match.VoteForWinner(4, WinnerVote.Away);
        match.VoteForWinner(2, WinnerVote.Home);

        match.SwapPlayers(4, 1);

        Assert.That(match.MatchedWinnerVotes.Select(v => v.MatchedPlayer.UserID), Is.EqualTo(OnlyTheOtherVote), "A vote names a side: the swapped players' are cleared");
    }

    [Test]
    public void SwapPlayers_RefusesWhatItCannotDo_AndRaisesNothing()
    {
        var kicked = MatchedMatch.Start([1, 2], [3, 4]);
        kicked.VoteToKick(1, 4);
        kicked.VoteToKick(2, 4);
        kicked.VoteToKick(3, 4);
        var active = FourPlayers();
        ((IHasDomainEvents)active).ClearDomainEvents();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(active.SwapPlayers(1, 2), Is.EqualTo(SwapResult.SameSide));
            Assert.That(active.SwapPlayers(1, 1), Is.EqualTo(SwapResult.SamePlayer));
            Assert.That(active.SwapPlayers(1, 99), Is.EqualTo(SwapResult.NotAPlayer));
            Assert.That(kicked.SwapPlayers(1, 4), Is.EqualTo(SwapResult.Kicked));
            Assert.That(FourPlayers().Canceled().SwapPlayers(1, 3), Is.EqualTo(SwapResult.MatchOver));
            Assert.That(FourPlayers().Reported(Guid.NewGuid()).SwapPlayers(1, 3), Is.EqualTo(SwapResult.MatchOver));
            Assert.That(Events(active), Is.Empty);
        }
    }

    // The queue

    [Test]
    public void CheckJoin_ABannedPlayerCannotJoin_AfterTheGamertagCheck()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(QueuedPlayer.CheckJoin(true, false, false, banned: true), Is.EqualTo(QueueJoinResult.Banned));
            Assert.That(QueuedPlayer.CheckJoin(false, false, false, banned: true), Is.EqualTo(QueueJoinResult.NoGamertag));
            Assert.That(QueuedPlayer.CheckJoin(true, true, true, banned: true), Is.EqualTo(QueueJoinResult.Banned), "Banned whatever else");
            Assert.That(QueuedPlayer.CheckJoin(true, false, false), Is.EqualTo(QueueJoinResult.Joined), "Not banned: as before");
            var join = QueuedPlayer.Join(5, true, false, false, Now, banned: true);
            Assert.That((join.Result, join.Spot), Is.EqualTo((QueueJoinResult.Banned, (QueuedPlayer?)null)));
        }
    }

    // Strikes

    [Test]
    public void Give_RecordsTheStrike_AndRaisesIt()
    {
        var strike = PlayerStrike.Give(7, "  Left a match  ", Now, 2, StrikeBan.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That((strike.UserID, strike.Reason, strike.GivenAt, strike.GivenByUserID), Is.EqualTo((7, "Left a match", Now, 2)));
            Assert.That((strike.BanKind, strike.BanEndsAt, strike.LiftedAt), Is.EqualTo((StrikeBanKind.None, (DateTime?)null, (DateTime?)null)));
            Assert.That(strike.BansAt(Now), Is.False, "A warning bans nobody");
            Assert.That(Events(strike), Is.EqualTo(new IDomainEvent[] { new PlayerStruck(strike) }));
        }
    }

    [Test]
    public void Give_ABanForATime_EndsWhenItsTimeIsUp()
    {
        var strike = PlayerStrike.Give(7, "No show", Now, 2, StrikeBan.For(TimeSpan.FromHours(6)));

        using (Assert.EnterMultipleScope())
        {
            Assert.That((strike.BanKind, strike.BanEndsAt), Is.EqualTo((StrikeBanKind.ForATime, (DateTime?)Now.AddHours(6))));
            Assert.That(strike.BansAt(Now.AddHours(5)), Is.True);
            Assert.That(strike.BansAt(Now.AddHours(6)), Is.False, "Over when its time is up");
            Assert.That(PlayerStrike.InForceAt(Now).Compile()(strike), Is.True, "The query's rule is the same");
            Assert.That(PlayerStrike.InForceAt(Now.AddHours(7)).Compile()(strike), Is.False);
        }
    }

    [Test]
    public void Give_ABanUntilLifted_HoldsUntilStaffLiftIt()
    {
        var strike = PlayerStrike.Give(7, "Trolling", Now, 2, StrikeBan.UntilLifted);

        var lifted = strike.Lift(Now.AddDays(2), 3);

        using (Assert.EnterMultipleScope())
        {
            Assert.That((strike.BanKind, strike.BanEndsAt), Is.EqualTo((StrikeBanKind.UntilLifted, (DateTime?)null)));
            Assert.That(lifted, Is.True);
            Assert.That((strike.LiftedAt, strike.LiftedByUserID), Is.EqualTo(((DateTime?)Now.AddDays(2), (int?)3)));
            Assert.That(strike.BansAt(Now.AddDays(3)), Is.False, "No ban in force once lifted");
            Assert.That(Events(strike).OfType<PlayerBanLifted>().Count(), Is.EqualTo(1));
        }
    }

    [Test]
    public void Lift_OnlyLiftsABanInForce()
    {
        var warning = PlayerStrike.Give(7, "Warning", Now, 2, StrikeBan.None);
        var ended = PlayerStrike.Give(7, "Short", Now, 2, StrikeBan.For(TimeSpan.FromHours(1)));
        var lifted = PlayerStrike.Give(7, "Long", Now, 2, StrikeBan.UntilLifted);
        lifted.Lift(Now, 3);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(warning.Lift(Now, 3), Is.False, "No ban to lift");
            Assert.That(ended.Lift(Now.AddHours(2), 3), Is.False, "It ended already");
            Assert.That(lifted.Lift(Now.AddMinutes(1), 4), Is.False, "Lifted already");
            Assert.That(lifted.LiftedByUserID, Is.EqualTo(3), "By whoever lifted it first");
            Assert.That((warning.LiftedAt, ended.LiftedAt), Is.EqualTo(((DateTime?)null, (DateTime?)null)));
            Assert.That(Events(warning).OfType<PlayerBanLifted>(), Is.Empty);
        }
    }

    [TestCase("", TestName = "Empty")]
    [TestCase("   ", TestName = "Blank")]
    public void Give_RequiresAReason(string reason)
        => Assert.That(() => PlayerStrike.Give(7, reason, Now, 2, StrikeBan.None), Throws.InstanceOf<ArgumentException>());

    [Test]
    public void Give_RefusesAReasonPastItsLimit_AndTakesOneAtIt()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(() => PlayerStrike.Give(7, new string('x', PlayerStrike.ReasonMaxLength + 1), Now, 2, StrikeBan.None), Throws.InstanceOf<ArgumentOutOfRangeException>());
            Assert.That(PlayerStrike.Give(7, new string('x', PlayerStrike.ReasonMaxLength), Now, 2, StrikeBan.None).Reason, Has.Length.EqualTo(PlayerStrike.ReasonMaxLength));
            Assert.That(() => PlayerStrike.Give(0, "Reason", Now, 2, StrikeBan.None), Throws.InstanceOf<ArgumentOutOfRangeException>());
            Assert.That(() => PlayerStrike.Give(7, "Reason", Now, 2, null!), Throws.ArgumentNullException);
        }
    }

    [Test]
    public void StrikeBan_ForATimeIsMoreThanNothingAndAtMostAYear()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(() => StrikeBan.For(TimeSpan.Zero), Throws.InstanceOf<ArgumentOutOfRangeException>());
            Assert.That(() => StrikeBan.For(TimeSpan.FromHours(-1)), Throws.InstanceOf<ArgumentOutOfRangeException>());
            Assert.That(() => StrikeBan.For(PlayerStrike.MaxBan + TimeSpan.FromHours(1)), Throws.InstanceOf<ArgumentOutOfRangeException>());
            Assert.That(StrikeBan.For(PlayerStrike.MaxBan).Duration, Is.EqualTo(PlayerStrike.MaxBan));
            Assert.That((StrikeBan.None.Kind, StrikeBan.UntilLifted.Kind, StrikeBan.UntilLifted.Duration), Is.EqualTo((StrikeBanKind.None, StrikeBanKind.UntilLifted, (TimeSpan?)null)));
        }
    }

    [Test]
    public void ReassignTo_MovesTheStrikeToTheMergeTarget()
    {
        var strike = PlayerStrike.Give(7, "Reason", Now, 2, StrikeBan.None);

        strike.ReassignTo(9);

        Assert.That(strike.UserID, Is.EqualTo(9));
    }

    // MMR adjustments

    [Test]
    public void AdjustMmr_MovesTheRating_RecordsIt_AndTouchesNoRecord()
    {
        var user = User.Seed(userName: "alice", id: 7);
        user.SeedLateLeagueRecord(wins: 3, losses: 2, winStreak: 2);
        ((IHasDomainEvents)user).ClearDomainEvents();

        var adjustment = user.AdjustMmr(150, "  Corrected a missed result  ", 9, Now);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(user.MMR, Is.EqualTo(User.StartingMMR + 150));
            Assert.That((user.Wins, user.Losses, user.WinStreak, user.LossStreak), Is.EqualTo((3, 2, 2, 0)), "Not a game");
            Assert.That((adjustment.Change, adjustment.MmrBefore, adjustment.MmrAfter, adjustment.Reason, adjustment.ByUserID, adjustment.At),
                Is.EqualTo((150, User.StartingMMR, User.StartingMMR + 150, "Corrected a missed result", 9, Now)));
            Assert.That(Events(user), Is.EqualTo(new IDomainEvent[] { new MmrAdjusted(user, adjustment) }));
        }
    }

    [Test]
    public void AdjustMmr_NeverGoesBelowZero_AndKeepsTheChangeAsked()
    {
        var user = User.Seed(userName: "alice", id: 7);

        var adjustment = user.AdjustMmr(-500, "Reset", 9, Now);
        user.AdjustMmr(-500, "Reset again", 9, Now);
        var again = user.AdjustMmr(-100, "Reset more", 9, Now);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(user.MMR, Is.Zero);
            Assert.That((adjustment.Change, adjustment.MmrBefore, adjustment.MmrAfter), Is.EqualTo((-500, User.StartingMMR, User.StartingMMR - 500)));
            Assert.That((again.Change, again.MmrBefore, again.MmrAfter), Is.EqualTo((-100, 0, 0)), "Clamped at 0");
            Assert.That(user.AdjustMmr(-1, "Already at 0", 9, Now).MmrAfter, Is.Zero);
        }
    }

    [Test]
    public void AdjustMmr_RefusesWhatIsNotAnAdjustment_AndRaisesNothing()
    {
        var user = User.Seed(userName: "alice", id: 7);
        ((IHasDomainEvents)user).ClearDomainEvents();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(() => user.AdjustMmr(0, "Nothing", 9, Now), Throws.InstanceOf<ArgumentOutOfRangeException>());
            Assert.That(() => user.AdjustMmr(User.MaxMmrAdjustment + 1, "Too much", 9, Now), Throws.InstanceOf<ArgumentOutOfRangeException>());
            Assert.That(() => user.AdjustMmr(-User.MaxMmrAdjustment - 1, "Too much", 9, Now), Throws.InstanceOf<ArgumentOutOfRangeException>());
            Assert.That(() => user.AdjustMmr(10, " ", 9, Now), Throws.InstanceOf<ArgumentException>());
            Assert.That(() => user.AdjustMmr(10, new string('x', MmrAdjustment.ReasonMaxLength + 1), 9, Now), Throws.InstanceOf<ArgumentOutOfRangeException>());
            Assert.That(user.MMR, Is.EqualTo(User.StartingMMR));
            Assert.That(Events(user), Is.Empty);
        }
    }

    [Test]
    public void MmrAdjustment_ReassignTo_MovesItToTheMergeTarget()
    {
        var adjustment = MmrAdjustment.Record(7, 10, 1000, 1010, "Reason", 2, Now);

        adjustment.ReassignTo(9);

        Assert.That(adjustment.UserID, Is.EqualTo(9));
    }

    // Their configurations

    private static IReadOnlyEntityType Configured<TEntity>(IEntityTypeConfiguration<TEntity> configuration) where TEntity : class
    {
        var modelBuilder = SqlServerConventionSetBuilder.CreateModelBuilder();
        configuration.Configure(modelBuilder.Entity<TEntity>());
        return modelBuilder.Model.FindEntityType(typeof(TEntity))!;
    }

    [Test]
    public void PlayerStrikeConfiguration_TableChecksAndUserKey()
    {
        var entity = Configured(new PlayerStrikeConfiguration());

        using (Assert.EnterMultipleScope())
        {
            Assert.That((entity.GetSchema(), entity.GetTableName()), Is.EqualTo(("Matchmaking", "PlayerStrikes")));
            Assert.That(entity.IsTemporal(), Is.True);
            Assert.That(entity.GetCheckConstraints().Select(c => c.ModelName), Is.EquivalentTo(StrikeChecks));
            Assert.That(entity.FindProperty(nameof(PlayerStrike.Reason))!.GetMaxLength(), Is.EqualTo(PlayerStrike.ReasonMaxLength));
            Assert.That(entity.FindNavigation(nameof(PlayerStrike.User))!.ForeignKey.DeleteBehavior, Is.EqualTo(DeleteBehavior.Restrict), "History: a merge moves it first");
        }
    }

    [Test]
    public void MmrAdjustmentConfiguration_TableChecksAndUserKey()
    {
        var entity = Configured(new MmrAdjustmentConfiguration());

        using (Assert.EnterMultipleScope())
        {
            Assert.That((entity.GetSchema(), entity.GetTableName()), Is.EqualTo(("Auth", "MmrAdjustments")));
            Assert.That(entity.IsTemporal(), Is.True);
            Assert.That(entity.FindCheckConstraint("CK_Auth_MmrAdjustments_Moves")!.Sql, Is.EqualTo(MmrAdjustmentConfiguration.Moves));
            Assert.That(entity.FindProperty(nameof(MmrAdjustment.Reason))!.GetMaxLength(), Is.EqualTo(MmrAdjustment.ReasonMaxLength));
            Assert.That(entity.FindNavigation(nameof(MmrAdjustment.User))!.ForeignKey.DeleteBehavior, Is.EqualTo(DeleteBehavior.Restrict));
        }
    }

    [Test]
    public void MmrChangeConfiguration_TableChecksAndUserKey()
    {
        var entity = Configured(new MmrChangeConfiguration());

        using (Assert.EnterMultipleScope())
        {
            Assert.That((entity.GetSchema(), entity.GetTableName()), Is.EqualTo(("Auth", "MmrChanges")));
            Assert.That(entity.IsTemporal(), Is.True);
            Assert.That(entity.FindCheckConstraint("CK_Auth_MmrChanges_Moves")!.Sql, Is.EqualTo(MmrChangeConfiguration.Moves));
            Assert.That(entity.FindNavigation(nameof(MmrChange.User))!.ForeignKey.DeleteBehavior, Is.EqualTo(DeleteBehavior.Restrict), "History: a merge moves it first");
        }
    }

    [Test]
    public void MmrChange_MovesItsUser_AndRefusesAChangeThatMovesNothing()
    {
        var user = User.Register("alice");
        user.SeedLateLeagueRecord(wins: 1, mmr: 1000);
        var change = user.SetLowPriority(2, new LateLeagueRules(KFactor: 32, WinThreshold: 3, BonusPerWin: 10, MaxBonus: 20, LossThreshold: 3, PenaltyPerLoss: 10, MaxPenalty: 20)).MmrChange!;

        change.ReassignTo(7);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(change.UserID, Is.EqualTo(7));
            Assert.That(() => MmrChange.Record(1, MmrChangeReason.Merge, 1000, 1000), Throws.InstanceOf<ArgumentOutOfRangeException>());
            Assert.That(() => MmrChange.Record(1, MmrChangeReason.Merge, -1, 1000), Throws.InstanceOf<ArgumentOutOfRangeException>());
        }
    }
}
