using GrifballWebApp.Application.Matchmaking;
using GrifballWebApp.Domain.Players;
using GrifballWebApp.Domain.LateLeague;
using GrifballWebApp.Infrastructure.Matchmaking;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using GrifballWebApp.Application.Discord;

namespace GrifballWebApp.Infrastructure.Test;

/// <summary>
/// The staff services that change a player (low priority, strikes, MMR) wait a few seconds at most for the queue's lock, which the
/// tick holds across its Halo downloads: past that they throw <see cref="QueueBusyException"/> and change nothing. (The match and
/// queue controls' are in <see cref="LateLeagueStaffServiceTests"/>.)
/// </summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class StaffQueueLockWaitTests : SqliteContextFixture
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero));

    private static IEnumerable<TestCaseData> Actions()
    {
        yield return new TestCaseData((Func<StaffQueueLockWaitTests, int, Task>)((t, id) => t.LowPriority().SetAsync(id, 2))).SetName("LowPriorityService.SetAsync");
        yield return new TestCaseData((Func<StaffQueueLockWaitTests, int, Task>)((t, id) => t.Strikes().GiveAsync(id, "No show", StrikeBan.UntilLifted, id))).SetName("PlayerStrikeService.GiveAsync");
        yield return new TestCaseData((Func<StaffQueueLockWaitTests, int, Task>)((t, id) => t.Ratings().AdjustAsync(id, 10, "Fixed", id))).SetName("MmrAdjustmentService.AdjustAsync");
    }

    private ContextDatabaseLocks Locks() => new(Context, _time);

    private LowPriorityService LowPriority() => new(Context, Locks(), Options.Create(new DiscordOptions()), _time);

    private PlayerStrikeService Strikes() => new(Context, Locks(), _time);

    private MmrAdjustmentService Ratings() => new(Context, Locks(), _time);

    [TestCaseSource(nameof(Actions))]
    public async Task Change_HeldQueueLockPastTheStaffWait_IsQueueBusy_AndNothingIsSaved(Func<StaffQueueLockWaitTests, int, Task> act)
    {
        var user = User.Seed(userName: "player", xboxUser: XboxUser.FromXbox(1001, "gt1"));
        Context.Users.Add(user);
        await Context.SaveChangesAsync();
        var held = await Context.Database.AcquireLockAsync(QueueService.LockName);

        var change = act(this, user.Id);
        var waitedForIt = change.IsCompleted is false;
        _time.Advance(QueueBusyException.StaffWait);
        await held.DisposeAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(waitedForIt, Is.True, "It waited for the tick's lock first");
            await Assert.ThatAsync(() => change.WaitAsync(TimeSpan.FromSeconds(10)), Throws.InstanceOf<QueueBusyException>());
            Assert.That(await Context.PlayerStrikes.AnyAsync(), Is.False);
            Assert.That(await Context.MmrAdjustments.AnyAsync(), Is.False);
        }
    }
}
