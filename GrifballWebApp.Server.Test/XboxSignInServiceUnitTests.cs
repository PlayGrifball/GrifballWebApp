using GrifballWebApp.Application.Database;
using GrifballWebApp.Application.Identity;
using GrifballWebApp.Domain.Players;
using GrifballWebApp.Server.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using System.Security.Claims;

namespace GrifballWebApp.Server.Test;

/// <summary>XboxSignInService for the accounts that exist already, and linking: what is refused, and what is proven.</summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class XboxSignInServiceUnitTests
{
    private UserManager<User> _userManager;
    private IXboxProofService _proofs;
    private XboxSignInService _service;
    private readonly User _user = User.Seed(id: 5, userName: "alice");
    private readonly ExternalLoginInfo _info = new(new ClaimsPrincipal(new ClaimsIdentity()), "Xbox", "100", "Xbox");

    [SetUp]
    public void Setup()
    {
        _userManager = Substitute.For<UserManager<User>>(
            Substitute.For<IUserStore<User>>(), null, null, null, null, null, null, null, null);
        _userManager.FindByIdAsync("5").Returns(_user);
        _userManager.AddLoginAsync(_user, _info).Returns(IdentityResult.Success);
        _proofs = Substitute.For<IXboxProofService>();
        _proofs.Prove(5, 100, Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(new XboxProofResult(XboxProofOutcome.Verified));
        _service = new XboxSignInService(_userManager, Substitute.For<IApplicationDbContext>(), _proofs, NullLogger<XboxSignInService>.Instance, Substitute.For<IDiscordConnectionsClient>(), Substitute.For<IPlaceholderTakeover>());
    }

    [TearDown]
    public void TearDown() => _userManager.Dispose();

    [Test]
    public async Task Link_ProvesTheAccount_ThenAddsTheLogin()
    {
        var result = await _service.LinkAsync(5, _info);

        Assert.That(result, Is.EqualTo(new XboxLinkResult()));
        await _userManager.Received(1).AddLoginAsync(_user, _info);
        await _proofs.Received(1).Prove(5, 100, true, Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task Link_ASecondXboxAccount_IsAddedAsALogin_BesideTheMainTheyHave()
    {
        _proofs.Prove(5, 100, Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(new XboxProofResult(XboxProofOutcome.HasAnother, "kept"));

        var result = await _service.LinkAsync(5, _info);

        Assert.That(result, Is.EqualTo(new XboxLinkResult()));
        await _userManager.Received(1).AddLoginAsync(_user, _info);
    }

    [Test]
    public async Task Link_ALoginAnotherUserTookDuringTheProof_IsAConflict()
    {
        _userManager.FindByLoginAsync("Xbox", "100").Returns((User?)null, User.Seed(id: 9, userName: "bob"));

        var result = await _service.LinkAsync(5, _info);

        Assert.That(result, Is.EqualTo(new XboxLinkResult(XboxSignInService.LinkedToAnotherUser, Conflict: true)));
    }

    [Test]
    public async Task Link_ALoginAnotherUserHas_IsAConflict_ProvingNothing()
    {
        _userManager.FindByLoginAsync("Xbox", "100").Returns(User.Seed(id: 9, userName: "bob"));

        var result = await _service.LinkAsync(5, _info);

        Assert.That(result, Is.EqualTo(new XboxLinkResult(XboxSignInService.LinkedToAnotherUser, Conflict: true)));
        await _proofs.DidNotReceiveWithAnyArgs().Prove(default, default, default, default);
    }

    [TestCase(XboxProofOutcome.HeldByAccount, true)]
    [TestCase(XboxProofOutcome.Refused, false)]
    public async Task Link_ARefusedProof_AddsNoLogin(XboxProofOutcome outcome, bool conflict)
    {
        _proofs.Prove(5, 100, Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(new XboxProofResult(outcome, "no"));

        var result = await _service.LinkAsync(5, _info);

        Assert.That(result, Is.EqualTo(new XboxLinkResult("no", conflict)));
        await _userManager.DidNotReceiveWithAnyArgs().AddLoginAsync(default!, default!);
    }

    [Test]
    public async Task SignIn_WithAKnownLogin_ProvesIt_EvenWhenRefused()
    {
        _userManager.FindByLoginAsync("Xbox", "100").Returns(_user);
        _proofs.Prove(5, 100, Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(new XboxProofResult(XboxProofOutcome.Refused, "no"));

        Assert.That(await _service.PrepareSignInAsync(_info), Is.Null, "The proof doesn't stop the sign-in");
        await _proofs.Received(1).Prove(5, 100, false, Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task SignIn_OfALockedAccount_ChangesNothing()
    {
        _userManager.FindByLoginAsync("Xbox", "100").Returns(_user);
        _userManager.IsLockedOutAsync(_user).Returns(true);

        Assert.That(await _service.PrepareSignInAsync(_info), Is.Null, "The usual sign-in refuses it");
        await _proofs.DidNotReceiveWithAnyArgs().Prove(default, default, default, default);
    }

    [Test]
    public async Task ASignInWithoutAXuid_IsRefused()
    {
        var info = new ExternalLoginInfo(new ClaimsPrincipal(new ClaimsIdentity()), "Xbox", "not-a-number", "Xbox");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(await _service.PrepareSignInAsync(info), Is.EqualTo("That sign-in has no Xbox account"));
            Assert.That(await _service.LinkAsync(5, info), Is.EqualTo(new XboxLinkResult("That sign-in has no Xbox account")));
        }
    }

    [Test]
    public async Task Link_AFailedLogin_SaysSo()
    {
        _userManager.AddLoginAsync(_user, _info).Returns(IdentityResult.Failed());

        Assert.That(await _service.LinkAsync(5, _info), Is.EqualTo(new XboxLinkResult("Failed to link Xbox")));
    }

    [Test]
    public async Task Link_AUserThatIsGone_SaysSo()
    {
        _userManager.FindByIdAsync("5").Returns((User?)null);

        Assert.That(await _service.LinkAsync(5, _info), Is.EqualTo(new XboxLinkResult("Failed to link Xbox")));
    }

    [Test]
    public async Task VerifyWithDiscord_ProvesTheConnectionDiscordHasVerified()
    {
        var discord = Substitute.For<IDiscordConnectionsClient>();
        discord.VerifiedXboxesAsync("token", Arg.Any<CancellationToken>()).Returns([new DiscordXboxConnection("2535", "Sgt Grif")]);
        _proofs.ProveDiscordConnections(5, Arg.Is<IReadOnlyList<DiscordXboxConnection>>(c => c.Single() == new DiscordXboxConnection("2535", "Sgt Grif")), true, Arg.Any<CancellationToken>()).Returns(new XboxProofResult(XboxProofOutcome.Verified));
        var service = new XboxSignInService(_userManager, Substitute.For<IApplicationDbContext>(), _proofs, NullLogger<XboxSignInService>.Instance, discord, Substitute.For<IPlaceholderTakeover>());

        Assert.That(await service.VerifyWithDiscordAsync(5, "token"), Is.EqualTo(new XboxLinkResult()));
    }

    [Test]
    public async Task VerifyWithDiscord_PassesOnWhetherItMayReplaceATiedAccount()
    {
        var discord = Substitute.For<IDiscordConnectionsClient>();
        discord.VerifiedXboxesAsync("token", Arg.Any<CancellationToken>()).Returns([new DiscordXboxConnection("2535", "Sgt Grif")]);
        _proofs.ProveDiscordConnections(5, Arg.Is<IReadOnlyList<DiscordXboxConnection>>(c => c.Single() == new DiscordXboxConnection("2535", "Sgt Grif")), false, Arg.Any<CancellationToken>()).Returns(new XboxProofResult(XboxProofOutcome.Verified));
        var service = new XboxSignInService(_userManager, Substitute.For<IApplicationDbContext>(), _proofs, NullLogger<XboxSignInService>.Instance, discord, Substitute.For<IPlaceholderTakeover>());

        Assert.That(await service.VerifyWithDiscordAsync(5, "token", asked: false), Is.EqualTo(new XboxLinkResult()));
    }

    [TestCase(XboxProofOutcome.HeldByAccount, true)]
    [TestCase(XboxProofOutcome.HasAnother, false)]
    [TestCase(XboxProofOutcome.Refused, false)]
    public async Task VerifyWithDiscord_ARefusedProof_SaysWhy(XboxProofOutcome outcome, bool conflict)
    {
        var discord = Substitute.For<IDiscordConnectionsClient>();
        discord.VerifiedXboxesAsync("token", Arg.Any<CancellationToken>()).Returns([new DiscordXboxConnection("2535", "Sgt Grif")]);
        _proofs.ProveDiscordConnections(5, Arg.Is<IReadOnlyList<DiscordXboxConnection>>(c => c.Single() == new DiscordXboxConnection("2535", "Sgt Grif")), true, Arg.Any<CancellationToken>()).Returns(new XboxProofResult(outcome, "no"));
        var service = new XboxSignInService(_userManager, Substitute.For<IApplicationDbContext>(), _proofs, NullLogger<XboxSignInService>.Instance, discord, Substitute.For<IPlaceholderTakeover>());

        Assert.That(await service.VerifyWithDiscordAsync(5, "token"), Is.EqualTo(new XboxLinkResult("no", conflict)));
    }

    [Test]
    public async Task VerifyWithDiscord_WithNoXboxConnection_SaysHowToAddOne()
    {
        var discord = Substitute.For<IDiscordConnectionsClient>();
        discord.VerifiedXboxesAsync("token", Arg.Any<CancellationToken>()).Returns([]);
        var service = new XboxSignInService(_userManager, Substitute.For<IApplicationDbContext>(), _proofs, NullLogger<XboxSignInService>.Instance, discord, Substitute.For<IPlaceholderTakeover>());

        Assert.That(await service.VerifyWithDiscordAsync(5, "token"), Is.EqualTo(new XboxLinkResult(XboxSignInService.NoXboxConnection)));
        await _proofs.DidNotReceiveWithAnyArgs().ProveDiscordConnections(default, default!, default, default);
    }

    [Test]
    public async Task VerifyWithDiscord_WhenDiscordCantBeAsked_SaysToTryAgain()
    {
        var discord = Substitute.For<IDiscordConnectionsClient>();
        discord.VerifiedXboxesAsync("token", Arg.Any<CancellationToken>()).Returns(Task.FromException<IReadOnlyList<DiscordXboxConnection>>(new HttpRequestException("down")));
        var service = new XboxSignInService(_userManager, Substitute.For<IApplicationDbContext>(), _proofs, NullLogger<XboxSignInService>.Instance, discord, Substitute.For<IPlaceholderTakeover>());

        Assert.That(await service.VerifyWithDiscordAsync(5, "token"), Is.EqualTo(new XboxLinkResult(XboxSignInService.DiscordUnavailable)));
    }
}
