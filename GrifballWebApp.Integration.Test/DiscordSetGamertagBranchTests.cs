using GrifballWebApp.Infrastructure;
using GrifballWebApp.Server.Matchmaking;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Role = GrifballWebApp.Domain.Players.Role;
using User = GrifballWebApp.Domain.Players.User;
using GrifballWebApp.Application.Profile;

namespace GrifballWebApp.Integration.Test;

/// <summary>The sysadmin path of setting a Discord user's gamertag, against a real database.</summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class DiscordSetGamertagBranchTests
{
    private const ulong DiscordId = 987654321;

    private GrifballContext _context;
    private ServiceProvider _provider;
    private IServiceScope _scope;
    private UserManager<User> _userManager;
    private ISetGamertagService _setGamertagService;
    private DiscordSetGamertag _sut;

    [SetUp]
    public async Task SetUp()
    {
        _context = await TestDatabase.NewGrifballContext();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddScoped(_ => _context);
        services.AddIdentity<User, Role>().AddEntityFrameworkStores<GrifballContext>();
        _provider = services.BuildServiceProvider();
        _scope = _provider.CreateScope();
        _userManager = _scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        _setGamertagService = Substitute.For<ISetGamertagService>();
        _sut = new DiscordSetGamertag(_context, _userManager, _setGamertagService, Substitute.For<IUserMergeService>());
    }

    [TearDown]
    public async Task TearDown()
    {
        var connectionString = _context.Database.GetConnectionString()!;
        _scope.Dispose();
        await _provider.DisposeAsync();
        _ = Task.Run(() => TestDatabase.DropDatabase(connectionString));
    }
    [Test]
    public async Task ExistingAccountWithDiscordLogin_IsLinkedInsteadOfCreatingNewUser()
    {
        var existing = User.Seed(userName: "web-account");
        await _userManager.CreateAsync(existing);
        await _userManager.AddLoginAsync(existing, new UserLoginInfo("Discord", DiscordId.ToString(), "Discord"));
        _context.DiscordUsers.Add(Domain.Players.DiscordUser.FromDiscord((long)DiscordId, "discorduser"));
        _setGamertagService.SetGamertag(Arg.Any<int>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns((string?)null);
        await _context.SaveChangesAsync();

        var refusal = await _sut.SetGamertagForDiscordUser(DiscordId, "discorduser", "Grunt Padre");

        var users = await _context.Users.AsNoTracking().ToListAsync();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(users, Has.Count.EqualTo(1), "No new account is created");
            Assert.That(users.Single().DiscordUserID, Is.EqualTo((long)DiscordId));
        }
        await _setGamertagService.Received(1).SetGamertag(existing.Id, "Grunt Padre", Arg.Any<CancellationToken>());
        Assert.That(refusal, Is.Null);
    }

    [Test]
    public async Task ExistingAccountLinkedToOtherDiscord_IsRefused_AndNothingIsCreated()
    {
        // The site account signed in with this Discord login, but is linked to another Discord account
        const long OtherDiscordId = 111222333;
        var existing = User.Seed(userName: "web-account", discordUser: Domain.Players.DiscordUser.FromDiscord(OtherDiscordId, "other"));
        await _userManager.CreateAsync(existing);
        await _userManager.AddLoginAsync(existing, new UserLoginInfo("Discord", DiscordId.ToString(), "Discord"));
        _context.DiscordUsers.Add(Domain.Players.DiscordUser.FromDiscord((long)DiscordId, "discorduser"));
        await _context.SaveChangesAsync();

        var refusal = await _sut.SetGamertagForDiscordUser(DiscordId, "discorduser", "Grunt Padre");

        _context.ChangeTracker.Clear();
        var users = await _context.Users.AsNoTracking().ToListAsync();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(users, Has.Count.EqualTo(1), "No new account is created");
            Assert.That(users.Single().DiscordUserID, Is.EqualTo(OtherDiscordId), "Still linked to the other Discord account");
        }
        Assert.That(refusal, Is.EqualTo(DiscordSetGamertag.TheirsLinkedToOtherDiscord));
        await _setGamertagService.DidNotReceiveWithAnyArgs().SetGamertag(default, default!, default);
    }

    [Test]
    public async Task UserCreationFailure_RepliesWithErrorAndDoesNotSetGamertag()
    {
        // A different account already owns the user name, so CreateAsync fails with DuplicateUserName.
        await _userManager.CreateAsync(User.Seed(userName: "discorduser"));

        var refusal = await _sut.SetGamertagForDiscordUser(DiscordId, "discorduser", "Grunt Padre");

        Assert.That(refusal, Is.EqualTo("Failed to create user account"));
        await _setGamertagService.DidNotReceiveWithAnyArgs().SetGamertag(default, default!, default);
    }

    [Test]
    public async Task SetGamertagServiceError_IsRelayedToUser()
    {
        _setGamertagService.SetGamertag(Arg.Any<int>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns("Did not find that gamertag");

        var refusal = await _sut.SetGamertagForDiscordUser(DiscordId, "discorduser", "Nobody");

        Assert.That(refusal, Is.EqualTo("Did not find that gamertag"));
    }
}
