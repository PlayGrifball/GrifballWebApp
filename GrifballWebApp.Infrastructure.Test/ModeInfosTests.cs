using GrifballWebApp.Domain.Halo;
using GrifballWebApp.Infrastructure.HaloInfinite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Surprenant.Grunt.Core;
using Surprenant.Grunt.Models;
using HaloMode = Surprenant.Grunt.Models.HaloInfinite.UGCGameVariant;
using Match = GrifballWebApp.Domain.Halo.Match;

namespace GrifballWebApp.Infrastructure.Test;

/// <summary>
/// The game modes' names: Halo's UGC discovery (a substitute here) asked about each mode version a match was played in,
/// once, and again when the read is old or failed; over a temp-file SQLite database.
/// </summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class ModeInfosTests : SqliteContextFixture
{
    private static readonly DateTimeOffset Start = new(2026, 12, 23, 7, 0, 0, TimeSpan.Zero);
    private static readonly Guid Asset = Guid.Parse("6549a548-a83f-4b99-ae38-6c7ae04a1723");
    private static readonly Guid Version = Guid.Parse("5b0cda1a-0000-4000-8000-000000000002");

    private readonly IHaloInfiniteClient _halo = Substitute.For<IHaloInfiniteClient>();
    private readonly FakeTimeProvider _time = new(Start);

    private ModeInfoSource Source() => new(Context, _halo, _time, NullLogger<ModeInfoSource>.Instance);

    private async Task AddMatchAsync(Guid? asset, Guid? version)
    {
        var match = Match.Seed(Guid.NewGuid(), startTime: Start.UtcDateTime.AddDays(-1), duration: TimeSpan.FromMinutes(10));
        if (asset is { } a && version is { } v)
            match.GiveGameVariant(a, v);
        Context.Matches.Add(match);
        await Context.SaveChangesAsync();
        Context.ChangeTracker.Clear();
    }

    private static HaloApiResultContainer<HaloMode, HaloApiErrorContainer> Found(Guid version) =>
        new(new HaloMode { AssetId = Asset, VersionId = version, PublicName = "AGLA | Octane Grifball", Description = "Competitive", Contributors = ["xuid(7)"] }, null!);

    [Test]
    public async Task RunAsync_Should_ReadEachModeVersionOnce_When_MatchesWerePlayedInIt()
    {
        await AddMatchAsync(Asset, Version);
        await AddMatchAsync(Asset, Version);
        await AddMatchAsync(null, null);
        _halo.HIUGCDiscoveryGetUgcGameVariant(Asset.ToString(), Version.ToString()).Returns(Found(Version));
        _halo.HIUGCDiscoveryGetUgcGameVariantWithoutVersion(Asset.ToString()).Returns(Found(Version));

        var report = await Source().RunAsync();
        var again = await Source().RunAsync();

        var info = await Context.ModeInfos.AsNoTracking().SingleAsync();
        using (Assert.EnterMultipleScope())
        {
            Assert.That((report.Read, report.Failed, again.Read), Is.EqualTo((1, 0, 0)));
            Assert.That((info.Name, info.Author, info.IsLatest), Is.EqualTo(("AGLA | Octane Grifball", "xuid(7)", (bool?)true)));
            Assert.That(info.WaypointUrl, Is.EqualTo(ModeInfo.WaypointPage + Asset.ToString("D")));
        }
    }

    [Test]
    public async Task RunAsync_Should_KeepAModeItsAuthorTookDown_Unread()
    {
        // Halo has no such mode any more (404): kept unread, so the site says it is not published, and asked again later
        await AddMatchAsync(Asset, Version);
        _halo.HIUGCDiscoveryGetUgcGameVariant(Asset.ToString(), Version.ToString())
            .Returns(new HaloApiResultContainer<HaloMode, HaloApiErrorContainer>(null!, new HaloApiErrorContainer { Code = 404, Message = "{}" }));

        var report = await Source().RunAsync();

        var info = await Context.ModeInfos.AsNoTracking().SingleAsync();
        using (Assert.EnterMultipleScope())
        {
            Assert.That((report.Read, report.Failed), Is.EqualTo((0, 1)));
            Assert.That(info.Name, Is.Null);
            Assert.That(info.Error, Does.StartWith("the game mode service answered 404"));
        }
    }

    [Test]
    public async Task RunAsync_Should_StopTheRun_When_TheHaloClientCannotAskTheService()
    {
        await AddMatchAsync(Asset, Version);
        _halo.HIUGCDiscoveryGetUgcGameVariant(Asset.ToString(), Version.ToString()).ThrowsAsync(new NotSupportedException("not exposed"));

        var report = await Source().RunAsync();

        Assert.That((report.Throttled, await Context.ModeInfos.CountAsync()), Is.EqualTo((true, 0)));
    }

    [Test]
    public async Task RunAsync_Should_AskAgainAfterTheRetry_When_TheServiceStillNamesNoMode()
    {
        // No answer at all, then an answer with no name: unread both times, the second on the row the first made
        await AddMatchAsync(Asset, Version);
        _halo.HIUGCDiscoveryGetUgcGameVariant(Asset.ToString(), Version.ToString())
            .Returns(new HaloApiResultContainer<HaloMode, HaloApiErrorContainer>(null!, null!),
                new HaloApiResultContainer<HaloMode, HaloApiErrorContainer>(new HaloMode { AssetId = Asset, VersionId = Version, PublicName = " " }, null!));

        var first = await Source().RunAsync();
        var firstError = (await Context.ModeInfos.AsNoTracking().SingleAsync()).Error;
        var tooSoon = await Source().RunAsync();
        _time.Advance(ModeInfoSource.RetryAfter);
        var second = await Source().RunAsync();

        var info = await Context.ModeInfos.AsNoTracking().SingleAsync();
        using (Assert.EnterMultipleScope())
        {
            Assert.That((first.Failed, tooSoon.Failed, second.Failed), Is.EqualTo((1, 0, 1)));
            Assert.That(firstError, Does.StartWith("the game mode service answered nothing"));
            Assert.That((info.Name, info.Error), Is.EqualTo(((string?)null, (string?)"the game mode service named no game mode")));
        }
    }

    [Test]
    public async Task RunAsync_Should_StopTheRun_KeepingNothing_When_HaloSaysToWaitForTheLatestVersion()
    {
        await AddMatchAsync(Asset, Version);
        _halo.HIUGCDiscoveryGetUgcGameVariant(Asset.ToString(), Version.ToString()).Returns(Found(Version));
        _halo.HIUGCDiscoveryGetUgcGameVariantWithoutVersion(Asset.ToString())
            .Returns(new HaloApiResultContainer<HaloMode, HaloApiErrorContainer>(null!, new HaloApiErrorContainer { Code = 429, Message = "{}" }));

        var report = await Source().RunAsync();

        Assert.That((report.Throttled, report.Read, await Context.ModeInfos.CountAsync()), Is.EqualTo((true, 0, 0)));
    }

    [Test]
    public void Report_Should_SayWhatTheRunReadOfTheGameModes_AfterTheMaps()
    {
        var maps = new UgcInfosReport { Read = 1 };
        var modes = new UgcInfosReport { Read = 2, Failed = 1, Throttled = true };

        var both = MatchFilmJob.Report(new MatchFilmsReport(), null, maps, modes);
        var none = MatchFilmJob.Report(new MatchFilmsReport(), null, new UgcInfosReport(), new UgcInfosReport());

        using (Assert.EnterMultipleScope())
        {
            Assert.That(both.Summary, Does.EndWith("map names: 1 read, 0 not found; game mode names: 2 read, 1 not found (Halo said to wait)"));
            Assert.That(none.Summary, Does.Not.Contain("names"));
        }
    }
}
