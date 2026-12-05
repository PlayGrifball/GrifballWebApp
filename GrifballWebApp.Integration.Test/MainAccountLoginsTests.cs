using GrifballWebApp.Application.Identity;
using GrifballWebApp.Application.Profile;
using GrifballWebApp.Domain.Players;
using GrifballWebApp.Domain.Shared;
using GrifballWebApp.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using NSubstitute;

namespace GrifballWebApp.Integration.Test;

/// <summary>
/// A user's main Xbox and Discord accounts are always ones they can sign in with (<see cref="MainAccountLogins"/>): whatever
/// sets one, the login is there after the save.
/// </summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class MainAccountLoginsTests
{
    private GrifballContext _context;

    [SetUp]
    public async Task Setup()
    {
        _context = await TestDatabase.NewGrifballContext();
        _context.XboxUsers.AddRange(XboxUser.FromXbox(100, "One"), XboxUser.FromXbox(200, "Two"));
        _context.DiscordUsers.AddRange(DiscordUser.FromDiscord(7, "seven"), DiscordUser.FromDiscord(8, "eight"));
        await _context.SaveChangesAsync();
    }

    [TearDown]
    public async Task TearDown() => await _context.DropDatabaseAndDispose();

    private async Task<List<(string Provider, string Key)>> LoginsOf(User user)
    {
        await using var fresh = _context.NewContextLike();
        return (await fresh.UserLogins.AsNoTracking().Where(l => l.UserId == user.Id).OrderBy(l => l.LoginProvider).ThenBy(l => l.ProviderKey).ToListAsync())
            .Select(l => (l.LoginProvider, l.ProviderKey)).ToList();
    }

    [Test]
    public async Task ANewAccountWithItsMainAccounts_CanSignInWithBoth()
    {
        var user = User.Seed(userName: "alice", xboxUserID: 100, discordUserID: 7);
        _context.Users.Add(user);
        await _context.SaveChangesAsync();

        Assert.That(await LoginsOf(user), Is.EqualTo(new[] { ("Discord", "7"), ("Xbox", "100") }));
    }

    [Test]
    public async Task TyingAndLinkingLater_AddsEachLogin_Once()
    {
        var user = User.Seed(userName: "alice");
        _context.Users.Add(user);
        await _context.SaveChangesAsync();
        Assert.That(await LoginsOf(user), Is.Empty);

        user.TieToXbox(100);
        user.LinkDiscord(7);
        await _context.SaveChangesAsync();
        user.Rename("Alice");
        await _context.SaveChangesAsync();

        Assert.That(await LoginsOf(user), Is.EqualTo(new[] { ("Discord", "7"), ("Xbox", "100") }));
    }

    [Test]
    public async Task ChangingTheMain_KeepsTheOldLogin_SoTheyHaveTwo()
    {
        var user = User.Seed(userName: "alice", xboxUserID: 100);
        _context.Users.Add(user);
        await _context.SaveChangesAsync();

        user.UntieXbox();
        user.TieToXbox(200);
        await _context.SaveChangesAsync();

        Assert.That(await LoginsOf(user), Is.EqualTo(new[] { ("Xbox", "100"), ("Xbox", "200") }));
    }

    [Test]
    public async Task AnAccountTakenFromAnother_TakesItsLoginToo()
    {
        var first = User.Seed(userName: "first", xboxUserID: 100);
        var second = User.Seed(userName: "second");
        _context.Users.AddRange(first, second);
        await _context.SaveChangesAsync();

        // Taking another's sign-in is explicit: off their main first, then taken
        first.UntieXbox();
        await _context.TakeSignIn(second, "Xbox", "100");
        second.TieToXbox(100);
        await _context.SaveChangesAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(await LoginsOf(first), Is.Empty);
            Assert.That(await LoginsOf(second), Is.EqualTo(new[] { ("Xbox", "100") }));
        }
    }

    [Test]
    public async Task ASaveThatIsNotAsync_KeepsTheRuleToo()
    {
        var user = User.Seed(userName: "alice", discordUserID: 7);
        _context.Users.Add(user);
        // The sync path of the rule, on purpose
#pragma warning disable VSTHRD103, S6966
        _context.SaveChanges();
        user.TieToXbox(100);
        _context.SaveChanges();
#pragma warning restore VSTHRD103, S6966

        Assert.That(await LoginsOf(user), Is.EqualTo(new[] { ("Discord", "7"), ("Xbox", "100") }));
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task ALoginIsNeverDeletedFromUnderItsMain_ButIsOnceTheMainIsCleared(bool async)
    {
        var user = User.Seed(userName: "alice", xboxUserID: 100);
        _context.Users.Add(user);
        await _context.SaveChangesAsync();
        var login = await _context.UserLogins.SingleAsync(l => l.UserId == user.Id);

        _context.UserLogins.Remove(login);
#pragma warning disable VSTHRD103, S6966
        if (async)
            await Assert.ThrowsAsync<MainAccountRuleException>(() => _context.SaveChangesAsync());
        else
            Assert.Throws<MainAccountRuleException>(() => _context.SaveChanges());
#pragma warning restore VSTHRD103, S6966
        user.UntieXbox();
        await _context.SaveChangesAsync();

        Assert.That(await LoginsOf(user), Is.Empty);
    }

    [Test]
    public async Task AUserDeletedWithItsLogins_IsNoBreachOfTheRule()
    {
        var user = User.Seed(userName: "alice", xboxUserID: 100);
        _context.Users.Add(user);
        await _context.SaveChangesAsync();

        _context.UserLogins.RemoveRange(await _context.UserLogins.Where(l => l.UserId == user.Id).ToListAsync());
        _context.Users.Remove(user);
        await _context.SaveChangesAsync();

        Assert.That(await _context.Users.AnyAsync(u => u.Id == user.Id), Is.False);
    }

    [Test]
    public async Task APlaceholder_HasTheLoginOfItsMain_ForItsPersonToSignIn()
    {
        var placeholder = User.ImportPlaceholder("historical:One", "One", 100);
        _context.Users.Add(placeholder);
        await _context.SaveChangesAsync();
        Assert.That(await LoginsOf(placeholder), Is.EqualTo(new[] { ("Xbox", "100") }));

        placeholder.LinkDiscord(7);
        await _context.SaveChangesAsync();
        placeholder.BecomeRealUser();
        await _context.SaveChangesAsync();

        Assert.That(await LoginsOf(placeholder), Is.EqualTo(new[] { ("Discord", "7"), ("Xbox", "100") }));
    }

    [Test]
    public async Task APlaceholderOfAnAccountSomeoneSignsInWith_LeavesThemTheSignIn()
    {
        var person = User.Seed(userName: "person", xboxUserID: 100);
        _context.Users.Add(person);
        await _context.SaveChangesAsync();
        person.UntieXbox();
        await _context.SaveChangesAsync();

        var placeholder = User.ImportPlaceholder("historical:One", "One", 100, signInTaken: true);
        _context.Users.Add(placeholder);
        await _context.SaveChangesAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(await LoginsOf(person), Is.EqualTo(new[] { ("Xbox", "100") }));
            Assert.That(await LoginsOf(placeholder), Is.Empty);
        }
    }

    [Test]
    public async Task AMerge_LeavesTheKeptAccountWithTheLoginOfItsMain()
    {
        var kept = User.Seed(userName: "kept");
        var placeholder = User.ImportPlaceholder("historical:One", "One", 100);
        _context.Users.AddRange(kept, placeholder);
        await _context.SaveChangesAsync();

        await new UserMergeService(_context, Substitute.For<ICurrentUserService>()).Merge(kept.Id, placeholder.Id);

        Assert.That(await LoginsOf(kept), Is.EqualTo(new[] { ("Xbox", "100") }));
    }

    [Test]
    public async Task TheMigrations_GiveExistingAccountsTheirLogins_PlaceholdersToo()
    {
        var real = User.Seed(userName: "real", xboxUserID: 100, discordUserID: 7);
        var placeholder = User.ImportPlaceholder("historical:Two", "Two", 200);
        _context.Users.AddRange(real, placeholder);
        await _context.SaveChangesAsync();
        // As the accounts were before: the columns alone, and one login somebody already had
        await _context.Database.ExecuteSqlRawAsync(TestDatabase.Provider == DatabaseProvider.Sqlite
            ? "DELETE FROM \"UserLogins\" WHERE \"LoginProvider\" = 'Xbox'"
            : TestDatabase.Provider == DatabaseProvider.Postgres ? "DELETE FROM \"Auth\".\"UserLogins\" WHERE \"LoginProvider\" = 'Xbox'"
            : "DELETE FROM [Auth].[UserLogins] WHERE [LoginProvider] = 'Xbox'");
        var migrator = _context.GetService<IMigrator>();
        var migrations = _context.Database.GetMigrations().ToList();
        var mine = migrations.Single(m => m.EndsWith("_MainAccountLogins"));

        await migrator.MigrateAsync(migrations[migrations.IndexOf(mine) - 1]);
        await migrator.MigrateAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(await LoginsOf(real), Is.EqualTo(new[] { ("Discord", "7"), ("Xbox", "100") }));
            Assert.That(await LoginsOf(placeholder), Is.EqualTo(new[] { ("Xbox", "200") }));
        }
    }


    [TestCase(false)]
    [TestCase(true)]
    public async Task AMergeThatKeepsItsSource_LeavesTheSourceTheLoginOfAMainItKeeps(bool discord)
    {
        var kept = User.Seed(userName: "kept");
        var source = User.Seed(userName: "source", xboxUserID: discord ? null : 100, discordUserID: discord ? 7 : null);
        _context.Users.AddRange(kept, source);
        await _context.SaveChangesAsync();

        await new UserMergeService(_context, Substitute.For<ICurrentUserService>())
            .Merge(kept.Id, source.Id, new MergeOptions { DeleteMergeFrom = false, TransferXbox = false, TransferDiscord = false });

        using (Assert.EnterMultipleScope())
        {
            Assert.That(await LoginsOf(source), Has.Count.EqualTo(1), "It is their main still: they sign in with it");
            Assert.That(await LoginsOf(kept), Is.Empty);
        }
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task AMergeThatRemovesItsSource_WithoutMovingItsMain_StillMovesTheLogin(bool discord)
    {
        var kept = User.Seed(userName: "kept");
        var source = User.Seed(userName: "source", xboxUserID: discord ? null : 100, discordUserID: discord ? 7 : null);
        _context.Users.AddRange(kept, source);
        await _context.SaveChangesAsync();

        await new UserMergeService(_context, Substitute.For<ICurrentUserService>())
            .Merge(kept.Id, source.Id, new MergeOptions { TransferXbox = false, TransferDiscord = false });

        Assert.That(await LoginsOf(kept), Has.Count.EqualTo(1));
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task ALoginIsNeverMovedFromUnderItsMain(bool async)
    {
        var owner = User.Seed(userName: "owner", xboxUserID: 100);
        var other = User.Seed(userName: "other");
        _context.Users.AddRange(owner, other);
        await _context.SaveChangesAsync();

        var login = await _context.UserLogins.SingleAsync(l => l.ProviderKey == "100");
        login.UserId = other.Id;

        if (async)
            await Assert.ThrowsAsync<MainAccountRuleException>(() => _context.SaveChangesAsync());
        else
#pragma warning disable VSTHRD103, S6966 // The sync path of the rule, on purpose
            Assert.Throws<MainAccountRuleException>(() => _context.SaveChanges());
#pragma warning restore VSTHRD103, S6966
    }

    [Test]
    public async Task ASaveThatSetsAMainWithoutItsLogin_IsRefused_NeverRepaired()
    {
        var user = User.Seed(userName: "alice");
        _context.Users.Add(user);
        await _context.SaveChangesAsync();
        // Past the user's own methods, which give the login with the account
        _context.Entry(user).Property(u => u.XboxUserID).CurrentValue = 100;

        await Assert.ThrowsAsync<MainAccountRuleException>(() => _context.SaveChangesAsync());
    }

    [Test]
    public async Task TheMigration_GivesAMainsSignInToItsAccount_WhenAnotherHadIt()
    {
        var holder = User.Seed(userName: "holder", discordUserID: 8);
        var signer = User.Seed(userName: "signer");
        _context.Users.AddRange(holder, signer);
        await _context.SaveChangesAsync();
        // As it could be before: the bot linked the Discord account to one user, and another signed in with it
        var table = TestDatabase.Provider == DatabaseProvider.Sqlite ? "\"UserLogins\""
            : TestDatabase.Provider == DatabaseProvider.Postgres ? "\"Auth\".\"UserLogins\"" : "[Auth].[UserLogins]";
        var update = TestDatabase.Provider == DatabaseProvider.SqlServer
            ? $"UPDATE {table} SET [UserId] = {{0}} WHERE [ProviderKey] = '8'"
            : $"UPDATE {table} SET \"UserId\" = {{0}} WHERE \"ProviderKey\" = '8'";
        await _context.Database.ExecuteSqlRawAsync(update, signer.Id);
        var migrator = _context.GetService<IMigrator>();
        var migrations = _context.Database.GetMigrations().ToList();
        var mine = migrations.Single(m => m.EndsWith("_MainAccountLogins"));

        await migrator.MigrateAsync(migrations[migrations.IndexOf(mine) - 1]);
        await migrator.MigrateAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(await LoginsOf(holder), Is.EqualTo(new[] { ("Discord", "8") }));
            Assert.That(await LoginsOf(signer), Is.Empty);
        }
    }
}
