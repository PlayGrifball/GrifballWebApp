using GrifballWebApp.Application.Identity;
using System.Security.Claims;
using GrifballWebApp.Server.Identity;
using GrifballWebApp.Domain.Players;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;

namespace GrifballWebApp.Server.Test;

[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class ExternalLoginsControllerTests
{
    private UserManager<User> _userManager;
    private SignInManager<User> _signInManager;
    private IExternalLoginService _service;
    private IAuthenticationService _authenticationService;
    private EphemeralDataProtectionProvider _dataProtection;
    private ExternalLoginsController _controller;
    private IXboxSignInService _xbox;
    private ISelfMergeService _selfMerge;
    private IMainAccountService _mains;

    private static readonly AuthenticationScheme DiscordScheme = new("Discord", "Discord", typeof(IAuthenticationHandler));
    private static readonly string[] expected = new[] { "Discord" };
    private static readonly string[] DiscordScopes = ["identify", "connections"];

    [SetUp]
    public void Setup()
    {
        _userManager = Substitute.For<UserManager<User>>(
            Substitute.For<IUserStore<User>>(), null, null, null, null, null, null, null, null);
        _signInManager = Substitute.For<SignInManager<User>>(
            _userManager, Substitute.For<IHttpContextAccessor>(),
            Substitute.For<IUserClaimsPrincipalFactory<User>>(), null, null, null, null);
        _signInManager.GetExternalAuthenticationSchemesAsync().Returns([DiscordScheme]);
        _service = Substitute.For<IExternalLoginService>();
        _xbox = Substitute.For<IXboxSignInService>();
        _selfMerge = Substitute.For<ISelfMergeService>();
        _mains = Substitute.For<IMainAccountService>();
        _authenticationService = Substitute.For<IAuthenticationService>();
        _dataProtection = new EphemeralDataProtectionProvider();
        _controller = NewController(_service);
    }

    [TearDown]
    public void TearDown() => _userManager.Dispose();

    private ExternalLoginsController NewController(IExternalLoginService service) =>
        new(_signInManager, service, _dataProtection, _xbox, _selfMerge, _mains);

    /// <summary>Signed in as the given user, with request services so HttpContext.SignOutAsync works.</summary>
    private ExternalLoginsController AsUser(ExternalLoginsController controller, string? userId, params string[] roles)
    {
        controller.WithUser(userId, "alice", roles);
        controller.HttpContext.RequestServices = new ServiceCollection().AddSingleton(_authenticationService).BuildServiceProvider();
        return controller;
    }

    private string Token(string payload, TimeSpan lifetime) =>
        _dataProtection.CreateProtector(ExternalLoginsController.LinkTokenPurpose).ToTimeLimitedDataProtector().Protect(payload, lifetime);

    private static ExternalLoginInfo LoginInfo(string key = "111") =>
        new(new ClaimsPrincipal(new ClaimsIdentity()), "Discord", key, "Discord");

    // ---------- Authorization ----------

    [Test]
    public void Controller_RequiresSignIn_AndAdminActionsRequireSysadmin()
    {
        var type = typeof(ExternalLoginsController);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(ControllerTestHelpers.ClassAuthorize(type), Is.Not.Null);
            Assert.That(ControllerTestHelpers.ActionAllowsAnonymous(type, nameof(ExternalLoginsController.Providers)), Is.True);
            Assert.That(ControllerTestHelpers.ActionAllowsAnonymous(type, nameof(ExternalLoginsController.Link)), Is.True);
            Assert.That(ControllerTestHelpers.ActionAllowsAnonymous(type, nameof(ExternalLoginsController.LinkCallback)), Is.False);
            Assert.That(ControllerTestHelpers.ActionAllowsAnonymous(type, nameof(ExternalLoginsController.Unlink)), Is.False);
            Assert.That(ControllerTestHelpers.ActionAuthorize(type, nameof(ExternalLoginsController.UserLogins))?.Roles, Is.EqualTo("Sysadmin"));
            Assert.That(ControllerTestHelpers.ActionAuthorize(type, nameof(ExternalLoginsController.RemoveUserLogin))?.Roles, Is.EqualTo("Sysadmin"));
        }
    }

    // ---------- Providers / Mine ----------

    [Test]
    public async Task Providers_ListsConfiguredSchemes()
    {
        _signInManager.GetExternalAuthenticationSchemesAsync().Returns([DiscordScheme, new AuthenticationScheme("Other", null, typeof(IAuthenticationHandler))]);

        var providers = await _controller.Providers();

        Assert.That(providers.Select(p => (p.Name, p.DisplayName)), Is.EqualTo(new[] { ("Discord", "Discord"), ("Other", "Other") }));
    }

    [Test]
    public async Task Mine_ReturnsLoginsAndProviders()
    {
        _service.GetLogins(5).Returns(new LinkedLoginsDto { HasPassword = true, Logins = [] });

        var result = await AsUser(_controller, "5").Mine();

        var dto = (LinkedLoginsDto)((OkObjectResult)result).Value!;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(dto.HasPassword, Is.True);
            Assert.That(dto.Providers.Single().Name, Is.EqualTo("Discord"));
        }
    }

    [Test]
    public async Task Mine_MissingUser_IsNotFound()
    {
        (await AsUser(_controller, "5").Mine()).AssertProblem(StatusCodes.Status404NotFound);
    }

    [Test]
    public async Task Actions_WithoutUserId_AreUnauthorized()
    {
        AsUser(_controller, null);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(await _controller.Mine(), Is.TypeOf<UnauthorizedResult>());
            Assert.That(await _controller.StartLink("Discord"), Is.TypeOf<UnauthorizedResult>());
            Assert.That(await _controller.LinkCallback(), Is.TypeOf<UnauthorizedResult>());
            Assert.That(await _controller.Unlink(new ExternalLoginKeyDto { LoginProvider = "Discord", ProviderKey = "1" }), Is.TypeOf<UnauthorizedResult>());
        }
    }

    // ---------- StartLink / Link ----------

    [Test]
    public async Task StartLink_UnknownProvider_IsBadRequest()
    {
        var result = await AsUser(_controller, "5").StartLink("Nope");

        Assert.That(result.AssertProblem(StatusCodes.Status400BadRequest).Detail, Is.EqualTo("Unknown login provider 'Nope'"));
    }

    [Test]
    public async Task StartLink_ThenLink_ChallengesProviderForTheSignedInUser()
    {
        var properties = new AuthenticationProperties();
        _signInManager.ConfigureExternalAuthenticationProperties("Discord", "profile/5?linkCallback=true", "5").Returns(properties);

        var start = await AsUser(_controller, "5").StartLink("Discord");
        var token = ((StartLinkResponseDto)((OkObjectResult)start).Value!).Token;

        // The navigation to Link carries no bearer token: the user comes from the protected token alone.
        var link = NewController(_service).WithAnonymousUser();
        var result = await link.Link("Discord", token);

        Assert.That(result, Is.TypeOf<ChallengeResult>());
        var challenge = (ChallengeResult)result;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(challenge.AuthenticationSchemes, Is.EqualTo(expected));
            Assert.That(challenge.Properties, Is.SameAs(properties));
        }
        _signInManager.Received(1).ConfigureExternalAuthenticationProperties("Discord", "profile/5?linkCallback=true", "5");
    }

    [Test]
    public async Task Link_TamperedToken_IsBadRequest()
    {
        var result = await _controller.WithAnonymousUser().Link("Discord", "not-a-token");

        result.AssertProblem(StatusCodes.Status400BadRequest);
        _signInManager.DidNotReceiveWithAnyArgs().ConfigureExternalAuthenticationProperties(default, default, default);
    }

    [Test]
    public async Task Link_ExpiredToken_IsBadRequest()
    {
        var result = await _controller.WithAnonymousUser().Link("Discord", Token("5:Discord", TimeSpan.FromMinutes(-1)));

        result.AssertProblem(StatusCodes.Status400BadRequest);
    }

    [TestCase("5:Other", TestName = "Link_TokenForAnotherProvider_IsBadRequest")]
    [TestCase("garbage", TestName = "Link_MalformedPayload_IsBadRequest")]
    [TestCase("x:Discord", TestName = "Link_NonNumericUser_IsBadRequest")]
    public async Task Link_BadPayload_IsBadRequest(string payload)
    {
        var result = await _controller.WithAnonymousUser().Link("Discord", Token(payload, TimeSpan.FromMinutes(5)));

        result.AssertProblem(StatusCodes.Status400BadRequest);
    }

    [Test]
    public async Task Link_ProviderNoLongerConfigured_IsBadRequest()
    {
        var token = Token("5:Gone", TimeSpan.FromMinutes(5));

        var result = await _controller.WithAnonymousUser().Link("Gone", token);

        Assert.That(result.AssertProblem(StatusCodes.Status400BadRequest).Detail, Is.EqualTo("Unknown login provider 'Gone'"));
    }

    [Test]
    public async Task LinkCallback_WithoutMatchingExternalLogin_IsBadRequest()
    {
        // StartLink for user 5, then the protected token is fed back as is: user 6's callback
        // asks Identity for the login with its own id, which does not match the stored XSRF key.
        _signInManager.GetExternalLoginInfoAsync("6").Returns((ExternalLoginInfo?)null);

        var result = await AsUser(_controller, "6").LinkCallback();

        Assert.That(result.AssertProblem(StatusCodes.Status400BadRequest).Detail, Is.EqualTo("The link request expired or was started by a different account. Try again."));
        await _service.DidNotReceiveWithAnyArgs().Link(default, default!);
    }

    // ---------- Main accounts ----------

    [TestCase(null, StatusCodes.Status204NoContent)]
    [TestCase("no", StatusCodes.Status400BadRequest)]
    public async Task SetMain_MakesOneOfTheirOwnLoginsTheMain(string? refusal, int expectedStatus)
    {
        _mains.SetMain(5, "Xbox", "200", Arg.Any<CancellationToken>()).Returns(refusal);

        var result = await AsUser(_controller, "5").SetMain(new ExternalLoginKeyDto { LoginProvider = "Xbox", ProviderKey = "200" });

        Assert.That(ControllerTestHelpers.StatusOf(result), Is.EqualTo(expectedStatus));
    }

    [Test]
    public async Task SetMain_SignedOut_IsUnauthorized()
        => Assert.That(await AsUser(_controller, null).SetMain(new ExternalLoginKeyDto { LoginProvider = "Xbox", ProviderKey = "200" }), Is.TypeOf<UnauthorizedResult>());

    [TestCase(null, StatusCodes.Status204NoContent)]
    [TestCase("no", StatusCodes.Status400BadRequest)]
    public async Task ASysadmin_SetsAUsersMain_AndGivesThemALogin(string? refusal, int expectedStatus)
    {
        _mains.SetMain(9, "Discord", "7", Arg.Any<CancellationToken>()).Returns(refusal);
        _mains.AddLogin(9, "Xbox", "200", true, Arg.Any<CancellationToken>()).Returns(refusal);

        var main = await AsUser(_controller, "5", "Sysadmin").SetUserMain(9, new ExternalLoginKeyDto { LoginProvider = "Discord", ProviderKey = "7" });
        var added = await _controller.AddUserLogin(9, new AddExternalLoginDto { LoginProvider = "Xbox", ProviderKey = "200", Main = true });

        using (Assert.EnterMultipleScope())
        {
            Assert.That(ControllerTestHelpers.StatusOf(main), Is.EqualTo(expectedStatus));
            Assert.That(ControllerTestHelpers.StatusOf(added), Is.EqualTo(expectedStatus));
        }
    }

    [Test]
    public void TheSysadminsMainAccountActions_AreSysadminOnly()
    {
        var type = typeof(ExternalLoginsController);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(ControllerTestHelpers.ActionAuthorize(type, nameof(ExternalLoginsController.SetUserMain))?.Roles, Is.EqualTo("Sysadmin"));
            Assert.That(ControllerTestHelpers.ActionAuthorize(type, nameof(ExternalLoginsController.AddUserLogin))?.Roles, Is.EqualTo("Sysadmin"));
        }
    }

    [Test]
    public async Task Unlink_OfTheirMain_IsRefused_AndASysadminsRemovalClearsIt()
    {
        _service.Unlink(5, "Xbox", "100", false).Returns(UnlinkLoginResult.IsMain);
        _service.Unlink(9, "Xbox", "100", true).Returns(UnlinkLoginResult.Removed);

        var own = await AsUser(_controller, "5", "Sysadmin").Unlink(new ExternalLoginKeyDto { LoginProvider = "Xbox", ProviderKey = "100" });
        var theirs = await _controller.RemoveUserLogin(9, new ExternalLoginKeyDto { LoginProvider = "Xbox", ProviderKey = "100" });

        using (Assert.EnterMultipleScope())
        {
            Assert.That(own.AssertProblem(StatusCodes.Status400BadRequest).Detail, Does.Contain("main"));
            Assert.That(ControllerTestHelpers.StatusOf(theirs), Is.EqualTo(StatusCodes.Status204NoContent));
        }
    }

    // ---------- Proving with Discord ----------

    [TestCase("Discord", "other")]
    [TestCase("Xbox", "verify")]
    public async Task StartLink_APurposeThatProviderHasNot_IsBadRequest(string provider, string purpose)
    {
        _signInManager.GetExternalAuthenticationSchemesAsync().Returns([DiscordScheme, new AuthenticationScheme("Xbox", "Xbox", typeof(IAuthenticationHandler))]);

        var result = await AsUser(_controller, "5").StartLink(provider, purpose);

        result.AssertProblem(StatusCodes.Status400BadRequest);
    }

    [Test]
    public async Task StartLink_ToVerify_ThenLink_AsksDiscordForItsConnections_AndComesBackToTheVerifyPage()
    {
        var properties = new AuthenticationProperties();
        _signInManager.ConfigureExternalAuthenticationProperties("Discord", "verify?discordCallback=true", "5").Returns(properties);

        var start = await AsUser(_controller, "5").StartLink("Discord", ExternalLoginsController.VerifyPurpose);
        var token = ((StartLinkResponseDto)((OkObjectResult)start).Value!).Token;
        var result = await NewController(_service).WithAnonymousUser().Link("Discord", token);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(((ChallengeResult)result).Properties, Is.SameAs(properties));
            Assert.That(properties.GetParameter<ICollection<string>>("scope"), Is.EquivalentTo(DiscordScopes));
        }
    }

    [Test]
    public async Task Link_APlainLink_AsksNoMoreOfDiscordThanWhoTheyAre()
    {
        var properties = new AuthenticationProperties();
        _signInManager.ConfigureExternalAuthenticationProperties("Discord", "profile/5?linkCallback=true", "5").Returns(properties);

        await NewController(_service).WithAnonymousUser().Link("Discord", Token("5:Discord", TimeSpan.FromMinutes(5)));

        Assert.That(properties.GetParameter<ICollection<string>>("scope"), Is.Null);
    }

    [Test]
    public async Task Link_ATokenForAnotherPurpose_IsBadRequest()
    {
        var result = await NewController(_service).WithAnonymousUser().Link("Discord", Token("5:Discord:other", TimeSpan.FromMinutes(5)));

        result.AssertProblem(StatusCodes.Status400BadRequest);
    }

    private static ExternalLoginInfo DiscordInfo(string? accessToken = "discord-token")
        => new(new ClaimsPrincipal(new ClaimsIdentity()), "Discord", "111", "Discord")
        {
            AuthenticationTokens = accessToken is null ? [] : [new AuthenticationToken { Name = "access_token", Value = accessToken }],
        };

    [Test]
    public async Task VerifyWithDiscord_JoinsTheDiscordAccount_ThenProvesTheXboxConnection()
    {
        var info = DiscordInfo();
        _signInManager.GetExternalLoginInfoAsync("5").Returns(info);
        _service.Link(5, info).Returns(LinkLoginResult.Linked);
        _xbox.VerifyWithDiscordAsync(5, "discord-token", true, Arg.Any<CancellationToken>()).Returns(new XboxLinkResult());

        var result = await AsUser(_controller, "5").VerifyWithDiscord();

        Assert.That(ControllerTestHelpers.StatusOf(result), Is.EqualTo(StatusCodes.Status204NoContent));
        await _authenticationService.Received(1).SignOutAsync(Arg.Any<HttpContext>(), IdentityConstants.ExternalScheme, Arg.Any<AuthenticationProperties>());
    }

    [Test]
    public async Task VerifyWithDiscord_WithoutTheRoundTrip_OrItsToken_IsBadRequest()
    {
        _signInManager.GetExternalLoginInfoAsync("5").Returns((ExternalLoginInfo?)null);
        _signInManager.GetExternalLoginInfoAsync("6").Returns(DiscordInfo(accessToken: null));

        var none = await AsUser(_controller, "5").VerifyWithDiscord();
        var noToken = await AsUser(_controller, "6").VerifyWithDiscord();
        var signedOut = await AsUser(_controller, null).VerifyWithDiscord();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(ControllerTestHelpers.StatusOf(none), Is.EqualTo(StatusCodes.Status400BadRequest));
            Assert.That(ControllerTestHelpers.StatusOf(noToken), Is.EqualTo(StatusCodes.Status400BadRequest));
            Assert.That(signedOut, Is.TypeOf<UnauthorizedResult>());
        }
        await _xbox.DidNotReceiveWithAnyArgs().VerifyWithDiscordAsync(default, default!, default, default);
    }

    [Test]
    public async Task VerifyWithDiscord_ADiscordAccountAnotherAccountHas_OffersTheMerge_ProvingNothing()
    {
        _signInManager.GetExternalLoginInfoAsync("5").Returns(DiscordInfo());
        _selfMerge.Offer(5, "Discord", "111", Arg.Any<CancellationToken>()).Returns(new SelfMergeOffer(9, "Bob", null));

        var result = (ObjectResult)await AsUser(_controller, "5").VerifyWithDiscord();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.StatusCode, Is.EqualTo(StatusCodes.Status409Conflict));
            Assert.That(((ProblemDetails)result.Value!).Extensions, Does.ContainKey(ExternalLoginsController.MergeTokenMember));
        }
        await _xbox.DidNotReceiveWithAnyArgs().VerifyWithDiscordAsync(default, default!, default, default);
    }

    [Test]
    public async Task VerifyWithDiscord_ADiscordAccountThatCantBeLinked_IsBadRequest()
    {
        var info = DiscordInfo();
        _signInManager.GetExternalLoginInfoAsync("5").Returns(info);
        _service.Link(5, info).Returns(LinkLoginResult.Failed);

        var result = await AsUser(_controller, "5").VerifyWithDiscord();

        Assert.That(ControllerTestHelpers.StatusOf(result), Is.EqualTo(StatusCodes.Status400BadRequest));
        await _xbox.DidNotReceiveWithAnyArgs().VerifyWithDiscordAsync(default, default!, default, default);
    }

    [TestCase("no Xbox connection", false, StatusCodes.Status400BadRequest)]
    [TestCase("held elsewhere", true, StatusCodes.Status409Conflict)]
    public async Task VerifyWithDiscord_SaysWhyTheXboxAccountWasNotProven(string refusal, bool conflict, int expectedStatus)
    {
        var info = DiscordInfo();
        _signInManager.GetExternalLoginInfoAsync("5").Returns(info);
        _service.Link(5, info).Returns(LinkLoginResult.AlreadyLinked);
        _xbox.VerifyWithDiscordAsync(5, "discord-token", true, Arg.Any<CancellationToken>()).Returns(new XboxLinkResult(refusal, conflict));

        var result = await AsUser(_controller, "5").VerifyWithDiscord();

        Assert.That(ControllerTestHelpers.StatusOf(result), Is.EqualTo(expectedStatus));
    }

    // ---------- Xbox verification ----------

    [TestCase("Xbox", true, false)]
    [TestCase("Discord", false, true)]
    public async Task XboxVerification_SaysWhetherItCanBeDoneHere(string configured, bool offered, bool discordOffered)
    {
        _signInManager.GetExternalAuthenticationSchemesAsync().Returns([new AuthenticationScheme(configured, configured, typeof(IAuthenticationHandler))]);
        _xbox.StatusAsync(5, Arg.Any<CancellationToken>()).Returns(new XboxVerificationDto { Gamertag = "Tag" });

        var result = await AsUser(_controller, "5").XboxVerification();

        Assert.That((result.Value!.Gamertag, result.Value.Offered, result.Value.DiscordOffered), Is.EqualTo(("Tag", offered, discordOffered)));
    }

    [Test]
    public async Task XboxVerification_OfNobody_IsRefused()
    {
        _xbox.StatusAsync(5, Arg.Any<CancellationToken>()).Returns((XboxVerificationDto?)null);

        var missing = await AsUser(_controller, "5").XboxVerification();
        var signedOut = await AsUser(_controller, null).XboxVerification();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(ControllerTestHelpers.StatusOf(missing.Result!), Is.EqualTo(StatusCodes.Status404NotFound));
            Assert.That(signedOut.Result, Is.TypeOf<UnauthorizedResult>());
        }
    }

    // ---------- Merging ----------

    private async Task<ProblemDetails> RefusedLink(string provider, SelfMergeOffer offer)
    {
        var info = new ExternalLoginInfo(new ClaimsPrincipal(new ClaimsIdentity()), provider, "100", provider);
        _signInManager.GetExternalLoginInfoAsync("5").Returns(info);
        _selfMerge.Offer(5, provider, "100", Arg.Any<CancellationToken>()).Returns(offer);

        var result = (ObjectResult)await AsUser(_controller, "5").LinkCallback();

        Assert.That(result.StatusCode, Is.EqualTo(StatusCodes.Status409Conflict));
        return (ProblemDetails)result.Value!;
    }

    [Test]
    public async Task LinkCallback_AnotherAccountsSignIn_OffersTheMerge_LinkingNothing()
    {
        var problem = await RefusedLink("Discord", new(9, "Bob", null));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(problem.Detail, Is.EqualTo("This Discord account belongs to another Grifball account, Bob. You can merge it into this one."));
            Assert.That(problem.Extensions[ExternalLoginsController.MergeAccountMember], Is.EqualTo("Bob"));
            Assert.That(problem.Extensions[ExternalLoginsController.MergeTokenMember], Is.Not.Null);
        }
        await _service.DidNotReceiveWithAnyArgs().Link(default, default!);
    }

    [Test]
    public async Task LinkCallback_AMergeOnlyASysadminMayMake_OffersNone()
    {
        var problem = await RefusedLink("Discord", new(9, "Bob", SelfMergeService.TwoDiscords));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(problem.Detail, Does.Contain(SelfMergeService.TwoDiscords).And.Contain("sysadmin"));
            Assert.That(problem.Extensions, Does.Not.ContainKey(ExternalLoginsController.MergeTokenMember));
        }
    }

    [TestCase("Discord", LinkLoginResult.Linked, null, StatusCodes.Status204NoContent)]
    [TestCase("Discord", LinkLoginResult.Failed, null, StatusCodes.Status400BadRequest)]
    [TestCase("Xbox", LinkLoginResult.Linked, null, StatusCodes.Status204NoContent)]
    [TestCase("Xbox", LinkLoginResult.Linked, "no", StatusCodes.Status400BadRequest)]
    public async Task Merge_WithTheOffersToken_Merges_ThenLinks(string provider, LinkLoginResult linked, string? xboxRefusal, int expectedStatus)
    {
        var token = (string)(await RefusedLink(provider, new(9, "Bob", null))).Extensions[ExternalLoginsController.MergeTokenMember]!;
        _selfMerge.Merge(5, 9, Arg.Any<CancellationToken>()).Returns((string?)null);
        _service.Link(5, Arg.Any<UserLoginInfo>()).Returns(linked);
        _xbox.LinkAsync(5, Arg.Any<UserLoginInfo>(), Arg.Any<CancellationToken>()).Returns(new XboxLinkResult(xboxRefusal));

        var result = await _controller.Merge(new() { Token = token });

        Assert.That(ControllerTestHelpers.StatusOf(result), Is.EqualTo(expectedStatus));
        await _selfMerge.Received(1).Merge(5, 9, Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task Merge_RefusedByTheRules_IsAConflict_LinkingNothing()
    {
        var token = (string)(await RefusedLink("Discord", new(9, "Bob", null))).Extensions[ExternalLoginsController.MergeTokenMember]!;
        _selfMerge.Merge(5, 9, Arg.Any<CancellationToken>()).Returns(SelfMergeService.Locked);

        var result = await _controller.Merge(new() { Token = token });

        Assert.That(ControllerTestHelpers.StatusOf(result), Is.EqualTo(StatusCodes.Status409Conflict));
        await _service.DidNotReceiveWithAnyArgs().Link(default, default!);
    }

    [TestCase("6", Description = "Another user's token")]
    [TestCase("5", true, Description = "Not a token")]
    public async Task Merge_WithATokenThatIsNotTheirs_MergesNothing(string userId, bool garbage = false)
    {
        var token = (string)(await RefusedLink("Discord", new(9, "Bob", null))).Extensions[ExternalLoginsController.MergeTokenMember]!;

        var result = await AsUser(_controller, userId).Merge(new() { Token = garbage ? "garbage" : token });

        Assert.That(ControllerTestHelpers.StatusOf(result), Is.EqualTo(StatusCodes.Status400BadRequest));
        await _selfMerge.DidNotReceiveWithAnyArgs().Merge(default, default, default);
    }

    [Test]
    public async Task Merge_SignedOut_IsUnauthorized()
        => Assert.That(await AsUser(_controller, null).Merge(new() { Token = "t" }), Is.TypeOf<UnauthorizedResult>());

    // ---------- LinkCallback: Xbox ----------

    [TestCase(null, false, StatusCodes.Status200OK)]
    [TestCase("taken", true, StatusCodes.Status409Conflict)]
    [TestCase("try again", false, StatusCodes.Status400BadRequest)]
    public async Task LinkCallback_Xbox_GoesThroughTheXboxService(string? refusal, bool conflict, int expectedStatus)
    {
        var info = new ExternalLoginInfo(new ClaimsPrincipal(new ClaimsIdentity()), "Xbox", "100", "Xbox");
        _signInManager.GetExternalLoginInfoAsync("5").Returns(info);
        _xbox.LinkAsync(5, info, Arg.Any<CancellationToken>()).Returns(new XboxLinkResult(refusal, conflict));

        var result = await AsUser(_controller, "5").LinkCallback();

        Assert.That(ControllerTestHelpers.StatusOf(result), Is.EqualTo(expectedStatus));
        await _service.DidNotReceiveWithAnyArgs().Link(default, default!);
    }

    // ---------- LinkCallback ----------

    [TestCase(LinkLoginResult.Linked)]
    [TestCase(LinkLoginResult.AlreadyLinked)]
    public async Task LinkCallback_Linked_ReturnsLoginAndDropsExternalCookie(LinkLoginResult outcome)
    {
        var info = LoginInfo();
        _signInManager.GetExternalLoginInfoAsync("5").Returns(info);
        _service.Link(5, info).Returns(outcome);

        var result = await AsUser(_controller, "5").LinkCallback();

        var dto = (ExternalLoginDto)((OkObjectResult)result).Value!;
        Assert.That((dto.LoginProvider, dto.ProviderKey, dto.ProviderDisplayName), Is.EqualTo(("Discord", "111", "Discord")));
        await _authenticationService.Received(1).SignOutAsync(Arg.Any<HttpContext>(), IdentityConstants.ExternalScheme, Arg.Any<AuthenticationProperties?>());
    }

    [Test]
    public async Task LinkCallback_LoginOwnedByAnotherAccount_IsConflictSuggestingMerge()
    {
        var info = LoginInfo();
        _signInManager.GetExternalLoginInfoAsync("5").Returns(info);
        _service.Link(5, info).Returns(LinkLoginResult.LinkedToAnotherUser);

        var result = await AsUser(_controller, "5").LinkCallback();

        using (Assert.EnterMultipleScope())
        {
            result.AssertProblem(StatusCodes.Status409Conflict);
            Assert.That(result.AssertProblem(StatusCodes.Status409Conflict).Detail!, Does.Contain("already linked to another Grifball account").And.Contain("merge"));
        }
    }

    [TestCase(LinkLoginResult.UserNotFound, 404)]
    [TestCase(LinkLoginResult.Failed, 400)]
    public async Task LinkCallback_OtherOutcomes(LinkLoginResult outcome, int expected)
    {
        var info = LoginInfo();
        _signInManager.GetExternalLoginInfoAsync("5").Returns(info);
        _service.Link(5, info).Returns(outcome);

        Assert.That(ControllerTestHelpers.StatusOf(await AsUser(_controller, "5").LinkCallback()), Is.EqualTo(expected));
    }

    // ---------- Unlink / admin ----------

    [TestCase(UnlinkLoginResult.Removed, 204)]
    [TestCase(UnlinkLoginResult.LastSignInMethod, 400)]
    [TestCase(UnlinkLoginResult.LoginNotFound, 404)]
    [TestCase(UnlinkLoginResult.UserNotFound, 404)]
    [TestCase(UnlinkLoginResult.Failed, 400)]
    public async Task Unlink_MapsOutcome(UnlinkLoginResult outcome, int expected)
    {
        _service.Unlink(5, "Discord", "111").Returns(outcome);

        var result = await AsUser(_controller, "5").Unlink(new ExternalLoginKeyDto { LoginProvider = "Discord", ProviderKey = "111" });

        Assert.That(ControllerTestHelpers.StatusOf(result), Is.EqualTo(expected));
    }

    [Test]
    public async Task Unlink_LastMethod_ExplainsWhy()
    {
        _service.Unlink(5, "Discord", "111").Returns(UnlinkLoginResult.LastSignInMethod);

        var result = await AsUser(_controller, "5").Unlink(new ExternalLoginKeyDto { LoginProvider = "Discord", ProviderKey = "111" });

        Assert.That(result.AssertProblem(StatusCodes.Status400BadRequest).Detail, Is.EqualTo("This is your only way to sign in. Link another provider or set a password first."));
    }

    [Test]
    public async Task UserLogins_ReturnsTheUsersLogins_OrNotFound()
    {
        var dto = new LinkedLoginsDto { HasPassword = false, Logins = [] };
        _service.GetLogins(7).Returns(dto);
        AsUser(_controller, "1", "Sysadmin");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(((OkObjectResult)await _controller.UserLogins(7)).Value, Is.SameAs(dto));
            (await _controller.UserLogins(8)).AssertProblem(StatusCodes.Status404NotFound);
        }
    }

    [Test]
    public async Task RemoveUserLogin_RemovesFromTheGivenUser_AndRefusesTheirLastMethod()
    {
        _service.Unlink(7, "Discord", "111", true).Returns(UnlinkLoginResult.Removed);
        _service.Unlink(8, "Discord", "222", true).Returns(UnlinkLoginResult.LastSignInMethod);
        AsUser(_controller, "1", "Sysadmin");

        Assert.That(await _controller.RemoveUserLogin(7, new ExternalLoginKeyDto { LoginProvider = "Discord", ProviderKey = "111" }), Is.TypeOf<NoContentResult>());
        var refused = await _controller.RemoveUserLogin(8, new ExternalLoginKeyDto { LoginProvider = "Discord", ProviderKey = "222" });
        Assert.That(refused.AssertProblem(StatusCodes.Status400BadRequest).Detail!, Does.StartWith("This is the user's only way to sign in."));
    }
}
