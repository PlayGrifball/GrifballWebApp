using GrifballWebApp.Application.HaloInfinite;
using GrifballWebApp.Application.Historical;
using GrifballWebApp.Application.Queries;
using GrifballWebApp.Application.Identity;
using GrifballWebApp.Application.Profile;
using GrifballWebApp.Domain.Players;
using GrifballWebApp.Domain.Shared;
using GrifballWebApp.Infrastructure;
using GrifballWebApp.Server.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace GrifballWebApp.Integration.Test;

/// <summary>
/// A user's logins are what signs them in, and one of each provider is their main (the column on the user): the user picks which,
/// and a sysadmin gives someone a login by its ID.
/// </summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class MainAccountServiceTests
{
    private GrifballContext _context;
    private UserManager<User> _userManager;
    private IGetsertXboxUserService _xboxUsers;
    private MainAccountService _service;
    private User _user;

    [SetUp]
    public async Task Setup()
    {
        _context = await TestDatabase.NewGrifballContext();
        _userManager = IdentityTestHelpers.NewUserManager(_context);
        _context.XboxUsers.AddRange(XboxUser.FromXbox(100, "One"), XboxUser.FromXbox(200, "Two"));
        _context.DiscordUsers.Add(DiscordUser.FromDiscord(7, "seven"));
        _user = User.Seed(userName: "alice", normalizedUserName: "ALICE", xboxUserID: 100, discordUserID: 7, passwordHash: "hash");
        _context.Users.Add(_user);
        await _context.SaveChangesAsync();
        _xboxUsers = Substitute.For<IGetsertXboxUserService>();
        _xboxUsers.GetsertXboxUserByXuid(Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(ci => _context.XboxUsers.FirstAsync(x => x.XboxUserID == ci.ArgAt<long>(0)));
        _service = new MainAccountService(_context, _xboxUsers, new UserMergeService(_context, Substitute.For<ICurrentUserService>()), new GamertagMatching(_context));
    }

    [TearDown]
    public async Task TearDown()
    {
        _userManager.Dispose();
        await _context.DropDatabaseAndDispose();
    }

    private async Task<User> Reload(User user)
    {
        await using var fresh = _context.NewContextLike();
        return await fresh.Users.AsNoTracking().SingleAsync(u => u.Id == user.Id);
    }

    private async Task<string> LoginsOf(User user)
    {
        await using var fresh = _context.NewContextLike();
        return string.Join(' ', (await fresh.UserLogins.AsNoTracking().Where(l => l.UserId == user.Id).ToListAsync())
            .Select(l => l.LoginProvider + ":" + l.ProviderKey).Order());
    }

    private ExternalLoginService Logins()
        => new(_userManager, new DiscordAccountLinkService(_context, Substitute.For<ILogger<DiscordAccountLinkService>>(), Substitute.For<IUserMergeService>()));

    [Test]
    public async Task ASysadmin_GivesAUserASecondXboxLogin_WithoutChangingTheirMain()
    {
        var refusal = await _service.AddLogin(_user.Id, "Xbox", " 200 ", main: false);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(refusal, Is.Null);
            Assert.That(await LoginsOf(_user), Is.EqualTo("Discord:7 Xbox:100 Xbox:200"));
            Assert.That((await Reload(_user)).XboxUserID, Is.EqualTo(100));
        }
    }

    [Test]
    public async Task ASysadmin_GivesALoginAndMakesItTheMain_AndTheOldMainStillSignsThemIn()
    {
        var refusal = await _service.AddLogin(_user.Id, "Xbox", "200", main: true);

        var saved = await Reload(_user);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(refusal, Is.Null);
            Assert.That(saved.XboxUserID, Is.EqualTo(200));
            Assert.That(await LoginsOf(_user), Is.EqualTo("Discord:7 Xbox:100 Xbox:200"), "The old main still signs them in");
        }
    }

    [Test]
    public async Task ASysadmin_GivesADiscordLoginTheBotHasNeverSeen_AsTheMain()
    {
        var refusal = await _service.AddLogin(_user.Id, "Discord", "8", main: true);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(refusal, Is.Null);
            Assert.That((await Reload(_user)).DiscordUserID, Is.EqualTo(8));
            Assert.That(await LoginsOf(_user), Is.EqualTo("Discord:7 Discord:8 Xbox:100"));
        }
    }

    [TestCase("Google", "1", MainAccountService.NoMainForProvider)]
    [TestCase("Xbox", "Some Tag", MainAccountService.NotAnId)]
    [TestCase("Xbox", "999", MainAccountService.NoSuchXbox)]
    public async Task ALoginThatCantBeGiven_IsRefused_AddingNothing(string provider, string key, string expected)
    {
        _xboxUsers.GetsertXboxUserByXuid(999, Arg.Any<CancellationToken>()).ThrowsAsync(new Exception("Failed to find user"));

        var refusal = await _service.AddLogin(_user.Id, provider, key, main: true);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(refusal, Is.EqualTo(expected));
            Assert.That(await LoginsOf(_user), Is.EqualTo("Discord:7 Xbox:100"));
        }
    }

    [Test]
    public async Task ALoginOfAnotherUser_OrForNobody_IsRefused()
    {
        var other = User.Seed(userName: "bob", normalizedUserName: "BOB", xboxUserID: 200);
        _context.Users.Add(other);
        await _context.SaveChangesAsync();

        var taken = await _service.AddLogin(_user.Id, "Xbox", "200", main: true);
        var nobody = await _service.AddLogin(99999, "Xbox", "100", main: false);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(taken, Does.Contain("another user"));
            Assert.That(nobody, Is.EqualTo("User not found"));
            Assert.That((await Reload(other)).XboxUserID, Is.EqualTo(200));
        }
    }

    [Test]
    public async Task AUser_MakesAnotherOfTheirLoginsTheMain_AndBackAgain()
    {
        await _service.AddLogin(_user.Id, "Xbox", "200", main: false);

        var first = await _service.SetMain(_user.Id, "Xbox", "200");
        var same = await _service.SetMain(_user.Id, "Xbox", "200");
        var after = (await Reload(_user)).XboxUserID;
        var back = await _service.SetMain(_user.Id, "Xbox", "100");

        using (Assert.EnterMultipleScope())
        {
            Assert.That((first, same, back), Is.EqualTo(((string?)null, (string?)null, (string?)null)));
            Assert.That(after, Is.EqualTo(200));
            Assert.That((await Reload(_user)).XboxUserID, Is.EqualTo(100));
        }
    }

    [TestCase("Xbox", "200", MainAccountService.NotTheirs)]
    [TestCase("Xbox", "x", MainAccountService.NotAnId)]
    [TestCase("Google", "1", MainAccountService.NoMainForProvider)]
    public async Task AMainThatIsNotOneOfTheirLogins_IsRefused(string provider, string key, string expected)
    {
        var refusal = await _service.SetMain(_user.Id, provider, key);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(refusal, Is.EqualTo(expected));
            Assert.That((await Reload(_user)).XboxUserID, Is.EqualTo(100));
        }
    }

    [Test]
    public async Task AMainWhoseXboxAccountCantBeLookedUp_IsRefused()
    {
        _context.UserLogins.Add(new UserLogin { UserId = _user.Id, LoginProvider = "Xbox", ProviderKey = "999", ProviderDisplayName = "Xbox" });
        await _context.SaveChangesAsync();
        _xboxUsers.GetsertXboxUserByXuid(999, Arg.Any<CancellationToken>()).ThrowsAsync(new HttpRequestException("down"));

        var refusal = await _service.SetMain(_user.Id, "Xbox", "999");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(refusal, Is.EqualTo(MainAccountService.NoSuchXbox));
            Assert.That((await Reload(_user)).XboxUserID, Is.EqualTo(100));
        }
    }

    [Test]
    public async Task AUser_MakesAnotherDiscordLoginTheMain_OneTheBotKnows_AndTheSameAgain()
    {
        _context.DiscordUsers.Add(DiscordUser.FromDiscord(8, "eight"));
        await _context.SaveChangesAsync();
        await _service.AddLogin(_user.Id, "Discord", "8", main: false);

        var first = await _service.SetMain(_user.Id, "Discord", "8");
        var same = await _service.SetMain(_user.Id, "Discord", "8");

        using (Assert.EnterMultipleScope())
        {
            Assert.That((first, same), Is.EqualTo(((string?)null, (string?)null)));
            Assert.That((await Reload(_user)).DiscordUserID, Is.EqualTo(8));
            Assert.That(await _context.DiscordUsers.CountAsync(d => d.DiscordUserID == 8), Is.EqualTo(1));
        }
    }

    [Test]
    public async Task ASysadminsRemovalOfTheMainDiscordLogin_ClearsThatMain()
    {
        var removed = await Logins().Unlink(_user.Id, "Discord", "7", bySysadmin: true);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(removed, Is.EqualTo(UnlinkLoginResult.Removed));
            Assert.That((await Reload(_user)).DiscordUserID, Is.Null);
        }
    }

    [Test]
    public async Task TheLogins_SayWhichIsTheMain_AndWhichCouldBe()
    {
        await _service.AddLogin(_user.Id, "Xbox", "200", main: false);
        _context.UserLogins.Add(new UserLogin { UserId = _user.Id, LoginProvider = "Google", ProviderKey = "g", ProviderDisplayName = "Google" });
        await _context.SaveChangesAsync();

        var logins = (await Logins().GetLogins(_user.Id))!.Logins.Select(l => (l.LoginProvider + ":" + l.ProviderKey, l.IsMain, l.CanBeMain));

        Assert.That(logins, Is.EquivalentTo(new[] { ("Discord:7", true, false), ("Xbox:100", true, false), ("Xbox:200", false, true), ("Google:g", false, false) }));
    }

    [Test]
    public async Task AUser_CantUnlinkTheirMain_ButCanAnother_AndASysadminRemovesTheMainWithItsLogin()
    {
        await _service.AddLogin(_user.Id, "Xbox", "200", main: false);
        var logins = Logins();

        var main = await logins.Unlink(_user.Id, "Xbox", "100");
        var other = await logins.Unlink(_user.Id, "Xbox", "200");
        var bySysadmin = await logins.Unlink(_user.Id, "Xbox", "100", bySysadmin: true);

        var saved = await Reload(_user);
        using (Assert.EnterMultipleScope())
        {
            Assert.That((main, other, bySysadmin), Is.EqualTo((UnlinkLoginResult.IsMain, UnlinkLoginResult.Removed, UnlinkLoginResult.Removed)));
            Assert.That(saved.XboxUserID, Is.Null, "A main account is always one they can sign in with: it went with its login");
            Assert.That(await LoginsOf(_user), Is.EqualTo("Discord:7"));
        }
    }

    [Test]
    public async Task AKeyWrittenAnotherWay_IsStoredAsTheSignInGivesIt()
    {
        var refusal = await _service.AddLogin(_user.Id, "Xbox", "000200", main: true);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(refusal, Is.Null);
            Assert.That(await LoginsOf(_user), Is.EqualTo("Discord:7 Xbox:100 Xbox:200"));
            Assert.That((await Reload(_user)).XboxUserID, Is.EqualTo(200));
        }
    }

    [Test]
    public async Task AMainHeldByAPlaceholderOfPastSeasons_MergesThePlaceholderIn()
    {
        _context.DiscordUsers.Add(DiscordUser.FromDiscord(8, "eight"));
        var xbox = User.ImportPlaceholder("historical:Two", "Two", 200);
        var discord = User.Seed(userName: "historical:Eight", isDummyUser: true, discordUserID: 8);
        _context.Users.AddRange(xbox, discord);
        await _context.SaveChangesAsync();

        var asXbox = await _service.AddLogin(_user.Id, "Xbox", "200", main: true);
        var asDiscord = await _service.AddLogin(_user.Id, "Discord", "8", main: true);

        var saved = await Reload(_user);
        await using var fresh = _context.NewContextLike();
        using (Assert.EnterMultipleScope())
        {
            Assert.That((asXbox, asDiscord), Is.EqualTo(((string?)null, (string?)null)));
            Assert.That((saved.XboxUserID, saved.DiscordUserID), Is.EqualTo(((long?)200, (long?)8)));
            Assert.That(await fresh.Users.CountAsync(u => u.IsDummyUser), Is.Zero, "Their past is theirs now");
            Assert.That(await LoginsOf(_user), Is.EqualTo("Discord:7 Discord:8 Xbox:100 Xbox:200"));
        }
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task AMainThatIsRefused_AddsNoLoginEither(bool accessToken)
    {
        _context.Users.Add(User.ImportPlaceholder("historical:Two", "Two", 200));
        await _context.SaveChangesAsync();
        var merges = Substitute.For<IUserMergeService>();
        merges.Merge(default, default, default, default).ThrowsAsyncForAnyArgs(accessToken ? new MergeDeniedToAccessTokenException() : new MergeConflictException("two teams"));
        var service = new MainAccountService(_context, _xboxUsers, merges, new GamertagMatching(_context));

        var refusal = await service.AddLogin(_user.Id, "Xbox", "200", main: true);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(refusal, accessToken ? Is.Not.Empty : Does.Contain("two teams"));
            Assert.That(await LoginsOf(_user), Is.EqualTo("Discord:7 Xbox:100"), "All or nothing");
            Assert.That((await Reload(_user)).XboxUserID, Is.EqualTo(100));
            Assert.That(_context.ChangeTracker.Entries().Count(), Is.Zero);
        }
    }

    [TestCase("Xbox", "200")]
    [TestCase("Discord", "9")]
    public async Task AMainHeldByAPlaceholderWithAnotherAccountOfTheOtherKind_IsLeftToTheMergePage(string provider, string key)
    {
        // Merging would swap alice's Discord (or Xbox) for the placeholder's, and add a sign-in for it: nobody asked for that
        _context.DiscordUsers.AddRange(DiscordUser.FromDiscord(8, "eight"), DiscordUser.FromDiscord(9, "nine"));
        _context.XboxUsers.Add(XboxUser.FromXbox(300, "Three"));
        _context.Users.AddRange(
            User.Seed(userName: "historical:Two", isDummyUser: true, xboxUserID: 200, discordUserID: 8),
            User.Seed(userName: "historical:Three", isDummyUser: true, xboxUserID: 300, discordUserID: 9));
        await _context.SaveChangesAsync();

        var refusal = await _service.AddLogin(_user.Id, provider, key, main: true);

        var saved = await Reload(_user);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(refusal, Is.EqualTo(MainAccountService.PlaceholderHasAnother));
            Assert.That((saved.XboxUserID, saved.DiscordUserID), Is.EqualTo(((long?)100, (long?)7)));
            Assert.That(await LoginsOf(_user), Is.EqualTo("Discord:7 Xbox:100"));
        }
    }

    [Test]
    public async Task AFailure_RollsBack_AndForgetsWhatItChanged()
    {
        _context.Users.Add(User.ImportPlaceholder("historical:Two", "Two", 200));
        await _context.SaveChangesAsync();
        var merges = Substitute.For<IUserMergeService>();
        merges.Merge(default, default, default, default).ThrowsAsyncForAnyArgs(new InvalidOperationException("boom"));

        await Assert.ThrowsAsync<InvalidOperationException>(() => new MainAccountService(_context, _xboxUsers, merges, new GamertagMatching(_context)).AddLogin(_user.Id, "Xbox", "200", main: true));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_context.ChangeTracker.Entries().Count(), Is.Zero);
            Assert.That(_context.Database.CurrentTransaction, Is.Null, "No transaction was left open");
            Assert.That(await LoginsOf(_user), Is.EqualTo("Discord:7 Xbox:100"));
        }
    }

    [TestCase(false, TestName = "AMainHeldByALockedPlaceholder_IsLeftToTheMergePage")]
    [TestCase(true, TestName = "AMainHeldByAPlaceholderWithStaffRoles_IsLeftToTheMergePage")]
    public async Task AMainHeldByAPlaceholderOnlyASysadminMayChange_IsLeftToTheMergePage(bool staff)
    {
        var placeholder = User.ImportPlaceholder("historical:Two", "Two", 200);
        if (!staff)
            placeholder.LockoutEnd = DateTimeOffset.UtcNow.AddYears(1);
        _context.Users.Add(placeholder);
        await _context.SaveChangesAsync();
        if (staff)
        {
            var role = await _context.Roles.FirstAsync(r => r.Name == SiteRoles.Commissioner);
            _context.UserRoles.Add(new UserRole { UserId = placeholder.Id, RoleId = role.Id });
            await _context.SaveChangesAsync();
        }

        var refusal = await _service.AddLogin(_user.Id, "Xbox", "200", main: true);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(refusal, Does.Contain("locked or has staff roles"));
            Assert.That(await _context.Users.CountAsync(u => u.IsDummyUser), Is.EqualTo(1));
            Assert.That(await LoginsOf(_user), Is.EqualTo("Discord:7 Xbox:100"));
        }
    }

    [Test]
    public async Task MakingAnAccountTheMain_BringsThePlaceholderOfItsPastGamertag()
    {
        await _service.AddLogin(_user.Id, "Xbox", "200", main: false);
        var account = await _context.XboxUsers.WithPastGamertags().FirstAsync(x => x.XboxUserID == 200);
        account.RecordPastGamertag("Old Name", null, null, GamertagHistorySource.Manual);
        _context.Users.Add(User.ImportPlaceholder("historical:Old Name", "Old Name", null));
        await _context.SaveChangesAsync();

        var refusal = await _service.SetMain(_user.Id, "Xbox", "200");

        await using var fresh = _context.NewContextLike();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(refusal, Is.Null);
            Assert.That(await fresh.Users.AnyAsync(u => u.IsDummyUser), Is.False, "Their past under that name is theirs");
        }
    }

    [Test]
    public async Task AMergeThatRolledBackItself_IsStillReportedAsTheRefusal()
    {
        _context.Users.Add(User.ImportPlaceholder("historical:Two", "Two", 200));
        await _context.SaveChangesAsync();
        var merges = Substitute.For<IUserMergeService>();
        merges.Merge(default, default, default, default).ReturnsForAnyArgs(async _ =>
        {
            await _context.RollbackTransactionAsync();
            throw new MergeConflictException("two teams");
        });

        var refusal = await new MainAccountService(_context, _xboxUsers, merges, new GamertagMatching(_context)).AddLogin(_user.Id, "Xbox", "200", main: true);

        Assert.That(refusal, Does.Contain("two teams"));
    }
}
