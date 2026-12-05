using GrifballWebApp.Application.Historical;
using GrifballWebApp.Application.Identity;
using GrifballWebApp.Application.Profile;
using GrifballWebApp.Domain.Archive;
using GrifballWebApp.Domain.Players;
using GrifballWebApp.Domain.Shared;
using GrifballWebApp.Infrastructure;
using GrifballWebApp.Server.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace GrifballWebApp.Integration.Test;

/// <summary>Taking over a placeholder, and taking one in when a signed-in person links its sign-in, on the real stores.</summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class PlaceholderTakeoverTests
{
    private GrifballContext _context;
    private UserManager<User> _userManager;
    private IPlaceholderTakeover _takeover;

    [SetUp]
    public async Task Setup()
    {
        _context = await TestDatabase.NewGrifballContext();
        _userManager = IdentityTestHelpers.NewUserManager(_context);
        _takeover = IdentityTestHelpers.NewTakeover(_context, _userManager);
        _context.XboxUsers.Add(XboxUser.FromXbox(100, "One"));
        _context.DiscordUsers.Add(DiscordUser.FromDiscord(7, "seven"));
        await _context.SaveChangesAsync();
    }

    [TearDown]
    public async Task TearDown()
    {
        _userManager.Dispose();
        await _context.DropDatabaseAndDispose();
    }

    private async Task<User> Add(User user)
    {
        _context.Users.Add(user);
        await _context.SaveChangesAsync();
        return user;
    }

    [Test]
    public async Task ARealUser_OrNobody_IsLeftAlone()
    {
        var real = await Add(User.Seed(userName: "real", normalizedUserName: "REAL"));

        var forReal = await _takeover.TakeOver(real.Id, "other", null);
        var forNobody = await _takeover.TakeOver(real.Id + 1000, "other", null);

        using (Assert.EnterMultipleScope())
        {
            Assert.That((forReal, forNobody), Is.EqualTo(((string?)null, (string?)null)));
            Assert.That((await _context.Users.SingleAsync(u => u.Id == real.Id)).UserName, Is.EqualTo("real"));
        }
    }

    [Test]
    public async Task AFailedStep_LeavesThePlaceholderAsItWas()
    {
        var placeholder = await Add(User.ImportPlaceholder("historical:One", "One", 100));
        _context.ChangeTracker.Clear();
        // Identity refuses to save an account with no email, once it is told to require one
        _userManager.Options.User.RequireUniqueEmail = true;

        var refusal = await _takeover.TakeOver(placeholder.Id, "one", null);

        _context.ChangeTracker.Clear();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(refusal, Is.EqualTo("Failed to add role"));
            Assert.That((await _context.Users.SingleAsync(u => u.Id == placeholder.Id)).IsDummyUser, Is.True);
        }
    }

    [Test]
    public async Task AnAccountThatCantBeSetUp_LeavesThePlaceholderAsItWas()
    {
        var placeholder = await Add(User.ImportPlaceholder("historical:One", "One", 100));
        var player = await _context.Roles.SingleAsync(r => r.Name == SiteRoles.Player);
        _context.UserRoles.Add(new UserRole { UserId = placeholder.Id, RoleId = player.Id });
        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();
        _userManager.Options.User.RequireUniqueEmail = true;

        var refusal = await _takeover.TakeOver(placeholder.Id, "one", null);

        Assert.That(refusal, Is.EqualTo("Failed to set up the account"));
    }

    [Test]
    public async Task APlaceholdersDiscord_AddedAsAnothersMain_MergesThePlaceholderIn()
    {
        var user = await Add(User.Seed(userName: "person"));
        var placeholder = await Add(Placeholder());
        _context.ChangeTracker.Clear();
        var mains = new MainAccountService(_context, Substitute.For<GrifballWebApp.Application.HaloInfinite.IGetsertXboxUserService>(),
            new UserMergeService(_context, Substitute.For<ICurrentUserService>()), new GamertagMatching(_context));

        // A context of its own, as a request has: a refusal rolls its transaction back, and the context is done with
        await using var first = _context.NewContextLike();
        var besides = await new MainAccountService(first, Substitute.For<GrifballWebApp.Application.HaloInfinite.IGetsertXboxUserService>(),
            new UserMergeService(first, Substitute.For<ICurrentUserService>()), new GamertagMatching(first)).AddLogin(user.Id, "Discord", "7", main: false);
        var refusal = await mains.AddLogin(user.Id, "Discord", "7", main: true);

        _context.ChangeTracker.Clear();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(besides, Does.Contain("sign-in of another user"), "Only as their main is it taken from the placeholder");
            Assert.That(refusal, Is.Null);
            Assert.That((await _context.Users.SingleAsync(u => u.Id == user.Id)).DiscordUserID, Is.EqualTo(7));
            Assert.That((await _context.UserLogins.SingleAsync(l => l.ProviderKey == "7")).UserId, Is.EqualTo(user.Id));
            Assert.That(await _context.Users.AnyAsync(u => u.Id == placeholder.Id), Is.False);
        }
    }

    [Test]
    public async Task APlaceholderWithASecondXboxLogin_IsKeptByThePickupCleanup()
    {
        var placeholder = await Add(User.ImportPlaceholder("historical:One", "One", 100));
        _context.UserLogins.Add(new UserLogin { UserId = placeholder.Id, LoginProvider = "Xbox", ProviderKey = "999" });
        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();

        Assert.That(await new XboxPlaceholderCleanup(_context).RemoveAsync(), Is.Empty);
    }

    [Test]
    public async Task APlaceholdersMain_NeedsItsLoginWhenNobodyHasIt_AndItsLoginStaysFromAnotherPlaceholder()
    {
        var first = await Add(User.ImportPlaceholder("historical:One", "One", 100));
        var second = await Add(User.ImportPlaceholder("historical:Two", "Two", null));
        var login = await _context.UserLogins.SingleAsync(l => l.UserId == first.Id);
        login.UserId = second.Id;
        await Assert.ThrowsAsync<MainAccountRuleException>(() => _context.SaveChangesAsync());
        _context.ChangeTracker.Clear();

        var untied = await _context.Users.SingleAsync(u => u.Id == second.Id);
        _context.Entry(untied).Property(u => u.DiscordUserID).CurrentValue = 7;

        await Assert.ThrowsAsync<MainAccountRuleException>(() => _context.SaveChangesAsync());
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task AProvenAccountsPastThatCantBeJoined_UndoesTheTakeover(bool conflict)
    {
        var account = await _context.XboxUsers.Include(x => x.PastGamertags).SingleAsync(x => x.XboxUserID == 100);
        account.RecordPastGamertag("Before", null, null, GamertagHistorySource.Manual);
        var placeholder = await Add(User.ImportPlaceholder("historical:One", "One", 100));
        await Add(User.ImportPlaceholder("historical:Before", "Before", null));
        _context.ChangeTracker.Clear();
        var merges = Substitute.For<IUserMergeService>();
        merges.Merge(default, default, default, default).ThrowsAsyncForAnyArgs(conflict ? new MergeConflictException("Both played.") : new InvalidOperationException("boom"));
        var takeover = new PlaceholderTakeover(_userManager, _context, merges, new GamertagMatching(_context), TimeProvider.System, NullLogger<PlaceholderTakeover>.Instance);

        if (conflict)
            Assert.That(await takeover.TakeOver(placeholder.Id, "one", 100), Does.Contain("could not be merged"));
        else
            await Assert.ThrowsAsync<InvalidOperationException>(() => takeover.TakeOver(placeholder.Id, "one", 100));

        _context.ChangeTracker.Clear();
        Assert.That((await _context.Users.SingleAsync(u => u.Id == placeholder.Id)).IsDummyUser, Is.True);
    }

    [Test]
    public async Task AnXboxMainSomeoneElseSignsInWith_IsLetGo_AndNoNameGivenUsesTheDisplayName()
    {
        var other = await Add(User.Seed(userName: "other"));
        _context.UserLogins.Add(new UserLogin { UserId = other.Id, LoginProvider = "Xbox", ProviderKey = "100" });
        await _context.SaveChangesAsync();
        var placeholder = await Add(User.ImportPlaceholder("historical:One", "One", 100, signInTaken: true));
        _context.ChangeTracker.Clear();

        var refusal = await _takeover.TakeOver(placeholder.Id, null, null);

        _context.ChangeTracker.Clear();
        var taken = await _context.Users.SingleAsync(u => u.Id == placeholder.Id);
        Assert.That((refusal, taken.UserName, taken.XboxUserID), Is.EqualTo(((string?)null, "One", (long?)null)));
    }

    [Test]
    public async Task APlaceholdersLogin_AddedToAnotherWithoutMakingItMain_IsRefused_AndThePickupCleanupKeepsAPlaceholderWithAnotherLogin()
    {
        var user = await Add(User.Seed(userName: "person"));
        var placeholder = await Add(User.ImportPlaceholder("historical:One", "One", 100));
        _context.UserLogins.Add(new UserLogin { UserId = placeholder.Id, LoginProvider = "Discord", ProviderKey = "7" });
        await _context.SaveChangesAsync();
        var mains = new MainAccountService(_context, Substitute.For<GrifballWebApp.Application.HaloInfinite.IGetsertXboxUserService>(),
            Substitute.For<IUserMergeService>(), new GamertagMatching(_context));

        var refusal = await mains.AddLogin(user.Id, "Discord", "7", main: false);
        var removed = await new XboxPlaceholderCleanup(_context).RemoveAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(refusal, Does.Contain("sign-in of another user"));
            Assert.That(removed, Is.Empty);
        }
    }

    [Test]
    public async Task AMainSomeoneElseSignsInWith_StaysTheirs_AndPendingClaimsAreSettled()
    {
        var other = await Add(User.Seed(userName: "other"));
        _context.UserLogins.Add(new UserLogin { UserId = other.Id, LoginProvider = "Discord", ProviderKey = "7" });
        await _context.SaveChangesAsync();
        var placeholder = User.ImportPlaceholder("historical:One", "One", 100);
        await Add(placeholder);
        await _context.Database.ExecuteSqlRawAsync(TestDatabase.Provider == DatabaseProvider.SqlServer
            ? "UPDATE [Auth].[Users] SET [DiscordUserID] = 7 WHERE [UserName] = 'historical:One'"
            : TestDatabase.Provider == DatabaseProvider.Postgres ? "UPDATE \"Auth\".\"Users\" SET \"DiscordUserID\" = 7 WHERE \"UserName\" = 'historical:One'"
            : "UPDATE \"Users\" SET \"DiscordUserID\" = 7 WHERE \"UserName\" = 'historical:One'");
        _context.GamertagClaims.Add(GamertagClaim.FromXuidLookup(100, "One", "ONE", placeholder.Id, "One", DateTime.UtcNow));
        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();

        var refusal = await _takeover.TakeOver(placeholder.Id, "one", 100);

        _context.ChangeTracker.Clear();
        var taken = await _context.Users.SingleAsync(u => u.Id == placeholder.Id);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(refusal, Is.Null);
            Assert.That((taken.IsDummyUser, taken.DiscordUserID, taken.XboxUserID), Is.EqualTo((false, (long?)null, (long?)100)));
            Assert.That((await _context.UserLogins.SingleAsync(l => l.ProviderKey == "7")).UserId, Is.EqualTo(other.Id));
            Assert.That((await _context.GamertagClaims.SingleAsync()).Status, Is.EqualTo(GamertagClaimStatus.Approved));
        }
    }

    private DiscordAccountLinkService Links(IUserMergeService? merges = null)
        => new(_context, NullLogger<DiscordAccountLinkService>.Instance, merges ?? new UserMergeService(_context, Substitute.For<ICurrentUserService>()));

    private static User Placeholder()
    {
        var placeholder = User.ImportPlaceholder("historical:Two", "Two", null);
        placeholder.LinkDiscord(7);
        return placeholder;
    }

    [Test]
    public async Task Absorb_BringsNoSignInThatWasNotProved()
    {
        _context.XboxUsers.Add(XboxUser.FromXbox(200, "Mine"));
        var user = await Add(User.Seed(userName: "person", xboxUserID: 200));
        var placeholder = User.ImportPlaceholder("historical:One", "One", 100);
        placeholder.LinkDiscord(7);
        await Add(placeholder);

        var absorbed = await Links().AbsorbPlaceholderAsync(user, placeholder, "Discord");

        _context.ChangeTracker.Clear();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(absorbed, Is.True);
            Assert.That(await _context.UserLogins.AnyAsync(l => l.ProviderKey == "100"), Is.False, "nobody proved the placeholder's Xbox account");
            Assert.That((await _context.UserLogins.SingleAsync(l => l.ProviderKey == "7")).UserId, Is.EqualTo(user.Id));
        }
    }

    [Test]
    public async Task ADummyASysadminMarked_IsNotTakenOver()
    {
        var marked = User.Seed(userName: "marked", normalizedUserName: "MARKED", xboxUserID: 100);
        marked.BecomeDummy();
        await Add(marked);

        var refusal = await _takeover.TakeOver(marked.Id, "other", null);

        _context.ChangeTracker.Clear();
        var after = await _context.Users.SingleAsync(u => u.Id == marked.Id);
        Assert.That((refusal, after.IsDummyUser, after.UserName), Is.EqualTo(((string?)null, true, "marked")));
    }

    [Test]
    public async Task APlaceholderWithARoleOfItsOwn_IsNotTakenOver()
    {
        var placeholder = await Add(User.ImportPlaceholder("historical:One", "One", 100));
        var role = await _context.Roles.FirstAsync(r => r.Name != SiteRoles.Player);
        _context.UserRoles.Add(new UserRole { UserId = placeholder.Id, RoleId = role.Id });
        await _context.SaveChangesAsync();

        var refusal = await _takeover.TakeOver(placeholder.Id, "one", null);

        Assert.That(refusal, Is.EqualTo(PlaceholderTakeover.NeedsSysadmin));
    }

    [Test]
    public async Task APlaceholdersSignIn_GivenToARealAccount_IsSaved()
    {
        var placeholder = await Add(User.ImportPlaceholder("historical:One", "One", 100));
        var real = await Add(User.Seed(userName: "real"));
        var login = await _context.UserLogins.SingleAsync(l => l.UserId == placeholder.Id);

        placeholder.GiveSignInTo(login, real);
        await _context.SaveChangesAsync();

        _context.ChangeTracker.Clear();
        Assert.That((await _context.UserLogins.SingleAsync(l => l.ProviderKey == "100")).UserId, Is.EqualTo(real.Id));
    }

    [Test]
    public async Task Absorb_RefusesARealHolder_AndALockedPlaceholder()
    {
        var user = await Add(User.Seed(userName: "person"));
        var real = await Add(User.Seed(userName: "real"));
        var locked = Placeholder();
        locked.LockoutEnd = DateTimeOffset.UtcNow.AddYears(1);
        await Add(locked);

        var ofReal = await Links().AbsorbPlaceholderAsync(user, real, "Discord");
        var ofLocked = await Links().AbsorbPlaceholderAsync(user, locked, "Discord");

        using (Assert.EnterMultipleScope())
        {
            Assert.That((ofReal, ofLocked), Is.EqualTo((false, false)));
            Assert.That(await _context.Users.CountAsync(), Is.EqualTo(3));
        }
    }

    [Test]
    public async Task Absorb_AMergeThatConflicts_IsRefused_AndLinkingSaysTheLoginIsAnothers()
    {
        var user = await Add(User.Seed(userName: "person", normalizedUserName: "PERSON"));
        var placeholder = await Add(Placeholder());
        var merges = Substitute.For<IUserMergeService>();
        merges.Merge(default, default, default, default).ThrowsAsyncForAnyArgs(new MergeConflictException("Both played."));
        var service = new ExternalLoginService(_userManager, Links(merges));

        var result = await service.Link(user.Id, new UserLoginInfo("Discord", "7", "Discord"));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.EqualTo(LinkLoginResult.LinkedToAnotherUser));
            Assert.That((await _userManager.FindByLoginAsync("Discord", "7"))?.Id, Is.EqualTo(placeholder.Id));
        }
    }
}
