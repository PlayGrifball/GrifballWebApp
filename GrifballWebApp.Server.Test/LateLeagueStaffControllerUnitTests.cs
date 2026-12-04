using GrifballWebApp.Application.Queries;
using Microsoft.EntityFrameworkCore;
using GrifballWebApp.Application.Discord;
using GrifballWebApp.Application.Matchmaking;
using GrifballWebApp.Domain.LateLeague;
using GrifballWebApp.Domain.Players;
using GrifballWebApp.Infrastructure;
using GrifballWebApp.Server.LateLeague;
using GrifballWebApp.Server.Matchmaking;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace GrifballWebApp.Server.Test;

/// <summary><see cref="LateLeagueStaffController"/> on a real (SQLite) GrifballContext: who may call it, what it answers, what it refuses.</summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class LateLeagueStaffControllerUnitTests : SqliteGrifballContextFixture
{
    private static readonly string[] FirstGamertag = ["gt1"];
    private int _seq;

    private LateLeagueStaffController Controller(string? staffID = null)
    {
        var controller = new LateLeagueStaffController(
            new LateLeagueStaffService(Db, new ContextDatabaseLocks(Db), new QueueRepository(Db), Options.Create(new DiscordOptions())),
            new PlayerStrikeService(Db, new ContextDatabaseLocks(Db)), new MmrAdjustmentService(Db, new ContextDatabaseLocks(Db)));
        return staffID is null ? controller.WithAnonymousUser() : controller.WithUser(staffID, "staff", "Commissioner");
    }

    private async Task<User> SeedUser()
    {
        var n = ++_seq;
        var user = User.Seed(userName: $"user{n}", xboxUser: XboxUser.FromXbox(500 + n, $"gt{n}"));
        Db.Users.Add(user);
        await Db.SaveChangesAsync();
        return user;
    }

    private async Task<(MatchedMatch Match, User[] Players)> SeedMatch()
    {
        var players = new[] { await SeedUser(), await SeedUser(), await SeedUser(), await SeedUser() };
        var match = MatchedMatch.Start([players[0].Id, players[1].Id], [players[2].Id, players[3].Id]);
        Db.MatchedMatches.Add(match);
        await Db.SaveChangesAsync();
        return (match, players);
    }

    [Test]
    public void EveryAction_IsForStaff_ReadsMayUseAToken_ChangesMayNot()
    {
        var type = typeof(LateLeagueStaffController);
        var reads = new[] { nameof(LateLeagueStaffController.GetMatches), nameof(LateLeagueStaffController.GetQueue), nameof(LateLeagueStaffController.GetStrikes), nameof(LateLeagueStaffController.GetAdjustments) };
        var changes = new[]
        {
            nameof(LateLeagueStaffController.EndMatch), nameof(LateLeagueStaffController.CancelMatch), nameof(LateLeagueStaffController.SwapPlayers),
            nameof(LateLeagueStaffController.AddToQueue), nameof(LateLeagueStaffController.RemoveFromQueue), nameof(LateLeagueStaffController.ClearQueue),
            nameof(LateLeagueStaffController.GiveStrike), nameof(LateLeagueStaffController.LiftBan), nameof(LateLeagueStaffController.AdjustMmr),
        };

        using (Assert.EnterMultipleScope())
        {
            Assert.That(ControllerTestHelpers.ClassAuthorize(type)!.Roles, Is.EqualTo("Commissioner,Sysadmin"));
            Assert.That(reads.Where(r => !ControllerTestHelpers.ActionAllowsAccessToken(type, r)), Is.Empty);
            Assert.That(changes.Where(c => ControllerTestHelpers.ActionAllowsAccessToken(type, c)), Is.Empty);
        }
    }

    [Test]
    public async Task EndMatch_DecidesIt_ThenSaysItIsOver_OrNotFound()
    {
        var (match, _) = await SeedMatch();
        var controller = Controller("1");

        var ended = await controller.EndMatch(match.Id, new EndMatchRequest { Winner = MatchedSide.Home }, CancellationToken.None);
        var again = await controller.EndMatch(match.Id, new EndMatchRequest { Winner = MatchedSide.Home }, CancellationToken.None);
        var missing = await controller.EndMatch(99_999, new EndMatchRequest { Winner = MatchedSide.Home }, CancellationToken.None);
        var status = (await Db.MatchedMatches.SingleAsync(m => m.Id == match.Id)).Status;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(ended.Value!.Requeued, Is.Zero);
            Assert.That(status, Is.EqualTo(MatchedMatchStatus.StaffDecided));
            again.AssertProblem(StatusCodes.Status409Conflict, "That match is over already");
            missing.AssertProblem(StatusCodes.Status404NotFound, "There is no such Late League match");
        }
    }

    [Test]
    public async Task CancelMatch_CallsItOff_WithItsPlayersBackInTheQueueWhenAsked()
    {
        var (match, players) = await SeedMatch();
        var (other, _) = await SeedMatch();
        var controller = Controller("1");

        var requeued = await controller.CancelMatch(match.Id, new CancelMatchRequest { Requeue = true }, CancellationToken.None);
        var plain = await controller.CancelMatch(other.Id, new CancelMatchRequest { Requeue = false }, CancellationToken.None);
        var again = await controller.CancelMatch(match.Id, new CancelMatchRequest { Requeue = true }, CancellationToken.None);
        var missing = await controller.CancelMatch(99_999, new CancelMatchRequest { Requeue = true }, CancellationToken.None);
        var queued = await Db.QueuedPlayer.Select(q => q.UserID).ToListAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That((requeued.Value!.Requeued, plain.Value!.Requeued), Is.EqualTo((4, 0)));
            Assert.That(queued, Is.EquivalentTo(players.Select(p => p.Id)));
            again.AssertProblem(StatusCodes.Status409Conflict);
            missing.AssertProblem(StatusCodes.Status404NotFound);
        }
    }

    [Test]
    public async Task SwapPlayers_SwapsThem_ElseSaysWhyNot()
    {
        var (match, players) = await SeedMatch();
        var controller = Controller("1");

        var swapped = await controller.SwapPlayers(match.Id, new SwapPlayersRequest { UserID = players[0].Id, OtherUserID = players[2].Id }, CancellationToken.None);
        // players[0] is away now, with players[3]
        var sameSide = await controller.SwapPlayers(match.Id, new SwapPlayersRequest { UserID = players[0].Id, OtherUserID = players[3].Id }, CancellationToken.None);
        var twice = await controller.SwapPlayers(match.Id, new SwapPlayersRequest { UserID = players[0].Id, OtherUserID = players[0].Id }, CancellationToken.None);
        var stranger = await controller.SwapPlayers(match.Id, new SwapPlayersRequest { UserID = players[0].Id, OtherUserID = 99_999 }, CancellationToken.None);
        var missing = await controller.SwapPlayers(99_999, new SwapPlayersRequest { UserID = 1, OtherUserID = 2 }, CancellationToken.None);
        await controller.CancelMatch(match.Id, new CancelMatchRequest { Requeue = false }, CancellationToken.None);
        var over = await controller.SwapPlayers(match.Id, new SwapPlayersRequest { UserID = players[0].Id, OtherUserID = players[2].Id }, CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(swapped, Is.InstanceOf<NoContentResult>());
            sameSide.AssertProblem(StatusCodes.Status409Conflict, "They are on the same side");
            twice.AssertProblem(StatusCodes.Status409Conflict, "Pick two different players");
            stranger.AssertProblem(StatusCodes.Status409Conflict, "Both must be players of that match");
            missing.AssertProblem(StatusCodes.Status404NotFound, "There is no such Late League match");
            over.AssertProblem(StatusCodes.Status409Conflict, "That match is over already");
        }
    }

    [Test]
    public async Task Queue_AddRemoveAndClear_AndTheListsStaffSee()
    {
        var player = await SeedUser();
        var noGamertag = User.Seed(userName: "nogamertag");
        Db.Users.Add(noGamertag);
        await Db.SaveChangesAsync();
        var controller = Controller("1");

        var added = await controller.AddToQueue(player.Id, CancellationToken.None);
        var addedAgain = await controller.AddToQueue(player.Id, CancellationToken.None);
        var noTag = await controller.AddToQueue(noGamertag.Id, CancellationToken.None);
        var missing = await controller.AddToQueue(99_999, CancellationToken.None);
        var listed = await controller.GetQueue(CancellationToken.None);
        var removed = await controller.RemoveFromQueue(player.Id, CancellationToken.None);
        var removedAgain = await controller.RemoveFromQueue(player.Id, CancellationToken.None);
        await controller.AddToQueue(player.Id, CancellationToken.None);
        var cleared = await controller.ClearQueue(CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(added, Is.InstanceOf<NoContentResult>());
            addedAgain.AssertProblem(StatusCodes.Status409Conflict, "They are in the queue already");
            noTag.AssertProblem(StatusCodes.Status409Conflict, "They have no gamertag linked");
            missing.AssertProblem(StatusCodes.Status404NotFound, "There is no such user");
            Assert.That(listed.Select(q => q.Name), Is.EqualTo(FirstGamertag));
            Assert.That(removed, Is.InstanceOf<NoContentResult>());
            removedAgain.AssertProblem(StatusCodes.Status404NotFound, "They are not in the queue");
            Assert.That(cleared.Removed, Is.EqualTo(1));
        }
    }

    [Test]
    public async Task SwapPlayers_AKickedPlayer_IsRefused_AndAddToQueue_APlayerInAMatch_IsRefused()
    {
        var (match, players) = await SeedMatch();
        var loaded = await Db.MatchedMatches.WithPlayersAndVotes().SingleAsync(m => m.Id == match.Id);
        loaded.VoteToKick(players[0].Id, players[3].Id);
        loaded.VoteToKick(players[1].Id, players[3].Id);
        loaded.VoteToKick(players[2].Id, players[3].Id);
        await Db.SaveChangesAsync();
        var controller = Controller("1");

        var kickedSecond = await controller.SwapPlayers(match.Id, new SwapPlayersRequest { UserID = players[0].Id, OtherUserID = players[3].Id }, CancellationToken.None);
        var kickedFirst = await controller.SwapPlayers(match.Id, new SwapPlayersRequest { UserID = players[3].Id, OtherUserID = players[0].Id }, CancellationToken.None);
        var inMatch = await controller.AddToQueue(players[1].Id, CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            kickedSecond.AssertProblem(StatusCodes.Status409Conflict, "A player who was kicked out of the match can't be swapped");
            kickedFirst.AssertProblem(StatusCodes.Status409Conflict, "A player who was kicked out of the match can't be swapped");
            inMatch.AssertProblem(StatusCodes.Status409Conflict, "They are in a match");
        }
    }

    [Test]
    public async Task AddToQueue_ABannedPlayer_IsRefused_AndTheMatchesListShowsTheActiveOnes()
    {
        var (match, players) = await SeedMatch();
        var controller = Controller("1");
        await controller.GiveStrike(players[0].Id, new GiveStrikeRequest { Reason = "Trolling", Ban = StrikeBanKind.UntilLifted }, CancellationToken.None);
        var outsider = await SeedUser();
        await controller.GiveStrike(outsider.Id, new GiveStrikeRequest { Reason = "Trolling", Ban = StrikeBanKind.UntilLifted }, CancellationToken.None);

        var banned = await controller.AddToQueue(outsider.Id, CancellationToken.None);
        var matches = await controller.GetMatches(CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            banned.AssertProblem(StatusCodes.Status409Conflict, "They are banned from the queue");
            Assert.That(matches.Select(m => m.MatchID), Is.EqualTo(new[] { match.Id }));
        }
    }

    [Test]
    public async Task Strikes_GiveListAndLift()
    {
        var player = await SeedUser();
        var staff = await SeedUser();
        var controller = Controller(staff.Id.ToString());

        var timed = await controller.GiveStrike(player.Id, new GiveStrikeRequest { Reason = "No show", Ban = StrikeBanKind.ForATime, BanHours = 12 }, CancellationToken.None);
        var warning = await controller.GiveStrike(player.Id, new GiveStrikeRequest { Reason = "Warning", Ban = StrikeBanKind.None }, CancellationToken.None);
        var noHours = await controller.GiveStrike(player.Id, new GiveStrikeRequest { Reason = "No show", Ban = StrikeBanKind.ForATime }, CancellationToken.None);
        var tooLong = await controller.GiveStrike(player.Id, new GiveStrikeRequest { Reason = "No show", Ban = StrikeBanKind.ForATime, BanHours = 24 * 366 }, CancellationToken.None);
        var huge = await controller.GiveStrike(player.Id, new GiveStrikeRequest { Reason = "No show", Ban = StrikeBanKind.ForATime, BanHours = int.MaxValue }, CancellationToken.None);
        var missing = await controller.GiveStrike(99_999, new GiveStrikeRequest { Reason = "No show", Ban = StrikeBanKind.None }, CancellationToken.None);
        var anonymous = await Controller().GiveStrike(player.Id, new GiveStrikeRequest { Reason = "No show", Ban = StrikeBanKind.None }, CancellationToken.None);

        var lifted = await controller.LiftBan(timed.Value!.StrikeID, CancellationToken.None);
        var liftedAgain = await controller.LiftBan(timed.Value.StrikeID, CancellationToken.None);
        var liftedWarning = await controller.LiftBan(warning.Value!.StrikeID, CancellationToken.None);
        var liftedMissing = await controller.LiftBan(99_999, CancellationToken.None);
        var anonymousLift = await Controller().LiftBan(timed.Value.StrikeID, CancellationToken.None);
        var history = await controller.GetStrikes(player.Id, CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That((timed.Value.Reason, timed.Value.BanKind, timed.Value.GivenByUserID), Is.EqualTo(("No show", StrikeBanKind.ForATime, staff.Id)));
            noHours.AssertProblem(StatusCodes.Status400BadRequest);
            tooLong.AssertProblem(StatusCodes.Status400BadRequest);
            huge.AssertProblem(StatusCodes.Status400BadRequest);
            missing.AssertProblem(StatusCodes.Status404NotFound, "There is no such user");
            anonymous.AssertProblem(StatusCodes.Status401Unauthorized);
            Assert.That(lifted, Is.InstanceOf<NoContentResult>());
            liftedAgain.AssertProblem(StatusCodes.Status409Conflict, "That strike has no ban in force");
            liftedWarning.AssertProblem(StatusCodes.Status409Conflict);
            liftedMissing.AssertProblem(StatusCodes.Status404NotFound, "There is no such strike");
            anonymousLift.AssertProblem(StatusCodes.Status401Unauthorized);
            Assert.That(history.Select(s => (s.Reason, s.BanInForce)), Is.EqualTo(new[] { ("Warning", false), ("No show", false) }));
        }
    }

    [Test]
    public async Task AdjustMmr_MovesTheRating_AndKeepsTheHistory()
    {
        var player = await SeedUser();
        var staff = await SeedUser();
        var controller = Controller(staff.Id.ToString());

        var adjusted = await controller.AdjustMmr(player.Id, new AdjustMmrRequest { Change = -40, Reason = "Smurf" }, CancellationToken.None);
        var nothing = await controller.AdjustMmr(player.Id, new AdjustMmrRequest { Change = 0, Reason = "Nothing" }, CancellationToken.None);
        var missing = await controller.AdjustMmr(99_999, new AdjustMmrRequest { Change = 10, Reason = "Nobody" }, CancellationToken.None);
        var anonymous = await Controller().AdjustMmr(player.Id, new AdjustMmrRequest { Change = 10, Reason = "Nobody" }, CancellationToken.None);
        var history = await controller.GetAdjustments(player.Id, CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That((adjusted.Value!.MmrBefore, adjusted.Value.MmrAfter, adjusted.Value.ByName), Is.EqualTo((User.StartingMMR, User.StartingMMR - 40, "gt2")));
            nothing.AssertProblem(StatusCodes.Status400BadRequest);
            missing.AssertProblem(StatusCodes.Status404NotFound, "There is no such user");
            anonymous.AssertProblem(StatusCodes.Status401Unauthorized);
            Assert.That(history.Select(h => (h.Change, h.Reason)), Is.EqualTo(new[] { (-40, "Smurf") }));
        }
    }

    [Test]
    public async Task QueueStatus_SaysABannedPlayerIsBanned_AndJoinRefusesThemWithWhy()
    {
        var player = await SeedUser();
        var staff = await SeedUser();
        await Controller(staff.Id.ToString()).GiveStrike(player.Id, new GiveStrikeRequest { Reason = "Left a match", Ban = StrikeBanKind.ForATime, BanHours = 6 }, CancellationToken.None);
        var repository = new QueueRepository(Db);
        var queue = new QueueController(new QueueMembership(repository, Db), repository, new ConfigurationBuilder().Build()).WithUser(player.Id.ToString());

        var status = await queue.Status(CancellationToken.None);
        var join = await queue.Join(CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That((status.Banned, status.BanReason, status.BanEndsAt is not null), Is.EqualTo((true, "Left a match", true)));
            var problem = join.AssertProblem(StatusCodes.Status409Conflict);
            Assert.That(problem.Detail, Does.StartWith("You are banned from the Late League queue until ").And.EndWith(" UTC. Reason: Left a match"));
        }
    }

    [Test]
    public async Task QueueStatus_AnUnbannedPlayerIsNotBanned()
    {
        var queue = Substitute.For<IQueueRepository>();
        queue.PlayerState(5, Arg.Any<CancellationToken>()).Returns(new QueuePlayerState(5, true, InQueue: false, InMatch: false, QueueCount: 1));
        var controller = new QueueController(null!, queue, new ConfigurationBuilder().Build()).WithUser("5");

        var status = await controller.Status(CancellationToken.None);

        Assert.That((status.Banned, status.BanReason, status.BanEndsAt), Is.EqualTo((false, (string?)null, (DateTime?)null)));
    }
}
