using GrifballWebApp.Application;
using GrifballWebApp.Application.Database;
using GrifballWebApp.Application.Seasons;
using GrifballWebApp.Application.Trades;
using GrifballWebApp.Domain.League;
using GrifballWebApp.Domain.Test;
using GrifballWebApp.Infrastructure.Discord;
using GrifballWebApp.Server.Commands;
using GrifballWebApp.Server.Trades;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using NetCord.Rest;
using NSubstitute;
using StatusCodes = Microsoft.AspNetCore.Http.StatusCodes;

namespace GrifballWebApp.Server.Test;

/// <summary>/trade and its buttons (#24), and the trades' endpoints, over the real service: who may, and what they are told.</summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class TradeCommandsHandlerUnitTests : SqliteGrifballContextFixture
{
    private const ulong RedCap = 51, Red = 52, BlueCap = 61, Blue = 62, Staffer = 42;
    private static readonly DateTime Now = new(2026, 2, 1, 20, 0, 0, DateTimeKind.Utc);
    private static readonly string[] AnswerButtons = ["Accept", "Decline"];
    private static readonly string[] WithdrawButton = ["Withdraw"];
    private static readonly string[] DecideButtons = ["Approve", "Reject"];
    private static readonly string[] RejectButton = ["Reject"];

    private readonly Dictionary<ulong, int> _users = [];
    private Season _season = null!;
    private Team _reds = null!;
    private Team _blues = null!;
    private TradeService _trades = null!;

    [SetUp]
    public async Task SetUp()
    {
        _trades = new TradeService(Db, Substitute.For<IDatabaseLocks>(), new FakeTimeProvider(new DateTimeOffset(Now)));
        _season = Season.Seed(seasonName: "Winter").WithDates(Now.AddDays(-30), Now.AddDays(-20), Now.AddDays(-15), Now.AddDays(-10), Now.AddDays(300), Now.AddDays(-30));
        Db.Seasons.Add(_season);
        await Db.SaveChangesAsync();
        foreach (var (id, name) in new[] { (RedCap, "RedCap"), (Red, "Red"), (BlueCap, "BlueCap"), (Blue, "Blue") })
            _users[id] = (await AddUser(id, name)).Id;
        _users[Staffer] = (await AddUser(Staffer, "Staffer", "Commissioner")).Id;
        _reds = await AddCaptainedTeam("Reds", RedCap, Red);
        _blues = await AddCaptainedTeam("Blues", BlueCap, Blue);
        Db.ChangeTracker.Clear();
    }

    private async Task<Team> AddCaptainedTeam(string name, ulong captain, ulong player)
    {
        var team = Team.Drafted(_season.SeasonID, name, _users[captain], 1);
        team.Draft(_users[player]);
        Db.Teams.Add(team);
        await Db.SaveChangesAsync();
        team.SetCaptain(_users[captain]);
        await Db.SaveChangesAsync();
        return team;
    }

    private TradeCommandsHandler Handler() => new(new DiscordCaller(Db),
        new CommandLookups(Db, null!, new GrifballWebApp.Application.XboxAccounts.XboxAccountService(Db), new SeasonVisibility(Db)), _trades, new UrlService("https://grif.test"));

    private async Task<int> Offered(bool accepted = false)
    {
        var id = await _trades.OfferAsync(_season.SeasonID, new OfferTradeDto { PlayerUserID = _users[Red], OtherPlayerUserID = _users[Blue] }, _users[RedCap]);
        if (accepted)
            await _trades.AnswerAsync(id, true, _users[BlueCap]);
        Db.ChangeTracker.Clear();
        return id;
    }

    private Task<TradeStatus> StatusOf(int id) => Db.Trades.AsNoTracking().Where(t => t.TradeID == id).Select(t => t.Status).SingleAsync();

    private static async Task<CommandContextRecorder> Run(ulong caller, Func<CommandContextRecorder, Task> command)
    {
        var discord = new CommandContextRecorder(caller);
        await command(discord);
        return discord;
    }

    /// <summary>The labels of the buttons under the reply, without the trade's number.</summary>
    private static List<string> Buttons(CommandContextRecorder discord)
        => [.. ((IEnumerable<IMessageComponentProperties>)discord.EditArgument("WithComponents")!).Cast<ActionRowProperties>()
            .SelectMany(r => r.Components).Cast<ButtonProperties>().Select(b => b.Label!.Split(" #")[0])];

    [Test]
    public async Task Offer_IsMade_FromThePlayersPicked()
    {
        var mine = await Handler().Choices(RedCap, own: true, "");
        var theirs = await Handler().Choices(RedCap, own: false, "blu");
        var discord = await Run(RedCap, d => Handler().Offer(d.Context, mine.Single().StringValue!, theirs.Single().StringValue!));

        var trade = await Db.Trades.AsNoTracking().SingleAsync();
        using (Assert.EnterMultipleScope())
        {
            Assert.That((mine.Single().Name, theirs.Single().Name), Is.EqualTo(("Red (Reds)", "Blue (Blues)")));
            Assert.That((trade.PlayerUserID, trade.OtherPlayerUserID), Is.EqualTo((_users[Red], _users[Blue])));
            Assert.That(discord.Content(), Is.EqualTo($"Trade #{trade.TradeID} is offered: Red for Blue of Blues. Their captain answers it next."));
            Assert.That(discord.DeferredPublicly(), Is.False);
        }
    }

    [Test]
    public async Task Offer_IsRefused_ToAPlayer_AndHasNoChoicesForThem()
    {
        var discord = await Run(Red, d => Handler().Offer(d.Context, "Red", "Blue"));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(discord.Content(), Is.EqualTo(TradeCommandsHandler.NoSuchPlayer));
            Assert.That(await Handler().Choices(Red, own: true, ""), Is.Empty);
            Assert.That(await Handler().Choices(777, own: true, ""), Is.Empty, "no account");
        }
    }

    [Test]
    public async Task Mine_HasTheButtonsEachCaptainMayUse()
    {
        await Offered();
        var red = await Run(RedCap, d => Handler().Mine(d.Context));
        var blue = await Run(BlueCap, d => Handler().Mine(d.Context));
        var staff = await Run(Staffer, d => Handler().Mine(d.Context));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(Buttons(red), Is.EqualTo(WithdrawButton));
            Assert.That(Buttons(blue), Is.EqualTo(AnswerButtons));
            Assert.That(staff.Embed().Description, Is.EqualTo("You have no open trades."));
        }
    }

    [Test]
    public async Task TheButtons_AcceptThenApprove_AndTheListIsThenTheChannels()
    {
        var id = await Offered();
        var before = await Run(Red, d => Handler().List(d.Context, "Winter"));
        var accepted = await Run(BlueCap, d => Handler().Answer(d.Context, id, accept: true));
        var pending = await Run(Staffer, d => Handler().Pending(d.Context));
        var notStaff = await Run(BlueCap, d => Handler().Decide(d.Context, id, approve: true, notes: null));
        var approved = await Run(Staffer, d => Handler().Decide(d.Context, id, approve: true, notes: null));
        Db.ChangeTracker.Clear();
        var after = await Run(Red, d => Handler().List(d.Context, "Winter"));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(before.Embed().Description, Is.EqualTo("No trades this season."), "an offer isn't the channel's");
            Assert.That(accepted.Content(), Is.EqualTo("Accepted. A commissioner decides it next."));
            Assert.That(Buttons(pending), Is.EqualTo(DecideButtons));
            Assert.That(notStaff.Content(), Is.EqualTo("Only a commissioner or sysadmin can do that."));
            Assert.That(approved.Content(), Is.EqualTo("Approved: both players have changed teams."));
            Assert.That(await StatusOf(id), Is.EqualTo(TradeStatus.Approved));
            Assert.That(after.Embed().Description, Does.StartWith($"[Red](https://grif.test/profile/{_users[Red]}) (Reds) for [Blue]"));
            Assert.That(after.DeferredPublicly(), Is.True);
        }
    }

    [Test]
    public async Task ATradeThatCantHappenAnyMore_SaysWhy_AndHasNoApproveButton()
    {
        await Offered(accepted: true);
        var reds = await Db.Teams.Include(t => t.TeamPlayers).SingleAsync(t => t.TeamID == _reds.TeamID);
        reds.Leave(_users[Red], RosterLeave.QuitSeasonEarly, Now);
        await Db.SaveChangesAsync();
        Db.ChangeTracker.Clear();

        var pending = await Run(Staffer, d => Handler().Pending(d.Context));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(pending.Embed().Description, Does.EndWith("The player offered from Reds is no longer on that team."));
            Assert.That(Buttons(pending), Is.EqualTo(RejectButton));
        }
    }

    [Test]
    public async Task AStaffMembersOwnTrade_HasNoButtons_AndSaysWhoDecidesIt()
    {
        var captain = await Db.Users.SingleAsync(u => u.Id == _users[BlueCap]);
        Db.UserRoles.Add(new GrifballWebApp.Domain.Players.UserRole { UserId = captain.Id, RoleId = (await Db.Roles.SingleAsync(r => r.Name == "Commissioner")).Id });
        await Db.SaveChangesAsync();
        await Offered(accepted: true);

        var pending = await Run(BlueCap, d => Handler().Pending(d.Context));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(pending.Embed().Description, Does.EndWith("You are part of it: someone else on staff decides it."));
            Assert.That(Buttons(pending), Is.Empty);
        }
    }

    [Test]
    public async Task Mine_PutsTheTradesToAnswerFirst_BeforeTheCaptainsOwnLaterOffers()
    {
        var toAnswer = await Offered();
        for (var i = 0; i < 5; i++)
        {
            var player = await AddUser((ulong)(100 + i), $"Extra{i}");
            var blues = await Db.Teams.Include(t => t.TeamPlayers).SingleAsync(t => t.TeamID == _blues.TeamID);
            blues.Draft(player.Id);
            await Db.SaveChangesAsync();
            await _trades.OfferAsync(_season.SeasonID, new OfferTradeDto { PlayerUserID = player.Id, OtherPlayerUserID = _users[Red] }, _users[BlueCap]);
            Db.ChangeTracker.Clear();
        }

        var mine = await Run(BlueCap, d => Handler().Mine(d.Context));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(mine.Embed().Description, Does.StartWith($"**#{toAnswer}**"));
            Assert.That(Buttons(mine).Take(2), Is.EqualTo(AnswerButtons));
        }
    }

    [Test]
    public async Task Decline_And_Withdraw_EndIt()
    {
        var declined = await Offered();
        var no = await Run(BlueCap, d => Handler().Answer(d.Context, declined, accept: false));
        var withdrawn = await Offered();
        var back = await Run(RedCap, d => Handler().Withdraw(d.Context, withdrawn));

        using (Assert.EnterMultipleScope())
        {
            Assert.That((no.Content(), back.Content()), Is.EqualTo(("Declined.", "Withdrawn.")));
            Assert.That((await StatusOf(declined), await StatusOf(withdrawn)), Is.EqualTo((TradeStatus.Declined, TradeStatus.Withdrawn)));
        }
    }

    [Test]
    public async Task Reject_AsksForNotes_ForATradeThatWaits()
    {
        var id = await Offered(accepted: true);
        var modal = await Run(Staffer, d => Handler().OpenRejection(d.Context, id));
        var unknown = await Run(Staffer, d => Handler().OpenRejection(d.Context, 999));
        var notStaff = await Run(RedCap, d => Handler().OpenRejection(d.Context, id));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(modal.Modal().CustomId, Is.EqualTo(DiscordModalsContants.TradeRejectWithParams(id)));
            Assert.That(unknown.Message().Content, Is.EqualTo(TradeCommandsHandler.NoTradeWaiting));
            Assert.That(notStaff.Message().Content, Is.EqualTo("Only a commissioner or sysadmin can do that."));
        }
    }

    [Test]
    public async Task EveryCommand_AsksACallerWithoutAnAccount_ForTheirGamertag()
    {
        Func<CommandContextRecorder, Task>[] commands =
        [
            d => Handler().Offer(d.Context, "Red", "Blue"), d => Handler().Mine(d.Context), d => Handler().Answer(d.Context, 1, true),
            d => Handler().Withdraw(d.Context, 1), d => Handler().Decide(d.Context, 1, true, null), d => Handler().Pending(d.Context),
        ];

        foreach (var command in commands)
            Assert.That((await Run(777, command)).Content(), Is.EqualTo(DiscordCaller.NoGamertag));
    }

    private TradesController Controller(ulong? user = null, params string[] roles)
    {
        var controller = new TradesController(_trades, new SeasonVisibility(Db));
        return user is { } id ? controller.WithUser(_users[id].ToString(System.Globalization.CultureInfo.InvariantCulture), null, roles) : controller.WithAnonymousUser();
    }

    [Test]
    public async Task TheEndpoints_OfferAnswerAndDecide_AsTheirCaller()
    {
        var offer = await Controller(RedCap).OfferTrade(_season.SeasonID, new OfferTradeDto { PlayerUserID = _users[Red], OtherPlayerUserID = _users[Blue] }, CancellationToken.None);
        var id = ((TradeOfferedDto)((CreatedAtRouteResult)offer).Value!).TradeID;
        var anyone = await Controller().GetSeasonTrades(_season.SeasonID, CancellationToken.None);
        var captain = await Controller(BlueCap).GetTeamTrades(_blues.TeamID, CancellationToken.None);
        await Controller(BlueCap).AnswerTrade(id, new AnswerTradeDto { Accept = true }, CancellationToken.None);
        var waiting = await Controller(Staffer, "Commissioner").GetWaitingTrades(CancellationToken.None);
        await Controller(Staffer, "Commissioner").DecideTrade(id, new DecideTradeDto { Approve = false }, CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(anyone.Value, Is.Empty);
            Assert.That((captain.Value!.IsCaptain, captain.Value.Trades.Single().CanAnswer), Is.EqualTo((true, true)));
            Assert.That(waiting.Single().TradeID, Is.EqualTo(id));
            Assert.That(await StatusOf(id), Is.EqualTo(TradeStatus.Rejected));
        }
    }

    [Test]
    public async Task TheEndpoints_AnswerNotFound_ForNoSuchSeasonOrTeam_AndWithdraw()
    {
        var id = await Offered();
        var withdrawn = await Controller(RedCap).WithdrawTrade(id, CancellationToken.None);
        var season = await Controller().GetSeasonTrades(999, CancellationToken.None);
        var team = await Controller().GetTeamTrades(999, CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(withdrawn, Is.InstanceOf<NoContentResult>());
            season.Result!.AssertProblem(StatusCodes.Status404NotFound, "There is no such season");
            team.Result!.AssertProblem(StatusCodes.Status404NotFound, "There is no such team");
        }
    }

    [TestCase(nameof(TradesController.DecideTrade), "Commissioner,Sysadmin")]
    [TestCase(nameof(TradesController.GetWaitingTrades), "Commissioner,Sysadmin")]
    [TestCase(nameof(TradesController.OfferTrade), null)]
    public void OnlyStaff_Decide(string action, string? roles)
        => Assert.That(ControllerTestHelpers.ActionAuthorize(typeof(TradesController), action)?.Roles, Is.EqualTo(roles));
}
