using GrifballWebApp.Application.Commissioner;
using GrifballWebApp.Application.Queries;
using GrifballWebApp.Application.Test.TestDoubles;
using GrifballWebApp.Domain.League;
using GrifballWebApp.Domain.Players;
using GrifballWebApp.Domain.Shared;
using GrifballWebApp.Domain.Test;
using Microsoft.EntityFrameworkCore;

namespace GrifballWebApp.Application.Test;

/// <summary>The dashboard's season (#880): which one it is, its stage, and what the stage's checklist asks for.</summary>
[TestFixture]
internal sealed class SeasonDashboardServiceUnitTests : ApplicationDbContextTests
{
    private const string OnATeam = "Everyone who signed up is on a team";
    private const string RulesPublished = "Rules published";
    private const string RulesText = """{"type":"doc","content":[{"type":"paragraph","content":[{"type":"text","text":"Test text"}]}]}""";
    private static readonly DateTime Now = DateTime.UtcNow;
    private static readonly string[] LatestFirst = ["Next", "Running", "Ended"];

    private Task<SeasonDashboardDto?> Get(int? seasonID = null) => new SeasonDashboardService(Context).GetAsync(seasonID);

    /// <summary>A season whose draft starts <paramref name="draftIn"/> days from now, its other dates around it.</summary>
    private async Task<Season> AddSeason(int draftIn, string name = "Winter", SeasonFormat format = SeasonFormat.LeagueSeason, bool captainsLocked = false, string? archive = null)
    {
        var season = Season.Seed(seasonName: name, format: format, captainsLocked: captainsLocked, historicalSourceID: archive).WithDates(
            signupsOpen: Now.AddDays(draftIn - 10), signupsClose: Now.AddDays(draftIn - 1), draftStart: Now.AddDays(draftIn),
            seasonStart: Now.AddDays(draftIn + 5), seasonEnd: Now.AddDays(draftIn + 50));
        Context.Seasons.Add(season);
        await Context.SaveChangesAsync();
        return season;
    }

    private async Task<Team> AddTeam(Season season, string name)
    {
        var team = Team.Seed(teamName: name, seasonID: season.SeasonID);
        Context.Teams.Add(team);
        await Context.SaveChangesAsync();
        return team;
    }

    private async Task<User> SignUp(Season season, string name, bool willCaptain = false)
    {
        var user = User.Seed(userName: name);
        Context.Users.Add(user);
        await Context.SaveChangesAsync();
        Context.SeasonSignups.Add(SeasonSignup.Seed(season.SeasonID, user.Id, willCaptain: willCaptain));
        await Context.SaveChangesAsync();
        return user;
    }

    private async Task<SeasonMatch> AddMatch(Season season, Team? home, Team? away, DateTime? at = null, MatchBracketInfo? bracket = null, bool decided = false)
    {
        var match = SeasonMatch.Seed(season.SeasonID, home?.TeamID, away?.TeamID, scheduledTime: at, bracketMatch: bracket);
        if (decided)
            match.WonBy(SeasonMatchSide.Home);
        Context.SeasonMatches.Add(match);
        await Context.SaveChangesAsync();
        return match;
    }

    private static (string, bool, string?)[] Checks(SeasonDashboardDto? season) => [.. season!.Checklist.Select(c => (c.Title, c.Done, c.Detail))];

    [Test]
    public async Task GetAsync_IsNull_WhenThereIsNoSeason() => Assert.That(await Get(), Is.Null);

    [Test]
    public async Task GetAsync_ShowsTheRunningSeason_ThenTheNext_ThenTheLastEnded_NeverTheArchives()
    {
        await AddSeason(-20, "Archive", archive: "book/sheet");
        await AddSeason(-200, "Ended");
        var ended = await Get();
        await AddSeason(20, "Next");
        var next = await Get();
        var running = await AddSeason(-10, "Running");
        var service = new SeasonDashboardService(Context);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(ended!.SeasonName, Is.EqualTo("Ended"));
            Assert.That(next!.SeasonName, Is.EqualTo("Next"));
            Assert.That((await Get())!.SeasonName, Is.EqualTo("Running"));
            Assert.That((await Get(999))!.SeasonID, Is.EqualTo(running.SeasonID), "no such season: the default");
            Assert.That((await service.ListAsync()).Select(s => s.SeasonName), Is.EqualTo(LatestFirst));
        }
    }

    [Test]
    public async Task GetAsync_ShowsAnArchivesSeason_WhenAskedFor_WithNothingToDo()
    {
        var season = await AddSeason(-20, "Archive", archive: "book/sheet");

        Assert.That((await Get(season.SeasonID))!.Checklist, Is.Empty);
    }

    [Test]
    public async Task Upcoming_AsksForItsPublicDateAndTimes()
    {
        await AddSeason(20);

        var season = await Get();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(season!.Stage, Is.EqualTo(SeasonStage.Upcoming));
            Assert.That(season.NextLabel, Is.EqualTo("Signups open"));
            Assert.That(Checks(season), Is.EqualTo(new[] { ("Public by the time signups open", false, (string?)null), ("Times players can pick are set", false, null) }));
        }
    }

    [Test]
    public async Task SignupsOpen_AsksForCaptains()
    {
        var added = await AddSeason(5);
        await SignUp(added, "one", willCaptain: true);
        await SignUp(added, "two");

        var season = await Get();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(season!.Stage, Is.EqualTo(SeasonStage.SignupsOpen));
            Assert.That(season.NextLabel, Is.EqualTo("Signups close"));
            Assert.That((season.SignupCount, season.WillCaptainCount), Is.EqualTo((2, 1)));
            Assert.That(Checks(season)[2], Is.EqualTo(("At least 2 players willing to captain", false, (string?)"1 so far")));
        }
    }

    [Test]
    public async Task Drafting_IsDone_OnceCaptainsAreLockedAndEveryoneIsOnATeam()
    {
        var added = await AddSeason(-1, captainsLocked: true);
        var home = await AddTeam(added, "Home");
        await AddTeam(added, "Away");
        var drafted = await SignUp(added, "drafted");
        await SignUp(added, "left over");
        home.AddPlayer(drafted.Id);
        await Context.SaveChangesAsync();

        var season = await Get();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(season!.Stage, Is.EqualTo(SeasonStage.Drafting));
            Assert.That(Checks(season), Is.EqualTo(new[]
            {
                ("At least 2 captains added", true, (string?)null), ("Captains locked", true, null), (OnATeam, false, "1 without a team"), (RulesPublished, false, null),
            }));
        }
    }

    [Test]
    public async Task RegularSeason_AsksForMatchesAndTimes_AndForTheBracketOnceTheyArePlayed()
    {
        var added = await AddSeason(-20);
        var before = await Get();
        var home = await AddTeam(added, "Home");
        var away = await AddTeam(added, "Away");
        await AddMatch(added, home, away, Now, decided: true);
        var played = await Get();
        await AddMatch(added, away, home);
        var untimed = await Get();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(before!.Stage, Is.EqualTo(SeasonStage.RegularSeason));
            Assert.That(Checks(before)[^2], Is.EqualTo(("Matches created", false, (string?)null)), "no times asked for before there are matches");
            Assert.That(Checks(played)[^2], Is.EqualTo(("Playoff bracket created", false, (string?)null)));
            Assert.That(Checks(untimed)[^2], Is.EqualTo(("Every match has a time", false, (string?)"1 without a time")));
            Assert.That((untimed!.DecidedMatchCount, untimed.MatchCount), Is.EqualTo((1, 2)));
        }
    }

    [Test]
    public async Task Playoffs_AskForTheSeeds_AndNoTimeForAMatchStillWaitingForATeam()
    {
        var added = await AddSeason(-20);
        await AddMatch(added, null, null, bracket: MatchBracketInfo.Seed(roundNumber: 1, matchNumber: 1, homeTeamSeedNumber: 1, awayTeamSeedNumber: 2));

        var season = await Get();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(season!.Stage, Is.EqualTo(SeasonStage.Playoffs));
            Assert.That(Checks(season), Is.EqualTo(new[] { ("Bracket seeded", false, (string?)"1 not seeded"), (RulesPublished, false, null) }));
        }
    }

    [Test]
    public async Task ATournament_AsksForItsBracket_NotForRegularMatches()
    {
        await AddSeason(-20, format: SeasonFormat.Tournament);

        Assert.That(Checks(await Get()), Is.EqualTo(new[] { (OnATeam, true, (string?)null), ("Bracket created", false, null), (RulesPublished, false, null) }));
    }

    [Test]
    public async Task RulesPublished_IsAskedFor_FromSignupsOpenOn_AndDoneOnceTheyArePublished()
    {
        var upcoming = await AddSeason(20, "Upcoming");
        var open = await AddSeason(5, "Open");
        var upcomingChecks = Checks(await Get(upcoming.SeasonID));
        var withoutRules = Checks(await Get(open.SeasonID));
        var rules = SeasonRules.Draft(open.SeasonID, RulesText);
        Context.SeasonRules.Add(rules);
        await Context.SaveChangesAsync();
        var draft = Checks(await Get(open.SeasonID));
        rules.Publish(Now);
        await Context.SaveChangesAsync();
        var published = Checks(await Get(open.SeasonID));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(upcomingChecks.Select(c => c.Item1), Does.Not.Contain(RulesPublished), "Not before signups open");
            Assert.That(withoutRules[^1], Is.EqualTo((RulesPublished, false, (string?)null)));
            Assert.That(draft[^1], Is.EqualTo((RulesPublished, false, (string?)null)), "A draft is not published");
            Assert.That(published[^1], Is.EqualTo((RulesPublished, true, (string?)null)));
            Assert.That((await Get(open.SeasonID))!.Checklist[^1].Link, Is.EqualTo($"/seasonRulesEdit/{open.SeasonID}"));
            Assert.That(published[^1].Item1, Is.EqualTo(RulesPublished));
            Assert.That(withoutRules.Count(c => c.Item1 == RulesPublished), Is.EqualTo(1));
            Assert.That((await Get(open.SeasonID))!.Checklist.Where(c => c.Optional).Select(c => c.Title), Is.EqualTo(new[] { RulesPublished }), "The only optional item");
        }
    }

    private async Task<Team> AddTeamOf(Season season, string name, params string[] players)
    {
        var team = await AddTeam(season, name);
        foreach (var player in players)
            team.AddPlayer((await SignUp(season, player)).Id);
        await Context.SaveChangesAsync();
        return team;
    }

    [Test]
    public async Task ARunningSeason_ShowsTheTeamsShortOfPlayers_AgainstItsUsualTeam()
    {
        var added = await AddSeason(-20);
        await AddTeamOf(added, "Usual", "u1", "u2");
        await AddTeamOf(added, "Usual Too", "v1", "v2");
        await AddTeamOf(added, "Bigger", "b1", "b2", "b3");
        var shorter = await AddTeamOf(added, "Shorter", "s1");

        var one = (await Get())!;
        await AddTeam(added, "Empty");
        var two = (await Get())!;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(one.ShortTeams.Select(t => (t.TeamName, t.PlayerCount, t.Missing)), Is.EqualTo(new[] { ("Shorter", 1, 1) }), "one bigger team makes none of the others short");
            Assert.That(Checks(one)[^1], Is.EqualTo(("Every team has its players", false, (string?)"Shorter is short")));
            Assert.That(one.Checklist[^1].Link, Is.EqualTo($"/season/{added.SeasonID}/team/{shorter.TeamID}"));
            Assert.That(two.ShortTeams.Select(t => (t.TeamName, t.Missing)), Is.EqualTo(new[] { ("Empty", 2), ("Shorter", 1) }));
            Assert.That((two.Checklist[^1].Detail, two.Checklist[^1].Link), Is.EqualTo(("2 teams are short", $"/season/{added.SeasonID}/teams")));
        }
    }

    [Test]
    public async Task ASeasonStillDrafting_HasNoShortTeams()
    {
        var added = await AddSeason(-1);
        await AddTeamOf(added, "Two", "one", "two");
        await AddTeam(added, "None yet");

        Assert.That((await Get())!.ShortTeams, Is.Empty);
    }

    [Test]
    public async Task TheSeason_ShowsItsLatestRosterChanges_ATradeOnce_AndAPlayerWhoLeftIsNotWaitingForATeam()
    {
        var added = await AddSeason(-20);
        var home = await AddTeamOf(added, "Home", "stays", "quits", "traded");
        var away = await AddTeamOf(added, "Away", "other");
        var ids = await Context.Users.ToDictionaryAsync(u => u.UserName!, u => u.Id);
        home.Leave(ids["quits"], RosterLeave.QuitSeasonEarly, Now.AddDays(-3));
        home.Leave(ids["traded"], RosterLeave.Traded, Now.AddDays(-2));
        away.Join(ids["traded"], RosterJoin.Traded, Now.AddDays(-2));
        var late = User.Seed(userName: "late", displayName: "Late");
        Context.Users.Add(late);
        await Context.SaveChangesAsync();
        home.Join(late.Id, RosterJoin.AddedByStaff, Now.AddDays(-1));
        await Context.SaveChangesAsync();

        var season = (await Get())!;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(season.RosterChanges.Select(c => (c.UserID, c.TeamName, c.JoinedBy, c.LeftBecause)), Is.EqualTo(new[]
            {
                (late.Id, "Home", (RosterJoin?)RosterJoin.AddedByStaff, (RosterLeave?)null),
                (ids["traded"], "Away", RosterJoin.Traded, null),
                (ids["quits"], "Home", null, RosterLeave.QuitSeasonEarly),
            }));
            Assert.That(season.RosterChanges[0].Gamertag, Is.EqualTo("Late"));
            Assert.That(Checks(season)[0], Is.EqualTo((OnATeam, true, (string?)null)));
        }
    }

    [Test]
    public async Task ARosterChangeDatedBack_IsAmongTheLatest_ByWhenItWasMade()
    {
        var added = await AddSeason(-20);
        var home = await AddTeamOf(added, "Home", "quits");
        var away = await AddTeamOf(added, "Away", "backdated");
        var ids = await Context.Users.ToDictionaryAsync(u => u.UserName!, u => u.Id);
        away.Leave(ids["backdated"], RosterLeave.RemovedByStaff, Now.AddDays(-12));
        home.Leave(ids["quits"], RosterLeave.QuitSeasonEarly, Now.AddDays(-3));
        await Context.SaveChangesAsync();
        home.Join(ids["backdated"], RosterJoin.AddedByStaff, Now.AddDays(-10));
        await Context.SaveChangesAsync();
        ((IAuditStamp)home.PlayerOf(ids["backdated"])!).CreatedAt = Now;
        await Context.SaveChangesAsync();

        var season = (await Get())!;

        Assert.That(season.RosterChanges.Select(c => c.At), Is.EqualTo(new List<DateTime> { Now.AddDays(-10), Now.AddDays(-3), Now.AddDays(-12) }));
    }

    [Test]
    public async Task ALeavingDatedBack_IsAmongTheLatest_ByWhenItWasRecorded()
    {
        var added = await AddSeason(-20);
        var home = await AddTeamOf(added, "Home", "first", "dated back");
        var ids = await Context.Users.ToDictionaryAsync(u => u.UserName!, u => u.Id);
        home.Leave(ids["first"], RosterLeave.QuitSeasonEarly, Now.AddDays(-3));
        home.Leave(ids["dated back"], RosterLeave.QuitSeasonEarly, Now.AddDays(-10));
        await Context.SaveChangesAsync();
        ((IAuditStamp)home.FormerPlayers.Single(p => p.UserID == ids["dated back"])).CreatedAt = Now;
        await Context.SaveChangesAsync();

        Assert.That((await Get())!.RosterChanges.Select(c => c.UserID), Is.EqualTo(new List<int> { ids["dated back"], ids["first"] }));
    }

    [Test]
    public async Task Ended_AsksForResultsAndChampions()
    {
        var added = await AddSeason(-200);
        await AddMatch(added, await AddTeam(added, "Home"), await AddTeam(added, "Away"));

        var season = await Get();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(season!.Stage, Is.EqualTo(SeasonStage.Ended));
            Assert.That(season.NextLabel, Is.Null);
            Assert.That(Checks(season), Is.EqualTo(new[] { ("Every match has a result", false, (string?)"1 without a result"), ("Champions recorded", false, null), ("Awards set up for voting, or given", false, "no award set up or given") }));
        }
    }

    [Test]
    public async Task Ended_AsksForAwards_UntilGiven_ThenForThemToBePublished()
    {
        var added = await AddSeason(-200);
        var user = await SignUp(added, "Seven");
        Assert.That(Checks((await Get())!).Last(), Is.EqualTo(("Awards set up for voting, or given", false, (string?)"no award set up or given")));

        var loaded = await Context.Seasons.WithAwards().SingleAsync(s => s.SeasonID == added.SeasonID);
        loaded.GiveAward("MVP", [new SeasonAwardWinner("MVP", "Seven", user.Id, null)]);
        loaded.GiveAward("Best Duo", [new SeasonAwardWinner("Best Duo", "Seven", user.Id, null)]);
        await Context.SaveChangesAsync();
        var drafts = Checks((await Get())!).TakeLast(2).ToArray();
        loaded.PublishAwards(Now.AddYears(1));
        await Context.SaveChangesAsync();
        var published = Checks((await Get())!).TakeLast(1).ToArray();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(drafts, Is.EqualTo(new[] { ("Awards set up for voting, or given", true, (string?)null), ("Awards published", false, "2 not published") }));
            Assert.That(published, Is.EqualTo(new[] { ("Awards set up for voting, or given", true, (string?)null) }));
            Assert.That((await Get())!.Checklist.Last().Link, Is.EqualTo($"/seasonAwardsEdit/{added.SeasonID}"));
        }
    }

    [Test]
    public async Task ARunningSeason_AsksForNoAwards_NorForDraftsToBePublished_UntilItsFinalIsDecided()
    {
        var added = await AddSeason(-20);
        var user = await SignUp(added, "Seven");
        var team = await AddTeam(added, "Champs");
        var loaded = await Context.Seasons.WithAwards().Include(s => s.PlayerChampionships).SingleAsync(s => s.SeasonID == added.SeasonID);
        loaded.GiveAward("MVP", [new SeasonAwardWinner("MVP", "Seven", user.Id, null)]);
        await Context.SaveChangesAsync();
        var during = Checks((await Get())!).Select(c => c.Item1).ToList();

        loaded.RecordChampions(team, [new ChampionMember(user.Id, "Seven", false)]);
        await Context.SaveChangesAsync();
        var decided = Checks((await Get())!).TakeLast(2).ToArray();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(during, Does.Not.Contain("Awards published").And.Not.Contain("Awards set up for voting, or given"));
            Assert.That(decided, Is.EqualTo(new[] { ("Awards set up for voting, or given", true, (string?)null), ("Awards published", false, "1 not published") }));
        }
    }

    [Test]
    public async Task Ended_WithAwardsPutToTheVoteButNeverOpened_StillAsksForThem_AndSaysWhichStepIsMissing()
    {
        var added = await AddSeason(-200);
        var loaded = await Context.Seasons.WithVoting().SingleAsync(s => s.SeasonID == added.SeasonID);
        loaded.SetUpVoting("MVP", AwardCandidates.Player);
        await Context.SaveChangesAsync();

        var last = Checks((await Get())!).Last();

        Assert.That((last.Item2, last.Item3), Is.EqualTo((false, (string?)"voting not opened")));
    }
}
