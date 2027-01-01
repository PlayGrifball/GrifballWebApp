using System.Security.Claims;
using GrifballWebApp.Application.DomainEvents;
using GrifballWebApp.Domain.LateLeague;
using GrifballWebApp.Domain.League;
using GrifballWebApp.Domain.Players;
using GrifballWebApp.Domain.Shared;
using GrifballWebApp.Infrastructure.Audit;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace GrifballWebApp.Infrastructure.Test;

/// <summary>
/// The staff audit log as the app writes it: a change committed by a commissioner or sysadmin adds an entry in its own
/// transaction (through the real domain events interceptor on a SQLite database); a player's, and one with no user, add none;
/// one entry for each action and subject of a commit; and every event the log keeps has its writer.
/// </summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class StaffActionLogTests : SqliteContextFixture
{
    private static readonly DateTime Now = new(2026, 12, 2, 18, 30, 0, DateTimeKind.Utc);

    private readonly Who _who = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(Now));

    /// <summary>With the app's domain events, and <see cref="_who"/> as the current user.</summary>
    protected override GrifballContext CreateContext() =>
        new(new DbContextOptionsBuilder<GrifballContext>().UseGrifballDatabase(DatabaseProvider.Sqlite, ConnectionString)
            .AddInterceptors(AppDomainEvents.Interceptor(() => Context, _who)).Options);

    private sealed class Who : ICurrentUserService
    {
        public int? Id { get; set; }
        public int Asked { get; private set; }
        public void SetCurrentUserIdFromClaims(ClaimsPrincipal? user) { }
        public void SetCurrentUserId(int userId) => Id = userId;
        public int? GetCurrentUserId()
        {
            Asked++;
            return Id;
        }
    }

    private async Task<User> AddUser(string name, string? role = null)
    {
        var user = User.Seed(userName: name, displayName: name);
        Context.Users.Add(user);
        await Context.SaveChangesAsync();
        if (role is not null)
        {
            var roleRow = await Context.Roles.SingleAsync(r => r.Name == role);
            Context.UserRoles.Add(new UserRole { UserId = user.Id, RoleId = roleRow.Id });
            await Context.SaveChangesAsync();
        }
        return user;
    }

    private async Task<Season> AddSeason(string name)
    {
        var season = Season.Seed(seasonName: name);
        Context.Seasons.Add(season);
        await Context.SaveChangesAsync();
        return season;
    }

    private static void Edit(Season season, string name) => season.Edit(name, season.LeagueID, season.GameVersionID, null!, season.Format);

    private Task<List<StaffAction>> Logged() => Context.StaffActions.AsNoTracking().OrderBy(a => a.StaffActionID).ToListAsync();

    [Test]
    public async Task ABidDraftsStaffChanges_AreLogged_ACaptainsOwnBidIsNot()
    {
        var staff = await AddUser("Staff", "Commissioner");
        var player = await AddUser("Ace");
        var season = await AddSeason("Winter");
        foreach (var user in new[] { staff, player })
            Context.SeasonSignups.Add(SeasonSignup.Seed(season.SeasonID, user.Id));
        await Context.SaveChangesAsync();
        var locks = new ContextDatabaseLocks(Context);
        var bids = new GrifballWebApp.Application.Draft.BidDraftService(Context, locks);
        var teams = new GrifballWebApp.Application.Teams.TeamService(Context, locks);
        var id = season.SeasonID;
        _who.Id = staff.Id;
        await bids.SetSettingsAsync(id, new GrifballWebApp.Application.Draft.DraftSettingsDto { DraftType = DraftType.Bid, Budget = 500 });
        await teams.AddCaptain(new GrifballWebApp.Application.Teams.CaptainPlacementDto { SeasonID = id, PersonID = staff.Id, OrderNumber = 1 }, resortOnly: false);
        await bids.SetValuesAsync(id, [new GrifballWebApp.Application.Draft.PlayerValueDto { PersonID = player.Id, Value = 50 }]);
        await bids.SetMoneyAsync(id, [new GrifballWebApp.Application.Draft.TeamMoneyDto { TeamID = (await Context.Teams.SingleAsync()).TeamID, Money = 380 }]);
        await teams.LockCaptains(id, @lock: true);
        // Their own team's: a captain's bid, not a staff action
        await bids.BidAsync(id, new GrifballWebApp.Application.Draft.PlaceBidDto { PersonID = player.Id, Amount = 60 }, staff.Id);
        await bids.RemoveBidAsync(id, player.Id);
        await bids.EndBiddingAsync(id, ended: true);

        var actions = (await Logged()).Select(a => a.Action).ToList();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(actions, Is.SupersetOf(new List<string> { "Bid draft changed", "Player value changed", "Team money changed", "Bid taken away", "Bidding ended or opened" }));
            Assert.That(actions, Has.None.EqualTo("Bid placed for a captain"));
        }
    }

    [Test]
    public async Task ASale_IsNoOnesStaffAction_WhoeverItWaitedFor()
    {
        var staff = await AddUser("Staff", "Commissioner");
        var captain = await AddUser("Cap");
        var player = await AddUser("Ace");
        var id = (await AddSeason("Winter")).SeasonID;
        foreach (var user in new[] { captain, player })
            Context.SeasonSignups.Add(SeasonSignup.Seed(id, user.Id));
        await Context.SaveChangesAsync();
        var locks = new ContextDatabaseLocks(Context);
        var bids = new GrifballWebApp.Application.Draft.BidDraftService(Context, locks, _time);
        var teams = new GrifballWebApp.Application.Teams.TeamService(Context, locks, _time);
        await bids.SetSettingsAsync(id, new GrifballWebApp.Application.Draft.DraftSettingsDto { DraftType = DraftType.Bid });
        await teams.AddCaptain(new GrifballWebApp.Application.Teams.CaptainPlacementDto { SeasonID = id, PersonID = captain.Id, OrderNumber = 1 }, resortOnly: false);
        await teams.LockCaptains(id, @lock: true);
        await bids.BidAsync(id, new GrifballWebApp.Application.Draft.PlaceBidDto { PersonID = player.Id, Amount = 60 }, captain.Id);
        _time.Advance(TimeSpan.FromMinutes(5));
        _who.Id = staff.Id;

        // Sells the last player first, which ends the bidding: neither is the staff member's doing
        await teams.LockCaptains(id, @lock: false);

        var actions = (await Logged()).ConvertAll(a => a.Action);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(await Context.Teams.SelectMany(t => t.TeamPlayers).CountAsync(p => p.WinningBid == 60), Is.EqualTo(1));
            Assert.That(actions, Has.Count.EqualTo(1));
            Assert.That(actions, Has.None.EqualTo("Player drafted").And.None.EqualTo("Bidding ended or opened"));
        }
    }

    [TestCase("Commissioner")]
    [TestCase("Sysadmin")]
    public async Task AStaffMembersChange_IsLogged_WithWhoWhenWhatAndWhere(string role)
    {
        var staff = await AddUser("staffer", role);
        var season = await AddSeason("Winter");
        _who.Id = staff.Id;

        Edit(season, "Winter 2026");
        await Context.SaveChangesAsync();

        var entry = (await Logged()).Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That((entry.ActorUserID, entry.Action, entry.Summary, entry.Link), Is.EqualTo((staff.Id, "Season edited", "Winter 2026", $"/season/{season.SeasonID}")));
            Assert.That(entry.OccurredAt, Is.EqualTo(DateTime.UtcNow).Within(TimeSpan.FromMinutes(5)), "When it was committed (UTC)");
            Assert.That(entry.OccurredAt.Kind, Is.Not.EqualTo(DateTimeKind.Local));
        }
    }

    [TestCase("Player")]
    [TestCase("Writer")]
    [TestCase(null)]
    public async Task APlayersChange_IsNotLogged(string? role)
    {
        var player = await AddUser("player", role);
        var season = await AddSeason("Winter");
        _who.Id = player.Id;

        Edit(season, "Winter 2026");
        await Context.SaveChangesAsync();

        Assert.That(await Logged(), Is.Empty);
    }

    [Test]
    public async Task AChangeWithNoCurrentUser_IsNotLogged()
    {
        var season = await AddSeason("Winter");
        _who.Id = null;

        Edit(season, "Winter 2026");
        await Context.SaveChangesAsync();

        Assert.That(await Logged(), Is.Empty);
    }

    [Test]
    public async Task TheEntry_CommitsWithTheChange_AndNeverWithoutIt()
    {
        var staff = await AddUser("staffer", "Commissioner");
        var season = await AddSeason("Winter");
        _who.Id = staff.Id;
        await using var transaction = await Context.Database.BeginTransactionAsync();

        Edit(season, "Winter 2026");
        await Context.SaveChangesAsync();
        await transaction.RollbackAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(await Logged(), Is.Empty, "Rolled back with it");
            Assert.That(await Context.Seasons.AsNoTracking().Select(s => s.SeasonName).SingleAsync(), Is.EqualTo("Winter"));
        }
    }

    [Test]
    public async Task OneCommit_WritesOneEntryForEachActionAndSubject()
    {
        var staff = await AddUser("staffer", "Commissioner");
        var winter = await AddSeason("Winter");
        var spring = await AddSeason("Spring");
        _who.Id = staff.Id;

        Edit(winter, "Winter A");
        Edit(winter, "Winter B");
        Edit(spring, "Spring A");
        winter.Announce(Now, Now);
        await Context.SaveChangesAsync();

        var entries = await Logged();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(entries.Select(a => (a.Action, a.Link)), Is.EquivalentTo(new[]
            {
                ("Season edited", $"/season/{winter.SeasonID}"), ("Season edited", $"/season/{spring.SeasonID}"), ("Season announced", $"/season/{winter.SeasonID}"),
            }), "The winter edit once, though made twice");
            Assert.That(entries.Single(a => a.Link == $"/season/{winter.SeasonID}" && a.Action == "Season edited").Summary, Is.EqualTo("Winter B"), "The season as it was committed");
        }
    }

    [Test]
    public async Task TheSameChangeInAnotherCommit_IsLoggedAgain()
    {
        var staff = await AddUser("staffer", "Commissioner");
        var season = await AddSeason("Winter");
        _who.Id = staff.Id;

        Edit(season, "Winter A");
        await Context.SaveChangesAsync();
        Edit(season, "Winter B");
        await Context.SaveChangesAsync();

        Assert.That((await Logged()).Select(a => a.Summary), Is.EqualTo(new List<string> { "Winter A", "Winter B" }));
    }

    [Test]
    public async Task TheCurrentUser_IsAskedOnceACommit_NotOnceAnEvent()
    {
        var staff = await AddUser("staffer", "Commissioner");
        var winter = await AddSeason("Winter");
        var spring = await AddSeason("Spring");
        _who.Id = staff.Id;
        var asked = _who.Asked;

        Edit(winter, "Winter A");
        Edit(spring, "Spring A");
        winter.Announce(Now, Now);
        await Context.SaveChangesAsync();

        Assert.That(_who.Asked - asked, Is.EqualTo(1));
    }

    [Test]
    public async Task ATeamFormed_AndItsCaptainNamed_AreLoggedWithTheTeamsPage()
    {
        var staff = await AddUser("staffer", "Sysadmin");
        var captain = await AddUser("captain");
        var season = await AddSeason("Winter");
        _who.Id = staff.Id;
        var team = Team.Drafted(season.SeasonID, "Alpha", captain.Id, 1);
        Context.Teams.Add(team);
        await Context.SaveChangesAsync();
        team.SetCaptain(captain.Id);
        await Context.SaveChangesAsync();

        var entries = await Logged();
        var page = $"/season/{season.SeasonID}/team/{team.TeamID}";
        using (Assert.EnterMultipleScope())
        {
            Assert.That(entries.Select(a => (a.Action, a.Summary, a.Link)), Is.EqualTo(new[]
            {
                ("Team formed", "Alpha", page), ("Team captain changed", $"Alpha: captain is User #{captain.Id}", page),
            }));
        }
    }

    [Test]
    public async Task AUserChangedByAStaffMember_IsLogged_WithTheirProfile()
    {
        var staff = await AddUser("staffer", "Commissioner");
        var other = await AddUser("other");
        _who.Id = staff.Id;
        var user = await Context.Users.SingleAsync(u => u.Id == other.Id);

        user.Rename("New Name");
        await Context.SaveChangesAsync();

        var entry = (await Logged()).Single();
        Assert.That((entry.Action, entry.Summary, entry.Link), Is.EqualTo(("User changed", "New Name", $"/profile/{other.Id}")));
    }

    [Test]
    public async Task AUserChangedByThemselves_IsNotLogged_EvenWhenTheyAreStaff()
    {
        var staff = await AddUser("staffer", "Commissioner");
        _who.Id = staff.Id;
        var user = await Context.Users.SingleAsync(u => u.Id == staff.Id);

        user.Rename("My New Name");
        await Context.SaveChangesAsync();

        Assert.That(await Logged(), Is.Empty);
    }

    private StaffActionLog Log(int? actor, ICurrentUserService? who = null)
    {
        _who.Id = actor;
        return new StaffActionLog(Context, who ?? _who, _time);
    }

    [Test]
    public async Task AUserChange_ANamingEventOfTheCommitCovers_IsNotLoggedAgain()
    {
        var staff = await AddUser("staffer", "Commissioner");
        var player = await AddUser("player");
        var team = Team.Seed(teamName: "Alpha", seasonID: 12, teamID: 40);
        var user = await Context.Users.SingleAsync(u => u.Id == player.Id);
        var other = await AddUser("other");
        var otherUser = await Context.Users.SingleAsync(u => u.Id == other.Id);
        var log = Log(staff.Id);
        IDomainEvent[] commit = [new PlayerDrafted(team, player.Id, 1, null), new UserChanged(user), new UserChanged(otherUser)];
        var handlers = new AccountStaffActions(log);

        await handlers.Handle((UserChanged)commit[1], commit, CancellationToken.None);
        await handlers.Handle((UserChanged)commit[2], commit, CancellationToken.None);
        await Context.SaveChangesAsync();

        Assert.That((await Logged()).Select(a => a.Link), Is.EqualTo(new[] { $"/profile/{other.Id}" }), "Only the one nobody else names");
    }

    [Test]
    public async Task ATrade_IsLoggedOnceStaffDecideIt_NotAStaffCaptainsOwnAnswer()
    {
        var staff = await AddUser("staffer", "Commissioner");
        var season = Season.Seed(seasonName: "Winter", seasonID: 12);
        season.ScheduleSeeded(Now.AddDays(-30), Now.AddDays(-20), Now.AddDays(-15), Now.AddDays(-10), Now.AddDays(30));
        Team NewTeam(string name, int teamID, int captain, int player)
        {
            var team = Team.Drafted(12, name, captain, 1);
            team.TeamID = teamID;
            team.SetCaptain(captain);
            team.Draft(player);
            return team;
        }
        var when = new TradeSeason(season, RostersOpen: true, ReachedPlayoffs: false, Now);
        var trade = Trade.Offer(when, NewTeam("Reds", 10, 1001, 1002), 1002, NewTeam("Blues", 20, staff.Id, 1004), 1004, 1001).Trade!;
        var teams = new TeamStaffActions(Log(staff.Id));

        trade.Answer(true, staff.Id, when);
        await teams.Handle(new TradeChanged(trade), [], CancellationToken.None);
        await Context.SaveChangesAsync();
        var afterAnswer = (await Logged()).Count;
        // Decided by someone who is no part of it, as it must be; the log asks who is signed in
        trade.Decide(false, 1005, null, when);
        await teams.Handle(new TradeChanged(trade), [], CancellationToken.None);
        await Context.SaveChangesAsync();

        var entry = (await Logged()).Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(afterAnswer, Is.Zero, "a captain's answer, though they are staff");
            Assert.That((entry.Action, entry.Summary, entry.Link), Is.EqualTo(("Trade rejected", "User #1002 of Reds for User #1004 of Blues", "/season/12/trades")));
        }
    }

    [Test]
    public async Task TheWriters_WriteWhatTheirEventsDescribe_ForAStaffMember()
    {
        var staff = await AddUser("staffer", "Commissioner");
        var log = Log(staff.Id);
        var season = Season.Seed(seasonName: "Winter", seasonID: 12);
        var team = Team.Seed(teamName: "Alpha", seasonID: 12, teamID: 40);
        var match = SeasonMatch.Seed(season, team, null);
        match.SeasonMatchID = 55;
        var flag = Domain.Archive.StatFlag.Found(Domain.Archive.StatFlagRule.ScoreDoesNotMatchGoals, null, 8, null, null, "The score is off", Now);
        var merge = UserMerge.Record(Now, MergeTrigger.Manual, staff.Id, null, 1, null, 2, null, "{}", 0, 0, 0);
        var claim = Domain.Archive.GamertagClaim.Suggest(Domain.Archive.GamertagClaimKind.SetGamertag, 1234, "Tag", "tag", 9);
        var reschedule = MatchReschedule.Request(55, null, Now, "reason", staff.Id + 1, Now);
        IDomainEvent[] commit = [];
        var seasons = new SeasonStaffActions(log);
        var matches = new MatchStaffActions(log);
        var teams = new TeamStaffActions(log);
        var accounts = new AccountStaffActions(log);
        var ct = CancellationToken.None;

        await seasons.Handle(new SeasonCreated(season), commit, ct);
        await seasons.Handle(new SeasonEdited(season), commit, ct);
        await seasons.Handle(new SeasonAnnounced(season), commit, ct);
        await seasons.Handle(new SeasonScheduled(season), commit, ct);
        await seasons.Handle(new SeasonAwardsChanged(season), commit, ct);
        await seasons.Handle(new SeasonAwardsPublished(season, ["MVP"], []), commit, ct);
        await seasons.Handle(new AwardVotingChanged(season, AwardVotingChange.Opened), commit, ct);
        await seasons.Handle(new SeasonChampionsChanged(season), commit, ct);
        await seasons.Handle(new SeasonTimeslotsChanged(season), commit, ct);
        await seasons.Handle(new CaptainsLockChanged(season), commit, ct);
        await seasons.Handle(new SeasonCopiedFrom(season), commit, ct);
        await seasons.Handle(new SeasonRulesChanged(Domain.League.SeasonRules.Draft(12, """{"type":"doc","content":[{"type":"paragraph","content":[{"type":"text","text":"Test"}]}]}"""), SeasonRulesChange.Written), commit, ct);
        await matches.Handle(new SeasonMatchCreated(match), commit, ct);
        await matches.Handle(new SeasonMatchCanceled(match), commit, ct);
        await matches.Handle(new SeasonMatchScheduled(match), commit, ct);
        await matches.Handle(new SeasonMatchTeamsChanged(match), commit, ct);
        await matches.Handle(new SeasonMatchDecided(match, SeasonMatchDecision.Games), commit, ct);
        await matches.Handle(new SeasonMatchReopened(match), commit, ct);
        await matches.Handle(new SeasonMatchResultChanged(match), commit, ct);
        await matches.Handle(new RescheduleChanged(reschedule), commit, ct);
        await teams.Handle(new TeamFormed(team), commit, ct);
        await teams.Handle(new TeamRenamed(team), commit, ct);
        await teams.Handle(new TeamCaptainChanged(team), commit, ct);
        await teams.Handle(new TeamRosterChanged(team, [1]), commit, ct);
        await teams.Handle(new TeamDisbanded(team, [1]), commit, ct);
        await teams.Handle(new PlayerJoinedTeam(team, 6, RosterJoin.AddedByStaff), commit, ct);
        await teams.Handle(new PlayerLeftTeam(team, 6, RosterLeave.Banned), commit, ct);
        // A trade's moves write nothing: the trade has its own entry
        await teams.Handle(new PlayerJoinedTeam(team, 7, RosterJoin.Traded), commit, ct);
        await teams.Handle(new PlayerLeftTeam(team, 8, RosterLeave.Traded), commit, ct);
        await teams.Handle(new PlayerDrafted(team, 5, 1, null), commit, ct);
        await teams.Handle(new PlayerUndrafted(team, 5, null), commit, ct);
        await teams.Handle(new PickMoved(team, team, 5, 2, null, null), commit, ct);
        await accounts.Handle(new UserMergeChanged(merge), commit, ct);
        await accounts.Handle(new Domain.Archive.GamertagClaimChanged(claim), commit, ct);
        await accounts.Handle(new Domain.Archive.StatFlagCleared(flag), commit, ct);
        await accounts.Handle(new Domain.Archive.StatFlagDismissed(flag), commit, ct);
        await accounts.Handle(new Domain.Archive.StatFlagReopened(flag), commit, ct);
        await Context.SaveChangesAsync();

        var entries = await Logged();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(entries, Has.Count.EqualTo(35));
            Assert.That(entries.Select(a => a.ActorUserID), Is.All.EqualTo(staff.Id));
            Assert.That(entries.Select(a => a.Action).Distinct().Count(), Is.GreaterThanOrEqualTo(25), "Each event its own action name");
            Assert.That(entries.Select(a => a.Link), Is.All.Not.Null.And.Matches<string>(link => link!.StartsWith('/')));
        }
    }

    [Test]
    public async Task ASignupStaffChange_IsLogged_ButAPlayersOwnCopyOrMergeIsNot()
    {
        var staff = await AddUser("staffer", "Commissioner");
        var log = Log(staff.Id);
        var signup = SeasonSignup.Seed(12, 9);
        var signups = new SignupStaffActions(log);
        IDomainEvent[] commit = [];
        var ct = CancellationToken.None;

        await signups.Handle(new PlayerSignedUp(signup), commit, ct);
        await signups.Handle(new SignupChanged(signup), commit, ct);
        await signups.Handle(new SignupWithdrawn(signup), commit, ct);
        await Context.SaveChangesAsync();
        var none = await Logged();
        await signups.Handle(new PlayerSignedUp(signup, ByStaff: true), commit, ct);
        await signups.Handle(new SignupChanged(signup, ByStaff: true), commit, ct);
        await signups.Handle(new SignupWithdrawn(signup, ByStaff: true), commit, ct);
        await Context.SaveChangesAsync();

        var entries = await Logged();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(none, Is.Empty);
            Assert.That(entries.Select(a => a.Action), Is.EqualTo(new List<string> { "Signup added", "Signup changed", "Signup withdrawn" }));
            Assert.That(entries.Select(a => a.ActorUserID), Is.All.EqualTo(staff.Id));
        }
    }

    [Test]
    public async Task LiftingAWithdrawal_IsLogged_ForAStaffMember_AndRecordingOneIsNot_ItsWithdrawalSaysIt()
    {
        var staff = await AddUser("staffer", "Commissioner");
        var log = Log(staff.Id);
        var signups = new SignupStaffActions(log);
        var withdrawal = SignupWithdrawal.Seed(12, 9);
        IDomainEvent[] commit = [];

        await signups.Handle(new SignupWithdrawalLifted(withdrawal), commit, CancellationToken.None);
        await Context.SaveChangesAsync();

        Assert.That((await Logged()).Select(a => a.Action), Is.EqualTo(new List<string> { "Signup allowed again" }));
    }

    [Test]
    public async Task APlayersChange_IsNotLogged_ByAnyWriter()
    {
        var player = await AddUser("player", "Player");
        var log = Log(player.Id);
        var season = Season.Seed(seasonName: "Winter", seasonID: 12);
        var team = Team.Seed(teamName: "Alpha", seasonID: 12, teamID: 40);
        IDomainEvent[] commit = [];
        var ct = CancellationToken.None;

        await new SeasonStaffActions(log).Handle(new SeasonEdited(season), commit, ct);
        await new TeamStaffActions(log).Handle(new TeamRenamed(team), commit, ct);
        await Context.SaveChangesAsync();

        Assert.That(await Logged(), Is.Empty);
    }

    [Test]
    public async Task APlaceholderAStaffMembersPullMakes_IsNotAUserChange()
    {
        var staff = await AddUser("staffer", "Commissioner");
        _who.Id = staff.Id;

        Context.Users.Add(User.ImportPlaceholder("historical:Some Tag", "Some Tag", null));
        await Context.SaveChangesAsync();

        Assert.That(await Logged(), Is.Empty, "A side effect of the pull, not a change the staff member made to a user");
    }

    [Test]
    public async Task APlaceholderChangedInALaterSave_IsNotAUserChangeEither()
    {
        var staff = await AddUser("staffer", "Commissioner");
        var placeholder = User.ImportPlaceholder("historical:Some Tag", "Some Tag", null);
        Context.Users.Add(placeholder);
        await Context.SaveChangesAsync();
        _who.Id = staff.Id;

        placeholder.Rename("Some Tag Now");
        await Context.SaveChangesAsync();

        Assert.That(await Logged(), Is.Empty, "Placeholders are made and tied by pulls and imports, never by hand");
    }

    [Test]
    public async Task AStaffMembersOwnPlayerActions_AreNotStaffActions_ButTheirDecisionsOnOthersAre()
    {
        var staff = await AddUser("staffer", "Commissioner");
        var log = Log(staff.Id);
        var other = staff.Id + 100;
        var team = Team.Seed(teamName: "Alpha", seasonID: 12, teamID: 40);
        var ownClaim = Domain.Archive.GamertagClaim.FromDiscordMatch(staff.Id, null, "Mine", "mine", 9);
        var othersClaim = Domain.Archive.GamertagClaim.FromDiscordMatch(other, null, "Theirs", "theirs", 9);
        var ownRequest = MatchReschedule.Request(55, null, Now, "mine", staff.Id, Now);
        var othersRequest = MatchReschedule.Request(56, null, Now, "theirs", other, Now);
        var decided = MatchReschedule.Request(57, null, Now, "decided", staff.Id, Now);
        othersRequest.MatchRescheduleID = 2;
        decided.MatchRescheduleID = 3;
        decided.Decide(false, staff.Id, null, Now);
        IDomainEvent[] commit = [];
        var accounts = new AccountStaffActions(log);
        var teams = new TeamStaffActions(log);
        var matches = new MatchStaffActions(log);
        var ct = CancellationToken.None;

        await accounts.Handle(new Domain.Archive.GamertagClaimChanged(ownClaim), commit, ct);
        await teams.Handle(new PlayerDrafted(team, 5, 1, staff.Id), commit, ct);
        await teams.Handle(new PlayerUndrafted(team, 5, staff.Id), commit, ct);
        await teams.Handle(new PickMoved(team, team, 5, 2, staff.Id, staff.Id), commit, ct);
        await matches.Handle(new RescheduleChanged(ownRequest), commit, ct);
        await Context.SaveChangesAsync();
        var own = await Logged();

        await accounts.Handle(new Domain.Archive.GamertagClaimChanged(othersClaim), commit, ct);
        await teams.Handle(new PlayerDrafted(team, 5, 1, other), commit, ct);
        await teams.Handle(new PlayerUndrafted(team, 6, other), commit, ct);
        await teams.Handle(new PickMoved(team, team, 7, 2, other, other), commit, ct);
        await matches.Handle(new RescheduleChanged(othersRequest), commit, ct);
        await matches.Handle(new RescheduleChanged(decided), commit, ct);
        await Context.SaveChangesAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(own, Is.Empty);
            Assert.That((await Logged()).Select(a => a.Action), Is.EqualTo(new List<string>
            {
                "Gamertag claim pending", "Player drafted", "Player undrafted", "Pick moved", "Reschedule changed", "Reschedule changed",
            }));
        }
    }

    [Test]
    public async Task TheStaffCheck_IsKeptForTheSameCommit_AndMadeAgainForAnother()
    {
        var staff = await AddUser("staffer", "Commissioner");
        var log = Log(staff.Id);
        var season = Season.Seed(seasonName: "Winter", seasonID: 12);
        var handlers = new SeasonStaffActions(log);
        var first = new List<IDomainEvent>();
        var second = new List<IDomainEvent>();
        var asked = _who.Asked;

        await handlers.Handle(new SeasonEdited(season), first, CancellationToken.None);
        await handlers.Handle(new SeasonAnnounced(season), first, CancellationToken.None);
        var askedForTheFirst = _who.Asked - asked;
        await handlers.Handle(new SeasonEdited(season), second, CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(askedForTheFirst, Is.EqualTo(1));
            Assert.That(_who.Asked - asked, Is.EqualTo(2));
        }
    }

    [Test]
    public async Task AJobsRun_WritesNothing_EvenOneAStaffMemberStarted()
    {
        var staff = await AddUser("starter", "Sysadmin");
        _who.Id = staff.Id;
        var job = new GrifballWebApp.Infrastructure.Jobs.JobScope();
        job.Enter();
        var inJob = new StaffActionLog(Context, _who, _time, job);
        var byHand = new StaffActionLog(Context, _who, _time);
        var entry = new StaffActionEntry("Season created", "season:1", "Winter", "/season/1");

        await inJob.Record([new SeasonCreated(Season.Seed(seasonName: "Winter"))], entry, CancellationToken.None);
        var afterJob = Context.ChangeTracker.Entries<StaffAction>().Count();
        await byHand.Record([new SeasonCreated(Season.Seed(seasonName: "Winter"))], entry, CancellationToken.None);
        var afterHand = Context.ChangeTracker.Entries<StaffAction>().Count();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(afterJob, Is.Zero, "The job's change is the job's");
            Assert.That(afterHand, Is.EqualTo(1), "The same change by hand is staff's");
        }
    }

    [Test]
    public async Task TheLateLeaguesStaffActions_AreLogged_ButAStaffMembersOwnQueueingIsNot()
    {
        var staff = await AddUser("staffer", "Commissioner");
        var log = Log(staff.Id);
        var player = User.Seed(userName: "player", id: staff.Id + 1);
        var strike = PlayerStrike.Give(player.Id, "No show", Now, staff.Id, StrikeBan.UntilLifted);
        var adjustment = MmrAdjustment.Record(player.Id, 25, 1000, 1025, "Corrected a result", staff.Id, Now);
        var match = MatchedMatch.Start([1, 2], [3, 4]);
        var handlers = new LateLeagueStaffActions(log);
        IDomainEvent[] commit = [];
        var ct = CancellationToken.None;

        await handlers.Handle(new LowPriorityChanged(player, 3, 20, LowPriorityChangeKind.Given), commit, ct);
        await handlers.Handle(new LowPriorityChanged(player, 5, 0, LowPriorityChangeKind.Changed), commit, ct);
        await handlers.Handle(new LowPriorityChanged(player, 0, 0, LowPriorityChangeKind.Lifted), commit, ct);
        // The game's own doing, not staff edits: a game served, a merge
        await handlers.Handle(new LowPriorityChanged(player, 2, 0, LowPriorityChangeKind.Served), commit, ct);
        await handlers.Handle(new LowPriorityChanged(player, 4, 0, LowPriorityChangeKind.Merged), commit, ct);
        await handlers.Handle(new PlayerStruck(strike), commit, ct);
        await handlers.Handle(new PlayerBanLifted(strike), commit, ct);
        await handlers.Handle(new MmrAdjusted(player, adjustment), commit, ct);
        await handlers.Handle(new LateLeagueMatchDecided(match, [1, 2]), commit, ct);
        await handlers.Handle(new LateLeagueMatchCanceled(match, [1, 2], false), commit, ct);
        await handlers.Handle(new LateLeaguePlayersSwapped(match, 1, 3), commit, ct);
        await handlers.Handle(new PlayerQueued(QueuedPlayer.Seed(player.Id, Now)), commit, ct);
        await handlers.Handle(new PlayerLeftQueue(QueuedPlayer.Seed(player.Id, Now)), commit, ct);
        await handlers.Handle(new PlayerQueued(QueuedPlayer.Seed(staff.Id, Now)), commit, ct);
        await Context.SaveChangesAsync();

        var actions = (await Logged()).Select(a => a.Action).ToList();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(actions, Is.EqualTo(LateLeagueActions));
            Assert.That((await Logged()).First().Summary, Is.EqualTo($"User #{player.Id}: 3 games left, a game forfeited (20 MMR)"));
        }
    }

    private static readonly string[] LateLeagueActions =
    [
        "Low priority given", "Low priority changed", "Low priority lifted", "Strike given", "Ban lifted", "Rating adjusted", "Late League match decided", "Late League match canceled",
        "Late League players swapped", "Added to the queue", "Taken off the queue",
    ];
}
