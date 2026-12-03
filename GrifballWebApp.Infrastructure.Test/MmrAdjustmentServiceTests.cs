using GrifballWebApp.Application.Matchmaking;
using GrifballWebApp.Domain.Players;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace GrifballWebApp.Infrastructure.Test;

/// <summary><see cref="MmrAdjustmentService"/> on a real (temp-file SQLite) GrifballContext.</summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class MmrAdjustmentServiceTests : SqliteContextFixture
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero));

    private MmrAdjustmentService Service() => new(Context, new ContextDatabaseLocks(Context, _time), _time);

    private async Task<User> SeedUser(string gamertag, long xuid)
    {
        var user = User.Seed(userName: gamertag.ToLowerInvariant(), xboxUser: XboxUser.FromXbox(xuid, gamertag));
        Context.Users.Add(user);
        await Context.SaveChangesAsync();
        Context.ChangeTracker.Clear();
        return user;
    }

    [Test]
    public async Task AdjustAsync_MovesTheMmr_KeepsTheRecord_AndSavesTheHistory()
    {
        var player = await SeedUser("Alice", 1);
        var staff = await SeedUser("Staffer", 2);

        var up = await Service().AdjustAsync(player.Id, 120, "Missed a result", staff.Id);
        _time.Advance(TimeSpan.FromMinutes(1));
        var down = await Service().AdjustAsync(player.Id, -50, "Smurf", staff.Id);

        Context.ChangeTracker.Clear();
        var saved = await Context.Users.AsNoTracking().SingleAsync(u => u.Id == player.Id);
        var history = await Service().ListAsync(player.Id);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(saved.MMR, Is.EqualTo(User.StartingMMR + 70));
            Assert.That((saved.Wins, saved.Losses, saved.WinStreak, saved.LossStreak), Is.EqualTo((0, 0, 0, 0)));
            Assert.That((up!.MmrBefore, up.MmrAfter, up.ByName), Is.EqualTo((User.StartingMMR, User.StartingMMR + 120, "Staffer")));
            Assert.That((down!.Change, down.MmrBefore, down.MmrAfter), Is.EqualTo((-50, User.StartingMMR + 120, User.StartingMMR + 70)));
            Assert.That(history.Select(h => (h.Change, h.Reason)), Is.EqualTo(new[] { (-50, "Smurf"), (120, "Missed a result") }), "Newest first");
        }
    }

    [Test]
    public async Task AdjustAsync_NeverBelowZero_NoSuchUserIsNull_AndOtherPlayersHaveNoneOfIt()
    {
        var player = await SeedUser("Alice", 1);
        var other = await SeedUser("Bob", 2);

        var floor = await Service().AdjustAsync(player.Id, -500, "Reset", other.Id);
        await Service().AdjustAsync(player.Id, -500, "Reset", other.Id);
        var clamped = await Service().AdjustAsync(player.Id, -100, "Reset", other.Id);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(floor!.MmrAfter, Is.EqualTo(User.StartingMMR - 500));
            Assert.That((clamped!.MmrBefore, clamped.MmrAfter), Is.EqualTo((0, 0)));
            Assert.That(await Service().AdjustAsync(99_999, 10, "Nobody", other.Id), Is.Null);
            Assert.That(await Service().ListAsync(other.Id), Is.Empty);
            Assert.That(() => Service().AdjustAsync(player.Id, 0, "Nothing", other.Id), Throws.InstanceOf<ArgumentOutOfRangeException>());
        }
    }
}
