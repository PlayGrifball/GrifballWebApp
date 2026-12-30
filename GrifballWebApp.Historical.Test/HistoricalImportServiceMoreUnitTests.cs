using GrifballWebApp.Application.HaloInfinite;
using GrifballWebApp.Application.Historical;
using GrifballWebApp.Application.Profile;
using GrifballWebApp.Application.Queries;
using GrifballWebApp.Application.Test.TestDoubles;
using GrifballWebApp.Domain.Archive;
using GrifballWebApp.Domain.Halo;
using GrifballWebApp.Domain.League;
using GrifballWebApp.Domain.Players;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using static GrifballWebApp.Historical.Test.HistoricalImportUnitTestData;
using GrifballWebApp.Historical.Import;

namespace GrifballWebApp.Historical.Test;

/// <summary>
/// HistoricalImportService paths HistoricalImportServiceUnitTests leaves, through Import/Run against the fake SQLite
/// context: what grouping the archive warns or skips, pulling Waypoint matches (retried, failed, pulled), a gamertag more
/// than one account's history has, a titles-only season adopted or retired (kept, stopped, dry run), a renamed team, a
/// second row or title, recorded games (refused, a Waypoint game's, one-team, teamless, playoffs, gone, a scrim now),
/// a Waypoint match of three teams, and the roster matches suggested for a sheet row no account matched.
/// The season whose save fails (rolled back, the run going on) and the schedule's title rosters are left to
/// GrifballWebApp.Integration.Test: SQLite enforces no column length to make a save fail, and the schedule needs the
/// Waypoint scenarios there.
/// </summary>
[TestFixture]
internal sealed class HistoricalImportServiceMoreUnitTests : ApplicationDbContextTests
{
    private const string CupKey = "mcc-cup-2016/Stats";
    private static readonly DateTime CupPlayedAt = new(2016, 5, 1, 20, 0, 0, DateTimeKind.Utc);

    private IDataPullService _dataPull = null!;
    private HistoricalImportService _service = null!;

    [SetUp]
    public void SetUp()
    {
        _dataPull = Substitute.For<IDataPullService>();
        _service = new HistoricalImportService(Context, _dataPull, Options.Create(new HistoricalImportOptions { MatchPullBackoff = TimeSpan.Zero }),
            NullLogger<HistoricalImportService>.Instance, new GamertagMatching(Context), TimeProvider.System, Substitute.For<IUserMergeService>());
    }

    /// <summary>MCC Cup 2016: Alpha One and Alpha Two on Alpha, Beta One on Beta.</summary>
    private static ArchiveSeason Cup() => Entry("MCC Cup 2016", "halo3", "AGLA", false,
        Player("Alpha One", team: "Alpha"), Player("Alpha Two", team: "Alpha"), Player("Beta One", team: "Beta"));

    private static RecordedGameInput Game(string key, (string Gamertag, int Side)[] players, string gameVersion = "halo3", bool isPlayoffs = false,
        bool isScrim = false, string? waypointMatchId = null, int sides = 2, string seasonKey = CupKey, DateTime? playedAt = null) => new()
    {
        SeasonSourceId = seasonKey,
        SourceKey = key,
        GameVersion = gameVersion,
        PlayedAt = playedAt ?? CupPlayedAt,
        IsPlayoffs = isPlayoffs,
        IsScrim = isScrim,
        WaypointMatchId = waypointMatchId,
        Teams = [.. new[] { new RecordedTeamInput { Side = 1, Outcome = Outcomes.Won }, new RecordedTeamInput { Side = 2, Outcome = Outcomes.Lost } }.Take(sides)],
        Players = [.. players.Select(p => new RecordedPlayerInput { Gamertag = p.Gamertag, Side = p.Side, Kills = 5, Deaths = 3 })],
    };

    private static HistoricalArchiveInput CupWith(params RecordedGameInput[] games) => new() { Seasons = new UnifiedArchive { Seasons = [Cup()] }, RecordedGames = [.. games] };

    private static ArchiveSeason InfiniteSeason(params ArchivePlayer[] players) => new()
    {
        SeasonName = "Infinite Cup 2024",
        GameVersion = "infinite",
        League = "AGLA",
        SourceWorkbook = "infinite-cup-2024",
        SourceSheet = "Stats",
        Players = [.. players],
    };

    private static HistoricalArchiveInput WithWaypoint(ArchiveSeason season, WaypointSeasonMatches matches) => new()
    {
        Seasons = new UnifiedArchive { Seasons = [season] },
        WaypointMatches = new() { ["infinite-cup-2024/Stats"] = matches },
    };

    // ---------- Grouping: what the archive's entries say of their season ----------

    [Test]
    public async Task Import_WarnsOfASeasonWithoutASource_AndOfEntriesOfMoreThanOneGameOrDivision()
    {
        var unsourced = new ArchiveSeason { SeasonName = "Spring League 2020", GameVersion = "halo3", League = "AGLA", Players = [Player("P1")] };
        var regular = Entry("Winter League 2019", "halo3", "AGLA", false, Player("P2"));
        var playoffs = new ArchiveSeason
        {
            SeasonName = "Winter League 2019", GameVersion = "reach", League = "AGLA", Division = "Pro", IsPlayoffs = true,
            SourceWorkbook = "winter-league-2019", SourceSheet = "Playoff Stats", Players = [Player("P2")],
        };

        var report = await _service.Import(Input(unsourced, regular, playoffs));

        var seasons = await Context.Seasons.AsNoTracking().OrderBy(s => s.SeasonName).Select(s => new { s.SeasonName, s.HistoricalSourceID, s.Division }).ToListAsync();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.Errors, Is.Empty);
            Assert.That(report.Warnings, Has.Some.EqualTo("Season Spring League 2020: no source workbook and sheet, keyed agla/spring-league-2020"));
            Assert.That(report.Warnings, Has.Some.EqualTo("Season Winter League 2019: its entries are of more than one game (halo3, reach); the season is halo3, each stat row its entry's"));
            Assert.That(report.Warnings, Has.Some.EqualTo("Season Winter League 2019: its entries are of more than one division; the season is Open"));
            Assert.That(seasons.Select(s => (s.SeasonName, s.HistoricalSourceID, s.Division)), Is.EqualTo(SeasonsKeyed));
        }
    }

    private static readonly (string, string?, string?)[] SeasonsKeyed =
        [("Spring League 2020", "agla/spring-league-2020", null), ("Winter League 2019", "winter-league-2019/Stats", "Open")];

    [Test]
    public async Task Import_SkipsGamesWithNoSeasonToGoTo()
    {
        var input = new HistoricalArchiveInput
        {
            Seasons = new UnifiedArchive
            {
                Seasons = [Entry("Winter League 2019", "halo3", "AGLA", false, Player("P1")), Entry("Late League Season 8 (Halo 3)", "halo3", "Late League", false, Player("P2"))],
            },
            WaypointMatches = new()
            {
                ["late-league-season-8-halo-3/Stats"] = new WaypointSeasonMatches { Regular = [Guid.Empty.ToString()] },
                ["winter-league-2019/Stats"] = new WaypointSeasonMatches { Regular = [Guid.Empty.ToString()] },
            },
            RecordedGames = [Game("nowhere/Stats#1", [("P1", 1), ("P2", 2)], seasonKey: "nowhere/Stats")],
        };

        var report = await _service.Import(input);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.Skipped, Has.Some.Contains("Waypoint matches for late-league-season-8-halo-3/Stats: a Late League season's games are its recorded games"));
            Assert.That(report.Skipped, Has.Some.EqualTo("Waypoint matches for winter-league-2019/Stats: no Halo Infinite season with that key in the archive"));
            Assert.That(report.Skipped, Has.Some.EqualTo("Recorded game nowhere/Stats#1: no season with the key nowhere/Stats in the archive"));
            Assert.That(await Context.RecordedGames.CountAsync(), Is.Zero);
            await _dataPull.DidNotReceiveWithAnyArgs().GetAndSaveMatch(default);
        }
    }

    [Test]
    public async Task Import_ALateLeagueTitle_MakesNoSeason()
    {
        var input = new HistoricalArchiveInput
        {
            Seasons = new UnifiedArchive(),
            Championships = new ChampionsArchive { Champions = [new ArchiveChampionship { Season = "Late League Season 3", Tier = "Open", Team = "Queue", Roster = ["P1"] }] },
        };

        var report = await _service.Import(input);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.Skipped, Has.Some.EqualTo("Late League Season 3 Open champions: Late League is matchmaking and has no champion"));
            Assert.That(await Context.Seasons.CountAsync(), Is.Zero);
            Assert.That(report.SeasonsRetired, Is.Zero);
        }
    }

    [Test]
    public async Task Import_ATitleTheCatalogNamesOtherwise_GoesToTheSeasonThatSaysSo()
    {
        var entry = new ArchiveSeason
        {
            SeasonName = "Winter League 2019", GameVersion = "halo3", League = "AGLA", SourceWorkbook = "wl19", SourceSheet = "Stats", Titles = "WL19 Grand Finals",
            Players = [Player("Silva", team: "Rooster")],
        };
        var input = new HistoricalArchiveInput
        {
            Seasons = new UnifiedArchive { Seasons = [entry] },
            Championships = new ChampionsArchive { Champions = [new ArchiveChampionship { Season = "WL19 Grand Finals", Tier = "Open", Team = "Rooster", Roster = ["Silva"] }] },
        };

        var report = await _service.Import(input);

        var title = await Context.Set<PlayerChampionship>().AsNoTracking().Include(c => c.Season).SingleAsync();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.Errors, Is.Empty);
            Assert.That(title.Season.SeasonName, Is.EqualTo("Winter League 2019"));
            Assert.That(await Context.Seasons.CountAsync(), Is.EqualTo(1), "No titles-only season");
        }
    }

    // ---------- Pulling Waypoint matches ----------

    [Test]
    public async Task Import_AMatchThatCantBePulled_IsTriedAgain_ThenSkipped()
    {
        var matchId = new Guid("11111111-2222-3333-4444-555555555555");
        _dataPull.GetAndSaveMatch(matchId).Returns(Task.FromException(new HttpRequestException("API down")));
        var stages = new List<string>();

        var report = await _service.Import(WithWaypoint(InfiniteSeason(Player("Alpha One")), new WaypointSeasonMatches { Regular = [matchId.ToString()] }), p =>
        {
            stages.Add(p.Stage);
            return Task.CompletedTask;
        });

        using (Assert.EnterMultipleScope())
        {
            await _dataPull.Received(3).GetAndSaveMatch(matchId);
            Assert.That(report.Skipped, Has.Some.EqualTo($"Waypoint match {matchId}: could not be pulled (API down)"));
            Assert.That(stages.Count(s => s.StartsWith("Pulling Waypoint matches: retrying in")), Is.EqualTo(2), "A heartbeat before each retry");
            Assert.That(report.WaypointMatchesPulled, Is.Zero);
            Assert.That(report.MissingMatches, Has.Count.EqualTo(1), "Its phase keeps the sheet's totals");
        }
    }

    [Test]
    public async Task Import_AMatchPulledNow_IsCounted()
    {
        var matchId = new Guid("aaaaaaaa-2222-3333-4444-555555555555");
        _dataPull.GetAndSaveMatch(matchId).Returns(_ => AddMatch(Context, matchId, (1, "Alpha One", Outcomes.Won, 5, 3), (2, "Beta One", Outcomes.Lost, 5, 3)));

        var report = await _service.Import(WithWaypoint(InfiniteSeason(Player("Alpha One", team: "Alpha"), Player("Beta One", team: "Beta")),
            new WaypointSeasonMatches { Regular = [matchId.ToString()] }));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.Errors, Is.Empty);
            Assert.That(report.WaypointMatchesPulled, Is.EqualTo(1));
            Assert.That(report.MissingMatches, Is.Empty);
            Assert.That(report.GamesLinked, Is.EqualTo(1));
        }
    }

    [Test]
    public async Task Import_AValueThatIsNoMatchId_IsSkipped()
    {
        var report = await _service.Import(WithWaypoint(InfiniteSeason(Player("Alpha One")), new WaypointSeasonMatches { Regular = ["not-a-match"] }));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.Skipped, Has.Some.EqualTo("infinite-cup-2024/Stats: 'not-a-match' is not a match ID or Waypoint match URL"));
            await _dataPull.DidNotReceiveWithAnyArgs().GetAndSaveMatch(default);
        }
    }

    [Test]
    public async Task Import_AWaypointMatchOfThreeTeams_IsNotLinked()
    {
        var matchId = new Guid("bbbbbbbb-2222-3333-4444-555555555555");
        await AddMatch(Context, matchId, (1, "Alpha One", Outcomes.Won, 5, 3), (2, "Beta One", Outcomes.Lost, 5, 3), (3, "Gamma One", Outcomes.Tie, 5, 3));

        var report = await _service.Import(WithWaypoint(InfiniteSeason(Player("Alpha One", team: "Alpha"), Player("Beta One", team: "Beta"), Player("Gamma One", team: "Gamma")),
            new WaypointSeasonMatches { Regular = [matchId.ToString()] }));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.Errors, Is.Empty);
            Assert.That(report.Warnings, Has.Some.EqualTo($"infinite-cup-2024/Stats: Waypoint match {matchId} has more than two teams; not linked to the season"));
            Assert.That(await Context.SeasonMatches.CountAsync(), Is.Zero);
        }
    }

    [Test]
    public async Task Import_Again_ALinkedWaypointGamesPlayers_StillReplaceTheirSheetRows()
    {
        var matchId = new Guid("cccccccc-2222-3333-4444-555555555555");
        await AddMatch(Context, matchId, (1, "Alpha One", Outcomes.Won, 5, 3), (2, "Beta One", Outcomes.Lost, 5, 3));
        var input = WithWaypoint(InfiniteSeason(Player("Alpha One", team: "Alpha"), Player("Beta One", team: "Beta")), new WaypointSeasonMatches { Regular = [matchId.ToString()] });
        await _service.Import(input);
        Context.ChangeTracker.Clear();

        var again = await _service.Import(input);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(again.Errors, Is.Empty);
            Assert.That(again.ManualReplacedByWaypoint, Is.EqualTo(2));
            Assert.That((again.SeasonMatchesCreated, again.GamesLinked), Is.EqualTo((0, 0)), "Linked by the first run already");
            Assert.That(await Context.SeasonMatches.CountAsync(), Is.EqualTo(1));
            Assert.That(await Context.PlayerSeasonStats.CountAsync(), Is.Zero);
        }
    }

    [Test]
    public async Task Import_ASheetRowNoAccountMatched_IsWarnedOf_AndSuggestedForItsTeamsUnmatchedAccount()
    {
        var matchId = new Guid("dddddddd-2222-3333-4444-555555555555");
        // Alpha Newname played with Alpha One; the sheet knows him as Alpha Oldname
        await AddMatch(Context, matchId, (1, "Alpha One", Outcomes.Won, 5, 3), (3, "Alpha Newname", Outcomes.Won, 5, 3), (2, "Beta One", Outcomes.Lost, 5, 3));

        var report = await _service.Import(WithWaypoint(
            InfiniteSeason(Player("Alpha One", team: "Alpha"), Player("Alpha Oldname", team: "Alpha"), Player("Beta One", team: "Beta")),
            new WaypointSeasonMatches { Regular = [matchId.ToString()] }));

        var claim = await Context.GamertagClaims.AsNoTracking().SingleAsync();
        var oldname = await Context.Users.AsNoTracking().SingleAsync(u => u.UserName == "historical:Alpha Oldname");
        var alpha = await Context.Teams.AsNoTracking().SingleAsync(t => t.TeamName == "Alpha");
        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.Errors, Is.Empty);
            Assert.That(report.Warnings, Has.Some.EqualTo("infinite-cup-2024/Stats regular season: Alpha Oldname matches no Xbox account of the season's matches"));
            Assert.That(report.SuggestionsCreated, Is.EqualTo(1));
            Assert.That((claim.Kind, claim.XboxUserID, claim.Gamertag, claim.PlaceholderUserID), Is.EqualTo((GamertagClaimKind.RosterMatch, (long?)3, "Alpha Oldname", (int?)oldname.Id)));
            Assert.That((claim.SeasonID, claim.TeamID), Is.EqualTo(((int?)alpha.SeasonID, (int?)alpha.TeamID)));
        }
    }

    // ---------- Players, rows and teams ----------

    [Test]
    public async Task Import_AGamertagTwoAccountsHistoriesHave_IsWarnedOf_AndLeftToItsPlaceholder()
    {
        Context.XboxUsers.AddRange(XboxUser.FromXbox(1, "First Now"), XboxUser.FromXbox(2, "Second Now"));
        Context.Set<XboxGamertagHistory>().AddRange(new XboxGamertagHistory(1, "Shared Tag"), new XboxGamertagHistory(2, "Shared Tag"));
        await Context.SaveChangesAsync();

        var report = await _service.Import(Input(Entry("Winter League 2019", "halo3", "AGLA", false, Player("Shared Tag"))));

        var placeholder = await Context.Users.AsNoTracking().SingleAsync();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.Warnings, Has.Some.EqualTo("winter-league-2019/Stats: Shared Tag is in more than one Xbox account's gamertag history for the season; left to its placeholder"));
            Assert.That((placeholder.UserName, placeholder.XboxUserID), Is.EqualTo(("historical:Shared Tag", (long?)null)));
        }
    }

    [Test]
    public async Task Import_ASecondRowForTheSamePlayerAndStint_IsSkipped()
    {
        var report = await _service.Import(Input(
            Entry("Winter League 2019", "halo3", "AGLA", false, Player("Silva"), Player("silva")),
            Entry("Winter League 2019", "halo3", "AGLA", true, Player("Silva"), Player("Silva"))));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.Skipped, Has.Some.EqualTo("winter-league-2019/Stats: silva is a second row for the same player, stint 1"));
            Assert.That(report.Skipped, Has.Some.EqualTo("winter-league-2019/Stats: Silva is a second row for the same player, stint 1 (playoffs)"));
            Assert.That(await Context.PlayerSeasonStats.CountAsync(), Is.EqualTo(2));
        }
    }

    [Test]
    public async Task Import_ATeamNoLongerInTheArchive_IsRemoved_AndItsRowsMoveToTheNewOne()
    {
        await _service.Import(Input(Entry("Winter League 2019", "halo3", "AGLA", false, Player("Silva", team: "Rooster"))));
        Context.ChangeTracker.Clear();

        var report = await _service.Import(Input(Entry("Winter League 2019", "halo3", "AGLA", false, Player("Silva", team: "Chickens"))));

        Context.ChangeTracker.Clear();
        var teams = await Context.Teams.AsNoTracking().ToListAsync();
        var row = await Context.PlayerSeasonStats.AsNoTracking().SingleAsync();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.Errors, Is.Empty);
            Assert.That(report.TeamsRemoved, Is.EqualTo(1));
            Assert.That(teams.Select(t => t.TeamName), Is.EqualTo(ChickensOnly));
            Assert.That(row.TeamID, Is.EqualTo(teams[0].TeamID));
            Assert.That(report.SeasonRemovals.Single().TeamsRemoved, Is.EqualTo(1));
        }
    }

    private static readonly string[] ChickensOnly = ["Chickens"];

    [Test]
    public async Task Import_ASeasonFromTwoWorkbooks_KeepsALinkToEachWithItsCatalogTitle_OrItsId()
    {
        var stats = Entry("Winter League 2019", "halo3", "AGLA", false, Player("Silva", team: "Rooster"));
        var playoffs = new ArchiveSeason { SeasonName = "Winter League 2019", GameVersion = "halo3", League = "AGLA", Division = "Open", IsPlayoffs = true, SourceWorkbook = "winter-league-2019-playoffs", SourceSheet = "Playoff Stats", Players = [Player("Silva", team: "Rooster")] };
        var input = new HistoricalArchiveInput
        {
            Seasons = new UnifiedArchive { Seasons = [stats, playoffs] },
            Catalog = new ArchiveCatalog
            {
                Sources =
                [
                    new CatalogSource { Id = "winter-league-2019", Url = "https://sheets/stats", Title = "Winter League stats" },
                    new CatalogSource { Id = "winter-league-2019-playoffs", Url = "https://sheets/playoffs" },
                    new CatalogSource { Id = "other", Url = "https://sheets/other", Title = "Other" },
                ],
            },
        };

        var report = await _service.Import(input);

        Context.ChangeTracker.Clear();
        var season = await Context.Seasons.AsNoTracking().SingleAsync();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.Errors, Is.Empty);
            Assert.That(season.HistoricalSourceLinks, Is.EqualTo(new SeasonSourceLink[] { new("https://sheets/stats", "Winter League stats"), new("https://sheets/playoffs", "winter-league-2019-playoffs") }));
        }
    }

    [Test]
    public async Task Import_ASeasonWhoseTitleIsInTheChampionsWorkbook_LinksThatWorkbookToo()
    {
        var input = new HistoricalArchiveInput
        {
            Seasons = new UnifiedArchive { Seasons = [Entry("Winter League 2019", "halo3", "AGLA", false, Player("Silva", team: "Rooster"))] },
            Championships = new ChampionsArchive { Champions = [new ArchiveChampionship { Season = "Winter League 2019", Game = "Halo 3", Tier = "Open", Team = "Rooster", Captain = "Silva", Roster = ["Silva"] }] },
            Catalog = new ArchiveCatalog
            {
                Sources =
                [
                    new CatalogSource { Id = "winter-league-2019", Url = "https://sheets/stats", Title = "Stats" },
                    new CatalogSource { Id = "history-agla-champions", Url = "https://sheets/champs", Title = "Champions" },
                ],
            },
        };

        await _service.Import(input);

        Context.ChangeTracker.Clear();
        var season = await Context.Seasons.AsNoTracking().SingleAsync();
        Assert.That(season.HistoricalSourceLinks, Is.EqualTo(new SeasonSourceLink[] { new("https://sheets/stats", "Stats"), new("https://sheets/champs", "Champions") }));
    }

    [Test]
    public async Task Import_ASeasonWhoseBracketIsInAnotherWorkbook_LinksThatWorkbookToo()
    {
        var stats = new ArchiveSeason
        {
            SeasonName = "Winter League 2019", GameVersion = "halo3", League = "AGLA", Division = "Open", SourceWorkbook = "winter-league-2019", SourceSheet = "Stats",
            Players = [Player("Silva", team: "Rooster")],
            Bracket = new ArchiveBracket { SourceId = "winter-league-2019-schedule" },
        };
        var input = new HistoricalArchiveInput
        {
            Seasons = new UnifiedArchive { Seasons = [stats] },
            Catalog = new ArchiveCatalog
            {
                Sources =
                [
                    new CatalogSource { Id = "winter-league-2019", Url = "https://sheets/stats", Title = "Stats" },
                    new CatalogSource { Id = "winter-league-2019-schedule", Url = "https://sheets/schedule", Title = "Schedule" },
                ],
            },
        };

        await _service.Import(input);

        Context.ChangeTracker.Clear();
        var season = await Context.Seasons.AsNoTracking().SingleAsync();
        Assert.That(season.HistoricalSourceLinks, Is.EqualTo(new SeasonSourceLink[] { new("https://sheets/stats", "Stats"), new("https://sheets/schedule", "Schedule") }));
    }

    [Test]
    public async Task Import_ASeasonKeyedByAnOverride_StillLinksItsPrimaryWorkbookFirst()
    {
        var stats = new ArchiveSeason { SeasonName = "Winter League 2019", GameVersion = "halo3", League = "AGLA", Division = "Open", SourceWorkbook = "winter-league-2019", SourceSheet = "Stats", HistoricalSourceId = "custom-key", Players = [Player("Silva", team: "Rooster")] };
        var input = new HistoricalArchiveInput
        {
            Seasons = new UnifiedArchive { Seasons = [stats] },
            Catalog = new ArchiveCatalog { Sources = [new CatalogSource { Id = "winter-league-2019", Url = "https://sheets/stats", Title = "Stats" }] },
        };

        await _service.Import(input);

        Context.ChangeTracker.Clear();
        var season = await Context.Seasons.AsNoTracking().SingleAsync();
        Assert.That(season.HistoricalSourceLinks, Is.EqualTo(new SeasonSourceLink[] { new("https://sheets/stats", "Stats") }));
    }

    [Test]
    public async Task Import_ATeamNoLongerInTheArchive_LeavesAClaimOfItWithoutATeam()
    {
        await _service.Import(Input(Entry("Winter League 2019", "halo3", "AGLA", false, Player("Silva", team: "Rooster"))));
        Context.ChangeTracker.Clear();
        var rooster = await Context.Teams.AsNoTracking().SingleAsync();
        var placeholder = await Context.Users.AsNoTracking().SingleAsync(u => u.IsDummyUser);
        Context.XboxUsers.Add(XboxUser.FromXbox(9, "Silva"));
        var claim = GamertagClaim.Suggest(GamertagClaimKind.RosterMatch, 9, "Silva", "SILVA", placeholder.Id, rooster.SeasonID, rooster.TeamID);
        Context.GamertagClaims.Add(claim);
        await Context.SaveChangesAsync();
        Context.ChangeTracker.Clear();

        var report = await _service.Import(Input(Entry("Winter League 2019", "halo3", "AGLA", false, Player("Silva", team: "Chickens"))));

        Context.ChangeTracker.Clear();
        var kept = await Context.GamertagClaims.AsNoTracking().SingleAsync(c => c.GamertagClaimID == claim.GamertagClaimID);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.Errors, Is.Empty);
            Assert.That(report.TeamsRemoved, Is.EqualTo(1));
            Assert.That(await Context.Teams.AnyAsync(t => t.TeamID == rooster.TeamID), Is.False);
            Assert.That(kept.TeamID, Is.Null, "the claim stays, its removed team taken off it");
            Assert.That(kept.SeasonID, Is.EqualTo(rooster.SeasonID));
        }
    }

    [Test]
    public async Task Import_ASecondTitleForATier_AndATitleOfNoTeam_AreSkipped()
    {
        var input = new HistoricalArchiveInput
        {
            Seasons = Input(Entry("Winter League 2019", "halo3", "AGLA", false, Player("Silva", team: "Rooster"), Player("Hen", team: "Hens"))).Seasons,
            Championships = new ChampionsArchive
            {
                Champions =
                [
                    new ArchiveChampionship { Season = "Winter League 2019", Tier = "Pro", Team = "Rooster", Roster = ["Silva"] },
                    new ArchiveChampionship { Season = "Winter League 2019", Tier = "Pro", Team = "Hens", Roster = ["Hen"] },
                    new ArchiveChampionship { Season = "Winter League 2019", Tier = "Amateur", Team = "Subs", Roster = ["Hen"] },
                ],
            },
        };

        var report = await _service.Import(input);

        var titles = await Context.Set<PlayerChampionship>().AsNoTracking().Select(c => new { c.Tier, c.GamertagUsed }).ToListAsync();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.Skipped, Has.Some.EqualTo("winter-league-2019/Stats Pro champions: a second title for the tier (Hens)"));
            Assert.That(report.Skipped, Has.Some.EqualTo("winter-league-2019/Stats Amateur champions: no team named"));
            Assert.That(titles.Select(t => (t.Tier, t.GamertagUsed)), Is.EqualTo(ProSilvaOnly));
        }
    }

    private static readonly (string, string)[] ProSilvaOnly = [("Pro", "Silva")];
    private static readonly string[] FallSeasons = ["Fall League 2015 Halo 3", "Fall League 2015 Halo 4"];
    private static readonly (string, string)[] FallTitles = [("Silva", "Fall League 2015 Halo 3"), ("Hen", "Fall League 2015 Halo 4")];

    // ---------- Sheets of one season that were two seasons ----------

    [Test]
    public async Task Import_TabsOfOneSeasonThatWereTwo_AreOneSeasonNow_AndTheLeftoverIsRetiredWithItsTeams()
    {
        await _service.Import(TwoTabs("Summer League 2018 (Fantasy Rey)", "Summer League 2018"));
        Context.ChangeTracker.Clear();
        Assert.That(await Context.Seasons.CountAsync(), Is.EqualTo(2), "Imported as two seasons");

        var report = await _service.Import(TwoTabs("Summer League 2018", "Summer League 2018"));

        var seasons = await Context.Seasons.AsNoTracking().Select(s => new { s.SeasonName, s.HistoricalSourceID }).ToListAsync();
        var teams = await Context.Teams.AsNoTracking().Select(t => t.TeamName).ToListAsync();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.Errors, Is.Empty);
            Assert.That(report.SeasonsRetired, Is.EqualTo(1));
            Assert.That(seasons.Select(s => (s.SeasonName, s.HistoricalSourceID)), Is.EqualTo(MergedSeason));
            Assert.That(teams, Is.EquivalentTo(MergedTeams), "Both tabs' teams, in the one season");
        }
    }

    [Test]
    public async Task Import_ASheetTheBuilderJoinedToTheStatsTab_RetiresTheSeasonItMadeBefore()
    {
        await _service.Import(TwoTabs("Summer League 2018 (Fantasy Rey)", "Summer League 2018"));
        Context.ChangeTracker.Clear();
        var stats = Tab("Summer League 2018", "Total Stats", Player("Silva", team: "Cabs"));
        var joined = new ArchiveSeason
        {
            SeasonName = stats.SeasonName, GameVersion = stats.GameVersion, League = stats.League, Division = stats.Division,
            SourceWorkbook = stats.SourceWorkbook, SourceSheet = stats.SourceSheet, Players = stats.Players,
            AlsoFromSheets = ["sml18-fantasy/Fixtures & Results"],
        };

        var report = await _service.Import(new HistoricalArchiveInput { Seasons = new UnifiedArchive { Seasons = [joined] } });

        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.Errors, Is.Empty);
            Assert.That(report.SeasonsRetired, Is.EqualTo(1));
            Assert.That(await Context.Seasons.AsNoTracking().Select(s => new { s.SeasonName, s.HistoricalSourceID }).ToListAsync(),
                Is.EqualTo(new[] { new { SeasonName = "Summer League 2018", HistoricalSourceID = "sml18-fantasy/Total Stats" } }));
        }
    }

    [Test]
    public async Task Import_ALeftoverTwoSeasonsNameAsTheirs_IsRetiredOnce_AndFailsNothing()
    {
        await _service.Import(TwoTabs("Summer League 2018 (Fantasy Rey)", "Summer League 2018"));
        Context.ChangeTracker.Clear();
        static ArchiveSeason Joined(string name, string sheet)
        {
            var tab = Tab(name, sheet, Player("Silva", team: "Cabs"));
            return new ArchiveSeason
            {
                SeasonName = tab.SeasonName, GameVersion = tab.GameVersion, League = tab.League, Division = tab.Division,
                SourceWorkbook = tab.SourceWorkbook, SourceSheet = tab.SourceSheet, Players = tab.Players,
                AlsoFromSheets = ["sml18-fantasy/Fixtures & Results"],
            };
        }

        var report = await _service.Import(new HistoricalArchiveInput { Seasons = new UnifiedArchive { Seasons = [Joined("Summer League 2018", "Total Stats"), Joined("Other League", "Other Stats")] } });

        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.Errors, Is.Empty);
            Assert.That(report.SeasonsRetired, Is.EqualTo(1));
        }
    }

    [Test]
    public async Task Import_DryRun_LeavesTheSupersededSeasonAndListsIt()
    {
        await _service.Import(TwoTabs("Summer League 2018 (Fantasy Rey)", "Summer League 2018"));
        Context.ChangeTracker.Clear();

        var report = await _service.Run(TwoTabs("Summer League 2018", "Summer League 2018"), new HistoricalImportRunOptions { DryRun = true });

        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.SeasonRemovals.Select(r => r.SeasonKey), Does.Contain("sml18-fantasy/Fixtures & Results"));
            Assert.That(report.SeasonsRetired, Is.EqualTo(1), "The totals say what it would do");
        }
    }

    [Test]
    public async Task Import_DryRunOfAMerge_ShowsTheMergedSeasonToo_AndChangesNothing()
    {
        // The leftover holds the merged season's name, and the merged season's own sheet has no season yet
        await _service.Import(Input(Tab("Summer League 2018", "Fixtures & Results", Player("Hen", team: "Hens"))));
        Context.ChangeTracker.Clear();
        await Context.PlayerSeasonStats.ExecuteDeleteAsync();
        var before = await Snapshot();

        var report = await _service.Run(TwoTabs("Summer League 2018", "Summer League 2018"), new HistoricalImportRunOptions { DryRun = true });

        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.Errors, Is.Empty);
            Assert.That(report.Warnings, Has.None.Contain("not imported this run"), "The leftover would go, so the merged season is not held back");
            Assert.That(report.SeasonRemovals.Select(r => r.SeasonKey), Does.Contain("sml18-fantasy/Fixtures & Results"));
            Assert.That((report.SeasonsCreated, report.SeasonsUpdated), Is.EqualTo((1, 0)), "The merged season, new: not the leftover taken over");
            Assert.That(report.SeasonsRetired, Is.EqualTo(1));
            Assert.That(await Snapshot(), Is.EqualTo(before));
        }
    }

    [Test]
    public async Task Import_DryRunOfAMergeThatBringsRecordedGamesBack_ShowsThem_AndLeavesThemOnTheLeftover()
    {
        await _service.Import(WithGames(TwoTabs("Summer League 2018 (Fantasy Rey)", "Summer League 2018"), "sml18-fantasy/Fixtures & Results", "sml18#1", "sml18#2"));
        Context.ChangeTracker.Clear();
        var before = await Snapshot();
        var games = await Context.RecordedGames.AsNoTracking().OrderBy(g => g.SourceKey).Select(g => g.SeasonID).ToListAsync();

        var report = await _service.Run(WithGames(TwoTabs("Summer League 2018", "Summer League 2018"), "sml18-fantasy/Total Stats", "sml18#1", "sml18#2"),
            new HistoricalImportRunOptions { DryRun = true });

        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.Errors, Is.Empty);
            Assert.That(report.Warnings, Has.None.Contain("not imported this run"));
            Assert.That(report.RecordedGamesImported, Is.EqualTo(2));
            Assert.That(report.SeasonsRetired, Is.EqualTo(1));
            Assert.That(await Snapshot(), Is.EqualTo(before));
            Assert.That(await Context.RecordedGames.AsNoTracking().OrderBy(g => g.SourceKey).Select(g => g.SeasonID).ToListAsync(), Is.EqualTo(games));
        }
    }

    [Test]
    public async Task Import_DryRunOfAMergeTwoSeasonsNameTheLeftoverOf_ListsItOnce()
    {
        await _service.Import(TwoTabs("Summer League 2018 (Fantasy Rey)", "Summer League 2018"));
        Context.ChangeTracker.Clear();
        var input = JoinedToStatsTab();
        var other = Tab("Other League", "Other Stats", Player("Silva", team: "Cabs"));
        input.Seasons!.Seasons.Add(new ArchiveSeason
        {
            SeasonName = other.SeasonName, GameVersion = other.GameVersion, League = other.League, Division = other.Division,
            SourceWorkbook = other.SourceWorkbook, SourceSheet = other.SourceSheet, Players = other.Players,
            AlsoFromSheets = ["sml18-fantasy/Fixtures & Results"],
        });
        var before = await Snapshot();

        var report = await _service.Run(input, new HistoricalImportRunOptions { DryRun = true });

        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.Errors, Is.Empty);
            Assert.That(report.SeasonRemovals.Count(r => r.SeasonKey == "sml18-fantasy/Fixtures & Results"), Is.EqualTo(1));
            Assert.That(await Snapshot(), Is.EqualTo(before));
        }
    }

    [Test]
    public async Task Import_DryRunOfAMerge_FreesALeftoversNameForEverySeason_NotOnlyItsOwn()
    {
        // The leftover is "Other League"'s by its sheet, and holds the name of "Summer League 2018" in the same workbook
        await _service.Import(Input(Tab("Summer League 2018", "Fixtures & Results", Player("Hen", team: "Hens"))));
        Context.ChangeTracker.Clear();
        await Context.PlayerSeasonStats.ExecuteDeleteAsync();
        var other = Tab("Other League", "Other Stats", Player("Silva", team: "Cabs"));
        var input = Input(
            new ArchiveSeason
            {
                SeasonName = other.SeasonName, GameVersion = other.GameVersion, League = other.League, Division = other.Division,
                SourceWorkbook = other.SourceWorkbook, SourceSheet = other.SourceSheet, Players = other.Players,
                AlsoFromSheets = ["sml18-fantasy/Fixtures & Results"],
            },
            Tab("Summer League 2018", "Total Stats", Player("Hen", team: "Hens")));
        var before = await Snapshot();

        var report = await _service.Run(input, new HistoricalImportRunOptions { DryRun = true });

        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.Errors, Is.Empty);
            Assert.That((report.SeasonsCreated, report.SeasonsUpdated), Is.EqualTo((2, 0)), "Both new: the leftover is not taken over for its name");
            Assert.That(await Snapshot(), Is.EqualTo(before));
        }
    }

    [Test]
    public async Task Import_DryRunOfAMerge_TotalsWhatTheRealRunDoes()
    {
        await _service.Import(TwoTabs("Summer League 2018 (Fantasy Rey)", "Summer League 2018"));
        Context.ChangeTracker.Clear();
        var merged = TwoTabs("Summer League 2018", "Summer League 2018");

        var dry = await _service.Run(merged, new HistoricalImportRunOptions { DryRun = true });
        Context.ChangeTracker.Clear();
        var real = await _service.Import(merged);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(Removals(dry), Is.EqualTo(Removals(real)));
            Assert.That(real.SeasonsRetired, Is.EqualTo(1));
        }
    }

    private static (int, int, int, int, int, int) Removals(HistoricalImportReport report)
        => (report.SeasonsRetired, report.TeamsRemoved, report.StatsRemoved, report.ChampionshipsRemoved, report.AwardsRemoved, report.SeasonMatchesRemoved);

    [Test]
    public async Task Import_DryRunOfARename_ListsTheOldSeasonsRetirement_ThoughItsSuccessorIsNew()
    {
        var first = OneSeason("Summer League 2018", "sml18-fantasy/Stats#s14");
        await _service.Import(new HistoricalArchiveInput
        {
            Seasons = first.Seasons,
            RecordedGames = [Game("old#1", [("Silva", 1), ("Hen", 2)], "halo5", seasonKey: "sml18-fantasy/Stats#s14")],
        });
        Context.ChangeTracker.Clear();
        var before = await Snapshot();

        var report = await _service.Run(OneSeason("Summer League 2018 (Pro)", "sml18-fantasy/Stats#sPro"), new HistoricalImportRunOptions { DryRun = true });

        var removal = report.SeasonRemovals.SingleOrDefault(r => r.SeasonKey == "sml18-fantasy/Stats#s14");
        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.Errors, Is.Empty);
            Assert.That(removal?.StatsRemoved, Is.EqualTo(1), "What applying it deletes");
            Assert.That(removal?.Stopped, Is.False);
            Assert.That(report.SeasonsRetired, Is.EqualTo(1));
            Assert.That(report.Warnings, Has.Some.Contain("sml18-fantasy/Stats#s14").And.Contain("recorded games"));
            Assert.That(await Snapshot(), Is.EqualTo(before));
            Assert.That(await Context.RecordedGames.CountAsync(), Is.EqualTo(1));
        }
    }

    [Test]
    public async Task Import_DryRunOfARename_WhoseSuccessorWouldLoseItsStats_ListsNoRetirement()
    {
        await _service.Import(OneSeason("Summer League 2018", "sml18-fantasy/Stats#s14"));
        await _service.Import(OneSeason("Summer League 2018 (Pro)", "other-workbook/Stats#sPro"));
        Context.ChangeTracker.Clear();
        var withoutStats = OneSeason("Summer League 2018 (Pro)", "other-workbook/Stats#sPro", withStats: false);
        var sameSheet = OneSeason("Winter League 2018", "sml18-fantasy/Stats#s15");

        var report = await _service.Run(Input([.. withoutStats.Seasons.Seasons, .. sameSheet.Seasons.Seasons]), new HistoricalImportRunOptions { DryRun = true });

        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.Errors, Is.Empty);
            Assert.That(report.SeasonsRetired, Is.Zero, "The real run finds no successor with stats");
        }
    }

    [Test]
    public async Task Run_ADryRun_OfASeasonAdoptingATitlesOnlySeason_ListsNoRetirementOfIt()
    {
        var champions = new ChampionsArchive { Champions = [new ArchiveChampionship { Season = "Winter League 2011", Game = "Halo Reach", Tier = "Pro", Team = "Cabs", Roster = ["halfbreed105"] }] };
        await _service.Import(new HistoricalArchiveInput { Seasons = new UnifiedArchive(), Championships = champions });
        Context.ChangeTracker.Clear();
        var before = await Snapshot();
        var input = new HistoricalArchiveInput
        {
            Seasons = Input(Entry("Winter League 2011", "reach", "AGLA", false, Player("halfbreed105", team: "Cabs"))).Seasons,
            Championships = champions,
        };

        var report = await _service.Run(input, new HistoricalImportRunOptions { DryRun = true });

        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.Errors, Is.Empty);
            Assert.That((report.SeasonsCreated, report.SeasonsUpdated, report.SeasonsRetired), Is.EqualTo((0, 1, 0)), "As the real run: adopted, not retired");
            Assert.That(report.SeasonRemovals.Select(r => r.SeasonKey), Does.Not.Contain("history-agla-champions/Winter League 2011"));
            Assert.That(await Snapshot(), Is.EqualTo(before));
        }
    }

    /// <summary>The seasons, teams, stat rows and titles there are: what a dry run leaves as they were.</summary>
    private async Task<string> Snapshot()
    {
        var seasons = await Context.Seasons.AsNoTracking().OrderBy(s => s.SeasonID).Select(s => $"{s.SeasonID} {s.HistoricalSourceID} {s.SeasonName}").ToListAsync();
        var teams = await Context.Teams.AsNoTracking().OrderBy(t => t.TeamID).Select(t => $"{t.TeamID} {t.SeasonID} {t.TeamName}").ToListAsync();
        var stats = await Context.PlayerSeasonStats.CountAsync();
        var titles = await Context.Set<PlayerChampionship>().CountAsync();
        return string.Join('|', seasons.Concat(teams).Append($"{stats} stat rows, {titles} titles"));
    }

    private static HistoricalArchiveInput JoinedToStatsTab(params ArchiveForfeitInput[] forfeits)
    {
        var stats = Tab("Summer League 2018", "Total Stats", Player("Silva", team: "Cabs"), Player("Hen", team: "Hens"));
        var joined = new ArchiveSeason
        {
            SeasonName = stats.SeasonName, GameVersion = stats.GameVersion, League = stats.League, Division = stats.Division,
            SourceWorkbook = stats.SourceWorkbook, SourceSheet = stats.SourceSheet, Players = stats.Players,
            AlsoFromSheets = ["sml18-fantasy/Fixtures & Results"],
        };
        return new HistoricalArchiveInput { Seasons = new UnifiedArchive { Seasons = [joined] }, Forfeits = [.. forfeits] };
    }

    [Test]
    public async Task Run_NamingTheSheetAMergedSeasonReplaced_StillImportsItAndRetiresTheLeftover()
    {
        await _service.Import(TwoTabs("Summer League 2018 (Fantasy Rey)", "Summer League 2018"));
        Context.ChangeTracker.Clear();

        var report = await _service.Run(JoinedToStatsTab(), new HistoricalImportRunOptions { Seasons = new HashSet<string> { "sml18-fantasy/Fixtures & Results" } });

        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.Errors, Is.Empty);
            Assert.That(report.SeasonsRetired, Is.EqualTo(1));
            Assert.That(await Context.Seasons.AnyAsync(s => s.HistoricalSourceID == "sml18-fantasy/Fixtures & Results"), Is.False);
            Assert.That(await Context.Seasons.AnyAsync(s => s.HistoricalSourceID == "sml18-fantasy/Total Stats"), Is.True, "The merged season itself is imported");
        }
    }

    [Test]
    public async Task Run_NamingTheMergedSeasonsOwnSheet_ImportsItAndLeavesOthersOut()
    {
        var report = await _service.Run(JoinedToStatsTab(), new HistoricalImportRunOptions { Seasons = new HashSet<string> { "sml18-fantasy/Total Stats" } });

        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.Errors, Is.Empty);
            Assert.That(report.SeasonsCreated, Is.EqualTo(1));
        }
    }

    [Test]
    public async Task Run_NamingASheetNoSeasonHas_ImportsNothing()
    {
        var report = await _service.Run(JoinedToStatsTab(), new HistoricalImportRunOptions { Seasons = new HashSet<string> { "other/Sheet" } });

        Assert.That(report.SeasonsCreated, Is.Zero);
    }

    [Test]
    public async Task Import_AForfeitKeyedByTheSheetAMergedSeasonReplaced_GoesToTheMergedSeason()
    {
        var forfeit = new ArchiveForfeitInput
        {
            SeasonSourceId = "sml18-fantasy/Fixtures & Results", SourceKey = "sml18-fantasy/Fixtures & Results#1",
            Winner = "Cabs", Loser = "Hens", PlayedAt = new DateTime(2018, 7, 1, 0, 0, 0, DateTimeKind.Utc),
        };

        var report = await _service.Import(JoinedToStatsTab(forfeit));

        var season = await Context.Seasons.SingleAsync(s => s.HistoricalSourceID == "sml18-fantasy/Total Stats");
        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.Skipped, Has.None.Contain("no season with the key"));
            Assert.That(report.SeasonMatchesCreated, Is.EqualTo(1));
            Assert.That(await Context.SeasonMatches.CountAsync(m => m.SeasonID == season.SeasonID), Is.EqualTo(1), "The forfeit is the merged season's");
        }
    }

    private static HistoricalArchiveInput MergedSeasonAndOneOwningItsAlias(params ArchiveForfeitInput[] forfeits)
    {
        var merged = JoinedToStatsTab().Seasons!.Seasons[0];
        merged.AlsoFromSheets.Clear();
        merged.AlsoFromSheets.Add("sml18-fantasy/Other");
        var owner = Tab("Winter League 2018", "Other", Player("Silva", team: "Cabs"), Player("Hen", team: "Hens"));
        return new HistoricalArchiveInput { Seasons = new UnifiedArchive { Seasons = [merged, owner] }, Forfeits = [.. forfeits] };
    }

    [Test]
    public async Task Import_AForfeitKeyedByASheetAnotherSeasonOwns_GoesToTheOwner_NotTheMergedSeasonListingItAsAnAlias()
    {
        var forfeit = new ArchiveForfeitInput
        {
            SeasonSourceId = "sml18-fantasy/Other", SourceKey = "sml18-fantasy/Other#1",
            Winner = "Cabs", Loser = "Hens", PlayedAt = new DateTime(2018, 7, 1, 0, 0, 0, DateTimeKind.Utc),
        };

        var report = await _service.Import(MergedSeasonAndOneOwningItsAlias(forfeit));

        var owner = await Context.Seasons.SingleAsync(s => s.HistoricalSourceID == "sml18-fantasy/Other");
        var merged = await Context.Seasons.SingleAsync(s => s.HistoricalSourceID == "sml18-fantasy/Total Stats");
        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.Errors, Is.Empty);
            Assert.That(await Context.SeasonMatches.CountAsync(m => m.SeasonID == owner.SeasonID), Is.EqualTo(1));
            Assert.That(await Context.SeasonMatches.CountAsync(m => m.SeasonID == merged.SeasonID), Is.Zero);
        }
    }

    [Test]
    public async Task Run_NamingASheetAnotherSeasonOwns_ImportsTheOwner_AndLeavesItsImportedSeasonBe()
    {
        await _service.Import(MergedSeasonAndOneOwningItsAlias());
        Context.ChangeTracker.Clear();

        var report = await _service.Run(MergedSeasonAndOneOwningItsAlias(), new HistoricalImportRunOptions { Seasons = new HashSet<string> { "sml18-fantasy/Other" } });

        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.Errors, Is.Empty);
            Assert.That(report.SeasonsRetired, Is.Zero);
            Assert.That(report.SeasonsUpdated, Is.EqualTo(1), "Only the owner is imported");
            Assert.That(await Context.Seasons.AnyAsync(s => s.HistoricalSourceID == "sml18-fantasy/Other"), Is.True);
        }
    }

    [Test]
    public async Task Import_ASeasonWithNoListOfSheetsItReplaces_IsImported()
    {
        var season = Tab("Summer League 2018", "Total Stats", Player("Silva", team: "Cabs"));
        var withNull = new ArchiveSeason
        {
            SeasonName = season.SeasonName, GameVersion = season.GameVersion, League = season.League, Division = season.Division,
            SourceWorkbook = season.SourceWorkbook, SourceSheet = season.SourceSheet, Players = season.Players, AlsoFromSheets = null!,
        };

        var report = await _service.Import(new HistoricalArchiveInput { Seasons = new UnifiedArchive { Seasons = [withNull] } });

        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.Errors, Is.Empty);
            Assert.That(report.SeasonsCreated, Is.EqualTo(1));
        }
    }

    [Test]
    public async Task Import_ASupersededSeasonWithStats_IsKept_AndTheReportSaysWhy()
    {
        HistoricalArchiveInput WithStatsOnTheFixturesTab(string statsName) => new()
        {
            Seasons = new UnifiedArchive
            {
                Seasons = [Tab(statsName, "Total Stats", Player("Silva", team: "Cabs")), Tab("Summer League 2018", "Fixtures & Results", Player("Hen", team: "Hens"))],
            },
        };
        await _service.Import(WithStatsOnTheFixturesTab("Summer League 2018 (Fantasy Rey)"));
        Context.ChangeTracker.Clear();

        var report = await _service.Import(WithStatsOnTheFixturesTab("Summer League 2018"));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.SeasonsRetired, Is.Zero);
            Assert.That(report.Warnings, Has.Some.Contain("sml18-fantasy/Fixtures & Results").And.Contain("stats").And.Contain("left for a sysadmin"));
            Assert.That(await Context.Seasons.CountAsync(), Is.EqualTo(2), "Neither season is removed");
        }
    }

    private static HistoricalArchiveInput WithGames(HistoricalArchiveInput input, string seasonKey, params string[] gameKeys)
    {
        return new HistoricalArchiveInput
        {
            Seasons = input.Seasons, Championships = input.Championships,
            RecordedGames = [.. gameKeys.Select(k => Game(k, [("Silva", 1), ("Hen", 2)], "halo5", seasonKey: seasonKey))],
        };
    }

    [Test]
    public async Task Import_ASupersededSeasonWhoseRecordedGamesTheMergedSeasonBringsBack_IsRetired_AndTheGamesAreTheMergedSeasons()
    {
        await _service.Import(WithGames(TwoTabs("Summer League 2018 (Fantasy Rey)", "Summer League 2018"), "sml18-fantasy/Fixtures & Results", "sml18#1", "sml18#2"));
        Context.ChangeTracker.Clear();
        Assert.That(await Context.RecordedGames.CountAsync(), Is.EqualTo(2));

        var report = await _service.Import(WithGames(TwoTabs("Summer League 2018", "Summer League 2018"), "sml18-fantasy/Total Stats", "sml18#1", "sml18#2"));

        var merged = await Context.Seasons.SingleAsync();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.Errors, Is.Empty);
            Assert.That(report.SeasonsRetired, Is.EqualTo(1));
            Assert.That(report.Warnings, Has.None.Contain("left for a sysadmin"));
            Assert.That(merged.HistoricalSourceID, Is.EqualTo("sml18-fantasy/Total Stats"));
            Assert.That(await Context.RecordedGames.Select(g => g.SeasonID).ToListAsync(), Is.EqualTo(new int?[] { merged.SeasonID, merged.SeasonID }));
        }
    }

    [Test]
    public async Task Import_ASupersededSeasonWithRecordedGamesTheMergedSeasonDoesNotBringBack_IsKept_AndTheReportSaysWhy()
    {
        await _service.Import(WithGames(TwoTabs("Summer League 2018 (Fantasy Rey)", "Summer League 2018"), "sml18-fantasy/Fixtures & Results", "sml18#1", "sml18#2"));
        Context.ChangeTracker.Clear();

        var report = await _service.Import(WithGames(TwoTabs("Summer League 2018", "Summer League 2018"), "sml18-fantasy/Total Stats", "sml18#1"));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.SeasonsRetired, Is.Zero);
            Assert.That(report.Warnings, Has.Some.Contain("sml18-fantasy/Fixtures & Results").And.Contain("recorded games").And.Contain("left for a sysadmin"));
            Assert.That(await Context.RecordedGames.CountAsync(), Is.EqualTo(2), "No game is lost");
        }
    }

    private static readonly string[] OnlyThePro = ["sml18-fantasy/Stats#sPro"];

    private static HistoricalArchiveInput OneSeason(string name, string key, string league = "AGLA", bool withStats = true)
    {
        var tab = Tab(name, "Stats", withStats ? [Player("Silva", team: "Cabs")] : []);
        var season = new ArchiveSeason
        {
            SeasonName = tab.SeasonName, GameVersion = tab.GameVersion, League = league, Division = tab.Division,
            SourceWorkbook = tab.SourceWorkbook, SourceSheet = tab.SourceSheet, Players = tab.Players, HistoricalSourceId = key,
        };
        return new HistoricalArchiveInput { Seasons = new UnifiedArchive { Seasons = [season] } };
    }

    [Test]
    public async Task Import_ASeasonWhoseSheetKeyIsGone_AndWhoseNameIsTheStartOfAnotherSeasonsName_IsRetiredWithItsStats()
    {
        await _service.Import(OneSeason("Summer League 2018", "sml18-fantasy/Stats#s14"));
        Context.ChangeTracker.Clear();
        Assert.That(await Context.PlayerSeasonStats.CountAsync(), Is.EqualTo(1));

        var report = await _service.Import(OneSeason("Summer League 2018 (Pro)", "sml18-fantasy/Stats#sPro"));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.Errors, Is.Empty);
            Assert.That(report.SeasonsRetired, Is.EqualTo(1));
            Assert.That(await Context.Seasons.Select(s => s.HistoricalSourceID).ToListAsync(), Is.EqualTo(OnlyThePro));
            Assert.That(await Context.PlayerSeasonStats.CountAsync(), Is.EqualTo(1), "Only the new season's stats are left");
        }
    }

    [Test]
    public async Task Import_ARenamedSeasonWithRecordedGamesUnderKeysTheArchiveNoLongerHas_IsRetired_AndTheGamesGoWithIt()
    {
        var first = OneSeason("Summer League 2018", "sml18-fantasy/Stats#s14");
        await _service.Import(new HistoricalArchiveInput
        {
            Seasons = first.Seasons,
            RecordedGames = [Game("old#1", [("Silva", 1), ("Hen", 2)], "halo5", seasonKey: "sml18-fantasy/Stats#s14")],
        });
        Context.ChangeTracker.Clear();
        Assert.That(await Context.RecordedGames.CountAsync(), Is.EqualTo(1));

        var report = await _service.Import(OneSeason("Summer League 2018 (Pro)", "sml18-fantasy/Stats#sPro"));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.Errors, Is.Empty);
            Assert.That(report.SeasonsRetired, Is.EqualTo(1));
            Assert.That(await Context.RecordedGames.CountAsync(), Is.Zero);
            Assert.That(await Context.Seasons.Select(s => s.HistoricalSourceID).ToListAsync(), Is.EqualTo(OnlyThePro));
        }
    }

    [Test]
    public async Task Import_ASeasonWhoseSheetKeyIsGone_WithNoSeasonOfAnExtendedName_IsKept()
    {
        await _service.Import(OneSeason("Summer League 2018", "sml18-fantasy/Stats#s14"));
        Context.ChangeTracker.Clear();

        var report = await _service.Import(OneSeason("Winter League 2018", "sml18-fantasy/Stats#s15"));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.SeasonsRetired, Is.Zero);
            Assert.That(await Context.Seasons.CountAsync(), Is.EqualTo(2));
        }
    }

    [Test]
    public async Task Import_ASeasonWhoseSheetIsNotInTheArchiveAtAll_IsKept_EvenWhenAnotherSeasonHasAnExtendedName()
    {
        await _service.Import(OneSeason("Summer League 2018", "sml18-fantasy/Stats#s14"));
        Context.ChangeTracker.Clear();

        var report = await _service.Import(OneSeason("Summer League 2018 (Pro)", "other-workbook/Stats#sPro"));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.SeasonsRetired, Is.Zero, "A source that failed to load must not retire what it used to give");
            Assert.That(await Context.Seasons.CountAsync(), Is.EqualTo(2));
        }
    }

    [Test]
    public async Task Import_ASeasonWhoseNameExtendedSeasonIsAnotherLeagues_IsKept()
    {
        await _service.Import(OneSeason("Summer League 2018", "sml18-fantasy/Stats#s14"));
        Context.ChangeTracker.Clear();

        var report = await _service.Import(OneSeason("Summer League 2018 (Pro)", "sml18-fantasy/Stats#sPro", league: "GGL"));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.SeasonsRetired, Is.Zero);
            Assert.That(await Context.Seasons.CountAsync(), Is.EqualTo(2));
        }
    }

    [Test]
    public async Task Import_ASeasonWhoseExtendedNamedSeasonHasNoStats_IsKept_ItsStatsAreTheOnlyCopy()
    {
        await _service.Import(OneSeason("Summer League 2018", "sml18-fantasy/Stats#s14"));
        Context.ChangeTracker.Clear();

        var report = await _service.Import(OneSeason("Summer League 2018 (Pro)", "sml18-fantasy/Stats#sPro", withStats: false));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.SeasonsRetired, Is.Zero);
            Assert.That(await Context.PlayerSeasonStats.CountAsync(), Is.EqualTo(1));
        }
    }

    [Test]
    public async Task Run_APartialRun_DoesNotRetireAStaleKeySeasonItWasNotAskedFor()
    {
        await _service.Import(OneSeason("Summer League 2018", "sml18-fantasy/Stats#s14"));
        Context.ChangeTracker.Clear();

        var report = await _service.Run(OneSeason("Summer League 2018 (Pro)", "sml18-fantasy/Stats#sPro"), new HistoricalImportRunOptions { Seasons = new HashSet<string> { "sml18-fantasy/Stats#sPro" } });

        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.SeasonsRetired, Is.Zero);
            Assert.That(await Context.Seasons.CountAsync(), Is.EqualTo(2));
        }
    }

    [Test]
    public async Task Run_APartialRun_RetiresAStaleKeySeasonItWasAskedFor()
    {
        await _service.Import(OneSeason("Summer League 2018", "sml18-fantasy/Stats#s14"));
        Context.ChangeTracker.Clear();

        var report = await _service.Run(OneSeason("Summer League 2018 (Pro)", "sml18-fantasy/Stats#sPro"), new HistoricalImportRunOptions { Seasons = new HashSet<string> { "sml18-fantasy/Stats#sPro", "sml18-fantasy/Stats#s14" } });

        Assert.That(report.SeasonsRetired, Is.EqualTo(1));
    }

    [Test]
    public async Task Run_ASupersededSeasonWithATitle_StopsForReviewUnderTheGuardrail_AndIsKept()
    {
        await _service.Import(TwoTabs("Summer League 2018 (Fantasy Rey)", "Summer League 2018"));
        Context.ChangeTracker.Clear();

        var report = await _service.Run(TwoTabs("Summer League 2018", "Summer League 2018"), new HistoricalImportRunOptions { Guardrail = new HistoricalGuardrailOptions() });

        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.SeasonsRetired, Is.Zero);
            Assert.That(report.SeasonRemovals.Single(r => r.SeasonKey == "sml18-fantasy/Fixtures & Results").Stopped, Is.True);
            Assert.That(report.Warnings, Has.Some.Contain("stopped for review"));
            Assert.That(await Context.Seasons.AnyAsync(s => s.HistoricalSourceID == "sml18-fantasy/Fixtures & Results"), Is.True, "Kept for review");
        }
    }

    [Test]
    public async Task Import_ASupersededSeasonWithAnAwardNamingItsTeam_IsRetiredWithTheAward()
    {
        static HistoricalArchiveInput WithAward(string statsName)
        {
            var input = TwoTabs(statsName, "Summer League 2018");
            input.Seasons!.Seasons[1].Awards.Add(new ArchiveAward { Name = "Team Most Goals", Winner = "Hens", IsTeam = true, Value = "9" });
            return input;
        }
        await _service.Import(WithAward("Summer League 2018 (Fantasy Rey)"));
        Context.ChangeTracker.Clear();
        Assert.That(await Context.Seasons.Awards().CountAsync(), Is.EqualTo(1), "The leftover has the award");

        var report = await _service.Import(TwoTabs("Summer League 2018", "Summer League 2018"));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.Errors, Is.Empty);
            Assert.That(report.SeasonsRetired, Is.EqualTo(1));
            Assert.That(await Context.Seasons.Awards().CountAsync(), Is.Zero, "The award went with its season");
        }
    }

    [Test]
    public async Task Run_AMergedSeasonWhoseLeftoverStays_IsNotImportedThisRun_AndNothingFailsOnItsName()
    {
        await _service.Import(TwoTabs("Summer League 2018 (Fantasy Rey)", "Summer League 2018"));
        Context.ChangeTracker.Clear();

        var report = await _service.Run(TwoTabs("Summer League 2018", "Summer League 2018"), new HistoricalImportRunOptions { Guardrail = new HistoricalGuardrailOptions() });

        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.Errors, Is.Empty, "no duplicate season name");
            Assert.That(report.Warnings, Has.Some.Contain("not imported this run"));
            Assert.That(await Context.Seasons.Select(s => s.SeasonName).ToListAsync(), Is.EquivalentTo(BothLeftAsTheyWere), "both stay as they were");
        }
    }

    [Test]
    public async Task Import_DryRun_CountsTheSchedulePartingWithASupersededSeasonRemovesToo()
    {
        await _service.Import(TwoTabs("Summer League 2018 (Fantasy Rey)", "Summer League 2018"));
        var leftover = await Context.Seasons.AsNoTracking().SingleAsync(s => s.HistoricalSourceID == "sml18-fantasy/Fixtures & Results");
        var hens = await Context.Teams.AsNoTracking().SingleAsync(t => t.SeasonID == leftover.SeasonID && t.TeamName == "Hens");
        Context.SeasonMatches.Add(SeasonMatch.Imported(leftover.SeasonID, hens.TeamID, null, 0, 0, 1, null, null));
        Context.SeasonMatches.Add(SeasonMatch.Imported(leftover.SeasonID, null, null, 0, 0, 1, null, null));
        await Context.SaveChangesAsync();
        Context.ChangeTracker.Clear();

        var report = await _service.Run(TwoTabs("Summer League 2018", "Summer League 2018"), new HistoricalImportRunOptions { DryRun = true });

        var removal = report.SeasonRemovals.Single(r => r.SeasonKey == "sml18-fantasy/Fixtures & Results");
        using (Assert.EnterMultipleScope())
        {
            Assert.That((removal.MatchesBefore, removal.MatchesRemoved), Is.EqualTo((2, 2)), "Every match of a season that goes, a bracket slot with no team included");
            Assert.That(removal.Summary, Does.Contain("2 of 2 matches"));
        }
    }

    [Test]
    public void TheGuardrail_StopsASeasonThatLosesItsSchedule_ButNotOneThatLosesNone()
    {
        var guardrail = new HistoricalGuardrailOptions();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(guardrail.Exceeded(new HistoricalSeasonRemoval { SeasonKey = "s", MatchesBefore = 10, MatchesRemoved = 10 }), Is.True);
            Assert.That(guardrail.Exceeded(new HistoricalSeasonRemoval { SeasonKey = "s", MatchesBefore = 10, MatchesRemoved = 1 }), Is.False, "Under the share");
            Assert.That(guardrail.Exceeded(new HistoricalSeasonRemoval { SeasonKey = "s", MatchesBefore = 10 }), Is.False);
        }
    }

    private static readonly string[] BothLeftAsTheyWere = ["Summer League 2018 (Fantasy Rey)", "Summer League 2018"];
    private static readonly (string, string)[] MergedSeason = [("Summer League 2018", "sml18-fantasy/Total Stats")];
    private static readonly string[] MergedTeams = ["Cabs", "Hens"];

    // ---------- A titles-only season: adopted by its season, or retired ----------

    [Test]
    public async Task Import_TitlesOfASeasonPlayedInTwoGames_GoToTheSeasonOfTheirGame_AndTheTitlesOnlySeasonIsRetired()
    {
        var champions = new ChampionsArchive
        {
            Champions =
            [
                new ArchiveChampionship { Season = "Fall League 2015", Game = "MCC Halo 3", Tier = "Open", Team = "Cabs", Roster = ["Silva"] },
                new ArchiveChampionship { Season = "Fall League 2015", Game = "MCC Halo 4", Tier = "Open", Team = "Hens", Roster = ["Hen"] },
            ],
        };
        await _service.Import(new HistoricalArchiveInput { Seasons = new UnifiedArchive(), Championships = champions });
        Context.ChangeTracker.Clear();

        var report = await _service.Import(new HistoricalArchiveInput
        {
            Seasons = new UnifiedArchive
            {
                Seasons =
                [
                    Entry("Fall League 2015 Halo 3", "halo3", "AGLA", false, Player("Silva", team: "Cabs")),
                    Entry("Fall League 2015 Halo 4", "halo4", "AGLA", false, Player("Hen", team: "Hens")),
                ],
            },
            Championships = champions,
        });

        var titles = await Context.Set<PlayerChampionship>().AsNoTracking().Include(c => c.Season).Select(c => new { c.GamertagUsed, c.Season.SeasonName }).ToListAsync();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.Errors, Is.Empty);
            Assert.That(report.SeasonsRetired, Is.EqualTo(1), "The titles-only 'Fall League 2015'");
            Assert.That(await Context.Seasons.Select(s => s.SeasonName).ToListAsync(), Is.EquivalentTo(FallSeasons));
            Assert.That(titles.Select(t => (t.GamertagUsed, t.SeasonName)), Is.EquivalentTo(FallTitles));
        }
    }

    [Test]
    public async Task Import_ASeasonOfATitlesOnlySeasonsName_AdoptsIt()
    {
        var champions = new ChampionsArchive { Champions = [new ArchiveChampionship { Season = "Winter League 2011", Game = "Halo Reach", Tier = "Pro", Team = "Cabs", Roster = ["halfbreed105"] }] };
        await _service.Import(new HistoricalArchiveInput { Seasons = new UnifiedArchive(), Championships = champions });
        var titlesOnly = await Context.Seasons.AsNoTracking().SingleAsync();
        Context.ChangeTracker.Clear();

        var report = await _service.Import(new HistoricalArchiveInput
        {
            Seasons = Input(Entry("Winter League 2011", "reach", "AGLA", false, Player("halfbreed105", team: "Cabs"))).Seasons,
            Championships = champions,
        });

        var season = await Context.Seasons.AsNoTracking().SingleAsync();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.Errors, Is.Empty);
            Assert.That((report.SeasonsCreated, report.SeasonsUpdated, report.SeasonsRetired), Is.EqualTo((0, 1, 0)));
            Assert.That(season.SeasonID, Is.EqualTo(titlesOnly.SeasonID), "The same season, now keyed by its sheet");
            Assert.That(titlesOnly.HistoricalSourceID, Is.EqualTo("history-agla-champions/Winter League 2011"));
            Assert.That(season.HistoricalSourceID, Is.EqualTo("winter-league-2011/Stats"));
            Assert.That(await Context.Set<PlayerChampionship>().CountAsync(), Is.EqualTo(1));
        }
    }

    private static ChampionsArchive LegacyAndRookieChampions() => new()
    {
        Champions =
        [
            new ArchiveChampionship { Season = "Winter League 2021", Game = "Halo 3", Tier = "Legacy", Team = "Wolves", Captain = "Alpha", Roster = ["Alpha"] },
            new ArchiveChampionship { Season = "Winter League 2021", Game = "Halo 3", Tier = "Rookie", Team = "Cubs", Captain = "Beta", Roster = ["Beta"] },
        ],
    };

    private static HistoricalArchiveInput LegacyAndRookieStats(ChampionsArchive champions) => new()
    {
        Seasons = Input(
            Entry("Winter League 2021 (Legacy)", "halo3", "AGLA", false, Player("Alpha", team: "Wolves")),
            Entry("Winter League 2021 (Rookie)", "halo3", "AGLA", false, Player("Beta", team: "Cubs"))).Seasons,
        Championships = champions,
    };

    /// <summary>The champions record alone: one titles-only season holding both tiers' titles.</summary>
    private async Task<Season> TitlesOnlySeason(ChampionsArchive champions)
    {
        await _service.Import(new HistoricalArchiveInput { Seasons = new UnifiedArchive(), Championships = champions });
        Context.ChangeTracker.Clear();
        return await Context.Seasons.AsNoTracking().SingleAsync(s => s.SeasonName == "Winter League 2021");
    }

    [Test]
    public async Task Import_ATitlesOnlySeasonWhoseTitlesMoved_IsRetired_WithItsTeamsAndTitles()
    {
        var champions = LegacyAndRookieChampions();
        var titlesOnly = await TitlesOnlySeason(champions);

        var report = await _service.Import(LegacyAndRookieStats(champions));

        Context.ChangeTracker.Clear();
        var titles = await Context.Set<PlayerChampionship>().AsNoTracking().Include(c => c.Season).ToListAsync();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.Errors, Is.Empty);
            Assert.That(report.SeasonsRetired, Is.EqualTo(1));
            Assert.That(report.SeasonRemovals.Single(r => r.SeasonKey == titlesOnly.HistoricalSourceID).Summary, Is.EqualTo("0 of 0 stat rows, 2 of 2 teams, 2 of 2 titles"));
            Assert.That(report.ChampionshipsRemoved, Is.EqualTo(2));
            Assert.That(await Context.Seasons.AnyAsync(s => s.SeasonID == titlesOnly.SeasonID), Is.False);
            Assert.That(await Context.Teams.CountAsync(t => t.SeasonID == titlesOnly.SeasonID), Is.Zero);
            Assert.That(titles.Select(t => (t.GamertagUsed, t.Season.SeasonName)), Is.EquivalentTo(TitlesInTheirTiers));
        }
    }

    private static readonly (string, string)[] TitlesInTheirTiers = [("Alpha", "Winter League 2021 (Legacy)"), ("Beta", "Winter League 2021 (Rookie)")];

    [Test]
    public async Task Import_ATitlesOnlySeasonAVodPointsAt_IsKept_AndSaysWhy()
    {
        var champions = LegacyAndRookieChampions();
        var titlesOnly = await TitlesOnlySeason(champions);
        Context.Vods.Add(Vod.Seed("wl21video00", "WL21 Final", new DateTime(2021, 3, 1, 0, 0, 0, DateTimeKind.Utc), VodMatchStatus.Confirmed, titlesOnly.SeasonID));
        await Context.SaveChangesAsync();
        Context.ChangeTracker.Clear();

        var report = await _service.Import(LegacyAndRookieStats(champions));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.Errors, Is.Empty);
            Assert.That(report.SeasonsRetired, Is.Zero);
            Assert.That(report.Warnings, Has.Some.EqualTo($"{titlesOnly.HistoricalSourceID}: its titles are another season's now, but it has VODs; left for a sysadmin"));
            Assert.That(await Context.Seasons.AnyAsync(s => s.SeasonID == titlesOnly.SeasonID), Is.True);
        }
    }

    [Test]
    public async Task Import_ATitlesOnlySeasonWithRules_IsKept_AndSaysWhy()
    {
        var champions = LegacyAndRookieChampions();
        var titlesOnly = await TitlesOnlySeason(champions);
        Context.SeasonRules.Add(SeasonRules.Draft(titlesOnly.SeasonID, """{"type":"doc","content":[{"type":"paragraph","content":[{"type":"text","text":"Test text"}]}]}"""));
        await Context.SaveChangesAsync();
        Context.ChangeTracker.Clear();

        var report = await _service.Import(LegacyAndRookieStats(champions));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.SeasonsRetired, Is.Zero);
            Assert.That(report.Warnings, Has.Some.EqualTo($"{titlesOnly.HistoricalSourceID}: its titles are another season's now, but it has rules; left for a sysadmin"));
            Assert.That(await Context.Seasons.AnyAsync(s => s.SeasonID == titlesOnly.SeasonID), Is.True);
        }
    }

    [Test]
    public async Task Run_TheGuardrail_StopsRetiringATitlesOnlySeason()
    {
        var champions = LegacyAndRookieChampions();
        var titlesOnly = await TitlesOnlySeason(champions);

        var report = await _service.Run(LegacyAndRookieStats(champions), new HistoricalImportRunOptions { Guardrail = new HistoricalGuardrailOptions() });

        Context.ChangeTracker.Clear();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.SeasonsRetired, Is.Zero);
            Assert.That(report.SeasonRemovals.Single(r => r.SeasonKey == titlesOnly.HistoricalSourceID).Stopped, Is.True);
            Assert.That(report.Warnings, Has.Some.EqualTo($"{titlesOnly.HistoricalSourceID}: stopped for review, retiring it would remove 0 of 0 stat rows, 2 of 2 teams, 2 of 2 titles"));
            Assert.That(await Context.Seasons.AnyAsync(s => s.SeasonID == titlesOnly.SeasonID), Is.True);
            Assert.That(await Context.Set<PlayerChampionship>().CountAsync(c => c.SeasonID == titlesOnly.SeasonID), Is.EqualTo(2), "Rolled back");
        }
    }

    [Test]
    public async Task Run_ADryRun_ReportsRetiringATitlesOnlySeason_ButKeepsIt()
    {
        var champions = LegacyAndRookieChampions();
        var titlesOnly = await TitlesOnlySeason(champions);

        var report = await _service.Run(LegacyAndRookieStats(champions), new HistoricalImportRunOptions { DryRun = true });

        Context.ChangeTracker.Clear();
        var removal = report.SeasonRemovals.Single(r => r.SeasonKey == titlesOnly.HistoricalSourceID);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.SeasonsRetired, Is.EqualTo(1), "Would be");
            Assert.That((removal.Stopped, removal.TitlesRemoved, removal.TeamsRemoved), Is.EqualTo((false, 2, 2)));
            Assert.That(await Context.Seasons.CountAsync(), Is.EqualTo(1), "Rolled back: neither tier's season was kept, nor the retirement");
        }
    }

    // ---------- Recorded games ----------

    [Test]
    public async Task Import_RecordedGames_OfAnUnknownGame_ListedTwice_OrAPulledWaypointMatch_AreSkipped()
    {
        var matchId = new Guid("eeeeeeee-2222-3333-4444-555555555555");
        await AddMatch(Context, matchId, (1, "Waypoint One", Outcomes.Won, 5, 3), (2, "Waypoint Two", Outcomes.Lost, 5, 3));
        var input = CupWith(
            Game("cup#1", [("Alpha One", 1), ("Beta One", 2)], gameVersion: "nope"),
            Game("cup#2", [("Alpha One", 1), ("Beta One", 2)]),
            Game("CUP#2", [("Alpha One", 1), ("Beta One", 2)]),
            Game("cup#3", [("Alpha One", 1), ("Beta One", 2)], waypointMatchId: matchId.ToString()));

        var report = await _service.Import(input);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.Errors, Is.Empty);
            Assert.That(report.Skipped, Has.Some.EqualTo("Recorded game cup#1: unknown game version 'nope'"));
            Assert.That(report.Skipped, Has.Some.EqualTo("Recorded game CUP#2: listed twice"));
            Assert.That(report.Warnings, Has.Some.EqualTo($"Recorded game cup#3: skipped, it is Waypoint match {matchId}"));
            Assert.That((report.RecordedGamesImported, report.RecordedGamesSkippedAsWaypoint), Is.EqualTo((1, 1)));
            Assert.That(await Context.RecordedGames.Select(g => g.SourceKey).ToListAsync(), Is.EqualTo(Cup2Only));
        }
    }

    private static readonly string[] Cup2Only = ["cup#2"];

    [Test]
    public async Task Import_ARecordedGameBothOfWhoseSidesAreOneTeam_IsLinkedWithoutTeams()
    {
        var report = await _service.Import(CupWith(Game("cup#1", [("Alpha One", 1), ("Alpha Two", 2)])));

        var game = await Context.RecordedGames.AsNoTracking().Include(g => g.Teams).SingleAsync();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.Errors, Is.Empty);
            Assert.That(report.Warnings, Has.Some.EqualTo("Recorded game cup#1: both sides are Alpha; linked without teams"));
            Assert.That(game.Teams.Select(t => t.TeamID), Is.All.Null);
            Assert.That(report.RecordedGamesImported, Is.EqualTo(1));
        }
    }

    [Test]
    public async Task Import_RecordedGamesWithASideOfNoSeasonTeam_AreWarnedOfOnce()
    {
        var report = await _service.Import(CupWith(
            Game("cup#1", [("Gamma", 1), ("Delta", 2)]),
            Game("cup#2", [("Alpha One", 1), ("Epsilon", 2)])));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.Errors, Is.Empty);
            Assert.That(report.Warnings.Count(w => w.Contains("recorded game(s) with a side that is none of the season's teams")), Is.EqualTo(1));
            Assert.That(report.Warnings, Has.Some.EqualTo("mcc-cup-2016/Stats: 2 recorded game(s) with a side that is none of the season's teams (by its players' teams or its name): cup#1, cup#2"));
        }
    }

    [Test]
    public async Task Import_APlayoffRecordedGame_IsABracketMatch_SeededForItsTeamsFirstSeries()
    {
        var report = await _service.Import(CupWith(Game("cup#1", [("Alpha One", 1), ("Beta One", 2)], isPlayoffs: true)));

        var match = await Context.SeasonMatches.AsNoTracking().Include(m => m.BracketMatch).SingleAsync();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.Errors, Is.Empty);
            Assert.That((match.BracketMatch!.RoundNumber, match.BracketMatch.MatchNumber), Is.EqualTo((1, 1)));
            Assert.That((match.BracketMatch.HomeTeamSeedNumber, match.BracketMatch.AwayTeamSeedNumber), Is.EqualTo(((int?)1, (int?)2)));
            Assert.That((match.HomeTeamScore, match.AwayTeamScore), Is.EqualTo(((int?)1, (int?)0)));
        }
    }

    [Test]
    public async Task Import_ARecordedGameNoLongerInTheArchive_IsRemoved_WithItsSeries()
    {
        // cup#2 is a scrim: a game of the season in no series. It stays in the archive, so the season still has
        // recorded games (with none at all, HistoricalImportService leaves its earlier games alone).
        var scrim = Game("cup#2", [("Alpha One", 1), ("Beta One", 2)], isScrim: true);
        await _service.Import(CupWith(Game("cup#1", [("Alpha One", 1), ("Beta One", 2)]), scrim));
        Context.ChangeTracker.Clear();
        Assert.That(await Context.SeasonMatches.CountAsync(), Is.EqualTo(1));

        var report = await _service.Import(CupWith(scrim));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.Errors, Is.Empty);
            Assert.That(report.RecordedGamesRemoved, Is.EqualTo(1));
            Assert.That(await Context.RecordedGames.Select(g => g.SourceKey).ToListAsync(), Is.EqualTo(Cup2Only));
            Assert.That(await Context.SeasonMatches.CountAsync(), Is.Zero, "Its series had no other game");
        }
    }

    [Test]
    public async Task Import_NoRecordedGamesForTheSeason_LeavesItsEarlierGames()
    {
        await _service.Import(CupWith(Game("cup#1", [("Alpha One", 1), ("Beta One", 2)])));
        Context.ChangeTracker.Clear();

        var report = await _service.Import(CupWith());

        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.RecordedGamesRemoved, Is.Zero);
            Assert.That(await Context.RecordedGames.CountAsync(), Is.EqualTo(1));
            Assert.That(await Context.SeasonMatches.CountAsync(), Is.EqualTo(1));
        }
    }

    [Test]
    public async Task Import_ARecordedGameThatIsAScrimNow_LeavesItsSeries()
    {
        await _service.Import(CupWith(Game("cup#1", [("Alpha One", 1), ("Beta One", 2)])));
        Context.ChangeTracker.Clear();

        var report = await _service.Import(CupWith(Game("cup#1", [("Alpha One", 1), ("Beta One", 2)], isScrim: true)));

        var game = await Context.RecordedGames.AsNoTracking().Include(g => g.SeriesGame).SingleAsync();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.Errors, Is.Empty);
            Assert.That(report.RecordedGamesImported, Is.EqualTo(1));
            Assert.That(game.SeriesGame, Is.Null, "Out of the series an earlier import put it in");
            Assert.That(await Context.SeasonMatches.CountAsync(), Is.Zero, "A scrim is in no series");
        }
    }

    [Test]
    public async Task Import_TotalsRowGamertags_AreSkippedInStatsAndRecordedGames()
    {
        var season = Entry("MCC Cup 2016", "halo3", "AGLA", false,
            Player("Alpha One", team: "Alpha"),
            Player("Total", team: "Alpha"),
            Player("Totals", team: "Beta"),
            Player("Average Joe", team: "Beta"));
        var input = new HistoricalArchiveInput
        {
            Seasons = new UnifiedArchive { Seasons = [season] },
            RecordedGames =
            [
                Game("cup#1", [("Alpha One", 1), ("Total", 1), ("Totals", 2), ("Average Joe", 2)]),
            ],
        };

        var report = await _service.Import(input);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.Errors, Is.Empty);
            Assert.That(await Context.PlayerSeasonStats.Select(p => p.Gamertag).ToListAsync(), Is.EquivalentTo(ExpectedNonTotalPlayers));
            Assert.That(await Context.RecordedGameLines.Select(p => p.Gamertag).ToListAsync(), Is.EquivalentTo(ExpectedNonTotalPlayers));
        }
    }

    private static readonly string[] ExpectedNonTotalPlayers = ["Alpha One", "Average Joe"];

    [Test]
    public async Task Import_APlayoffGameBecomesAScrim_WhenALaterSeriesIsFedByIt_RemovesBothSlotsWithoutAnError()
    {
        // Alpha beats Beta, then Alpha plays Gamma: the second slot's home side is "the winner of the first"
        HistoricalArchiveInput Playoffs(bool firstIsScrim) => new()
        {
            Seasons = new UnifiedArchive
            {
                Seasons = [Entry("MCC Cup 2016", "halo3", "AGLA", false,
                    Player("Alpha One", team: "Alpha"), Player("Beta One", team: "Beta"), Player("Gamma One", team: "Gamma"))],
            },
            RecordedGames =
            [
                Game("cup#1", [("Alpha One", 1), ("Beta One", 2)], isPlayoffs: true, isScrim: firstIsScrim),
                Game("cup#2", [("Alpha One", 1), ("Gamma One", 2)], isPlayoffs: true, playedAt: CupPlayedAt.AddDays(1)),
            ],
        };
        await _service.Import(Playoffs(false));
        Context.ChangeTracker.Clear();
        Assert.That(await Context.SeasonMatches.CountAsync(m => m.BracketMatch != null), Is.EqualTo(2));

        var report = await _service.Import(Playoffs(true));

        Context.ChangeTracker.Clear();
        var slots = await Context.SeasonMatches.Include(m => m.BracketMatch).Where(m => m.BracketMatch != null).ToListAsync();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.Errors, Is.Empty);
            Assert.That(slots, Has.Count.EqualTo(1), "The scrim's series is gone; the one it fed is drawn again, a first round");
            Assert.That(slots[0].BracketMatch!.HomeTeamPreviousMatchBracketInfoID, Is.Null);
        }
    }
}
