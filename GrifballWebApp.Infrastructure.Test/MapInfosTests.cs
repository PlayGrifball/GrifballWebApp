using GrifballWebApp.Domain.Halo;
using GrifballWebApp.Infrastructure.HaloInfinite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Surprenant.Grunt.Core;
using Surprenant.Grunt.Models;
using HaloMap = Surprenant.Grunt.Models.HaloInfinite.Map;
using Match = GrifballWebApp.Domain.Halo.Match;

namespace GrifballWebApp.Infrastructure.Test;

/// <summary>
/// The maps' names: Halo's map service (a substitute here) asked about each map version a replay was played on, once,
/// and again when the read is old or failed; over a temp-file SQLite database.
/// </summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class MapInfosTests : SqliteContextFixture
{
    private static readonly DateTimeOffset Start = new(2026, 12, 22, 20, 0, 0, TimeSpan.Zero);
    private static readonly Guid Asset = Guid.Parse("b529f70d-0989-4d74-b688-baf51ca20f60");
    private static readonly Guid Version = Guid.Parse("f991948d-cf1e-4288-8ae7-7f3e64c88b74");
    private static readonly Guid Newer = Guid.Parse("5b0cda1a-0000-4000-8000-000000000001");

    private readonly IHaloInfiniteClient _halo = Substitute.For<IHaloInfiniteClient>();
    private readonly FakeTimeProvider _time = new(Start);

    private MapInfoSource Source() => new(Context, _halo, _time, NullLogger<MapInfoSource>.Instance);

    private async Task AddReplayAsync(Guid? asset, Guid? version)
    {
        var match = Match.Seed(Guid.NewGuid(), startTime: Start.UtcDateTime.AddDays(-1), duration: TimeSpan.FromMinutes(10));
        match.AddTeam(0, 5, Outcomes.Won);
        Context.Matches.Add(match);
        var film = MatchFilm.Save(match.MatchID, Start.UtcDateTime, new FilmFacts(41, 0, 600_000), [new FilmChunk(0, 1, [1])]);
        film.Decode(Start.UtcDateTime, "film-replay 0.2.0", 1, [9], 10, asset, version);
        Context.MatchFilms.Add(film);
        await Context.SaveChangesAsync();
        Context.ChangeTracker.Clear();
    }

    private static HaloApiResultContainer<HaloMap, HaloApiErrorContainer> Found(Guid version, string name = "Grifball Court", string? author = "xuid(2533274800000001)") =>
        new(new HaloMap { AssetId = Asset, VersionId = version, PublicName = name, Description = "A court", Contributors = author is null ? [] : [author] }, null!);

    private static HaloApiResultContainer<HaloMap, HaloApiErrorContainer> Error(int code) =>
        new(null!, new HaloApiErrorContainer { Code = code, Message = "{}" });

    private void Answer(HaloApiResultContainer<HaloMap, HaloApiErrorContainer> version, HaloApiResultContainer<HaloMap, HaloApiErrorContainer>? latest = null)
    {
        _halo.HIUGCDiscoveryGetMap(Asset.ToString(), Version.ToString()).Returns(version);
        _halo.HIUGCDiscoveryGetMapWithoutVersion(Asset.ToString()).Returns(latest ?? Found(Newer));
    }

    private Task<MapInfo> InfoAsync() => Context.MapInfos.AsNoTracking().SingleAsync();

    [Test]
    public async Task RunAsync_Should_ReadAMapOnce_When_ReplaysWereOnIt()
    {
        await AddReplayAsync(Asset, Version);
        await AddReplayAsync(Asset, Version);
        await AddReplayAsync(null, null);
        Answer(Found(Version));

        var report = await Source().RunAsync();
        var again = await Source().RunAsync();

        var info = await InfoAsync();
        using (Assert.EnterMultipleScope())
        {
            Assert.That((report.Read, report.Failed, report.Throttled), Is.EqualTo((1, 0, false)));
            Assert.That((again.Read, again.Failed), Is.EqualTo((0, 0)), "Read today: not asked again");
            Assert.That((info.Name, info.Description, info.Author), Is.EqualTo(("Grifball Court", "A court", "xuid(2533274800000001)")));
            Assert.That(info.AuthorXuid, Is.EqualTo(2533274800000001L));
            Assert.That((info.LatestVersionID, info.IsLatest), Is.EqualTo(((Guid?)Newer, (bool?)false)), "An older version than the map's latest");
            Assert.That(info.WaypointUrl, Is.EqualTo("https://www.halowaypoint.com/halo-infinite/ugc/browse/maps/b529f70d-0989-4d74-b688-baf51ca20f60"));
            Assert.That(info.ThumbnailUrl, Does.EndWith("/b529f70d-0989-4d74-b688-baf51ca20f60/f991948d-cf1e-4288-8ae7-7f3e64c88b74/images/thumbnail.jpg"));
        }
        await _halo.Received(1).HIUGCDiscoveryGetMap(Asset.ToString(), Version.ToString());
    }

    [Test]
    public async Task RunAsync_Should_ReadItAgain_When_TheReadIsADayOld()
    {
        await AddReplayAsync(Asset, Version);
        Answer(Found(Version), Found(Version));
        await Source().RunAsync();

        _time.Advance(MapInfoSource.StaleAfter);
        Answer(Found(Version, name: "Grifball Court v2"), Found(Newer));
        var report = await Source().RunAsync();

        var info = await InfoAsync();
        Assert.That((report.Read, info.Name, info.IsLatest), Is.EqualTo((1, "Grifball Court v2", (bool?)false)));
    }

    [Test]
    public async Task RunAsync_Should_KeepAFailedOne_AndAskAgainOnlyOnceItsRetryIsDue()
    {
        await AddReplayAsync(Asset, Version);
        Answer(Error(404));

        var failed = await Source().RunAsync();
        var info = await InfoAsync();
        var early = await Source().RunAsync();
        _time.Advance(MapInfoSource.RetryAfter);
        Answer(Found(Version));
        var later = await Source().RunAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That((failed.Read, failed.Failed), Is.EqualTo((0, 1)));
            Assert.That(info.Name, Is.Null);
            Assert.That(info.Error, Does.StartWith("the map service answered 404"));
            Assert.That(early.Failed + early.Read, Is.Zero, "Not asked again before its retry");
            Assert.That((later.Read, (await InfoAsync()).Name), Is.EqualTo((1, "Grifball Court")));
        }
    }

    [Test]
    public async Task RunAsync_Should_StopTheRun_When_HaloSaysToWait()
    {
        await AddReplayAsync(Asset, Version);
        Answer(Error(429));

        var report = await Source().RunAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That((report.Read, report.Failed, report.Throttled), Is.EqualTo((0, 0, true)));
            Assert.That(await Context.MapInfos.CountAsync(), Is.Zero, "Nothing kept: asked again next run");
        }
    }

    [Test]
    public async Task RunAsync_Should_StopTheRun_AndKeepNothing_When_TheHaloClientCannotAskTheMapService()
    {
        // The Halo gateway answers only what it exposes: a client that cannot make the call at all is asked again next run
        await AddReplayAsync(Asset, Version);
        _halo.HIUGCDiscoveryGetMap(Asset.ToString(), Version.ToString()).ThrowsAsync(new NotSupportedException("not exposed by the Halo gateway"));

        var report = await Source().RunAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That((report.Read, report.Failed, report.Throttled), Is.EqualTo((0, 0, true)));
            Assert.That(await Context.MapInfos.CountAsync(), Is.Zero);
        }
    }

    [Test]
    public async Task RunAsync_Should_FailIt_When_TheServiceGivesNoNameOrCannotBeReached()
    {
        await AddReplayAsync(Asset, Version);
        _halo.HIUGCDiscoveryGetMap(Asset.ToString(), Version.ToString()).ThrowsAsync(new HttpRequestException("no route"));

        var report = await Source().RunAsync();

        var info = await InfoAsync();
        Assert.That((report.Failed, info.Error, info.Name), Is.EqualTo((1, "no answer from the map service (HttpRequestException)", (string?)null)));
    }

    [Test]
    public async Task RunAsync_Should_LeaveTheLatestUnknown_When_TheServiceDoesNotSayIt()
    {
        await AddReplayAsync(Asset, Version);
        Answer(Found(Version, author: null), Error(500));

        await Source().RunAsync();

        var info = await InfoAsync();
        Assert.That((info.LatestVersionID, info.IsLatest, info.Author, info.AuthorXuid), Is.EqualTo(((Guid?)null, (bool?)null, (string?)null, (long?)null)));
    }
}
