using DiscordInterface.Generated;
using DiscordInterfaces;
using GrifballWebApp.Application.Database;
using GrifballWebApp.Application.Matchmaking;
using GrifballWebApp.Application.Queries;
using GrifballWebApp.Domain.LateLeague;
using GrifballWebApp.Domain.Players;
using GrifballWebApp.Infrastructure;
using GrifballWebApp.Server.Commands;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using GrifballWebApp.Application.Discord;

namespace GrifballWebApp.Server.Test;

/// <summary>
/// The /admin lateleague, /admin strike and /admin rating commands past the staff gate (<see cref="LateLeagueStaffCommandsHandler"/>):
/// each reply, refusals included, on a temp-file SQLite GrifballContext with the real services and a fixed clock.
/// </summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class LateLeagueStaffCommandsHandlerActionsUnitTests : SqliteGrifballContextFixture
{
    private const ulong StaffDiscordID = 42;
    private const ulong PlayerDiscordID = 43;
    private static readonly DateTimeOffset Now = new(2026, 12, 2, 12, 0, 0, TimeSpan.Zero);
    private readonly FakeTimeProvider _time = new(Now);

    private ContextDatabaseLocks Locks() => new(Db, _time);

    private LateLeagueStaffCommandsHandler Handler(IQueueRepository? queue = null, IDatabaseLocks? locks = null) => new(new DiscordCaller(Db),
        new CommandLookups(Db, null!, new GrifballWebApp.Application.XboxAccounts.XboxAccountService(Db), new GrifballWebApp.Application.Seasons.SeasonVisibility(Db)),
        new LateLeagueStaffService(Db, locks ?? Locks(), queue ?? new QueueRepository(Db, _time), Options.Create(new DiscordOptions()), _time),
        new PlayerStrikeService(Db, locks ?? Locks(), _time), new MmrAdjustmentService(Db, locks ?? Locks(), _time));

    /// <summary>What a command replied, the reply's own interaction each time (a recorder holds one).</summary>
    private static async Task<string?> Say(Func<IDiscordInteractionContext, Task> command, ulong caller = StaffDiscordID)
    {
        var recorder = new CommandContextRecorder(caller);
        await command(recorder.Context);
        return recorder.Content();
    }

    private async Task<User> Staffer() => await AddUser(StaffDiscordID, "Staffer", DiscordCaller.Roles.Commissioner);

    /// <summary>Players P1, P2, ...: each with a gamertag and a Discord account.</summary>
    private async Task<User[]> Players(int count)
    {
        var users = new List<User>();
        for (var i = 1; i <= count; i++)
            users.Add(await AddUser((ulong)(100 + i), $"P{i}"));
        return [.. users];
    }

    private async Task<MatchedMatch> Match(User[] home, User[] away)
    {
        var match = MatchedMatch.Start(home.Select(u => u.Id), away.Select(u => u.Id), _time.GetUtcNow().UtcDateTime);
        Db.MatchedMatches.Add(match);
        await Db.SaveChangesAsync();
        Db.ChangeTracker.Clear();
        return match;
    }

    /// <summary>A match of four players, the last of the away side kicked out of it by a majority.</summary>
    private async Task<MatchedMatch> MatchWithAKickedPlayer(User[] players)
    {
        var match = await Match([players[0], players[1]], [players[2], players[3]]);
        var loaded = await Db.MatchedMatches.WithPlayersAndVotes().SingleAsync(m => m.Id == match.Id);
        loaded.VoteToKick(players[0].Id, players[3].Id);
        loaded.VoteToKick(players[1].Id, players[3].Id);
        loaded.VoteToKick(players[2].Id, players[3].Id);
        await Db.SaveChangesAsync();
        Db.ChangeTracker.Clear();
        return match;
    }

    private async Task Ban(User player, StrikeBan ban, int minutesAgo = 0)
    {
        Db.PlayerStrikes.Add(PlayerStrike.Give(player.Id, "No show", _time.GetUtcNow().UtcDateTime.AddMinutes(-minutesAgo), 1, ban));
        await Db.SaveChangesAsync();
        Db.ChangeTracker.Clear();
    }

    private static string Unix(DateTimeOffset at) => at.ToUnixTimeSeconds().ToString(System.Globalization.CultureInfo.InvariantCulture);

    private static IDatabaseLocks BusyLocks()
    {
        var locks = Substitute.For<IDatabaseLocks>();
        locks.AcquireQueueLockAsync(Arg.Any<TimeSpan?>(), Arg.Any<CancellationToken>()).ThrowsAsync(new QueueBusyException());
        return locks;
    }

    [Test]
    public async Task EveryCommandThatChangesTheQueueOrAMatch_WhileTheQueueIsBusy_SaysToTryAgain()
    {
        await Staffer();
        var players = await Players(4);
        var match = await Match([players[0], players[1]], [players[2], players[3]]);
        var handler = Handler(locks: BusyLocks());
        var commands = new List<Func<IDiscordInteractionContext, Task>>
        {
            c => handler.EndMatch(c, "id:" + match.Id, MatchedSide.Home),
            c => handler.CancelMatch(c, "id:" + match.Id, requeue: true),
            c => handler.SwapPlayers(c, "id:" + match.Id, "P1", "P3"),
            c => handler.QueueAdd(c, "P1"),
            c => handler.QueueRemove(c, "P1"),
            c => handler.QueueClear(c),
            c => handler.GiveStrike(c, "P1", "No show", 0, 0, untilLifted: true),
            c => handler.AdjustRating(c, "P1", 50, "Fixed"),
        };

        var replies = new List<string?>();
        foreach (var command in commands)
            replies.Add(await Say(command));

        Assert.That(replies, Is.All.EqualTo(QueueBusyException.Reply));
    }

    [Test]
    public async Task EveryCommand_ByAPlayerWhoIsNotStaff_IsRefused_AndChangesNothing()
    {
        await AddUser(PlayerDiscordID, "Plain", DiscordCaller.Roles.Player);
        var players = await Players(4);
        var match = await Match([players[0], players[1]], [players[2], players[3]]);
        var commands = new List<Func<IDiscordInteractionContext, Task>>
        {
            c => Handler().EndMatch(c, "id:" + match.Id, MatchedSide.Home),
            c => Handler().CancelMatch(c, "id:" + match.Id, requeue: true),
            c => Handler().SwapPlayers(c, "id:" + match.Id, "P1", "P3"),
            c => Handler().QueueAdd(c, "P1"),
            c => Handler().QueueRemove(c, "P1"),
            c => Handler().QueueClear(c),
            c => Handler().GiveStrike(c, "P1", "No show", 0, 0, untilLifted: true),
            c => Handler().LiftBan(c, "P1"),
            c => Handler().ListStrikes(c, "P1"),
            c => Handler().AdjustRating(c, "P1", 50, "Fixed"),
        };

        var replies = new List<string?>();
        foreach (var command in commands)
            replies.Add(await Say(command, PlayerDiscordID));

        var saved = await Db.MatchedMatches.AsNoTracking().SingleAsync();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(replies, Is.All.EqualTo(DiscordCaller.MissingRole(DiscordCaller.Roles.Staff)));
            Assert.That(saved.Status, Is.EqualTo(MatchedMatchStatus.Active));
            Assert.That(await Db.QueuedPlayer.CountAsync(), Is.Zero);
            Assert.That(await Db.PlayerStrikes.CountAsync(), Is.Zero);
            Assert.That(await Db.MmrAdjustments.CountAsync(), Is.Zero);
        }
    }

    [Test]
    public async Task MatchCommands_NamingNoMatch_SayNoSuchMatch()
    {
        await Staffer();
        await Players(2);

        var replies = new[]
        {
            await Say(c => Handler().EndMatch(c, "abc", MatchedSide.Home)),
            await Say(c => Handler().EndMatch(c, "#99999", MatchedSide.Home)),
            await Say(c => Handler().CancelMatch(c, "abc", requeue: false)),
            await Say(c => Handler().CancelMatch(c, "id:99999", requeue: true)),
            await Say(c => Handler().SwapPlayers(c, "abc", "P1", "P2")),
            await Say(c => Handler().SwapPlayers(c, "99999", "P1", "P2")),
        };

        Assert.That(replies, Is.All.EqualTo(LateLeagueStaffCommandsHandler.NoSuchMatch));
    }

    [Test]
    public async Task EndMatch_DecidesIt_ThenSaysItIsOver()
    {
        await Staffer();
        var players = await Players(4);
        var match = await Match([players[0], players[1]], [players[2], players[3]]);

        var ended = await Say(c => Handler().EndMatch(c, $"id:{match.Id}", MatchedSide.Home));
        var again = await Say(c => Handler().EndMatch(c, $"#{match.Id}", MatchedSide.Away));

        var saved = await Db.MatchedMatches.AsNoTracking().SingleAsync();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(ended, Does.StartWith($"Match #{match.Id} ended: Home won, decided by staff."));
            Assert.That(again, Is.EqualTo(LateLeagueStaffCommandsHandler.MatchOver));
            Assert.That((saved.Status, saved.WinnerSide), Is.EqualTo((MatchedMatchStatus.StaffDecided, (MatchedSide?)MatchedSide.Home)));
        }
    }

    [Test]
    public async Task CancelMatch_SaysHowManyWentBackInTheQueue_ThenSaysItIsOver()
    {
        await Staffer();
        var players = await Players(6);
        var requeued = await Match([players[0], players[1]], [players[2], players[3]]);
        var plain = await Match([players[4]], [players[5]]);
        await Ban(players[5], StrikeBan.UntilLifted);
        var onePlayer = await Match([players[5]], [players[4]]);

        var requeuedReply = await Say(c => Handler().CancelMatch(c, $"id:{requeued.Id}", requeue: true));
        var plainReply = await Say(c => Handler().CancelMatch(c, $"id:{plain.Id}", requeue: false));
        var againReply = await Say(c => Handler().CancelMatch(c, $"id:{plain.Id}", requeue: false));
        var oneReply = await Say(c => Handler().CancelMatch(c, $"id:{onePlayer.Id}", requeue: true));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(requeuedReply, Is.EqualTo($"Match #{requeued.Id} canceled; 4 players back at the front of the queue."));
            Assert.That(plainReply, Is.EqualTo($"Match #{plain.Id} canceled."));
            Assert.That(againReply, Is.EqualTo(LateLeagueStaffCommandsHandler.MatchOver));
            Assert.That(oneReply, Is.EqualTo($"Match #{onePlayer.Id} canceled; 1 player back at the front of the queue."), "The banned one stays out");
        }
    }

    [Test]
    public async Task SwapPlayers_SwapsThem_ElseSaysWhyNot()
    {
        await Staffer();
        var players = await Players(8);
        await AddUser(900, "Outsider");
        var match = await Match([players[0], players[1]], [players[2], players[3]]);
        var kicked = await MatchWithAKickedPlayer([players[4], players[5], players[6], players[7]]);
        var over = await Match([players[0]], [players[2]]);
        await Handler().CancelMatch(new CommandContextRecorder(StaffDiscordID).Context, $"id:{over.Id}", requeue: false);

        var unknownFirst = await Say(c => Handler().SwapPlayers(c, $"id:{match.Id}", "Nobody At All", "P3"));
        var unknownSecond = await Say(c => Handler().SwapPlayers(c, $"id:{match.Id}", "P1", "Nobody At All"));
        var swapped = await Say(c => Handler().SwapPlayers(c, $"id:{match.Id}", "P1", "P3"));
        var sameSide = await Say(c => Handler().SwapPlayers(c, $"id:{match.Id}", "P2", "P3"));
        var samePlayer = await Say(c => Handler().SwapPlayers(c, $"id:{match.Id}", "P2", "P2"));
        var notAPlayer = await Say(c => Handler().SwapPlayers(c, $"id:{match.Id}", "P2", "Outsider"));
        var kickedFirst = await Say(c => Handler().SwapPlayers(c, $"id:{kicked.Id}", "P8", "P5"));
        var kickedSecond = await Say(c => Handler().SwapPlayers(c, $"id:{kicked.Id}", "P5", "P8"));
        var matchOver = await Say(c => Handler().SwapPlayers(c, $"id:{over.Id}", "P1", "P3"));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(unknownFirst, Is.EqualTo(LateLeagueStaffCommandsHandler.NoSuchPlayer));
            Assert.That(unknownSecond, Is.EqualTo(LateLeagueStaffCommandsHandler.NoSuchPlayer));
            Assert.That(swapped, Is.EqualTo($"Swapped them in match #{match.Id}."));
            Assert.That(sameSide, Is.EqualTo("They are on the same side: nothing to swap."));
            Assert.That(samePlayer, Is.EqualTo("Give two different players."));
            Assert.That(notAPlayer, Is.EqualTo("Both must be players of that match."));
            Assert.That(kickedFirst, Is.EqualTo("A player who was kicked out of the match can't be swapped."));
            Assert.That(kickedSecond, Is.EqualTo("A player who was kicked out of the match can't be swapped."));
            Assert.That(matchOver, Is.EqualTo(LateLeagueStaffCommandsHandler.MatchOver));
        }
    }

    [Test]
    public async Task QueueAdd_AddsByTheRulesOfJoining_ElseSaysWhy()
    {
        await Staffer();
        var players = await Players(5);
        await Match([players[1]], [players[2]]);
        await Ban(players[3], StrikeBan.UntilLifted);

        var unknown = await Say(c => Handler().QueueAdd(c, "Nobody At All"));
        var added = await Say(c => Handler().QueueAdd(c, "P1"));
        var again = await Say(c => Handler().QueueAdd(c, "P1"));
        var inMatch = await Say(c => Handler().QueueAdd(c, "P2"));
        var banned = await Say(c => Handler().QueueAdd(c, "P4"));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(unknown, Is.EqualTo(LateLeagueStaffCommandsHandler.NoSuchPlayer));
            Assert.That(added, Is.EqualTo("Added to the queue."));
            Assert.That(again, Is.EqualTo("They are in the queue already."));
            Assert.That(inMatch, Is.EqualTo("They are in a match."));
            Assert.That(banned, Is.EqualTo("They are banned from the queue."));
            Assert.That(await Db.QueuedPlayer.AsNoTracking().Select(q => q.UserID).ToListAsync(), Is.EqualTo(new[] { players[0].Id }));
        }
    }

    [Test]
    public async Task QueueAdd_WhenTheQueueSaysNoGamertag_OrNoUser_SaysSo()
    {
        await Staffer();
        var players = await Players(2);
        var queue = Substitute.For<IQueueRepository>();
        queue.PlayerState(players[0].Id, Arg.Any<CancellationToken>()).Returns(new QueuePlayerState(players[0].Id, HasGamertag: false, InQueue: false, InMatch: false, QueueCount: 0));

        var noGamertag = await Say(c => Handler(queue).QueueAdd(c, "P1"));
        var noState = await Say(c => Handler(queue).QueueAdd(c, "P2"));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(noGamertag, Is.EqualTo("They have no gamertag linked."));
            Assert.That(noState, Is.EqualTo(LateLeagueStaffCommandsHandler.NoSuchPlayer));
        }
    }

    [Test]
    public async Task QueueRemove_TakesThePlayerOff_ElseSaysTheyWereNotThere()
    {
        await Staffer();
        await Players(1);
        await Handler().QueueAdd(new CommandContextRecorder(StaffDiscordID).Context, "P1");

        var unknown = await Say(c => Handler().QueueRemove(c, "Nobody At All"));
        var removed = await Say(c => Handler().QueueRemove(c, "P1"));
        var again = await Say(c => Handler().QueueRemove(c, "P1"));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(unknown, Is.EqualTo(LateLeagueStaffCommandsHandler.NoSuchPlayer));
            Assert.That(removed, Is.EqualTo("Taken off the queue."));
            Assert.That(again, Is.EqualTo("They are not in the queue."));
            Assert.That(await Db.QueuedPlayer.CountAsync(), Is.Zero);
        }
    }

    [Test]
    public async Task QueueClear_SaysHowManyWereTakenOff_OrThatItWasEmpty()
    {
        await Staffer();
        await Players(3);
        var empty = await Say(c => Handler().QueueClear(c));
        await Handler().QueueAdd(new CommandContextRecorder(StaffDiscordID).Context, "P1");
        var one = await Say(c => Handler().QueueClear(c));
        await Handler().QueueAdd(new CommandContextRecorder(StaffDiscordID).Context, "P1");
        await Handler().QueueAdd(new CommandContextRecorder(StaffDiscordID).Context, "P2");
        var two = await Say(c => Handler().QueueClear(c));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(empty, Is.EqualTo(LateLeagueStaffCommandsHandler.QueueWasEmpty));
            Assert.That(one, Is.EqualTo("The queue is cleared: 1 player taken off it."));
            Assert.That(two, Is.EqualTo("The queue is cleared: 2 players taken off it."));
        }
    }

    [Test]
    public async Task GiveStrike_RefusesABadReason_OrBanOptions_AndGivesNothing()
    {
        await Staffer();
        await Players(1);

        var blank = await Say(c => Handler().GiveStrike(c, "P1", "  ", 0, 0, untilLifted: false));
        var tooLong = await Say(c => Handler().GiveStrike(c, "P1", new string('x', PlayerStrike.ReasonMaxLength + 1), 0, 0, untilLifted: false));
        var two = await Say(c => Handler().GiveStrike(c, "P1", "No show", 6, 2, untilLifted: false));
        var negative = await Say(c => Handler().GiveStrike(c, "P1", "No show", -1, 0, untilLifted: false));
        var tooMuch = await Say(c => Handler().GiveStrike(c, "P1", "No show", 0, 366, untilLifted: false));
        var tooManyHours = await Say(c => Handler().GiveStrike(c, "P1", "No show", int.MaxValue, 0, untilLifted: false));
        var tooManyDays = await Say(c => Handler().GiveStrike(c, "P1", "No show", 0, int.MaxValue, untilLifted: false));
        var unknown = await Say(c => Handler().GiveStrike(c, "Nobody At All", "No show", 0, 0, untilLifted: false));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(blank, Is.EqualTo($"Give a reason of 1 to {PlayerStrike.ReasonMaxLength} characters."));
            Assert.That(tooLong, Is.EqualTo(blank));
            Assert.That(two, Is.EqualTo(LateLeagueStaffCommandsHandler.OneBanOnly));
            Assert.That(negative, Is.EqualTo(LateLeagueStaffCommandsHandler.OneBanOnly));
            Assert.That(tooMuch, Is.EqualTo($"A ban lasts at most {(int)PlayerStrike.MaxBan.TotalDays} days: give more for until lifted."));
            Assert.That(tooManyHours, Is.EqualTo(tooMuch), "A huge count is refused, not thrown on");
            Assert.That(tooManyDays, Is.EqualTo(tooMuch));
            Assert.That(unknown, Is.EqualTo(LateLeagueStaffCommandsHandler.NoSuchPlayer));
            Assert.That(await Db.PlayerStrikes.CountAsync(), Is.Zero);
        }
    }

    [Test]
    public async Task GiveStrike_ARecordedWarning_ABanForATime_AndABanUntilLifted_SaySoAndKeepTheStrike()
    {
        await Staffer();
        var players = await Players(1);
        await Handler().QueueAdd(new CommandContextRecorder(StaffDiscordID).Context, "P1");

        var warning = await Say(c => Handler().GiveStrike(c, "P1", "Late", 0, 0, untilLifted: false));
        var timed = await Say(c => Handler().GiveStrike(c, "P1", "No show", 6, 0, untilLifted: false));
        var lifted = await Say(c => Handler().GiveStrike(c, "P1", "Trolling", 0, 0, untilLifted: true));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(warning, Is.EqualTo("Strike given (no ban)."));
            Assert.That(timed, Is.EqualTo($"Strike given, banned from the queue until <t:{Unix(Now.AddHours(6))}:R>. They were taken off the queue."));
            Assert.That(lifted, Is.EqualTo("Strike given, banned from the queue until lifted."));
            Assert.That(await Db.PlayerStrikes.CountAsync(s => s.UserID == players[0].Id), Is.EqualTo(3));
        }
    }

    [Test]
    public async Task LiftBan_SaysHowManyWereLifted_OrThatNoneWereInForce()
    {
        await Staffer();
        var players = await Players(3);
        await Ban(players[1], StrikeBan.UntilLifted);
        await Ban(players[2], StrikeBan.UntilLifted);
        await Ban(players[2], StrikeBan.For(TimeSpan.FromDays(3)), minutesAgo: 5);

        var unknown = await Say(c => Handler().LiftBan(c, "Nobody At All"));
        var none = await Say(c => Handler().LiftBan(c, "P1"));
        var one = await Say(c => Handler().LiftBan(c, "P2"));
        var two = await Say(c => Handler().LiftBan(c, "P3"));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(unknown, Is.EqualTo(LateLeagueStaffCommandsHandler.NoSuchPlayer));
            Assert.That(none, Is.EqualTo(LateLeagueStaffCommandsHandler.NoBansInForce));
            Assert.That(one, Is.EqualTo("Ban lifted."));
            Assert.That(two, Is.EqualTo("2 bans lifted."));
        }
    }

    [Test]
    public async Task ListStrikes_ShowsTheirStrikes_NewestFirst_AtMostTheLatestEight()
    {
        await Staffer();
        var players = await Players(3);
        await Ban(players[1], StrikeBan.None);
        for (var i = 0; i < 9; i++)
            await Ban(players[2], StrikeBan.None, minutesAgo: 60 - i);

        var unknown = await Say(c => Handler().ListStrikes(c, "Nobody At All"));
        var none = await Say(c => Handler().ListStrikes(c, "P1"));
        var one = await Say(c => Handler().ListStrikes(c, "P2"));
        var many = await Say(c => Handler().ListStrikes(c, "P3"));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(unknown, Is.EqualTo(LateLeagueStaffCommandsHandler.NoSuchPlayer));
            Assert.That(none, Is.EqualTo(LateLeagueStaffCommandsHandler.NoStrikes));
            Assert.That(one, Does.StartWith("1 strike:\n- ").And.Contain("No show (no ban)"));
            Assert.That(many, Does.StartWith("9 strikes (the latest 8):\n- "));
            Assert.That(many!.Split("\n- "), Has.Length.EqualTo(9), "The header and eight lines");
        }
    }

    [Test]
    public async Task ListStrikes_FewerThanTheLimit_DoNotSayTheyAreCut()
    {
        await Staffer();
        var players = await Players(1);
        await Ban(players[0], StrikeBan.None, minutesAgo: 2);
        await Ban(players[0], StrikeBan.UntilLifted, minutesAgo: 1);

        var list = await Say(c => Handler().ListStrikes(c, "P1"));

        Assert.That(list, Does.StartWith("2 strikes:\n- ").And.Contain("banned until lifted"));
    }

    [Test]
    public async Task AdjustRating_MovesTheRating_ElseSaysWhatIsWrong()
    {
        await Staffer();
        await Players(1);

        var zero = await Say(c => Handler().AdjustRating(c, "P1", 0, "Fixed"));
        var tooMuch = await Say(c => Handler().AdjustRating(c, "P1", User.MaxMmrAdjustment + 1, "Fixed"));
        var tooLow = await Say(c => Handler().AdjustRating(c, "P1", -User.MaxMmrAdjustment - 1, "Fixed"));
        var blank = await Say(c => Handler().AdjustRating(c, "P1", 50, " "));
        var longReason = await Say(c => Handler().AdjustRating(c, "P1", 50, new string('x', MmrAdjustment.ReasonMaxLength + 1)));
        var unknown = await Say(c => Handler().AdjustRating(c, "Nobody At All", 50, "Fixed"));
        var up = await Say(c => Handler().AdjustRating(c, "P1", 50, "Fixed a missed result"));
        var down = await Say(c => Handler().AdjustRating(c, "P1", -30, "Too high"));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(zero, Is.EqualTo($"Give a change of 1 to {User.MaxMmrAdjustment} MMR, up or down."));
            Assert.That(tooMuch, Is.EqualTo(zero));
            Assert.That(tooLow, Is.EqualTo(zero));
            Assert.That(blank, Is.EqualTo($"Give a reason of 1 to {MmrAdjustment.ReasonMaxLength} characters."));
            Assert.That(longReason, Is.EqualTo(blank));
            Assert.That(unknown, Is.EqualTo(LateLeagueStaffCommandsHandler.NoSuchPlayer));
            Assert.That(up, Is.EqualTo($"MMR {User.StartingMMR} -> {User.StartingMMR + 50} (+50). Wins, losses and streaks are unchanged."));
            Assert.That(down, Is.EqualTo($"MMR {User.StartingMMR + 50} -> {User.StartingMMR + 20} (-30). Wins, losses and streaks are unchanged."));
            Assert.That(await Db.MmrAdjustments.CountAsync(), Is.EqualTo(2));
        }
    }

    [Test]
    public async Task TheMatchChoices_AreAtMost25_AndALongNameIsCutTo100()
    {
        var longName = new string('n', 30);
        var users = new List<User>();
        for (var i = 1; i <= 4; i++)
            users.Add(await AddUser((ulong)(100 + i), $"{longName}{i}"));
        for (var i = 0; i < 26; i++)
            Db.MatchedMatches.Add(MatchedMatch.Start([users[0].Id, users[1].Id], [users[2].Id, users[3].Id], _time.GetUtcNow().UtcDateTime));
        await Db.SaveChangesAsync();
        var autocomplete = new StaffLateLeagueMatchAutocomplete(new LateLeagueStaffService(Db, Locks(), new QueueRepository(Db, _time), Options.Create(new DiscordOptions()), _time));

        var all = await autocomplete.Choices("");
        var option = new NetCord.ApplicationCommandInteractionDataOption(System.Text.Json.JsonSerializer.Deserialize<NetCord.JsonModels.JsonApplicationCommandInteractionDataOption>(
            System.Text.Json.JsonSerializer.Serialize(new { name = "match", type = 3, value = longName, focused = true }))!);
        var viaTheProvider = await autocomplete.GetChoicesAsync(option, null!);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(all, Has.Count.EqualTo(25));
            Assert.That(all[0].Name, Has.Length.EqualTo(100).And.EndWith("..."));
            Assert.That(viaTheProvider!.Count(), Is.EqualTo(25));
        }
    }
}
