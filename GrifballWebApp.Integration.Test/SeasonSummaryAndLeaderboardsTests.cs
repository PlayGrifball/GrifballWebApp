using GrifballWebApp.Infrastructure;
using GrifballWebApp.Server.Leaderboards;
using GrifballWebApp.Server.Seasons;
using GrifballWebApp.Domain.Archive;
using GrifballWebApp.Domain.Halo;
using GrifballWebApp.Domain.League;
using GrifballWebApp.Domain.Players;
using GrifballWebApp.Domain.Shared;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using GrifballWebApp.Application.EventOrganizer;
using GrifballWebApp.Application.Historical;
using GrifballWebApp.Application.Leaderboards;
using GrifballWebApp.Application.Search;
using GrifballWebApp.Application.Seasons;
using GrifballWebApp.Application.TeamPage;

namespace GrifballWebApp.Integration.Test;

/// <summary>
/// The season pages' summary and stats, the archive's catalog and the all-time leaderboards: one set of endpoints over
/// the app's tables, for seasons imported from the historical archive and played in the app alike.
/// </summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class SeasonSummaryAndLeaderboardsTests
{
    private GrifballContext _context;
    private SeasonService _service;
    private const string Source = "https://docs.google.com/spreadsheets/d/test";
    private static long _nextXuid = 900_000;
    private static readonly string[] expected = new[] { "Bomb Squad", "relentless" };
    private static readonly string[] expectedArray = new[] { "Summer League 2010 (Pro)", "Summer League 2011 (Open)" };
    private static readonly string[] expectedArray0 = new[] { "Respawners" };
    private static readonly string[] expectedArray1 = new[] { "Summer League 2010 (Pro)" };

    [SetUp]
    public async Task Setup()
    {
        _context = await TestDatabase.NewGrifballContext();
        _service = new SeasonService(_context, new GrifballWebApp.Application.Stats.SeasonStatsService(_context), new GrifballWebApp.Application.Seasons.SeasonVisibility(_context));
    }

    [TearDown]
    public async Task TearDown() => await _context.DropDatabaseAndDispose();

    private async Task<Season> AddSeason(string name, int year, bool historical, string? division = null)
    {
        var season = Season.Seed(seasonName: name, gameVersionID: 1, division: division, historicalSourceID: historical ? "wb/" + name : null, historicalSourceUrl: historical ? Source : null).WithDates(signupsOpen: new DateTime(year, 1, 1, 0, 0, 0, DateTimeKind.Utc), signupsClose: new DateTime(year, 1, 1, 0, 0, 0, DateTimeKind.Utc), draftStart: new DateTime(year, 1, 1, 0, 0, 0, DateTimeKind.Utc), seasonStart: new DateTime(year, 1, 1, 0, 0, 0, DateTimeKind.Utc), seasonEnd: new DateTime(year, 12, 31, 0, 0, 0, DateTimeKind.Utc));
        _context.Seasons.Add(season);
        await _context.SaveChangesAsync();
        return season;
    }

    private async Task<User> AddUser(string gamertag, bool xbox = false)
    {
        var user = User.Seed(userName: "u-" + gamertag.Replace(" ", ""), displayName: gamertag);
        if (xbox)
            user.TieToXbox(XboxUser.FromXbox(Interlocked.Increment(ref _nextXuid), gamertag + " Now"));
        _context.Users.Add(user);
        await _context.SaveChangesAsync();
        return user;
    }

    private async Task<Team> AddTeam(Season season, string name, int? wins, int? losses, params User[] players)
    {
        var team = Team.Seed(seasonID: season.SeasonID, teamName: name, recordedWins: wins, recordedLosses: losses);
        foreach (var player in players)
            team.AddPlayer(player.Id);
        _context.Teams.Add(team);
        await _context.SaveChangesAsync();
        return team;
    }

    private static PlayerSeasonStat Stat(Season season, User user, Team? team, int goals, bool playoffs = false, bool combined = false, int stint = 1, int gameVersionID = 1)
        => PlayerSeasonStat.FromSheet(season.SeasonID, user.Id, gameVersionID,
            new StatSheetTotals { Gamertag = user.DisplayName!, GamesPlayed = 10, Goals = goals, Kills = goals * 10, Deaths = 20, CarrierKills = goals },
            team?.TeamID, stint, playoffs, combined);

    /// <summary>Summer League 2010: two teams, Relentless the Pro champions (captained by Captain R), and their stats.</summary>
    private async Task<(Season Season, Team Champs, Team Bench, User Captain, User Runner, User Benchy)> SeedHistorical()
    {
        var season = await AddSeason("Summer League 2010", 2010, historical: true, division: "Pro");
        var captain = await AddUser("Captain R");
        var runner = await AddUser("Runner", xbox: true);
        var benchy = await AddUser("Benchy");
        var champs = await AddTeam(season, "Relentless", 9, 1, captain, runner);
        var bench = await AddTeam(season, "Benchwarmers", 1, 9, benchy);
        _context.PlayerSeasonStats.AddRange(Stat(season, captain, champs, 12), Stat(season, runner, champs, 3), Stat(season, benchy, bench, 7),
            Stat(season, runner, champs, 2, playoffs: true));
        await _context.SaveChangesAsync();
        await _context.SeedChampionsAsync(season.SeasonID, "Pro", champs.TeamID,
            [new ChampionMember(runner.Id, "Runner", false), new ChampionMember(captain.Id, "Captain R", true)], 1);
        _context.ChangeTracker.Clear();
        return (season, champs, bench, captain, runner, benchy);
    }

    [Test]
    public async Task SeasonSummary_OfAHistoricalSeason_HasItsSource_Champions_AndWhatItLacks()
    {
        var (season, champs, _, captain, runner, _) = await SeedHistorical();

        var summary = (await new SeasonController(_service).GetSeasonSummary(season.SeasonID, CancellationToken.None)).Value!;

        using (Assert.EnterMultipleScope())
        {
            Assert.That((summary.SeasonName, summary.Year, summary.LeagueName, summary.GameVersionName, summary.Division),
                Is.EqualTo(("Summer League 2010", 2010, "AGLA", "Halo 3", "Pro")));
            Assert.That((summary.IsHistorical, summary.HistoricalSourceUrl), Is.EqualTo((true, Source)));
            Assert.That((summary.TeamCount, summary.SignupCount, summary.MatchCount, summary.BracketMatchCount, summary.PlayerStatCount), Is.EqualTo((2, 0, 0, 0, 4)));
            var champion = summary.Champions.Single();
            Assert.That((champion.Tier, champion.TeamID, champion.TeamName), Is.EqualTo(("Pro", champs.TeamID, "Relentless")));
            Assert.That(champion.Roster.Select(p => (p.UserID, p.Gamertag, p.IsCaptain)), Is.EqualTo(new[] { (captain.Id, "Captain R", true), (runner.Id, "Runner", false) }), "Captain first");
        }
    }

    [Test]
    public async Task SeasonSummary_NotFound()
    {
        var result = await new SeasonController(_service).GetSeasonSummary(404, CancellationToken.None);
        result.AssertProblem(Microsoft.AspNetCore.Http.StatusCodes.Status404NotFound, "There is no such season");
    }

    [Test]
    public async Task SeasonPlayerStats_MostGoalsFirst_WithTheirTeams()
    {
        var (season, champs, bench, _, _, _) = await SeedHistorical();

        var stats = await new SeasonController(_service).GetSeasonPlayerStats(season.SeasonID, null, CancellationToken.None);

        Assert.That(stats.Select(s => (s.Gamertag, s.Goals, s.TeamID, s.TeamName, s.IsPlayoffs, s.Source)), Is.EqualTo(new[]
        {
            ("Captain R", 12, (int?)champs.TeamID, "Relentless", false, "Recorded"),
            ("Benchy", 7, (int?)bench.TeamID, "Benchwarmers", false, "Recorded"),
            ("Runner", 3, (int?)champs.TeamID, "Relentless", false, "Recorded"),
            ("Runner", 2, (int?)champs.TeamID, "Relentless", true, "Recorded"),
        }));
    }

    [Test]
    public async Task SeasonList_EverySeasonStartedSoFar_HistoricalOrNot_LatestFirst()
    {
        var (historical, champs, _, _, _, _) = await SeedHistorical();
        var live = await AddSeason("Autumn Brawl", DateTime.UtcNow.Year - 1, historical: false);
        var player = await AddUser("Live Player");
        await AddTeam(live, "Live Team", null, null, player);
        var future = await AddSeason("Next Year", DateTime.UtcNow.Year + 1, historical: false);

        var catalog = (await new SeasonController(_service).GetSeasons(new SeasonListFilter(), CancellationToken.None)).Results;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(catalog.Select(c => c.SeasonID), Is.EqualTo(new[] { live.SeasonID, historical.SeasonID }), "Not one that has not started");
            Assert.That(catalog.Select(c => (c.IsHistorical, c.HistoricalSourceUrl)), Is.EqualTo(new[] { (false, (string?)null), (true, Source) }));
            Assert.That(catalog.Select(c => (c.TeamCount, c.PlayerCount)), Is.EqualTo(new[] { (1, 1), (2, 3) }));
            Assert.That(catalog[1].Champions.Single().TeamID, Is.EqualTo(champs.TeamID));
            Assert.That(catalog[0].Champions, Is.Empty);
        }
    }

    [Test]
    public async Task SeasonList_FiltersByLeagueGameAndWhetherEnded_AndPages()
    {
        var gwl = await _context.Leagues.SingleAsync(l => l.Slug == "gwl");
        var old = await AddSeason("Summer League 2010", 2010, historical: true);
        var current = await AddSeason("Now", DateTime.UtcNow.Year, historical: false);
        var other = await AddSeason("GWL Season 8", 2012, historical: true);
        other.Edited(leagueID: gwl.LeagueID, gameVersionID: 2);
        await _context.SaveChangesAsync();
        var controller = new SeasonController(_service);
        async Task<int[]> Ids(SeasonListFilter filter) => (await controller.GetSeasons(filter, CancellationToken.None)).Results.Select(s => s.SeasonID).ToArray();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(await Ids(new SeasonListFilter { Ended = true }), Is.EqualTo(new[] { other.SeasonID, old.SeasonID }));
            Assert.That(await Ids(new SeasonListFilter { Ended = false }), Is.EqualTo(new[] { current.SeasonID }));
            Assert.That(await Ids(new SeasonListFilter { LeagueID = gwl.LeagueID }), Is.EqualTo(new[] { other.SeasonID }));
            Assert.That(await Ids(new SeasonListFilter { GameVersionID = 1 }), Is.EqualTo(new[] { current.SeasonID, old.SeasonID }));
            Assert.That(await Ids(new SeasonListFilter { SortColumn = "seasonName", SortDirection = GrifballWebApp.Application.Dtos.SortDirection.Asc }), Is.EqualTo(new[] { other.SeasonID, current.SeasonID, old.SeasonID }));
            var page = await controller.GetSeasons(new SeasonListFilter { PageSize = 1, PageNumber = 2 }, CancellationToken.None);
            Assert.That((page.TotalCount, page.Results.Single().SeasonID), Is.EqualTo((3, other.SeasonID)));
            var currentItem = (await controller.GetSeasons(new SeasonListFilter { Ended = false }, CancellationToken.None)).Results.Single();
            Assert.That(currentItem.HasEnded, Is.False);
        }
    }

    [Test]
    public async Task SeasonList_FiltersByYear_AndListsTeamNames()
    {
        var old = await AddSeason("Summer League 2010", 2010, historical: true);
        var other = await AddSeason("GWL Season 8", 2012, historical: true);
        await AddTeam(old, "relentless", null, null);
        await AddTeam(old, "Bomb Squad", null, null);
        var controller = new SeasonController(_service);
        async Task<SeasonListItemDto[]> Seasons(int? year) => (await controller.GetSeasons(new SeasonListFilter { Year = year }, CancellationToken.None)).Results.ToArray();

        using (Assert.EnterMultipleScope())
        {
            Assert.That((await Seasons(2010)).Select(s => s.SeasonID), Is.EqualTo(new[] { old.SeasonID }));
            Assert.That((await Seasons(2012)).Select(s => s.SeasonID), Is.EqualTo(new[] { other.SeasonID }));
            Assert.That(await Seasons(2009), Is.Empty);
            var all = await Seasons(null);
            Assert.That(all.Select(s => s.SeasonID), Is.EqualTo(new[] { other.SeasonID, old.SeasonID }));
            Assert.That(all.Single(s => s.SeasonID == old.SeasonID).TeamNames, Is.EqualTo(expected), "Alphabetical, any case");
            Assert.That(all.Single(s => s.SeasonID == other.SeasonID).TeamNames, Is.Empty);
        }
    }

    [Test]
    public async Task Leaderboards_TitlesAndCareerTotals_OverEverySeason()
    {
        var (first, _, _, captain, runner, benchy) = await SeedHistorical();
        // Relentless again, a later season (the app's own), won by a new roster
        var later = await AddSeason("Summer League 2011", 2011, historical: false);
        var newPlayer = await AddUser("Newcomer");
        var relentless = await AddTeam(later, "relentless", null, null, captain, newPlayer);
        _context.PlayerSeasonStats.AddRange(Stat(later, captain, relentless, 5), Stat(later, benchy, null, 30, combined: true));
        await _context.SaveChangesAsync();
        await _context.SeedChampionsAsync(later.SeasonID, "Open", relentless.TeamID, null, null);
        _context.ChangeTracker.Clear();

        var boards = await new LeaderboardsController(new GrifballWebApp.Application.Leaderboards.LeaderboardsService(_context, new GrifballWebApp.Application.Stats.SeasonStatsService(_context), new GrifballWebApp.Application.LateLeague.MatchmakingStatsService(_context), new Microsoft.Extensions.Caching.Distributed.MemoryDistributedCache(Microsoft.Extensions.Options.Options.Create(new Microsoft.Extensions.Caching.Memory.MemoryDistributedCacheOptions())), Microsoft.Extensions.Logging.Abstractions.NullLogger<GrifballWebApp.Application.Leaderboards.LeaderboardsService>.Instance)).GetLeaderboards(null, CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(boards.RingLeaders.First().UserID, Is.EqualTo(captain.Id));
            Assert.That(boards.RingLeaders.First().RingsCount, Is.EqualTo(2));
            Assert.That(boards.RingLeaders.First().Titles.Select(t => $"{t.SeasonName} ({t.Tier})"), Is.EqualTo(expectedArray));
            Assert.That(boards.RingLeaders.Single(r => r.UserID == runner.Id).Gamertag, Is.EqualTo("Runner Now"), "Their current gamertag");
            var dynasty = boards.Dynasties.Single();
            Assert.That((dynasty.TeamName, dynasty.LatestTeamID, dynasty.LatestSeasonID, dynasty.ChampionshipsCount, dynasty.SeasonsActive),
                Is.EqualTo(("relentless", relentless.TeamID, later.SeasonID, 2, 2)), "One name across seasons, linked to its latest title");
            Assert.That(boards.GoalLeaders.Select(g => (g.UserID, g.StatValue)), Is.EqualTo(new[] { (benchy.Id, 37), (captain.Id, 17), (runner.Id, 5) }),
                "A combined row (a sheet with the regular season and playoffs together, the season's only row) counts");
            Assert.That(boards.GoalLeaders[1].PerGame, Is.EqualTo(0.85m));
            Assert.That(boards.GoalLeaders[1].SeasonsCount, Is.EqualTo(2));
            Assert.That(boards.GamesPlayedLeaders.First().PerGame, Is.Null);
            Assert.That(boards.KillLeaders.First().SecondaryStat, Does.EndWith("K/D"));
            Assert.That(boards.CarrierStopLeaders.Select(c => c.UserID), Does.Contain(benchy.Id));
        }
    }

    [Test]
    public async Task SeasonList_AndSummary_CarryTheFormat_AndFilterByIt()
    {
        var league = await AddSeason("League 2015", 2015, historical: false);
        var respawn = await AddSeason("Respawn 2016", 2016, historical: false);
        respawn.Edited(format: SeasonFormat.Tournament);
        await _context.SaveChangesAsync();
        var controller = new SeasonController(_service);
        async Task<int[]> Ids(SeasonFormat? format) => (await controller.GetSeasons(new SeasonListFilter { Format = format }, CancellationToken.None)).Results.Select(s => s.SeasonID).ToArray();

        var all = (await controller.GetSeasons(new SeasonListFilter(), CancellationToken.None)).Results;
        var summary = (await controller.GetSeasonSummary(respawn.SeasonID, CancellationToken.None)).Value!;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(all.Select(s => (s.SeasonID, s.Format)), Is.EqualTo(new[]
            {
                (respawn.SeasonID, SeasonFormat.Tournament), (league.SeasonID, SeasonFormat.LeagueSeason),
            }));
            Assert.That(await Ids(SeasonFormat.Tournament), Is.EqualTo(new[] { respawn.SeasonID }));
            Assert.That(await Ids(SeasonFormat.LeagueSeason), Is.EqualTo(new[] { league.SeasonID }));
            Assert.That(await Ids(null), Has.Length.EqualTo(2));
            Assert.That(summary.Format, Is.EqualTo(SeasonFormat.Tournament));
        }
    }

    [Test]
    public async Task Leaderboards_Dynasties_AreFranchises_AsTheFranchisePageHasThem()
    {
        // Two archived seasons whose champions were both "Team 1", and Relentless winning both too (spelled two ways)
        var first = await AddSeason("Archive 2015", 2015, historical: true);
        var second = await AddSeason("Archive 2016", 2016, historical: true);
        var a = await AddUser("Player A");
        var b = await AddUser("Player B");
        var team1First = await AddTeam(first, "Team 1", null, null, a);
        var team1Second = await AddTeam(second, " team 1", null, null, b);
        var relentlessFirst = await AddTeam(first, "Relentless", null, null, b);
        var relentlessSecond = await AddTeam(second, "relentless  ", null, null, a);
        await _context.SeedChampionsAsync(first.SeasonID, "Pro", team1First.TeamID, null, null);
        await _context.SeedChampionsAsync(second.SeasonID, "Pro", team1Second.TeamID, null, null);
        await _context.SeedChampionsAsync(first.SeasonID, "Open", relentlessFirst.TeamID, null, null);
        await _context.SeedChampionsAsync(second.SeasonID, "Open", relentlessSecond.TeamID, null, null);
        _context.ChangeTracker.Clear();

        var dynasties = (await NewLeaderboardsController().GetLeaderboards(null, CancellationToken.None)).Dynasties;
        var history = new TeamHistoryService(_context, new GrifballWebApp.Application.Seasons.SeasonVisibility(_context));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(dynasties.Select(d => (d.LatestTeamID, d.ChampionshipsCount)), Is.EquivalentTo(new[]
            {
                (relentlessSecond.TeamID, 2), (team1First.TeamID, 1), (team1Second.TeamID, 1),
            }), "A placeholder name is each season's own team; a real name is one franchise across seasons");
            // Each dynasty is its franchise page's franchise: the same teams and titles
            foreach (var dynasty in dynasties)
            {
                var franchise = (await history.GetAsync(dynasty.LatestTeamID))!;
                Assert.That(franchise.Seasons.Select(s => s.TeamID), Is.EquivalentTo(dynasty.Titles.Select(t => t.TeamID).Distinct()));
                Assert.That(franchise.Championships, Is.EqualTo(dynasty.ChampionshipsCount));
            }
        }
    }

    [Test]
    public async Task Leaderboards_TitleCounts_AreOfTheFormatsChosen()
    {
        var (_, _, _, captain, _, _) = await SeedHistorical();
        var respawn = await AddSeason("Respawn 2012", 2012, historical: false);
        respawn.Edited(format: SeasonFormat.Tournament);
        await _context.SaveChangesAsync();
        var winners = await AddTeam(respawn, "Respawners", null, null, captain);
        await _context.SeedChampionsAsync(respawn.SeasonID, "Open", winners.TeamID, null, null);
        _context.ChangeTracker.Clear();
        var controller = NewLeaderboardsController();

        var every = await controller.GetLeaderboards(null, CancellationToken.None);
        var tournaments = await controller.GetLeaderboards([LeaderboardFilter.Tournament], CancellationToken.None);
        var leagues = await controller.GetLeaderboards([LeaderboardFilter.LeagueSeason], CancellationToken.None);
        var both = await controller.GetLeaderboards([LeaderboardFilter.Tournament, LeaderboardFilter.LeagueSeason], CancellationToken.None);
        var lateLeague = await controller.GetLeaderboards([LeaderboardFilter.LateLeague], CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(every.RingLeaders.Single(r => r.UserID == captain.Id).RingsCount, Is.EqualTo(2), "Pro 2010 and Respawn");
            Assert.That(tournaments.RingLeaders.Select(r => (r.UserID, r.RingsCount)), Is.EqualTo(new[] { (captain.Id, 1) }));
            Assert.That(tournaments.Dynasties.Select(d => d.TeamName), Is.EqualTo(expectedArray0));
            Assert.That(leagues.RingLeaders.Single(r => r.UserID == captain.Id).Titles.Select(t => $"{t.SeasonName} ({t.Tier})"), Is.EqualTo(expectedArray1));
            Assert.That(both.RingLeaders.Select(r => (r.UserID, r.RingsCount)), Is.EqualTo(every.RingLeaders.Select(r => (r.UserID, r.RingsCount))), "Both season formats: every title");
            Assert.That(lateLeague.RingLeaders.Concat<object>(lateLeague.Dynasties), Is.Empty, "Late League has no titles");
        }
    }

    [Test]
    public async Task Leaderboards_GoalsKillsAndGames_AreAcrossGames()
    {
        var player = await AddUser("Two Games");
        var halo3 = await AddSeason("Halo 3 2010", 2010, historical: true);
        var reach = await AddSeason("Reach 2011", 2011, historical: true);
        reach.Edited(gameVersionID: 2);
        var reachStat = Stat(reach, player, null, 4, gameVersionID: 2);
        _context.PlayerSeasonStats.AddRange(Stat(halo3, player, null, 6), reachStat);
        await _context.SaveChangesAsync();

        var boards = await NewLeaderboardsController().GetLeaderboards(null, CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(boards.GoalLeaders.Select(g => (g.StatValue, g.GameVersionName)), Is.EqualTo(new[] { (10, (string?)null) }), "6 + 4 goals, one career");
            Assert.That(boards.KillLeaders.Select(k => (k.StatValue, k.GameVersionName)), Is.EqualTo(new[] { (100, (string?)null) }), "60 + 40 kills, one career");
            Assert.That(boards.GamesPlayedLeaders.Single().StatValue, Is.EqualTo(20));
        }
    }

    [Test]
    public async Task Leaderboards_StatBoards_FilterByFormat()
    {
        var player = await AddUser("Format Player");
        var league = await AddSeason("League 2020", 2020, historical: true);
        var tournament = await AddSeason("Respawn 2021", 2021, historical: false);
        tournament.Edited(format: SeasonFormat.Tournament);
        _context.PlayerSeasonStats.AddRange(Stat(league, player, null, 6), Stat(tournament, player, null, 4));
        await _context.SaveChangesAsync();
        var controller = NewLeaderboardsController();

        var all = await controller.GetLeaderboards(null, CancellationToken.None);
        var leagues = await controller.GetLeaderboards([LeaderboardFilter.LeagueSeason], CancellationToken.None);
        var tournaments = await controller.GetLeaderboards([LeaderboardFilter.Tournament], CancellationToken.None);
        var lateLeague = await controller.GetLeaderboards([LeaderboardFilter.LateLeague], CancellationToken.None);
        var tournamentRank = (await controller.GetPlayerRank(null, player.Id, [LeaderboardFilter.Tournament], CancellationToken.None)).Value!;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(all.GoalLeaders.Single().StatValue, Is.EqualTo(10));
            Assert.That(leagues.GoalLeaders.Single().StatValue, Is.EqualTo(6));
            Assert.That(tournaments.GoalLeaders.Single().StatValue, Is.EqualTo(4));
            Assert.That(lateLeague.GoalLeaders, Is.Empty, "No Late League games");
            Assert.That(all.StatBoards.First(b => b.Id == "goals").Leaders.Single().Value, Is.EqualTo(10m));
            Assert.That(leagues.StatBoards.First(b => b.Id == "goals").Leaders.Single().Value, Is.EqualTo(6m));
            Assert.That(tournaments.StatBoards.First(b => b.Id == "goals").Leaders.Single().Value, Is.EqualTo(4m));
            Assert.That(lateLeague.StatBoards, Is.Empty, "No Late League games");
            Assert.That(tournamentRank.Goals.StatValue, Is.EqualTo(4));
            Assert.That(tournamentRank.GamesPlayed.StatValue, Is.EqualTo(10));
        }
    }

    private static readonly string[] ExpectedWinsTieBreak = ["HalfGrab", "Alpha", "Zulu"];

    [Test]
    public async Task Leaderboards_StatBoards_OmitsAllZeroBoards_AndHandlesPartialExtrasAndTieBreaks()
    {
        var zeroAll = await AddUser("ZeroAll");
        var zeroEven = await AddUser("ZeroEven");
        var bTie = await AddUser("Zulu");
        var aTie = await AddUser("Alpha");
        var halfGrab = await AddUser("HalfGrab");
        var season1 = await AddSeason("Extras S1", 2020, historical: true);
        var season2 = await AddSeason("Extras S2", 2021, historical: true);

        // ZeroAll & ZeroEven have 50+ GP with 0 goals/kills/wins/stops -> all-zero boards omit those cards;
        // ZeroAll also has {"grabs":0} to exercise grabs == 0 with grabLines.Count > 0.
        _context.PlayerSeasonStats.AddRange(
            PlayerSeasonStat.Seed(
                new StatSheetTotals { Gamertag = "ZeroAll", GamesPlayed = 55, Wins = 0, Losses = 55, Kills = 0, Deaths = 10, Goals = 0, Assists = 0, CarrierKills = 0, Punches = 0, SwordKills = 0, ExtendedMetricsJson = """{"grabs":0}""" },
                season1.SeasonID, zeroAll.Id, 1),
            PlayerSeasonStat.Seed(
                new StatSheetTotals { Gamertag = "ZeroEven", GamesPlayed = 50, Wins = 0, Losses = 50, Kills = 5, Deaths = 5, Goals = 0, Assists = 0, CarrierKills = 0, Punches = 5 },
                season1.SeasonID, zeroEven.Id, 1),
            // Same Kills, Wins, Goals -> Alpha beats Zulu by ordinal gamertag tie-breaker; Punches combined with null row in season2
            PlayerSeasonStat.Seed(
                new StatSheetTotals { Gamertag = "Zulu", GamesPlayed = 50, Wins = 10, Kills = 40, Deaths = 20, Goals = 12, Punches = 8, SwordKills = null, CarrierKills = 10 },
                season1.SeasonID, bTie.Id, 1),
            PlayerSeasonStat.Seed(
                new StatSheetTotals { Gamertag = "Zulu", GamesPlayed = 5, Wins = 0, Kills = 0, Deaths = 0, Goals = 0, Punches = null, SwordKills = 3 },
                season2.SeasonID, bTie.Id, 1),
            PlayerSeasonStat.Seed(
                new StatSheetTotals { Gamertag = "Alpha", GamesPlayed = 50, Wins = 10, Kills = 40, Deaths = 20, Goals = 12, Punches = 4, SwordKills = null, CarrierKills = 10 },
                season1.SeasonID, aTie.Id, 1),
            // HalfGrab has 60 GP total (only 30 with grabs): included in grabs count, excluded from grab averages (< 50 grab games)
            PlayerSeasonStat.Seed(
                new StatSheetTotals { Gamertag = "HalfGrab", GamesPlayed = 30, Wins = 15, Kills = 60, Deaths = 30, Goals = 20, ExtendedMetricsJson = """{"grabs":25}""" },
                season1.SeasonID, halfGrab.Id, 1),
            PlayerSeasonStat.Seed(
                new StatSheetTotals { Gamertag = "HalfGrab", GamesPlayed = 30, Wins = 15, Kills = 60, Deaths = 30, Goals = 20 },
                season2.SeasonID, halfGrab.Id, 1));
        await _context.SaveChangesAsync();

        var boards = await NewLeaderboardsController().GetLeaderboards(null, CancellationToken.None);
        var byId = boards.StatBoards.ToDictionary(b => b.Id);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(byId["wins"].Leaders.Select(l => l.Gamertag).ToArray(),
                Is.EqualTo(ExpectedWinsTieBreak), "Wins tie-break: HalfGrab on 30, then Alpha before Zulu");
            Assert.That(byId["kdSpread"].Leaders.First(l => l.Gamertag == "ZeroEven").ValueText, Is.EqualTo("0"), "0 K/D spread formats without +");
            Assert.That(byId["punches"].Leaders.First(l => l.Gamertag == "Zulu").Value, Is.EqualTo(8m), "Null punches in season 2 merges cleanly");
            Assert.That(byId["swordKills"].Leaders.Single().Value, Is.EqualTo(3m));
            Assert.That(byId["grabs"].Leaders.Single().Gamertag, Is.EqualTo("HalfGrab"), "ZeroAll with grabs=0 is excluded; HalfGrab shows total grabs");
            Assert.That(byId.ContainsKey("battingAverage"), Is.False, "HalfGrab has only 30 grab games (< 50)");
            Assert.That(byId.ContainsKey("scoringAverage"), Is.False);
            Assert.That(byId.ContainsKey("combinedAverage"), Is.False);
        }
    }

    [Test]
    public async Task Leaderboards_StatBoards_OmitsWinPercentBoard_WhenAllQualifiedPlayersHaveZeroWins_AndCapsAt50()
    {
        var season = await AddSeason("AllZeroWinsAndCap", 2022, historical: true);
        for (var i = 1; i <= 52; i++)
        {
            var u = await AddUser($"Player{i:D2}");
            _context.PlayerSeasonStats.Add(PlayerSeasonStat.Seed(
                new StatSheetTotals { Gamertag = $"Player{i:D2}", GamesPlayed = 55, Wins = 0, Losses = 55, Kills = i, Deaths = 0, Goals = i, CarrierKills = 0, Punches = 0 },
                season.SeasonID, u.Id, 1));
        }
        await _context.SaveChangesAsync();

        var boards = await NewLeaderboardsController().GetLeaderboards(null, CancellationToken.None);
        var byId = boards.StatBoards.ToDictionary(b => b.Id);

        using (Assert.EnterMultipleScope())
        {
            // All 52 players qualify (55 >= 50 GP) and have 0 wins (WinPercent == 0m) and 0 stops/G (StopsPerGame == 0.00m) -> rows.All(r => r.Value == 0)
            Assert.That(byId.ContainsKey("winPercent"), Is.False, "All-zero rate board omitted");
            Assert.That(byId.ContainsKey("stopsPerGame"), Is.False, "All-zero stops/game board omitted");
            Assert.That(byId.ContainsKey("kdRatio"), Is.False, "0 deaths yields null K/D ratio");
            Assert.That(byId["goals"].Leaders, Has.Count.EqualTo(50), "Top 50 cap applied");
        }
    }

    private LeaderboardsController NewLeaderboardsController() =>
        new(new GrifballWebApp.Application.Leaderboards.LeaderboardsService(
            _context,
            new GrifballWebApp.Application.Stats.SeasonStatsService(_context),
            new GrifballWebApp.Application.LateLeague.MatchmakingStatsService(_context),
            new Microsoft.Extensions.Caching.Distributed.MemoryDistributedCache(Microsoft.Extensions.Options.Options.Create(new Microsoft.Extensions.Caching.Memory.MemoryDistributedCacheOptions())), Microsoft.Extensions.Logging.Abstractions.NullLogger<GrifballWebApp.Application.Leaderboards.LeaderboardsService>.Instance));

    [Test]
    public async Task Leaderboards_AssignRanks_WithTies_StandardCompetitionRanking()
    {
        var season = await AddSeason("Winter League 2011", 2011, historical: true);
        var p1 = await AddUser("Player One");
        var p2 = await AddUser("Player Two");
        var p3 = await AddUser("Player Three");

        // p1 and p2 tied with 10 goals, p3 has 5 goals
        _context.PlayerSeasonStats.AddRange(
            Stat(season, p1, null, 10),
            Stat(season, p2, null, 10),
            Stat(season, p3, null, 5)
        );
        await _context.SaveChangesAsync();

        var controller = NewLeaderboardsController();
        var boards = await controller.GetLeaderboards(null, CancellationToken.None);

        var goals = boards.GoalLeaders;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(goals, Has.Count.EqualTo(3));
            Assert.That(goals[0].Rank, Is.EqualTo(1));
            Assert.That(goals[1].Rank, Is.EqualTo(1), "Tied for 1st place");
            Assert.That(goals[2].Rank, Is.EqualTo(3), "Standard competition ranking skips to 3rd");
        }
    }

    [Test]
    public async Task Leaderboards_GetPlayerRank_RanksAmongThoseOnTheBoard_AndLeavesZeroUnranked()
    {
        var season = await AddSeason("Fall League 2012", 2012, historical: true);
        var star = await AddUser("Star Player");
        var active = await AddUser("Active Player");
        var zeroUser = await AddUser("Zero User");

        _context.PlayerSeasonStats.AddRange(
            Stat(season, star, null, 15),
            Stat(season, active, null, 5)
        );
        await _context.SaveChangesAsync();

        var team = await AddTeam(season, "Champions", 10, 0, star);
        await _context.SeedChampionsAsync(season.SeasonID, "Pro", team.TeamID, null, null);

        var controller = NewLeaderboardsController();

        var starRank = (await controller.GetPlayerRank("Star Player", null, null, CancellationToken.None)).Value;
        Assert.That(starRank, Is.Not.Null);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(starRank!.Gamertag, Is.EqualTo("Star Player"));
            Assert.That(starRank.Goals.TotalRanked, Is.EqualTo(2), "The players with a goal, not every user");
            Assert.That(starRank.Rings.TotalRanked, Is.EqualTo(1), "The players with a title");
            Assert.That(starRank.Kills.TotalRanked, Is.EqualTo(2));
            Assert.That(starRank.Goals.SecondaryText, Is.EqualTo("1.5 / G"));
            Assert.That(starRank.GamesPlayed.SecondaryText, Is.EqualTo("1 Season"), "One season, not \"1 Seasons\"");
            Assert.That(starRank.Rings.StatValue, Is.EqualTo(1));
            Assert.That(starRank.Rings.Rank, Is.EqualTo(1));
            Assert.That(starRank.Goals.StatValue, Is.EqualTo(15));
            Assert.That(starRank.Goals.Rank, Is.EqualTo(1));
            Assert.That(starRank.Kills.StatValue, Is.EqualTo(150));
            Assert.That(starRank.Kills.Rank, Is.EqualTo(1));
        }

        // Zero User has no stats and no title: on no board, so unranked, of the 2 on the goals board
        var zeroRank = (await controller.GetPlayerRank("Zero User", null, null, CancellationToken.None)).Value;
        Assert.That(zeroRank, Is.Not.Null);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(zeroRank!.Gamertag, Is.EqualTo("Zero User"));
            Assert.That(zeroRank.Goals.TotalRanked, Is.EqualTo(2));
            Assert.That(zeroRank.Goals.StatValue, Is.Zero);
            Assert.That(zeroRank.Goals.Rank, Is.Null, "Not on the board");
            Assert.That(zeroRank.Goals.SecondaryText, Is.Null);
            Assert.That(zeroRank.Rings.StatValue, Is.Zero);
            Assert.That((zeroRank.Rings.Rank, zeroRank.Rings.TotalRanked), Is.EqualTo(((int?)null, 1)));
            Assert.That((zeroRank.Kills.Rank, zeroRank.GamesPlayed.Rank, zeroRank.CarrierStops.Rank), Is.EqualTo(((int?)null, (int?)null, (int?)null)));
            Assert.That(zeroRank.GamesPlayed.SecondaryText, Is.Null);
        }
    }

    [Test]
    public async Task Leaderboards_GetPlayerRank_AndSearch_MatchesPastAliases()
    {
        var season = await AddSeason("Spring League 2013", 2013, historical: true);
        var user = await AddUser("CurrentTag", xbox: true);

        // Add past alias in XboxGamertagHistory
        _context.Set<XboxGamertagHistory>().Add(new XboxGamertagHistory(user.XboxUser!.XboxUserID, "OldLegend", source: GamertagHistorySource.Manual));

        _context.PlayerSeasonStats.Add(PlayerSeasonStat.FromSheet(season.SeasonID, user.Id, 1, new StatSheetTotals { Gamertag = "OldLegend", GamesPlayed = 12, Goals = 8, Kills = 40, Deaths = 20 }));
        await _context.SaveChangesAsync();

        var controller = NewLeaderboardsController();

        // Autocomplete search
        var searchResults = await controller.SearchPlayers("OldLeg", CancellationToken.None);
        Assert.That(searchResults, Is.Not.Empty);
        var match = searchResults.First(r => r.UserID == user.Id);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(match.Name, Is.EqualTo("CurrentTag Now"));
            Assert.That(match.PastGamertag, Is.EqualTo("OldLegend"));
        }

        // PlayerRank lookup by alias
        var rank = (await controller.GetPlayerRank("OldLegend", null, null, CancellationToken.None)).Value;
        Assert.That(rank, Is.Not.Null);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(rank!.Gamertag, Is.EqualTo("CurrentTag Now"));
            Assert.That(rank.MatchedAlias, Is.EqualTo("OldLegend"));
            Assert.That(rank.Goals.StatValue, Is.EqualTo(8));
        }
    }

    [Test]
    public async Task Leaderboards_GetPlayerRank_WithNumericGamertag_DoesNotTreatAsUserId()
    {
        var season = await AddSeason("Numeric Season 2014", 2014, historical: true);
        var player1337 = await AddUser("1337", xbox: true);

        _context.PlayerSeasonStats.Add(PlayerSeasonStat.FromSheet(season.SeasonID, player1337.Id, 1, new StatSheetTotals { Gamertag = "1337", GamesPlayed = 10, Goals = 15, Kills = 25, Deaths = 10 }));
        await _context.SaveChangesAsync();

        var controller = NewLeaderboardsController();

        // 1. Querying for string "1337" matches player whose gamertag is "1337", even if their User.Id != 1337
        var rankByQuery = (await controller.GetPlayerRank("1337", null, null, CancellationToken.None)).Value;
        Assert.That(rankByQuery, Is.Not.Null);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(rankByQuery!.UserID, Is.EqualTo(player1337.Id));
            Assert.That(rankByQuery.Goals.StatValue, Is.EqualTo(15));
        }

        // 2. Querying with explicit userId matches that exact user
        var rankByUserId = (await controller.GetPlayerRank(null, player1337.Id, null, CancellationToken.None)).Value;
        Assert.That(rankByUserId, Is.Not.Null);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(rankByUserId!.UserID, Is.EqualTo(player1337.Id));
            Assert.That(rankByUserId.Goals.StatValue, Is.EqualTo(15));
        }
    }

    [Test]
    public async Task Leaderboards_GetPlayerRank_RanksGoalsAndStopsAcrossGames_AsTheBoardsDo()
    {
        var halo3 = await AddSeason("Halo 3 2010", 2010, historical: true);
        var reach = await AddSeason("Reach 2011", 2011, historical: true);
        reach.Edited(gameVersionID: 2);
        var twoGames = await AddUser("Two Games");
        var oneGame = await AddUser("One Game");
        PlayerSeasonStat RStat(User user, int goals) => Stat(reach, user, null, goals, gameVersionID: 2);
        _context.PlayerSeasonStats.AddRange(Stat(halo3, twoGames, null, 6), RStat(twoGames, 4), Stat(halo3, oneGame, null, 8));
        await _context.SaveChangesAsync();
        var controller = NewLeaderboardsController();

        var boards = await controller.GetLeaderboards(null, CancellationToken.None);
        var rank = (await controller.GetPlayerRank(null, twoGames.Id, null, CancellationToken.None)).Value!;

        using (Assert.EnterMultipleScope())
        {
            var row = boards.GoalLeaders.Single(g => g.UserID == twoGames.Id);
            Assert.That((rank.Goals.StatValue, rank.Goals.Rank, rank.Goals.TotalRanked), Is.EqualTo((10L, (int?)row.Rank, boards.GoalLeaders.Count)),
                "Total across games (6 + 4), ranked as its row on the board");
            Assert.That(rank.Goals.Rank, Is.EqualTo(1));
            Assert.That(rank.Goals.SecondaryText, Is.EqualTo("0.5 / G"));
            var stops = boards.CarrierStopLeaders.Single(g => g.UserID == twoGames.Id);
            Assert.That((rank.CarrierStops.StatValue, rank.CarrierStops.Rank, rank.CarrierStops.SecondaryText), Is.EqualTo((10L, (int?)stops.Rank, (string?)"0.5 / G")));
            Assert.That((rank.Kills.StatValue, rank.Kills.Rank), Is.EqualTo((100L, (int?)1)), "Kills across games: 60 + 40");
            Assert.That((rank.GamesPlayed.StatValue, rank.GamesPlayed.Rank, rank.GamesPlayed.SecondaryText), Is.EqualTo((20L, (int?)1, (string?)"2 Seasons")));
            Assert.That(boards.GamesPlayedLeaders.Single(g => g.UserID == twoGames.Id).SecondaryStat, Is.EqualTo("2 Seasons"));
        }
    }

    [Test]
    public async Task Leaderboards_GetPlayerRank_CountsTitlesOfTheFormat_AmongTheirHolders()
    {
        var (_, _, _, captain, runner, _) = await SeedHistorical();
        var respawn = await AddSeason("Respawn 2012", 2012, historical: false);
        respawn.Edited(format: SeasonFormat.Tournament);
        await _context.SaveChangesAsync();
        var winners = await AddTeam(respawn, "Respawners", null, null, captain);
        await _context.SeedChampionsAsync(respawn.SeasonID, "Open", winners.TeamID, null, null);
        _context.ChangeTracker.Clear();
        var controller = NewLeaderboardsController();

        var every = (await controller.GetPlayerRank(null, captain.Id, null, CancellationToken.None)).Value!.Rings;
        var tournaments = (await controller.GetPlayerRank(null, captain.Id, [LeaderboardFilter.Tournament], CancellationToken.None)).Value!.Rings;
        var runnerTournaments = (await controller.GetPlayerRank(null, runner.Id, [LeaderboardFilter.Tournament], CancellationToken.None)).Value!.Rings;

        using (Assert.EnterMultipleScope())
        {
            Assert.That((every.StatValue, every.Rank, every.TotalRanked, every.SecondaryText), Is.EqualTo((2L, (int?)1, 2, (string?)null)), "The tile shows the count: nothing to add");
            Assert.That((tournaments.StatValue, tournaments.Rank, tournaments.TotalRanked), Is.EqualTo((1L, (int?)1, 1)), "Only the tournament's title holder");
            Assert.That((runnerTournaments.StatValue, runnerTournaments.Rank), Is.EqualTo((0L, (int?)null)));
        }
    }

    [Test]
    public async Task Leaderboards_GetPlayerRank_ByText_TakesTheOnePlayerNamedSo_ElseTheOnlyOneFound()
    {
        var exact = await AddUser("Partial");
        var longer = await AddUser("Partial Match Guy");
        var lone = await AddUser("Lonely Wolf");
        var controller = NewLeaderboardsController();

        using (Assert.EnterMultipleScope())
        {
            Assert.That((await controller.GetPlayerRank("partial", null, null, CancellationToken.None)).Value!.UserID, Is.EqualTo(exact.Id), "Named so, though another holds it too");
            Assert.That((await controller.GetPlayerRank("Lonely", null, null, CancellationToken.None)).Value!.UserID, Is.EqualTo(lone.Id), "The only one found");
            Assert.That((await controller.GetPlayerRank("Partial M", null, null, CancellationToken.None)).Value, Is.Not.Null.And.Property("UserID").EqualTo(longer.Id));
            Assert.That((await controller.GetPlayerRank("Nobody At All", null, null, CancellationToken.None)).Value, Is.Null);
            Assert.That((await controller.GetPlayerRank("  ", null, null, CancellationToken.None)).Value, Is.Null);
            Assert.That((await controller.GetPlayerRank(null, 987_654, null, CancellationToken.None)).Value, Is.Null, "A user ID that doesn't exist");
        }
    }

    [Test]
    public async Task Leaderboards_SearchAndRank_FollowTheToolbarSearch_LabellingTwoPlayersOfOneName_AndPickingNeither()
    {
        // An Xbox account that holds the gamertag now, and an archive player of the same name (their seasons give the years)
        var season = await AddSeason("Twin League 2010", 2010, historical: true);
        var current = User.Seed(userName: "u-twin", xboxUser: XboxUser.FromXbox(Interlocked.Increment(ref _nextXuid), "Twin"));
        var archived = User.Seed(userName: HistoricalKeys.DummyUserName("Twin"), displayName: "Twin", isDummyUser: true);
        _context.Users.AddRange(current, archived);
        await _context.SaveChangesAsync();
        _context.PlayerSeasonStats.Add(Stat(season, archived, null, 2));
        await _context.SaveChangesAsync();
        var controller = NewLeaderboardsController();

        var results = await controller.SearchPlayers("Twin", CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(results.Select(r => (r.UserID, r.Name, r.Kind, r.Years)), Is.EquivalentTo(new[]
                {
            (current.Id, "Twin", (QuickSearchPlayerKind?)QuickSearchPlayerKind.Xbox, (string?)null),
            (archived.Id, "Twin", (QuickSearchPlayerKind?)QuickSearchPlayerKind.Archive, (string?)"2010"),
        }));
            Assert.That((await controller.GetPlayerRank("Twin", null, null, CancellationToken.None)).Value, Is.Null, "Either could be meant: the list says which is which");
        }
    }

    [Test]
    public async Task Leaderboards_Search_NeverMatchesASiteLoginName_OrTheArchivePrefix()
    {
        var archived = User.Seed(userName: HistoricalKeys.DummyUserName("Zed"), displayName: "Zed", isDummyUser: true);
        var loginOnly = User.Seed(userName: "plainname");
        _context.Users.AddRange(archived, loginOnly);
        await _context.SaveChangesAsync();
        var controller = NewLeaderboardsController();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(await controller.SearchPlayers("ainna", CancellationToken.None), Is.Empty, "A login name is private");
            Assert.That((await controller.GetPlayerRank("plainname", null, null, CancellationToken.None)).Value, Is.Null);
            Assert.That(await controller.SearchPlayers("is", CancellationToken.None), Is.Empty, "Not \"historical:\"");
            Assert.That(await controller.SearchPlayers("Z", CancellationToken.None), Is.Empty, "Two characters at least");
            Assert.That((await controller.SearchPlayers("Ze", CancellationToken.None)).Select(r => (r.UserID, r.Name)), Is.EqualTo(new[] { (archived.Id, "Zed") }));
            var rank = (await controller.GetPlayerRank("Zed", null, null, CancellationToken.None)).Value;
            Assert.That((rank!.UserID, rank.Gamertag, rank.IsDummyUser, rank.MatchedAlias), Is.EqualTo((archived.Id, "Zed", true, (string?)null)));
        }
    }

    [Test]
    public async Task Leaderboards_Search_ListsAPlayerOnce_HoweverManyPastGamertagsMatch()
    {
        var many = await AddUser("Many Names", xbox: true);
        for (var i = 0; i < 10; i++)
            _context.Set<XboxGamertagHistory>().Add(new XboxGamertagHistory(many.XboxUser!.XboxUserID, $"Sweaty{i}", source: GamertagHistorySource.Manual));
        await _context.SaveChangesAsync();
        var controller = NewLeaderboardsController();

        var results = await controller.SearchPlayers("Swe", CancellationToken.None);

        Assert.That(results.Select(r => (r.UserID, r.Name, r.PastGamertag)), Is.EqualTo(new[] { (many.Id, "Many Names Now", (string?)"Sweaty0") }));
    }

    private static readonly string[] ExpectedPrimaryStatBoardIds =
    [
        "goals", "goalsPerGame", "kills", "killsPerGame", "kdRatio", "kdSpread",
        "carrierKills", "stopsPerGame", "assists", "gamesPlayed", "wins", "winPercent",
        "sprees", "multiKills", "exterminations",
    ];

    private static readonly string[] ExpectedAceSolid = ["Ace", "Solid"];
    private static readonly string[] ExpectedCarrierOnly = ["Carrier"];

    [Test]
    public async Task Leaderboards_StatBoards_IncludesAllPrimaryMetrics_AppliesFiftyGameMinimum_AndOmitsEmptyConditionals()
    {
        var season = await AddSeason("Fall League 2014", 2014, historical: true);
        var ace = await AddUser("Ace");
        var solid = await AddUser("Solid");
        var cameo = await AddUser("Cameo");

        _context.PlayerSeasonStats.AddRange(
            PlayerSeasonStat.FromSheet(season.SeasonID, ace.Id, 1, new StatSheetTotals
            {
                Gamertag = "Ace", GamesPlayed = 60, Wins = 48, Losses = 12,
                Goals = 120, Kills = 600, Deaths = 300, Assists = 72, CarrierKills = 90,
                Sprees = 4, MultiKills = 9, Exterminations = 2,
            }),
            PlayerSeasonStat.FromSheet(season.SeasonID, solid.Id, 1, new StatSheetTotals
            {
                Gamertag = "Solid", GamesPlayed = 50, Wins = 25, Losses = 25,
                Goals = 50, Kills = 150, Deaths = 300, Assists = 25, CarrierKills = 30,
                Sprees = 1, MultiKills = 3, Exterminations = 1,
            }),
            PlayerSeasonStat.FromSheet(season.SeasonID, cameo.Id, 1, new StatSheetTotals
            {
                Gamertag = "Cameo", GamesPlayed = 49, Wins = 49, Losses = 0,
                Goals = 120, Kills = 490, Deaths = 70, Assists = 12, CarrierKills = 50,
            })
        );
        await _context.SaveChangesAsync();

        var boards = await NewLeaderboardsController().GetLeaderboards(null, CancellationToken.None);
        var byId = boards.StatBoards.ToDictionary(b => b.Id);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(byId.Keys, Is.EquivalentTo(ExpectedPrimaryStatBoardIds),
                "All 15 primary boards present; conditional ball/grab boards omitted when unrecorded");

            // Total board includes cameo and assigns competition tie ranks for 120 goals (Ace + Cameo tie #1, Solid #3)
            var goals = byId["goals"].Leaders;
            Assert.That(goals.Select(r => (r.Gamertag, r.Rank, r.ValueText)), Is.EqualTo(new[]
            {
                ("Ace", 1, "120"),
                ("Cameo", 1, "120"),
                ("Solid", 3, "50"),
            }));

            // Rate boards enforce the 50-game minimum (Cameo has 49 GP, excluded even with highest per-game rate)
            Assert.That(byId["goalsPerGame"].Leaders.Select(r => r.Gamertag), Is.EqualTo(ExpectedAceSolid));
            Assert.That(byId["winPercent"].Leaders.Select(r => (r.Gamertag, r.ValueText)), Is.EqualTo(new[]
            {
                ("Ace", "80%"),
                ("Solid", "50%"),
            }));
            Assert.That(byId["kdSpread"].Leaders.Select(r => (r.Gamertag, r.ValueText)), Is.EqualTo(new[]
            {
                ("Cameo", "+420"),
                ("Ace", "+300"),
                ("Solid", "-150"),
            }));
        }
    }

    [Test]
    public async Task Leaderboards_StatBoards_IncludesConditionalBallAndGrabStats_WhenRecorded()
    {
        var season = await AddSeason("Classic 2011", 2011, historical: true);
        var carrier = await AddUser("Carrier");
        var sprinter = await AddUser("Sprinter");

        _context.PlayerSeasonStats.AddRange(
            PlayerSeasonStat.FromSheet(season.SeasonID, carrier.Id, 1, new StatSheetTotals
            {
                Gamertag = "Carrier", GamesPlayed = 50, Wins = 35, Losses = 15,
                Goals = 75, Kills = 300, Deaths = 200, Betrayals = 2,
                Punches = 25, SwordKills = 14,
                ExtendedMetricsJson = """{"grabs":100,"battingAverage":60,"scoringAverage":75,"combinedAverage":68}""",
            }),
            PlayerSeasonStat.FromSheet(season.SeasonID, sprinter.Id, 1, new StatSheetTotals
            {
                Gamertag = "Sprinter", GamesPlayed = 49, Wins = 40, Losses = 9,
                Goals = 98, Kills = 240, Deaths = 100, Betrayals = 0,
                Punches = 5, SwordKills = 4,
                ExtendedMetricsJson = """{"grabs":110,"battingAverage":71,"scoringAverage":89,"combinedAverage":80}""",
            })
        );
        await _context.SaveChangesAsync();

        var boards = await NewLeaderboardsController().GetLeaderboards(null, CancellationToken.None);
        var byId = boards.StatBoards.ToDictionary(b => b.Id);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(byId.ContainsKey("punches"), Is.True);
            Assert.That(byId.ContainsKey("swordKills"), Is.True);
            Assert.That(byId.ContainsKey("grabs"), Is.True);
            Assert.That(byId.ContainsKey("battingAverage"), Is.True);
            Assert.That(byId.ContainsKey("scoringAverage"), Is.True);
            Assert.That(byId.ContainsKey("combinedAverage"), Is.True);

            Assert.That(byId["punches"].Leaders.Select(r => (r.Gamertag, r.ValueText)), Is.EqualTo(new[]
            {
                ("Carrier", "25"),
                ("Sprinter", "5"),
            }));
            Assert.That(byId["grabs"].Leaders.Select(r => (r.Gamertag, r.ValueText)), Is.EqualTo(new[]
            {
                ("Sprinter", "110"),
                ("Carrier", "100"),
            }));
            Assert.That(byId["scoringAverage"].Leaders.Select(r => r.Gamertag), Is.EqualTo(ExpectedCarrierOnly),
                "Average boards enforce MinRateGames = 50 on GrabGames");
        }
    }

    [Test]
    public async Task Leaderboards_StatBoards_ExcludesPartialGrabGamesAndMismatchedSheetAverages_FromGrabAverages()
    {
        var fullSeason = await AddSeason("Halo 3 Full Grabs", 2010, historical: false);
        var partialSeason = await AddSeason("Halo 3 Partial Grabs", 2011, historical: false);
        var sheetSeason = await AddSeason("Halo 3 Hidden Betrayals", 2009, historical: true);
        var clean = await AddUser("Clean");
        var partial = await AddUser("Partial");
        var hiddenBetrayals = await AddUser("Hidden");

        // Clean: 50 full-grab games -> 50 GrabGames, batting=60, scoring=50, combined=55
        for (var i = 0; i < 50; i++)
        {
            var game = RecordedGame.Seed($"clean/{i}", gameVersionID: 1, seasonID: fullSeason.SeasonID);
            var side = game.SeedSide(0, outcome: Outcomes.Won);
            game.SeedPlayer(new RecordedPlayerLine(clean.Id, 0, "Clean", 6, 4, 0) { Goals = 1, Grabs = 2 }, side);
            _context.RecordedGames.Add(game);
        }

        // Partial: 50 games in season, only 10 record grabs -> 20 grabs count on Grabs board, but 0 GrabGames so excluded from averages
        for (var i = 0; i < 50; i++)
        {
            var game = RecordedGame.Seed($"partial/{i}", gameVersionID: 1, seasonID: partialSeason.SeasonID);
            var side = game.SeedSide(0, outcome: Outcomes.Won);
            game.SeedPlayer(new RecordedPlayerLine(partial.Id, 0, "Partial", 6, 4, 0) { Goals = 4, Grabs = i < 10 ? 2 : null }, side);
            _context.RecordedGames.Add(game);
        }

        // Hidden: stored sheet with 60 GP and battingAverage relying on unrecorded betrayals -> excluded from averages
        _context.PlayerSeasonStats.Add(PlayerSeasonStat.FromSheet(sheetSeason.SeasonID, hiddenBetrayals.Id, 1, new StatSheetTotals
        {
            Gamertag = "Hidden", GamesPlayed = 60, Wins = 40, Losses = 20,
            Goals = 120, Kills = 300, Deaths = 200, Betrayals = 0,
            ExtendedMetricsJson = """{"grabs":100,"battingAverage":65,"scoringAverage":120,"combinedAverage":93}""",
        }));
        await _context.SaveChangesAsync();

        var boards = await NewLeaderboardsController().GetLeaderboards(null, CancellationToken.None);
        var byId = boards.StatBoards.ToDictionary(b => b.Id);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(byId["grabs"].Leaders.Select(r => (r.Gamertag, r.ValueText)), Is.EqualTo(new[]
            {
                ("Hidden", "100"),
                ("Clean", "100"),
                ("Partial", "20"),
            }));
            Assert.That(byId["battingAverage"].Leaders.Select(r => (r.Gamertag, r.ValueText)), Is.EqualTo(new[] { ("Clean", "60") }));
            Assert.That(byId["scoringAverage"].Leaders.Select(r => (r.Gamertag, r.ValueText)), Is.EqualTo(new[] { ("Clean", "50") }));
            Assert.That(byId["combinedAverage"].Leaders.Select(r => (r.Gamertag, r.ValueText)), Is.EqualTo(new[] { ("Clean", "55") }));
        }
    }
}
