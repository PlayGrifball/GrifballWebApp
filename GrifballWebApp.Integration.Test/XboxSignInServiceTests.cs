using GrifballWebApp.Application.Database;
using GrifballWebApp.Application.HaloInfinite;
using GrifballWebApp.Application.Historical;
using GrifballWebApp.Application.Identity;
using GrifballWebApp.Application.Profile;
using GrifballWebApp.Domain.Players;
using GrifballWebApp.Domain.Shared;
using GrifballWebApp.Infrastructure;
using GrifballWebApp.Server.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using System.Security.Claims;

namespace GrifballWebApp.Integration.Test;

/// <summary>A first "Sign in with Xbox" against the real stores and database: which account it ends on.</summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class XboxSignInServiceTests
{
    private const long Xuid = 100;

    private GrifballContext _context;
    private UserManager<User> _userManager;
    private XboxSignInService _service;

    [SetUp]
    public async Task Setup()
    {
        _context = await TestDatabase.NewGrifballContext();
        _userManager = IdentityTestHelpers.NewUserManager(_context);
        _context.XboxUsers.Add(XboxUser.FromXbox(Xuid, "Some Tag"));
        await _context.SaveChangesAsync();
        var xboxUsers = Substitute.For<IGetsertXboxUserService>();
        xboxUsers.GetsertXboxUserByXuid(Xuid, Arg.Any<CancellationToken>())
            .Returns(_ => _context.XboxUsers.FirstAsync(x => x.XboxUserID == Xuid));
        var proofs = new XboxProofService(_context, xboxUsers, new UserMergeService(_context, Substitute.For<ICurrentUserService>()),
            new GamertagMatching(_context), TimeProvider.System, NullLogger<XboxProofService>.Instance);
        _service = new XboxSignInService(_userManager, _context, proofs, NullLogger<XboxSignInService>.Instance, Substitute.For<IDiscordConnectionsClient>(),
            IdentityTestHelpers.NewTakeover(_context, _userManager));
    }

    [TearDown]
    public async Task TearDown()
    {
        _userManager.Dispose();
        await _context.DropDatabaseAndDispose();
    }

    private static ExternalLoginInfo Info(string gamertag = "Some Tag")
        => new(new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, gamertag)])), "Xbox", Xuid.ToString(), "Xbox");

    private async Task<User> SignedInAs()
        => (await _userManager.FindByLoginAsync("Xbox", Xuid.ToString()))!;

    [Test]
    public async Task ANewPerson_GetsAPlayerAccount_WithTheXboxAccountAsTheirMain()
    {
        var refusal = await _service.PrepareSignInAsync(Info());

        var user = await SignedInAs();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(refusal, Is.Null);
            Assert.That(user.UserName, Is.EqualTo("SomeTag"));
            Assert.That(user.XboxUserID, Is.EqualTo(Xuid));
            Assert.That(await _userManager.IsInRoleAsync(user, SiteRoles.Player), Is.True);
        }
    }

    [Test]
    public async Task ATakenUserName_IsNumbered_NeverJoined()
    {
        var namesake = User.Register("SomeTag");
        await _userManager.CreateAsync(namesake);

        await _service.PrepareSignInAsync(Info());

        var user = await SignedInAs();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(user.Id, Is.Not.EqualTo(namesake.Id));
            Assert.That(user.UserName, Is.EqualTo("SomeTag2"));
        }
    }

    [Test]
    public async Task AnImportedPlaceholder_IsTakenOver()
    {
        var placeholder = User.ImportPlaceholder("historical:Some Tag", "Some Tag", Xuid);
        _context.Users.Add(placeholder);
        await _context.SaveChangesAsync();

        var refusal = await _service.PrepareSignInAsync(Info());

        using (Assert.EnterMultipleScope())
        {
            Assert.That(refusal, Is.Null);
            var user = await SignedInAs();
            Assert.That(user.Id, Is.EqualTo(placeholder.Id), "No second account");
            Assert.That(user.IsDummyUser, Is.False);
            Assert.That(user.UserName, Is.EqualTo("SomeTag"));
            Assert.That(await _userManager.IsInRoleAsync(user, SiteRoles.Player), Is.True);
        }
    }

    [Test]
    public async Task AnAccountWithTheXboxAccountAndNoSignIn_IsUsed()
    {
        var existing = User.Seed(userName: "existing", normalizedUserName: "EXISTING", xboxUserID: Xuid);
        _context.Users.Add(existing);
        await _context.SaveChangesAsync();

        var refusal = await _service.PrepareSignInAsync(Info());

        using (Assert.EnterMultipleScope())
        {
            Assert.That(refusal, Is.Null);
            Assert.That((await SignedInAs()).Id, Is.EqualTo(existing.Id));
            Assert.That(await _context.Users.CountAsync(u => u.XboxUserID == Xuid), Is.EqualTo(1));
        }
    }

    [Test]
    public async Task AGamertagWithNoUsableCharacters_IsNamedPlayer()
    {
        await _service.PrepareSignInAsync(Info("★ ★"));

        Assert.That((await SignedInAs()).UserName, Is.EqualTo("player"));
    }

    [Test]
    public async Task ALockedAccount_IsLeftAsItIs_ForTheSignInToRefuse()
    {
        var existing = User.Seed(userName: "existing", normalizedUserName: "EXISTING", xboxUserID: Xuid);
        existing.LockoutEnabled = true;
        existing.LockoutEnd = DateTimeOffset.UtcNow.AddYears(1);
        _context.Users.Add(existing);
        await _context.SaveChangesAsync();

        var refusal = await _service.PrepareSignInAsync(Info());

        _context.ChangeTracker.Clear();
        var saved = await SignedInAs();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(refusal, Is.Null, "Nothing to make ready: Identity's sign-in refuses a locked account");
            Assert.That(saved.Id, Is.EqualTo(existing.Id));
        }
    }

    [Test]
    public async Task ALockedPlaceholder_IsNotTakenOver()
    {
        var placeholder = User.ImportPlaceholder("historical:Some Tag", "Some Tag", Xuid);
        placeholder.LockoutEnd = DateTimeOffset.UtcNow.AddYears(1);
        _context.Users.Add(placeholder);
        await _context.SaveChangesAsync();
        var users = await _context.Users.CountAsync();

        var refusal = await _service.PrepareSignInAsync(Info());

        _context.ChangeTracker.Clear();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(refusal, Is.Null, "Identity's sign-in refuses a locked account");
            Assert.That(await _context.Users.CountAsync(), Is.EqualTo(users));
            Assert.That(await _context.Users.AnyAsync(u => u.IsDummyUser), Is.True);
        }
    }

    [Test]
    public async Task AnAccountThatCantBeCreated_SaysSo()
    {
        _userManager.Options.User.RequireUniqueEmail = true;

        Assert.That(await _service.PrepareSignInAsync(Info()), Is.EqualTo("Failed to create user account"));
    }

    [Test]
    public async Task Linking_GivesAUserWithNoneTheAccount_AndAgainChangesNothing()
    {
        var user = User.Register("alice");
        await _userManager.CreateAsync(user);

        var first = await _service.LinkAsync(user.Id, Info());
        var again = await _service.LinkAsync(user.Id, Info());

        using (Assert.EnterMultipleScope())
        {
            Assert.That((first, again), Is.EqualTo((new XboxLinkResult(), new XboxLinkResult())));
            Assert.That((await SignedInAs()).Id, Is.EqualTo(user.Id));
            Assert.That(await _context.UserLogins.CountAsync(l => l.UserId == user.Id), Is.EqualTo(1));
        }
    }

    [Test]
    public async Task LinkingASecondXboxAccount_AddsItAsALogin_AndTheirMainStays()
    {
        // Like a second Discord: one more account they sign in with. Which is the main is theirs to choose
        _context.XboxUsers.Add(XboxUser.FromXbox(200, "First Tag"));
        var user = User.Seed(userName: "alice", normalizedUserName: "ALICE", xboxUserID: 200);
        _context.Users.Add(user);
        await _context.SaveChangesAsync();

        var linked = await _service.LinkAsync(user.Id, Info());

        _context.ChangeTracker.Clear();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(linked, Is.EqualTo(new XboxLinkResult()));
            Assert.That((await _context.Users.SingleAsync(u => u.Id == user.Id)).XboxUserID, Is.EqualTo(200));
            Assert.That(string.Join(",", await _context.UserLogins.Where(l => l.UserId == user.Id).OrderBy(l => l.ProviderKey).Select(l => l.ProviderKey).ToListAsync()),
                Is.EqualTo("100,200"));
            Assert.That((await SignedInAs()).Id, Is.EqualTo(user.Id), "Signing in with the second one signs them in");
        }
    }

    [Test]
    public async Task LinkingASecondXboxAccount_ThatAPlaceholderHolds_BringsItsPastToo()
    {
        // Left on the placeholder, the account could become someone else's and take the login with it
        _context.XboxUsers.Add(XboxUser.FromXbox(200, "First Tag"));
        var user = User.Seed(userName: "alice", normalizedUserName: "ALICE", xboxUserID: 200);
        _context.Users.AddRange(user, User.ImportPlaceholder("historical:Some Tag", "Some Tag", Xuid));
        await _context.SaveChangesAsync();

        var linked = await _service.LinkAsync(user.Id, Info());

        _context.ChangeTracker.Clear();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(linked, Is.EqualTo(new XboxLinkResult()));
            Assert.That(await _context.Users.AnyAsync(u => u.IsDummyUser), Is.False);
            Assert.That((await _context.Users.SingleAsync(u => u.Id == user.Id)).XboxUserID, Is.EqualTo(200));
            Assert.That((await SignedInAs()).Id, Is.EqualTo(user.Id));
        }
    }

    /// <summary>Fails Identity's own validation from the given save on: how a store refuses an account part way.</summary>
    private sealed class FailsFrom(int save) : IUserValidator<User>
    {
        private int _saves;
        public Task<IdentityResult> ValidateAsync(UserManager<User> manager, User user)
            => Task.FromResult(++_saves >= save ? IdentityResult.Failed(new IdentityError { Code = "Refused" }) : IdentityResult.Success);
    }

    [TestCase(2, "Failed to add role")]
    [TestCase(3, "Failed to add login")]
    public async Task AnAccountThatFailsPartWay_LeavesNothing(int save, string expected)
    {
        var users = await _context.Users.CountAsync();
        _userManager.UserValidators.Add(new FailsFrom(save));

        var refusal = await _service.PrepareSignInAsync(Info());

        _context.ChangeTracker.Clear();
        var left = await _context.Users.CountAsync();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(refusal, Is.EqualTo(expected));
            Assert.That(left, Is.EqualTo(users));
        }
    }

    /// <summary>A gamertag typed onto an account is as good as a tie: whoever signs in with that Xbox account takes the account, as a Discord
    /// sign-in takes the account the bot linked to that Discord user (owner, 2026-12-02). Typing one is no longer possible; the ones there are stay.</summary>
    [TestCase("password")]
    [TestCase("discord")]
    [TestCase("login")]
    public async Task AnAccountWithTheXboxAccountTied_IsJoinedAndSignedIn_WhateverOtherWaysInItHas(string signIn)
    {
        if (signIn == "discord")
            _context.DiscordUsers.Add(DiscordUser.FromDiscord(7, "existing"));
        var existing = User.Seed(userName: "existing", normalizedUserName: "EXISTING", xboxUserID: Xuid,
            discordUserID: signIn == "discord" ? 7 : null, passwordHash: signIn == "password" ? "hash" : null);
        _context.Users.Add(existing);
        await _context.SaveChangesAsync();
        if (signIn == "login")
            await _userManager.AddLoginAsync(existing, new UserLoginInfo("Discord", "7", "Discord"));
        var users = await _context.Users.CountAsync();

        var refusal = await _service.PrepareSignInAsync(Info());

        _context.ChangeTracker.Clear();
        var joined = await SignedInAs();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(refusal, Is.Null);
            Assert.That(joined.Id, Is.EqualTo(existing.Id));
            Assert.That(await _context.Users.CountAsync(), Is.EqualTo(users), "No second account");
        }
    }

    [Test]
    public async Task ASignInWithoutAName_UnderAnyUserNameRules_IsNamedPlayer()
    {
        _userManager.Options.User.AllowedUserNameCharacters = "";

        await _service.PrepareSignInAsync(new(new ClaimsPrincipal(new ClaimsIdentity()), "Xbox", Xuid.ToString(), "Xbox"));

        Assert.That((await SignedInAs()).UserName, Is.EqualTo("player"));
    }

    [Test]
    public async Task Status_IsTheGamertag()
    {
        var user = User.Register("alice");
        await _userManager.CreateAsync(user);
        var before = await _service.StatusAsync(user.Id);
        await _service.LinkAsync(user.Id, Info());
        var after = await _service.StatusAsync(user.Id);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(before!.Gamertag, Is.Null);
            Assert.That(after!.Gamertag, Is.EqualTo("Some Tag"));
            Assert.That(await _service.StatusAsync(999), Is.Null);
        }
    }
}
