using GrifballWebApp.Application.Spartan;
using GrifballWebApp.Domain.Players;
using GrifballWebApp.Domain.Shared;
using GrifballWebApp.Server.Spartan;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace GrifballWebApp.Server.Test;

/// <summary>The sysadmin's Spartan requeue endpoint: only a Sysadmin may call it, an unknown file name is a 400, and the count it
/// queued comes back.</summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class SpartanRendersControllerUnitTests : SqliteGrifballContextFixture
{
    private static readonly DateTimeOffset Start = new(2026, 12, 16, 12, 0, 0, TimeSpan.Zero);

    private sealed class NoCatalogs : ISpartanCatalogSource
    {
        public Task<SpartanCatalog?> Get(CancellationToken ct = default) => Task.FromResult<SpartanCatalog?>(null);
    }

    private SpartanRendersController Controller()
        => new(new SpartanService(Db, new NoCatalogs(), new FakeTimeProvider(Start), new SpartanRenderProgress()));

    [Test]
    public void Requeue_IsForSysadminsOnly()
    {
        var authorize = ControllerTestHelpers.ClassAuthorize(typeof(SpartanRendersController));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(authorize, Is.Not.Null);
            Assert.That(authorize!.Roles, Is.EqualTo("Sysadmin"));
            Assert.That(ControllerTestHelpers.ActionAllowsAnonymous(typeof(SpartanRendersController), nameof(SpartanRendersController.Requeue)), Is.False);
        }
    }

    [Test]
    public async Task Requeue_QueuesTheDoneRendersMissingTheFile_AndSaysHowMany()
    {
        var user = User.Seed(userName: "grif");
        Db.Users.Add(user);
        await Db.SaveChangesAsync();
        Db.UserSpartanRenders.Add(new UserSpartanRender { UserId = user.Id, State = UserSpartanRenderState.Done, RequestedAt = Start.UtcDateTime, Asked = true });
        // A render with a stance (it has its stance pictures): the one that can make glb-lite
        Db.UserSpartanFiles.Add(new UserSpartanFile { UserId = user.Id, Name = "stance-body", ContentType = "image/png", Content = [1] });
        await Db.SaveChangesAsync();

        var result = await Controller().Requeue(new SpartanRequeueRequest("glb-lite"), CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.Value!.Queued, Is.EqualTo(1));
            Assert.That((await Db.UserSpartanRenders.AsNoTracking().SingleAsync()).State, Is.EqualTo(UserSpartanRenderState.Requested));
        }
    }

    [Test]
    public async Task Requeue_WithNoFileGiven_QueuesEveryDoneRender()
    {
        var done = User.Seed(userName: "done");
        var waiting = User.Seed(userName: "waiting");
        Db.Users.AddRange(done, waiting);
        await Db.SaveChangesAsync();
        Db.UserSpartanRenders.AddRange(
            new UserSpartanRender { UserId = done.Id, State = UserSpartanRenderState.Done, RequestedAt = Start.UtcDateTime, Asked = true },
            new UserSpartanRender { UserId = waiting.Id, State = UserSpartanRenderState.Requested, RequestedAt = Start.UtcDateTime });
        await Db.SaveChangesAsync();

        var result = await Controller().Requeue(new SpartanRequeueRequest(null), CancellationToken.None);

        var states = await Db.UserSpartanRenders.AsNoTracking().OrderBy(r => r.UserId).Select(r => r.State).ToListAsync();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.Value!.Queued, Is.EqualTo(1), "only the finished one");
            Assert.That(states, Is.EqualTo(new[] { UserSpartanRenderState.Requested, UserSpartanRenderState.Requested }));
            Assert.That((await Db.UserSpartanRenders.AsNoTracking().SingleAsync(r => r.UserId == done.Id)).Asked, Is.False);
        }
    }

    [Test]
    public async Task Requeue_RepliesBadRequest_ForAFileNameNoRenderHas()
    {
        var result = await Controller().Requeue(new SpartanRequeueRequest("mystery"), CancellationToken.None);

        result.AssertProblem(StatusCodes.Status400BadRequest);
    }
}
