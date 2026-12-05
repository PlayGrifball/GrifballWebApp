using GrifballWebApp.Application.HaloInfinite;
using GrifballWebApp.Application.Historical;
using GrifballWebApp.Application.Profile;
using GrifballWebApp.Application.Queries;
using GrifballWebApp.Application.Test.TestDoubles;
using GrifballWebApp.Domain.Archive;
using GrifballWebApp.Domain.Halo;
using GrifballWebApp.Domain.LateLeague;
using GrifballWebApp.Domain.League;
using GrifballWebApp.Domain.Players;
using GrifballWebApp.Domain.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using NSubstitute;
using static GrifballWebApp.Historical.Test.HistoricalImportUnitTestData;
using GrifballWebApp.Historical.Import;

namespace GrifballWebApp.Historical.Test;

/// <summary>
/// HistoricalImportService.Run/Import end to end, against a fake SQLite context seeded only with the model's own reference
/// data (Leagues and GameVersions, HasData, so AGLA and halo3 resolve as they do against the real database). Each test
/// exercises a slice of the pipeline (GroupEntries/KeySeasons, UpsertSeason/UpsertTeams, the guardrail, matchmaking
/// seasons, recorded games, players lists) through its two public methods, same as GrifballWebApp.Integration.Test's
/// HistoricalImportServiceTests - whose Waypoint-match and most-nested-collection scenarios need either a real IHaloInfiniteClient
/// behind the Halo client's own Polly policy, or an Infrastructure-only SQLite provider feature, and stay there.
/// </summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
internal sealed class HistoricalImportServiceUnitTests : ApplicationDbContextTests
{
    private IDataPullService _dataPull = null!;
    private HistoricalImportService _service = null!;

    [SetUp]
    public void SetUp()
    {
        _dataPull = Substitute.For<IDataPullService>();
        // A real merge service, not a mock: several tests here check an actual merge's effect (a placeholder gone,
        // its history moved), the same as the removed optional-merges fallback used to give them for free.
        _service = new HistoricalImportService(Context, _dataPull, Options.Create(new HistoricalImportOptions { MatchPullBackoff = TimeSpan.Zero }),
            NullLogger<HistoricalImportService>.Instance, new GamertagMatching(Context), TimeProvider.System, new UserMergeService(Context, Substitute.For<ICurrentUserService>()));
    }

    // HistoricalSourceID is "{workbook}/{sheet}" verbatim (HistoricalKeys.SeasonSourceId): the workbook is slugged
    // (Entry's SourceWorkbook), but the sheet is Entry's literal "Stats"/"Playoff Stats". A season's regular and playoff
    // entries make one season, keyed by its regular season's sheet (HistoricalImportService.KeySeasons).
    private static readonly string[] WinterRegularSourceId = ["winter-league-2019/Stats"];
    private static readonly string[] LateLeagueSeason8SourceId = ["late-league-season-8-halo-3/Stats"];
    private static readonly string[] HensThenRooster = ["Hens", "Rooster"];
    private static readonly (int?, int?)[] HensThenRoosterRecords = [(2, 8), (9, 1)];
    private static readonly string[] RoosterTitleRoster = ["Silva", "Pie", "Ringer"];
    private static readonly string[] RealTeamOnly = ["RealTeam"];
    private static readonly string[] WinterLeague2019Only = ["Winter League 2019"];

    [Test]
    public async Task Constructed_WithAnExplicitStatFlagService_UsesItRatherThanMakingItsOwn()
    {
        // #548: CustomScoreLayouts/MatchVariantBackfillJob pass their own StatFlagService through; the default here
        // is only production's convenience (InfrastructureServiceCollectionExtensions)
        var statFlags = new GrifballWebApp.Application.StatFlags.StatFlagService(Context);
        var service = new HistoricalImportService(Context, _dataPull, Options.Create(new HistoricalImportOptions { MatchPullBackoff = TimeSpan.Zero }),
            NullLogger<HistoricalImportService>.Instance, new GamertagMatching(Context), TimeProvider.System, Substitute.For<IUserMergeService>(), statFlags: statFlags);

        var report = await service.Import(Input(
            Entry("Winter League 2019", "halo3", "AGLA", false, Player("Shadow S16", kills: 10))));

        Assert.That(report.Errors, Is.Empty);
    }

    /// <summary>A stat-flag check that always throws, bypassing StatFlagService's own SafelyAsync entirely - for
    /// proving a check's failure can never cost the import its data (#548, third review).</summary>
    private sealed class ThrowingStatFlagService(GrifballWebApp.Application.Database.IApplicationDbContext context) : GrifballWebApp.Application.StatFlags.StatFlagService(context)
    {
        public override Task CheckRecordedGamesAsync(IReadOnlyCollection<RecordedGame> games, CancellationToken ct = default) =>
            throw new InvalidOperationException("Stat flag check boom");

        public override Task CheckSeriesGamesAsync(IReadOnlyCollection<int> seasonMatchIDs, CancellationToken ct = default) =>
            throw new InvalidOperationException("Stat flag check boom");
    }

    [Test]
    public async Task Import_WhenItsStatFlagChecksThrowAfterwards_StillCommitsTheSeason()
    {
        // #548, third review: on Postgres, a check running INSIDE the season's transaction would abort it outright
        // (25P02) on any failure - not only the statement that failed - taking the whole season down with it. Proven
        // here without a real Postgres failure: the checks run after the commit, so even a check that throws
        // (bypassing StatFlagService's own catch-and-log entirely) never touches the season's already-committed data,
        // nor fails the import call itself (caught and logged, the same way StatFlagService's own checks would be).
        var logger = new FakeLogger<HistoricalImportService>();
        var service = new HistoricalImportService(Context, _dataPull, Options.Create(new HistoricalImportOptions { MatchPullBackoff = TimeSpan.Zero }),
            logger, new GamertagMatching(Context), TimeProvider.System, Substitute.For<IUserMergeService>(), statFlags: new ThrowingStatFlagService(Context));

        var report = await service.Import(Input(
            Entry("Winter League 2019", "halo3", "AGLA", false, Player("Shadow S16", kills: 10))));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.Errors, Is.Empty, "The check's failure never surfaces as an import error");
            Assert.That(await Context.Seasons.AnyAsync(s => s.HistoricalSourceID == "winter-league-2019/Stats"), Is.True,
                "The season committed regardless of the check's failure");
            Assert.That(logger.Collector.GetSnapshot().Select(r => r.Level), Has.Member(LogLevel.Error));
        }
    }

    [Test]
    public async Task Import_MakesOneSeasonPerLeagueAndName_AndOnePlaceholderPerPlayer()
    {
        var report = await _service.Import(Input(
            Entry("Winter League 2019", "halo3", "AGLA", false, Player("Shadow S16", kills: 10), Player("x0 pie x0", kills: 3)),
            Entry("Winter League 2019", "halo3", "AGLA", true, Player("shadow  s16 ", kills: 2)),
            Entry("Late League Season 8 (Halo 3)", "halo3", "Late League", false, Player("SHADOW S16", kills: 4))));

        var seasons = await Context.Seasons.AsNoTracking().OrderBy(s => s.HistoricalSourceID).ToListAsync();
        var users = await Context.Users.AsNoTracking().ToListAsync();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.Errors, Is.Empty);
            Assert.That(seasons.Select(s => s.HistoricalSourceID), Is.EqualTo(WinterRegularSourceId));
            Assert.That(await Context.MatchmakingSeasons.Select(s => s.HistoricalSourceID).ToListAsync(), Is.EqualTo(LateLeagueSeason8SourceId));
            Assert.That(users, Has.Count.EqualTo(2), "One per player, whatever the case and spacing of their gamertag");
            Assert.That(users.Select(u => u.IsDummyUser), Is.All.True);
            Assert.That(await Context.PlayerSeasonStats.CountAsync(), Is.EqualTo(3));
            Assert.That(await Context.MatchmakingPlayerStats.CountAsync(), Is.EqualTo(1));
            Assert.That((report.SeasonsCreated, report.MatchmakingSeasonsCreated), Is.EqualTo((1, 1)));
            Assert.That(report.StatsInserted, Is.EqualTo(4));
            Assert.That(report.DummyUsersCreated, Is.EqualTo(2));
        }
    }

    [Test]
    public async Task Import_AgainWithTheSameArchive_ChangesNothing()
    {
        var input = Input(
            Entry("Winter League 2019", "halo3", "AGLA", false, Player("Shadow S16", kills: 10)),
            Entry("Winter League 2019", "halo3", "AGLA", true, Player("Shadow S16", kills: 2)));
        await _service.Import(input);
        var before = (await Context.Seasons.CountAsync(), await Context.PlayerSeasonStats.CountAsync(), await Context.Users.CountAsync());
        Context.ChangeTracker.Clear();

        var again = await _service.Import(input);

        using (Assert.EnterMultipleScope())
        {
            Assert.That((await Context.Seasons.CountAsync(), await Context.PlayerSeasonStats.CountAsync(), await Context.Users.CountAsync()), Is.EqualTo(before));
            Assert.That((again.SeasonsCreated, again.StatsInserted, again.DummyUsersCreated, again.StatsUpdated), Is.EqualTo((0, 0, 0, 2)));
        }
    }

    [Test]
    public async Task Import_FindsAccountsByTheirCurrentGamertag_AndRenamedOnesByTheirGamertagHistory()
    {
        var byXbox = User.Seed(userName: "noah", xboxUser: XboxUser.FromXbox(1, "Shadow S16"));
        var byAlias = User.Seed(userName: "pie", xboxUser: XboxUser.FromXbox(2, "Pie Now"));
        Context.AddRange(byXbox, byAlias);
        Context.Set<XboxGamertagHistory>().Add(new XboxGamertagHistory(2, "x0 pie x0", lastSeen: new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc), source: GamertagHistorySource.RenameDetected));
        await Context.SaveChangesAsync();

        // The current-gamertag match (PlayerResolver.Find) compares x.Gamertag.Replace(" ", "") against the sheet's
        // cleaned gamertag: on SQLite, a column wrapped in REPLACE() loses the column's collation (BINARY, not the
        // NOCASE this layer's string columns otherwise get), so only an exact-case gamertag matches here; a spelling
        // only differing by case needs Infrastructure's real SQLite setup, covered there. The alias below is matched
        // by its gamertag history instead (a stored, unwrapped column, unaffected), case and all.
        var report = await _service.Import(Input(Entry("Winter League 2019", "halo3", "AGLA", false, Player("Shadow S16"), Player("X0 Pie X0"))));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.DummyUsersCreated, Is.Zero);
            Assert.That(await Context.PlayerSeasonStats.Select(s => s.UserID).ToListAsync(), Is.EquivalentTo(new[] { byXbox.Id, byAlias.Id }));
        }
    }

    [Test]
    public async Task Import_MakesTheSeasonsTeams_WithTheirRostersRecordsAndTitles()
    {
        var input = new HistoricalArchiveInput
        {
            Seasons = new UnifiedArchive
            {
                Seasons =
                [
                    Entry("Winter League 2019", "halo3", "AGLA", false,
                        Player("Silva", team: "Rooster", wins: 9, losses: 1), Player("Pie", team: "rooster ", wins: 8, losses: 2),
                        Player("Benchy", team: "Hens", wins: 2, losses: 8)),
                    Entry("Winter League 2019", "halo3", "AGLA", true, Player("Silva", team: "Rooster", wins: 3, losses: 0)),
                ],
            },
            Championships = new ChampionsArchive
            {
                Champions = [new ArchiveChampionship { Season = "Winter League 2019", Game = "Halo 3", Tier = "Open", Team = "Rooster", Captain = "Silva", Roster = ["Silva", "Pie", "Ringer"] }],
            },
        };

        var report = await _service.Import(input);

        Context.ChangeTracker.Clear();
        var teams = await Context.Teams.AsNoTracking().Include(t => t.TeamPlayers).ThenInclude(tp => tp.User).Include(t => t.Captain).ThenInclude(c => c!.User)
            .OrderBy(t => t.TeamName).ToListAsync();
        var titles = await Context.Set<PlayerChampionship>().AsNoTracking().Include(c => c.Team).ToListAsync();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.Errors, Is.Empty);
            Assert.That(report.TeamsCreated, Is.EqualTo(2));
            Assert.That(teams.Select(t => t.TeamName), Is.EqualTo(HensThenRooster), "One team whatever the case and spacing of its name");
            Assert.That(teams.Select(t => (t.RecordedWins, t.RecordedLosses)), Is.EqualTo(HensThenRoosterRecords), "The regular season's, from the sheet");
            Assert.That(teams[1].TeamPlayers.Select(tp => tp.User.DisplayName), Is.EquivalentTo(RoosterTitleRoster), "Its title's roster too");
            Assert.That(teams[1].Captain!.User.DisplayName, Is.EqualTo("Silva"), "The title's captain");
            Assert.That(titles.Select(t => t.Team.TeamName), Is.All.EqualTo("Rooster"));
        }
    }

    [Test]
    public async Task Import_RecordsTheSeasonsAwards_ToTheirPlayersAndTeams_AndReconcilesThemOnARerun()
    {
        static ArchiveSeason Season(string benchysTeam, params ArchiveAward[] awards)
        {
            var entry = Entry("Winter League 2019", "halo3", "AGLA", false, Player("Silva", team: "Rooster"), Player("Benchy", team: benchysTeam));
            entry.Awards.AddRange(awards);
            return entry;
        }

        var first = await _service.Import(Input(Season("Hens",
            new ArchiveAward { Name = "MVP", Winner = "Silva" },
            new ArchiveAward { Name = "Most Kills (one game)", Winner = "Benchy", Team = "Hens", Value = "50" },
            new ArchiveAward { Name = "Team Most Goals", Winner = "rooster", IsTeam = true, Value = "9" },
            new ArchiveAward { Name = "Team Most Kills", Winner = "Ghosts", IsTeam = true },
            new ArchiveAward { Name = "Rookie of the Year", Winner = "Newcomer" })));
        Context.ChangeTracker.Clear();
        var given = await Context.Seasons.Awards().OrderBy(a => a.Position)
            .Select(a => new { a.Name, a.WinnerName, a.UserID, Team = a.Team != null ? a.Team.TeamName : null, a.Value })
            .ToListAsync();

        // Benchy has moved to Chicks (Hens are gone), and the MVP and rookie are no longer listed
        var rerun = await _service.Import(Input(Season("Chicks",
            new ArchiveAward { Name = "Most Kills (one game)", Winner = "Benchy", Team = "Chicks", Value = "50" },
            new ArchiveAward { Name = "Team Most Goals", Winner = "Rooster", IsTeam = true, Value = "9" })));
        Context.ChangeTracker.Clear();
        var kept = await Context.Seasons.Awards().OrderBy(a => a.Position).Select(a => new { a.Name, Team = a.Team!.TeamName }).ToListAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(given.Select(a => (a.Name, a.WinnerName, a.Team, a.Value)), Is.EqualTo(new (string, string, string?, string?)[]
            {
                ("MVP", "Silva", null, null), ("Most Kills (one game)", "Benchy", "Hens", "50"), ("Team Most Goals", "Rooster", "Rooster", "9"),
                ("Rookie of the Year", "Newcomer", null, null),
            }), "A team's award goes to the season's team by its name; a player's to the player, a placeholder if the season has none");
            Assert.That(given.Select(a => a.UserID is not null), Is.EqualTo(PlayersButTheTeamsAward));
            Assert.That((first.AwardsInserted, first.AwardsUpdated, first.AwardsRemoved), Is.EqualTo((4, 0, 0)));
            Assert.That(first.Skipped, Has.Some.Contains("award Team Most Kills: no team Ghosts in the season"));
            Assert.That(kept.Select(a => (a.Name, a.Team)), Is.EqualTo(new[] { ("Most Kills (one game)", "Chicks"), ("Team Most Goals", "Rooster") }));
            Assert.That((rerun.AwardsInserted, rerun.AwardsUpdated, rerun.AwardsRemoved), Is.EqualTo((0, 2, 2)),
                "Benchy's award lost Hens with the team and is on Chicks now; the team's moved up the list; the MVP and rookie went");
        }
    }

    private static readonly bool[] PlayersButTheTeamsAward = [true, true, false, true];

    private static ArchiveSeason AwardsSeason(params ArchiveAward[] awards)
    {
        var entry = Entry("Winter League 2019", "halo3", "AGLA", false, Player("Silva", team: "Rooster"));
        entry.Awards.AddRange(awards);
        return entry;
    }

    [Test]
    public async Task Import_AnAwardOfAPlayerOnlyItNames_StaysWithWhomTheirPlaceholderWasMergedInto()
    {
        // The rookie is in no stats or titles: a placeholder, which a merge then gives to a real account
        await _service.Import(Input(AwardsSeason(new ArchiveAward { Name = "Rookie of the Year", Winner = "Newcomer" })));
        Context.ChangeTracker.Clear();
        var real = User.Seed(userName: "newcomer-real");
        Context.Users.Add(real);
        await Context.SaveChangesAsync();
        var season = await Context.Seasons.WithAwards().SingleAsync();
        var placeholder = season.Awards.Single().UserID!.Value;
        season.MergeAwards(placeholder, real.Id);
        await Context.SaveChangesAsync();
        Context.ChangeTracker.Clear();

        var rerun = await _service.Import(Input(AwardsSeason(new ArchiveAward { Name = "Rookie of the Year", Winner = "Newcomer" })));

        Context.ChangeTracker.Clear();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(await Context.Seasons.Awards().Select(a => a.UserID).SingleAsync(), Is.EqualTo(real.Id), "Found again by the name it was listed under");
            Assert.That((rerun.AwardsUpdated, rerun.DummyUsersCreated), Is.EqualTo((0, 0)));
        }
    }

    [Test]
    public async Task Run_Guardrail_StopsASeasonThatWouldLoseItsAwards()
    {
        // Its awards tab no longer read (renamed, say): every award would go
        await _service.Import(Input(AwardsSeason(new ArchiveAward { Name = "MVP", Winner = "Silva" }, new ArchiveAward { Name = "Finals MVP", Winner = "Silva" })));
        Context.ChangeTracker.Clear();

        var report = await _service.Run(Input(AwardsSeason()), new HistoricalImportRunOptions { Guardrail = new HistoricalGuardrailOptions() });

        Context.ChangeTracker.Clear();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(await Context.Seasons.Awards().CountAsync(), Is.EqualTo(2), "Stopped: the awards are still there");
            Assert.That(report.SeasonRemovals.Single().Stopped, Is.True);
            Assert.That(report.SeasonRemovals.Single().Summary, Does.EndWith("2 of 2 awards"));
        }
    }

    [Test]
    public async Task Import_AGamertagOfAnAccountSomeoneSignsInWith_KeepsItsPlaceholderUntied_AndMakesNoSecond()
    {
        var account = XboxUser.FromXbox(500, "Now");
        account.RecordPastGamertag("Benchy", null, null, GamertagHistorySource.Manual);
        var person = User.Seed(userName: "person");
        var placeholder = User.ImportPlaceholder("historical:Benchy", "Benchy", null);
        Context.XboxUsers.Add(account);
        Context.Users.AddRange(person, placeholder);
        await Context.SaveChangesAsync();
        Context.UserLogins.Add(new UserLogin { UserId = person.Id, LoginProvider = "Xbox", ProviderKey = "500" });
        await Context.SaveChangesAsync();

        await _service.Import(Input(Entry("Winter League 2019", "halo3", "AGLA", false, Player("Benchy", team: "Hens", wins: 1, losses: 1))));

        Context.ChangeTracker.Clear();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(await Context.Users.CountAsync(u => u.IsDummyUser), Is.EqualTo(1));
            Assert.That((await Context.PlayerSeasonStats.AsNoTracking().SingleAsync()).UserID, Is.EqualTo(placeholder.Id));
        }
    }

    [Test]
    public async Task Import_AStandingsRowOfLossesOnly_IsARecordOfNoWins()
    {
        // A sheet that leaves the Wins cell blank for a team that won nothing
        var entry = Entry("Winter League 2019", "halo3", "AGLA", false, Player("Benchy", team: "Hens", wins: 1, losses: 1));
        entry.Teams.Add(new ArchiveTeam { TeamName = "Hens", Losses = 10 });

        await _service.Import(Input(entry));

        Context.ChangeTracker.Clear();
        var team = await Context.Teams.AsNoTracking().SingleAsync();
        Assert.That((team.RecordedWins, team.RecordedLosses), Is.EqualTo(((int?)0, (int?)10)), "The standings', not the player's line");
    }

    [Test]
    public async Task Import_ASeasonOfOneCombinedStatsTab_TakesItsStandingsRecords()
    {
        // SL24 DA: one tab of the regular season and the playoffs together, its standings on that entry. A player's line
        // there is no regular-season record; the standings' are.
        var combined = Entry("Spring League 2024", "halo3", "AGLA", false, Player("Silva", team: "Rooster", wins: 20, losses: 2));
        var season = new ArchiveSeason
        {
            SeasonName = combined.SeasonName, GameVersion = combined.GameVersion, League = combined.League, Division = combined.Division,
            SourceWorkbook = combined.SourceWorkbook, SourceSheet = combined.SourceSheet, IsCombined = true, Players = combined.Players,
            Teams = [new ArchiveTeam { TeamName = "Rooster", Rank = 1, Wins = 17, Losses = 5 }],
        };

        await _service.Import(Input(season));

        Context.ChangeTracker.Clear();
        var team = await Context.Teams.AsNoTracking().SingleAsync();
        Assert.That((team.RecordedWins, team.RecordedLosses, team.ArchivedRank), Is.EqualTo(((int?)17, (int?)5, (int?)1)));
    }

    [Test]
    public async Task Import_KeepsTheStandingsRankAndFinish_OnTheirTeams_AndClearsThemWhenTheSheetDropsThem()
    {
        static ArchiveSeason Season(params ArchiveTeam[] teams)
        {
            var entry = Entry("Winter League 2019", "halo3", "AGLA", false, Player("Silva", team: "Rooster"), Player("Benchy", team: "Hens"), Player("Lone", team: "Unplaced"), Player("Late", team: "Finished"));
            entry.Teams.AddRange(teams);
            return entry;
        }

        await _service.Import(Input(Season(
            new ArchiveTeam { TeamName = "Rooster", Rank = 1, Finish = 1, Wins = 9, Losses = 1 },
            new ArchiveTeam { TeamName = "hens ", Rank = 2, Finish = 3, Wins = 2, Losses = 8 },
            new ArchiveTeam { TeamName = "Finished", Finish = 5 })));
        Context.ChangeTracker.Clear();
        var placed = await Context.Teams.AsNoTracking().OrderBy(t => t.TeamName).Select(t => new { t.TeamName, t.ArchivedRank, t.ArchivedFinish }).ToListAsync();

        await _service.Import(Input(Season(new ArchiveTeam { TeamName = "Rooster", Wins = 9, Losses = 1 })));
        Context.ChangeTracker.Clear();
        var dropped = await Context.Teams.AsNoTracking().SingleAsync(t => t.TeamName == "Rooster");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(placed.Select(t => (t.TeamName, t.ArchivedRank, t.ArchivedFinish)), Is.EqualTo(new[]
            {
                ("Finished", (int?)null, (int?)5), ("Hens", 2, 3), ("Rooster", 1, 1), ("Unplaced", null, null),
            }), "The standings' placing (either half), by the team's name whatever its case and spacing; none for a team they don't name");
            Assert.That((dropped.ArchivedRank, dropped.ArchivedFinish), Is.EqualTo(((int?)null, (int?)null)), "The sheet gives it none now");
        }
    }

    /// <summary>Each roster row of the season: its team, player, whether it is the captain's, and its draft numbers.</summary>
    private async Task<List<(string Team, string Player, bool Captain, int? Order, int? Round, int? Pick)>> Drafts()
    {
        Context.ChangeTracker.Clear();
        var rows = await Context.Set<TeamPlayer>().AsNoTracking()
            .Select(tp => new { tp.Team.TeamName, tp.User.DisplayName, Captain = tp.Team.CaptainID == tp.TeamPlayerID, tp.DraftCaptainOrder, tp.DraftRound, tp.DraftPick })
            .ToListAsync();
        return [.. rows.OrderBy(r => r.TeamName).ThenBy(r => r.DisplayName).Select(r => (r.TeamName, r.DisplayName!, r.Captain, r.DraftCaptainOrder, r.DraftRound, r.DraftPick))];
    }

    [Test]
    public async Task Import_KeepsTheDraftBoardsCaptainOrderAndPicks_TheFirstBoardsOfATeam()
    {
        var entry = Entry("Winter League 2019", "halo3", "AGLA", false, Player("Silva", team: "Rooster"), Player("Pie", team: "Rooster"), Player("Benchy", team: "Hens"),
            Player("Sub", team: "Hens"), Player("Traded", team: "Hens"));
        entry.Teams.Add(new ArchiveTeam { TeamName = "Rooster", Rank = 1 });
        entry.Teams.Add(new ArchiveTeam { TeamName = "Rooster", Captain = "Silva", DraftOrder = 2, Picks = [new("Pie", 1, 4), new("Traded", 2, 0)] });
        entry.Teams.Add(new ArchiveTeam { TeamName = "Hens", Captain = "Benchy", DraftOrder = 1, Picks = [new("Benchy", 1), new("", 1), new("Sub", 0)] });
        entry.Teams.Add(new ArchiveTeam { TeamName = "Rooster", DraftOrder = 5, Picks = [new("Benchy", 3)] });

        var report = await _service.Import(Input(entry));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.Errors, Is.Empty);
            Assert.That(await Drafts(), Is.EqualTo(new (string, string, bool, int?, int?, int?)[]
            {
                ("Hens", "Benchy", true, 1, null, null), ("Hens", "Sub", false, null, null, null), ("Hens", "Traded", false, null, null, null),
                ("Rooster", "Pie", false, null, 1, 4), ("Rooster", "Silva", true, 2, null, null), ("Rooster", "Traded", false, null, 2, null),
            }), "The board's captain, order and rounds (a pick numbered 0 has no number; a round below 1, a blank pick and the captain are no pick); " +
                "a pick traded away is on both teams; the second board of a team adds nothing");
        }
    }

    [Test]
    public async Task Import_ATitlesCaptain_TakesTheBoardsOrder_AndAnImportWithoutTheBoard_ClearsTheDraft()
    {
        static HistoricalArchiveInput Season(bool board)
        {
            var entry = Entry("Winter League 2019", "halo3", "AGLA", false, Player("Silva", team: "Rooster"), Player("Pie", team: "Rooster"));
            if (board)
                entry.Teams.Add(new ArchiveTeam { TeamName = "Rooster", Captain = "Silva", DraftOrder = 3, Picks = [new("Pie", 1)] });
            return new HistoricalArchiveInput
            {
                Seasons = new UnifiedArchive { Seasons = [entry] },
                Championships = new ChampionsArchive
                {
                    Champions = [new ArchiveChampionship { Season = "Winter League 2019", Game = "Halo 3", Tier = "Open", Team = "Rooster", Captain = "Pie", Roster = ["Silva", "Pie"] }],
                },
            };
        }

        await _service.Import(Season(board: true));
        var drafted = await Drafts();
        await _service.Import(Season(board: false));
        var cleared = await Drafts();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(drafted, Is.EqualTo(new (string, string, bool, int?, int?, int?)[] { ("Rooster", "Pie", true, 3, null, null), ("Rooster", "Silva", false, null, null, null) }),
                "The title names the captain: the board's order is theirs, and a captain is no pick");
            Assert.That(cleared.Select(r => (r.Order, r.Round, r.Pick)), Is.All.EqualTo(((int?)null, (int?)null, (int?)null)));
        }
    }

    [Test]
    public async Task Import_ExcludesHeaderAndSubstituteLabels_FromCreatingTeams()
    {
        var input = Input(Entry("Fall League 2020 (PC)", "reach", "AGLA", false,
            Player("Player1", team: "RealTeam"),
            Player("Player2", team: "Subs"),
            Player("Player3", team: "Sub"),
            Player("Player4", team: "Team"),
            Player("Player5", team: "Teams"),
            Player("Player6", team: "Team Name"),
            Player("Player7", team: "Substitute"),
            Player("Player8", team: "Sub Pool")));

        await _service.Import(input);

        var teams = await Context.Teams.AsNoTracking().ToListAsync();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(teams.Select(t => t.TeamName), Is.EqualTo(RealTeamOnly));
            var stats = await Context.PlayerSeasonStats.AsNoTracking().ToListAsync();
            Assert.That(stats.Single(s => s.Gamertag == "Player1").TeamID, Is.Not.Null);
            Assert.That(stats.Where(s => s.Gamertag != "Player1").Select(s => s.TeamID), Is.All.Null);
        }
    }

    [Test]
    public async Task Import_Championships_GoToTheirSeasons_ByTierOrName_OrGetASeasonOfTheirOwn()
    {
        var champions = new ChampionsArchive
        {
            Champions =
            [
                new ArchiveChampionship { Season = "Summer League 2021", Game = "MCC Split", Tier = "Pro", Team = "Yeji", Captain = "xStarBlade", Roster = ["xStarBlade", "oDhmon"] },
                new ArchiveChampionship { Season = "Winter League 2019", Game = "MCC Halo 3", Tier = "Open", Team = "Rooster", Captain = "Silva", Roster = ["Silva", "silva ", "oDhmon"] },
                new ArchiveChampionship { Season = "Winter League 2011", Game = "Halo Reach", Tier = "Pro", Team = "Cabs", Captain = "halfbreed105", Roster = ["halfbreed105"] },
                new ArchiveChampionship { Season = "Winter league 2011", Game = "Halo Reach", Tier = "Amateur", Team = "Downstait", Captain = "Hoya16", Roster = ["Hoya16"] },
            ],
        };
        var input = new HistoricalArchiveInput
        {
            Seasons = new UnifiedArchive
            {
                Seasons =
                [
                    Entry("Summer League 2021 (Pro)", "halo3", "AGLA", false, Player("oDhmon")),
                    Entry("Winter League 2019", "halo3", "AGLA", false, Player("Silva")),
                ],
            },
            Championships = champions,
        };

        var report = await _service.Import(input);
        Context.ChangeTracker.Clear();
        var again = await _service.Import(input);

        var titles = await Context.Set<PlayerChampionship>().AsNoTracking().Include(c => c.Season).ToListAsync();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.Errors, Is.Empty);
            Assert.That(report.ChampionshipsInserted, Is.EqualTo(6));
            Assert.That((again.ChampionshipsInserted, again.ChampionshipsUpdated, again.SeasonsCreated), Is.EqualTo((0, 6, 0)));
            Assert.That(titles, Has.Count.EqualTo(6));
            Assert.That(titles.Single(t => t.GamertagUsed == "xStarBlade").Season.SeasonName, Is.EqualTo("Summer League 2021 (Pro)"));
            Assert.That(titles.Single(t => t.GamertagUsed == "xStarBlade").IsCaptain, Is.True);
            Assert.That(titles.Single(t => t.GamertagUsed == "Silva").Season.SeasonName, Is.EqualTo("Winter League 2019"));
            var created = titles.Where(t => t.Tier is "Pro" or "Amateur" && t.Season.SeasonName.StartsWith("Winter")).Select(t => t.Season).ToList();
            Assert.That(created.Select(s => s.SeasonID).Distinct().Count(), Is.EqualTo(1), "Both tiers' titles in one titles-only season, whatever its name's case");
            Assert.That(await Context.Seasons.CountAsync(), Is.EqualTo(3));
        }
    }

    [Test]
    public async Task Import_SkipsUnknownLeaguesAndGameVersions()
    {
        var report = await _service.Import(Input(
            Entry("Bad League Season", "halo3", "Nonexistent League", false, Player("P1")),
            Entry("Bad Game Season", "nonexistent-game", "AGLA", false, Player("P2"))));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.Skipped, Has.Count.EqualTo(2));
            Assert.That(await Context.Seasons.CountAsync(), Is.Zero);
        }
    }

    [Test]
    public async Task Import_LogsEachSkipAndWhatItDid()
    {
        var logger = new FakeLogger<HistoricalImportService>();
        var service = new HistoricalImportService(Context, _dataPull, Options.Create(new HistoricalImportOptions { MatchPullBackoff = TimeSpan.Zero }),
            logger, new GamertagMatching(Context), TimeProvider.System, Substitute.For<IUserMergeService>());

        var report = await service.Import(Input(
            Entry("Winter League 2019", "halo3", "AGLA", false, Player("Shadow S16", kills: 10)),
            Entry("Bad League Season", "halo3", "Nonexistent League", false, Player("P1"))));

        var records = logger.Collector.GetSnapshot();
        // One season, its one stat row and one placeholder (Shadow S16 has no account); the unknown league's skipped
        var summary = records.Single(r => r.Message.StartsWith("Historical import: ", StringComparison.Ordinal));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.Skipped, Has.Count.EqualTo(1));
            Assert.That(report.Skipped[0], Does.Contain("Nonexistent League"));
            Assert.That(records.Select(r => r.Message), Has.Member($"Historical import skipped: {report.Skipped[0]}"));
            Assert.That((summary.Level, summary.Message), Is.EqualTo((LogLevel.Information,
                "Historical import: 1 seasons created, 0 updated, 1 stats added, 0 updated, 1 placeholder users, 1 skipped, 0 failed")));
            // The counts are fields of their own, for a log query to read
            Assert.That(summary.GetStructuredStateValue("SeasonsCreated"), Is.EqualTo("1"));
            Assert.That(summary.GetStructuredStateValue("StatsInserted"), Is.EqualTo("1"));
            Assert.That(summary.GetStructuredStateValue("DummyUsersCreated"), Is.EqualTo("1"));
            Assert.That(summary.GetStructuredStateValue("Skipped"), Is.EqualTo("1"));
            Assert.That(summary.GetStructuredStateValue("Errors"), Is.EqualTo("0"));
        }
    }

    [Test]
    public async Task Run_DryRun_RollsBackEverySeason_AndReportsTheRemovals()
    {
        var report = await _service.Run(Input(Entry("Winter League 2019", "halo3", "AGLA", false, Player("Shadow S16", kills: 10))),
            new HistoricalImportRunOptions { DryRun = true });

        using (Assert.EnterMultipleScope())
        {
            Assert.That(await Context.Seasons.CountAsync(), Is.Zero, "Rolled back: nothing was kept");
            Assert.That(report.SeasonsCreated, Is.EqualTo(1), "The report still says what it would do");
            Assert.That(report.SeasonRemovals, Has.Count.EqualTo(1));
        }
    }

    [Test]
    public async Task Run_Guardrail_StopsASeasonThatWouldRemoveTooMuch_ForReview()
    {
        var input = Input(
            Entry("Winter League 2019", "halo3", "AGLA", false, Player("Shadow S16", kills: 10), Player("Pie", kills: 3), Player("Gone Now", kills: 1)),
            Entry("Winter League 2019", "halo3", "AGLA", true, Player("Shadow S16", kills: 2)));
        await _service.Import(input);
        Context.ChangeTracker.Clear();

        var shrunk = Input(Entry("Winter League 2019", "halo3", "AGLA", false, Player("Shadow S16", kills: 10)),
            Entry("Winter League 2019", "halo3", "AGLA", true, Player("Shadow S16", kills: 2)));
        var report = await _service.Run(shrunk, new HistoricalImportRunOptions { Guardrail = new HistoricalGuardrailOptions { MaxRemovedFraction = 0.1m } });

        Context.ChangeTracker.Clear();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(await Context.PlayerSeasonStats.CountAsync(), Is.EqualTo(4), "Stopped: the season is untouched, the rows the shrunk import would have removed are still there");
            Assert.That(report.SeasonRemovals.Single().Stopped, Is.True);
            Assert.That(report.Warnings, Has.Some.Contains("stopped for review"));
        }
    }

    [Test]
    public async Task Run_PartialRun_OnlyImportsTheSeasonsAsked()
    {
        var input = Input(Entry("Winter League 2019", "halo3", "AGLA", false, Player("P1")), Entry("Spring League 2019", "halo3", "AGLA", false, Player("P2")));

        await _service.Run(input, new HistoricalImportRunOptions { Seasons = new HashSet<string> { "winter-league-2019/Stats" } });

        var seasons = await Context.Seasons.Select(s => s.SeasonName).ToListAsync();
        Assert.That(seasons, Is.EqualTo(WinterLeague2019Only));
    }

    [Test]
    public async Task Import_ASeasonWithRecordedGames_LinksThemAsASeriesAndStats()
    {
        var waypoint = new ArchiveSeason
        {
            SeasonName = "MCC Cup 2016",
            GameVersion = "halo3",
            League = "AGLA",
            SourceWorkbook = "mcc-cup-2016",
            SourceSheet = "Stats",
            Players = [Player("Alpha One", team: "Alpha"), Player("Beta One", team: "Beta")],
        };
        var recorded = new RecordedGameInput
        {
            SeasonSourceId = "mcc-cup-2016/Stats",
            SourceKey = "mcc-cup-2016/Stats#1",
            GameVersion = "halo3",
            PlayedAt = new DateTime(2016, 5, 1, 0, 0, 0, DateTimeKind.Utc),
            Teams = [new RecordedTeamInput { Side = 1, Name = "Alpha", Outcome = GrifballWebApp.Domain.Halo.Outcomes.Won, Score = 50 },
                     new RecordedTeamInput { Side = 2, Name = "Beta", Outcome = GrifballWebApp.Domain.Halo.Outcomes.Lost, Score = 30 }],
            Players = [new RecordedPlayerInput { Gamertag = "Alpha One", Side = 1, Kills = 20, Deaths = 5, Assists = 2 },
                       new RecordedPlayerInput { Gamertag = "Beta One", Side = 2, Kills = 10, Deaths = 15, Assists = 1 }],
        };
        var input = new HistoricalArchiveInput { Seasons = new UnifiedArchive { Seasons = [waypoint] }, RecordedGames = [recorded] };

        var report = await _service.Import(input);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.Errors, Is.Empty);
            Assert.That(report.RecordedGamesImported, Is.EqualTo(1));
            Assert.That(await Context.RecordedGames.CountAsync(), Is.EqualTo(1));
            Assert.That(await Context.SeasonMatches.CountAsync(), Is.EqualTo(1), "The game became a season match");
        }
    }

    [Test]
    public async Task Import_ALateLeagueSeasonsRecordedGame_BecomesAFinishedMatchedMatch()
    {
        var season = new ArchiveSeason
        {
            SeasonName = "Late League Season 1 (Halo 3)",
            GameVersion = "halo3",
            League = "Late League",
            SourceWorkbook = "late-league-season-1",
            SourceSheet = "Stats",
            Players = [Player("Alpha One"), Player("Beta One")],
        };
        var recorded = new RecordedGameInput
        {
            SeasonSourceId = "late-league-season-1/Stats",
            SourceKey = "late-league-season-1/Stats#1",
            GameVersion = "halo3",
            PlayedAt = new DateTime(2016, 5, 1, 0, 0, 0, DateTimeKind.Utc),
            Teams = [new RecordedTeamInput { Side = 1, Outcome = GrifballWebApp.Domain.Halo.Outcomes.Won },
                     new RecordedTeamInput { Side = 2, Outcome = GrifballWebApp.Domain.Halo.Outcomes.Lost }],
            Players = [new RecordedPlayerInput { Gamertag = "Alpha One", Side = 1, Kills = 20, Deaths = 5, Assists = 2 },
                       new RecordedPlayerInput { Gamertag = "Beta One", Side = 2, Kills = 10, Deaths = 15, Assists = 1 }],
        };
        var input = new HistoricalArchiveInput { Seasons = new UnifiedArchive { Seasons = [season] }, RecordedGames = [recorded] };

        var report = await _service.Import(input);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.Errors, Is.Empty);
            Assert.That(report.MatchmakingSeasonsCreated, Is.EqualTo(1));
            Assert.That(report.RecordedGamesImported, Is.EqualTo(1));
            Assert.That(await Context.MatchedMatches.CountAsync(), Is.EqualTo(1));
            Assert.That(await Context.Set<Team>().CountAsync(), Is.Zero, "Matchmaking has no teams");
        }
    }

    [Test]
    public async Task Import_SkipsASeasonWhoseNameTheLeagueAlreadyHas()
    {
        Context.Seasons.Add(Season.Seed(seasonName: "Winter League 2019").WithDates(seasonStart: DateTime.UtcNow, seasonEnd: DateTime.UtcNow.AddDays(1)));
        await Context.SaveChangesAsync();

        var report = await _service.Import(Input(Entry("Winter League 2019", "halo3", "AGLA", false, Player("P1"))));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.Skipped, Has.Some.Contains("already has a season"));
            Assert.That(await Context.Seasons.CountAsync(), Is.EqualTo(1));
        }
    }

    // A season whose save fails (e.g. a column too long) is rolled back while the rest of the run still imports
    // (Import_ASeasonThatFails_IsRolledBack_AndTheOthersImport): on SQLite, which never enforces column lengths, that
    // save doesn't actually fail (GrifballWebApp.Integration.Test's own copy of this test Assert.Ignore()s for the same
    // reason), so this file has nothing that reproduces it; GrifballWebApp.Integration.Test covers it against SQL
    // Server and Postgres.

    [Test]
    public async Task Import_PlayersList_LinksAnUnheldDiscordIdToThePlaceholder()
    {
        await _service.Import(Input(Entry("Winter League 2019", "halo3", "AGLA", false, Player("Shadow S16"))));
        Context.ChangeTracker.Clear();

        var withPlayers = new HistoricalArchiveInput
        {
            Seasons = new UnifiedArchive(),
            Players = [new ArchivePlayerInput { Gamertag = "Shadow S16", DiscordId = "123456789012345678", Region = "East" }],
        };
        var report = await _service.Import(withPlayers);

        var placeholder = await Context.Users.AsNoTracking().SingleAsync(u => u.IsDummyUser);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.DiscordLinked, Is.EqualTo(1));
            Assert.That(placeholder.DiscordUserID, Is.EqualTo(123456789012345678));
            Assert.That(await Context.DiscordUsers.AnyAsync(d => d.DiscordUserID == 123456789012345678), Is.True);
        }
    }

    [Test]
    public async Task Import_PlayersList_MergesThePlaceholderIntoTheDiscordLinkedAccount()
    {
        await _service.Import(Input(Entry("Winter League 2019", "halo3", "AGLA", false, Player("Shadow S16"))));
        Context.ChangeTracker.Clear();
        Context.DiscordUsers.Add(DiscordUser.FromDiscord(42, "RealDiscord"));
        var real = User.Seed(userName: "real", discordUserID: 42, xboxUser: XboxUser.FromXbox(5, "Shadow S16"));
        Context.Users.Add(real);
        await Context.SaveChangesAsync();

        var withPlayers = new HistoricalArchiveInput
        {
            Seasons = new UnifiedArchive(),
            Players = [new ArchivePlayerInput { Gamertag = "Shadow S16", DiscordId = "42" }],
        };
        var report = await _service.Import(withPlayers);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.DiscordMerged, Is.EqualTo(1));
            Assert.That(await Context.Users.CountAsync(u => u.IsDummyUser), Is.Zero, "The placeholder merged into the real account");
        }
    }

    [Test]
    public async Task Import_PlayersList_FillsARegion_ButNeverOverwritesOne()
    {
        var real = User.Seed(userName: "real", xboxUser: XboxUser.FromXbox(5, "Shadow S16"), regionID: 2, regionSource: RegionSource.User);
        Context.Users.Add(real);
        await Context.SaveChangesAsync();
        var withPlayers = new HistoricalArchiveInput
        {
            Seasons = new UnifiedArchive(),
            Players = [new ArchivePlayerInput { Gamertag = "Shadow S16", Region = "East" }],
        };

        var report = await _service.Import(withPlayers);

        Context.ChangeTracker.Clear();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.RegionsSet, Is.Zero, "The user already chose a region: the list never overwrites it");
            Assert.That((await Context.Users.SingleAsync()).RegionID, Is.EqualTo(2));
        }
    }

    [Test]
    public async Task Import_WaypointMatches_ArePulled_AndMissingOnesAreReported()
    {
        var matchId = Guid.NewGuid();
        var season = new ArchiveSeason
        {
            SeasonName = "Infinite Cup 2023",
            GameVersion = "infinite",
            League = "AGLA",
            SourceWorkbook = "infinite-cup-2023",
            SourceSheet = "Stats",
            Players = [Player("Alpha One")],
        };
        var input = new HistoricalArchiveInput
        {
            Seasons = new UnifiedArchive { Seasons = [season] },
            WaypointMatches = new() { ["infinite-cup-2023/Stats"] = new WaypointSeasonMatches { Regular = [matchId.ToString()] } },
        };
        _dataPull.GetAndSaveMatch(matchId).Returns(Task.CompletedTask);

        var report = await _service.Import(input);

        using (Assert.EnterMultipleScope())
        {
            await _dataPull.Received(1).GetAndSaveMatch(matchId);
            Assert.That(report.MissingMatches, Has.Count.EqualTo(1), "GetAndSaveMatch didn't actually save a match row: it's reported missing");
        }
    }

    [Test]
    public async Task Import_APulledWaypointMatch_BecomesTheSeasonsMatchAndItsPlayersStats()
    {
        var matchId = Guid.NewGuid();
        await AddMatch(Context, matchId, (1, "Alpha One", Outcomes.Won, 20, 5), (2, "Beta One", Outcomes.Lost, 10, 15));
        var season = new ArchiveSeason
        {
            SeasonName = "Infinite Cup 2024",
            GameVersion = "infinite",
            League = "AGLA",
            SourceWorkbook = "infinite-cup-2024",
            SourceSheet = "Stats",
            Players = [Player("Alpha One", team: "Alpha"), Player("Beta One", team: "Beta")],
        };
        var input = new HistoricalArchiveInput
        {
            Seasons = new UnifiedArchive { Seasons = [season] },
            WaypointMatches = new() { ["infinite-cup-2024/Stats"] = new WaypointSeasonMatches { Regular = [matchId.ToString()] } },
        };

        var report = await _service.Import(input);

        Context.ChangeTracker.Clear();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.Errors, Is.Empty);
            Assert.That(report.MissingMatches, Is.Empty, "The match is in the database: its phase is complete");
            Assert.That(report.WaypointMatchesPulled, Is.Zero, "Already there: nothing new to pull");
            Assert.That(report.ManualReplacedByWaypoint, Is.EqualTo(2), "The sheet's rows for both players are replaced by their game");
            Assert.That(report.GamesLinked, Is.EqualTo(1));
            Assert.That(await Context.SeasonMatches.CountAsync(), Is.EqualTo(1));
            Assert.That(await Context.PlayerSeasonStats.CountAsync(), Is.Zero, "Their stats now come from the game itself, not a stored sheet row");
            var match = await Context.SeasonMatches.SingleAsync();
            Assert.That((match.HomeTeamID, match.AwayTeamID), Is.Not.EqualTo(((int?)null, (int?)null)), "Both sides resolved to a season team");
        }
    }

    [Test]
    public async Task Import_AWaypointMatchNoLongerListed_StopsBeingTheSeasonsMatch()
    {
        var matchId = Guid.NewGuid();
        await AddMatch(Context, matchId, (1, "Alpha One", Outcomes.Won, 20, 5), (2, "Beta One", Outcomes.Lost, 10, 15));
        var season = new ArchiveSeason
        {
            SeasonName = "Infinite Cup 2024",
            GameVersion = "infinite",
            League = "AGLA",
            SourceWorkbook = "infinite-cup-2024",
            SourceSheet = "Stats",
            Players = [Player("Alpha One", team: "Alpha"), Player("Beta One", team: "Beta")],
        };
        var withMatch = new HistoricalArchiveInput
        {
            Seasons = new UnifiedArchive { Seasons = [season] },
            WaypointMatches = new() { ["infinite-cup-2024/Stats"] = new WaypointSeasonMatches { Regular = [matchId.ToString()] } },
        };
        await _service.Import(withMatch);
        Context.ChangeTracker.Clear();

        var withoutMatch = new HistoricalArchiveInput
        {
            Seasons = new UnifiedArchive { Seasons = [season] },
            WaypointMatches = new() { ["infinite-cup-2024/Stats"] = new WaypointSeasonMatches() },
        };
        var report = await _service.Import(withoutMatch);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.SeasonMatchesRemoved, Is.EqualTo(1));
            Assert.That(await Context.SeasonMatches.CountAsync(), Is.Zero);
        }
    }

    // ---------- Re-import reconciliation: a roster changed, a player dropped, a title moved ----------

    private static readonly string[] RoosterRosterAfterTrade = ["Silva", "New"];

    [Test]
    public async Task Import_ARosterChangedInTheArchive_IsChangedOnTheTeam()
    {
        await _service.Import(Input(Entry("Winter League 2019", "halo3", "AGLA", false, Player("Silva", team: "Rooster"), Player("Gone", team: "Rooster"))));

        await _service.Import(Input(Entry("Winter League 2019", "halo3", "AGLA", false, Player("Silva", team: "Rooster"), Player("New", team: "Rooster"))));

        Context.ChangeTracker.Clear();
        var roster = await Context.Set<TeamPlayer>().AsNoTracking().Select(tp => tp.User.DisplayName).ToListAsync();
        Assert.That(roster, Is.EquivalentTo(RoosterRosterAfterTrade));
    }

    [Test]
    public async Task Import_APlayerTakenOffTheSheet_LosesTheRowAndRosterSpot()
    {
        await _service.Import(Input(Entry("Winter League 2019", "halo3", "AGLA", false, Player("Silva", team: "Rooster"), Player("Gone", team: "Rooster"))));

        await _service.Import(Input(Entry("Winter League 2019", "halo3", "AGLA", false, Player("Silva", team: "Rooster"))));

        Context.ChangeTracker.Clear();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(await Context.PlayerSeasonStats.Select(s => s.Gamertag).ToListAsync(), Is.EqualTo(RoosterRosterAfterTradeSingle));
            Assert.That(await Context.Set<TeamPlayer>().Select(tp => tp.User.DisplayName).ToListAsync(), Is.EqualTo(RoosterRosterAfterTradeSingle));
        }
    }

    private static readonly string[] RoosterRosterAfterTradeSingle = ["Silva"];

    [Test]
    public async Task Import_ATierRemovedOrItsTitleMoved_IsReflected()
    {
        HistoricalArchiveInput Input2(params ArchiveChampionship[] titles) => new()
        {
            Seasons = Input(Entry("Winter League 2019", "halo3", "AGLA", false, Player("Silva", team: "Rooster"), Player("Hen", team: "Hens"))).Seasons,
            Championships = new ChampionsArchive { Champions = [.. titles] },
        };
        await _service.Import(Input2(
            new ArchiveChampionship { Season = "Winter League 2019", Game = "Halo 3", Tier = "Pro", Team = "Rooster", Roster = ["Silva"] },
            new ArchiveChampionship { Season = "Winter League 2019", Game = "Halo 3", Tier = "Amateur", Team = "Hens", Roster = ["Hen"] }));

        // The Amateur title is gone from the record; the Pro one went to the Hens
        await _service.Import(Input2(new ArchiveChampionship { Season = "Winter League 2019", Game = "Halo 3", Tier = "Pro", Team = "Hens", Roster = ["Hen"] }));

        Context.ChangeTracker.Clear();
        var titles = await Context.Set<PlayerChampionship>().AsNoTracking().Select(c => new { c.Tier, c.Team.TeamName, c.GamertagUsed }).ToListAsync();
        Assert.That(titles.Select(t => (t.Tier, t.TeamName, t.GamertagUsed)), Is.EqualTo(TierMovedResult));
    }

    private static readonly (string, string, string)[] TierMovedResult = [("Pro", "Hens", "Hen")];

    [Test]
    public async Task Import_MultiLeagueChampionships_GoToTheirOwnLeagues_AndAdoptPlaceholdersWhenStatsArrive()
    {
        await _service.Import(new HistoricalArchiveInput
        {
            Seasons = new UnifiedArchive(),
            Championships = new ChampionsArchive
            {
                SourceId = "history-agla-champions",
                Champions =
                [
                    new ArchiveChampionship { League = "GGL", SourceId = "history-grifballhub-db", Season = "GGL Fall League 2012", Game = "Halo 4", Tier = "Open", Team = "Red", Roster = ["Cap1"] },
                    new ArchiveChampionship { League = "EUGBL", SourceId = "history-grifballhub-db", Season = "EUGBL Season 20", Game = "Halo 4", Tier = "Open", Team = "Blue", Roster = ["Cap2"] },
                ],
            },
        });

        await _service.Import(new HistoricalArchiveInput
        {
            Seasons = Input(new ArchiveSeason
            {
                SeasonName = "GGL Fall League 2012",
                GameVersion = "halo4",
                League = "GGL",
                SourceWorkbook = "later-ggl",
                SourceSheet = "Stats",
                Players = [Player("Cap1", team: "Red")],
            }).Seasons,
            Championships = new ChampionsArchive
            {
                SourceId = "history-agla-champions",
                Champions =
                [
                    new ArchiveChampionship { League = "GGL", SourceId = "history-grifballhub-db", Season = "GGL Fall League 2012", Game = "Halo 4", Tier = "Open", Team = "Red", Roster = ["Cap1"] },
                    new ArchiveChampionship { League = "EUGBL", SourceId = "history-grifballhub-db", Season = "EUGBL Season 20", Game = "Halo 4", Tier = "Open", Team = "Blue", Roster = ["Cap2"] },
                ],
            },
        });

        Context.ChangeTracker.Clear();
        var seasons = await Context.Seasons.AsNoTracking().Include(s => s.League).OrderBy(s => s.LeagueID).ToListAsync();
        var titles = await Context.Set<PlayerChampionship>().AsNoTracking().Include(c => c.Season).ThenInclude(s => s.League).ToListAsync();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(seasons.Select(s => (s.League.Slug, s.SeasonName, s.HistoricalSourceID)), Is.EqualTo(new[]
            {
                ("ggl", "GGL Fall League 2012", "later-ggl/Stats"),
                ("eugbl", "EUGBL Season 20", "history-grifballhub-db/EUGBL Season 20"),
            }));
            Assert.That(titles.Select(t => (t.Season.League.Slug, t.GamertagUsed)).OrderBy(x => x.Slug), Is.EqualTo(new[]
            {
                ("eugbl", "Cap2"),
                ("ggl", "Cap1"),
            }));
        }
    }

    [Test]
    public async Task Import_KeySeasonsPrefersStatsEntry_FallsBackChampionshipsToArchiveTeamCaptain_AndSkipsEmptyOrphans()
    {
        await _service.Import(new HistoricalArchiveInput
        {
            Seasons = Input(
                new ArchiveSeason
                {
                    SeasonName = "Summer League 2015",
                    GameVersion = "halo3",
                    League = "AGLA",
                    SourceWorkbook = "history-grifballhub-db",
                    SourceSheet = "Player_Stats#sagla-sml15",
                    Teams = [new ArchiveTeam { TeamName = "One Hit Wonders", Captain = "Rage More Nerd" }],
                },
                new ArchiveSeason
                {
                    SeasonName = "Summer League 2015",
                    GameVersion = "halo3",
                    League = "AGLA",
                    SourceWorkbook = "2015-sml15-statistics",
                    SourceSheet = "Sheet1",
                    Players = [Player("Rage More Nerd", team: "One Hit Wonders")],
                },
                new ArchiveSeason
                {
                    SeasonName = "GGL Spring League 2014",
                    GameVersion = "halo4",
                    League = "GGL",
                    SourceWorkbook = "history-grifballhub-db",
                    SourceSheet = "Player_Stats#sggl-sl14",
                    Teams = [new ArchiveTeam { TeamName = "Natural Selection", Captain = "ixGingy" }],
                }).Seasons,
            Championships = new ChampionsArchive
            {
                SourceId = "history-grifballhub-db",
                Champions =
                [
                    new ArchiveChampionship { League = "GGL", SourceId = "history-grifballhub-db", Season = "GGL Spring League 2014", Game = "Halo 4", Tier = "Open", Team = "Natural Selection", Roster = [] },
                    new ArchiveChampionship { League = "GGL", SourceId = "history-grifballhub-db", Season = "GGL Fall League 2009", Game = "Halo 3", Tier = "Open", Team = "Woot Woot", Roster = [] },
                ],
            },
        });

        Context.ChangeTracker.Clear();
        var seasons = await Context.Seasons.AsNoTracking().OrderBy(s => s.SeasonName).ToListAsync();
        var titles = await Context.Set<PlayerChampionship>().AsNoTracking().Include(c => c.Season).ToListAsync();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(seasons.Select(s => (s.SeasonName, s.HistoricalSourceID)), Is.EqualTo(new[]
            {
                ("GGL Spring League 2014", "history-grifballhub-db/Player_Stats#sggl-sl14"),
                ("Summer League 2015", "2015-sml15-statistics/Sheet1"),
            }), "0-stat Hub entry does not shadow dedicated stats sheet, and empty-roster orphan title creates no empty season");
            Assert.That(titles.Select(t => (t.Season.SeasonName, t.GamertagUsed, t.IsCaptain)),
                Is.EqualTo(new[] { ("GGL Spring League 2014", "ixGingy", true) }));
        }
    }

    [Test]
    public async Task Import_MultiLeagueChampionshipsSharingSeasonName_DisambiguatesPlaceholderSourceIds()
    {
        await _service.Import(new HistoricalArchiveInput
        {
            Seasons = new UnifiedArchive(),
            Championships = new ChampionsArchive
            {
                SourceId = "history-grifballhub-db",
                Champions =
                [
                    new ArchiveChampionship { League = "GGL", SourceId = "history-grifballhub-db", Season = "Spring League 2015", Game = "Halo 4", Tier = "Open", Team = "Red", Roster = ["Cap1"] },
                    new ArchiveChampionship { League = "EUGBL", SourceId = "history-grifballhub-db", Season = "Spring League 2015", Game = "Halo 4", Tier = "Open", Team = "Blue", Roster = ["Cap2"] },
                ],
            },
        });

        Context.ChangeTracker.Clear();
        var seasons = await Context.Seasons.AsNoTracking().Include(s => s.League).OrderBy(s => s.League.Slug).ToListAsync();
        Assert.That(seasons.Select(s => (s.League.Slug, s.HistoricalSourceID)), Is.EqualTo(new[]
        {
            ("eugbl", "history-grifballhub-db/eugbl/Spring League 2015"),
            ("ggl", "history-grifballhub-db/ggl/Spring League 2015"),
        }));
    }

    [Test]
    public async Task Import_ATitleOfAnUnknownLeagueIsSkipped_AndARosterlessTitleTakesOnlyItsOwnTeamsPlayers()
    {
        var report = await _service.Import(new HistoricalArchiveInput
        {
            Seasons = Input(new ArchiveSeason
            {
                SeasonName = "GGL Spring League 2014",
                GameVersion = "halo4",
                League = "GGL",
                SourceWorkbook = "history-grifballhub-db",
                SourceSheet = "Player_Stats#sggl-sl14",
                Teams =
                [
                    new ArchiveTeam { TeamName = "Natural Selection", Captain = "ixGingy", Roster = ["Darwin"] },
                    new ArchiveTeam { TeamName = "Other Team", Captain = "Someone", Roster = ["Nobody"] },
                    new ArchiveTeam { TeamName = "Third Team", Roster = ["Solo"] },
                ],
            }).Seasons,
            Championships = new ChampionsArchive
            {
                SourceId = "history-grifballhub-db",
                Champions =
                [
                    new ArchiveChampionship { League = "GGL", SourceId = "history-grifballhub-db", Season = "GGL Spring League 2014", Game = "Halo 4", Tier = "Open", Team = "Natural Selection", Roster = [] },
                    new ArchiveChampionship { League = "GGL", SourceId = "history-grifballhub-db", Season = "GGL Spring League 2014", Game = "Halo 4", Tier = "Pro", Team = "Other Team", Captain = "Boss", Roster = [] },
                    new ArchiveChampionship { League = "GGL", SourceId = "history-grifballhub-db", Season = "GGL Spring League 2014", Game = "Halo 4", Tier = "Amateur", Team = "Third Team", Roster = [] },
                    new ArchiveChampionship { League = "Nope", SourceId = "history-grifballhub-db", Season = "Nope Season 1", Game = "Halo 4", Tier = "Open", Team = "Red", Roster = ["Cap1"] },
                ],
            },
        });

        Context.ChangeTracker.Clear();
        var titles = await Context.Set<PlayerChampionship>().AsNoTracking().ToListAsync();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.Skipped, Has.Member("Nope Season 1 Open champions: unknown league 'Nope'"));
            Assert.That(titles.Select(t => (t.GamertagUsed, t.IsCaptain)), Is.EquivalentTo(new[] { ("ixGingy", true), ("Darwin", false), ("Boss", true), ("Nobody", false), ("Solo", false) }),
                "the record's captain over the sheet's; a team with none has none");
        }
    }

    [Test]
    public async Task Import_ASeasonIsKeyedByItsRegularSeasonListedAfterItsPlayoffs_AndAPlayoffsOnlySeasonByItsPlayoffs()
    {
        await _service.Import(Input(
            Entry("Summer League 2016", "halo3", "AGLA", true, Player("Alpha")),
            Entry("Summer League 2016", "halo3", "AGLA", false, Player("Alpha")),
            Entry("Fall League 2016", "halo3", "AGLA", true, Player("Bravo"))));

        Context.ChangeTracker.Clear();
        var seasons = await Context.Seasons.AsNoTracking().OrderBy(s => s.SeasonName).Select(s => s.HistoricalSourceID).ToListAsync();
        Assert.That(seasons, Is.EqualTo(new[]
        {
            $"{HistoricalKeys.Slug("Fall League 2016")}/Playoff Stats",
            $"{HistoricalKeys.Slug("Summer League 2016")}/Stats",
        }));
    }

    [Test]
    public async Task Import_ASeasonKeyedWithoutAWorkbook_AdoptsNoOtherSeasonOfItsName()
    {
        await _service.Import(Input(Entry("Winter League 2019", "halo3", "AGLA", false, Player("Shadow"))));

        var report = await _service.Import(Input(new ArchiveSeason
        {
            SeasonName = "Winter League 2019",
            GameVersion = "halo3",
            League = "AGLA",
            HistoricalSourceId = "wl19",
            Players = [Player("Shadow")],
        }));

        Context.ChangeTracker.Clear();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.Skipped, Has.Some.EndsWith("the league already has a season with that name that is not wl19"));
            Assert.That(await Context.Seasons.Select(s => s.HistoricalSourceID).ToListAsync(), Is.EqualTo(new[] { $"{HistoricalKeys.Slug("Winter League 2019")}/Stats" }));
        }
    }

    private static readonly string[] StatsSeasonThenTitlesUnderItsLeague = ["history-grifballhub-db/Spring League 2015", "history-grifballhub-db/ggl/Spring League 2015"];

    [Test]
    public async Task Import_ATitleOnlySeasonWhoseKeyASeasonHasAlready_IsKeyedUnderItsLeague()
    {
        await _service.Import(new HistoricalArchiveInput
        {
            Seasons = Input(new ArchiveSeason
            {
                SeasonName = "GGL Stats 2015",
                GameVersion = "halo4",
                League = "GGL",
                SourceWorkbook = "history-grifballhub-db",
                SourceSheet = "Spring League 2015",
                Players = [Player("Cap1", team: "Red")],
            }).Seasons,
            Championships = new ChampionsArchive
            {
                SourceId = "history-grifballhub-db",
                Champions =
                [
                    new ArchiveChampionship { League = "GGL", SourceId = "history-grifballhub-db", Season = "Spring League 2015", Game = "Halo 4", Tier = "Open", Team = "Red", Roster = ["Cap1"] },
                ],
            },
        });

        Context.ChangeTracker.Clear();
        var seasons = await Context.Seasons.AsNoTracking().OrderBy(s => s.SeasonName).Select(s => s.HistoricalSourceID).ToListAsync();
        Assert.That(seasons, Is.EqualTo(StatsSeasonThenTitlesUnderItsLeague));
    }

    [Test]
    public async Task Import_ATitleFromAnotherWorkbook_FindsItsImportedSeasonByName_InItsOwnLeague()
    {
        static HistoricalArchiveInput Titles(string workbook) => new()
        {
            Seasons = new UnifiedArchive(),
            Championships = new ChampionsArchive
            {
                SourceId = "history-agla-champions",
                Champions =
                [
                    new ArchiveChampionship { League = "GGL", SourceId = workbook, Season = "Winter League 2010", Game = "Halo 3", Tier = "Open", Team = "Red", Roster = ["Cap1"] },
                    new ArchiveChampionship { League = "EUGBL", SourceId = workbook, Season = "Winter League 2010", Game = "Halo 3", Tier = "Open", Team = "Blue", Roster = ["Cap2"] },
                ],
            },
        };
        await _service.Import(Titles("history-agla-champions"));
        Context.ChangeTracker.Clear();
        var before = await Context.Seasons.AsNoTracking().OrderBy(s => s.SeasonID).Select(s => s.HistoricalSourceID).ToListAsync();

        await _service.Import(Titles("history-grifballhub-db"));

        Context.ChangeTracker.Clear();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(before, Has.Count.EqualTo(2));
            Assert.That(await Context.Seasons.AsNoTracking().OrderBy(s => s.SeasonID).Select(s => s.HistoricalSourceID).ToListAsync(), Is.EqualTo(before));
            Assert.That(await Context.Set<PlayerChampionship>().CountAsync(), Is.EqualTo(2));
        }
    }

    // ---------- A season's dates, from its sheet's timestamps, its name's year or its source's ----------

    [Test]
    public async Task ASeasonsDates_AreWhenItsGamesWerePlayed_FromItsSheetsTimeStamps()
    {
        var entry = new ArchiveSeason
        {
            SeasonName = "GWL Tournament Series #1", GameVersion = "halo4", League = "AGLA", SourceWorkbook = "gwl", SourceSheet = "Stats", SourceYear = 2022,
            FirstPlayedAt = new DateTime(2022, 10, 17, 21, 15, 0, DateTimeKind.Utc), LastPlayedAt = new DateTime(2022, 10, 18, 8, 1, 46, DateTimeKind.Utc),
            Players = [Player("Galvann", team: "Silly Kids")],
        };

        await _service.Import(Input(entry));

        var season = await Context.Seasons.AsNoTracking().SingleAsync();
        Assert.That((season.SeasonStart, season.SeasonEnd), Is.EqualTo((new DateTime(2022, 10, 17, 0, 0, 0, DateTimeKind.Utc), new DateTime(2022, 10, 18, 23, 59, 59, DateTimeKind.Utc))));
    }

    [Test]
    public async Task ASeasonsDates_IgnoreTimeStampsFarFromTheYearItsNameGives_AndFallBackToThatYear()
    {
        var entry = new ArchiveSeason
        {
            SeasonName = "Winter League 2019", GameVersion = "halo3", League = "AGLA", SourceWorkbook = "wl19", SourceSheet = "Stats",
            FirstPlayedAt = new DateTime(2023, 5, 1, 0, 0, 0, DateTimeKind.Utc), LastPlayedAt = new DateTime(2023, 5, 2, 0, 0, 0, DateTimeKind.Utc),
            Players = [Player("Silva")],
        };

        await _service.Import(Input(entry));

        var season = await Context.Seasons.AsNoTracking().SingleAsync();
        Assert.That((season.SeasonStart, season.SeasonEnd), Is.EqualTo((new DateTime(2019, 1, 1, 0, 0, 0, DateTimeKind.Utc), new DateTime(2019, 12, 31, 23, 59, 59, DateTimeKind.Utc))),
            "A sheet rebuilt years later doesn't move the season");
    }

    [Test]
    public async Task AnUndatedSeason_WithoutAYearInItsName_IsItsSourcesYear()
    {
        var entry = new ArchiveSeason { SeasonName = "Respawn Fall Series 1", GameVersion = "halo4", League = "AGLA", SourceWorkbook = "respawn", SourceSheet = "Stats", SourceYear = 2021, Players = [Player("Galvann")] };

        await _service.Import(Input(entry));

        Assert.That((await Context.Seasons.AsNoTracking().SingleAsync()).SeasonStart, Is.EqualTo(new DateTime(2021, 1, 1, 0, 0, 0, DateTimeKind.Utc)), "Not 2008");
    }

    // ---------- The schedule names a team for players the sheet names none for (#216) ----------

    private const string ScheduleSeasonKey = "winter-league-2023-da/Stats";

    /// <summary>Three teams' games: Red (Red One, Red Two, and Red Sub in one game), Blue (Blue One, Blue Two) and Gold
    /// (Gold One, and Gold Two in one game), each pair once, as a schedule names them.</summary>
    private async Task<(Guid[] Ids, List<ScheduledGame> Schedule)> ThreeTeamsGames(string red = "Red")
    {
        var (redBlue, redGold, goldBlue) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        await AddMatch(Context, redBlue, (1, "Red One", Outcomes.Won, 5, 1), (2, "Red Two", Outcomes.Won, 5, 1), (3, "Blue One", Outcomes.Lost, 1, 5), (4, "Blue Two", Outcomes.Lost, 1, 5));
        await AddMatch(Context, redGold, (1, "Red One", Outcomes.Won, 5, 1), (7, "Red Sub", Outcomes.Won, 5, 1), (5, "Gold One", Outcomes.Lost, 1, 5));
        await AddMatch(Context, goldBlue, (5, "Gold One", Outcomes.Won, 5, 1), (6, "Gold Two", Outcomes.Won, 5, 1), (3, "Blue One", Outcomes.Lost, 1, 5), (4, "Blue Two", Outcomes.Lost, 1, 5));
        return ([redBlue, redGold, goldBlue],
        [
            new ScheduledGame { MatchId = redBlue.ToString(), Home = red, Away = "Blue" },
            new ScheduledGame { MatchId = $"https://www.halowaypoint.com/halo-infinite/players/x/matches/{redGold}", Home = red, Away = "Gold" },
            new ScheduledGame { MatchId = goldBlue.ToString(), Home = "Gold", Away = "Blue" },
        ]);
    }

    private async Task<Dictionary<string, string[]>> Rosters() => (await Context.Set<TeamPlayer>().AsNoTracking()
            .Select(tp => new { tp.Team.TeamName, tp.User.DisplayName }).ToListAsync())
        .GroupBy(tp => tp.TeamName).ToDictionary(g => g.Key, g => g.Select(tp => tp.DisplayName!).Order().ToArray());

    [Test]
    public async Task Import_PutsPlayersWithoutASheetTeam_OnTheTeamTheScheduleNamesInTheirGames()
    {
        var (ids, schedule) = await ThreeTeamsGames(red: "Red Captain");
        var input = new HistoricalArchiveInput
        {
            // Red One's sheet names his team (as the schedule names its captain): the rest of the sheet names none
            Seasons = Input(Entry("Winter League 2023 (DA)", "infinite", "AGLA", false, Player("Red One", team: "Red Squad"), Player("Red Two"), Player("Blue One"))).Seasons,
            WaypointMatches = new() { [ScheduleSeasonKey] = new WaypointSeasonMatches { Regular = [.. ids.Select(i => i.ToString())], Schedule = schedule } },
        };

        var report = await _service.Import(input);

        var rosters = await Rosters();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.Errors, Is.Empty);
            Assert.That(rosters.ContainsKey("Red Squad"), Is.True, "'Red Captain' is the team its players' sheet names, not a second one");
            Assert.That(rosters["Red Squad"], Is.EqualTo(RedSquadRoster), "In all their games, or (one game) on the side the rest of their team is on");
            Assert.That(rosters["Blue"], Is.EqualTo(BlueRoster));
            Assert.That(rosters["Gold"], Is.EqualTo(GoldRoster));
            Assert.That(report.Warnings, Has.None.Contains("none of the season's teams"));
        }
    }

    private static readonly string[] RedSquadRoster = ["Red One", "Red Sub", "Red Two"];
    private static readonly string[] BlueRoster = ["Blue One", "Blue Two"];
    private static readonly string[] GoldRoster = ["Gold One", "Gold Two"];

    [Test]
    public async Task Import_PlaceholderNames_OnTheScheduleOrSheet_MakeNoTeam()
    {
        var (ids, schedule) = await ThreeTeamsGames(red: "Subs");
        var report = await _service.Import(new HistoricalArchiveInput
        {
            // Blue One's sheet names only a placeholder: the schedule still puts him on Blue
            Seasons = Input(Entry("Winter League 2023 (DA)", "infinite", "AGLA", false, Player("Blue One", team: "Free Agent"), Player("Red One"))).Seasons,
            WaypointMatches = new() { [ScheduleSeasonKey] = new WaypointSeasonMatches { Regular = [.. ids.Select(i => i.ToString())], Schedule = schedule } },
        });

        var rosters = await Rosters();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.Errors, Is.Empty);
            Assert.That(rosters.ContainsKey("Subs"), Is.False, "No 'Subs' team");
            Assert.That(rosters.ContainsKey("Free Agent"), Is.False, "No 'Free Agent' team");
            Assert.That(rosters["Blue"], Is.EqualTo(BlueRoster));
            Assert.That(rosters["Gold"], Is.EqualTo(GoldRoster));
        }
    }
}
