using GrifballWebApp.Application.LateLeague;
using GrifballWebApp.Application.Leaderboards;
using GrifballWebApp.Application.Search;
using GrifballWebApp.Application.Stats;
using GrifballWebApp.Application.Test.TestDoubles;
using GrifballWebApp.Domain.League;
using GrifballWebApp.Domain.Players;
using GrifballWebApp.Domain.Shared;

namespace GrifballWebApp.Application.Test;

/// <summary>
/// LeaderboardsService against the fake IApplicationDbContext: a player's rank and the search it can be found by.
/// Its HybridCache keeps nothing (a miss every time, as BrowseCommandsHandlerUnitTests.DeepHandler does for the
/// same service in GrifballWebApp.Server.Test).
/// </summary>
[TestFixture]
internal sealed class LeaderboardsServiceUnitTests : ApplicationDbContextTests
{
    // GameVersionConfiguration seeds "Halo Infinite" through HasData (gameVersionID 6); EnsureCreated() applies
    // it, so a test reuses the existing row rather than inserting its own (which would violate its unique key and
    // name/slug indexes), as UserManagementServiceUnitTests' WestNorthAmericaRegionID does for Regions.
    private const int HaloInfiniteGameVersionID = 6;
    private static readonly string[] AliceAndBob = ["Alice", "Bob"];

    private LeaderboardsService _service = null!;

    [SetUp]
    public void SetUp()
    {
        _service = new LeaderboardsService(Context, new SeasonStatsService(Context), new MatchmakingStatsService(Context), TestHybridCache.Uncached(), new GrifballWebApp.Application.Leaderboards.MemoryLeaderboardsGeneration());
    }

    // GetAsync isn't covered here. Its Compute reads a team's titles as a nested collection (Tiers, for the
    // Dynasties board) from a query already filtered by that same collection (t.PlayerChampionships.Any()): on SQL
    // Server and Postgres this is a plain correlated subquery, but SQLite has no APPLY/LATERAL, so EF Core needs a
    // service only Infrastructure's DbContextOptionsBuilder wires up (DatabaseProviderExtensions.UseGrifballDatabase
    // replaces IQueryTranslationPostprocessorFactory with SqliteQueryTranslationPostprocessorFactory for exactly
    // this). FakeApplicationDbContext, built on plain UseSqlite() so this layer's tests stay out of Infrastructure,
    // doesn't have it, so GetAsync throws "Translating this query requires the SQL APPLY operation, which is not
    // supported on SQLite" here, whatever data is seeded (the translation fails before any row is read). See
    // UserManagementServiceUnitTests' GetUsers/GetUser note for the same gap. GrifballWebApp.Integration.Test
    // covers GetAsync (rings, dynasties, the career boards and the cache write) against the real providers.

    private async Task<(User A, User B)> SeedTwoPlayersWithCareerStats()
    {
        var season = Season.Seed(seasonName: "Career");
        Context.Seasons.Add(season);
        await Context.SaveChangesAsync();
        var userA = User.Seed(userName: "alice", id: 1);
        var userB = User.Seed(userName: "bob", id: 2);
        Context.Users.AddRange(userA, userB);
        await Context.SaveChangesAsync();
        Context.Add(PlayerSeasonStat.Seed(new StatSheetTotals { Gamertag = "Alice", GamesPlayed = 10, Wins = 8, Losses = 2, Kills = 100, Deaths = 20, Goals = 15, CarrierKills = 5 },
            seasonID: season.SeasonID, userID: userA.Id, gameVersionID: HaloInfiniteGameVersionID));
        Context.Add(PlayerSeasonStat.Seed(new StatSheetTotals { Gamertag = "Bob", GamesPlayed = 5, Wins = 1, Losses = 4, Kills = 20, Deaths = 30, Goals = 3, CarrierKills = 1 },
            seasonID: season.SeasonID, userID: userB.Id, gameVersionID: HaloInfiniteGameVersionID));
        await Context.SaveChangesAsync();
        return (userA, userB);
    }

    [Test]
    public async Task GetPlayerRankAsync_ByUserID_ReturnsRankDetails()
    {
        var (userA, _) = await SeedTwoPlayersWithCareerStats();

        var rank = await _service.GetPlayerRankAsync(query: null, userId: userA.Id, formats: null);

        Assert.That(rank, Is.Not.Null);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(rank!.UserID, Is.EqualTo(userA.Id));
            Assert.That(rank.Kills.Rank, Is.EqualTo(1));
            Assert.That(rank.Kills.StatValue, Is.EqualTo(100));
            Assert.That(rank.GamesPlayed.Rank, Is.EqualTo(1));
        }
    }

    [Test]
    public async Task GetChartsAsync_GivesTheLeagueAsOneCareer_AndEachTopPlayersCareerByGame()
    {
        var (userA, userB) = await SeedTwoPlayersWithCareerStats();

        var charts = await _service.GetChartsAsync(formats: null);

        Assert.That(charts.League, Is.Not.Null);
        using (Assert.EnterMultipleScope())
        {
            // Both players' lines as one career: 15 games, 120 kills, 18 goals
            Assert.That((charts.League!.GamesPlayed, charts.League.Kills, charts.League.Goals), Is.EqualTo((15, 120, (int?)18)));
            Assert.That(charts.LeagueByGame.Select(g => (g.GameVersionID, g.GamesPlayed)), Is.EqualTo(new[] { ((int?)HaloInfiniteGameVersionID, 15) }));
            Assert.That(charts.Leaders.Select(l => l.UserID), Is.EqualTo(new[] { userA.Id, userB.Id }));
            Assert.That(charts.Leaders[0].ByGame.Single().Kills, Is.EqualTo(100));
            Assert.That(charts.Leaders[1].ByGame.Single().Kills, Is.EqualTo(20));
            // Neither has a name the app shows: their stats' gamertags
            Assert.That(charts.Leaders.Select(l => l.Gamertag), Is.EqualTo(AliceAndBob));
        }
    }

    [Test]
    public async Task GetChartsAsync_KeepsTheTopOfEachBoard_NotEveryPlayer()
    {
        var season = Season.Seed(seasonName: "Crowded");
        Context.Seasons.Add(season);
        await Context.SaveChangesAsync();
        // Goals and kills rank the players the other way around, so each board's top adds its own
        var shown = LeaderboardsService.ChartLeadersShown;
        var count = 2 * shown + 5;
        for (var i = 1; i <= count; i++)
        {
            Context.Users.Add(User.Seed(userName: $"p{i}", displayName: i == 1 ? "Named" : null, id: i));
            await Context.SaveChangesAsync();
            Context.Add(PlayerSeasonStat.Seed(new StatSheetTotals { Gamertag = $"P{i}", GamesPlayed = 10, Kills = i, Deaths = 10, Goals = count + 1 - i, CarrierKills = 0 },
                seasonID: season.SeasonID, userID: i, gameVersionID: HaloInfiniteGameVersionID));
        }
        await Context.SaveChangesAsync();

        var charts = await _service.GetChartsAsync(formats: null);

        // The top goals (the lowest IDs), games played (all tied: the lowest IDs again) and kills (the highest IDs); nobody has
        // a stop. The players in the middle are on no board's top
        var expected = Enumerable.Range(1, shown).Concat(Enumerable.Range(count - shown + 1, shown));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(charts.Leaders.Select(l => l.UserID), Is.EqualTo(expected));
            Assert.That((charts.Leaders[0].Gamertag, charts.Leaders[1].Gamertag), Is.EqualTo(("Named", "P2")));
        }
    }

    [Test]
    public async Task GetChartsAsync_WithoutStats_HasNoLeague()
    {
        var charts = await _service.GetChartsAsync(formats: [LeaderboardFilter.LateLeague]);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(charts.League, Is.Null);
            Assert.That(charts.LeagueByGame, Is.Empty);
            Assert.That(charts.Leaders, Is.Empty);
        }
    }

    [Test]
    public async Task GetPlayerRankAsync_UnknownUserID_ReturnsNull()
    {
        var rank = await _service.GetPlayerRankAsync(query: null, userId: 999, formats: null);

        Assert.That(rank, Is.Null);
    }

    [Test]
    public async Task GetPlayerRankAsync_NoUserIdAndBlankQuery_ReturnsNull()
    {
        var rank = await _service.GetPlayerRankAsync(query: "   ", userId: null, formats: null);

        Assert.That(rank, Is.Null);
    }

    [Test]
    public async Task GetPlayerRankAsync_ByGamertagQuery_FindsPlayer()
    {
        var xbox = XboxUser.FromXbox(1, "Chief117");
        Context.XboxUsers.Add(xbox);
        var user = User.Seed(userName: "chief", xboxUser: xbox, id: 1);
        Context.Users.Add(user);
        await Context.SaveChangesAsync();

        var rank = await _service.GetPlayerRankAsync(query: "Chief117", userId: null, formats: null);

        Assert.That(rank, Is.Not.Null);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(rank!.UserID, Is.EqualTo(1));
            Assert.That(rank.Gamertag, Is.EqualTo("Chief117"));
        }
    }

    [Test]
    public async Task GetPlayerRankAsync_QueryMatchesNobody_ReturnsNull()
    {
        var rank = await _service.GetPlayerRankAsync(query: "nobody-here", userId: null, formats: null);

        Assert.That(rank, Is.Null);
    }

    [Test]
    public async Task SearchPlayersAsync_DelegatesToQuickSearchService()
    {
        var xbox = XboxUser.FromXbox(1, "Chief117");
        Context.XboxUsers.Add(xbox);
        Context.Users.Add(User.Seed(userName: "chief", xboxUser: xbox, id: 1));
        await Context.SaveChangesAsync();

        var result = await _service.SearchPlayersAsync("Chief");

        Assert.That(result.Single().UserID, Is.EqualTo(1));
    }

    [Test]
    public async Task SearchPlayersAsync_TwoCharsCapsAtLimit_ThreeOrMoreCharsListsMore()
    {
        for (var i = 0; i < QuickSearchService.Limit + 4; i++)
            Context.Users.Add(User.Seed(userName: $"tot{i}", xboxUser: XboxUser.FromXbox(i + 1, $"TotalPlayer{i:00}"), id: i + 1));
        await Context.SaveChangesAsync();

        var twoChars = await _service.SearchPlayersAsync("To");
        var threeChars = await _service.SearchPlayersAsync("Tot");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(twoChars, Has.Length.EqualTo(QuickSearchService.Limit));
            Assert.That(threeChars, Has.Length.EqualTo(QuickSearchService.Limit + 4));
        }
    }

    [Test]
    public async Task GetPlayerRankAsync_AtThreeOrMoreChars_FindsExactMatchBeyondDefaultLimit()
    {
        for (var i = 0; i < QuickSearchService.Limit + 2; i++)
            Context.Users.Add(User.Seed(userName: $"tot{i}", xboxUser: XboxUser.FromXbox(i + 1, $"TotalPlayer{i:00}"), id: i + 1));
        Context.Users.Add(User.Seed(userName: "exact", xboxUser: XboxUser.FromXbox(99, "Total"), id: 99));
        await Context.SaveChangesAsync();

        var rank = await _service.GetPlayerRankAsync("Total", userId: null, formats: null);

        Assert.That(rank?.UserID, Is.EqualTo(99));
    }

    [Test]
    public async Task SearchPlayersAsync_ListsNoMoreThanTheBoundForALongerSearch()
    {
        for (var i = 0; i < QuickSearchService.ManyLimit + 5; i++)
            Context.Users.Add(User.Seed(userName: $"many{i}", xboxUser: XboxUser.FromXbox(i + 1, $"ManyPlayer{i:000}"), id: i + 1));
        await Context.SaveChangesAsync();

        var found = await _service.SearchPlayersAsync("Many");

        Assert.That(found, Has.Length.EqualTo(QuickSearchService.ManyLimit));
    }
}
