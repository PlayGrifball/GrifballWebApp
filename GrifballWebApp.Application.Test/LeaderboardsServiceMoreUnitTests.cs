using System.Runtime.CompilerServices;
using GrifballWebApp.Application.LateLeague;
using GrifballWebApp.Application.Leaderboards;
using GrifballWebApp.Application.Stats;
using GrifballWebApp.Application.Test.TestDoubles;
using GrifballWebApp.Domain.Archive;
using GrifballWebApp.Domain.Halo;
using GrifballWebApp.Domain.LateLeague;
using GrifballWebApp.Domain.League;
using GrifballWebApp.Domain.Players;
using GrifballWebApp.Domain.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Logging.Testing;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace GrifballWebApp.Application.Test;

/// <summary>
/// LeaderboardsService's cache (a real HybridCache, with a substituted Redis behind it) and the rings board in a player's
/// rank, which LeaderboardsServiceUnitTests leaves out: boards and careers served from the cache, a Redis that can't be
/// read or written skipped, the cache dropped by a change the boards count (LeaderboardsCacheInvalidation), titles counted
/// over every format and career stats over the format asked. Not covered: GetAsync computing the boards (Compute), whose
/// dynasties query needs the SQL APPLY operation SQLite lacks (see LeaderboardsServiceUnitTests' note; Integration.Test
/// covers it), and GetPlayerRankAsync dropping a matched alias that is the player's own name (the toolbar search never
/// labels a player's current name as a past one).
/// </summary>
[TestFixture]
internal sealed class LeaderboardsServiceMoreUnitTests : ApplicationDbContextTests
{
    private const int HaloInfiniteGameVersionID = 6; // GameVersionConfiguration seeds this through HasData
    private const string CareersKey = "leaderboards:v3:0:careers:all";
    private const string RingsKey = "leaderboards:v3:0:rings:all";

    private IDistributedCache _redis = null!;
    private HybridCache _cache = null!;
    private MemoryLeaderboardsGeneration _generation = null!;
    private LeaderboardsService _service = null!;

    [SetUp]
    public void SetUp()
    {
        // A miss in Redis unless a test says otherwise
        _redis = Substitute.For<IDistributedCache>();
        _cache = TestHybridCache.Create(distributed: _redis);
        _generation = new MemoryLeaderboardsGeneration();
        _service = Service(_cache);
    }

    /// <summary>Alice (10 games, 100 kills, 15 goals) and Bob (5 games, 20 kills), one season's stored lines; Alice won its
    /// Pro title with the Hammers.</summary>
    private async Task SeedTwoPlayersAndATitle()
    {
        var season = Season.Seed(seasonName: "Career");
        Context.Seasons.Add(season);
        Context.Users.AddRange(User.Seed(userName: "alice", id: 1), User.Seed(userName: "bob", id: 2));
        await Context.SaveChangesAsync();
        var team = Team.Seed(teamName: "Hammers", seasonID: season.SeasonID);
        Context.Teams.Add(team);
        await Context.SaveChangesAsync();
        Context.Add(PlayerSeasonStat.Seed(new StatSheetTotals { Gamertag = "Alice", GamesPlayed = 10, Wins = 8, Losses = 2, Kills = 100, Deaths = 20, Goals = 15, CarrierKills = 5 },
            seasonID: season.SeasonID, userID: 1, gameVersionID: HaloInfiniteGameVersionID));
        Context.Add(PlayerSeasonStat.Seed(new StatSheetTotals { Gamertag = "Bob", GamesPlayed = 5, Wins = 1, Losses = 4, Kills = 20, Deaths = 30, Goals = 3, CarrierKills = 1 },
            seasonID: season.SeasonID, userID: 2, gameVersionID: HaloInfiniteGameVersionID));
        Context.Set<PlayerChampionship>().Add(PlayerChampionship.Seed(seasonID: season.SeasonID, teamID: team.TeamID, userID: 1, tier: "Pro", gamertagUsed: "Alice"));
        await Context.SaveChangesAsync();
    }


    [TestCase(null, "all")]
    [TestCase(new LeaderboardFilter[0], "all")]
    [TestCase(new[] { LeaderboardFilter.LateLeague, LeaderboardFilter.LeagueSeason, LeaderboardFilter.Tournament }, "all")]
    [TestCase(new[] { LeaderboardFilter.Tournament }, "Tournament")]
    [TestCase(new[] { LeaderboardFilter.LateLeague, LeaderboardFilter.LeagueSeason, LeaderboardFilter.LateLeague }, "LeagueSeason+LateLeague")]
    [TestCase(new[] { (LeaderboardFilter)99, LeaderboardFilter.Tournament }, "Tournament")]
    public async Task GetAsync_CachedBoards_AreReadFromTheCache_KeyedByTheFormatsInOrder(LeaderboardFilter[]? formats, string formatKey)
    {
        var boards = new LeaderboardsDto
        {
            RingLeaders = [new RingLeaderDto { Rank = 1, UserID = 1, Gamertag = "Alice", RingsCount = 2, Titles = [new TitleDto { SeasonID = 3, SeasonName = "S3", Tier = "Pro", TeamID = 4 }] }],
            Dynasties = [new DynastyDto { Rank = 1, TeamName = "Hammers", LatestTeamID = 4, LatestSeasonID = 3, ChampionshipsCount = 2, SeasonsActive = 2 }],
            GoalLeaders = [new MetricLeaderDto { Rank = 1, UserID = 1, Gamertag = "Alice", GameVersionName = "Halo Infinite", StatValue = 12, GamesPlayed = 10, GamesDecidedByVote = 1, PerGame = 1.33m, SeasonsCount = 2, SecondaryStat = "10 GP" }],
            KillLeaders = [new MetricLeaderDto { Rank = 1, UserID = 2, Gamertag = "Bob", StatValue = 100 }],
            GamesPlayedLeaders = [new MetricLeaderDto { Rank = 1, UserID = 1, Gamertag = "Alice", StatValue = 10 }],
            CarrierStopLeaders = [new MetricLeaderDto { Rank = 2, UserID = 2, Gamertag = "Bob", StatValue = 4 }],
            StatBoards =
            [
                new StatLeaderboardDto
                {
                    Id = "goals",
                    Title = "Goals",
                    IsRate = false,
                    Leaders = [new StatLeaderRowDto { Rank = 1, UserID = 1, Gamertag = "Alice", Value = 12, ValueText = "12", GamesPlayed = 10, GamesDecidedByVote = 1, SeasonsCount = 2 }],
                },
            ],
        };
        // Computing them instead would throw (Compute's APPLY, which SQLite lacks): what's read is what was cached
        await _cache.SetAsync($"leaderboards:v3:0:boards:{formatKey}", boards, LeaderboardsCache.Entry);

        var result = await _service.GetAsync(formats);

        var ringLeader = result.RingLeaders.Single();
        var dynasty = result.Dynasties.Single();
        var goals = result.GoalLeaders.Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That((ringLeader.Gamertag, ringLeader.RingsCount, ringLeader.Titles.Single().Tier, ringLeader.Titles.Single().TeamID), Is.EqualTo(("Alice", 2, "Pro", 4)));
            Assert.That((dynasty.TeamName, dynasty.LatestTeamID, dynasty.LatestSeasonID, dynasty.ChampionshipsCount, dynasty.SeasonsActive), Is.EqualTo(("Hammers", 4, 3, 2, 2)));
            Assert.That((goals.GameVersionName, goals.StatValue, goals.GamesDecidedByVote, goals.PerGame, goals.SeasonsCount, goals.SecondaryStat),
                Is.EqualTo(("Halo Infinite", 12L, 1, (decimal?)1.33m, 2, "10 GP")));
            Assert.That(result.KillLeaders.Single().Gamertag, Is.EqualTo("Bob"));
            Assert.That(result.GamesPlayedLeaders.Single().StatValue, Is.EqualTo(10));
            Assert.That(result.CarrierStopLeaders.Single().Rank, Is.EqualTo(2));
            var statBoard = result.StatBoards.Single();
            Assert.That((statBoard.Id, statBoard.Title, statBoard.IsRate), Is.EqualTo(("goals", "Goals", false)));
            Assert.That((statBoard.Leaders.Single().Gamertag, statBoard.Leaders.Single().Value, statBoard.Leaders.Single().ValueText), Is.EqualTo(("Alice", 12m, "12")));
        }
    }

    [Test]
    public async Task GetPlayerRankAsync_RanksTitlesAndStatsOfTheFormatsAsked()
    {
        await SeedTwoPlayersAndATitle();

        var alice = await _service.GetPlayerRankAsync(query: null, userId: 1, formats: null);
        var bob = await _service.GetPlayerRankAsync(query: null, userId: 2, formats: [LeaderboardFilter.LeagueSeason]);
        var aliceInTournaments = await _service.GetPlayerRankAsync(query: null, userId: 1, formats: [LeaderboardFilter.Tournament]);

        using (Assert.EnterMultipleScope())
        {
            Assert.That((alice!.Rings.Rank, alice.Rings.TotalRanked, alice.Rings.StatValue, alice.Rings.SecondaryText), Is.EqualTo(((int?)1, 1, 1L, (string?)null)));
            Assert.That((bob!.Rings.Rank, bob.Rings.TotalRanked, bob.Rings.StatValue), Is.EqualTo(((int?)null, 1, 0L)), "no title: not on the board");
            Assert.That((aliceInTournaments!.Rings.Rank, aliceInTournaments.Rings.TotalRanked, aliceInTournaments.Rings.StatValue), Is.EqualTo(((int?)null, 0, 0L)), "no tournament titles");
            Assert.That((aliceInTournaments.Goals.Rank, aliceInTournaments.Goals.StatValue), Is.EqualTo(((int?)null, 0L)), "no tournament games");
            Assert.That((alice.GamesPlayed.StatValue, alice.GamesPlayed.SecondaryText), Is.EqualTo((10L, "1 Season")));
            Assert.That((bob.GamesPlayed.Rank, bob.GamesPlayed.TotalRanked), Is.EqualTo(((int?)2, 2)));
            Assert.That((alice.Goals.Rank, alice.Goals.StatValue), Is.EqualTo(((int?)1, 15L)));
            Assert.That(alice.Goals.SecondaryText, Is.EqualTo("1.5 / G"), "goals summed across games, no game named");
            Assert.That((bob.CarrierStops.Rank, bob.CarrierStops.StatValue), Is.EqualTo(((int?)2, 1L)));
        }
    }

    [Test]
    public async Task GetPlayerRankAsync_RedisCantBeRead_ComputesAndCachesAnyway()
    {
        await SeedTwoPlayersAndATitle();
        _redis.GetAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).ThrowsAsync(new InvalidOperationException("Redis is down"));

        var rank = await _service.GetPlayerRankAsync(query: null, userId: 1, formats: null);
        var written = await WrittenToRedis(CareersKey);

        using (Assert.EnterMultipleScope())
        {
            Assert.That((rank!.Kills.Rank, rank.Kills.StatValue, rank.Rings.StatValue), Is.EqualTo(((int?)1, 100L, 1L)));
            Assert.That(written, Is.True, "written to Redis anyway, for five minutes");
        }
    }

    [Test]
    public async Task GetPlayerRankAsync_RedisCantBeWritten_ReturnsTheRankAnyway()
    {
        await SeedTwoPlayersAndATitle();
        _redis.SetAsync(Arg.Any<string>(), Arg.Any<byte[]>(), Arg.Any<DistributedCacheEntryOptions>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("Redis is down"));

        var rank = await _service.GetPlayerRankAsync(query: null, userId: 2, formats: null);

        Assert.That((rank!.Kills.Rank, rank.Kills.StatValue, rank.GamesPlayed.Rank), Is.EqualTo(((int?)2, 20L, (int?)2)));
    }

    [Test]
    public async Task GetPlayerRankAsync_CareersAndTitlesCached_AreReadBackFromTheCache()
    {
        await SeedTwoPlayersAndATitle();
        var computed = await _service.GetPlayerRankAsync(query: null, userId: 1, formats: null);

        // The database's stats and titles gone: only the cache has them now
        await Context.PlayerSeasonStats.ExecuteDeleteAsync();
        await Context.Set<PlayerChampionship>().ExecuteDeleteAsync();
        var cached = await _service.GetPlayerRankAsync(query: null, userId: 1, formats: null);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(await WrittenToRedis(CareersKey) && await WrittenToRedis(RingsKey), Is.True, "both written to Redis too");
            Assert.That((cached!.Kills.Rank, cached.Kills.TotalRanked, cached.Kills.StatValue), Is.EqualTo((computed!.Kills.Rank, computed.Kills.TotalRanked, 100L)));
            Assert.That((cached.Goals.StatValue, cached.Goals.SecondaryText), Is.EqualTo((computed.Goals.StatValue, computed.Goals.SecondaryText)));
            Assert.That((cached.GamesPlayed.StatValue, cached.GamesPlayed.TotalRanked), Is.EqualTo((10L, 2)));
            Assert.That((cached.Rings.Rank, cached.Rings.StatValue), Is.EqualTo(((int?)1, 1L)));
        }
    }

    [Test]
    public async Task Handle_Should_MakeANewGeneration_SoTheNextReadComputes_When_AnEventChangesTheBoards()
    {
        await SeedTwoPlayersAndATitle();
        await _service.GetPlayerRankAsync(query: null, userId: 1, formats: null);
        await Context.PlayerSeasonStats.ExecuteDeleteAsync();
        await Context.Set<PlayerChampionship>().ExecuteDeleteAsync();

        // Their titles and stats removed, as a reported result would change them
        await Invalidation(_generation).Handle(new SeasonChampionsChanged(await Context.Seasons.FirstAsync()), CancellationToken.None);
        var rank = await _service.GetPlayerRankAsync(query: null, userId: 1, formats: null);

        Assert.That((rank!.Kills.StatValue, rank.Kills.Rank, rank.Rings.StatValue, rank.Rings.TotalRanked), Is.EqualTo((0L, (int?)null, 0L, 0)));
    }

    [Test]
    public async Task Handle_Should_KeepTheCache_When_AnEventDoesNotChangeTheBoards()
    {
        await SeedTwoPlayersAndATitle();
        await _service.GetPlayerRankAsync(query: null, userId: 1, formats: null);
        await Context.PlayerSeasonStats.ExecuteDeleteAsync();

        await Invalidation(_generation).Handle(new DuplicateDismissed(null!), CancellationToken.None);
        var rank = await _service.GetPlayerRankAsync(query: null, userId: 1, formats: null);

        Assert.That((rank!.Kills.StatValue, rank.Kills.Rank), Is.EqualTo((100L, (int?)1)));
    }

    [Test]
    public async Task GetPlayerRankAsync_Should_ComputeAgain_When_AChangeIsCommittedWhileItComputes()
    {
        await SeedTwoPlayersAndATitle();
        // A result committed while the careers are being computed, from what the database had before it
        var service = Service(new DuringCompute(_cache, () => Invalidation(_generation).Handle(Event(typeof(PlayerSeasonStatsChanged)), CancellationToken.None)));
        await service.GetPlayerRankAsync(query: null, userId: 1, formats: null);
        await Context.PlayerSeasonStats.ExecuteDeleteAsync();

        var rank = await service.GetPlayerRankAsync(query: null, userId: 1, formats: null);

        Assert.That((rank!.Kills.StatValue, rank.Kills.Rank), Is.EqualTo((0L, (int?)null)), "what was computed before the change isn't kept for after it");
    }

    [Test]
    public async Task GetPlayerRankAsync_Should_RemoveTheEarlierGenerationsEntries_When_ANewGenerationIsRead()
    {
        await SeedTwoPlayersAndATitle();
        await _service.GetPlayerRankAsync(query: null, userId: 1, formats: null);
        await Invalidation(_generation).Handle(Event(typeof(PlayerSeasonStatsChanged)), CancellationToken.None);

        await _service.GetPlayerRankAsync(query: null, userId: 1, formats: null);
        // Generation 1's kept: with the stats gone, a read is still what was cached
        await Context.PlayerSeasonStats.ExecuteDeleteAsync();
        var rank = await _service.GetPlayerRankAsync(query: null, userId: 1, formats: null);

        using (Assert.EnterMultipleScope())
        {
            // HybridCache's RemoveAsync removes from this process's memory and from Redis alike
            await _redis.Received(1).RemoveAsync(CareersKey, Arg.Any<CancellationToken>());
            await _redis.Received(1).RemoveAsync(RingsKey, Arg.Any<CancellationToken>());
            await _redis.DidNotReceive().RemoveAsync(Arg.Is<string>(k => k.StartsWith("leaderboards:v3:1:", StringComparison.Ordinal)), Arg.Any<CancellationToken>());
            Assert.That((rank!.Kills.StatValue, rank.Kills.Rank), Is.EqualTo((100L, (int?)1)), "generation 1's kept");
        }
    }

    [Test]
    public async Task Handle_Should_MakeOneGeneration_When_OneSaveHasManyChanges()
    {
        var generation = Substitute.For<ILeaderboardsGeneration>();
        // One dispatch's handler (scoped): an import's games, and the names they brought
        var handler = Invalidation(generation);

        await handler.Handle(Event(typeof(RecordedGameChanged)), CancellationToken.None);
        await handler.Handle(Event(typeof(DuplicateDismissed)), CancellationToken.None);
        await handler.Handle(Event(typeof(RecordedGameChanged)), CancellationToken.None);
        await handler.Handle(Event(typeof(XboxUserChanged)), CancellationToken.None);

        await generation.Received(1).NextAsync(Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task Handle_Should_TryOnce_AndNotThrow_When_RedisIsDown()
    {
        var generation = Substitute.For<ILeaderboardsGeneration>();
        generation.NextAsync(Arg.Any<CancellationToken>()).ThrowsAsync(new InvalidOperationException("Redis is down"));
        var logger = new FakeLogger<LeaderboardsCacheInvalidation>();
        var handler = new LeaderboardsCacheInvalidation(generation, logger);

        for (var i = 0; i < 3; i++)
            await handler.Handle(Event(typeof(RecordedGameChanged)), CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            await generation.Received(1).NextAsync(Arg.Any<CancellationToken>());
            Assert.That(logger.Collector.GetSnapshot().Select(r => r.Level), Is.EqualTo(new[] { LogLevel.Warning }));
        }
    }

    [TestCase(typeof(SeasonEdited))]
    [TestCase(typeof(SeasonScheduled))]
    [TestCase(typeof(SeasonAnnounced))]
    [TestCase(typeof(SeasonChampionsChanged))]
    [TestCase(typeof(TeamRenamed))]
    [TestCase(typeof(TeamDisbanded))]
    [TestCase(typeof(TeamArchiveRecorded))]
    [TestCase(typeof(SeasonMatchResultChanged))]
    [TestCase(typeof(SeasonMatchDecided))]
    [TestCase(typeof(SeasonMatchReopened))]
    [TestCase(typeof(SeasonMatchCanceled))]
    [TestCase(typeof(SeriesGamesChanged))]
    [TestCase(typeof(PlayerSeasonStatsChanged))]
    [TestCase(typeof(LateLeagueMatchDecided))]
    [TestCase(typeof(LateLeagueGameRecorded))]
    [TestCase(typeof(MatchmakingPlayerStatsChanged))]
    [TestCase(typeof(MatchmakingSeasonChanged))]
    [TestCase(typeof(RecordedGameChanged))]
    [TestCase(typeof(HaloMatchChanged))]
    [TestCase(typeof(UserChanged))]
    [TestCase(typeof(XboxUserChanged))]
    [TestCase(typeof(DiscordUserChanged))]
    [TestCase(typeof(UserMergeChanged))]
    public void Changes_True_ForWhatTheBoardsCountOrShow(Type eventType)
        => Assert.That(LeaderboardsCache.Changes(Event(eventType)), Is.True);

    [TestCase(typeof(DuplicateDismissed))]
    [TestCase(typeof(SeasonCreated))]
    [TestCase(typeof(PlayerSignedUp))]
    [TestCase(typeof(PlayerQueued))]
    [TestCase(typeof(HistoricalImportJobChanged))]
    public void Changes_False_ForWhatTheBoardsDontCount(Type eventType)
        => Assert.That(LeaderboardsCache.Changes(Event(eventType)), Is.False);

    private LeaderboardsService Service(HybridCache cache)
        => new(Context, new SeasonStatsService(Context), new MatchmakingStatsService(Context), cache, _generation);

    private static LeaderboardsCacheInvalidation Invalidation(ILeaderboardsGeneration generation)
        => new(generation, NullLogger<LeaderboardsCacheInvalidation>.Instance);

    /// <summary>An event of the type, with nothing in it: the cache asks only what type it is.</summary>
    private static IDomainEvent Event(Type eventType) => (IDomainEvent)RuntimeHelpers.GetUninitializedObject(eventType);

    /// <summary>
    /// A HybridCache that runs <paramref name="duringFirstCompute"/> as its first computation starts: a change committed
    /// while the boards are being computed from what the database had before it.
    /// </summary>
    private sealed class DuringCompute(HybridCache inner, Func<Task> duringFirstCompute) : HybridCache
    {
        private readonly Func<Task> _duringFirstCompute = duringFirstCompute;
        private int _computed;

        public override ValueTask<T> GetOrCreateAsync<TState, T>(string key, TState state, Func<TState, CancellationToken, ValueTask<T>> factory,
            HybridCacheEntryOptions? options = null, IEnumerable<string>? tags = null, CancellationToken cancellationToken = default)
            => inner.GetOrCreateAsync(key, (state, factory, self: this), static async (s, token) =>
            {
                var value = await s.factory(s.state, token);
                if (Interlocked.Increment(ref s.self._computed) == 1)
                    await s.self._duringFirstCompute();
                return value;
            }, options, tags, cancellationToken);

        public override ValueTask SetAsync<T>(string key, T value, HybridCacheEntryOptions? options = null, IEnumerable<string>? tags = null,
            CancellationToken cancellationToken = default) => inner.SetAsync(key, value, options, tags, cancellationToken);

        public override ValueTask RemoveAsync(string key, CancellationToken cancellationToken = default) => inner.RemoveAsync(key, cancellationToken);

        public override ValueTask RemoveByTagAsync(string tag, CancellationToken cancellationToken = default) => inner.RemoveByTagAsync(tag, cancellationToken);
    }

    /// <summary>Whether the key was written to Redis for five minutes: in the background, once the value was handed back (up to 5 seconds).</summary>
    private async Task<bool> WrittenToRedis(string key)
    {
        for (var tries = 0; tries < 100; tries++)
        {
            if (_redis.ReceivedCalls().Any(c => c.GetMethodInfo().Name == nameof(IDistributedCache.SetAsync)
                && (string)c.GetArguments()[0]! == key
                && ((DistributedCacheEntryOptions)c.GetArguments()[2]!).AbsoluteExpirationRelativeToNow == LeaderboardsCache.Expiration))
                return true;
            await Task.Delay(50);
        }
        return false;
    }

    /// <summary>Alice's 8 Late League games (40 kills, 3 goals), stored totals of a matchmaking season.</summary>
    private async Task SeedAliceInLateLeague()
    {
        var season = GrifballWebApp.Domain.LateLeague.MatchmakingSeason.Seed("MM Season 1", gameVersionID: HaloInfiniteGameVersionID);
        Context.MatchmakingSeasons.Add(season);
        await Context.SaveChangesAsync();
        Context.Add(GrifballWebApp.Domain.LateLeague.MatchmakingPlayerStat.Seed(new StatSheetTotals { Gamertag = "Alice", GamesPlayed = 8, Wins = 5, Losses = 3, Kills = 40, Deaths = 20, Goals = 3 },
            matchmakingSeasonID: season.MatchmakingSeasonID, userID: 1, gameVersionID: HaloInfiniteGameVersionID));
        await Context.SaveChangesAsync();
    }

    [Test]
    public async Task GetPlayerRankAsync_EveryFormat_CountsLateLeague_AndLateLeagueAloneHasNoTitles()
    {
        await SeedTwoPlayersAndATitle();
        await SeedAliceInLateLeague();

        var every = await _service.GetPlayerRankAsync(query: null, userId: 1, formats: null);
        var lateLeague = await _service.GetPlayerRankAsync(query: null, userId: 1, formats: [LeaderboardFilter.LateLeague]);
        var seasons = await _service.GetPlayerRankAsync(query: null, userId: 1, formats: [LeaderboardFilter.LeagueSeason, LeaderboardFilter.Tournament]);
        var leagueAndLateLeague = await _service.GetPlayerRankAsync(query: null, userId: 1, formats: [LeaderboardFilter.LateLeague, LeaderboardFilter.LeagueSeason]);

        using (Assert.EnterMultipleScope())
        {
            Assert.That((every!.GamesPlayed.StatValue, every.Kills.StatValue, every.Goals.StatValue, every.Rings.StatValue), Is.EqualTo((18L, 140L, 18L, 1L)), "the season and Late League");
            Assert.That((lateLeague!.GamesPlayed.StatValue, lateLeague.Kills.StatValue, lateLeague.Goals.StatValue), Is.EqualTo((8L, 40L, 3L)));
            Assert.That((lateLeague.Rings.StatValue, lateLeague.Rings.TotalRanked), Is.EqualTo((0L, 0)), "Late League has no titles");
            Assert.That((seasons!.GamesPlayed.StatValue, seasons.Rings.StatValue), Is.EqualTo((10L, 1L)), "the seasons alone");
            Assert.That((leagueAndLateLeague!.GamesPlayed.StatValue, leagueAndLateLeague.Rings.StatValue), Is.EqualTo((18L, 1L)));
        }
    }
}
