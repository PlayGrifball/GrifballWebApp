using GrifballWebApp.Application.Database;
using GrifballWebApp.Application.Identity;
using GrifballWebApp.Application.Profile;
using GrifballWebApp.Application.Seasons;
using GrifballWebApp.Application.Stats;
using GrifballWebApp.Application.Teams;
using GrifballWebApp.Application.Tools;
using GrifballWebApp.Application.Trades;
using GrifballWebApp.Application.Test.TestDoubles;
using GrifballWebApp.Domain.League;
using GrifballWebApp.Domain.Players;
using GrifballWebApp.Domain.Shared;
using GrifballWebApp.Domain.Test;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;

namespace GrifballWebApp.Application.Test;

/// <summary>
/// TradeService and the agents' trade tools (#24): each step under the season's lock on what is saved, who sees which trades,
/// what a captain can offer, and when the playoffs close a season's trades.
/// </summary>
[TestFixture]
internal sealed class TradeServiceUnitTests : ApplicationDbContextTests
{
    private const int SeasonID = 1, Reds = 10, Blues = 20, RedCap = 1, Red = 2, BlueCap = 3, Blue = 4, Staff = 9;
    private static readonly DateTime Now = new(2026, 2, 1, 20, 0, 0, DateTimeKind.Utc);
    private static readonly int[] RedsAfter = [RedCap, Blue];
    private static readonly int[] BluesAfter = [Red, BlueCap];
    private static readonly int[] BluesBefore = [BlueCap, Blue];
    private static readonly int[] BothLeft = [Red, Blue];
    private static readonly int[] OwnTeamFirst = [Reds, Blues];
    private static readonly string?[] NotesNewestFirst = ["Not now", null];

    private readonly IDatabaseLocks _locks = Substitute.For<IDatabaseLocks>();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(Now));
    private TradeService _service = null!;

    [SetUp]
    public async Task SetUp()
    {
        _service = new TradeService(Context, _locks, _time);
        Context.Seasons.Add(Season.Seed(seasonName: "Winter", seasonID: SeasonID).WithDates(Now.AddDays(-30), Now.AddDays(-20), Now.AddDays(-15), Now.AddDays(-10), Now.AddDays(30)));
        foreach (var (id, name) in new[] { (RedCap, "RedCap"), (Red, "Red"), (BlueCap, "BlueCap"), (Blue, "Blue"), (Staff, "Staff") })
            Context.Users.Add(User.Seed(userName: name.ToLowerInvariant(), displayName: name, id: id));
        await Context.SaveChangesAsync();
        await AddTeam("Reds", Reds, RedCap, Red);
        await AddTeam("Blues", Blues, BlueCap, Blue);
        Context.ChangeTracker.Clear();
    }

    private async Task AddTeam(string name, int teamID, int captain, int player)
    {
        var team = Team.Drafted(SeasonID, name, captain, 1);
        team.TeamID = teamID;
        team.Draft(player);
        Context.Teams.Add(team);
        await Context.SaveChangesAsync();
        team.SetCaptain(captain);
        await Context.SaveChangesAsync();
    }

    private Task<int> Offer(int player = Red, int other = Blue, int by = RedCap)
        => _service.OfferAsync(SeasonID, new OfferTradeDto { PlayerUserID = player, OtherPlayerUserID = other }, by);

    private async Task<int> Accepted()
    {
        var id = await Offer();
        await _service.AnswerAsync(id, true, BlueCap);
        Context.ChangeTracker.Clear();
        return id;
    }

    private static DecideTradeDto Approval(string? notes = null) => new() { Approve = true, Notes = notes };

    private static async Task<(int, string)> Refused(Func<Task> action)
    {
        var refusal = (await Assert.ThrowsAsync<TradeRefusedException>(() => action()))!;
        return (refusal.Status, refusal.Message);
    }

    private Task<Trade> Saved(int id) => Context.Trades.AsNoTracking().SingleAsync(t => t.TradeID == id);

    private Task<List<int>> Roster(int teamID) => Context.Set<TeamPlayer>().AsNoTracking().Where(p => p.TeamID == teamID).OrderBy(p => p.UserID).Select(p => p.UserID).ToListAsync();

    private async Task AddMatch(bool bracket, bool played)
    {
        var match = SeasonMatch.Seed(SeasonID, Reds, Blues, bracketMatch: bracket ? MatchBracketInfo.Seed(roundNumber: 1, matchNumber: 1, homeTeamSeedNumber: 1, awayTeamSeedNumber: 2) : null);
        if (played)
            match.WonBy(SeasonMatchSide.Home);
        Context.SeasonMatches.Add(match);
        await Context.SaveChangesAsync();
        Context.ChangeTracker.Clear();
    }

    [Test]
    public async Task AnAcceptedTrade_Approved_SwapsThePlayers_UnderTheSeasonsLock()
    {
        var id = await Accepted();

        await _service.DecideAsync(id, Approval("Fine"), Staff);

        var trade = await Saved(id);
        using (Assert.EnterMultipleScope())
        {
            Assert.That((trade.Status, trade.DecidedByUserID, trade.StaffNotes), Is.EqualTo((TradeStatus.Approved, (int?)Staff, "Fine")));
            Assert.That(await Roster(Reds), Is.EqualTo(RedsAfter));
            Assert.That(await Roster(Blues), Is.EqualTo(BluesAfter));
            Assert.That(await Context.Set<FormerTeamPlayer>().AsNoTracking().OrderBy(p => p.TeamID).Select(p => p.UserID).ToListAsync(), Is.EqualTo(BothLeft));
            Assert.That(await Refused(() => _service.DecideAsync(id, Approval(), Staff)),
                Is.EqualTo((StatusCodes.Status409Conflict, "This trade was already answered, withdrawn or decided.")));
        }
        await _locks.Received(4).LockSeasonRowAsync(SeasonID, Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task EachStep_IsRefused_WithItsReasonAndStatus()
    {
        var id = await Offer();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(await Refused(() => Offer(by: Red)), Is.EqualTo((StatusCodes.Status403Forbidden, TradeService.NotYourTeam)));
            Assert.That(await Refused(() => Offer(other: Staff)), Is.EqualTo((StatusCodes.Status400BadRequest, "The player you want is on no team of this season.")));
            Assert.That(await Refused(() => Offer(player: RedCap)), Is.EqualTo((StatusCodes.Status400BadRequest, "A captain can't be traded: the player offered from Reds is its captain.")));
            Assert.That(await Refused(() => Offer()), Is.EqualTo((StatusCodes.Status409Conflict, TradeService.AlreadyOffered)));
            Assert.That(await Refused(() => Offer(Blue, Red, BlueCap)), Is.EqualTo((StatusCodes.Status409Conflict, TradeService.AlreadyOffered)), "the other way round");
            Assert.That(await Refused(() => _service.OfferAsync(99, new OfferTradeDto { PlayerUserID = Red, OtherPlayerUserID = Blue }, RedCap)), Is.EqualTo((StatusCodes.Status404NotFound, "There is no such season.")));
            Assert.That(await Refused(() => _service.AnswerAsync(id, true, RedCap)), Is.EqualTo((StatusCodes.Status403Forbidden, TradeService.NotYourAnswer)));
            Assert.That(await Refused(() => _service.WithdrawAsync(id, BlueCap)), Is.EqualTo((StatusCodes.Status403Forbidden, TradeService.NotYourOffer)));
            Assert.That(await Refused(() => _service.DecideAsync(id, Approval(), Staff)), Is.EqualTo((StatusCodes.Status409Conflict, TradeService.NotAccepted)));
            Assert.That(await Refused(() => _service.WithdrawAsync(99, RedCap)), Is.EqualTo((StatusCodes.Status404NotFound, TradeService.NoSuchTrade)));
        }
    }

    [Test]
    public async Task AStaffMembersOwnTrade_IsAnothersToDecide()
    {
        var id = await Accepted();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(await Refused(() => _service.DecideAsync(id, Approval(), BlueCap)), Is.EqualTo((StatusCodes.Status403Forbidden, TradeService.OwnTrade)));
            Assert.That((await _service.ListWaitingAsync(BlueCap)).Single().CanDecide, Is.False);
            Assert.That((await _service.ListWaitingAsync(Staff)).Single().CanDecide, Is.True);
            Assert.That((await _service.ListAsync(SeasonID, new TradeViewer(BlueCap, false))).Single().CanDecide, Is.False, "not staff");
        }
    }

    [Test]
    public async Task ThePlayersAreFree_OnceATradeIsWithdrawn()
    {
        var id = await Offer();
        await _service.WithdrawAsync(id, RedCap);

        Assert.That(await Offer(), Is.Not.EqualTo(id));
    }

    [Test]
    public async Task APlayerWhoLeftSince_StopsTheApproval_AndTheListSaysWhy()
    {
        var id = await Accepted();
        var reds = await Context.Teams.Include(t => t.TeamPlayers).SingleAsync(t => t.TeamID == Reds);
        reds.Leave(Red, RosterLeave.QuitSeasonEarly, Now);
        await Context.SaveChangesAsync();
        Context.ChangeTracker.Clear();
        const string why = "The player offered from Reds is no longer on that team.";

        using (Assert.EnterMultipleScope())
        {
            Assert.That((await _service.ListWaitingAsync(Staff)).Single().WhyNotPossible, Is.EqualTo(why));
            Assert.That(await Refused(() => _service.DecideAsync(id, Approval(), Staff)), Is.EqualTo((StatusCodes.Status400BadRequest, why)));
            Assert.That((await Saved(id)).Status, Is.EqualTo(TradeStatus.Accepted));
            Assert.That(await Roster(Blues), Is.EqualTo(BluesBefore), "nothing moved");
        }
    }

    [Test]
    public async Task Trades_CloseOnceTheMatchesReachThePlayoffs()
    {
        async Task<string?> Closed() => (await _service.TeamAsync(Reds, new TradeViewer(RedCap, false)))!.WhyClosed;
        await AddMatch(bracket: false, played: false);
        var regular = await Closed();
        await AddMatch(bracket: true, played: false);
        var bracketMade = await Closed();
        await AddMatch(bracket: true, played: true);
        var bracketPlayed = await Closed();

        using (Assert.EnterMultipleScope())
        {
            Assert.That((regular, bracketMade), Is.EqualTo(((string?)null, (string?)null)), "a regular match is left, and none of the bracket's is played");
            Assert.That(bracketPlayed, Is.EqualTo(Trade.PlayoffsStarted), "a bracket match is played");
            Assert.That(await Refused(() => Offer()), Is.EqualTo((StatusCodes.Status400BadRequest, Trade.PlayoffsStarted)));
            Assert.That((await new Commissioner.SeasonDashboardService(Context, _time).GetAsync(SeasonID))!.Stage, Is.EqualTo(Commissioner.SeasonStage.Playoffs), "the dashboard's stage is the same rule");
        }
    }

    [Test]
    public async Task Trades_CloseWithTheLastRegularMatch_OnceThereIsABracket()
    {
        await AddMatch(bracket: false, played: true);
        var before = await _service.TeamAsync(Reds, TradeViewer.Staff);
        await AddMatch(bracket: true, played: false);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(before!.WhyClosed, Is.Null);
            Assert.That((await _service.TeamAsync(Reds, TradeViewer.Staff))!.WhyClosed, Is.EqualTo(Trade.PlayoffsStarted), "no regular match is left");
        }
    }

    [Test]
    public async Task AnOffer_IsTheTwoCaptainsAndStaffs_AnApprovedTradeAnyones()
    {
        var id = await Offer();
        async Task<int> Seen(TradeViewer viewer) => (await _service.ListAsync(SeasonID, viewer)).Count;
        var open = (await Seen(new(null, false)), await Seen(new(Red, false)), await Seen(new(RedCap, false)), await Seen(new(BlueCap, false)), await Seen(TradeViewer.Staff));
        var toRed = (await _service.ListOpenOfAsync(RedCap)).Single();
        var toBlue = (await _service.ListOpenOfAsync(BlueCap)).Single();
        await _service.AnswerAsync(id, true, BlueCap);
        await _service.DecideAsync(id, Approval("For the captains"), Staff);
        Context.ChangeTracker.Clear();
        var anyones = (await _service.ListAsync(SeasonID, new TradeViewer(null, false))).Single();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(open, Is.EqualTo((0, 0, 1, 1, 1)), "not its players'");
            Assert.That((toRed.CanWithdraw, toRed.CanAnswer), Is.EqualTo((true, false)));
            Assert.That((toBlue.CanWithdraw, toBlue.CanAnswer), Is.EqualTo((false, true)));
            Assert.That((anyones.Team.TeamName, anyones.Team.Player, anyones.OtherTeam.TeamName, anyones.OtherTeam.Player), Is.EqualTo(("Reds", "Red", "Blues", "Blue")));
            Assert.That((anyones.Status, anyones.StaffNotes, anyones.WhyNotPossible), Is.EqualTo((TradeStatus.Approved, (string?)null, (string?)null)), "the notes are the captains'");
            Assert.That((await _service.ListAsync(SeasonID, new TradeViewer(BlueCap, false))).Single().StaffNotes, Is.EqualTo("For the captains"));
        }
    }

    [Test]
    public async Task ACaptain_IsGivenWhoCanBeTraded_NeverACaptain()
    {
        var captain = (await _service.TeamAsync(Reds, new TradeViewer(RedCap, false)))!;
        var player = (await _service.TeamAsync(Reds, new TradeViewer(Red, false)))!;
        var seasons = await _service.TradableForAsync(RedCap);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(captain.IsCaptain, Is.True);
            Assert.That(captain.Teams.Select(t => (t.TeamName, string.Join(",", t.Players.Select(p => p.Name)))), Is.EqualTo(new[] { ("Reds", "Red"), ("Blues", "Blue") }));
            Assert.That((player.IsCaptain, player.Teams.Count), Is.EqualTo((false, 0)));
            Assert.That(seasons.Single().Teams.Select(t => t.TeamID), Is.EqualTo(OwnTeamFirst));
            Assert.That(await _service.TradableForAsync(Red), Is.Empty);
            Assert.That(await _service.TeamAsync(99, TradeViewer.Staff), Is.Null);
        }
    }

    [Test]
    public async Task ATeamTheDraftTakesApart_TakesItsTradesWithIt()
    {
        await Offer();
        Context.ChangeTracker.Clear();
        var trade = await Context.Trades.SingleAsync();

        await new TeamService(Context, _locks, _time).RemoveCaptain(new RemoveCaptainDto { SeasonID = SeasonID, PersonID = BlueCap });

        using (Assert.EnterMultipleScope())
        {
            Assert.That(await Context.Teams.AnyAsync(t => t.TeamID == Blues), Is.False);
            Assert.That(await Context.Trades.AnyAsync(), Is.False);
            Assert.That(((IHasDomainEvents)trade).DomainEvents.OfType<TradeRemoved>().Count(), Is.EqualTo(1), "so its lists update and its post ends");
        }
    }

    // The review's findings (#902)

    [Test]
    public async Task Trades_CloseOnceABracketMatchHasAGame_BeforeAnyResult()
    {
        await AddMatch(bracket: false, played: false);
        await AddMatch(bracket: true, played: false);
        var bracketMatch = await Context.SeasonMatches.SingleAsync(m => m.BracketMatch != null);
        bracketMatch.AddGame(Domain.Archive.RecordedGame.Seed("playoffs/1", seasonID: SeasonID), 1);
        await Context.SaveChangesAsync();
        Context.ChangeTracker.Clear();

        Assert.That((await _service.TeamAsync(Reds, TradeViewer.Staff))!.WhyClosed, Is.EqualTo(Trade.PlayoffsStarted), "1-0 in a playoff series, a regular match never played");
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task Trades_CloseOnceABracketMatchIsPlayed_BeforeTheSeasonsStartDate(bool decided)
    {
        // Only a bracket, whose first match is played the evening before the season's start date; the draft is over by then
        var season = await Context.Seasons.SingleAsync();
        season.ScheduleSeeded(Now.AddDays(-30), Now.AddDays(-20), Now.AddDays(-15), Now.AddHours(12), Now.AddDays(30));
        season.LockCaptains(true);
        await AddMatch(bracket: true, played: false);
        var made = (await _service.TeamAsync(Reds, TradeViewer.Staff))!.WhyClosed;
        var id = await Accepted();
        var match = await Context.SeasonMatches.SingleAsync();
        if (decided)
            match.WonBy(SeasonMatchSide.Home);
        else
            match.AddGame(Domain.Archive.RecordedGame.Seed("playoffs/1", seasonID: SeasonID), 1);
        await Context.SaveChangesAsync();
        Context.ChangeTracker.Clear();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(made, Is.Null, "a bracket only made isn't its playoffs yet");
            Assert.That((await _service.TeamAsync(Reds, TradeViewer.Staff))!.WhyClosed, Is.EqualTo(Trade.PlayoffsStarted));
            Assert.That(await Refused(() => _service.DecideAsync(id, Approval(), Staff)), Is.EqualTo((StatusCodes.Status400BadRequest, Trade.PlayoffsStarted)));
        }
    }

    /// <summary>The Greens, whose captain is <see cref="Staff"/>.</summary>
    private const int Greens = 30, Green = 8;

    private async Task AddGreens()
    {
        Context.Users.Add(User.Seed(userName: "green", displayName: "Green", id: Green));
        await Context.SaveChangesAsync();
        await AddTeam("Greens", Greens, Staff, Green);
        Context.ChangeTracker.Clear();
    }

    [Test]
    public async Task AnOfferThatCantHappenAnyMore_BlocksNoOtherTeams()
    {
        await AddGreens();
        await Offer();
        // Red is on the Greens now: the Reds' offer of them is dead, and the Greens' captain can't even see it
        var teams = await Context.Teams.Include(t => t.TeamPlayers).ToListAsync();
        teams.Single(t => t.TeamID == Reds).Leave(Red, RosterLeave.Traded, Now);
        teams.Single(t => t.TeamID == Greens).Join(Red, RosterJoin.Traded, Now);
        await Context.SaveChangesAsync();
        Context.ChangeTracker.Clear();

        Assert.That(async () => await Offer(by: Staff), Throws.Nothing);
    }

    [Test]
    public async Task NotesTooLong_AreRefused_AndTheTradeStillWaits()
    {
        var id = await Accepted();

        var refused = await Refused(() => _service.DecideAsync(id, Approval(new string('x', Trade.NotesMaxLength + 1)), Staff));

        Context.ChangeTracker.Clear();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(refused, Is.EqualTo((StatusCodes.Status400BadRequest, "Notes are at most 1000 characters.")));
            Assert.That((await Saved(id)).Status, Is.EqualTo(TradeStatus.Accepted));
        }
    }

    [Test]
    public async Task Trades_OpenOnceTheDraftIsOver()
    {
        async Task<string?> Closed() => (await _service.TeamAsync(Reds, new TradeViewer(RedCap, false)))!.WhyClosed;
        // The draft has started, the season not yet; everyone signed up is on a team but one
        var season = await Context.Seasons.SingleAsync();
        season.ScheduleSeeded(Now.AddDays(-30), Now.AddDays(-20), Now.AddDays(-1), Now.AddDays(5), Now.AddDays(60));
        season.LockCaptains(true);
        foreach (var user in new[] { Red, Blue, Staff })
            Context.SeasonSignups.Add(SeasonSignup.Seed(SeasonID, user));
        await Context.SaveChangesAsync();
        Context.ChangeTracker.Clear();
        var drafting = await Closed();
        var refused = await Refused(() => Offer());
        (await Context.Teams.Include(t => t.TeamPlayers).SingleAsync(t => t.TeamID == Reds)).Draft(Staff);
        await Context.SaveChangesAsync();
        Context.ChangeTracker.Clear();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(drafting, Is.EqualTo(Trade.DraftNotOver));
            Assert.That(refused, Is.EqualTo((StatusCodes.Status400BadRequest, drafting)));
            Assert.That(await Closed(), Is.Null, "the last pick is made");
        }
    }

    [Test]
    public async Task OnceTheSeasonStarts_TradesAreOpen_ThoughSomeoneIsUnpicked_AndAnApprovedOneClosesTheDraftBoard()
    {
        Context.SeasonSignups.Add(SeasonSignup.Seed(SeasonID, Staff));
        await Context.SaveChangesAsync();
        Context.ChangeTracker.Clear();

        var id = await Accepted();
        var before = await RosterRules.DraftIsOverAsync(Context, SeasonID, Now);
        await _service.DecideAsync(id, Approval(), Staff);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(before, Is.False, "the draft goes on");
            Assert.That((await Saved(id)).Status, Is.EqualTo(TradeStatus.Approved));
            Assert.That(await RosterRules.DraftIsOverAsync(Context, SeasonID, Now), Is.True, "a trade is a roster change");
        }
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task ANewCaptain_ClosesTheTeamsOpenTrades_AsBothCaptainsNoLongerAgree(bool accepted)
    {
        var id = accepted ? await Accepted() : await Offer();
        Context.ChangeTracker.Clear();

        await new RosterService(Context, _locks, _time).ChangeCaptainAsync(Blues, Blue);

        Context.ChangeTracker.Clear();
        using (Assert.EnterMultipleScope())
        {
            Assert.That((await Saved(id)).Status, Is.EqualTo(TradeStatus.CaptainChanged));
            Assert.That((await _service.ListAsync(SeasonID, new TradeViewer(RedCap, false))).Single().DecidedAt, Is.EqualTo((DateTime?)Now), "who offered it sees it");
            Assert.That(await _service.ListAsync(SeasonID, new TradeViewer(BlueCap, false)), Has.Count.EqualTo(accepted ? 1 : 0), "who accepted it too, not one only asked");
            Assert.That(await _service.ListAsync(SeasonID, new TradeViewer(Blue, false)), Is.Empty, "the new captain had no part in it");
        }
    }

    [Test]
    public async Task ATeamsNextCaptain_SeesNoneOfTheTradesOfTheOneBefore_NorStaffsNotes()
    {
        await _service.AnswerAsync(await Offer(), false, BlueCap);
        var rejected = await Accepted();
        await _service.DecideAsync(rejected, new DecideTradeDto { Approve = false, Notes = "Not now" }, Staff);
        Context.ChangeTracker.Clear();

        // The player the Reds offered is their captain now
        await new RosterService(Context, _locks, _time).ChangeCaptainAsync(Reds, Red);
        Context.ChangeTracker.Clear();

        var offerer = await _service.ListAsync(SeasonID, new TradeViewer(RedCap, false));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(await _service.ListAsync(SeasonID, new TradeViewer(Red, false)), Is.Empty);
            Assert.That((await _service.TeamAsync(Reds, new TradeViewer(Red, false)))!.Trades, Is.Empty, "nor on the team page");
            Assert.That(offerer.Select(t => t.StaffNotes), Is.EqualTo(NotesNewestFirst), "who offered them still sees them");
            Assert.That((await _service.ListAsync(SeasonID, new TradeViewer(BlueCap, false))).Select(t => t.StaffNotes), Is.EqualTo(NotesNewestFirst));
        }
    }

    [Test]
    public async Task AnApprovedTrade_IsAnyones_ButStaffsNotesAreForTheCaptainsWhoMadeIt()
    {
        var id = await Accepted();
        await _service.DecideAsync(id, Approval("Fine"), Staff);
        Context.ChangeTracker.Clear();
        // Blue, traded to the Reds, is their captain now
        await new RosterService(Context, _locks, _time).ChangeCaptainAsync(Reds, Blue);
        Context.ChangeTracker.Clear();

        async Task<string?> NotesFor(int? userID) => (await _service.ListAsync(SeasonID, new TradeViewer(userID, false))).Single().StaffNotes;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(await NotesFor(null), Is.Null);
            Assert.That(await NotesFor(Blue), Is.Null, "a captain since");
            Assert.That((await NotesFor(RedCap), await NotesFor(BlueCap)), Is.EqualTo(("Fine", "Fine")));
        }
    }

    [Test]
    public async Task InAChat_ARefusedTradeSaysWhy()
    {
        await using var services = new ServiceCollection().AddSingleton(_service).BuildServiceProvider();
        var tools = GrifTools.AIFunctions(services.GetRequiredService<IServiceScopeFactory>(), new ToolCaller(Red, [SiteRoles.Player]),
            GrifTools.PrivateChat, approveChanges: false).Cast<AIFunction>().ToList();

        var answer = await tools.Single(t => t.Name == "offer_trade").InvokeAsync(new AIFunctionArguments
        {
            ["seasonID"] = SeasonID,
            ["playerUserID"] = Red,
            ["otherPlayerUserID"] = Blue,
        });

        using (Assert.EnterMultipleScope())
        {
            Assert.That(answer?.ToString(), Is.EqualTo($"Refused: {TradeService.NotYourTeam}"));
            Assert.That(tools.Select(t => t.Name), Does.Contain("get_team_trades"), "how a chat finds a trade's ID, and the players'");
        }
    }

    [Test]
    public async Task TheCaptainsTools_SayWhyAnAnswerOrAWithdrawalIsRefused()
    {
        var id = await Offer();
        CaptainTools Tools(int userID) => new(new ToolCaller(userID, [SiteRoles.Player]), _service);
        static async Task<string> Why(Func<Task> tool) => (await Assert.ThrowsAsync<ToolException>(() => tool()))!.Message;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(await Why(() => Tools(RedCap).AnswerTrade(id, accept: true)), Is.EqualTo(TradeService.NotYourAnswer));
            Assert.That(await Why(() => Tools(BlueCap).WithdrawTrade(id)), Is.EqualTo(TradeService.NotYourOffer));
            Assert.That(await Why(() => Tools(BlueCap).AnswerTrade(999, accept: false)), Is.EqualTo(TradeService.NoSuchTrade));
            Assert.That((await Saved(id)).Status, Is.EqualTo(TradeStatus.Offered));
        }
    }

    [Test]
    public async Task AMergedUsersTrades_AreTheKeptUsers()
    {
        var id = await Offer();
        Context.ChangeTracker.Clear();

        await new UserMergeService(Context, Substitute.For<ICurrentUserService>()).Merge(Staff, Red);

        Context.ChangeTracker.Clear();
        using (Assert.EnterMultipleScope())
        {
            Assert.That((await Saved(id)).PlayerUserID, Is.EqualTo(Staff));
            Assert.That((await _service.ListOpenOfAsync(RedCap)).Single().WhyNotPossible, Is.Null, "still the Reds' player");
        }
    }

    [Test]
    public async Task TheAgentsTools_OfferAnswerWithdrawAndList_AsTheCaller()
    {
        ToolCaller Caller(int userID) => new(userID, [SiteRoles.Player]);
        var visibility = new SeasonVisibility(Context, _time);
        TradeTools Reads(ToolCaller caller) => new(caller, _service, new SeasonService(Context, new SeasonStatsService(Context), visibility, _time), visibility);

        var offered = await new CaptainTools(Caller(RedCap), _service).OfferTrade(SeasonID, Red, Blue);
        var id = (await Context.Trades.SingleAsync()).TradeID;
        var inPublic = await Reads(Caller(RedCap) with { InPublic = true }).ListSeasonTrades();
        var alone = await Reads(Caller(RedCap)).ListSeasonTrades(SeasonID);
        var answered = await new CaptainTools(Caller(BlueCap), _service).AnswerTrade(id, accept: true);
        var withdrawn = await new CaptainTools(Caller(RedCap), _service).WithdrawTrade(id);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(offered, Is.EqualTo($"Trade {id} is offered: the other captain answers it next."));
            Assert.That((inPublic.Count, alone.Count), Is.EqualTo((0, 1)), "an offer isn't told in a channel");
            Assert.That(answered, Is.EqualTo("Accepted: a commissioner decides it next."));
            Assert.That(withdrawn, Is.EqualTo("Withdrawn."));
            Assert.That((await Reads(Caller(RedCap)).GetTeamTrades(Reds)).IsCaptain, Is.True);
            Assert.That(async () => await Reads(Caller(RedCap)).GetTeamTrades(99), Throws.TypeOf<ToolException>());
            Assert.That(async () => await new CaptainTools(ToolCaller.Anonymous, _service).WithdrawTrade(id), Throws.TypeOf<ToolException>());
        }
    }
}
