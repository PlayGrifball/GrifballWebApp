using System.Net;
using System.Text;
using GrifballWebApp.Domain.Archive;
using GrifballWebApp.Infrastructure;
using GrifballWebApp.Historical.Sources;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using GrifballWebApp.Infrastructure.Excel;

namespace GrifballWebApp.Historical.Test;

/// <summary>Answers each request from the test (never the network) and records what was asked.</summary>
internal sealed class HistoricalSourcesFakeHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
{
    public List<string> Requests { get; } = [];

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        lock (Requests)
            Requests.Add(request.RequestUri!.ToString());
        var response = respond(request);
        response.RequestMessage ??= request;
        return Task.FromResult(response);
    }

    public static HttpResponseMessage Ok(byte[] content, string type)
    {
        var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(content) };
        if (type.Length > 0)
            response.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(type);
        return response;
    }

    public static HttpResponseMessage Status(HttpStatusCode status) => new(status) { Content = new StringContent("<html>no</html>", Encoding.UTF8, "text/html") };
}

/// <summary>
/// HistoricalSourceService and HistoricalSourceFetcher: the sources catalog on a real (temp-file SQLite) GrifballContext,
/// refreshes (snapshots kept by hash) and the fallback to the last snapshot, over a fake HttpMessageHandler (never the
/// network). No database server, host or Docker: GrifballWebApp.Integration.Test keeps the same scenarios against a real
/// server, for its own layer's coverage.
/// </summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class HistoricalSourceServiceUnitTests : SqliteContextFixture
{
    private FakeTimeProvider _time = null!;
    private Func<HttpRequestMessage, HttpResponseMessage> _respond = null!;
    private HistoricalSourcesFakeHandler _handler = null!;
    private HistoricalSourceService _service = null!;

    [SetUp]
    public void Setup()
    {
        _time = new FakeTimeProvider(new DateTimeOffset(2026, 11, 1, 12, 0, 0, TimeSpan.Zero));
        _respond = _ => HistoricalSourcesFakeHandler.Status(HttpStatusCode.NotFound);
        _handler = new HistoricalSourcesFakeHandler(request => _respond(request));
        _service = new HistoricalSourceService(Context, new HistoricalSourceFetcher(new HttpClient(_handler)), _time, NullLogger<HistoricalSourceService>.Instance);
    }

    private static readonly byte[] Xlsx = HistoricalXlsx.Workbook(("Stats", HistoricalXlsx.StatsTab(("A", "T", 1))));
    private static readonly string[] expected = ["2019-wl19-schedule-stats", "late-league-website"];
    private static readonly string[] expectedArray = ["late-league-website"];
    private static readonly string[] expectedArray0 = ["2019-wl19-schedule-stats", "late-league-website", "late-league-website"];
    private static readonly string[] expectedArray1 = ["youtube-grifball-channel"];
    private static readonly string[] expectedArray2 = ["https://www.youtube.com/channel/UCTVJapRl-GGwLCfioTb9N8w"];
    private static readonly string[] expectedArray3 = ["https://web.archive.org/web/20250329022355id_/https://playgrifball.com/", "https://docs.google.com/spreadsheets/d/key/gviz/tq?tqx=out:csv"];

    /// <summary>Only these catalog sources stay enabled: the test's downloads.</summary>
    private async Task OnlyEnabled(params string[] ids)
    {
        await _service.EnsureCatalog();
        await Context.HistoricalSources.Where(s => !ids.Contains(s.HistoricalSourceID)).ExecuteUpdateAsync(s => s.SetProperty(x => x.Enabled, false));
        Context.ChangeTracker.Clear();
    }

    [Test]
    public async Task TheCatalog_IsWrittenAtRuntime_AndASysadminsChoiceIsKept()
    {
        await _service.EnsureCatalog();
        var source = await Context.HistoricalSources.SingleAsync(s => s.HistoricalSourceID == "2019-wl19-schedule-stats");
        source.SetEnabled(false);
        Context.Entry(source).Property(s => s.Title).CurrentValue = "edited";
        await Context.SaveChangesAsync();

        await _service.EnsureCatalog();
        var list = await _service.List();

        Context.ChangeTracker.Clear();
        var again = await Context.HistoricalSources.AsNoTracking().SingleAsync(s => s.HistoricalSourceID == "2019-wl19-schedule-stats");
        using (Assert.EnterMultipleScope())
        {
            Assert.That(list, Has.Count.EqualTo(HistoricalSourceCatalog.Sources.Count));
            Assert.That((again.Enabled, again.Title), Is.EqualTo((false, "WL19 Schedule & Stats")), "Enabled is the sysadmin's, the rest the catalog's");
            Assert.That(again.Config, Does.Contain("Team and Player Stats"));
            var dead = list.Single(s => s.SourceID == "2018-fl18-schedule");
            Assert.That((dead.IsDead, dead.Enabled, dead.Imported), Is.EqualTo((true, false, false)));
            var stats = list.Single(s => s.SourceID == "2019-wl19-schedule-stats");
            Assert.That((stats.Imported, stats.Kind, stats.League, stats.GameVersion, stats.SnapshotCount, stats.LatestSnapshotSize), Is.EqualTo((true, "GoogleSheet", (string?)"AGLA", (string?)"halo3", 0, (long?)null)));
        }
    }

    [Test]
    public async Task ARefresh_KeepsASnapshotOnlyWhenTheContentChanged()
    {
        await OnlyEnabled("2019-wl19-schedule-stats", "late-league-website");
        var page = "<html>Late League</html>";
        _respond = request => request.RequestUri!.Host == "docs.google.com"
            ? HistoricalSourcesFakeHandler.Ok(Xlsx, HistoricalSourceFetcher.XlsxContentType)
            : HistoricalSourcesFakeHandler.Ok(Encoding.UTF8.GetBytes(page), "text/html");

        var first = await _service.Refresh();
        _time.Advance(TimeSpan.FromDays(1));
        var second = await _service.Refresh();
        page = "<html>Late League, season 9</html>";
        _time.Advance(TimeSpan.FromDays(1));
        var third = await _service.Refresh();

        var snapshots = await Context.Set<HistoricalSourceSnapshot>().AsNoTracking().OrderBy(s => s.HistoricalSourceSnapshotID)
            .Select(s => new { s.HistoricalSourceID, s.Sha256, s.Size, s.ContentType }).ToListAsync();
        var list = await _service.List();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(first.Changed.Select(c => c.SourceID), Is.EquivalentTo(expected));
            Assert.That((second.Changed.Count, second.Unchanged, second.Failed.Count), Is.EqualTo((0, 2, 0)));
            Assert.That(third.Changed.Select(c => c.SourceID), Is.EqualTo(expectedArray));
            Assert.That(snapshots.Select(s => s.HistoricalSourceID), Is.EqualTo(expectedArray0));
            Assert.That(snapshots.Select(s => s.Sha256.Length), Is.All.EqualTo(64));
            Assert.That(snapshots[0].ContentType, Is.EqualTo(HistoricalSourceFetcher.XlsxContentType));
            Assert.That(snapshots[0].Size, Is.EqualTo(Xlsx.Length));
            var sheetKey = (await Context.HistoricalSources.AsNoTracking().SingleAsync(s => s.HistoricalSourceID == "2019-wl19-schedule-stats")).SheetKey;
            Assert.That(_handler.Requests, Does.Contain(HistoricalSourceFetcher.ExportUrl(sheetKey!)));
            var website = list.Single(s => s.SourceID == "late-league-website");
            Assert.That((website.SnapshotCount, website.LastFetchStatus, website.LastChangedAt, website.LastFetchedAt), Is.EqualTo((2, (string?)"Changed", (DateTime?)_time.GetUtcNow().UtcDateTime, (DateTime?)_time.GetUtcNow().UtcDateTime)));
            Assert.That(list.Single(s => s.SourceID == "2019-wl19-schedule-stats").LastFetchStatus, Is.EqualTo("Unchanged"));
            var latest = await _service.LatestSnapshotIds();
            Assert.That(latest, Is.EquivalentTo(new[] { first.Changed[0].SnapshotID, third.Changed[0].SnapshotID }), "Each source's newest");
        }
    }

    [Test]
    public async Task AFailedDownload_KeepsTheLastSnapshot_ForTheImport()
    {
        await OnlyEnabled("2019-wl19-schedule-stats");
        _respond = _ => HistoricalSourcesFakeHandler.Ok(Xlsx, HistoricalSourceFetcher.XlsxContentType);
        var first = await _service.Refresh();

        // Gone private: Google answers with its sign-in page
        _respond = request =>
        {
            var response = HistoricalSourcesFakeHandler.Ok(Encoding.UTF8.GetBytes("<html>sign in</html>"), "text/html");
            response.RequestMessage = new HttpRequestMessage(HttpMethod.Get, "https://accounts.google.com/signin");
            return response;
        };
        var privateNow = await _service.Refresh();
        _respond = _ => throw new HttpRequestException("no route");
        var unreachable = await _service.Refresh();
        _respond = _ => throw new TaskCanceledException();
        var slow = await _service.Refresh();

        var latest = await _service.LatestSnapshotIds();
        var contents = await _service.Load(latest);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(privateNow.Failed.Single(), Is.EqualTo(("2019-wl19-schedule-stats", "the xlsx export answered 200")));
            Assert.That(unreachable.Failed.Single().Reason, Is.EqualTo("no route"));
            Assert.That(slow.Failed.Single().Reason, Is.EqualTo("timed out"));
            Assert.That(await Context.Set<HistoricalSourceSnapshot>().CountAsync(), Is.EqualTo(1));
            Assert.That((await Context.HistoricalSources.AsNoTracking().SingleAsync(s => s.HistoricalSourceID == "2019-wl19-schedule-stats")).LastFetchStatus, Is.EqualTo("Failed: timed out"));
            Assert.That(latest, Is.EqualTo(new[] { first.Changed.Single().SnapshotID }));
            Assert.That(contents.Single().Content, Is.EqualTo(Xlsx), "The import reads the last snapshot");
            Assert.That(contents[0].Source.HistoricalSourceID, Is.EqualTo("2019-wl19-schedule-stats"));
        }
    }

    [Test]
    public async Task ASheetThatRefusesTheExport_FallsBackToItsTabsCsv()
    {
        await OnlyEnabled("2026-sl26-major-schedule");
        var csv = "Week 1,https://www.halowaypoint.com/x\n";
        _respond = request => request.RequestUri!.AbsolutePath.EndsWith("/export")
            ? HistoricalSourcesFakeHandler.Status(HttpStatusCode.Unauthorized)
            : HistoricalSourcesFakeHandler.Ok(Encoding.UTF8.GetBytes(csv), "text/csv");

        var ok = await _service.Refresh();
        _respond = _ => HistoricalSourcesFakeHandler.Status(HttpStatusCode.Unauthorized);
        var refused = await _service.Refresh();

        var snapshot = await Context.Set<HistoricalSourceSnapshot>().AsNoTracking().SingleAsync();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(ok.Changed, Has.Count.EqualTo(1));
            Assert.That(snapshot.ContentType, Is.EqualTo("text/csv"));
            Assert.That(_handler.Requests, Does.Contain(HistoricalSourceFetcher.CsvUrl("1DBxPmiTg6yGyL7fjy5NmwSL0sr2ei1thnXD-vP32oNk", "1497794987")));
            Assert.That(refused.Failed.Single().Reason, Is.EqualTo("the CSV export answered 401 (text/html)"));
        }
    }

    [Test]
    public async Task DeadAndDisabledSources_AreNotDownloaded()
    {
        await OnlyEnabled("2018-fl18-schedule", "youtube-grifball-channel");
        await Context.HistoricalSources.Where(s => s.HistoricalSourceID == "2018-fl18-schedule").ExecuteUpdateAsync(s => s.SetProperty(x => x.Enabled, true));
        _respond = _ => HistoricalSourcesFakeHandler.Ok(Encoding.UTF8.GetBytes("<html>channel</html>"), "text/html");

        var result = await _service.Refresh();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.Changed.Select(c => c.SourceID), Is.EqualTo(expectedArray1));
            Assert.That(_handler.Requests, Is.EqualTo(expectedArray2));
        }
    }

    [Test]
    public async Task ASourceTheCatalogRevives_TakesTheCatalogsEnabledOnlyIfNeverDownloaded()
    {
        // Both were listed dead by an earlier catalog and are alive (and enabled) in this one. The website was dead from its
        // first sync (stored disabled, never downloaded); the stats sheet was downloaded, then turned off by a sysadmin.
        await OnlyEnabled("late-league-website");
        await Context.HistoricalSources.Where(s => s.HistoricalSourceID == "late-league-website")
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.IsDead, true).SetProperty(x => x.Enabled, false));
        await Context.HistoricalSources.Where(s => s.HistoricalSourceID == "2019-wl19-schedule-stats")
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.IsDead, true).SetProperty(x => x.LastFetchedAt, (DateTime?)_time.GetUtcNow().UtcDateTime.AddDays(-30)));
        _respond = _ => HistoricalSourcesFakeHandler.Ok(Encoding.UTF8.GetBytes("<html>Late League</html>"), "text/html");

        var result = await _service.Refresh();

        Context.ChangeTracker.Clear();
        var website = await Context.HistoricalSources.AsNoTracking().SingleAsync(s => s.HistoricalSourceID == "late-league-website");
        var stats = await Context.HistoricalSources.AsNoTracking().SingleAsync(s => s.HistoricalSourceID == "2019-wl19-schedule-stats");
        using (Assert.EnterMultipleScope())
        {
            Assert.That((website.IsDead, website.Enabled, website.LastFetchStatus), Is.EqualTo((false, true, (string?)HistoricalSource.ChangedStatus)), "Never downloaded: the catalog's");
            Assert.That((stats.IsDead, stats.Enabled), Is.EqualTo((false, false)), "Downloaded before: the sysadmin's off is kept");
            Assert.That(result.Changed.Select(c => c.SourceID), Is.EqualTo(expectedArray));
        }
    }

    [Test]
    public async Task SetEnabled_ChangesOnlyAKnownSource_ThatIsntDeadWhenEnabling()
    {
        await _service.EnsureCatalog();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(await _service.SetEnabled("late-league-website", false), Is.EqualTo(HistoricalSourceSetEnabledResult.Set));
            Assert.That(await _service.SetEnabled("2018-fl18-schedule", true), Is.EqualTo(HistoricalSourceSetEnabledResult.Dead), "A dead source is never enabled");
            Assert.That(await Context.HistoricalSources.Where(s => s.HistoricalSourceID == "2018-fl18-schedule").Select(s => s.Enabled).SingleAsync(), Is.False);
            Assert.That(await _service.SetEnabled("nope", true), Is.Null);
            Assert.That(await Context.HistoricalSources.Where(s => s.HistoricalSourceID == "late-league-website").Select(s => s.Enabled).SingleAsync(), Is.False);
        }
    }

    [Test]
    public async Task EachKind_IsDownloadedFromItsUrl()
    {
        var fetcher = new HistoricalSourceFetcher(new HttpClient(_handler));
        _respond = request => request.RequestUri!.Host == "empty.example" ? HistoricalSourcesFakeHandler.Ok([], "text/html") : HistoricalSourcesFakeHandler.Ok(Encoding.UTF8.GetBytes("a,b"), "");

        var wayback = await fetcher.Fetch(HistoricalTestData.Source(url: "https://playgrifball.com/", kind: HistoricalSourceKind.Wayback, waybackTimestamp: "20250329022355"), CancellationToken.None);
        var csv = await fetcher.Fetch(HistoricalTestData.Source(url: "x", kind: HistoricalSourceKind.GoogleSheetCsv, sheetKey: "key"), CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_handler.Requests, Is.EqualTo(expectedArray3));
            Assert.That(wayback.ContentType, Is.EqualTo("text/html"), "A page without a content type is HTML");
            Assert.That(csv.ContentType, Is.EqualTo("text/csv"));
            await Assert.ThrowsAsync<HistoricalFetchException>(() => fetcher.Fetch(HistoricalTestData.Source(url: "x", kind: HistoricalSourceKind.GoogleSheet), CancellationToken.None));
            await Assert.ThrowsAsync<HistoricalFetchException>(() => fetcher.Fetch(HistoricalTestData.Source(url: "x", kind: HistoricalSourceKind.GoogleSheetCsv), CancellationToken.None));
            await Assert.ThrowsAsync<HistoricalFetchException>(() => fetcher.Fetch(HistoricalTestData.Source(url: "x", kind: HistoricalSourceKind.Wayback), CancellationToken.None));
            await Assert.ThrowsAsync<HistoricalFetchException>(() => fetcher.Fetch(HistoricalTestData.Source(url: "https://empty.example/", kind: HistoricalSourceKind.WebPage), CancellationToken.None));
        }
    }

    private HistoricalSourceService WithTabs(IGoogleSheetTabs? tabs) => new(Context, new HistoricalSourceFetcher(new HttpClient(_handler)), _time,
        NullLogger<HistoricalSourceService>.Instance, tabs);

    [Test]
    public async Task ARefresh_WithTheServiceAccount_ListsAWorkbooksTabs_AndWithoutItAsksNothing()
    {
        await OnlyEnabled("2019-wl19-schedule-stats");
        _respond = request => request.RequestUri!.Host == "docs.google.com"
            ? HistoricalSourcesFakeHandler.Ok(Xlsx, HistoricalSourceFetcher.XlsxContentType)
            : HistoricalSourcesFakeHandler.Status(HttpStatusCode.NotFound);
        var tabs = Substitute.For<IGoogleSheetTabs>();
        tabs.Gids(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<string, string> { ["Stats"] = "0", ["Game Results"] = "1897324" });

        await WithTabs(null).Refresh();
        var unlisted = (await Context.HistoricalSources.AsNoTracking().SingleAsync(s => s.HistoricalSourceID == "2019-wl19-schedule-stats")).TabGids;
        _time.Advance(TimeSpan.FromDays(1));
        await WithTabs(tabs).Refresh();
        // Unchanged, its tabs listed already: not asked again
        _time.Advance(TimeSpan.FromDays(1));
        await WithTabs(tabs).Refresh();

        var source = await Context.HistoricalSources.AsNoTracking().SingleAsync(s => s.HistoricalSourceID == "2019-wl19-schedule-stats");
        using (Assert.EnterMultipleScope())
        {
            Assert.That(unlisted, Is.Null, "no service account, and an editor's page without tabs: no list");
            await tabs.Received(1).Gids(source.SheetKey!, Arg.Any<CancellationToken>());
            Assert.That((HistoricalSource.GidIn(source.TabGids, "Game Results"), HistoricalSource.GidIn(source.TabGids, "Stats")), Is.EqualTo(((string?)"1897324", (string?)"0")));
        }
    }

    [Test]
    public async Task ARefresh_WhoseTabsTheSheetsApiRefuses_StillKeepsTheDownload()
    {
        await OnlyEnabled("2019-wl19-schedule-stats");
        _respond = request => request.RequestUri!.Host == "docs.google.com"
            ? HistoricalSourcesFakeHandler.Ok(Xlsx, HistoricalSourceFetcher.XlsxContentType)
            : HistoricalSourcesFakeHandler.Status(HttpStatusCode.NotFound);
        var refused = Substitute.For<IGoogleSheetTabs>();
        refused.Gids(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns((Dictionary<string, string>?)null);
        var unreachable = Substitute.For<IGoogleSheetTabs>();
        unreachable.Gids(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns<Dictionary<string, string>?>(_ => throw new HttpRequestException("no route"));
        var slow = Substitute.For<IGoogleSheetTabs>();
        slow.Gids(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns<Dictionary<string, string>?>(_ => throw new TaskCanceledException("timed out"));
        var signedOut = Substitute.For<IGoogleSheetTabs>();
        signedOut.Gids(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns<Dictionary<string, string>?>(_ => throw new InvalidOperationException("token refused"));

        var first = await WithTabs(refused).Refresh();
        _time.Advance(TimeSpan.FromDays(1));
        var second = await WithTabs(unreachable).Refresh();
        _time.Advance(TimeSpan.FromDays(1));
        var third = await WithTabs(slow).Refresh();
        _time.Advance(TimeSpan.FromDays(1));
        var fourth = await WithTabs(signedOut).Refresh();

        var source = await Context.HistoricalSources.AsNoTracking().SingleAsync(s => s.HistoricalSourceID == "2019-wl19-schedule-stats");
        using (Assert.EnterMultipleScope())
        {
            Assert.That((first.Changed.Count, first.Failed.Count, second.Failed.Count, third.Failed.Count, fourth.Failed.Count), Is.EqualTo((1, 0, 0, 0, 0)), "the tabs are only for links: the download stands");
            Assert.That(source.TabGids, Is.Null);
        }
    }

    [Test]
    public async Task ARefresh_WhoseTabsAreRefusedNow_DropsTheGidsItHad()
    {
        await OnlyEnabled("2019-wl19-schedule-stats");
        var page = Xlsx;
        _respond = request => request.RequestUri!.Host == "docs.google.com"
            ? HistoricalSourcesFakeHandler.Ok(page, HistoricalSourceFetcher.XlsxContentType)
            : HistoricalSourcesFakeHandler.Status(HttpStatusCode.NotFound);
        var tabs = Substitute.For<IGoogleSheetTabs>();
        tabs.Gids(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(new Dictionary<string, string> { ["Stats"] = "0" }, (Dictionary<string, string>?)null);
        await WithTabs(tabs).Refresh();

        // The sheet changed and its tabs can no longer be listed (made private): the gids may not be its tabs' now
        page = HistoricalXlsx.Workbook(("Stats", HistoricalXlsx.StatsTab(("B", "T", 2))));
        _time.Advance(TimeSpan.FromDays(1));
        await WithTabs(tabs).Refresh();

        Assert.That((await Context.HistoricalSources.AsNoTracking().SingleAsync(s => s.HistoricalSourceID == "2019-wl19-schedule-stats")).TabGids, Is.Null);
    }

    [Test]
    public async Task ARefresh_OfAnExcelFileTheSheetsApiRefuses_ListsItsTabsFromItsEditorsPage()
    {
        await OnlyEnabled("2019-wl19-schedule-stats");
        var page = Encoding.UTF8.GetBytes("""<html>[21350203,"[4,0,\"865256829\",[{\"1\":[[0,0,\"Schedule\"]]}]]"]</html>""");
        _respond = request => request.RequestUri!.AbsolutePath.EndsWith("/edit", StringComparison.Ordinal)
            ? HistoricalSourcesFakeHandler.Ok(page, "text/html")
            : HistoricalSourcesFakeHandler.Ok(Xlsx, HistoricalSourceFetcher.XlsxContentType);
        // The Sheets API refuses an Office file
        var officeFile = Substitute.For<IGoogleSheetTabs>();
        officeFile.Gids(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns((Dictionary<string, string>?)null);

        await WithTabs(officeFile).Refresh();

        var source = await Context.HistoricalSources.AsNoTracking().SingleAsync(s => s.HistoricalSourceID == "2019-wl19-schedule-stats");
        using (Assert.EnterMultipleScope())
        {
            Assert.That(HistoricalSource.GidIn(source.TabGids, "Schedule"), Is.EqualTo("865256829"));
            Assert.That(_handler.Requests, Does.Contain(HistoricalSourceFetcher.EditUrl(source.SheetKey!)));
        }
    }

    [Test]
    public async Task ARefresh_WithoutTheServiceAccount_StillListsTheTabsItsEditorsPageGives()
    {
        await OnlyEnabled("2019-wl19-schedule-stats");
        var page = Encoding.UTF8.GetBytes("""<html>[21350203,"[4,0,\"0\",[{\"1\":[[0,0,\"Stats\"]]}]]"]</html>""");
        _respond = request => request.RequestUri!.AbsolutePath.EndsWith("/edit", StringComparison.Ordinal)
            ? HistoricalSourcesFakeHandler.Ok(page, "text/html")
            : HistoricalSourcesFakeHandler.Ok(Xlsx, HistoricalSourceFetcher.XlsxContentType);

        await WithTabs(null).Refresh();

        Assert.That(HistoricalSource.GidIn((await Context.HistoricalSources.AsNoTracking().SingleAsync(s => s.HistoricalSourceID == "2019-wl19-schedule-stats")).TabGids, "Stats"),
            Is.EqualTo("0"));
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task ARefresh_WhoseEditorsPageCantBeReached_StillKeepsTheDownload(bool timesOut)
    {
        await OnlyEnabled("2019-wl19-schedule-stats");
        _respond = request => request.RequestUri!.AbsolutePath.EndsWith("/edit", StringComparison.Ordinal)
            ? throw (timesOut ? new TaskCanceledException("timed out") : new HttpRequestException("no route"))
            : HistoricalSourcesFakeHandler.Ok(Xlsx, HistoricalSourceFetcher.XlsxContentType);

        var result = await WithTabs(null).Refresh();

        using (Assert.EnterMultipleScope())
        {
            Assert.That((result.Changed.Count, result.Failed.Count), Is.EqualTo((1, 0)), "the tabs are only for links");
            Assert.That((await Context.HistoricalSources.AsNoTracking().SingleAsync(s => s.HistoricalSourceID == "2019-wl19-schedule-stats")).TabGids, Is.Null);
        }
    }
}
