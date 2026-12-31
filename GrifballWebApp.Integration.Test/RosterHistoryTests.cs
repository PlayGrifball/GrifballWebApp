using GrifballWebApp.Application.Brackets;
using GrifballWebApp.Application.Calendar;
using GrifballWebApp.Application.Championships;
using GrifballWebApp.Application.HaloInfinite;
using GrifballWebApp.Application.Historical.Vods;
using GrifballWebApp.Application.MatchDetails;
using GrifballWebApp.Application.Profile;
using GrifballWebApp.Application.Queries;
using GrifballWebApp.Application.SeasonMatchPage;
using GrifballWebApp.Application.Signups;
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
using GrifballWebApp.Server.UserManagement;
using Microsoft.AspNetCore.Mvc;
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
        var championships = new ChampionshipService(_context, _time);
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

        // The season started the evening of that game, later than it was played
        var season = await _context.Seasons.SingleAsync(s => s.SeasonID == _seeded.Season.SeasonID);
        season.WithDates(seasonStart: played.AddHours(3), seasonEnd: played.AddDays(60));
        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();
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
            Assert.That(early!.Message, Is.EqualTo("A player can't have joined more than a day before the season started: no game of it can be that early"));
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
            Assert.That(notStarted!.Message, Does.StartWith("The draft isn't over yet: change the teams on the draft board"));
            Assert.That(imported!.Message, Does.StartWith("This season is from the archive"));
        }
    }

    [TestCase("remove a player")]
    [TestCase("move a player")]
    [TestCase("pick a player")]
    [TestCase("add a captain")]
    [TestCase("reorder the captains")]
    [TestCase("remove a captain")]
    public async Task TheDraftBoard_ChangesNoTeam_OnceTheDraftIsOver(string change)
    {
        var (captain, player, stranger) = (await UserOf(101), await UserOf(Mover), (await _context.AddUser("stranger")).Id);
        await _rosters.ChangeCaptainAsync(Home, captain);
        await _context.AddSignup(_seeded.Season, await _context.Users.SingleAsync(u => u.Id == stranger));
        await Play();
        var draft = new TeamService(_context, new ContextDatabaseLocks(_context));
        var seasonID = _seeded.Season.SeasonID;

        var refused = await Assert.ThrowsAsync<TeamServiceException>(() => change switch
        {
            "remove a player" => draft.RemovePlayerFromTeam(new RemovePlayerFromTeamRequestDto { SeasonID = seasonID, CaptainID = captain, PersonID = player }),
            "move a player" => draft.MovePlayerToTeam(new MovePlayerToTeamRequestDto { SeasonID = seasonID, PreviousCaptainID = captain, NewCaptainID = captain, PersonID = player, RoundNumber = 1 }),
            "pick a player" => draft.AddPlayerToTeam(new AddPlayerToTeamRequestDto { SeasonID = seasonID, CaptainID = captain, PersonID = stranger }, stranger),
            "add a captain" => draft.AddCaptain(new CaptainPlacementDto { SeasonID = seasonID, PersonID = stranger, OrderNumber = 1 }, resortOnly: false),
            "reorder the captains" => draft.AddCaptain(new CaptainPlacementDto { SeasonID = seasonID, PersonID = captain, OrderNumber = 1 }, resortOnly: true),
            _ => draft.RemoveCaptain(new RemoveCaptainDto { SeasonID = seasonID, PersonID = captain }),
        });

        Assert.That(refused!.Message, Does.StartWith("The draft is over").And.Contain("on the team's page"));
    }

    [Test]
    public async Task OnceAGameIsReported_StaffChangeRosters_ThoughTheSeasonHasntStarted()
    {
        var userID = await UserOf(Mover);
        await Play();
        // The season was moved to later since
        var season = await _context.Seasons.SingleAsync(s => s.SeasonID == _seeded.Season.SeasonID);
        season.WithDates(seasonStart: Now.AddDays(10), seasonEnd: Now.AddDays(60));
        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();

        await _rosters.RemoveAsync(Home, userID, RosterLeave.QuitSeasonEarly);
        _context.ChangeTracker.Clear();
        await _rosters.AddAsync(Away, userID);

        var page = (await new TeamPageService(_context, _time).GetAsync(Home))!;
        Assert.That((page.RosterOpen, page.Players.Length), Is.EqualTo((true, 3)));
    }

    [TestCase("added")]
    [TestCase("traded")]
    [TestCase("left")]
    public async Task OnceARosterWasChanged_ItStaysOpen_ThoughTheSeasonsStartIsMovedLater(string change)
    {
        var player = await _context.AddUser("late");
        var (mover, captain) = (await UserOf(Mover), await UserOf(101));
        if (change is "added")
            await _rosters.AddAsync(Home, player.Id);
        else if (change is "traded")
        {
            (await _context.Teams.WithRoster().SingleAsync(t => t.TeamID == Home)).Join(player.Id, RosterJoin.Traded, Now);
            await _context.SaveChangesAsync();
        }
        else
            await _rosters.RemoveAsync(Home, mover, RosterLeave.QuitSeasonEarly);
        _context.ChangeTracker.Clear();
        var season = await _context.Seasons.SingleAsync(s => s.SeasonID == _seeded.Season.SeasonID);
        season.WithDates(seasonStart: Now.AddDays(10), seasonEnd: Now.AddDays(60));
        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();

        var page = (await new TeamPageService(_context, _time).GetAsync(Home))!;

        Assert.That(page.RosterOpen, Is.True);
        Assert.That(() => _rosters.ChangeCaptainAsync(Home, captain), Throws.Nothing);
    }

    [Test]
    public async Task ThePageSaysWhetherStaffMayChangeTheRoster()
    {
        var early = new FakeTimeProvider(DateTimeOffset.UtcNow.AddDays(-30));

        using (Assert.EnterMultipleScope())
        {
            Assert.That((await new TeamPageService(_context, early).GetAsync(Home))!.RosterOpen, Is.False, "Not started: the draft board");
            Assert.That((await new TeamPageService(_context, _time).GetAsync(Home))!.RosterOpen, Is.True);
        }
    }

    [Test]
    public async Task AGameStartingTheMomentOfATrade_CountsForTheNewTeam_AndOneWithNoTimeForTheTeamNow()
    {
        var userID = await UserOf(Mover);
        long[] home = [.. SeasonMatchTestData.HomeXbox.Where(x => x != Mover)];
        long[] away = [.. SeasonMatchTestData.AwayXbox.Skip(1), Mover];
        var match = await SeasonMatchTestData.AddMatchAsync(_context, Now, home, Outcomes.Won, away, Outcomes.Lost);
        _context.ChangeTracker.Clear();
        (await _context.Teams.WithRoster().SingleAsync(t => t.TeamID == Home)).Leave(userID, RosterLeave.Traded, Now);
        (await _context.Teams.WithRoster().SingleAsync(t => t.TeamID == Away)).Join(userID, RosterJoin.Traded, Now);
        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();

        var then = (await SeriesPlayers.LoadAsync(_context, Home, Away)).At(match.StartTime);
        await SeasonMatches().ReportMatch(_seeded.SeasonMatch.SeasonMatchID, match.MatchID);
        _context.ChangeTracker.Clear();
        var atTheMoment = await GamesByTeam(Mover);
        await _context.Matches.Where(m => m.MatchID == match.MatchID).ExecuteUpdateAsync(m => m.SetProperty(x => x.StartTime, (DateTime?)null));
        var withNoTime = await GamesByTeam(Mover);

        using (Assert.EnterMultipleScope())
        {
            Assert.That((then.Home.Contains(Mover), then.Away.Contains(Mover)), Is.EqualTo((false, true)));
            Assert.That(atTheMoment, Is.EqualTo(new[] { ((int?)Away, 1) }));
            Assert.That(withNoTime, Is.EqualTo(new[] { ((int?)Away, 1) }));
            Assert.That((await SeriesPlayers.LoadAsync(_context, Home, Away)).At(null).Away, Does.Contain(Mover));
        }
    }

    [Test]
    public async Task APlayerWhoQuit_PlayedForAnotherTeam_AndIsRecordedLater_CountsForEachTeamInItsTime()
    {
        var userID = await UserOf(Mover);
        await Play();
        var quit = Now;
        NextDay();
        // Played for the other team while still on the first one's roster
        var match = await SeasonMatchTestData.AddMatchAsync(_context, Now, [.. SeasonMatchTestData.HomeXbox.Where(x => x != Mover)], Outcomes.Won,
            [.. SeasonMatchTestData.AwayXbox.Skip(1), Mover], Outcomes.Lost);
        NextDay();
        _context.ChangeTracker.Clear();

        var early = await Assert.ThrowsAsync<TeamServiceException>(() => _rosters.RemoveAsync(Home, userID, RosterLeave.QuitSeasonEarly, quit.AddDays(-60)));
        var future = await Assert.ThrowsAsync<TeamServiceException>(() => _rosters.RemoveAsync(Home, userID, RosterLeave.QuitSeasonEarly, Now.AddDays(1)));
        _context.ChangeTracker.Clear();
        await _rosters.RemoveAsync(Home, userID, RosterLeave.QuitSeasonEarly, quit);
        _context.ChangeTracker.Clear();
        await _rosters.AddAsync(Away, userID, quit.AddHours(1));
        _context.ChangeTracker.Clear();
        await SeasonMatches().ReportMatch(_seeded.SeasonMatch.SeasonMatchID, match.MatchID);
        _context.ChangeTracker.Clear();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(early!.Message, Is.EqualTo("That player can't have left before they joined the team"));
            Assert.That(future!.Message, Is.EqualTo("The time they left can't be in the future"));
            Assert.That(await GamesByTeam(Mover), Is.EquivalentTo(new[] { ((int?)Home, 1), (Away, 1) }));
        }
    }

    [Test]
    public async Task TwoStaff_AddingOnePlayerToTwoTeamsAtOnce_PutThemOnOne()
    {
        var player = await _context.AddUser("wanted");
        var contexts = Enumerable.Range(0, 6).Select(_ => _context.NewContextLike()).ToList();

        var results = await Task.WhenAll(contexts.Select(async (ctx, i) =>
        {
            try
            {
                await new RosterService(ctx, new ContextDatabaseLocks(ctx), _time).AddAsync(i % 2 == 0 ? Home : Away, player.Id);
                return null;
            }
            catch (TeamServiceException e)
            {
                return e.Message;
            }
        }));
        foreach (var ctx in contexts)
            await ctx.DisposeAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(await _context.Teams.Rosters().CountAsync(p => p.UserID == player.Id), Is.EqualTo(1));
            Assert.That(results.Count(r => r is null), Is.EqualTo(1), "One wins");
            Assert.That(results.OfType<string>(), Is.All.StartWith("That player is on "), "The others are told why");
        }
    }

    /// <summary>The merge page's options, all on but the accounts' own links (each user here has their own Xbox account).</summary>
    private static MergeTransfers EverythingMoves() => new()
    {
        TransferDiscord = false, TransferLogins = false, TransferXbox = false, TransferTeamPlayers = true, TransferExperiences = true, TransferSignups = true, DeleteMergeFrom = true,
    };

    /// <summary>The seeded match as the season's final, a single game.</summary>
    private async Task MakeItTheFinal()
    {
        _context.Add(MatchBracketInfo.Seed(seasonMatchID: _seeded.SeasonMatch.SeasonMatchID, roundNumber: 1, matchNumber: 1, homeTeamSeedNumber: 1, awayTeamSeedNumber: 2, bracket: Bracket.Winner));
        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();
    }

    private async Task<List<int>> TitleHolders() => await _context.Seasons.SelectMany(s => s.PlayerChampionships).Select(c => c.UserID).Order().ToListAsync();

    [Test]
    public async Task ATitle_StaysWithTheRosterThatWonIt_WhenAGameIsCorrectedAfterARosterChange()
    {
        await MakeItTheFinal();
        for (var game = 0; game < 3; game++)
            await Play();
        var champions = await TitleHolders();
        await _rosters.RemoveAsync(Home, await UserOf(Mover), RosterLeave.QuitSeasonEarly);
        await _rosters.AddAsync(Home, (await _context.AddUser("late")).Id);
        _context.ChangeTracker.Clear();

        await new ChampionshipService(_context, _time).AwardFromBracketAsync(_seeded.Season.SeasonID);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(champions, Has.Count.EqualTo(4));
            Assert.That(await TitleHolders(), Is.EqualTo(champions));
        }
    }

    [Test]
    public async Task ARosterCorrectedAfterTheFinal_CorrectsTheTitle()
    {
        // Mover quit before the final and a replacement played it, but neither is recorded when it is reported
        var replacement = SeasonMatchTestData.OtherXbox[0];
        var user = User.Seed(userName: "replacement");
        user.TieToXbox(await _context.XboxUsers.SingleAsync(x => x.XboxUserID == replacement));
        _context.Users.Add(user);
        await MakeItTheFinal();
        var mover = await UserOf(Mover);
        var captain = await UserOf(101);
        await _rosters.ChangeCaptainAsync(Home, captain);
        var quit = Now;
        NextDay();
        for (var game = 0; game < 3; game++)
            await Play(home: [101, 102, 103, replacement]);
        var reported = await TitleHolders();
        // Someone else captains the team since the final
        await _rosters.ChangeCaptainAsync(Home, await UserOf(102));
        _context.ChangeTracker.Clear();

        await _rosters.RemoveAsync(Home, mover, RosterLeave.QuitSeasonEarly, quit);
        _context.ChangeTracker.Clear();
        var afterLeaving = await TitleHolders();
        await _rosters.AddAsync(Home, user.Id, quit.AddHours(1));
        _context.ChangeTracker.Clear();

        List<int> played = [await UserOf(101), await UserOf(102), await UserOf(103), user.Id];
        using (Assert.EnterMultipleScope())
        {
            Assert.That(reported, Does.Contain(mover).And.Not.Contain(user.Id));
            Assert.That(afterLeaving, Does.Not.Contain(mover));
            Assert.That(await TitleHolders(), Is.EqualTo(played.Order()));
            Assert.That(await _context.Seasons.SelectMany(s => s.PlayerChampionships).Where(c => c.IsCaptain).Select(c => c.UserID).ToListAsync(), Is.EqualTo(new List<int> { captain }),
                "The title keeps the captain it had: the one who captains the team now is not who captained it then");
        }
    }

    [Test]
    public async Task ATitle_AndItsCaptain_StayAsTheyWere_WhenThePlayersChangeAfterTheFinal_AndAGameIsEdited()
    {
        var captain = await UserOf(101);
        await _rosters.ChangeCaptainAsync(Home, captain);
        await MakeItTheFinal();
        await Play();
        await Play();
        var byHand = new ManualGameRequestDto
        {
            GameVersionID = 1, HomeTeamScore = 5, AwayTeamScore = 3, PlayedAt = Now,
            Players = [new ManualGamePlayerRequestDto { UserID = await UserOf(Mover), IsHomeTeam = true, Kills = 1 }],
        };
        await SeasonMatches().AddManualGame(_seeded.SeasonMatch.SeasonMatchID, byHand);
        _context.ChangeTracker.Clear();
        var champions = await TitleHolders();
        NextDay();
        await _rosters.RemoveAsync(Home, await UserOf(Mover), RosterLeave.QuitSeasonEarly);
        _context.ChangeTracker.Clear();
        await _rosters.ChangeCaptainAsync(Home, await UserOf(102));
        _context.ChangeTracker.Clear();

        byHand.Players[0].Kills = 9;
        var recorded = await _context.RecordedGames.Select(g => g.RecordedGameID).SingleAsync();
        await SeasonMatches().EditManualGame(_seeded.SeasonMatch.SeasonMatchID, recorded, byHand);
        _context.ChangeTracker.Clear();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(champions, Has.Count.EqualTo(4));
            Assert.That(await TitleHolders(), Is.EqualTo(champions));
            Assert.That(await _context.Seasons.SelectMany(s => s.PlayerChampionships).Where(c => c.IsCaptain).Select(c => c.UserID).ToListAsync(), Is.EqualTo(new List<int> { captain }));
        }
    }

    [Test]
    public async Task ANewChampionsTitle_GoesToTheRosterOfTheDecidingMatch()
    {
        for (var game = 0; game < 3; game++)
            await Play();
        List<int> winners = [];
        foreach (var xbox in SeasonMatchTestData.HomeXbox)
            winners.Add(await UserOf(xbox));
        await _rosters.RemoveAsync(Home, await UserOf(Mover), RosterLeave.QuitSeasonEarly);
        await _rosters.AddAsync(Home, (await _context.AddUser("late")).Id);
        _context.ChangeTracker.Clear();
        await MakeItTheFinal();

        await new ChampionshipService(_context, _time).AwardFromBracketAsync(_seeded.Season.SeasonID);

        Assert.That(await TitleHolders(), Is.EqualTo(winners.Order()));
    }


    [Test]
    public async Task ATitle_OfSomeoneNotOnTheRosterAtTheFinal_IsKept_WhenAGameIsCorrectedLater()
    {
        // A merge with Transfer Team Players off leaves the title with the one kept, whose time on the team is not taken over
        await MakeItTheFinal();
        for (var game = 0; game < 3; game++)
            await Play();
        var merged = await _context.AddUser("kept");
        var season = await _context.Seasons.WithChampionships().SingleAsync(s => s.SeasonID == SeasonID);
        season.MergeTitles(await UserOf(Mover), merged.Id);
        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();
        var holders = await TitleHolders();

        await new ChampionshipService(_context, _time).AwardFromBracketAsync(SeasonID);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(holders, Does.Contain(merged.Id));
            Assert.That(await TitleHolders(), Is.EqualTo(holders));
        }
    }

    [Test]
    public async Task ATitle_OfSomeoneWhoLeftBeforeTheFinalsScheduledTime_IsKept_WhenAGameIsCorrectedLater()
    {
        // The final is decided by a forfeit, before its scheduled time
        var scheduled = Now.AddDays(5);
        await _context.SeasonMatches.Where(m => m.SeasonMatchID == _seeded.SeasonMatch.SeasonMatchID).ExecuteUpdateAsync(m => m.SetProperty(x => x.ScheduledTime, (DateTime?)scheduled));
        await MakeItTheFinal();
        await SeasonMatches().AwayForfeit(_seeded.SeasonMatch.SeasonMatchID);
        _context.ChangeTracker.Clear();
        var holders = await TitleHolders();
        NextDay();
        await _rosters.RemoveAsync(Home, await UserOf(Mover), RosterLeave.QuitSeasonEarly);
        _context.ChangeTracker.Clear();

        await new ChampionshipService(_context, _time).AwardFromBracketAsync(SeasonID);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(holders, Has.Count.EqualTo(4));
            Assert.That(await TitleHolders(), Is.EqualTo(holders), "They won it when it was decided, before they left");
        }
    }

    private int SeasonID => _seeded.Season.SeasonID;

    /// <summary>Before the season starts (it starts as the fixture is set up), as the draft is.</summary>
    private static DateTime BeforeTheSeason => DateTime.UtcNow.AddDays(-30);

    private Task<bool> DraftIsOver(DateTime at) => RosterRules.DraftIsOverAsync(_context, SeasonID, at);

    /// <summary>The captains locked and someone signed up with no team yet: the draft is on, before the season starts (or after, <paramref name="seasonStarted"/>).</summary>
    private async Task<(TeamService Draft, RosterService Staff, FakeTimeProvider Time, User Waiting, int Captain, int Commissioner)> TheDraftIsOn(bool seasonStarted = false)
    {
        var captain = await UserOf(101);
        await _rosters.ChangeCaptainAsync(Home, captain);
        _context.ChangeTracker.Clear();
        var time = seasonStarted ? _time : new FakeTimeProvider(BeforeTheSeason);
        var season = await _context.Seasons.SingleAsync(s => s.SeasonID == SeasonID);
        season.LockCaptains(true);
        var waiting = await _context.AddUser("waiting");
        _context.SeasonSignups.Add(SeasonSignup.Seed(SeasonID, waiting.Id, timestamp: new DateTime(2024, 12, 1)));
        var commissioner = await _context.AddUser("commish", commissioner: true);
        await _context.SaveChangesAsync();
        return (new TeamService(_context, new ContextDatabaseLocks(_context), time), new RosterService(_context, new ContextDatabaseLocks(_context), time), time, waiting, captain, commissioner.Id);
    }

    [Test]
    public async Task TheDraftIsOver_OnceTheSeasonHasStarted_AGameIsReported_OrEveryoneWhoSignedUpIsOnATeam()
    {
        var (draft, _, time, waiting, captain, commissioner) = await TheDraftIsOn();
        var early = time.GetUtcNow().UtcDateTime;
        var states = new List<(string, bool)> { ("someone has no team", await DraftIsOver(early)) };

        await draft.AddPlayerToTeam(new AddPlayerToTeamRequestDto { SeasonID = SeasonID, CaptainID = captain, PersonID = waiting.Id }, commissioner);
        states.Add(("everyone is on a team", await DraftIsOver(early)));
        (await _context.Seasons.SingleAsync(s => s.SeasonID == SeasonID)).LockCaptains(false);
        await _context.SaveChangesAsync();
        states.Add(("the captains are unlocked", await DraftIsOver(early)));
        states.Add(("the season has started, the captains unlocked", await DraftIsOver(Now)));
        var open = (Before: await RosterRules.StaffMayChangeAsync(_context, SeasonID, early), Started: await RosterRules.StaffMayChangeAsync(_context, SeasonID, Now));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(states, Is.EqualTo(new[] { ("someone has no team", false), ("everyone is on a team", true), ("the captains are unlocked", false), ("the season has started, the captains unlocked", false) }), "The date alone doesn't end a draft");
            Assert.That(open, Is.EqualTo((false, true)), "Change roster opens with the draft being over or the season's start");
        }
    }

    [Test]
    public async Task ChangeRoster_OpensTheMomentTheBoardCloses_AndOnceARosterWasChangedItStaysClosed()
    {
        var (draft, staff, time, waiting, captain, commissioner) = await TheDraftIsOn();
        var page = () => new TeamPageService(_context, time).GetAsync(Home);
        var newcomer = await _context.AddUser("newcomer");
        var before = (Open: (await page())!.RosterOpen, Staff: await Assert.ThrowsAsync<TeamServiceException>(() => staff.AddAsync(Home, newcomer.Id)));

        await draft.AddPlayerToTeam(new AddPlayerToTeamRequestDto { SeasonID = SeasonID, CaptainID = captain, PersonID = waiting.Id }, commissioner);
        var at = (Open: (await page())!.RosterOpen, Board: await Assert.ThrowsAsync<TeamServiceException>(() => draft.RemovePlayerFromTeam(new RemovePlayerFromTeamRequestDto { SeasonID = SeasonID, CaptainID = captain, PersonID = waiting.Id })));
        await staff.AddAsync(Home, newcomer.Id);
        // Someone signs up late, and the captains are unlocked: the draft is not back on
        var late = await _context.AddUser("late");
        _context.SeasonSignups.Add(SeasonSignup.Seed(SeasonID, late.Id, timestamp: new DateTime(2024, 12, 2)));
        (await _context.Seasons.SingleAsync(s => s.SeasonID == SeasonID)).LockCaptains(false);
        await _context.SaveChangesAsync();
        var after = (Open: (await page())!.RosterOpen, Board: await Assert.ThrowsAsync<TeamServiceException>(() => draft.AddPlayerToTeam(new AddPlayerToTeamRequestDto { SeasonID = SeasonID, CaptainID = captain, PersonID = late.Id }, commissioner)));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(before.Open, Is.False);
            Assert.That(before.Staff!.Message, Does.StartWith("The draft isn't over yet"));
            Assert.That(at.Open, Is.True);
            Assert.That(at.Board!.Message, Is.EqualTo(TeamService.DraftOver));
            Assert.That(after.Open, Is.True);
            Assert.That(after.Board!.Message, Is.EqualTo(TeamService.DraftOverForGood), "A roster change was made: unlocking the captains no longer reopens it");
        }
    }


    [Test]
    public async Task ADraftStillRunning_WhenTheSeasonStarts_KeepsItsBoard_UntilTheFirstChangeRoster()
    {
        var (draft, staff, time, waiting, captain, commissioner) = await TheDraftIsOn(seasonStarted: true);
        var page = () => new TeamPageService(_context, time).GetAsync(Home);
        var newcomer = await _context.AddUser("newcomer");
        var late = await _context.AddUser("late");
        _context.SeasonSignups.Add(SeasonSignup.Seed(SeasonID, late.Id, timestamp: new DateTime(2024, 12, 2)));
        await _context.SaveChangesAsync();
        var both = (Roster: (await page())!.RosterOpen, Over: await draft.IsDraftOver(SeasonID));

        await draft.AddPlayerToTeam(new AddPlayerToTeamRequestDto { SeasonID = SeasonID, CaptainID = captain, PersonID = waiting.Id }, commissioner);
        await staff.AddAsync(Home, newcomer.Id);
        var refused = await Assert.ThrowsAsync<TeamServiceException>(() => draft.AddPlayerToTeam(new AddPlayerToTeamRequestDto { SeasonID = SeasonID, CaptainID = captain, PersonID = late.Id }, commissioner));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(both, Is.EqualTo((true, false)), "Both places work, the draft not being over");
            Assert.That(refused!.Message, Is.EqualTo(TeamService.DraftOverForGood), "The first use of Change roster closed the board for good");
        }
    }

    [Test]
    public async Task ASeasonWithNoCaptainsYet_ThoughItsStartHasPassed_StillHasItsBoard()
    {
        var season = await _context.AddSeason("Tournament");
        var captain = await _context.AddUser("tournament captain");
        await _context.AddSignup(season, captain);
        var draft = new TeamService(_context, new ContextDatabaseLocks(_context), _time);

        var teamName = await draft.AddCaptain(new CaptainPlacementDto { SeasonID = season.SeasonID, PersonID = captain.Id, OrderNumber = 1 }, resortOnly: false);

        Assert.That(teamName, Is.Not.Null);
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task ALateSignup_OnARealDatabase_WithAClockThatMoves_LeavesTheDraftOver(bool byStaff)
    {
        var (draft, _, time, waiting, captain, commissioner) = await TheDraftIsOn();
        var early = time.GetUtcNow().UtcDateTime;
        await draft.AddPlayerToTeam(new AddPlayerToTeamRequestDto { SeasonID = SeasonID, CaptainID = captain, PersonID = waiting.Id }, commissioner);
        var late = await _context.AddUser("late", gamertag: "LateOne");
        var season = await _context.Seasons.SingleAsync(s => s.SeasonID == SeasonID);
        season.WithDates(signupsOpen: early.AddDays(-30), signupsClose: early.AddDays(5), draftStart: early.AddDays(-1), seasonStart: early.AddDays(10), seasonEnd: early.AddDays(60));
        await _context.SaveChangesAsync();
        time.AutoAdvanceAmount = TimeSpan.FromMilliseconds(10);

        await using (var stamped = Stamped(time))
        {
            var signups = new SignupsService(stamped, time, new ContextDatabaseLocks(stamped));
            var request = new SignupRequestDto { SeasonID = SeasonID, UserID = late.Id };
            if (byStaff)
                await signups.AddSignupByStaff(request);
            else
                await signups.UpsertSignup(request);
        }
        _context.ChangeTracker.Clear();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(await DraftIsOver(early.AddMinutes(1)), Is.True, "the late signup doesn't count");
            Assert.That(await RosterRules.OpenToStaffAsync(_context, [SeasonID], early.AddMinutes(1)), Is.EqualTo(new[] { SeasonID }));
        }
    }

    /// <summary>A context on the test's database that stamps its rows (CreatedAt) by <paramref name="time"/>, as the app's does by its clock.</summary>
    private GrifballContext Stamped(TimeProvider time)
        => new(TestDatabase.Options(_context.Database.GetConnectionString()!).AddInterceptors(new AuditInterceptor(Substitute.For<ICurrentUserService>(), time)).Options);

    [Test]
    public async Task ALateSignup_AfterTheLastPick_LeavesTheDraftOver_AndStaffPutThemOnATeamWithChangeRoster()
    {
        var (draft, staff, time, waiting, captain, commissioner) = await TheDraftIsOn();
        var early = time.GetUtcNow().UtcDateTime;
        await draft.AddPlayerToTeam(new AddPlayerToTeamRequestDto { SeasonID = SeasonID, CaptainID = captain, PersonID = waiting.Id }, commissioner);
        var late = await _context.AddUser("late", gamertag: "LateOne");

        await using (var stamped = Stamped(time))
            await new SignupsService(stamped, time, new ContextDatabaseLocks(stamped)).AddSignupByStaff(new SignupRequestDto { SeasonID = SeasonID, UserID = late.Id });
        _context.ChangeTracker.Clear();
        var over = await DraftIsOver(early);
        var boardRefused = await Assert.ThrowsAsync<TeamServiceException>(() => draft.AddPlayerToTeam(new AddPlayerToTeamRequestDto { SeasonID = SeasonID, CaptainID = captain, PersonID = late.Id }, commissioner));
        var trades = await RosterRules.OpenToStaffAsync(_context, [SeasonID], early);
        await staff.AddAsync(Home, late.Id);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(over, Is.True, "a finished draft stays over");
            Assert.That(boardRefused!.Message, Is.EqualTo(TeamService.DraftOver));
            Assert.That(trades, Is.EqualTo(new[] { SeasonID }), "the several-seasons query trades use says the same");
            Assert.That(await _context.Teams.AnyAsync(t => t.TeamID == Home && t.TeamPlayers.Any(p => p.UserID == late.Id)), Is.True);
        }
    }

    [Test]
    public async Task AnImportedSeasonsDraft_IsOver_SoItsBoardChangesNothing()
    {
        var archive = await _context.AddSeason("Archive");
        _context.MarkImported(archive, "wb/sheet");
        var captain = await _context.AddUser("archive captain");
        await _context.AddSignup(archive, captain);
        await _context.SaveChangesAsync();
        var draft = new TeamService(_context, new ContextDatabaseLocks(_context), _time);

        var over = await RosterRules.DraftIsOverAsync(_context, archive.SeasonID, Now);
        var refused = await Assert.ThrowsAsync<TeamServiceException>(() => draft.AddCaptain(new CaptainPlacementDto { SeasonID = archive.SeasonID, PersonID = captain.Id, OrderNumber = 1 }, resortOnly: false));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(over, Is.True);
            Assert.That(await draft.IsDraftOver(archive.SeasonID), Is.True);
            Assert.That(await draft.DraftEnding(archive.SeasonID), Is.EqualTo(DraftEnd.Archive), "Unlocking the captains of a season from the archive reopens nothing");
            Assert.That(refused!.Message, Is.EqualTo(TeamService.DraftOverArchive));
            Assert.That(await _context.Teams.AnyAsync(t => t.SeasonID == archive.SeasonID), Is.False);
        }
    }

    [TestCase("everyone is picked", DraftEnd.Reopenable)]
    [TestCase("staff added a player", DraftEnd.ForGood)]
    [TestCase("a game was reported", DraftEnd.ForGood)]
    public async Task TheBoard_TellsStaffToUnlockTheCaptains_OnlyWhenThatWouldReopenIt(string state, DraftEnd ending)
    {
        var (draft, staff, _, waiting, captain, commissioner) = await TheDraftIsOn();
        var running = await draft.DraftEnding(SeasonID);
        await draft.AddPlayerToTeam(new AddPlayerToTeamRequestDto { SeasonID = SeasonID, CaptainID = captain, PersonID = waiting.Id }, commissioner);
        if (state is "staff added a player")
            await staff.AddAsync(Home, (await _context.AddUser("newcomer")).Id);
        else if (state is "a game was reported")
            await Play();

        var refused = await Assert.ThrowsAsync<TeamServiceException>(() => draft.RemovePlayerFromTeam(new RemovePlayerFromTeamRequestDto { SeasonID = SeasonID, CaptainID = captain, PersonID = waiting.Id }));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(running, Is.EqualTo(DraftEnd.Running), "A draft that is not over has nothing to reopen");
            Assert.That(await draft.DraftEnding(SeasonID), Is.EqualTo(ending));
            Assert.That(refused!.Message, Is.EqualTo(ending is DraftEnd.Reopenable ? TeamService.DraftOver : TeamService.DraftOverForGood));
            Assert.That(TeamService.DraftOver, Does.Contain("unlock the captains"));
            Assert.That(TeamService.DraftOverForGood, Does.StartWith("The draft is over").And.Not.Contain("unlock"));
            Assert.That(TeamService.DraftOverArchive, Does.StartWith("This season is from the archive").And.Not.Contain("Change roster").And.Not.Contain("unlock"));
        }
    }

    [Test]
    public async Task TheDraftBoard_SaysTheOldCaptainWasTheCaptain_NotThatTheyJoinedAfterTheDraft()
    {
        var season = await _context.AddSeason("Tournament");
        var (oldCaptain, pick) = (await _context.AddUser("old captain"), await _context.AddUser("pick"));
        var team = Team.Drafted(season.SeasonID, "Tournament Team", oldCaptain.Id, 1, Now);
        _context.Teams.Add(team);
        await _context.SaveChangesAsync();
        team.SetCaptain(oldCaptain.Id);
        team.Draft(pick.Id, Now);
        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();
        (await _context.Teams.WithRoster().SingleAsync(t => t.TeamID == team.TeamID)).ChangeCaptain(pick.Id);
        await _context.SaveChangesAsync();
        var draft = new TeamService(_context, new ContextDatabaseLocks(_context), _time);

        var refused = await Assert.ThrowsAsync<TeamServiceException>(() => draft.RemovePlayerFromTeam(new RemovePlayerFromTeamRequestDto { SeasonID = season.SeasonID, CaptainID = pick.Id, PersonID = oldCaptain.Id }));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(refused!.Message, Is.EqualTo(TeamService.FormerCaptain));
            Assert.That(TeamService.FormerCaptain, Does.Contain("captain").And.Not.Contain("joined the team after the draft"));
        }
    }

    [Test]
    public async Task ATradeClosesTheBoardForGood_AndAnArchiveSeasonsDraftIsOverButNeverOpen_ForOneSeasonAndSeveral()
    {
        var archive = await _context.AddSeason("Archive");
        _context.MarkImported(archive, "wb/sheet");
        await _context.SaveChangesAsync();
        var (_, _, time, _, _, _) = await TheDraftIsOn();
        var early = time.GetUtcNow().UtcDateTime;
        int[] both = [SeasonID, archive.SeasonID];
        var running = await RosterRules.OpenToStaffAsync(_context, both, early);

        await Trade(Mover, Home, Away);
        (await _context.Seasons.SingleAsync(s => s.SeasonID == SeasonID)).LockCaptains(false);
        await _context.SaveChangesAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(running, Is.Empty, "Trades wait for the draft, and the archive has none");
            Assert.That(await RosterRules.DraftEndAsync(_context, SeasonID, early), Is.EqualTo(DraftEnd.ForGood), "Unlocking the captains doesn't undo a trade");
            Assert.That(await RosterRules.OpenToStaffAsync(_context, both, early), Is.EqualTo(new[] { SeasonID }));
            Assert.That(await RosterRules.OpenToStaffAsync(_context, both, Now), Is.EqualTo(new[] { SeasonID }), "Not once its start has passed either");
            Assert.That(await RosterRules.DraftEndAsync(_context, archive.SeasonID, Now), Is.EqualTo(DraftEnd.Archive));
            Assert.That(await RosterRules.DraftIsOverAsync(_context, archive.SeasonID, Now), Is.True);
            Assert.That(await RosterRules.StaffMayChangeAsync(_context, archive.SeasonID, Now), Is.False);
        }
    }

    [Test]
    public async Task TheTeamPage_SaysWhetherTheDraftBoardStillWorks()
    {
        var (draft, _, time, waiting, captain, commissioner) = await TheDraftIsOn();
        var page = () => new TeamPageService(_context, time).GetAsync(Home);
        var running = (await page())!.DraftOpen;

        await draft.AddPlayerToTeam(new AddPlayerToTeamRequestDto { SeasonID = SeasonID, CaptainID = captain, PersonID = waiting.Id }, commissioner);
        var over = (await page())!.DraftOpen;

        Assert.That((running, over), Is.EqualTo((true, false)), "Open while players are waiting to be picked, closed once the draft is over");
    }

    [Test]
    public async Task ATitle_OfSomeoneWhoLeftTheDayAfterAFinalForfeitedEarly_IsKept_WhenTheLeavingIsRecordedAfterItsScheduledTime()
    {
        // The final is forfeited five days before it was due
        await _context.SeasonMatches.Where(m => m.SeasonMatchID == _seeded.SeasonMatch.SeasonMatchID).ExecuteUpdateAsync(m => m.SetProperty(x => x.ScheduledTime, (DateTime?)Now.AddDays(5)));
        await MakeItTheFinal();
        await SeasonMatches().AwayForfeit(_seeded.SeasonMatch.SeasonMatchID);
        _context.ChangeTracker.Clear();
        var mover = await UserOf(Mover);
        var holders = await TitleHolders();
        var left = Now.AddDays(1);
        // The leaving is recorded once the scheduled time has passed, with its own date
        _time.Advance(TimeSpan.FromDays(7));

        await _rosters.RemoveAsync(Home, mover, RosterLeave.QuitSeasonEarly, left);
        _context.ChangeTracker.Clear();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(holders, Does.Contain(mover));
            Assert.That(await TitleHolders(), Is.EqualTo(holders), "They were on the team when the final was decided, not when it was due");
        }
    }

    [Test]
    public async Task ADatedChange_OnATeamThatDidNotWinIt_TakesNoTitle()
    {
        await MakeItTheFinal();
        for (var game = 0; game < 3; game++)
            await Play();
        // A title the champions' team B won, held by one now on team A (a merge without Transfer Team Players)
        var onAway = await UserOf(SeasonMatchTestData.AwayXbox[1]);
        var season = await _context.Seasons.WithChampionships().SingleAsync(s => s.SeasonID == SeasonID);
        season.MergeTitles(await UserOf(Mover), onAway);
        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();
        var holders = await TitleHolders();

        await _rosters.RemoveAsync(Away, onAway, RosterLeave.QuitSeasonEarly, Now.AddHours(-2));
        _context.ChangeTracker.Clear();

        Assert.That(await TitleHolders(), Is.EqualTo(holders), "Nothing changed about the team that won it");
    }

    [Test]
    public async Task ACorrectedTitle_AlwaysHasACaptain_TheTeamsIfTheyHoldIt()
    {
        var oldCaptain = await UserOf(101);
        await _rosters.ChangeCaptainAsync(Home, oldCaptain);
        await MakeItTheFinal();
        var before = Now;
        NextDay();
        for (var game = 0; game < 3; game++)
            await Play();
        // The captain quit before the final, which was not recorded: another captains the team, and the old one goes with a date
        var next = await UserOf(102);
        await _rosters.ChangeCaptainAsync(Home, next);
        _context.ChangeTracker.Clear();

        await _rosters.RemoveAsync(Home, oldCaptain, RosterLeave.QuitSeasonEarly, before);
        _context.ChangeTracker.Clear();

        Assert.That(await _context.Seasons.SelectMany(s => s.PlayerChampionships).Where(c => c.IsCaptain).Select(c => c.UserID).ToListAsync(), Is.EqualTo(new List<int> { next }));
    }
    [Test]
    public async Task APlayerAdded_WhoDidNotSignUp_IsAddedAllTheSame_AndTheReplySaysSo()
    {
        var signedUp = await _context.AddUser("signed");
        await _context.AddSignup(_seeded.Season, signedUp);
        var unsigned = await _context.AddUser("unsigned");

        var (yes, no) = (await _rosters.AddAsync(Home, signedUp.Id), await _rosters.AddAsync(Away, unsigned.Id));

        Assert.That((yes, no, await _context.Teams.Rosters().CountAsync(p => p.UserID == signedUp.Id || p.UserID == unsigned.Id)), Is.EqualTo((true, false, 2)));
    }

    [Test]
    public async Task TheTeamPage_ShowsEveryoneWhyAPlayerLeft_AndWhen()
    {
        await _rosters.RemoveAsync(Home, await UserOf(Mover), RosterLeave.Banned);
        _context.ChangeTracker.Clear();
        await Trade(102, Home, Away);

        var page = (await new TeamPageService(_context, _time).GetAsync(Home))!;

        Assert.That(page.FormerPlayers.Select(p => (p.Gamertag, p.LeftBecause)), Is.EquivalentTo(new[] { ($"GT{Mover}", RosterLeave.Banned), ("GT102", RosterLeave.Traded) }));
    }
    [Test]
    public async Task AMerge_OfTwoWhoWereOnDifferentTeamsAtOnce_IsRefused_ThoughOneHasLeft_AndTellsSysadminsWhatToDo()
    {
        var (kept, gone) = (await UserOf(101), await UserOf(201));
        await _rosters.RemoveAsync(Away, gone, RosterLeave.RemovedByStaff);
        _context.ChangeTracker.Clear();
        var merges = new UserMergeService(_context, Substitute.For<ICurrentUserService>());

        var refused = await Assert.ThrowsAsync<MergeConflictException>(() => merges.Merge(kept, gone, new MergeOptions(), CancellationToken.None));
        _context.ChangeTracker.Clear();
        var page = await new UserManagementController(null!, merges).MergeUser(new MergeRequest { MergeToId = kept, MergeFromId = gone, MergeOptions = EverythingMoves() }, CancellationToken.None);
        var onTheMergePage = ((ProblemDetails)((ObjectResult)page).Value!).Detail;
        _context.ChangeTracker.Clear();
        await merges.Merge(kept, gone, new MergeOptions { TransferTeamPlayers = false }, CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            // Players joining their own accounts read it too: what clashes, and nothing only a sysadmin can do
            Assert.That(refused!.Message, Does.Contain("Home Team").And.Contain("Away Team").And.Not.Contain("Transfer Team Players"));
            Assert.That(onTheMergePage, Does.Contain("Home Team").And.Contain("turn off Transfer Team Players"));
            Assert.That(await _context.Teams.Memberships().Where(m => m.UserID == kept).Select(m => m.TeamID).ToListAsync(), Is.EqualTo(new List<int> { Home }));
        }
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
            Assert.That(team.FormerPlayers.Select(p => (p.UserID, p.Gamertag, p.LeftBecause)), Is.EqualTo(new[] { (userID, $"GT{Mover}", RosterLeave.QuitSeasonEarly) }));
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
