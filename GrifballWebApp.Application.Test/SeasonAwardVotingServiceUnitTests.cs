using NSubstitute;
using GrifballWebApp.Application.Database;
using GrifballWebApp.Application.EventOrganizer;
using GrifballWebApp.Application.Queries;
using GrifballWebApp.Application.Seasons;
using GrifballWebApp.Application.Test.TestDoubles;
using GrifballWebApp.Domain.League;
using GrifballWebApp.Domain.Players;
using GrifballWebApp.Domain.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace GrifballWebApp.Application.Test;

/// <summary>
/// The season's players voting on its awards (#885) through the service: who is on the roll (rosters, captains included; not those who only signed up),
/// what staff and a voter are told, the vote saved once an award and changed, the count when voting closes, and the closing time closing it.
/// </summary>
[TestFixture]
internal sealed class SeasonAwardVotingServiceUnitTests : ApplicationDbContextTests
{
    private static readonly DateTime Now = new(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);
    private FakeTimeProvider _time = null!;
    private SeasonAwardVotingService _service = null!;

    [SetUp]
    public async Task SetUp()
    {
        _time = new FakeTimeProvider(Now);
        _service = new SeasonAwardVotingService(Context, _locks, _time);
        Context.Seasons.Add(Season.Seed(seasonName: "Spring", seasonID: 1));
        Context.Teams.AddRange(Team.Seed(teamName: "Red", seasonID: 1, teamID: 10), Team.Seed(teamName: "Blue", seasonID: 1, teamID: 11));
        Context.Users.AddRange(
            User.Seed(userName: "a", displayName: "Alpha", id: 1), User.Seed(userName: "b", displayName: "Bravo", id: 2),
            User.Seed(userName: "c", displayName: "Charlie", id: 3), User.Seed(userName: "s", displayName: "Signup", id: 4));
        await Context.SaveChangesAsync();
        Context.Set<TeamPlayer>().AddRange(TeamPlayer.Seed(teamID: 10, userID: 1), TeamPlayer.Seed(teamID: 10, userID: 2), TeamPlayer.Seed(teamID: 11, userID: 3));
        Context.SeasonSignups.Add(SeasonSignup.Seed(1, 4));
        await Context.SaveChangesAsync();
    }

    private async Task OpenAsync(DateTime? closes = null)
    {
        await _service.SetUpAsync(1, new SetUpAwardVoteRequestDto { Name = "MVP", Candidates = AwardCandidates.Player });
        await _service.SetUpAsync(1, new SetUpAwardVoteRequestDto { Name = "Best Team", Candidates = AwardCandidates.Team });
        await _service.OpenAsync(1, closes ?? Now.AddDays(2));
    }

    private readonly IDatabaseLocks _locks = Substitute.For<IDatabaseLocks>();

    private static readonly System.Text.Json.JsonSerializerOptions Web = new(System.Text.Json.JsonSerializerDefaults.Web);

    private static CastAwardVoteRequestDto ForPlayer(string award, int userID) => new() { Award = award, UserID = userID };

    [Test]
    public async Task Staff_SetUp_Open_AndSeeTheStateWithNoCount()
    {
        await OpenAsync();

        var state = await _service.GetAsync(1);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(state.Stage, Is.EqualTo(AwardVotingStage.Open));
            Assert.That(state.ClosesAt, Is.EqualTo(Now.AddDays(2)));
            Assert.That(state.Awards.Select(a => (a.Name, a.Candidates)), Is.EqualTo(new[] { ("MVP", AwardCandidates.Player), ("Best Team", AwardCandidates.Team) }));
        }
    }

    [Test]
    public async Task ARefusal_SaysWhy()
    {
        async Task<SeasonRefusedException> Refused(Func<Task> act) => (await Assert.ThrowsAsync<SeasonRefusedException>(() => act()))!;
        await _service.SetUpAsync(1, new SetUpAwardVoteRequestDto { Name = "MVP", Candidates = AwardCandidates.Player });

        using (Assert.EnterMultipleScope())
        {
            Assert.That((await Refused(() => _service.SetUpAsync(1, new SetUpAwardVoteRequestDto { Name = "mvp" }))).Message, Is.EqualTo("The season has an award called mvp already."));
            Assert.That((await Refused(() => _service.OpenAsync(1, Now))).Message, Is.EqualTo("Voting must close later than now."));
            Assert.That((await Refused(() => _service.CloseAsync(1))).Message, Is.EqualTo("Voting isn't open."));
            Assert.That((await Refused(() => _service.RemoveAsync(1, "Nothing"))).Status, Is.EqualTo(404));
            await _service.OpenAsync(1, Now.AddDays(1));
            Assert.That((await Refused(() => _service.SetUpAsync(1, new SetUpAwardVoteRequestDto { Name = "Late" }))).Message, Does.StartWith("Voting has opened"));
            Assert.That((await Refused(() => _service.OpenAsync(1, Now.AddDays(5)))).Message, Is.EqualTo("Voting has been opened already."));
            Assert.That((await Refused(() => _service.GetAsync(99))).Status, Is.EqualTo(404));
        }
    }

    [Test]
    public async Task OnlyRosterPlayers_Vote_CaptainsAndPicksAlike_NotThoseWhoOnlySignedUp()
    {
        await OpenAsync();

        var mine = await _service.GetMineAsync(1, 1);
        var signedUp = await _service.GetMineAsync(1, 4);
        var refused = await Assert.ThrowsAsync<SeasonRefusedException>(() => _service.CastAsync(1, 4, ForPlayer("MVP", 1)));

        using (Assert.EnterMultipleScope())
        {
            Assert.That((mine.CanVote, signedUp.CanVote), Is.EqualTo((true, false)));
            Assert.That(mine.Awards.Select(a => a.Name), Is.EqualTo(new List<string> { "MVP", "Best Team" }));
            Assert.That(mine.Awards[0].Options.Select(o => (o.UserID, o.Name, o.TeamName)), Is.EqualTo(new (int?, string, string?)[] { (1, "Alpha", "Red"), (2, "Bravo", "Red"), (3, "Charlie", "Blue") }), "Rostered players only");
            Assert.That(mine.Awards[1].Options.Select(o => (o.TeamID, o.Name)), Is.EqualTo(new (int?, string)[] { (11, "Blue"), (10, "Red") }));
            Assert.That((refused!.Status, refused.Message), Is.EqualTo((403, "Only the season's players, those on a team's roster, vote on its awards.")));
        }
    }

    [Test]
    public async Task AVote_IsSaved_ChangedByTheSameVoter_AndSeenByThemAlone()
    {
        await OpenAsync();

        await _service.CastAsync(1, 1, ForPlayer("MVP", 3));
        await _service.CastAsync(1, 1, ForPlayer("mvp", 2));
        await _service.CastAsync(1, 1, new CastAwardVoteRequestDto { Award = "Best Team", TeamID = 11 });
        await _service.CastAsync(1, 2, ForPlayer("MVP", 1));

        var voter = await _service.GetMineAsync(1, 1);
        var other = await _service.GetMineAsync(1, 2);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(voter.Awards.Select(a => (a.Name, a.MyUserID, a.MyTeamID)), Is.EqualTo(new (string, int?, int?)[] { ("MVP", 2, null), ("Best Team", null, 11) }));
            Assert.That(other.Awards.Select(a => (a.MyUserID, a.MyTeamID)), Is.EqualTo(new (int?, int?)[] { (1, null), (null, null) }), "Their own, never the other's");
            Assert.That(await Context.Seasons.SelectMany(s => s.Ballots).SelectMany(b => b.Votes).CountAsync(), Is.EqualTo(3));
        }
    }

    [Test]
    public async Task AVoteForSomeoneNotOnTheSeasonsRosters_OrAfterTheClose_IsRefused()
    {
        await OpenAsync();
        var unknown = await Assert.ThrowsAsync<SeasonRefusedException>(() => _service.CastAsync(1, 1, ForPlayer("MVP", 4)));
        _time.SetUtcNow(new DateTimeOffset(Now.AddDays(3)));
        var closed = await Assert.ThrowsAsync<SeasonRefusedException>(() => _service.CastAsync(1, 1, ForPlayer("MVP", 2)));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(unknown!.Message, Is.EqualTo("Choose a player or team of the season, the kind this award takes."));
            Assert.That(closed!.Message, Is.EqualTo("Voting on awards is closed."));
            Assert.That((await _service.GetMineAsync(1, 1)).Awards, Is.Empty, "Nothing to vote on once it is over");
        }
    }

    [Test]
    public async Task ClosingEarly_CountsTheVotes_IntoDrafts_AndShowsNoPublicCount()
    {
        await OpenAsync();
        await _service.CastAsync(1, 1, ForPlayer("MVP", 3));
        await _service.CastAsync(1, 2, ForPlayer("MVP", 3));
        await _service.CastAsync(1, 3, ForPlayer("MVP", 1));
        await _service.CastAsync(1, 3, new CastAwardVoteRequestDto { Award = "Best Team", TeamID = 10 });

        await _service.CloseAsync(1);

        var awards = await new SeasonAwardService(Context, new GrifballWebApp.Application.Stats.SeasonStatsService(Context, _time), Substitute.For<IDatabaseLocks>()).GetAsync(1);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(awards.Select(a => (a.Name, a.IsPublished, a.Winners.Single().Name)), Is.EqualTo(new[] { ("MVP", false, "Charlie"), ("Best Team", false, "Red") }));
            Assert.That((await _service.GetAsync(1)).Stage, Is.EqualTo(AwardVotingStage.Closed));
        }
    }

    [Test]
    public async Task ATradeWhileVotingIsOpen_KeepsBothPlayersVotes_AndTheWinnerCarriesTheNewTeam()
    {
        await OpenAsync();
        await _service.CastAsync(1, 1, ForPlayer("MVP", 3));
        await _service.CastAsync(1, 2, ForPlayer("MVP", 3));
        await _service.CastAsync(1, 3, ForPlayer("MVP", 1));

        // Bravo (Red) for Charlie (Blue), as a trade moves them
        var teams = await Context.Teams.WithRoster().Where(t => t.SeasonID == 1).OrderBy(t => t.TeamID).ToListAsync();
        teams[0].Leave(2, RosterLeave.Traded, Now);
        teams[1].Leave(3, RosterLeave.Traded, Now);
        teams[0].Join(3, RosterJoin.Traded, Now);
        teams[1].Join(2, RosterJoin.Traded, Now);
        await Context.SaveChangesAsync();

        var mine = await _service.GetMineAsync(1, 2);
        await _service.CloseAsync(1);

        var award = await Context.Seasons.SelectMany(s => s.Awards).SingleAsync();
        using (Assert.EnterMultipleScope())
        {
            Assert.That((mine.CanVote, mine.Awards[0].MyUserID), Is.EqualTo((true, (int?)3)), "The traded player still votes, and keeps their choice");
            Assert.That(mine.Awards[0].Options.Single(o => o.UserID == 3).TeamName, Is.EqualTo("Red"));
            Assert.That((award.UserID, award.TeamID), Is.EqualTo(((int?)3, (int?)10)), "Both votes for Charlie count, and the award carries their new team");
        }
    }

    [Test]
    public async Task TheJob_ReportsASeasonItCouldNotCount_AfterCountingTheOthers()
    {
        Context.Seasons.Add(Season.Seed(seasonName: "Stuck", seasonID: 2));
        await Context.SaveChangesAsync();
        foreach (var season in new[] { 1, 2 })
        {
            await _service.SetUpAsync(season, new SetUpAwardVoteRequestDto { Name = "MVP", Candidates = AwardCandidates.Player });
            await _service.OpenAsync(season, Now.AddDays(1));
        }
        _locks.LockSeasonRowAsync(2, Arg.Any<CancellationToken>()).Returns(Task.FromException(new InvalidOperationException("locked out")));
        _time.Advance(TimeSpan.FromDays(2));

        var failed = await Assert.ThrowsAsync<AggregateException>(() => _service.CloseDueAsync());

        using (Assert.EnterMultipleScope())
        {
            Assert.That(failed!.InnerExceptions.Single().Message, Is.EqualTo("Season 2's award voting could not be counted"));
            Assert.That((await _service.GetAsync(1)).IsCounted, Is.True);
        }
    }

    [Test]
    public async Task ARefusedVoteAndSetUp_SayWhy()
    {
        async Task<string> Why(Func<Task> act) => (await Assert.ThrowsAsync<SeasonRefusedException>(() => act()))!.Message;
        Context.Seasons.Add(Season.Imported("src/1", "Archive", League.DefaultLeagueID, 6, "", "https://x", SeasonFormat.LeagueSeason));
        await Context.SaveChangesAsync();
        var imported = await Context.Seasons.Where(s => s.SeasonName == "Archive").Select(s => s.SeasonID).SingleAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(await Why(() => _service.CastAsync(1, 1, ForPlayer("MVP", 2))), Is.EqualTo("Voting on awards hasn't opened."));
            Assert.That(await Why(() => _service.SetUpAsync(1, new SetUpAwardVoteRequestDto { Name = " " })), Is.EqualTo("An award needs a name."));
            Assert.That(await Why(() => _service.OpenAsync(1, Now.AddDays(1))), Is.EqualTo("Set up an award to vote on first."));
            Assert.That(await Why(() => _service.SetUpAsync(imported, new SetUpAwardVoteRequestDto { Name = "MVP" })), Is.EqualTo("A season imported from the archive has no award voting."));
            await _service.SetUpAsync(1, new SetUpAwardVoteRequestDto { Name = "MVP" });
            await _service.OpenAsync(1, Now.AddDays(1));
            Assert.That(await Why(() => _service.CastAsync(1, 1, ForPlayer("Rookie", 2))), Is.EqualTo("There is no award called Rookie to vote on."));
        }
    }

    [Test]
    public async Task BeforeTheSeasonIsOver_VotingDoesNotOpen_NorIsAnAwardPublished_AndBothSayWhenTheyUnlock()
    {
        var season = await Context.Seasons.SingleAsync(s => s.SeasonID == 1);
        season.WithDates(seasonStart: Now.AddDays(-5), seasonEnd: new DateTime(2026, 7, 1, 0, 0, 0, DateTimeKind.Utc));
        await Context.SaveChangesAsync();
        var awards = new SeasonAwardService(Context, new GrifballWebApp.Application.Stats.SeasonStatsService(Context, _time), _locks, _time);
        await _service.SetUpAsync(1, new SetUpAwardVoteRequestDto { Name = "MVP" });
        await awards.GiveAsync(1, new SeasonAwardRequestDto { Name = "Rookie", Winners = [new SeasonAwardWinnerRequestDto { UserID = 1 }] });
        const string when = "Awards come after the season: this unlocks once its final is decided, or on its end date (Jul 1, 2026).";

        var open = await Assert.ThrowsAsync<SeasonRefusedException>(() => _service.OpenAsync(1, Now.AddDays(1)));
        var publish = await Assert.ThrowsAsync<SeasonRefusedException>(() => awards.PublishAsync(1, null));
        var state = await _service.GetAsync(1);

        using (Assert.EnterMultipleScope())
        {
            Assert.That((open!.Message, publish!.Message), Is.EqualTo((when, when)));
            Assert.That((state.IsSeasonOver, state.SeasonEndsAt), Is.EqualTo((false, new DateTime(2026, 7, 1, 0, 0, 0, DateTimeKind.Utc))));
        }
    }

    [Test]
    public async Task ReopeningAfterTheWinnersAreAnnounced_SaysSo_AndOnceConfirmed_TheNewResultReplacesThemWhenPublished()
    {
        var awards = new SeasonAwardService(Context, new GrifballWebApp.Application.Stats.SeasonStatsService(Context, _time), _locks, _time);
        await OpenAsync();
        await _service.CastAsync(1, 1, ForPlayer("MVP", 2));
        await _service.CloseAsync(1);
        await awards.PublishAsync(1, null);

        var refused = await Assert.ThrowsAsync<SeasonRefusedException>(() => _service.ReopenAsync(1, Now.AddDays(1), false));
        await _service.ReopenAsync(1, Now.AddDays(1), true);
        var reopened = await _service.GetAsync(1);
        await _service.CastAsync(1, 1, ForPlayer("MVP", 3));
        var byHand = await Assert.ThrowsAsync<SeasonRefusedException>(() => _service.CloseAsync(1));
        Assert.That(byHand!.Message, Is.EqualTo("A reopened vote can't be closed by hand: it ends at its closing time, which must be at least a day away."));
        _time.Advance(TimeSpan.FromDays(1));
        await _service.CloseDueAsync();
        var waiting = (await awards.GetAsync(1)).Select(a => (a.Winners.Single().Name, a.IsPublished)).ToList();
        await awards.PublishAsync(1, ["MVP"]);
        var after = (await awards.GetAsync(1)).Select(a => (a.Winners.Single().Name, a.IsPublished)).ToList();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(refused!.Message, Does.StartWith("The winners of MVP are announced already."));
            Assert.That((reopened.Stage, reopened.IsReopened), Is.EqualTo((AwardVotingStage.Open, true)));
            Assert.That(reopened.AnnouncedWinners, Is.EqualTo(new List<string> { "MVP" }));
            Assert.That(waiting, Is.EqualTo(new List<(string, bool)> { ("Bravo", true), ("Charlie", false) }));
            Assert.That(after, Is.EqualTo(new List<(string, bool)> { ("Charlie", true) }));
        }
    }

    [Test]
    public async Task AnAwardStaffGaveByHand_IsLeftOffTheReopenedBallot_AndAVoteForItIsRefused()
    {
        var awards = new SeasonAwardService(Context, new GrifballWebApp.Application.Stats.SeasonStatsService(Context, _time), _locks, _time);
        await OpenAsync();
        await _service.CloseAsync(1);
        await awards.GiveAsync(1, new SeasonAwardRequestDto { Name = "MVP", Winners = [new SeasonAwardWinnerRequestDto { UserID = 1 }] });
        await _service.ReopenAsync(1, Now.AddDays(2), false);

        var staff = await _service.GetAsync(1);
        var voter = await _service.GetMineAsync(1, 1);
        var refused = await Assert.ThrowsAsync<SeasonRefusedException>(() => _service.CastAsync(1, 1, ForPlayer("MVP", 2)));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(staff.LeftOff, Is.EqualTo(new List<string> { "MVP" }));
            Assert.That(voter.Awards.Select(a => a.Name), Is.EqualTo(new List<string> { "Best Team" }));
            Assert.That(voter.LeftOff, Is.EqualTo(new List<string> { "MVP" }));
            Assert.That(refused!.Message, Is.EqualTo("MVP isn't on the ballot: staff gave or changed that award by hand, and their choice stands."));
        }
    }

    [Test]
    public async Task TheClosingTime_ClosesVotingByItself_ForTheJob()
    {
        await OpenAsync(Now.AddHours(2));
        await _service.CastAsync(1, 1, ForPlayer("MVP", 2));

        var early = await _service.CloseDueAsync();
        _time.Advance(TimeSpan.FromHours(3));
        var due = await _service.CloseDueAsync();
        var again = await _service.CloseDueAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That((early, due, again), Is.EqualTo((0, 1, 0)));
            Assert.That((await Context.Seasons.SelectMany(s => s.Awards).SingleAsync()).WinnerName, Is.EqualTo("Bravo"));
        }
    }

    [Test]
    public async Task TheSeasonSummary_SaysWhenVotingIsOpen_AndUntilWhen()
    {
        var seasons = new SeasonService(Context, new GrifballWebApp.Application.Stats.SeasonStatsService(Context, _time), new SeasonVisibility(Context, _time), _time);
        var before = await seasons.GetSeasonSummary(1);
        await OpenAsync();
        var during = await seasons.GetSeasonSummary(1);
        _time.Advance(TimeSpan.FromDays(3));
        var after = await seasons.GetSeasonSummary(1);

        Assert.That(((before!.AwardVotingOpen, before.AwardVotingClosesAt), (during!.AwardVotingOpen, during.AwardVotingClosesAt), (after!.AwardVotingOpen, after.AwardVotingClosesAt)),
            Is.EqualTo(((false, (DateTime?)null), (true, (DateTime?)Now.AddDays(2)), (false, (DateTime?)null))));
    }

    [Test]
    public async Task EveryChangeAndEveryVote_TakesTheSeasonsLock_SoTheyRunOneAfterTheOther()
    {
        await OpenAsync();
        await _service.CastAsync(1, 1, ForPlayer("MVP", 2));
        await _service.CloseAsync(1);

        // Two awards set up, open, one vote, close
        await _locks.Received(5).LockSeasonRowAsync(1, Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task StaffGivingAnAwardOnTheBallot_IsRefused_WhileVotingIsNotClosed()
    {
        await OpenAsync();
        var awards = new SeasonAwardService(Context, new GrifballWebApp.Application.Stats.SeasonStatsService(Context, _time), _locks);

        var refused = await Assert.ThrowsAsync<SeasonRefusedException>(() => awards.GiveAsync(1, new SeasonAwardRequestDto { Name = "mvp", Winners = [new SeasonAwardWinnerRequestDto { UserID = 1 }] }));

        Assert.That(refused!.Message, Does.Contain("already"));
    }

    [Test]
    public async Task Refusals_SayWhy_ForAClosedBallot_AnAwardNotOnIt_AClosingInThePast_AndVotingNotOpen()
    {
        var notOpen = await Assert.ThrowsAsync<SeasonRefusedException>(() => _service.ChangeCloseAsync(1, Now.AddDays(1)));
        await OpenAsync();
        var noAward = await Assert.ThrowsAsync<SeasonRefusedException>(() => _service.CastAsync(1, 1, ForPlayer("Rookie", 2)));
        var past = await Assert.ThrowsAsync<SeasonRefusedException>(() => _service.ChangeCloseAsync(1, Now.AddDays(-1)));
        _time.Advance(TimeSpan.FromDays(3));
        var closed = await Assert.ThrowsAsync<SeasonRefusedException>(() => _service.CastAsync(1, 1, ForPlayer("MVP", 2)));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(notOpen!.Message, Is.EqualTo("Voting isn't open."));
            Assert.That(noAward!.Message, Is.EqualTo("There is no award called Rookie to vote on."));
            Assert.That(past!.Message, Is.EqualTo("Voting must close later than now."));
            Assert.That(closed!.Message, Is.EqualTo("Voting on awards is closed."));
        }
    }

    [Test]
    public async Task Staff_CanCount_VotingWhoseTimeHasPassed_WhenTheJobHasNot()
    {
        await OpenAsync();
        await _service.CastAsync(1, 1, ForPlayer("MVP", 2));
        _time.Advance(TimeSpan.FromDays(3));

        await _service.CloseAsync(1);

        var awards = await new SeasonAwardService(Context, new GrifballWebApp.Application.Stats.SeasonStatsService(Context, _time), _locks).GetAsync(1);
        Assert.That(awards.Select(a => (a.Name, a.IsPublished)), Is.EqualTo(new List<(string, bool)> { ("MVP", false) }));
    }

    [Test]
    public async Task TheStateSaysWhenVotingClosed_AndWhetherItWasCounted()
    {
        await OpenAsync();
        await _service.CloseAsync(1);

        var json = System.Text.Json.JsonSerializer.Serialize(await _service.GetAsync(1), Web);

        Assert.That(json, Does.Contain("\"closedAt\":\"2026-06-01T12:00:00").And.Contain("\"isCounted\":true"));
    }

    [Test]
    public async Task OneSeasonThatCannotBeCounted_DoesNotStopTheOthers_AndNamesThatTieAreTold_Apart()
    {
        Context.Seasons.Add(Season.Seed(seasonName: "Twins", seasonID: 2));
        Context.Teams.AddRange(Team.Seed(teamName: "Gold", seasonID: 2, teamID: 20), Team.Seed(teamName: "Green", seasonID: 2, teamID: 21));
        Context.Users.AddRange(User.Seed(userName: "t1", displayName: "Twin", id: 5), User.Seed(userName: "t2", displayName: "Twin", id: 6));
        await Context.SaveChangesAsync();
        Context.Set<TeamPlayer>().AddRange(TeamPlayer.Seed(teamID: 20, userID: 5), TeamPlayer.Seed(teamID: 21, userID: 6));
        await Context.SaveChangesAsync();
        foreach (var season in new[] { 1, 2 })
        {
            await _service.SetUpAsync(season, new SetUpAwardVoteRequestDto { Name = "MVP", Candidates = AwardCandidates.Player });
            await _service.OpenAsync(season, Now.AddDays(2));
        }
        await _service.CastAsync(2, 5, ForPlayer("MVP", 6));
        await _service.CastAsync(2, 6, ForPlayer("MVP", 5));
        await _service.CastAsync(1, 1, ForPlayer("MVP", 2));
        _time.Advance(TimeSpan.FromDays(3));

        var counted = 0;
        await Assert.DoesNotThrowAsync(async () => counted = await _service.CloseDueAsync());

        var awards = new SeasonAwardService(Context, new GrifballWebApp.Application.Stats.SeasonStatsService(Context, _time), _locks);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(counted, Is.EqualTo(2));
            Assert.That((await awards.GetAsync(2)).Single().Winners.Select(w => w.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count(), Is.EqualTo(2));
            Assert.That((await awards.GetAsync(1)).Single().Winners.Single().Name, Is.EqualTo("Bravo"));
        }
    }
}
