using System.Text;
using GrifballWebApp.Application.Jobs;
using GrifballWebApp.Application.MatchDetails;
using GrifballWebApp.Domain.Halo;
using GrifballWebApp.Infrastructure.HaloInfinite;
using GrifballWebApp.Infrastructure.Jobs;
using GrifballWebApp.Server.MatchDetails;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Quartz;
using Quartz.Extensibility;

namespace GrifballWebApp.Server.Test;

/// <summary>A match's Blender file from its page: queued once, its status read back, and the file handed over in whole or in part.</summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class MatchBlendControllerUnitTests : SqliteGrifballContextFixture
{
    private static readonly DateTime Now = new(2026, 12, 28, 8, 0, 0, DateTimeKind.Utc);

    private static MatchBlendController Controller(IMatchBlends blends, string? range = null, string? ifRange = null)
    {
        var http = new DefaultHttpContext();
        if (range is not null)
            http.Request.Headers.Range = range;
        if (ifRange is not null)
            http.Request.Headers.IfRange = ifRange;
        return new MatchBlendController(blends) { ControllerContext = new ControllerContext { HttpContext = http } };
    }

    [Test]
    public async Task AMatchsFile_IsQueuedOnce_AndOnlyForAMatchWithAReplay()
    {
        var match = Match.Seed(Guid.NewGuid(), startTime: Now, endTime: Now.AddMinutes(10), duration: TimeSpan.FromMinutes(10));
        Db.Matches.Add(match);
        var film = MatchFilm.Save(match.MatchID, Now, new FilmFacts(41, 0, 600_000), [new FilmChunk(0, 1, [1])]);
        film.Decode(Now, "film-replay", 1, [1], 1, Guid.NewGuid(), Guid.NewGuid());
        Db.MatchFilms.Add(film);
        await Db.SaveChangesAsync();
        await using var quartz = await InMemoryQuartz.Create();
        var blends = new MatchBlends(quartz.OnDemand, Substitute.For<IMatchBlendRenderer>(), Db, NullLogger<MatchBlends>.Instance);

        var idle = await blends.StatusAsync(match.MatchID);
        await blends.QueueAsync(match.MatchID, null);
        var again = await blends.QueueAsync(match.MatchID, null);

        using (Assert.EnterMultipleScope())
        {
            Assert.That((idle!.State, idle.Ready, idle.Error), Is.EqualTo((OnDemandJobState.Idle, false, (string?)null)));
            Assert.That(again!.State, Is.EqualTo(OnDemandJobState.Queued));
            Assert.That(await quartz.Scheduler.GetTriggerState(OnDemandJobs.TriggerKeyOf<MatchBlendJob>(MatchBlendJob.RunName(match.MatchID))), Is.EqualTo(TriggerState.Normal));
            Assert.That(await blends.OpenAsync(match.MatchID, null, null), Is.Null, "none is made yet");
            Assert.That(await blends.StatusAsync(Guid.NewGuid()), Is.Null);
            Assert.That(await blends.QueueAsync(Guid.NewGuid(), null), Is.Null);
        }
    }

    [Test]
    public async Task ThePage_IsToldWhereTheFileIs_Or404()
    {
        var match = Guid.NewGuid();
        var blends = Substitute.For<IMatchBlends>();
        blends.StatusAsync(match, Arg.Any<CancellationToken>()).Returns(new MatchBlendDto { Ready = true });
        blends.QueueAsync(match, Arg.Any<int?>(), Arg.Any<CancellationToken>()).Returns(new MatchBlendDto { State = OnDemandJobState.Queued });

        using (Assert.EnterMultipleScope())
        {
            Assert.That((await Controller(blends).Status(match, CancellationToken.None)).Value!.Ready, Is.True);
            Assert.That((await Controller(blends).Make(match, CancellationToken.None)).Result, Is.InstanceOf<AcceptedResult>());
            foreach (var none in new[] { (await Controller(blends).Status(Guid.NewGuid(), CancellationToken.None)).Result, (await Controller(blends).Make(Guid.NewGuid(), CancellationToken.None)).Result,
                await Controller(blends).Download(Guid.NewGuid(), CancellationToken.None) })
                Assert.That(none, Is.InstanceOf<ObjectResult>().With.Property(nameof(ObjectResult.StatusCode)).EqualTo(404));
        }
    }

    [Test]
    public async Task TheFile_IsHandedOver_InWholeOrThePartAskedFor()
    {
        var match = Guid.Parse("d8a07d3f-0000-0000-0000-000000000000");
        var blends = Substitute.For<IMatchBlends>();
        static CourtModelContent Bytes(string text) => new(new MemoryStream(Encoding.UTF8.GetBytes(text)), () => ValueTask.CompletedTask);
        blends.OpenAsync(match, Arg.Is<string?>(r => string.IsNullOrEmpty(r)), Arg.Any<string?>(), Arg.Any<CancellationToken>()).Returns(_ => new MatchBlendContent(Bytes("whole"), 5, null) { ETag = "\"r1\"" });
        blends.OpenAsync(match, "bytes=2-", "\"r1\"", Arg.Any<CancellationToken>()).Returns(_ => new MatchBlendContent(Bytes("ole"), 3, "bytes 2-4/5"));
        var whole = Controller(blends);
        var part = Controller(blends, "bytes=2-", "\"r1\"");

        var file = (FileStreamResult)await whole.Download(match, CancellationToken.None);
        await part.Download(match, CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That((file.FileDownloadName, file.ContentType), Is.EqualTo(("Grif match d8a07d3f.blend", "application/x-blender")));
            Assert.That((whole.Response.StatusCode, whole.Response.ContentLength, whole.Response.Headers.ETag.ToString()), Is.EqualTo((200, (long?)5, "\"r1\"")));
            Assert.That((part.Response.StatusCode, part.Response.ContentLength, part.Response.Headers.ContentRange.ToString()), Is.EqualTo((206, (long?)3, "bytes 2-4/5")));
        }
    }

    [Test]
    public async Task APartPastTheEnd_IsRefusedAsOne_AndAServiceThatDoesNotAnswer_IsSaid()
    {
        var match = Guid.NewGuid();
        var blends = Substitute.For<IMatchBlends>();
        blends.OpenAsync(match, "bytes=9-", Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(_ => new MatchBlendContent(new CourtModelContent(Stream.Null, () => ValueTask.CompletedTask), 0, "bytes */5") { OutOfRange = true });
        blends.OpenAsync(match, "bytes=1-", Arg.Any<string?>(), Arg.Any<CancellationToken>()).Returns<MatchBlendContent?>(_ => throw new HttpRequestException("down"));
        var past = Controller(blends, "bytes=9-");

        var refused = await past.Download(match, CancellationToken.None);
        var down = await Controller(blends, "bytes=1-").Download(match, CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That((((StatusCodeResult)refused).StatusCode, past.Response.Headers.ContentRange.ToString()), Is.EqualTo((416, "bytes */5")));
            Assert.That(((ObjectResult)down).StatusCode, Is.EqualTo(503));
        }
    }

    [Test]
    public async Task TheFileMadeLast_StaysThere_WhenItCouldNotBeMadeAgain()
    {
        var match = Match.Seed(Guid.NewGuid(), startTime: Now, endTime: Now.AddMinutes(10), duration: TimeSpan.FromMinutes(10));
        Db.Matches.Add(match);
        var film = MatchFilm.Save(match.MatchID, Now, new FilmFacts(41, 0, 600_000), [new FilmChunk(0, 1, [1])]);
        film.Decode(Now, "film-replay", 1, [1], 1, Guid.NewGuid(), Guid.NewGuid());
        Db.MatchFilms.Add(film);
        await Db.SaveChangesAsync();
        await using var quartz = await InMemoryQuartz.Create();
        var key = OnDemandJobs.TriggerKeyOf<MatchBlendJob>(MatchBlendJob.RunName(match.MatchID));
        ExecutionHistoryEntry Run(int hour, bool succeeded) => new(quartz.Scheduler.SchedulerName, "worker-1", key.Group, key.Name, key.Group, key.Name, Now.AddHours(hour), TimeSpan.FromMinutes(10), succeeded, null)
        {
            Summary = succeeded ? "made" : "The render service did not answer",
            MetricsJson = succeeded ? """{"render":"r1"}""" : null,
        };
        // Newest first, as the store gives them
        var history = Substitute.For<IExecutionHistoryStore>();
        history.QueryExecutions(Arg.Any<ExecutionHistoryQuery>(), Arg.Any<CancellationToken>()).Returns(new PagedResult<ExecutionHistoryEntry>([Run(1, false), Run(0, true)], false));
        var schedulers = Substitute.For<ISchedulerFactory>();
        schedulers.GetScheduler(Arg.Any<CancellationToken>()).Returns(quartz.Scheduler);
        var renderer = Substitute.For<IMatchBlendRenderer>();
        renderer.GetAsync("r1", Arg.Any<CancellationToken>()).Returns(new MatchBlendAnswer(MatchBlendState.Done));
        renderer.OpenAsync("r1", Arg.Any<string?>(), Arg.Any<CancellationToken>()).Returns(call => new MatchBlendContent(new CourtModelContent(Stream.Null, () => ValueTask.CompletedTask), 5, call.ArgAt<string?>(1)));
        var blends = new MatchBlends(new OnDemandJobs(schedulers, history), renderer, Db, NullLogger<MatchBlends>.Instance);

        var status = await blends.StatusAsync(match.MatchID);

        using (Assert.EnterMultipleScope())
        {
            Assert.That((status!.Ready, status.Error), Is.EqualTo((true, "The render service did not answer")));
            Assert.That((await blends.OpenAsync(match.MatchID, "bytes=2-", "\"r1\""))!.Range, Is.EqualTo("bytes=2-"), "the same file: the part");
            Assert.That((await blends.OpenAsync(match.MatchID, "bytes=2-", "\"r0\""))!.Range, Is.Null, "another file since: the whole");
            Assert.That((await blends.OpenAsync(match.MatchID, null, null))!.ETag, Is.EqualTo("\"r1\""));
        }

        renderer.GetAsync("r1", Arg.Any<CancellationToken>()).Returns<MatchBlendAnswer>(_ => throw new HttpRequestException("down"));
        Assert.That((await blends.StatusAsync(match.MatchID))!.Ready, Is.True, "nobody said that it is gone: the download says how it is");
        renderer.GetAsync("r1", Arg.Any<CancellationToken>()).Returns(new MatchBlendAnswer(MatchBlendState.Unknown));
        Assert.That((await blends.StatusAsync(match.MatchID))!.Ready, Is.False);
    }
}
