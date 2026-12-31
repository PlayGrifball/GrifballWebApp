using DiscordInterfaces;
using GrifballWebApp.Application.Draft;
using GrifballWebApp.Application.Seasons;
using GrifballWebApp.Application.Stats;
using GrifballWebApp.Application.Teams;
using GrifballWebApp.Application.Tools;
using GrifballWebApp.Application.XboxAccounts;
using GrifballWebApp.Domain.League;
using GrifballWebApp.Domain.Players;
using GrifballWebApp.Infrastructure;
using GrifballWebApp.Infrastructure.Discord;
using GrifballWebApp.Server.Commands;
using GrifballWebApp.Server.Teams;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using NetCord.Rest;
using NSubstitute;

namespace GrifballWebApp.Server.Test;

/// <summary>The bid draft from Discord, the site's endpoints and the agents' tools, all on the real service over a temp-file SQLite database.</summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class BidDraftCommandsHandlerUnitTests : SqliteGrifballContextFixture
{
    private const ulong StaffID = 1, CapAID = 2, CapBID = 3;
    private const string Winter = "Winter";
    private static readonly string[] AceAndBee = ["Ace", "Bee"];
    private static readonly string[] CaptainsOnly = ["CapA", "CapB"];

    private Season _season = null!;
    private User _staff = null!, _capA = null!, _capB = null!, _ace = null!;

    private SeasonVisibility Visibility() => new(Db);
    private SeasonService Seasons() => new(Db, new SeasonStatsService(Db), Visibility());
    private BidDraftService Bids() => new(Db, new ContextDatabaseLocks(Db));
    private TeamService Teams() => new(Db, new ContextDatabaseLocks(Db));
    private BidDraftCommandsHandler Handler() => new(new DiscordCaller(Db), new CommandLookups(Db, Seasons(), new XboxAccountService(Db), Visibility()), Bids(), Urls(), GrifballWebApp.Infrastructure.Test.HybridCaches.Uncached());

    /// <summary>The Winter season, to start, with captains CapA and CapB and players Ace and Bee; a bid draft unless told otherwise.</summary>
    private async Task Seed(bool byBids = true, bool locked = true)
    {
        var now = DateTime.UtcNow;
        _season = Season.Seed(seasonName: Winter).WithDates(signupsOpen: now.AddDays(-9), signupsClose: now.AddDays(-2), draftStart: now.AddDays(-1),
            seasonStart: now.AddDays(5), seasonEnd: now.AddDays(60), publicAt: now.AddDays(-10));
        Db.Seasons.Add(_season);
        _staff = await AddUser(StaffID, "Staffer", "Commissioner");
        _capA = await AddUser(CapAID, "CapA", "Player");
        _capB = await AddUser(CapBID, "CapB", "Player");
        _ace = await AddUser(4, "Ace", "Player");
        var bee = await AddUser(5, "Bee", "Player");
        foreach (var user in new[] { _capA, _capB, _ace, bee })
            Db.SeasonSignups.Add(SeasonSignup.Seed(_season.SeasonID, user.Id));
        await Db.SaveChangesAsync();
        if (byBids)
            await Bids().SetSettingsAsync(_season.SeasonID, new DraftSettingsDto { DraftType = DraftType.Bid });
        await Teams().AddCaptain(new CaptainPlacementDto { SeasonID = _season.SeasonID, PersonID = _capA.Id, OrderNumber = 1 }, resortOnly: false);
        await Teams().AddCaptain(new CaptainPlacementDto { SeasonID = _season.SeasonID, PersonID = _capB.Id, OrderNumber = 2 }, resortOnly: false);
        if (locked)
            await Teams().LockCaptains(_season.SeasonID, @lock: true);
    }

    private static async Task<CommandContextRecorder> Ran(ulong discordUserID, Func<CommandContextRecorder, Task> command)
    {
        var caller = new CommandContextRecorder(discordUserID);
        await command(caller);
        return caller;
    }

    [Test]
    public async Task Bid_IsTheCallers_AndStaffsForTheCaptainNamed()
    {
        await Seed();

        var own = await Ran(CapAID, c => Handler().Bid(c.Context, "Ace", 100, null, Winter));
        var forB = await Ran(StaffID, c => Handler().Bid(c.Context, $"id:{_ace.Id}", 150, "CapB", Winter));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(own.DeferredPublicly(), Is.False);
            Assert.That(own.Content(), Is.EqualTo("CapA's Team has the highest bid now: 100."));
            Assert.That(forB.Content(), Is.EqualTo("CapB's Team has the highest bid now: 150."));
        }
    }

    [Test]
    public async Task Bid_OnNoOne_OrForNoCaptain_SaysSo()
    {
        await Seed();

        using (Assert.EnterMultipleScope())
        {
            Assert.That((await Ran(CapAID, c => Handler().Bid(c.Context, "Nobody", 100, null, Winter))).Content(), Is.EqualTo(BidDraftCommandsHandler.NoSuchPlayer));
            Assert.That((await Ran(CapAID, c => Handler().Bid(c.Context, "id:x", 100, null, Winter))).Content(), Is.EqualTo(BidDraftCommandsHandler.NoSuchPlayer));
            Assert.That((await Ran(StaffID, c => Handler().Bid(c.Context, "Ace", 100, "Cap", Winter))).Content(), Is.EqualTo(BidDraftCommandsHandler.NoSuchCaptain), "Two have it");
            Assert.That((await Ran(CapAID, c => Handler().Bid(c.Context, "Ace", 100, null, "Nowhere"))).Content(), Is.EqualTo(CommandLookups.NoSuchSeason));
        }
    }

    [Test]
    public async Task ASnakeSeason_HasNoBoardToShow()
    {
        await Seed(byBids: false);

        var shown = await Ran(CapAID, c => Handler().Board(c.Context, Winter));

        Assert.That(shown.Content(), Is.EqualTo("This season isn't drafted by bids."));
    }

    [Test]
    public async Task Board_ShowsTheCaptainsMoney_AndTheOpenBids()
    {
        await Seed();
        await Ran(CapAID, c => Handler().Bid(c.Context, "Ace", 100, null, Winter));

        var embed = (await Ran(CapBID, c => Handler().Board(c.Context, Winter))).Embed();
        var fields = embed.Fields!.ToDictionary(f => f.Name!, f => f.Value!);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(embed.Description, Is.EqualTo("The players are up for bids."));
            Assert.That(fields["Captains"], Is.EqualTo("CapB's Team · 600 left of 600 · 3 places\nCapA's Team · 500 left of 600 · 2 places"));
            Assert.That(fields["Open bids"], Does.StartWith("Ace · 100 by CapA's Team · won <t:"));
        }
    }

    [Test]
    public async Task TheBidForm_ForALateSignup_SaysStaffAddThem()
    {
        await Seed();
        // The draft was found over before anyone here signed up, as far as the season knows
        (await Db.Seasons.SingleAsync(s => s.SeasonID == _season.SeasonID)).RememberDraftEnded(DateTime.MinValue);
        await Db.SaveChangesAsync();

        var opened = await Ran(CapAID, c => Handler().OpenBidForm(c.Context, _season.SeasonID, _ace.Id));

        Assert.That(opened.Message().Content, Is.EqualTo("This player signed up after the draft finished, so they aren't up for bids: a commissioner adds them to a team with Change roster"));
    }

    [Test]
    public async Task TheBidForm_AsksHowMuch_AndBids()
    {
        await Seed();
        var opened = await Ran(CapAID, c => Handler().OpenBidForm(c.Context, _season.SeasonID, _ace.Id));
        var gone = await Ran(CapAID, c => Handler().OpenBidForm(c.Context, _season.SeasonID, _capB.Id));
        var modal = Substitute.For<IDiscordModalInteractionContext>();
        modal.Interaction.User.Id.Returns(CapAID);
        modal.Components.Returns([]);

        await Handler().SaveBid(modal, _season.SeasonID, _ace.Id);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(opened.Modal().CustomId, Is.EqualTo(DiscordModalsContants.DraftBidWithParams(_season.SeasonID, _ace.Id)));
            Assert.That(opened.Modal().Title, Is.EqualTo("Bid on Ace"));
            Assert.That(gone.Message().Content, Is.EqualTo("The bidding on this player is over."));
            Assert.That((await Bids().BoardAsync(_season.SeasonID))!.Players.Single(p => p.PersonID == _ace.Id).HighestBid, Is.Null, "Nothing typed is no bid");
        }
    }

    [Test]
    public async Task Staff_SetTheSettingsAndValues_TakeABidAway_AndEndTheBidding()
    {
        await Seed(byBids: false, locked: false);
        var settings = await Ran(StaffID, c => Handler().Settings(c.Context, Winter, new DraftSettingsChange(DraftType.Bid, Money: 400, BidMinutes: 1.5)));
        var value = await Ran(StaffID, c => Handler().SetValue(c.Context, Winter, "Ace", 80));
        var none = await Ran(StaffID, c => Handler().SetValue(c.Context, Winter, "Ace", null));
        var money = await Ran(StaffID, c => Handler().SetMoney(c.Context, Winter, "CapA", 380));
        var seasons = await Ran(StaffID, c => Handler().SetMoney(c.Context, Winter, $"id:{_capB.Id}", null));
        var noCaptain = await Ran(StaffID, c => Handler().SetMoney(c.Context, Winter, "Ace", 380));
        var unknown = await Ran(StaffID, c => Handler().SetValue(c.Context, Winter, "Nobody", 1));
        await Teams().LockCaptains(_season.SeasonID, @lock: true);
        await Ran(CapAID, c => Handler().Bid(c.Context, "Ace", 100, null, Winter));
        var removed = await Ran(StaffID, c => Handler().RemoveBid(c.Context, Winter, "Ace"));
        var noOne = await Ran(StaffID, c => Handler().RemoveBid(c.Context, Winter, "Nobody"));
        var ended = await Ran(StaffID, c => Handler().EndBidding(c.Context, Winter, ended: true));
        var board = await Ran(CapBID, c => Handler().Board(c.Context, Winter));
        var reopened = await Ran(StaffID, c => Handler().EndBidding(c.Context, Winter, ended: false));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(settings.Content(), Does.StartWith("The season is drafted by bids: 400 for each team unless you set another for it, bids from 10")
                .And.EndWith("90 seconds a bid."));
            Assert.That(money.Content(), Is.EqualTo("CapA's team has 380."));
            Assert.That(seasons.Content(), Is.EqualTo("CapB's team has the season's 400."));
            Assert.That(noCaptain.Content(), Is.EqualTo(BidDraftCommandsHandler.NoSuchCaptain));
            Assert.That(value.Content(), Is.EqualTo("Ace is worth 80."));
            Assert.That(none.Content(), Is.EqualTo("Ace has no value now."));
            Assert.That(unknown.Content(), Is.EqualTo(BidDraftCommandsHandler.NoSuchPlayer));
            Assert.That(removed.Content(), Is.EqualTo("The bid on Ace is taken away."));
            Assert.That(noOne.Content(), Is.EqualTo(BidDraftCommandsHandler.NoSuchPlayer));
            Assert.That(ended.Content(), Is.EqualTo("The bidding is over."));
            Assert.That(board.Embed().Description, Is.EqualTo("The bidding is over: CapB's Team is on deck to pick from the players left."));
            Assert.That(reopened.Content(), Is.EqualTo("The bidding is open again."));
        }
    }

    [Test]
    public async Task Board_SaysWhereTheDraftIs_FromBeforeItStartsToItsEnd()
    {
        await Seed();
        async Task<EmbedProperties> Shown() => (await Ran(CapBID, c => Handler().Board(c.Context, Winter))).Embed();
        await Ran(CapAID, c => Handler().Bid(c.Context, "Ace", 100, null, Winter));
        await Teams().LockCaptains(_season.SeasonID, @lock: false);
        var paused = await Shown();
        await Teams().LockCaptains(_season.SeasonID, @lock: true);
        await Bids().RemoveBidAsync(_season.SeasonID, _ace.Id);
        foreach (var player in (await Bids().BoardAsync(_season.SeasonID))!.Players)
            await Teams().AddPlayerToTeam(new AddPlayerToTeamRequestDto { SeasonID = _season.SeasonID, CaptainID = _capA.Id, PersonID = player.PersonID }, _staff.Id);
        var over = await Shown();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(paused.Description, Is.EqualTo("The captains aren't locked: the draft hasn't started, or is paused."));
            Assert.That(paused.Fields!.Last().Value, Is.EqualTo("Ace · 100 by CapA's Team · paused"));
            Assert.That(over.Description, Is.EqualTo("The draft is over."));
            Assert.That(over.Fields!.First().Value, Does.Contain("CapA's Team · 600 left of 600 · 1 place"));
        }
    }

    [Test]
    public async Task OnlyStaff_RunTheDraft_AndOnlyAnAccountBids()
    {
        await Seed();
        const ulong stranger = 77;
        var form = await Ran(stranger, c => Handler().OpenBidForm(c.Context, _season.SeasonID, _ace.Id));
        var modal = Substitute.For<IDiscordModalInteractionContext>();
        modal.Interaction.User.Id.Returns(stranger);
        await Handler().SaveBid(modal, _season.SeasonID, _ace.Id);
        CommandContextRecorder[] refused =
        [
            await Ran(CapAID, c => Handler().SetValue(c.Context, Winter, "Ace", 1)),
            await Ran(CapAID, c => Handler().SetMoney(c.Context, Winter, "CapA", 9000)),
            await Ran(CapAID, c => Handler().RemoveBid(c.Context, Winter, "Ace")),
            await Ran(CapAID, c => Handler().EndBidding(c.Context, Winter, ended: true)),
        ];
        var bid = await Ran(stranger, c => Handler().Bid(c.Context, "Ace", 10, null, Winter));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(form.Message().Content, Is.EqualTo(DiscordCaller.NoGamertag));
            Assert.That(bid.Content(), Is.EqualTo(DiscordCaller.NoGamertag));
            Assert.That(refused.Select(r => r.Content()), Is.All.StartWith("Only a"));
            Assert.That((await Bids().BoardAsync(_season.SeasonID))!.Players.Select(p => p.HighestBid), Is.All.Null);
        }
    }

    [Test]
    public async Task Choices_AreNone_WithNoSeasonToDraft()
        => Assert.That(await Handler().Choices(null, CapAID, captains: false), Is.Empty);

    [Test]
    public async Task Staff_CanGoBackToSnake_BeforeTheDraft_AndACaptainCannot()
    {
        await Seed(locked: false);

        var refused = await Ran(CapAID, c => Handler().Settings(c.Context, Winter, new DraftSettingsChange(DraftType.Snake)));
        var snake = await Ran(StaffID, c => Handler().Settings(c.Context, Winter, new DraftSettingsChange(DraftType.Snake)));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(refused.Content(), Does.StartWith("Only a"));
            Assert.That(snake.Content(), Is.EqualTo("The season is drafted in turns (snake)."));
        }
    }

    [Test]
    public async Task Choices_AreTheNextDraftsPlayers_AndItsCaptains()
    {
        await Seed();
        await Ran(CapAID, c => Handler().Bid(c.Context, "Ace", 100, null, Winter));

        var players = await Handler().Choices("", CapAID, captains: false);
        var captains = await Handler().Choices("cap", CapAID, captains: true);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(players.Select(p => p.Name.Split(" · ")[0]), Is.EqualTo(AceAndBee));
            Assert.That(players[0].Name, Is.EqualTo("Ace · 100"));
            Assert.That(captains.Select(p => p.Name), Is.EqualTo(CaptainsOnly));
        }
    }

    [Test]
    public async Task Choices_AreTheSeasonsPicked()
    {
        await Seed();
        var now = DateTime.UtcNow;
        var other = Season.Seed(seasonName: "Winter Pro").WithDates(signupsOpen: now.AddDays(-9), signupsClose: now.AddDays(-2), draftStart: now.AddDays(-1),
            seasonStart: now.AddDays(8), seasonEnd: now.AddDays(60), publicAt: now.AddDays(-10));
        Db.Seasons.Add(other);
        await Db.SaveChangesAsync();
        Db.SeasonSignups.Add(SeasonSignup.Seed(other.SeasonID, _staff.Id));
        await Db.SaveChangesAsync();
        await Bids().SetSettingsAsync(other.SeasonID, new DraftSettingsDto { DraftType = DraftType.Bid });

        var next = await Handler().Choices("", CapAID, captains: false);
        var picked = await Handler().Choices("", CapAID, captains: false, season: $"id:{other.SeasonID}");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(next.Select(p => p.Name), Is.EqualTo(AceAndBee));
            Assert.That(picked.Select(p => p.Name), Is.EqualTo(new List<string> { "Staffer" }));
        }
    }

    private Task<int> TeamOf(User captain) => Db.Teams.Where(t => t.Captain.UserID == captain.Id).Select(t => t.TeamID).SingleAsync();

    private BidDraftController Controller(User? user)
    {
        var controller = new BidDraftController(Bids());
        controller.WithUser(user?.Id.ToString(System.Globalization.CultureInfo.InvariantCulture));
        return controller;
    }

    [Test]
    public async Task TheEndpoints_RunTheDraft()
    {
        await Seed(byBids: false, locked: false);
        var id = _season.SeasonID;
        var staff = Controller(_staff);
        var snake = await staff.GetBidDraft(id, CancellationToken.None);
        await staff.SetDraftSettings(id, new DraftSettingsDto { DraftType = DraftType.Bid }, CancellationToken.None);
        await staff.SetPlayerValues(id, [new PlayerValueDto { PersonID = _ace.Id, Value = 40 }], CancellationToken.None);
        await staff.SetTeamMoney(id, [new TeamMoneyDto { TeamID = await TeamOf(_capA), Money = 500 }], CancellationToken.None);
        await Teams().LockCaptains(id, @lock: true);
        await Controller(_capA).PlaceBid(id, new PlaceBidDto { PersonID = _ace.Id, Amount = 50 }, CancellationToken.None);
        var signedOut = (ObjectResult)await Controller(null).PlaceBid(id, new PlaceBidDto { PersonID = _ace.Id, Amount = 60 }, CancellationToken.None);
        var board = (BidDraftDto)((OkObjectResult)await staff.GetBidDraft(id, CancellationToken.None)).Value!;
        await staff.RemoveBid(id, new RemoveBidDto { PersonID = _ace.Id }, CancellationToken.None);
        await staff.EndBidding(id, CancellationToken.None);
        var ended = (BidDraftDto)((OkObjectResult)await staff.GetBidDraft(id, CancellationToken.None)).Value!;
        await staff.ReopenBidding(id, CancellationToken.None);
        var settings = (DraftSettingsDto)((OkObjectResult)await staff.GetDraftSettings(id, CancellationToken.None)).Value!;
        var missing = (ObjectResult)await staff.GetDraftSettings(777, CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(snake, Is.InstanceOf<NoContentResult>());
            Assert.That(signedOut.StatusCode, Is.EqualTo(StatusCodes.Status401Unauthorized));
            Assert.That(board.Players.Single(p => p.PersonID == _ace.Id).HighestBid, Is.EqualTo(50));
            Assert.That(board.Teams.Single(t => t.CaptainID == _capA.Id).Left, Is.EqualTo(450));
            Assert.That(ended.Stage, Is.EqualTo(BidDraftStage.PickingTheRest));
            Assert.That(settings.DraftType, Is.EqualTo(DraftType.Bid));
            Assert.That(missing.StatusCode, Is.EqualTo(StatusCodes.Status404NotFound));
        }
    }

    /// <summary>The league's bid draft before this one, not announced: CapA captained with 380 and bought Ace for 120.</summary>
    private async Task HadABidDraft()
    {
        var start = _season.DraftStart.AddYears(-1);
        var last = Season.Seed(seasonName: "Last Winter").WithDates(signupsOpen: start, signupsClose: start, draftStart: start, seasonStart: start, seasonEnd: start.AddDays(30));
        last.ChooseDraftType(DraftType.Bid, hasPicks: false);
        Db.Seasons.Add(last);
        await Db.SaveChangesAsync();
        var team = Team.Drafted(last.SeasonID, "Then", _capA.Id, 1);
        var draft = BidDraft.Of(last.SeasonID);
        Db.Teams.Add(team);
        Db.BidDrafts.Add(draft);
        await Db.SaveChangesAsync();
        team.SetCaptain(_capA.Id);
        draft.SetMoney(team, 380);
        team.Draft(_ace.Id, 120, start);
        await Db.SaveChangesAsync();
    }

    [Test]
    public async Task Staff_FillTheValuesFromTheLastBidDraft_ShownBeforeTheyAreSaved()
    {
        await Seed(locked: false);
        var id = _season.SeasonID;
        var staff = Tools(_staff, "Commissioner");
        var none = await Ran(StaffID, c => Handler().FillValues(c.Context, Winter, save: false));
        var noTool = await Assert.ThrowsAsync<ToolException>(() => staff.FillPlayerValues(seasonID: id));
        var noContent = await Controller(_staff).GetLastBidDraft(id, CancellationToken.None);
        await HadABidDraft();

        var refused = await Ran(CapAID, c => Handler().FillValues(c.Context, Winter, save: true));
        var shown = (await Ran(StaffID, c => Handler().FillValues(c.Context, Winter, save: false))).Embed();
        var served = (LastBidDraftDto)((OkObjectResult)await Controller(_staff).GetLastBidDraft(id, CancellationToken.None)).Value!;
        var before = (await Bids().BoardAsync(id))!.Players.Select(p => p.Value).ToList();
        var saved = (await Ran(StaffID, c => Handler().FillValues(c.Context, Winter, save: true))).Embed();
        var after = (await Bids().BoardAsync(id))!.Players.Single(p => p.PersonID == _ace.Id).Value;
        var nothingLeft = (await Ran(StaffID, c => Handler().FillValues(c.Context, Winter, save: true))).Embed();
        var tool = await staff.FillPlayerValues(save: true, seasonID: id);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(none.Content(), Is.EqualTo(BidDraftService.NoLastBidDraft + "."));
            Assert.That(noTool!.Message, Is.EqualTo(BidDraftService.NoLastBidDraft + "."));
            Assert.That(noContent, Is.InstanceOf<NoContentResult>());
            Assert.That(refused.Content(), Does.StartWith("Only a"));
            Assert.That(shown.Description, Is.EqualTo("Half of what was paid for them in Last Winter. Nothing is saved yet: use the command again with save."));
            Assert.That(shown.Fields!.Select(f => f.Value), Is.EqualTo(new List<string> { "Ace · 60 (paid 120)", "CapA · 380" }));
            Assert.That((served.Prices.Single().Price, served.Prices.Single().Value), Is.EqualTo((120, 60)));
            Assert.That(before, Is.All.Null);
            Assert.That(saved.Description, Is.EqualTo("Half of what was paid for them in Last Winter is their value now."));
            Assert.That(after, Is.EqualTo(60));
            Assert.That(nothingLeft.Description, Is.EqualTo("No player without a value was bought in Last Winter."));
            Assert.That(tool.Prices, Is.Empty);
        }
    }

    private BidDraftActionTools Tools(User user, params string[] roles) => new(new ToolCaller(user.Id, roles), Seasons(), Visibility(), Bids());

    [Test]
    public async Task TheTools_RunTheDraft_EachForItsRoles()
    {
        await Seed(byBids: false, locked: false);
        var id = _season.SeasonID;
        var staff = Tools(_staff, "Commissioner");
        var reader = new BidDraftTools(ToolCaller.Anonymous, Seasons(), Visibility(), Bids());
        var snake = await Assert.ThrowsAsync<ToolException>(() => reader.GetBidDraft(id));
        var settings = await staff.SetDraftSettings(byBids: true, budget: 500, seasonID: id);
        var value = await staff.SetPlayerValue(_ace.Id, 40, id);
        var noValue = await staff.SetPlayerValue(_ace.Id, null, id);
        var money = await staff.SetTeamMoney(await TeamOf(_capA), 400, id);
        var seasons = await staff.SetTeamMoney(await TeamOf(_capB), null, id);
        await Teams().LockCaptains(id, @lock: true);
        var bid = await new BidTools(new ToolCaller(_capA.Id, ["Player"]), Seasons(), Visibility(), Bids()).PlaceBid(_ace.Id, 50, seasonID: id);
        var board = await reader.GetBidDraft(id);
        var refused = await Assert.ThrowsAsync<ToolException>(() => Tools(_capA, "Player").RemoveBid(_ace.Id, id));
        var removed = await staff.RemoveBid(_ace.Id, id);
        var ended = await staff.SetBiddingEnded(true, id);
        var open = await staff.SetBiddingEnded(false, id);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(snake!.Message, Is.EqualTo("This season isn't drafted by bids."));
            Assert.That((settings.DraftType, settings.Budget, settings.TeamSize), Is.EqualTo((DraftType.Bid, 500, 4)));
            Assert.That(value, Is.EqualTo("The player is worth 40."));
            Assert.That((money, seasons), Is.EqualTo(("The team has 400.", "The team has the season's amount.")));
            Assert.That(noValue, Is.EqualTo("The player has no value now."));
            Assert.That(bid, Is.EqualTo("CapA's Team has the highest bid now: 50."));
            Assert.That(board.Teams.Single(t => t.CaptainID == _capA.Id).Left, Is.EqualTo(350));
            Assert.That(refused!.Message, Does.StartWith("Only a"));
            Assert.That((removed, ended, open), Is.EqualTo(("The bid is taken away.", "The bidding is over.", "The bidding is open again.")));
        }
    }
}
