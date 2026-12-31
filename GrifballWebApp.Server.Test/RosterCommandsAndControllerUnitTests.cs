using System.Reflection;
using GrifballWebApp.Application.Historical.Vods;
using GrifballWebApp.Application.Seasons;
using GrifballWebApp.Application.TeamPage;
using GrifballWebApp.Application.Teams;
using GrifballWebApp.Application.Tools;
using GrifballWebApp.Domain.League;
using GrifballWebApp.Domain.Players;
using GrifballWebApp.Infrastructure;
using GrifballWebApp.Server.Commands;
using GrifballWebApp.Server.Teams;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using NetCord.Services.ApplicationCommands;

namespace GrifballWebApp.Server.Test;

/// <summary>
/// Staff's changes of a roster (#883), /admin roster and the team page's endpoints, and /team roster showing who left: on a
/// temp-file SQLite GrifballContext with the real services.
/// </summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class RosterCommandsAndControllerUnitTests : SqliteGrifballContextFixture
{
    private const ulong StaffDiscordID = 42;
    private static readonly DateTime Now = new(2026, 11, 1, 12, 0, 0, DateTimeKind.Utc);

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(Now));

    private RosterService Rosters() => new(Db, new ContextDatabaseLocks(Db), _time);

    private CommandLookups Lookups() => new(Db, null!, new GrifballWebApp.Application.XboxAccounts.XboxAccountService(Db), new SeasonVisibility(Db));

    private RosterCommandsHandler Handler() => new(new DiscordCaller(Db), Lookups(), Rosters());

    private async Task<(Team Team, User One, User Two)> ATeam()
    {
        await AddUser(StaffDiscordID, "Staffer", DiscordCaller.Roles.Commissioner);
        var season = Season.Seed(seasonName: "Winter").WithDates(signupsOpen: Now.AddDays(-60), signupsClose: Now.AddDays(-50),
            draftStart: Now.AddDays(-40), seasonStart: Now.AddDays(-30), seasonEnd: Now.AddDays(30), publicAt: Now.AddDays(-70));
        Db.Seasons.Add(season);
        await Db.SaveChangesAsync();
        return (await AddTeam(season, "Grifs"), await AddUser(5, "Grifter1"), await AddUser(6, "Grifter2"));
    }

    private static async Task<string?> Say(Func<CommandContextRecorder, Task> command, ulong caller = StaffDiscordID)
    {
        var discord = new CommandContextRecorder(discordUserId: caller);
        await command(discord);
        return discord.Content();
    }

    [Test]
    public async Task TheCommands_AddRemoveAndChangeTheCaptain()
    {
        var (team, one, two) = await ATeam();
        var handler = Handler();
        // One of them signed up for the season, the other did not
        Db.SeasonSignups.Add(SeasonSignup.Seed(team.SeasonID, one.Id));
        await Db.SaveChangesAsync();

        var replies = new[]
        {
            await Say(d => handler.Add(d.Context, "Grifs", "Grifter1")),
            await Say(d => handler.Add(d.Context, "Grifs", "Grifter2")),
            await Say(d => handler.Captain(d.Context, "Grifs", "Grifter1")),
            await Say(d => handler.Remove(d.Context, "Grifs", "Grifter2", RosterRemoveReason.QuitSeasonEarly)),
        };
        foreach (var reason in new[] { RosterRemoveReason.Banned, RosterRemoveReason.RemovedByStaff })
        {
            _time.Advance(TimeSpan.FromHours(1));
            await handler.Add(new CommandContextRecorder(discordUserId: StaffDiscordID).Context, "Grifs", "Grifter2");
            await handler.Remove(new CommandContextRecorder(discordUserId: StaffDiscordID).Context, "Grifs", "Grifter2", reason);
        }

        var saved = await Db.Teams.Include(t => t.TeamPlayers).Include(t => t.FormerPlayers).SingleAsync(t => t.TeamID == team.TeamID);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(replies, Is.EqualTo(new List<string?> { $"{RosterCommandsHandler.Added} {RosterService.ClosedTheBoard}", $"{RosterCommandsHandler.Added} {RosterService.NotSignedUp}", RosterCommandsHandler.CaptainChanged, RosterCommandsHandler.Removed }));
            Assert.That(saved.IsCaptainedBy(one.Id), Is.True);
            Assert.That(saved.FormerPlayers.OrderBy(p => p.LeftAt).Select(p => (p.UserID, p.LeftBecause)), Is.EqualTo(new[]
            {
                (two.Id, RosterLeave.QuitSeasonEarly), (two.Id, RosterLeave.Banned), (two.Id, RosterLeave.RemovedByStaff),
            }));
        }
    }

    [Test]
    public async Task AChangeThatClosesARunningDraftBoard_SaysSoInTheReply_OnlyTheFirstTime()
    {
        await ATeam();

        var first = await Say(d => Handler().Add(d.Context, "Grifs", "Grifter1"));
        var second = await Say(d => Handler().Remove(d.Context, "Grifs", "Grifter1", RosterRemoveReason.Banned));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(RosterService.ClosedTheBoard, Does.Contain("closed the draft board for good"));
            Assert.That(first, Does.EndWith(RosterService.ClosedTheBoard));
            Assert.That(second, Is.EqualTo(RosterCommandsHandler.Removed), "The board was closed by then");
        }
    }

    [Test]
    public void TheCommandsAndTools_SayBeforeHand_ThatAddingOrTakingOffAPlayerClosesARunningDraftBoard()
    {
        var commands = new[] { nameof(AdminCommands.Roster.Add), nameof(AdminCommands.Roster.Remove) }
            .Select(name => typeof(AdminCommands.Roster).GetMethod(name)!.GetCustomAttribute<SubSlashCommandAttribute>()!.Description).ToList();
        var tools = new[] { nameof(RosterTools.AddPlayerToRoster), nameof(RosterTools.RemovePlayerFromRoster) }
            .Select(name => typeof(RosterTools).GetMethod(name)!.GetCustomAttribute<System.ComponentModel.DescriptionAttribute>()!.Description).ToList();
        var captain = typeof(RosterTools).GetMethod(nameof(RosterTools.ChangeTeamCaptain))!.GetCustomAttribute<System.ComponentModel.DescriptionAttribute>()!.Description;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(commands, Has.All.Contain("draft board").And.Contain("for good"));
            Assert.That(commands, Has.All.Matches<string>(d => d is { Length: <= 100 }), "Discord cuts a longer description");
            Assert.That(tools, Has.All.Contain("draft board still works").And.Contain("closes it for good").And.Not.Contain("waiting to be picked"));
            Assert.That(commands, Has.All.Not.Contain("await picks"));
            Assert.That(RosterService.ClosedTheBoard, Does.Not.Contain("waiting"), "Players may be waiting or not: it says only that the board is closed");
            Assert.That(captain, Does.Not.Contain("draft board"), "A change of captain doesn't close it");
        }
    }

    [Test]
    public async Task TheAddCommand_TakesWhenTheyJoined_InUtc()
    {
        var (team, one, _) = await ATeam();

        var unreadable = await Say(d => Handler().Add(d.Context, "Grifs", "Grifter1", "last Sunday"));
        var added = await Say(d => Handler().Add(d.Context, "Grifs", "Grifter1", "2026-10-25 18:00"));

        var joinedAt = await Db.Teams.Where(t => t.TeamID == team.TeamID).SelectMany(t => t.TeamPlayers).Where(p => p.UserID == one.Id).Select(p => p.JoinedAt).SingleAsync();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(unreadable, Is.EqualTo(RosterCommandsHandler.NoSuchTime));
            Assert.That(added, Does.StartWith("Added to the team, since <t:"));
            Assert.That(joinedAt, Is.EqualTo(new DateTime(2026, 10, 25, 18, 0, 0, DateTimeKind.Utc)));
        }
    }

    [Test]
    public async Task TheRemoveCommand_AndEndpoint_TakeWhenTheyLeft()
    {
        var (team, one, two) = await ATeam();
        var since = new DateTime(2026, 10, 25, 18, 0, 0, DateTimeKind.Utc);
        foreach (var user in new[] { one, two })
            await Rosters().AddAsync(team.TeamID, user.Id, since.AddDays(-1));

        var unreadable = await Say(d => Handler().Remove(d.Context, "Grifs", "Grifter1", RosterRemoveReason.Banned, "last Sunday"));
        var removed = await Say(d => Handler().Remove(d.Context, "Grifs", "Grifter1", RosterRemoveReason.Banned, "2026-10-25 18:00"));
        await new RosterController(Rosters(), Db).RemoveRosterPlayer(team.TeamID,
            new RemoveRosterPlayerRequestDto { UserID = two.Id, Reason = RosterLeave.RemovedByStaff, LeftAt = since }, CancellationToken.None);

        var left = await Db.Teams.SelectMany(t => t.FormerPlayers).Select(p => p.LeftAt).ToListAsync();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(unreadable, Is.EqualTo(RosterCommandsHandler.NoSuchTime));
            Assert.That(removed, Does.StartWith("Taken off the team, since <t:"));
            Assert.That(left, Is.EqualTo(new List<DateTime> { since, since }));
        }
    }

    [Test]
    public async Task TheCommands_AreStaffsAlone()
    {
        var (team, _, _) = await ATeam();

        await Say(d => Handler().Add(d.Context, "Grifs", "Grifter2"), caller: 5);

        Assert.That(await Db.Teams.Where(t => t.TeamID == team.TeamID).SelectMany(t => t.TeamPlayers).AnyAsync(), Is.False);
    }

    [Test]
    public async Task TheEndpoints_ChangeTheRoster_AndListTheChanges()
    {
        var (team, one, two) = await ATeam();
        var controller = new RosterController(Rosters(), Db);
        var ct = CancellationToken.None;

        var added = await controller.AddRosterPlayer(team.TeamID, new AddRosterPlayerRequestDto { UserID = one.Id, JoinedAt = Now.AddDays(-2) }, ct);
        _time.Advance(TimeSpan.FromHours(1));
        await controller.AddRosterPlayer(team.TeamID, new AddRosterPlayerRequestDto { UserID = two.Id }, ct);
        var captain = await controller.ChangeTeamCaptain(team.TeamID, new RosterPlayerRequestDto { UserID = one.Id }, ct);
        _time.Advance(TimeSpan.FromHours(1));
        var removed = await controller.RemoveRosterPlayer(team.TeamID, new RemoveRosterPlayerRequestDto { UserID = two.Id, Reason = RosterLeave.Banned }, ct);
        var changes = await controller.GetRosterChanges(team.TeamID, ct);
        var since = changes.Single(c => c.UserID == one.Id).At;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(new[] { added, captain, removed }, Is.All.InstanceOf<NoContentResult>());
            Assert.That(since, Is.EqualTo(Now.AddDays(-2)));
            Assert.That(changes.Select(c => (c.Gamertag, c.TeamName, c.JoinedBy, c.LeftBecause)), Is.EquivalentTo(new[]
            {
                ("Grifter2", "Grifs", (RosterJoin?)null, (RosterLeave?)RosterLeave.Banned),
                ("Grifter2", "Grifs", RosterJoin.AddedByStaff, null),
                ("Grifter1", "Grifs", RosterJoin.AddedByStaff, null),
            }));
        }
    }

    [Test]
    public async Task TheTeamsRoster_ShowsWhoJoinedSinceTheDraft_AndWhoLeft()
    {
        var (team, one, two) = await ATeam();
        team.Join(one.Id, RosterJoin.AddedByStaff, Now.AddDays(-9));
        team.Join(two.Id, RosterJoin.Traded, Now.AddDays(-8));
        await Db.SaveChangesAsync();
        team.Leave(two.Id, RosterLeave.Traded, Now.AddDays(-7));
        await Db.SaveChangesAsync();
        var discord = new CommandContextRecorder();
        var visibility = new SeasonVisibility(Db, _time);

        await new TeamCommandsHandler(Lookups(), new TeamPageService(Db, _time), new TeamHistoryService(Db, visibility, _time),
            new VodService(Db, null!, Options.Create(new YouTubeOptions()), null!), Urls()).Roster(discord.Context, "Grifs");

        var lines = discord.Embed().Description!.Split('\n');
        using (Assert.EnterMultipleScope())
        {
            Assert.That(lines, Has.Length.EqualTo(2));
            Assert.That(lines[0], Does.StartWith($"[Grifter1](https://grif.test/profile/{one.Id}) · joined <t:"));
            Assert.That(lines[1], Does.StartWith($"[Grifter2](https://grif.test/profile/{two.Id}) · traded <t:"));
        }
    }

    [TestCase(RosterJoin.Traded, null, "Tucker traded to [Reds](https://grif.test/season/3/team/4)")]
    [TestCase(RosterJoin.AddedByStaff, null, "Tucker joined [Reds](https://grif.test/season/3/team/4)")]
    [TestCase(null, RosterLeave.QuitSeasonEarly, "Tucker off [Reds](https://grif.test/season/3/team/4): quit the season early")]
    [TestCase(null, RosterLeave.Banned, "Tucker off [Reds](https://grif.test/season/3/team/4): banned")]
    [TestCase(null, RosterLeave.RemovedByStaff, "Tucker off [Reds](https://grif.test/season/3/team/4): removed by staff")]
    public void TheDashboard_SaysWhatEachChangeWas(RosterJoin? joinedBy, RosterLeave? leftBecause, string line)
        => Assert.That(AdminCommandsHandler.RosterLine(new RosterChangeDto
        {
            TeamID = 4, TeamName = "Reds", UserID = 7, Gamertag = "Tucker", At = Now, JoinedBy = joinedBy, LeftBecause = leftBecause,
        }, 3, Urls()), Is.EqualTo(line));
}
