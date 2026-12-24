using System.IO.Compression;
using System.Net;
using System.Text;
using GrifballWebApp.Domain.Halo;
using GrifballWebApp.Domain.League;
using GrifballWebApp.Infrastructure.HaloInfinite;
using GrifballWebApp.Infrastructure.Jobs;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Quartz;
using Surprenant.Grunt.Core;
using Surprenant.Grunt.Models;
using Surprenant.Grunt.Models.HaloInfinite;
using File = System.IO.File;
using Film = Surprenant.Grunt.Models.HaloInfinite.Film;
using Team = GrifballWebApp.Domain.League.Team;
using Match = GrifballWebApp.Domain.Halo.Match;

namespace GrifballWebApp.Infrastructure.Test;

/// <summary>
/// The film job: keeps the theater films of league matches (the manifest from a fake Halo, the chunks from a fake film
/// storage), the most recently played first, and decodes the saved ones with a fake decoder; over a temp-file SQLite
/// database.
/// </summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class MatchFilmsTests : SqliteContextFixture
{
    private static readonly DateTimeOffset Start = new(2026, 12, 15, 12, 0, 0, TimeSpan.Zero);
    private const string Storage = "https://blobs-infiniteugc.svc.halowaypoint.com/ugcstorage/film/a/b/";
    private const string Decoder = "film-replay 0.1.0 (filmshell 031e217)";
    private static readonly Guid MapAsset = Guid.Parse("b529f70d-0989-4d74-b688-baf51ca20f60");
    private static readonly Guid MapVersion = Guid.Parse("f991948d-cf1e-4288-8ae7-7f3e64c88b74");
    private static readonly byte[] Replay = Encoding.UTF8.GetBytes(
        $$"""{"format":1,"map":{"asset_id":"{{MapAsset}}","version_id":"{{MapVersion}}","level":"fo11_blank"},"lives":[]}""");

    private const string CourtJson = """{"format":1,"goals":[{"team":0,"at":[-140.0,0.0,499.8],"radius":5.0}],"ball":[0.0,0.0,499.8],"spawns":[]}""";

    private sealed class Storage_ : IFilmChunkDownloader
    {
        public List<string> Asked { get; } = [];
        public Func<Uri, int, byte[]>? Serve { get; set; }

        public Task<byte[]> DownloadAsync(Uri url, int size, CancellationToken ct)
        {
            Asked.Add(url.AbsoluteUri);
            return Task.FromResult(Serve is null ? Enumerable.Repeat((byte)Asked.Count, size).ToArray() : Serve(url, size));
        }

        /// <summary>The maps asked for, and what is served for one (a three-byte file unless set).</summary>
        public List<(Guid AssetID, Guid VersionID)> Maps { get; } = [];
        public Func<byte[]> ServeMap { get; set; } = () => [7, 7, 7];
        public int MapsAsked { get; private set; }

        public Task<byte[]> DownloadMapAsync(Guid assetID, Guid versionID, int maxBytes, CancellationToken ct)
        {
            Maps.Add((assetID, versionID));
            MapsAsked++;
            return Task.FromResult(ServeMap());
        }

        public Task<byte[]?> DownloadLightProbesAsync(Guid assetID, Guid versionID, int maxBytes, CancellationToken ct) => Task.FromResult<byte[]?>(null);
    }

    private sealed class FakeDecoder : IFilmDecoder
    {
        public string? Version { get; set; } = Decoder;
        public Func<IReadOnlyList<(int Index, byte[] Content)>, FilmDecodeResult> Result { get; set; } = _ => FilmDecodeResult.Decoded(Replay);
        public List<IReadOnlyList<(int Index, byte[] Content)>> Films { get; } = [];

        public Task<string?> VersionAsync(CancellationToken ct) => Task.FromResult(Version);

        public Task<FilmDecodeResult> DecodeAsync(IAsyncEnumerable<(int Index, byte[] Content)> chunks, CancellationToken ct) => DecodeListAsync(chunks, ct);

        /// <summary>Called as each chunk is given, before the next is asked for.</summary>
        public Action<int>? OnChunk { get; set; }

        private async Task<FilmDecodeResult> DecodeListAsync(IAsyncEnumerable<(int Index, byte[] Content)> chunks, CancellationToken ct)
        {
            var list = new List<(int Index, byte[] Content)>();
            await foreach (var chunk in chunks.WithCancellation(ct))
            {
                OnChunk?.Invoke(chunk.Index);
                list.Add(chunk);
            }
            Films.Add(list);
            return Result(list);
        }

        /// <summary>The court read from a map file; null for one the decoder can't read.</summary>
        public string? Court { get; set; } = CourtJson;

        public Task<string?> CourtAsync(byte[] mapFile, CancellationToken ct) => Task.FromResult(Court);
    }

    private readonly IHaloInfiniteClient _halo = Substitute.For<IHaloInfiniteClient>();
    private readonly Storage_ _storage = new();
    private readonly FakeDecoder _decoder = new();
    private readonly FakeTimeProvider _time = new(Start);
    private readonly MatchFilmsOptions _options = new();
    private readonly CourtWaits _waits = new();
    private SeasonMatch _seasonMatch = null!;
    private int _games;

    private MatchFilmSource Source() =>
        new(Context, _halo, _storage, new MapFiles(Context, _storage, _time, Microsoft.Extensions.Logging.Abstractions.NullLogger<MapFiles>.Instance), _decoder, _waits, Options.Create(_options), _time, NullLogger<MatchFilmSource>.Instance);

    [SetUp]
    public async Task SeedSeasonMatch()
    {
        var season = Season.Seed(seasonName: "League");
        Context.Seasons.Add(season);
        await Context.SaveChangesAsync();
        var home = Team.Seed(seasonID: season.SeasonID, teamName: "Home");
        var away = Team.Seed(seasonID: season.SeasonID, teamName: "Away");
        Context.Teams.AddRange(home, away);
        await Context.SaveChangesAsync();
        _seasonMatch = SeasonMatch.Seed(season.SeasonID, home.TeamID, away.TeamID);
        Context.SeasonMatches.Add(_seasonMatch);
        await Context.SaveChangesAsync();
    }

    /// <summary>A match played <paramref name="daysAgo"/> days ago: a game of the season match, or (not a league game) on its own.</summary>
    private async Task<Guid> AddMatchAsync(int daysAgo, bool league = true)
    {
        // A run of the job lets go of everything the context tracked: the season match is read again
        Context.ChangeTracker.Clear();
        _seasonMatch = await Context.SeasonMatches.Include(m => m.SeriesGames).FirstAsync();
        var played = Start.UtcDateTime.AddDays(-daysAgo);
        var match = Match.Seed(Guid.NewGuid(), startTime: played, endTime: played.AddMinutes(10), duration: TimeSpan.FromMinutes(10));
        match.AddTeam(0, 5, Outcomes.Won);
        Context.Matches.Add(match);
        if (league)
            _seasonMatch.AddGame(match, ++_games);
        await Context.SaveChangesAsync();
        Context.ChangeTracker.Clear();
        _seasonMatch = await Context.SeasonMatches.Include(m => m.SeriesGames).FirstAsync();
        return match.MatchID;
    }

    private static Film Manifest(params int[] sizes) => new()
    {
        BlobStoragePathPrefix = Storage,
        CustomData = new CustomFilmData
        {
            HasGameEnded = true,
            FilmMajorVersion = 41,
            FilmMinorVersion = 0,
            FilmLength = 461_799,
            Chunks = [.. sizes.Select((size, i) => new Surprenant.Grunt.Models.HaloInfinite.FilmChunk
            {
                Index = i,
                ChunkType = i == 0 ? 1 : 2,
                ChunkSize = size,
                FileRelativePath = $"/filmChunk{i}",
            })],
        },
    };

    private void Serve(Guid matchID, Film manifest) =>
        _halo.HIUGCDiscoverySpectateByMatchId(matchID.ToString()).Returns(new HaloApiResultContainer<Film, HaloApiErrorContainer>(manifest, null!));

    private void Refuse(Guid matchID, int code) =>
        _halo.HIUGCDiscoverySpectateByMatchId(matchID.ToString()).Returns(
            new HaloApiResultContainer<Film, HaloApiErrorContainer>(null!, new HaloApiErrorContainer { Code = code, Message = "refused" }));

    private Task<MatchFilm> FilmAsync(Guid matchID) =>
        Context.MatchFilms.AsNoTracking().Include(f => f.Chunks).Include(f => f.Replay).FirstAsync(f => f.MatchID == matchID);

    [Test]
    public async Task RunAsync_Should_SaveALeagueMatchsFilmAsDownloaded_When_HaloHasIt()
    {
        var matchID = await AddMatchAsync(1);
        Serve(matchID, Manifest(3, 5));
        _decoder.Version = null;

        var report = await Source().RunAsync();

        var film = await FilmAsync(matchID);
        using (Assert.EnterMultipleScope())
        {
            Assert.That((report.Fetched, report.Saved, report.NoDecoder), Is.EqualTo((1, 1, true)));
            Assert.That(_storage.Asked, Is.EqualTo(new[] { Storage + "filmChunk0", Storage + "filmChunk1" }));
            Assert.That((film.State, film.SavedAt, film.Attempts), Is.EqualTo((MatchFilmState.Saved, (DateTime?)Start.UtcDateTime, 1)));
            Assert.That((film.MajorVersion, film.MinorVersion, film.LengthMs, film.ChunkCount, film.Bytes), Is.EqualTo(((int?)41, (int?)0, (int?)461_799, 2, 8L)));
            Assert.That(film.Chunks.OrderBy(c => c.Index).Select(c => (c.Index, c.ChunkType, c.Content.Length)), Is.EqualTo(new[] { (0, 1, 3), (1, 2, 5) }));
            Assert.That(film.ReplayState, Is.EqualTo(MatchReplayState.NotTried), "No decoder here: the film waits for one");
        }
    }

    [Test]
    public async Task RunAsync_Should_FetchTheMostRecentlyPlayedLeagueMatchFirst_When_SeveralHaveNoFilm()
    {
        var older = await AddMatchAsync(30);
        var newer = await AddMatchAsync(2);
        var pickup = await AddMatchAsync(1, league: false);
        Serve(older, Manifest(1));
        Serve(newer, Manifest(1));
        Serve(pickup, Manifest(1));
        _options.MatchesPerRun = 1;
        _decoder.Version = null;

        await Source().RunAsync();
        var afterOne = await Context.MatchFilms.AsNoTracking().Select(f => f.MatchID).ToListAsync();
        await Source().RunAsync();
        await Source().RunAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(afterOne, Is.EqualTo(new[] { newer }), "The newest league match first");
            Assert.That(await Context.MatchFilms.AsNoTracking().Select(f => f.MatchID).ToListAsync(), Is.EquivalentTo(new[] { newer, older }));
            await _halo.DidNotReceive().HIUGCDiscoverySpectateByMatchId(pickup.ToString());
        }
    }

    [Test]
    public async Task RunAsync_Should_AskAgainBeforeTakingNotFoundAsFinal_When_TheMatchIsNew()
    {
        var matchID = await AddMatchAsync(0);
        Refuse(matchID, 404);

        var first = await Source().RunAsync();
        var early = await FilmAsync(matchID);
        var tooSoon = await Source().RunAsync();
        _time.Advance(_options.UnavailableAfter + TimeSpan.FromHours(1));
        var later = await Source().RunAsync();

        var film = await FilmAsync(matchID);
        using (Assert.EnterMultipleScope())
        {
            Assert.That((first.FetchFailed, first.Unavailable), Is.EqualTo((1, 0)));
            Assert.That((early.State, early.Error), Is.EqualTo((MatchFilmState.Failed, "Halo has no film of the match yet")));
            Assert.That(tooSoon.Fetched, Is.Zero);
            Assert.That((later.Fetched, later.Unavailable), Is.EqualTo((1, 1)));
            Assert.That(film.State, Is.EqualTo(MatchFilmState.Unavailable));
        }
    }

    [Test]
    public async Task RunAsync_Should_RecordThatHaloHasNoFilm_When_HaloAnswersNotFound()
    {
        var matchID = await AddMatchAsync(400);
        Refuse(matchID, 404);

        var first = await Source().RunAsync();
        var second = await Source().RunAsync();

        var film = await FilmAsync(matchID);
        using (Assert.EnterMultipleScope())
        {
            Assert.That((first.Fetched, first.Unavailable), Is.EqualTo((1, 1)));
            Assert.That(film.State, Is.EqualTo(MatchFilmState.Unavailable));
            Assert.That(second.Fetched, Is.Zero, "Not asked again");
            Assert.That(_storage.Asked, Is.Empty);
        }
    }

    [Test]
    public async Task RunAsync_Should_TryAFailedFetchAgainOnlyOnceItIsDue_When_HaloDidNotAnswer()
    {
        var matchID = await AddMatchAsync(1);
        Refuse(matchID, 503);
        _decoder.Version = null;

        var failed = await Source().RunAsync();
        var tooSoon = await Source().RunAsync();
        _time.Advance(_options.RetryFailedAfter + TimeSpan.FromMinutes(1));
        Serve(matchID, Manifest(2));
        var retried = await Source().RunAsync();

        var film = await FilmAsync(matchID);
        using (Assert.EnterMultipleScope())
        {
            Assert.That((failed.Fetched, failed.FetchFailed, failed.Lines.Count), Is.EqualTo((1, 1, 1)));
            Assert.That(failed.Lines[0], Does.Contain("503"));
            Assert.That(tooSoon.Fetched, Is.Zero, "Waits for its retry time");
            Assert.That((retried.Fetched, retried.Saved), Is.EqualTo((1, 1)));
            Assert.That((film.State, film.Attempts, film.Error, film.RetryAfter), Is.EqualTo((MatchFilmState.Saved, 2, (string?)null, (DateTime?)null)));
        }
    }

    [Test]
    public async Task RunAsync_Should_StopFetchingAndRecordNothing_When_HaloSaysToWait()
    {
        var first = await AddMatchAsync(1);
        var second = await AddMatchAsync(2);
        Refuse(first, 429);
        Serve(second, Manifest(1));

        var report = await Source().RunAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That((report.Throttled, report.Fetched), Is.EqualTo((true, 0)));
            Assert.That(await Context.MatchFilms.AnyAsync(), Is.False, "Both stay due");
            await _halo.DidNotReceive().HIUGCDiscoverySpectateByMatchId(second.ToString());
        }
    }

    [Test]
    public async Task RunAsync_Should_AskAgainSoon_When_HaloIsStillWritingTheFilm()
    {
        var matchID = await AddMatchAsync(0);
        var manifest = Manifest(1);
        manifest.CustomData.HasGameEnded = false;
        Serve(matchID, manifest);

        await Source().RunAsync();

        var film = await FilmAsync(matchID);
        using (Assert.EnterMultipleScope())
        {
            Assert.That((film.State, film.RetryAfter), Is.EqualTo((MatchFilmState.Failed, (DateTime?)(Start.UtcDateTime + _options.RetryRecordingAfter))));
            Assert.That(_storage.Asked, Is.Empty, "Nothing of a film still being written is downloaded");
        }
    }

    [TestCase("https://example.com/ugcstorage/film/a/b/", TestName = "RunAsync_Should_DownloadNothing_When_TheManifestNamesAnotherHost")]
    [TestCase("http://blobs-infiniteugc.svc.halowaypoint.com/ugcstorage/film/a/b/", TestName = "RunAsync_Should_DownloadNothing_When_TheManifestIsNotHttps")]
    [TestCase("https://blobs-infiniteugc.svc.halowaypoint.com/other/", TestName = "RunAsync_Should_DownloadNothing_When_TheManifestNamesAnotherFolder")]
    public async Task RunAsync_Should_DownloadNothing_When_TheManifestsAddressIsNotHalosFilmStorage(string prefix)
    {
        var matchID = await AddMatchAsync(1);
        var manifest = Manifest(1);
        manifest.BlobStoragePathPrefix = prefix;
        Serve(matchID, manifest);

        var report = await Source().RunAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.FetchFailed, Is.EqualTo(1));
            Assert.That(_storage.Asked, Is.Empty);
            Assert.That((await FilmAsync(matchID)).Error, Does.Contain("film storage"));
        }
    }

    [Test]
    public async Task RunAsync_Should_DownloadNothing_When_TheManifestIsNotAWholeFilmWithinTheLimits()
    {
        var gap = await AddMatchAsync(1);
        var huge = await AddMatchAsync(2);
        var empty = await AddMatchAsync(3);
        var withGap = Manifest(1, 1);
        withGap.CustomData.Chunks[1].Index = 2;
        Serve(gap, withGap);
        Serve(huge, Manifest(_options.MaxChunkBytes + 1));
        Serve(empty, Manifest());

        var report = await Source().RunAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.FetchFailed, Is.EqualTo(3));
            Assert.That(_storage.Asked, Is.Empty);
            Assert.That((await FilmAsync(gap)).Error, Does.Contain("no chunk 1"));
            Assert.That((await FilmAsync(huge)).Error, Does.Contain("bytes"));
            Assert.That((await FilmAsync(empty)).Error, Does.Contain("no chunks"));
        }
    }

    [Test]
    public async Task RunAsync_Should_KeepNothingOfTheFilm_When_AChunkFailsToDownload()
    {
        var matchID = await AddMatchAsync(1);
        Serve(matchID, Manifest(2, 2));
        _storage.Serve = (url, size) => url.AbsolutePath.EndsWith("filmChunk1", StringComparison.Ordinal)
            ? throw new InvalidOperationException("The chunk was cut short at 1 of 2 bytes")
            : new byte[size];

        var report = await Source().RunAsync();

        var film = await FilmAsync(matchID);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.FetchFailed, Is.EqualTo(1));
            Assert.That((film.State, film.Chunks.Count), Is.EqualTo((MatchFilmState.Failed, 0)));
            Assert.That(film.Error, Is.EqualTo("chunk 1: The chunk was cut short at 1 of 2 bytes"));
        }
    }

    [Test]
    public async Task RunAsync_Should_GiveTheDecoderOneChunkAtATime_NeverHoldingTheFilm()
    {
        var matchID = await AddMatchAsync(1);
        Serve(matchID, Manifest(3, 5, 7));
        await Source().RunAsync();
        // Decoded again by a newer decoder, now that the film is only saved
        _decoder.Version = "film-replay 0.2.0 (filmshell abc)";
        _decoder.Films.Clear();
        var held = new List<int>();
        _decoder.OnChunk = _ => held.Add(Context.ChangeTracker.Entries<MatchFilmChunk>().Count());

        var report = await Source().RunAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.Decoded, Is.EqualTo(1));
            Assert.That(_decoder.Films.Single().Select(c => (c.Index, c.Content.Length)), Is.EqualTo(new[] { (0, 3), (1, 5), (2, 7) }), "In order, as saved");
            Assert.That(held, Has.Count.EqualTo(3));
            Assert.That(held, Is.All.Zero, "No chunk is tracked by the context while the decoder reads them");
        }
    }

    [Test]
    public async Task RunAsync_Should_DecodeASavedFilmAndKeepItsReplayCompressed_When_TheDecoderReadsIt()
    {
        var matchID = await AddMatchAsync(1);
        Serve(matchID, Manifest(3, 5));

        var report = await Source().RunAsync();
        var again = await Source().RunAsync();

        var film = await FilmAsync(matchID);
        using (Assert.EnterMultipleScope())
        {
            Assert.That((report.Saved, report.Tried, report.Decoded), Is.EqualTo((1, 1, 1)));
            Assert.That(_decoder.Films.Single().Select(c => (c.Index, c.Content.Length)), Is.EqualTo(new[] { (0, 3), (1, 5) }), "The chunks as saved, in order");
            Assert.That((film.ReplayState, film.Decoder, film.DecodedAt), Is.EqualTo((MatchReplayState.Decoded, Decoder, (DateTime?)Start.UtcDateTime)));
            Assert.That(film.Replay, Is.Not.Null);
            Assert.That((film.Replay!.Format, film.Replay.Length, film.Replay.MapAssetID, film.Replay.MapVersionID),
                Is.EqualTo((1, Replay.Length, (Guid?)MapAsset, (Guid?)MapVersion)));
            Assert.That(Decompress(film.Replay.Content), Is.EqualTo(Replay));
            Assert.That((again.Fetched, again.Tried), Is.EqualTo((0, 0)), "Nothing left to do");
        }
    }

    [Test]
    public async Task RunAsync_Should_DecodeEverySavedFilmAgain_When_TheDecoderIsANewerOne()
    {
        var matchID = await AddMatchAsync(1);
        Serve(matchID, Manifest(1));
        await Source().RunAsync();
        _decoder.Version = "film-replay 0.2.0 (filmshell abc)";
        _decoder.Result = _ => FilmDecodeResult.Decoded(Encoding.UTF8.GetBytes("""{"format":2,"map":{}}"""));

        var report = await Source().RunAsync();

        var film = await FilmAsync(matchID);
        using (Assert.EnterMultipleScope())
        {
            Assert.That((report.Tried, report.Decoded), Is.EqualTo((1, 1)));
            Assert.That((film.Decoder, film.Replay!.Format, film.Replay.MapAssetID), Is.EqualTo(("film-replay 0.2.0 (filmshell abc)", 2, (Guid?)null)));
            Assert.That(await Context.MatchFilms.SelectMany(f => f.Chunks).CountAsync(), Is.EqualTo(1), "The film itself is not fetched again");
        }
    }

    [Test]
    public async Task RunAsync_Should_KeepTheFilmForANewerDecoder_When_ThisOneDoesNotReadItsVersion()
    {
        var matchID = await AddMatchAsync(600);
        Serve(matchID, Manifest(1));
        _decoder.Result = _ => FilmDecodeResult.UnsupportedVersion();

        var report = await Source().RunAsync();
        var again = await Source().RunAsync();

        var film = await FilmAsync(matchID);
        using (Assert.EnterMultipleScope())
        {
            Assert.That((report.Tried, report.Unsupported), Is.EqualTo((1, 1)));
            Assert.That((film.State, film.ReplayState, film.Replay, film.ChunkCount), Is.EqualTo((MatchFilmState.Saved, MatchReplayState.UnsupportedVersion, (MatchReplay?)null, 1)));
            Assert.That(again.Tried, Is.Zero, "The same decoder doesn't try it twice");
        }
    }

    [Test]
    public async Task RunAsync_Should_RecordWhy_When_TheDecoderFailsOrWritesSomethingElse()
    {
        var failing = await AddMatchAsync(1);
        var garbage = await AddMatchAsync(2);
        Serve(failing, Manifest(1));
        Serve(garbage, Manifest(2));
        _decoder.Result = chunks => chunks[0].Content.Length == 1 ? FilmDecodeResult.Failed("exit code 1: no ticks") : FilmDecodeResult.Decoded("not json"u8.ToArray());

        var report = await Source().RunAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That((report.Tried, report.DecodeFailed, report.Lines.Count), Is.EqualTo((2, 2, 2)));
            Assert.That(((await FilmAsync(failing)).ReplayState, (await FilmAsync(failing)).ReplayError), Is.EqualTo((MatchReplayState.Failed, "exit code 1: no ticks")));
            Assert.That((await FilmAsync(garbage)).ReplayError, Does.Contain("isn't one this app reads"));
        }
    }

    [Test]
    public async Task RunAsync_Should_RecordEachLaterTry_When_AFailedFetchFailsAgainOrHaloHasNoFilmAfterAll()
    {
        var again = await AddMatchAsync(1);
        var gone = await AddMatchAsync(2);
        _halo.HIUGCDiscoverySpectateByMatchId(again.ToString()).Returns<Task<HaloApiResultContainer<Film, HaloApiErrorContainer>>>(_ => throw new HttpRequestException("no route"));
        _halo.HIUGCDiscoverySpectateByMatchId(gone.ToString()).Returns(new HaloApiResultContainer<Film, HaloApiErrorContainer>(null!, null!));
        _decoder.Version = null;

        var first = await Source().RunAsync();
        _time.Advance(_options.RetryFailedAfter + TimeSpan.FromMinutes(1));
        Refuse(gone, 404);
        var second = await Source().RunAsync();

        var (failedTwice, notThere) = (await Context.MatchFilms.AsNoTracking().Include(f => f.Match).FirstAsync(f => f.MatchID == again), await FilmAsync(gone));
        using (Assert.EnterMultipleScope())
        {
            Assert.That((first.FetchFailed, second.FetchFailed, second.Unavailable), Is.EqualTo((2, 1, 1)));
            Assert.That(first.Lines, Has.Some.Contains("no answer for the film's manifest (HttpRequestException)"));
            Assert.That(first.Lines, Has.Some.Contains("no status, no error message"));
            Assert.That((failedTwice.State, failedTwice.Attempts, failedTwice.Match.MatchID), Is.EqualTo((MatchFilmState.Failed, 2, again)));
            Assert.That((notThere.State, notThere.Attempts), Is.EqualTo((MatchFilmState.Unavailable, 2)));
        }
    }

    [Test]
    public async Task RunAsync_Should_DownloadNothing_When_TheManifestBreaksALimitOrNamesNoFile()
    {
        var tooMany = await AddMatchAsync(1);
        var tooLarge = await AddMatchAsync(2);
        var noSize = await AddMatchAsync(3);
        var noPrefix = await AddMatchAsync(4);
        var noData = await AddMatchAsync(5);
        var notAnAddress = await AddMatchAsync(6);
        _options.MatchesPerRun = 6;
        _options.MaxChunks = 2;
        _options.MaxFilmBytes = 10;
        Serve(tooMany, Manifest(1, 1, 1));
        Serve(tooLarge, Manifest(6, 6));
        Serve(noSize, Manifest(0));
        var withoutPrefix = Manifest(1);
        withoutPrefix.BlobStoragePathPrefix = "";
        Serve(noPrefix, withoutPrefix);
        Serve(noData, new Film { BlobStoragePathPrefix = Storage });
        var withoutPath = Manifest(1);
        withoutPath.BlobStoragePathPrefix = "not an address";
        withoutPath.CustomData.Chunks[0].FileRelativePath = null!;
        Serve(notAnAddress, withoutPath);

        var report = await Source().RunAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.FetchFailed, Is.EqualTo(6));
            Assert.That(_storage.Asked, Is.Empty);
            Assert.That((await FilmAsync(tooMany)).Error, Is.EqualTo("the film has 3 chunks, more than 2"));
            Assert.That((await FilmAsync(tooLarge)).Error, Is.EqualTo("the film is larger than 10 bytes"));
            Assert.That((await FilmAsync(noSize)).Error, Is.EqualTo("chunk 0 is 0 bytes"));
            Assert.That((await FilmAsync(noPrefix)).Error, Does.Contain("no chunks"));
            Assert.That((await FilmAsync(noData)).Error, Does.Contain("no chunks"));
            Assert.That((await FilmAsync(notAnAddress)).Error, Does.Contain("film storage"));
        }
    }

    [Test]
    public async Task RunAsync_Should_NameTheFailure_When_TheStorageDoesNotAnswer()
    {
        var matchID = await AddMatchAsync(1);
        Serve(matchID, Manifest(2));
        _storage.Serve = (_, _) => throw new HttpRequestException("connection reset");

        await Source().RunAsync();

        Assert.That((await FilmAsync(matchID)).Error, Is.EqualTo("chunk 0: HttpRequestException"));
    }

    [Test]
    public async Task RunAsync_Should_CutALongDecoderNameToWhatIsKept_When_TheDecoderNamesItselfAtLength()
    {
        var matchID = await AddMatchAsync(1);
        Serve(matchID, Manifest(1));
        _decoder.Version = new string('v', MatchFilm.MaxDecoderLength + 30);

        await Source().RunAsync();
        var again = await Source().RunAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That((await FilmAsync(matchID)).Decoder, Has.Length.EqualTo(MatchFilm.MaxDecoderLength));
            Assert.That(again.Tried, Is.Zero, "The same decoder, cut the same way: not tried again");
        }
    }

    [Test]
    public async Task Execute_Should_ReportTheRun_When_TheJobRuns()
    {
        var matchID = await AddMatchAsync(1);
        Serve(matchID, Manifest(1));
        var context = Substitute.For<IJobExecutionContext>();

        var noCourtExport = Substitute.For<ICourtRenderer>();
        noCourtExport.SubmitAsync(default!, default, default).ReturnsForAnyArgs((string?)null);
        var models = new MapCourtModelSource(Context, new MapFiles(Context, _storage, _time, Microsoft.Extensions.Logging.Abstractions.NullLogger<MapFiles>.Instance), noCourtExport, _waits, Options.Create(_options), _time, NullLogger<MapCourtModelSource>.Instance);
        // No match here has a game variant: the modes' names have nothing to ask
        var modes = new ModeInfoSource(Context, _halo, _time, NullLogger<ModeInfoSource>.Instance);
        await new MatchFilmJob(Source(), models, modeInfos: modes).Execute(context);

        var report = context.Result as JobRunReport;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(MatchFilmJob.Key.Name, Is.EqualTo("match-films"));
            Assert.That(MatchFilmJob.Definition.Key, Is.EqualTo(MatchFilmJob.Key));
            var trigger = MatchFilmJob.Definition.DefaultSchedule(TriggerBuilder.Create().ForJob(MatchFilmJob.Key), Start).Build();
            Assert.That(trigger.StartTimeUtc, Is.EqualTo(Start.AddMinutes(6)), "Its first run, a few minutes after a worker starts");
            Assert.That((report!.Result, report.Summary), Is.EqualTo((JobRunResult.Succeeded,
                "1 films saved, 0 not at Halo, 0 to try again; 1 decoded, 0 in a version the decoder doesn't read, 0 failed; 1 replays given their court, 0 maps not read")));
        }
    }

    [Test]
    public async Task RunAsync_Should_GiveEveryReplayOnAMapItsCourt_FetchingTheMapOnce()
    {
        var first = await AddMatchAsync(1);
        var second = await AddMatchAsync(2);
        Serve(first, Manifest(1));
        Serve(second, Manifest(1));

        var report = await Source().RunAsync();
        var again = await Source().RunAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That((report.Courts, report.CourtsFailed), Is.EqualTo((2, 0)));
            Assert.That(_storage.Maps, Is.EqualTo(new[] { (MapAsset, MapVersion) }), "One map, fetched once");
            Assert.That((await FilmAsync(first)).Replay!.Court, Is.EqualTo(CourtJson));
            Assert.That((await FilmAsync(second)).Replay!.Court, Is.EqualTo(CourtJson));
            Assert.That((again.Courts, again.CourtsFailed), Is.EqualTo((0, 0)), "Nothing left to give");
        }
    }

    [Test]
    public async Task RunAsync_Should_NotFetchAMapAgain_When_AnotherReplayHasItsCourt()
    {
        var first = await AddMatchAsync(1);
        Serve(first, Manifest(1));
        await Source().RunAsync();
        var later = await AddMatchAsync(0);
        Serve(later, Manifest(1));

        var report = await Source().RunAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.Courts, Is.EqualTo(1));
            Assert.That(_storage.Maps, Has.Count.EqualTo(1), "Read from the replay that has it");
            Assert.That((await FilmAsync(later)).Replay!.Court, Is.EqualTo(CourtJson));
        }
    }

    [Test]
    public async Task RunAsync_Should_LeaveTheCourtForTheNextRun_When_TheMapCannotBeFetchedOrRead()
    {
        var matchID = await AddMatchAsync(1);
        Serve(matchID, Manifest(1));
        _storage.ServeMap = () => throw new InvalidOperationException("The map's address answered 404");

        var notFetched = await Source().RunAsync();
        // Not every run: the map is left alone for a while
        var asked = _storage.MapsAsked;
        var tooSoon = await Source().RunAsync();
        var askedTooSoon = _storage.MapsAsked - asked;
        _time.Advance(_options.RetryFailedAfter + TimeSpan.FromMinutes(1));
        _storage.ServeMap = () => throw new HttpRequestException("connection reset");
        var noAnswer = await Source().RunAsync();
        _time.Advance(_options.RetryFailedAfter + TimeSpan.FromMinutes(1));
        _storage.ServeMap = () => [1];
        _decoder.Court = null;
        var notRead = await Source().RunAsync();
        // A file the decoder reads no court from may be a bad download: it is not kept, and is fetched again
        var keptAfterNotRead = await Context.MapFiles.CountAsync();
        _time.Advance(_options.RetryFailedAfter + TimeSpan.FromMinutes(1));
        _decoder.Court = new string('x', MatchReplay.MaxCourtLength + 1);
        var tooLong = await Source().RunAsync();
        _time.Advance(_options.RetryFailedAfter + TimeSpan.FromMinutes(1));
        _decoder.Court = CourtJson;
        var read = await Source().RunAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(new[] { notFetched, noAnswer, notRead, tooLong }.Select(r => (r.Courts, r.CourtsFailed)), Is.All.EqualTo((0, 1)));
            Assert.That((tooSoon.Courts, tooSoon.CourtsFailed, askedTooSoon), Is.EqualTo((0, 0, 0)));
            Assert.That((read.Courts, read.CourtsFailed), Is.EqualTo((1, 0)));
            Assert.That(keptAfterNotRead, Is.Zero);
            Assert.That(await Context.MapFiles.CountAsync(), Is.EqualTo(1), "the file a court was read from is kept");
            Assert.That((await FilmAsync(matchID)).Replay!.Court, Is.EqualTo(CourtJson));
            Assert.That(MatchFilmJob.Report(notRead).Summary, Is.EqualTo("0 replays given their court, 1 maps not read"));
            Assert.That(MatchFilmJob.Report(notRead).Result, Is.EqualTo(JobRunResult.Failed));
        }
    }

    [Test]
    public async Task RunAsync_Should_AskForNoCourt_When_TheReplayNamesNoMapOrThereIsNoDecoder()
    {
        var noMap = await AddMatchAsync(1);
        Serve(noMap, Manifest(1));
        _decoder.Result = _ => FilmDecodeResult.Decoded("""{"format":1,"map":{}}"""u8.ToArray());
        await Source().RunAsync();
        var withMap = await AddMatchAsync(0);
        Serve(withMap, Manifest(1));
        _decoder.Version = null;

        var report = await Source().RunAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_storage.Maps, Is.Empty);
            Assert.That((report.Courts, report.NoDecoder), Is.EqualTo((0, true)));
        }
    }

    [Test]
    public async Task RunAsync_Should_DoNothing_When_TheJobIsTurnedOff()
    {
        var matchID = await AddMatchAsync(1);
        Serve(matchID, Manifest(1));
        _options.Enabled = false;

        var report = await Source().RunAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.Disabled, Is.True);
            Assert.That(await Context.MatchFilms.AnyAsync(), Is.False);
            await _halo.DidNotReceiveWithAnyArgs().HIUGCDiscoverySpectateByMatchId(default!);
        }
    }

    [Test]
    public void Report_Should_SayWhatTheRunDid_When_ItFetchedAndDecoded()
    {
        var worked = MatchFilmJob.Report(new MatchFilmsReport { Fetched = 3, Saved = 1, Unavailable = 1, FetchFailed = 1, Tried = 2, Decoded = 1, Unsupported = 1, Lines = { "m1: no answer" } });
        var allFailed = MatchFilmJob.Report(new MatchFilmsReport { Fetched = 1, FetchFailed = 1 });
        var idle = MatchFilmJob.Report(new MatchFilmsReport());
        var noDecoder = MatchFilmJob.Report(new MatchFilmsReport { NoDecoder = true });
        var savedNoDecoder = MatchFilmJob.Report(new MatchFilmsReport { Fetched = 1, Saved = 1, NoDecoder = true, Throttled = true });
        var waiting = MatchFilmJob.Report(new MatchFilmsReport { Throttled = true });
        var off = MatchFilmJob.Report(new MatchFilmsReport { Disabled = true });
        var onlyDecoded = MatchFilmJob.Report(new MatchFilmsReport { Tried = 1, DecodeFailed = 1, Lines = { "m2: exit code 1" } });

        using (Assert.EnterMultipleScope())
        {
            Assert.That((worked.Result, worked.Summary), Is.EqualTo((JobRunResult.Succeeded,
                "1 films saved, 1 not at Halo, 1 to try again; 1 decoded, 1 in a version the decoder doesn't read, 0 failed. m1: no answer")));
            Assert.That(allFailed.Result, Is.EqualTo(JobRunResult.Failed));
            Assert.That((idle.Result, idle.Summary), Is.EqualTo((JobRunResult.Skipped, "Every league match has its film and replay")));
            Assert.That(noDecoder.Summary, Does.Contain("the decoder isn't installed"));
            Assert.That((savedNoDecoder.Result, savedNoDecoder.Summary), Is.EqualTo((JobRunResult.Succeeded,
                "1 films saved, 0 not at Halo, 0 to try again; the decoder isn't installed; Halo said to wait")));
            Assert.That((waiting.Result, waiting.Summary), Is.EqualTo((JobRunResult.Succeeded, "Halo said to wait; the films wait")));
            Assert.That((off.Result, off.Summary), Is.EqualTo((JobRunResult.Skipped, "The film job is turned off (MatchFilms:Enabled)")));
            Assert.That((onlyDecoded.Result, onlyDecoded.Summary), Is.EqualTo((JobRunResult.Failed,
                "0 decoded, 0 in a version the decoder doesn't read, 1 failed. m2: exit code 1")));
        }
    }

    [Test]
    public void Describe_Should_ReadTheFormatAndMap_When_TheFileIsAReplay()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(MatchFilmSource.Describe(Replay), Is.EqualTo((1, (Guid?)MapAsset, (Guid?)MapVersion)));
            Assert.That(MatchFilmSource.Describe("""{"format":3}"""u8.ToArray()), Is.EqualTo((3, (Guid?)null, (Guid?)null)));
            Assert.That(MatchFilmSource.Describe("""{"format":3,"map":{"asset_id":"nope"}}"""u8.ToArray()), Is.EqualTo((3, (Guid?)null, (Guid?)null)));
            Assert.That(MatchFilmSource.Describe("""{"format":3,"map":7}"""u8.ToArray()), Is.EqualTo((3, (Guid?)null, (Guid?)null)));
            Assert.That(MatchFilmSource.Describe("""{"lives":[]}"""u8.ToArray()), Is.Null, "No format: not a replay");
            Assert.That(MatchFilmSource.Describe("[1]"u8.ToArray()), Is.Null);
            Assert.That(MatchFilmSource.Describe("not json"u8.ToArray()), Is.Null);
        }
    }

    private static byte[] Decompress(byte[] content)
    {
        using var output = new MemoryStream();
        using (var brotli = new BrotliStream(new MemoryStream(content), CompressionMode.Decompress))
            brotli.CopyTo(output);
        return output.ToArray();
    }

    // ---- The chunk downloader ----

    private sealed class Server(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public List<Uri> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request.RequestUri!);
            return Task.FromResult(answer(request));
        }
    }

    private static readonly Uri Chunk = new(Storage + "filmChunk0");

    private static HttpResponseMessage Bytes(int count) => new(HttpStatusCode.OK) { Content = new ByteArrayContent(new byte[count]) };

    /// <summary>A body of <paramref name="count"/> bytes with no Content-Length, as a chunked response has.</summary>
    private static HttpResponseMessage Unsized(int count)
    {
        var content = new StreamContent(new MemoryStream(new byte[count]));
        content.Headers.ContentLength = null;
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
    }

    [Test]
    public async Task DownloadAsync_Should_GiveTheChunk_When_ItIsTheManifestsSize()
    {
        var server = new Server(_ => Bytes(5));
        var client = new HttpClient(server);
        FilmChunkDownloader.Configure(client);

        var bytes = await new FilmChunkDownloader(client).DownloadAsync(Chunk, 5, CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(bytes, Has.Length.EqualTo(5));
            Assert.That(server.Requests, Is.EqualTo(new[] { Chunk }));
            Assert.That(client.DefaultRequestHeaders.UserAgent.ToString(), Does.StartWith("GrifballWebApp/"));
        }
    }

    [Test]
    public void DownloadAsync_Should_Throw_When_TheChunkIsNotTheManifestsSize()
    {
        var downloader = (Func<HttpRequestMessage, HttpResponseMessage> answer) => new FilmChunkDownloader(new HttpClient(new Server(answer)));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(() => downloader(_ => Bytes(4)).DownloadAsync(Chunk, 5, CancellationToken.None),
                Throws.InvalidOperationException.With.Message.Contains("4 bytes, not the manifest's 5"));
            Assert.That(() => downloader(_ => Unsized(4)).DownloadAsync(Chunk, 5, CancellationToken.None),
                Throws.InvalidOperationException.With.Message.Contains("cut short at 4 of 5"));
            Assert.That(() => downloader(_ => Unsized(6)).DownloadAsync(Chunk, 5, CancellationToken.None),
                Throws.InvalidOperationException.With.Message.Contains("larger than the manifest's 5"));
            Assert.That(() => downloader(_ => new HttpResponseMessage(HttpStatusCode.NotFound)).DownloadAsync(Chunk, 5, CancellationToken.None),
                Throws.InvalidOperationException.With.Message.Contains("answered 404"));
        }
    }

    [TestCase("https://example.com/ugcstorage/film/a/b/filmChunk0")]
    [TestCase("http://blobs-infiniteugc.svc.halowaypoint.com/ugcstorage/film/a/b/filmChunk0")]
    [TestCase("https://blobs-infiniteugc.svc.halowaypoint.com:8443/ugcstorage/film/a/b/filmChunk0")]
    [TestCase("https://blobs-infiniteugc.svc.halowaypoint.com/ugcstorage/map/a/b/map.mvar")]
    [TestCase("https://blobs-infiniteugc.svc.halowaypoint.com/ugcstorage/film/a/b/filmChunk0?sig=1")]
    [TestCase("https://user@blobs-infiniteugc.svc.halowaypoint.com/ugcstorage/film/a/b/filmChunk0")]
    public void DownloadAsync_Should_AskNothing_When_TheAddressIsNotHalosFilmStorage(string url)
    {
        var server = new Server(_ => Bytes(5));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(() => new FilmChunkDownloader(new HttpClient(server)).DownloadAsync(new Uri(url), 5, CancellationToken.None),
                Throws.InvalidOperationException.With.Message.Contains("film storage"));
            Assert.That(server.Requests, Is.Empty);
        }
    }

    /// <summary>A body that never comes: the headers are answered, then nothing.</summary>
    private sealed class Stalled : HttpContent
    {
        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) => Task.Delay(Timeout.Infinite);

        protected override Task<Stream> CreateContentReadStreamAsync(CancellationToken cancellationToken) => Task.FromResult<Stream>(new Never());

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }

        private sealed class Never : MemoryStream
        {
            public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
                return 0;
            }
        }
    }

    [Test]
    public void Downloads_Should_GiveUp_When_TheBodyStallsAfterTheHeaders()
    {
        var downloader = new FilmChunkDownloader(new HttpClient(new Server(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new Stalled() }))
        {
            Timeout = TimeSpan.FromMilliseconds(200),
        });

        using (Assert.EnterMultipleScope())
        {
            Assert.That(() => downloader.DownloadAsync(Chunk, 5, CancellationToken.None), Throws.InstanceOf<OperationCanceledException>());
            Assert.That(() => downloader.DownloadMapAsync(MapAsset, MapVersion, 100, CancellationToken.None), Throws.InstanceOf<OperationCanceledException>());
        }
    }

    [TestCase(9, 9, 9, TestName = "DownloadMapAsync_Should_GiveTheWholeMap_When_ItIsAsLargeAsItSaid")]
    [TestCase(9, 12, 9, TestName = "DownloadMapAsync_Should_GiveWhatCame_When_ItIsSmallerThanItSaid")]
    [TestCase(9, 0, 9, TestName = "DownloadMapAsync_Should_GiveWhatCame_When_ItSaidNothingOfItsSize")]
    public async Task DownloadMapAsync_Should_GiveTheBytesThatCame_WhateverSizeItAnnounced(int sent, int announced, int expected)
    {
        var body = Enumerable.Range(0, sent).Select(i => (byte)(i + 1)).ToArray();
        var server = new Server(_ =>
        {
            var content = new StreamContent(new MemoryStream(body));
            content.Headers.ContentLength = announced == 0 ? null : announced;
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
        });

        var bytes = await new FilmChunkDownloader(new HttpClient(server)).DownloadMapAsync(MapAsset, MapVersion, 100, CancellationToken.None);

        Assert.That(bytes, Is.EqualTo(body).And.Length.EqualTo(expected));
    }

    [Test]
    public async Task DownloadMapAsync_Should_GiveTheMapFile_FromTheAddressItsIDsMake()
    {
        var server = new Server(_ => Unsized(9));

        var bytes = await new FilmChunkDownloader(new HttpClient(server)).DownloadMapAsync(MapAsset, MapVersion, 100, CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(bytes, Has.Length.EqualTo(9));
            Assert.That(server.Requests.Single().AbsoluteUri,
                Is.EqualTo($"https://blobs-infiniteugc.svc.halowaypoint.com/ugcstorage/map/{MapAsset}/{MapVersion}/map.mvar"));
        }
    }

    [Test]
    public void DownloadMapAsync_Should_Throw_When_ThereIsNoMapFileOrItIsTooLarge()
    {
        var downloader = (Func<HttpRequestMessage, HttpResponseMessage> answer) => new FilmChunkDownloader(new HttpClient(new Server(answer)));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(() => downloader(_ => new HttpResponseMessage(HttpStatusCode.NotFound)).DownloadMapAsync(MapAsset, MapVersion, 100, CancellationToken.None),
                Throws.InvalidOperationException.With.Message.Contains("answered 404"));
            Assert.That(() => downloader(_ => Bytes(101)).DownloadMapAsync(MapAsset, MapVersion, 100, CancellationToken.None),
                Throws.InvalidOperationException.With.Message.Contains("larger than 100 bytes"));
            Assert.That(() => downloader(_ => Unsized(101)).DownloadMapAsync(MapAsset, MapVersion, 100, CancellationToken.None),
                Throws.InvalidOperationException.With.Message.Contains("larger than 100 bytes"));
            Assert.That(() => downloader(_ => Unsized(0)).DownloadMapAsync(MapAsset, MapVersion, 100, CancellationToken.None),
                Throws.InvalidOperationException.With.Message.Contains("empty"));
        }
    }

    [Test]
    public async Task DownloadLightProbesAsync_Should_GiveTheFileBesideTheMaps_AndNothing_When_TheMapHasNone()
    {
        var server = new Server(_ => Unsized(9));

        var bytes = await new FilmChunkDownloader(new HttpClient(server)).DownloadLightProbesAsync(MapAsset, MapVersion, 100, CancellationToken.None);
        var none = await new FilmChunkDownloader(new HttpClient(new Server(_ => new HttpResponseMessage(HttpStatusCode.NotFound)))).DownloadLightProbesAsync(MapAsset, MapVersion, 100, CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(bytes, Has.Length.EqualTo(9));
            Assert.That(server.Requests.Single().AbsoluteUri,
                Is.EqualTo($"https://blobs-infiniteugc.svc.halowaypoint.com/ugcstorage/map/{MapAsset}/{MapVersion}/lightprobes.blob"));
            Assert.That(none, Is.Null);
            Assert.That(() => new FilmChunkDownloader(new HttpClient(new Server(_ => Bytes(101)))).DownloadLightProbesAsync(MapAsset, MapVersion, 100, CancellationToken.None),
                Throws.InvalidOperationException.With.Message.EqualTo("The light probe file is larger than 100 bytes"));
            Assert.That(() => new FilmChunkDownloader(new HttpClient(new Server(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)))).DownloadLightProbesAsync(MapAsset, MapVersion, 100, CancellationToken.None),
                Throws.InvalidOperationException.With.Message.EqualTo("The light probe's address answered 503"));
        }
    }

    // ---- The decoder process ----

    /// <summary>A stand-in for film-replay: a shell script that answers --version and writes <paramref name="decode"/>'s output.</summary>
    private static string Script(string decode)
    {
        var path = Path.Combine(Path.GetTempPath(), $"grif-fake-decoder-{Guid.NewGuid():N}.sh");
        File.WriteAllText(path, $"#!/bin/sh\nif [ \"$1\" = \"--version\" ]; then echo 'film-replay 9.9.9 (filmshell test)'; exit 0; fi\n{decode}\n");
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return path;
    }

    private static ProcessFilmDecoder Process(string path, TimeSpan? timeout = null) =>
        new(Options.Create(new MatchFilmsOptions { DecoderPath = path, DecodeTimeout = timeout ?? TimeSpan.FromSeconds(30) }), NullLogger<ProcessFilmDecoder>.Instance);

    private static readonly (int Index, byte[] Content)[] TwoChunks = [(0, [1, 2, 3]), (1, [4, 5])];

    [Test]
    public async Task ProcessDecoder_Should_GiveTheReplayTheDecoderWrote_When_ItReadsTheChunkFiles()
    {
        Assume.That(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), "The stand-in decoder is a shell script");
        // $2 is the film folder and $4 the replay file: the replay lists the chunk files with their sizes
        var script = Script("""for f in "$2"/filmChunk*; do printf '%s=%s;' "$(basename "$f")" "$(wc -c < "$f" | tr -d ' ')"; done > "$4" """);
        try
        {
            var decoder = Process(script);

            var version = await decoder.VersionAsync(CancellationToken.None);
            var result = await decoder.DecodeAsync(TwoChunks.ToAsyncEnumerable(), CancellationToken.None);

            using (Assert.EnterMultipleScope())
            {
                Assert.That(version, Is.EqualTo("film-replay 9.9.9 (filmshell test)"));
                Assert.That((result.Unsupported, result.Error), Is.EqualTo((false, (string?)null)));
                Assert.That(Encoding.UTF8.GetString(result.Replay!), Is.EqualTo("filmChunk0=3;filmChunk1=2;"));
            }
        }
        finally
        {
            File.Delete(script);
        }
    }

    [Test]
    public async Task ProcessDecoder_Should_SayWhy_When_TheDecoderCannotMakeAReplay()
    {
        Assume.That(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), "The stand-in decoder is a shell script");
        var unsupported = Script("exit 2");
        var failing = Script("echo 'error: no ticks' >&2; exit 1");
        var silent = Script("exit 0");
        var quietFailure = Script("exit 3");
        var slow = Script("sleep 30");
        try
        {
            var notRead = await Process(unsupported).DecodeAsync(TwoChunks.ToAsyncEnumerable(), CancellationToken.None);
            var failed = await Process(failing).DecodeAsync(TwoChunks.ToAsyncEnumerable(), CancellationToken.None);
            var nothing = await Process(silent).DecodeAsync(TwoChunks.ToAsyncEnumerable(), CancellationToken.None);
            var quiet = await Process(quietFailure).DecodeAsync(TwoChunks.ToAsyncEnumerable(), CancellationToken.None);
            var timedOut = await Process(slow, TimeSpan.FromMilliseconds(300)).DecodeAsync(TwoChunks.ToAsyncEnumerable(), CancellationToken.None);

            using (Assert.EnterMultipleScope())
            {
                Assert.That((notRead.Unsupported, notRead.Replay), Is.EqualTo((true, (byte[]?)null)));
                Assert.That(failed.Error, Is.EqualTo("exit code 1: error: no ticks"));
                Assert.That(nothing.Error, Is.EqualTo("the decoder wrote no replay"));
                Assert.That(quiet.Error, Is.EqualTo("exit code 3: no message"));
                Assert.That(timedOut.Error, Does.StartWith("the decoder took longer than"));
            }
        }
        finally
        {
            foreach (var script in new[] { unsupported, failing, silent, quietFailure, slow })
                File.Delete(script);
        }
    }

    [Test]
    public async Task ProcessDecoder_Should_HaveNoVersion_When_TheDecoderIsNotInstalledOrDoesNotAnswer()
    {
        var log = new Microsoft.Extensions.Logging.Testing.FakeLogger<ProcessFilmDecoder>();
        var missing = new ProcessFilmDecoder(Options.Create(new MatchFilmsOptions { DecoderPath = Path.Combine(Path.GetTempPath(), $"no-such-decoder-{Guid.NewGuid():N}") }), log);

        var version = await missing.VersionAsync(CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(version, Is.Null);
            Assert.That(log.Collector.GetSnapshot().Select(r => r.Level), Is.EqualTo(new[] { Microsoft.Extensions.Logging.LogLevel.Debug }));
        }
    }

    [Test]
    public async Task ProcessDecoder_Should_GiveTheCourtTheDecoderWrote_OrNoneWhenItCannot()
    {
        Assume.That(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), "The stand-in decoder is a shell script");
        // $1 is "court", $2 the map file and $4 the court file: the court says how large the map file was
        var reading = Script("""[ "$1" = court ] && printf '{"bytes":%s}' "$(wc -c < "$2" | tr -d ' ')" > "$4" """);
        var failing = Script("echo 'error: not a map variant' >&2; exit 1");
        var slow = Script("sleep 30");
        try
        {
            var court = await Process(reading).CourtAsync([1, 2, 3, 4], CancellationToken.None);
            var none = await Process(failing).CourtAsync([1], CancellationToken.None);
            var timedOut = await Process(slow, TimeSpan.FromMilliseconds(300)).CourtAsync([1], CancellationToken.None);

            using (Assert.EnterMultipleScope())
            {
                Assert.That(court, Is.EqualTo("""{"bytes":4}"""));
                Assert.That(none, Is.Null);
                Assert.That(timedOut, Is.Null);
            }
        }
        finally
        {
            foreach (var script in new[] { reading, failing, slow })
                File.Delete(script);
        }
    }

    [Test]
    public async Task ProcessDecoder_Should_StillGiveTheReplay_When_ItsFolderCannotBeRemoved()
    {
        Assume.That(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), "The stand-in decoder is a shell script");
        // The decoder leaves a folder nobody may open beside the film: removing the work folder then fails
        var marker = Path.Combine(Path.GetTempPath(), $"grif-locked-{Guid.NewGuid():N}.txt");
        var script = Script($$"""echo ok > "$4"; mkdir "$2/../locked"; echo x > "$2/../locked/file"; chmod 000 "$2/../locked"; dirname "$2" > "{{marker}}" """);
        var log = new Microsoft.Extensions.Logging.Testing.FakeLogger<ProcessFilmDecoder>();
        try
        {
            var decoder = new ProcessFilmDecoder(Options.Create(new MatchFilmsOptions { DecoderPath = script }), log);

            var result = await decoder.DecodeAsync(TwoChunks.ToAsyncEnumerable(), CancellationToken.None);

            using (Assert.EnterMultipleScope())
            {
                Assert.That(Encoding.UTF8.GetString(result.Replay!).Trim(), Is.EqualTo("ok"));
                // root may open any folder, so there the removal works
                if (Environment.UserName != "root")
                    Assert.That(log.Collector.GetSnapshot().Select(r => r.Level), Is.EqualTo(new[] { Microsoft.Extensions.Logging.LogLevel.Warning }));
            }
        }
        finally
        {
            File.Delete(script);
            if (File.Exists(marker))
            {
                var folder = (await File.ReadAllTextAsync(marker)).Trim();
                File.Delete(marker);
                var locked = Path.Combine(folder, "locked");
                if (Directory.Exists(locked) && !OperatingSystem.IsWindows())
                    File.SetUnixFileMode(locked, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                if (Directory.Exists(folder))
                    Directory.Delete(folder, recursive: true);
            }
        }
    }

    [Test]
    public async Task ProcessDecoder_Should_HaveNoVersion_When_TheFileIsNotTheDecoder()
    {
        Assume.That(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), "The stand-in decoder is a shell script");
        var script = Path.Combine(Path.GetTempPath(), $"grif-not-a-decoder-{Guid.NewGuid():N}.sh");
        await File.WriteAllTextAsync(script, "#!/bin/sh\nexit 1\n");
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(script, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        try
        {
            Assert.That(await Process(script).VersionAsync(CancellationToken.None), Is.Null);
        }
        finally
        {
            File.Delete(script);
        }
    }
}
