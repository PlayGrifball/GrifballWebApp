using GrifballWebApp.Application.Brackets;
using GrifballWebApp.Application.Calendar;
using GrifballWebApp.Application.Championships;
using GrifballWebApp.Application.HaloInfinite;
using GrifballWebApp.Application.Historical.Vods;
using GrifballWebApp.Application.MatchDetails;
using GrifballWebApp.Application.Profile;
using GrifballWebApp.Application.Queries;
using GrifballWebApp.Application.SeasonMatchPage;
using GrifballWebApp.Application.Seasons;
using GrifballWebApp.Application.StatFlags;
using GrifballWebApp.Application.Stats;
using GrifballWebApp.Application.TeamPage;
using GrifballWebApp.Application.Teams;
using GrifballWebApp.Application.TeamStandings;
using GrifballWebApp.Domain.Archive;
using GrifballWebApp.Domain.Halo;
using GrifballWebApp.Domain.League;
using GrifballWebApp.Domain.Players;
using GrifballWebApp.Domain.Shared;
using GrifballWebApp.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;

namespace GrifballWebApp.Integration.Test;

/// <summary>
/// Rosters after the draft (#883), on each database: staff's changes and what refuses them, and that a game keeps counting
/// for the team it was played for when a player leaves it, joins the other, or comes back.
/// </summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class RosterHistoryTests
{
    private const long Mover = 104;
    private static readonly string[] AllHome = ["GT101", "GT102", "GT103", "GT104"];

    private GrifballContext _context = null!;
    private FakeTimeProvider _time = null!;
    private RosterService _rosters = null!;
    private SeasonMatchTestData.Seeded _seeded = null!;

    [SetUp]
    public async Task SetUp()
    {
        _context = await TestDatabase.NewGrifballContext();
        _time = new FakeTimeProvider(DateTimeOffset.UtcNow.AddDays(1));
        _rosters = new RosterService(_context, new ContextDatabaseLocks(_context), _time);
        _seeded = await SeasonMatchTestData.SeedAsync(_context, bestOf: 5);
        _context.ChangeTracker.Clear();
    }

    [TearDown]
    public async Task TearDown() => await _context.DropDatabaseAndDispose();

    private DateTime Now => _time.GetUtcNow().UtcDateTime;
    private int Home => _seeded.Home.TeamID;
    private int Away => _seeded.Away.TeamID;

    private Task<int> UserOf(long xboxUserID) => _context.Users.Where(u => u.XboxUserID == xboxUserID).Select(u => u.Id).SingleAsync();

    /// <summary>A day later, as every change and game here is a day after the last.</summary>
    private void NextDay() => _time.Advance(TimeSpan.FromDays(1));

    private SeasonMatchService SeasonMatches()
    {
        var championships = new ChampionshipService(_context);
        return new SeasonMatchService(_context, Substitute.For<IDataPullService>(), new BracketService(_context, new TeamStandingsService(_context), championships), championships);
    }

    /// <summary>A game of the season match played now and reported: home's four (or these) beat away's.</summary>
    private async Task<Guid> Play(long[]? home = null, long[]? away = null)
    {
        var match = await SeasonMatchTestData.AddMatchAsync(_context, Now, home ?? SeasonMatchTestData.HomeXbox, Outcomes.Won, away ?? SeasonMatchTestData.AwayXbox, Outcomes.Lost);
        _context.ChangeTracker.Clear();
        await SeasonMatches().ReportMatch(_seeded.SeasonMatch.SeasonMatchID, match.MatchID);
        _context.ChangeTracker.Clear();
        NextDay();
        return match.MatchID;
    }

    /// <summary>The games each team has of the player's, by team (null: neither's).</summary>
    private async Task<List<(int? TeamID, int Games)>> GamesByTeam(long xboxUserID)
    {
        var userID = await UserOf(xboxUserID);
        var stats = await new SeasonStatsService(_context).GetAsync(seasonID: _seeded.Season.SeasonID);
        return [.. stats.Where(s => s.UserID == userID).OrderBy(s => s.TeamID).Select(s => (s.TeamID, s.GamesPlayed))];
    }

    private async Task Trade(long xboxUserID, int from, int to)
    {
        var userID = await UserOf(xboxUserID);
        (await _context.Teams.WithRoster().SingleAsync(t => t.TeamID == from)).Leave(userID, RosterLeave.Traded, Now);
        (await _context.Teams.WithRoster().SingleAsync(t => t.TeamID == to)).Join(userID, RosterJoin.Traded, Now);
        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();
        NextDay();
    }

    [Test]
    public async Task APlayerWhoLeaves_KeepsTheirGamesWithTheTeam_AndTheTeamItsScore()
    {
        var matchID = await Play();
        await _rosters.RemoveAsync(Home, await UserOf(Mover), RosterLeave.QuitSeasonEarly);
        _context.ChangeTracker.Clear();

        var page = (await SeasonMatches().GetSeasonMatchPage(_seeded.SeasonMatch.SeasonMatchID))!;
        var details = (await new MatchDetailsService(_context).GetAsync(matchID))!;
        var teamStats = await new SeasonService(_context, new SeasonStatsService(_context), new SeasonVisibility(_context)).GetSeasonPlayerStats(_seeded.Season.SeasonID, Home);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(await GamesByTeam(Mover), Is.EqualTo(new[] { ((int?)Home, 1) }));
            Assert.That(teamStats.Select(s => s.Gamertag), Is.EquivalentTo(AllHome), "The team's stats keep theirs");
            Assert.That(page.ReportedGames.Single().HomePlayers.Select(p => p.Gamertag), Is.EquivalentTo(AllHome));
            Assert.That(details.Teams.Single(t => t.TeamID == 0).SeasonTeamID, Is.EqualTo(Home));
        }
    }

    [Test]
    public async Task ATradedPlayer_HasTheGamesBeforeForOneTeam_AndThoseAfterForTheOther()
    {
        await Play();
        await Trade(Mover, Home, Away);
        // They now play against the team they left, for the one they joined
        long[] home = [.. SeasonMatchTestData.HomeXbox.Where(x => x != Mover)];
        long[] away = [.. SeasonMatchTestData.AwayXbox.Skip(1), Mover];
        await Play(home, away);

        var page = (await SeasonMatches().GetSeasonMatchPage(_seeded.SeasonMatch.SeasonMatchID))!;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(await GamesByTeam(Mover), Is.EquivalentTo(new[] { ((int?)Home, 1), (Away, 1) }));
            Assert.That((page.HomeTeamScore, page.AwayTeamScore), Is.EqualTo(((int?)2, (int?)0)));
            Assert.That(page.ReportedGames.Select(g => g.HomePlayers.Any(p => p.Gamertag == $"GT{Mover}")), Is.EqualTo(new List<bool> { true, false }));
        }
    }

    [Test]
    public async Task ThePlayersStints_AreNumberedByWhenTheyJoinedEachTeam_NotByTheTeamsIDs()
    {
        var mover = SeasonMatchTestData.AwayXbox[3];
        await Play();
        await Trade(mover, Away, Home);
        await Play([.. SeasonMatchTestData.HomeXbox.Skip(1), mover], [.. SeasonMatchTestData.AwayXbox.Take(3), SeasonMatchTestData.OtherXbox[0]]);
        var userID = await UserOf(mover);

        var stats = await new SeasonStatsService(_context).GetAsync(userID: userID);

        Assert.That(stats.OrderBy(s => s.StintIndex).Select(s => (s.StintIndex, s.TeamID)), Is.EqualTo(new[] { (1, (int?)Away), (2, Home) }));
    }

    [Test]
    public async Task APlayerWhoComesBack_HasTheGamesOfEachTimeOnTheTeam_NotTheOneBetween()
    {
        var userID = await UserOf(Mover);
        await Play();
        await _rosters.RemoveAsync(Home, userID, RosterLeave.QuitSeasonEarly);
        NextDay();
        // A substitute's game, for no roster of theirs
        await Play();
        await _rosters.AddAsync(Home, userID);
        NextDay();
        await Play();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(await GamesByTeam(Mover), Is.EquivalentTo(new[] { ((int?)Home, 2), (null, 1) }));
            Assert.That(await GamesByTeam(101), Is.EqualTo(new[] { ((int?)Home, 3) }), "One who stayed has them all");
        }
    }

    [Test]
    public async Task TheBoxScore_ScoresAsItWasPlayed_WhenHalfATeamMovedSince()
    {
        await Play();
        foreach (var moved in SeasonMatchTestData.HomeXbox.Take(3))
            await Trade(moved, Home, Away);

        // Scored again, with a game entered by hand
        await SeasonMatches().AddManualGame(_seeded.SeasonMatch.SeasonMatchID, new ManualGameRequestDto { GameVersionID = 1, HomeTeamScore = 5, AwayTeamScore = 3 });
        var page = (await SeasonMatches().GetSeasonMatchPage(_seeded.SeasonMatch.SeasonMatchID))!;

        using (Assert.EnterMultipleScope())
        {
            Assert.That((page.HomeTeamScore, page.AwayTeamScore), Is.EqualTo(((int?)2, (int?)0)));
            Assert.That(page.ReportedGames.Single(g => g.MatchID is not null).HomePlayers.Select(p => p.Gamertag), Is.EquivalentTo(AllHome));
        }
    }

    [Test]
    public async Task AGamePlayedBeforeTheyLeft_CanStillBeReported_AndEnteredByHand()
    {
        var userID = await UserOf(Mover);
        var match = await SeasonMatchTestData.AddMatchAsync(_context, Now, SeasonMatchTestData.HomeXbox, Outcomes.Won, SeasonMatchTestData.AwayXbox, Outcomes.Lost);
        NextDay();
        await _rosters.RemoveAsync(Home, userID, RosterLeave.Banned);
        _context.ChangeTracker.Clear();

        var possible = await SeasonMatches().GetPossibleMatches(_seeded.SeasonMatch.SeasonMatchID);
        var pulled = await SeasonMatches().PlayerXboxIDs(_seeded.SeasonMatch.SeasonMatchID);
        await SeasonMatches().ReportMatch(_seeded.SeasonMatch.SeasonMatchID, match.MatchID);
        _context.ChangeTracker.Clear();
        await SeasonMatches().AddManualGame(_seeded.SeasonMatch.SeasonMatchID, new ManualGameRequestDto
        {
            GameVersionID = 1, HomeTeamScore = 5, AwayTeamScore = 3,
            Players = [new ManualGamePlayerRequestDto { UserID = userID, IsHomeTeam = true, Kills = 1, Deaths = 1, Assists = 1, Goals = 1 }],
        });

        using (Assert.EnterMultipleScope())
        {
            Assert.That(possible.Single().HomeTeam.Players.Select(p => p.IsOnTeam), Is.All.True);
            Assert.That(pulled, Does.Contain(Mover), "Their games are looked through too");
            Assert.That(await GamesByTeam(Mover), Is.EqualTo(new[] { ((int?)Home, 2) }));
        }
    }

    [Test]
    public async Task Staff_AddAPlayer_ToOneTeamOfTheSeasonOnly()
    {
        var added = await _context.AddUser("late", gamertag: "Late");
        await _rosters.AddAsync(Home, added.Id);
        _context.ChangeTracker.Clear();

        var again = await Assert.ThrowsAsync<TeamServiceException>(() => _rosters.AddAsync(Home, added.Id));
        var other = await Assert.ThrowsAsync<TeamServiceException>(() => _rosters.AddAsync(Away, added.Id));
        var nobody = await Assert.ThrowsAsync<TeamServiceException>(() => _rosters.AddAsync(Away, 999999));
        var noTeam = await Assert.ThrowsAsync<TeamServiceException>(() => _rosters.AddAsync(999999, added.Id));

        var row = await _context.Teams.Rosters().SingleAsync(p => p.UserID == added.Id);
        using (Assert.EnterMultipleScope())
        {
            Assert.That((row.TeamID, row.JoinedBy), Is.EqualTo((Home, (RosterJoin?)RosterJoin.AddedByStaff)));
            Assert.That(row.JoinedAt, Is.EqualTo(Now).Within(TimeSpan.FromSeconds(1)));
            Assert.That(again!.Message, Is.EqualTo("That player is on the team already"));
            Assert.That(other!.Message, Is.EqualTo("That player is on Home Team: a player is on one team of a season"));
            Assert.That(nobody!.Message, Is.EqualTo("There is no such player"));
            Assert.That(noTeam!.Message, Is.EqualTo("There is no such team"));
        }
    }

    [Test]
    public async Task AReplacementAddedAfterTheirFirstGame_HasItCountForTheTeam_FromWhenTheyJoined()
    {
        var replacement = SeasonMatchTestData.OtherXbox[0];
        var user = User.Seed(userName: "replacement");
        user.TieToXbox(await _context.XboxUsers.SingleAsync(x => x.XboxUserID == replacement));
        _context.Users.Add(user);
        await _context.SaveChangesAsync();
        var played = Now;
        await Play(home: [101, 102, 103, replacement]);
        var before = await GamesByTeam(replacement);

        await _rosters.AddAsync(Home, user.Id, played.AddHours(-1));
        _context.ChangeTracker.Clear();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(before, Is.EqualTo(new[] { ((int?)null, 1) }), "Played as a substitute, until they are added");
            Assert.That(await GamesByTeam(replacement), Is.EqualTo(new[] { ((int?)Home, 1) }));
        }
    }

    [Test]
    public async Task ADecidedSeries_IsNotFlagged_WhenAReplacementIsAddedFromBeforeItsGames()
    {
        var replacement = SeasonMatchTestData.OtherXbox[0];
        var user = User.Seed(userName: "replacement");
        user.TieToXbox(await _context.XboxUsers.SingleAsync(x => x.XboxUserID == replacement));
        _context.Users.Add(user);
        await _context.SaveChangesAsync();
        var from = Now;
        for (var game = 0; game < 3; game++)
            await Play(home: [101, 102, 103, replacement]);

        await _rosters.AddAsync(Home, user.Id, from);
        _context.ChangeTracker.Clear();
        await new StatFlagService(_context).CheckSeriesGamesAsync(_seeded.SeasonMatch.SeasonMatchID);

        Assert.That(await _context.StatFlags.Where(f => f.Rule == StatFlagRule.SeriesDoesNotMatchGames).AnyAsync(), Is.False);
    }

    [Test]
    public async Task APlayerCantHaveJoined_BeforeTheSeason_InTheFuture_NorWhileOnAnotherTeam()
    {
        var userID = await UserOf(Mover);
        var left = Now;
        await _rosters.RemoveAsync(Home, userID, RosterLeave.QuitSeasonEarly);
        _context.ChangeTracker.Clear();
        NextDay();

        var early = await Assert.ThrowsAsync<TeamServiceException>(() => _rosters.AddAsync(Away, userID, Now.AddDays(-30)));
        var future = await Assert.ThrowsAsync<TeamServiceException>(() => _rosters.AddAsync(Away, userID, Now.AddHours(1)));
        var onHome = await Assert.ThrowsAsync<TeamServiceException>(() => _rosters.AddAsync(Away, userID, left.AddHours(-1)));
        var onThis = await Assert.ThrowsAsync<TeamServiceException>(() => _rosters.AddAsync(Home, userID, left.AddHours(-1)));
        _context.ChangeTracker.Clear();
        await _rosters.AddAsync(Away, userID, left.AddHours(1));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(early!.Message, Is.EqualTo("A player can't have joined before the season started"));
            Assert.That(future!.Message, Is.EqualTo("The time they joined can't be in the future"));
            Assert.That(onHome!.Message, Does.StartWith("That player was on a team of the season then"));
            Assert.That(onThis!.Message, Is.EqualTo(onHome.Message));
            Assert.That((await _context.Teams.Rosters().SingleAsync(p => p.UserID == userID)).JoinedAt, Is.EqualTo(left.AddHours(1)).Within(TimeSpan.FromSeconds(1)));
        }
    }

    [Test]
    public async Task Staff_ChangeTheCaptain_ThenTheOldOneMayLeave()
    {
        var (old, next, stranger) = (await UserOf(101), await UserOf(102), await UserOf(201));
        await _rosters.ChangeCaptainAsync(Home, old);
        _context.ChangeTracker.Clear();

        var captain = await Assert.ThrowsAsync<TeamServiceException>(() => _rosters.RemoveAsync(Home, old, RosterLeave.Banned));
        var already = await Assert.ThrowsAsync<TeamServiceException>(() => _rosters.ChangeCaptainAsync(Home, old));
        var notOnIt = await Assert.ThrowsAsync<TeamServiceException>(() => _rosters.ChangeCaptainAsync(Home, stranger));
        var reason = await Assert.ThrowsAsync<TeamServiceException>(() => _rosters.RemoveAsync(Home, next, RosterLeave.Traded));
        var away = await Assert.ThrowsAsync<TeamServiceException>(() => _rosters.RemoveAsync(Home, stranger, RosterLeave.Banned));
        _context.ChangeTracker.Clear();
        await _rosters.ChangeCaptainAsync(Home, next);
        _context.ChangeTracker.Clear();
        await _rosters.RemoveAsync(Home, old, RosterLeave.Banned);
        _context.ChangeTracker.Clear();

        var team = await _context.Teams.WithRosterHistory().SingleAsync(t => t.TeamID == Home);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(captain!.Message, Does.Contain("make another player captain first"));
            Assert.That(already!.Message, Is.EqualTo("That player is the captain already"));
            Assert.That(notOnIt!.Message, Does.StartWith("That player is not on the team"));
            Assert.That(reason!.Message, Does.StartWith("Say why they leave"));
            Assert.That(away!.Message, Is.EqualTo("That player is not on the team"));
            Assert.That(team.IsCaptainedBy(next), Is.True);
            Assert.That(team.FormerPlayers.Select(p => (p.UserID, p.LeftBecause)), Is.EqualTo(new[] { (old, RosterLeave.Banned) }));
        }
    }

    [Test]
    public async Task Staff_ChangeNoRoster_BeforeTheSeasonStarts_NorOfTheArchive()
    {
        var player = await _context.AddUser("late");
        var early = new RosterService(_context, new ContextDatabaseLocks(_context), new FakeTimeProvider(DateTimeOffset.UtcNow.AddDays(-30)));
        var notStarted = await Assert.ThrowsAsync<TeamServiceException>(() => early.AddAsync(Home, player.Id));
        var archive = await _context.AddSeason("Archive");
        _context.MarkImported(archive, "wb/sheet");
        var archived = Team.Imported(archive.SeasonID, "Relentless");
        _context.Teams.Add(archived);
        await _context.SaveChangesAsync();
        var imported = await Assert.ThrowsAsync<TeamServiceException>(() => _rosters.AddAsync(archived.TeamID, player.Id));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(notStarted!.Message, Does.StartWith("The season hasn't started"));
            Assert.That(imported!.Message, Does.StartWith("This season is from the archive"));
        }
    }

    [Test]
    public async Task TheDraftBoard_TakesNobodyOff_OnceTheSeasonsGamesHaveBegun()
    {
        var captain = await UserOf(101);
        await _rosters.ChangeCaptainAsync(Home, captain);
        await Play();
        var draft = new TeamService(_context, new ContextDatabaseLocks(_context));

        var refused = await Assert.ThrowsAsync<TeamServiceException>(async () =>
            await draft.RemovePlayerFromTeam(new RemovePlayerFromTeamRequestDto { SeasonID = _seeded.Season.SeasonID, CaptainID = captain, PersonID = await UserOf(Mover) }));

        Assert.That(refused!.Message, Does.StartWith("The season's games have begun").And.Contain("on the team's page"));
    }

    [Test]
    public async Task TheTeamPage_TheProfile_AndTheChanges_ShowWhoLeft()
    {
        var userID = await UserOf(Mover);
        await _rosters.RemoveAsync(Home, userID, RosterLeave.QuitSeasonEarly);
        _context.ChangeTracker.Clear();
        await _rosters.AddAsync(Away, userID);
        _context.ChangeTracker.Clear();

        var team = (await new TeamPageService(_context).GetAsync(Home))!;
        var joined = (await new TeamPageService(_context).GetAsync(Away))!;
        var changes = await RosterChanges.OfTeamAsync(_context, Home);
        var history = (await new DeploymentHistoryService(_context).GetAsync(userID))!;
        var franchise = (await new TeamHistoryService(_context, new SeasonVisibility(_context)).GetAsync(Home, SeasonViewer.Staff))!;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(team.Players, Has.Length.EqualTo(3));
            Assert.That(team.FormerPlayers.Select(p => (p.UserID, p.Gamertag, p.Traded)), Is.EqualTo(new[] { (userID, $"GT{Mover}", false) }));
            Assert.That(joined.Players.Single(p => p.UserID == userID).JoinedBy, Is.EqualTo(RosterJoin.AddedByStaff));
            Assert.That(changes.Select(c => (c.Gamertag, c.LeftBecause)), Is.EqualTo(new[] { ($"GT{Mover}", (RosterLeave?)RosterLeave.QuitSeasonEarly) }));
            Assert.That(history.OrderBy(h => h.TeamID).Select(h => (h.TeamID, h.LeftAt is not null)), Is.EqualTo(new[] { (Home, true), (Away, false) }));
            Assert.That(franchise.Players, Is.EqualTo(4), "One who left played for it too");
        }
    }

    [Test]
    public async Task ThePlayersCalendarAndVods_AreOfTheTimeTheyWereOnTheTeam()
    {
        var userID = await UserOf(Mover);
        await _rosters.RemoveAsync(Home, userID, RosterLeave.QuitSeasonEarly);
        var before = SeasonMatch.Seed(_seeded.Season.SeasonID, Home, Away, scheduledTime: Now.AddHours(-3));
        var after = SeasonMatch.Seed(_seeded.Season.SeasonID, Home, Away, scheduledTime: Now.AddHours(3));
        _context.SeasonMatches.AddRange(before, after);
        _context.Vods.AddRange(
            Vod.Seed("theirs", "Theirs", Now.AddHours(-2), VodMatchStatus.Auto, _seeded.Season.SeasonID, teamIDs: [Home]),
            Vod.Seed("late upload", "Late upload", Now.AddHours(2), VodMatchStatus.Auto, _seeded.Season.SeasonID, teamIDs: [Home]),
            Vod.Seed("later", "Later", Now.AddDays(8), VodMatchStatus.Auto, _seeded.Season.SeasonID, teamIDs: [Home]));
        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();

        var calendar = await new MatchCalendarService(_context, new SeasonVisibility(_context)).PlayerAsync(userID, "https://grif.test");
        var vods = await new VodService(_context, null!, Options.Create(new YouTubeOptions()), null!).ForPlayer(userID);
        var played = await SeasonRefDto.PlayedByAsync(_context, [userID], CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(calendar, Does.Contain(MatchCalendarService.Uid(before.SeasonMatchID)).And.Not.Contain(MatchCalendarService.Uid(after.SeasonMatchID)));
            Assert.That(vods.Select(v => v.YouTubeVideoID), Is.EqualTo(new List<string> { "late upload", "theirs" }));
            Assert.That(played[userID].Select(s => s.SeasonID), Is.EqualTo(new List<int> { _seeded.Season.SeasonID }));
        }
    }

    [Test]
    public async Task AMerge_MovesThePastTimesOnATeam()
    {
        var userID = await UserOf(Mover);
        await _rosters.RemoveAsync(Home, userID, RosterLeave.QuitSeasonEarly);
        var kept = await _context.AddUser("kept");
        _context.ChangeTracker.Clear();

        await new UserMergeService(_context, Substitute.For<ICurrentUserService>()).Merge(kept.Id, userID, new MergeOptions { TransferXbox = true }, CancellationToken.None);
        _context.ChangeTracker.Clear();

        var team = await _context.Teams.WithRosterHistory().SingleAsync(t => t.TeamID == Home);
        Assert.That(team.FormerPlayers.Select(p => p.UserID), Is.EqualTo(new[] { kept.Id }));
    }
}
