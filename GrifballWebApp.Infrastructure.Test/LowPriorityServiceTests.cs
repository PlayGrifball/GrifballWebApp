using GrifballWebApp.Application.Matchmaking;
using GrifballWebApp.Application.Discord;
using GrifballWebApp.Domain.Players;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace GrifballWebApp.Infrastructure.Test;

/// <summary><see cref="LowPriorityService"/> on a real (temp-file SQLite) GrifballContext: no database server, host or network.</summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class LowPriorityServiceTests : SqliteContextFixture
{
    private static readonly DiscordOptions Rules = new() { KFactor = 32 };

    private LowPriorityService Service() => new(Context, new ContextDatabaseLocks(Context), Options.Create(Rules));

    private async Task<User> SeedUser(string gamertag, long xuid)
    {
        var user = User.Seed(userName: gamertag.ToLowerInvariant(), xboxUser: XboxUser.FromXbox(xuid, gamertag));
        Context.Users.Add(user);
        await Context.SaveChangesAsync();
        Context.ChangeTracker.Clear();
        return user;
    }

    [Test]
    public async Task SetAsync_GivesTheGames_ForfeitsALoss_AndSavesIt()
    {
        var user = await SeedUser("Alice", 1);

        var change = await Service().SetAsync(user.Id, 3);

        Context.ChangeTracker.Clear();
        var saved = await Context.Users.SingleAsync(u => u.Id == user.Id);
        using (Assert.EnterMultipleScope())
        {
            Assert.That((change!.Result, change.MmrForfeited), Is.EqualTo((LowPriorityResult.Given, 20)));
            Assert.That((saved.LowPriorityGames, saved.Losses, saved.MMR), Is.EqualTo((3, 1, User.StartingMMR - 20)));
            // The forfeit's MMR is kept with it
            Assert.That(await Context.MmrChanges.Select(c => new { c.UserID, c.Reason, c.MmrBefore, c.MmrAfter }).SingleAsync(),
                Is.EqualTo(new { UserID = user.Id, Reason = MmrChangeReason.LowPriorityForfeit, MmrBefore = User.StartingMMR, MmrAfter = User.StartingMMR - 20 }));
        }
    }

    [Test]
    public async Task SetAsync_NoSuchUser_IsNull_AndGamesOutOfRangeAreRefused()
    {
        var missing = await Service().SetAsync(12345, 2);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(missing, Is.Null);
            Assert.That(() => Service().SetAsync(1, -1), Throws.InstanceOf<ArgumentOutOfRangeException>());
            Assert.That(() => Service().SetAsync(1, User.MaxLowPriorityGames + 1), Throws.InstanceOf<ArgumentOutOfRangeException>());
        }
    }

    [Test]
    public async Task SetAsync_AUserWithNoXboxAccount_IsNoPlayer_AndKeepsTheirRecord()
    {
        var placeholder = User.Seed(userName: "historical:Old Tag", isDummyUser: true);
        Context.Users.Add(placeholder);
        await Context.SaveChangesAsync();
        Context.ChangeTracker.Clear();

        var change = await Service().SetAsync(placeholder.Id, 3);

        var saved = await Context.Users.AsNoTracking().SingleAsync(u => u.Id == placeholder.Id);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(change, Is.Null, "It can never queue: no penalty, no forfeit");
            Assert.That((saved.LowPriorityGames, saved.Losses, saved.MMR), Is.EqualTo((0, 0, User.StartingMMR)));
        }
    }

    [Test]
    public async Task ListAsync_OnlyThoseOnIt_MostGamesLeftFirst_ThenByName()
    {
        var bob = await SeedUser("bob", 1);
        var alice = await SeedUser("Alice", 2);
        var carol = await SeedUser("Carol", 3);
        await SeedUser("Dave", 4);
        await Service().SetAsync(bob.Id, 2);
        await Service().SetAsync(alice.Id, 2);
        await Service().SetAsync(carol.Id, 5);

        var list = await Service().ListAsync();

        Assert.That(list.Select(p => (p.Name, p.GamesLeft)), Is.EqualTo(new[] { ("Carol", 5), ("Alice", 2), ("bob", 2) }));
    }
}
