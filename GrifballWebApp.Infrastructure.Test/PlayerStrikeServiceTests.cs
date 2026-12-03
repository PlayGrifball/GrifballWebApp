using GrifballWebApp.Application.Matchmaking;
using GrifballWebApp.Domain.LateLeague;
using GrifballWebApp.Domain.Players;
using GrifballWebApp.Infrastructure.Matchmaking;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace GrifballWebApp.Infrastructure.Test;

/// <summary><see cref="PlayerStrikeService"/> and the bans it gives, read when joining (<see cref="QueueRepository.BanOf"/>), on a real (temp-file SQLite) GrifballContext.</summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class PlayerStrikeServiceTests : SqliteContextFixture
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero));
    private int _seq;

    private PlayerStrikeService Service() => new(Context, _time);

    private async Task<User> SeedUser(string? name = null)
    {
        var n = ++_seq;
        var user = User.Seed(userName: $"user{n}", xboxUser: XboxUser.FromXbox(1000 + n, name ?? $"gt{n}"));
        Context.Users.Add(user);
        await Context.SaveChangesAsync();
        return user;
    }

    private async Task<QueueBan?> Ban(User user)
    {
        Context.ChangeTracker.Clear();
        return await new QueueRepository(Context).BanOf(user.Id, _time.GetUtcNow().UtcDateTime);
    }

    [Test]
    public async Task GiveAsync_WithABanForATime_SavesIt_AndTheBanHoldsUntilItEnds()
    {
        var player = await SeedUser();
        var staff = await SeedUser("Staffer");

        var given = await Service().GiveAsync(player.Id, "  Left twice  ", StrikeBan.For(TimeSpan.FromHours(6)), staff.Id);

        var before = await Ban(player);
        _time.Advance(TimeSpan.FromHours(7));
        var after = await Ban(player);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(given!.RemovedFromQueue, Is.False);
            Assert.That((given.Strike.Reason, given.Strike.GivenByName, given.Strike.BanKind, given.Strike.BanInForce), Is.EqualTo(("Left twice", "Staffer", StrikeBanKind.ForATime, true)));
            Assert.That(before, Is.EqualTo(new QueueBan(new DateTime(2026, 12, 2, 18, 0, 0, DateTimeKind.Utc), "Left twice")));
            Assert.That(after, Is.Null, "It ended");
        }
    }

    [Test]
    public async Task GiveAsync_ABanTakesTheirSpotOffTheQueue_AWarningDoesNot()
    {
        var banned = await SeedUser();
        var warned = await SeedUser();
        Context.QueuedPlayer.AddRange(QueuedPlayer.Seed(banned.Id, DateTime.UtcNow.AddMinutes(-2)), QueuedPlayer.Seed(warned.Id, DateTime.UtcNow.AddMinutes(-1)));
        await Context.SaveChangesAsync();

        var withBan = await Service().GiveAsync(banned.Id, "Trolling", StrikeBan.UntilLifted, warned.Id);
        var warning = await Service().GiveAsync(warned.Id, "Be on time", StrikeBan.None, banned.Id);

        Context.ChangeTracker.Clear();
        using (Assert.EnterMultipleScope())
        {
            Assert.That((withBan!.RemovedFromQueue, warning!.RemovedFromQueue), Is.EqualTo((true, false)));
            Assert.That(await Context.QueuedPlayer.Select(q => q.UserID).ToListAsync(), Is.EqualTo(new[] { warned.Id }));
            Assert.That(await Ban(warned), Is.Null, "A warning bans nobody");
        }
    }

    [Test]
    public async Task GiveAsync_NoSuchUser_IsNull_AndABlankReasonIsRefused()
    {
        var player = await SeedUser();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(await Service().GiveAsync(99_999, "Reason", StrikeBan.None, player.Id), Is.Null);
            Assert.That(() => Service().GiveAsync(player.Id, " ", StrikeBan.None, player.Id), Throws.InstanceOf<ArgumentException>());
            Assert.That(await Context.PlayerStrikes.CountAsync(), Is.Zero);
        }
    }

    [Test]
    public async Task Ban_ReadsTheStrictestInForce_AnUntilLiftedOneFirst()
    {
        var player = await SeedUser();
        var staff = await SeedUser();
        await Service().GiveAsync(player.Id, "Short", StrikeBan.For(TimeSpan.FromHours(1)), staff.Id);
        await Service().GiveAsync(player.Id, "Long", StrikeBan.For(TimeSpan.FromDays(2)), staff.Id);

        var longest = await Ban(player);
        await Service().GiveAsync(player.Id, "Until lifted", StrikeBan.UntilLifted, staff.Id);
        var forever = await Ban(player);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(longest, Is.EqualTo(new QueueBan(new DateTime(2026, 12, 4, 12, 0, 0, DateTimeKind.Utc), "Long")));
            Assert.That(forever, Is.EqualTo(new QueueBan(null, "Until lifted")));
        }
    }

    [Test]
    public async Task LiftAsync_LiftsOneBan_ThenSaysThereIsNoneInForce()
    {
        var player = await SeedUser();
        var staff = await SeedUser("Staffer");
        var strike = (await Service().GiveAsync(player.Id, "Trolling", StrikeBan.UntilLifted, staff.Id))!.Strike;
        var warning = (await Service().GiveAsync(player.Id, "Warning", StrikeBan.None, staff.Id))!.Strike;

        var lifted = await Service().LiftAsync(strike.StrikeID, staff.Id);
        var again = await Service().LiftAsync(strike.StrikeID, staff.Id);
        var ofWarning = await Service().LiftAsync(warning.StrikeID, staff.Id);
        var missing = await Service().LiftAsync(99_999, staff.Id);

        var history = await Service().ListAsync(player.Id);
        using (Assert.EnterMultipleScope())
        {
            Assert.That((lifted, again, ofWarning, missing), Is.EqualTo((LiftResult.Lifted, LiftResult.NoBanInForce, LiftResult.NoBanInForce, LiftResult.NoSuchStrike)));
            Assert.That(await Ban(player), Is.Null);
            Assert.That(history.Single(s => s.StrikeID == strike.StrikeID), Has.Property(nameof(PlayerStrikeDto.LiftedByName)).EqualTo("Staffer").And.Property(nameof(PlayerStrikeDto.BanInForce)).False);
        }
    }

    [Test]
    public async Task LiftBansAsync_LiftsEveryBanInForce_AndCountsThem()
    {
        var player = await SeedUser();
        var staff = await SeedUser();
        await Service().GiveAsync(player.Id, "One", StrikeBan.UntilLifted, staff.Id);
        await Service().GiveAsync(player.Id, "Two", StrikeBan.For(TimeSpan.FromDays(1)), staff.Id);
        await Service().GiveAsync(player.Id, "Three", StrikeBan.None, staff.Id);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(await Service().LiftBansAsync(player.Id, staff.Id), Is.EqualTo(2));
            Assert.That(await Ban(player), Is.Null);
            Assert.That(await Service().LiftBansAsync(player.Id, staff.Id), Is.Zero);
            Assert.That(await Service().LiftBansAsync(99_999, staff.Id), Is.Null);
        }
    }

    [Test]
    public async Task ListAsync_IsTheirHistory_NewestFirst_AndNobodyElses()
    {
        var player = await SeedUser();
        var other = await SeedUser();
        var staff = await SeedUser("Staffer");
        await Service().GiveAsync(player.Id, "First", StrikeBan.None, staff.Id);
        _time.Advance(TimeSpan.FromMinutes(5));
        await Service().GiveAsync(player.Id, "Second", StrikeBan.For(TimeSpan.FromHours(1)), staff.Id);
        await Service().GiveAsync(other.Id, "Not theirs", StrikeBan.None, staff.Id);

        var history = await Service().ListAsync(player.Id);

        Assert.That(history.Select(s => (s.Reason, s.GivenByName)), Is.EqualTo(new[] { ("Second", "Staffer"), ("First", "Staffer") }));
    }

    [Test]
    public async Task ABan_RefusesTheJoin_WithWhyAndUntilWhen_OnTheRepositoryAndMembership()
    {
        var player = await SeedUser();
        var staff = await SeedUser();
        await Service().GiveAsync(player.Id, "No show", StrikeBan.For(TimeSpan.FromHours(3)), staff.Id);
        var repository = new QueueRepository(Context, _time);
        var membership = new QueueMembership(repository, Context);

        Context.ChangeTracker.Clear();
        var state = await repository.PlayerState(player.Id);
        var joined = await membership.Join(player.Id);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(state!.Ban, Is.Not.Null);
            Assert.That(joined.Result, Is.EqualTo(QueueJoinResult.Banned));
            Assert.That(QueueMessages.For(joined), Does.Contain("No show").And.Contain("<t:"));
            Assert.That(await Context.QueuedPlayer.CountAsync(), Is.Zero);
        }
    }
}
