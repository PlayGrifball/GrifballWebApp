using System.Security.Claims;
using GrifballWebApp.Server.Dtos;
using GrifballWebApp.Server.Identity;
using GrifballWebApp.Domain.Players;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.BearerToken;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.Data;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NSubstitute;
using IdentitySignInResult = Microsoft.AspNetCore.Identity.SignInResult;
using MvcSignInResult = Microsoft.AspNetCore.Mvc.SignInResult;
using GrifballWebApp.Application.Identity;
using GrifballWebApp.Application.UserManagement;

namespace GrifballWebApp.Server.Test;

[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class IdentityControllerActionTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

    private UserManager<User> _userManager;
    private SignInManager<User> _signInManager;
    private IOptionsMonitor<BearerTokenOptions> _optionsMonitor;
    private ISecureDataFormat<AuthenticationTicket> _refreshProtector;
    private IUserManagementService _userManagementService;
    private IDiscordAccountLinkService _discordLinks;
    private IdentityController _controller;
    private IXboxSignInService _xbox;
    private static readonly string[] expected = new[] { "Discord" };
    private static readonly string[] expectedArray = new[] { "POST" };

    [SetUp]
    public void Setup()
    {
        _userManager = Substitute.For<UserManager<User>>(
            Substitute.For<IUserStore<User>>(), null, null, null, null, null, null, null, null);
        _signInManager = Substitute.For<SignInManager<User>>(
            _userManager, Substitute.For<IHttpContextAccessor>(),
            Substitute.For<IUserClaimsPrincipalFactory<User>>(), null, null, null, null);
        _refreshProtector = Substitute.For<ISecureDataFormat<AuthenticationTicket>>();
        _optionsMonitor = Substitute.For<IOptionsMonitor<BearerTokenOptions>>();
        _optionsMonitor.Get(IdentityConstants.BearerScheme).Returns(new BearerTokenOptions { RefreshTokenProtector = _refreshProtector });
        _userManagementService = Substitute.For<IUserManagementService>();
        _discordLinks = Substitute.For<IDiscordAccountLinkService>();
        _xbox = Substitute.For<IXboxSignInService>();
        _discordLinks.InTransactionAsync(Arg.Any<Func<Task<bool>>>(), Arg.Any<CancellationToken>())
            .Returns(ci => ci.Arg<Func<Task<bool>>>()());

        _controller = new IdentityController(Substitute.For<ILogger<IdentityController>>(), _userManager, _signInManager,
            _optionsMonitor, new FixedTimeProvider(Now), _userManagementService, _discordLinks, _xbox, Substitute.For<IPlaceholderTakeover>());
    }

    // ---------- Login ----------

    [Test]
    public async Task Login_NullDto_ReturnsUsernameRequired()
    {
        var result = await _controller.Login(null!, CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            result.AssertProblem(StatusCodes.Status400BadRequest);
            Assert.That(result.AssertProblem(StatusCodes.Status400BadRequest).Detail, Is.EqualTo("Username is required"));
        }
    }

    [Test]
    public async Task Login_MissingPassword_ReturnsPasswordRequired()
    {
        var result = await _controller.Login(new LoginDto { Username = "bob", Password = "" }, CancellationToken.None);

        Assert.That(result.AssertProblem(StatusCodes.Status400BadRequest).Detail, Is.EqualTo("Password is required"));
        await _signInManager.DidNotReceiveWithAnyArgs().PasswordSignInAsync(default(string)!, default!, default, default);
    }

    [Test]
    public async Task Login_Success_ReturnsEmptyAndUsesCookieSchemeWithLockout()
    {
        _signInManager.PasswordSignInAsync("bob", "pw", true, true).Returns(IdentitySignInResult.Success);

        var result = await _controller.Login(new LoginDto { Username = "bob", Password = "pw" }, CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.TypeOf<EmptyResult>());
            Assert.That(_signInManager.AuthenticationScheme, Is.EqualTo(IdentityConstants.ApplicationScheme));
        }
        await _signInManager.Received(1).PasswordSignInAsync("bob", "pw", true, lockoutOnFailure: true);
    }

    [Test]
    public async Task Login_WithoutCookies_UsesBearerScheme()
    {
        _signInManager.PasswordSignInAsync("bob", "pw", true, true).Returns(IdentitySignInResult.Success);

        var result = await _controller.Login(new LoginDto { Username = "bob", Password = "pw" }, CancellationToken.None, useCookies: false);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.TypeOf<EmptyResult>());
            Assert.That(_signInManager.AuthenticationScheme, Is.EqualTo(IdentityConstants.BearerScheme));
        }
    }

    [Test]
    public async Task Login_BadCredentials_ReturnsUnauthorized()
    {
        _signInManager.PasswordSignInAsync("bob", "wrong", true, true).Returns(IdentitySignInResult.Failed);

        var result = await _controller.Login(new LoginDto { Username = "bob", Password = "wrong" }, CancellationToken.None);

        Assert.That(result, Is.TypeOf<UnauthorizedResult>());
    }

    [Test]
    public async Task Login_LockedOut_ReturnsUnauthorized()
    {
        _signInManager.PasswordSignInAsync("bob", "pw", true, true).Returns(IdentitySignInResult.LockedOut);

        var result = await _controller.Login(new LoginDto { Username = "bob", Password = "pw" }, CancellationToken.None);

        Assert.That(result, Is.TypeOf<UnauthorizedResult>());
    }

    // ---------- Register ----------

    [TestCase("")]
    [TestCase("  ")]
    public async Task Register_MissingUsername_ReturnsBadRequest(string username)
    {
        var result = await _controller.Register(new RegisterDto { Username = username, Password = "pw" }, CancellationToken.None);

        Assert.That(result.AssertProblem(StatusCodes.Status400BadRequest).Detail, Is.EqualTo("Username is required"));
        await _userManager.DidNotReceiveWithAnyArgs().CreateAsync(default!, default!);
    }

    [Test]
    public async Task Register_MissingPassword_ReturnsBadRequest()
    {
        var result = await _controller.Register(new RegisterDto { Username = "bob", Password = null }, CancellationToken.None);

        Assert.That(result.AssertProblem(StatusCodes.Status400BadRequest).Detail, Is.EqualTo("Password is required"));
    }

    [Test]
    public async Task Register_ValidationErrors_ReturnsAllErrorsInBadRequest()
    {
        _userManager.CreateAsync(Arg.Any<User>(), "short").Returns(IdentityResult.Failed(
            new IdentityError { Code = "PasswordTooShort", Description = "Too short" },
            new IdentityError { Code = "DuplicateUserName", Description = "Taken" }));

        var result = await _controller.Register(new RegisterDto { Username = "bob", Password = "short" }, CancellationToken.None);

        var value = result.AssertProblem(StatusCodes.Status400BadRequest).Detail!;
        Assert.That(value, Is.EqualTo($"PasswordTooShort: Too short{Environment.NewLine}DuplicateUserName: Taken{Environment.NewLine}"));
    }

    [Test]
    public async Task Register_Success_CreatesUserWithUsername()
    {
        _userManager.CreateAsync(Arg.Any<User>(), "Secret123!").Returns(IdentityResult.Success);
        _userManager.AddToRoleAsync(Arg.Any<User>(), "Player").Returns(IdentityResult.Success);

        var result = await _controller.Register(new RegisterDto { Username = "bob", Password = "Secret123!" }, CancellationToken.None);

        Assert.That(result, Is.TypeOf<NoContentResult>());
        await _userManager.Received(1).CreateAsync(Arg.Is<User>(u => u.UserName == "bob"), "Secret123!");
        await _userManager.Received(1).AddToRoleAsync(Arg.Is<User>(u => u.UserName == "bob"), "Player");
    }

    [Test]
    public async Task Register_AddRoleFails_ReturnsFailedToAddRole()
    {
        _userManager.CreateAsync(Arg.Any<User>(), "Secret123!").Returns(IdentityResult.Success);
        _userManager.AddToRoleAsync(Arg.Any<User>(), "Player").Returns(IdentityResult.Failed(new IdentityError { Code = "x", Description = "y" }));

        var result = await _controller.Register(new RegisterDto { Username = "bob", Password = "Secret123!" }, CancellationToken.None);

        Assert.That(result.AssertProblem(StatusCodes.Status400BadRequest).Detail, Is.EqualTo("Failed to add role"));
    }

    // ---------- ExternalLogin ----------

    [Test]
    public async Task ExternalLogin_NoFollowUp_ChallengesDiscordWithCallbackUrl()
    {
        var props = new AuthenticationProperties();
        _signInManager.ConfigureExternalAuthenticationProperties("Discord", "login?callback=true").Returns(props);

        var result = await _controller.ExternalLogin(null);

        var challenge = (ChallengeResult)result;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(challenge.AuthenticationSchemes, Is.EqualTo(expected));
            Assert.That(challenge.Properties, Is.SameAs(props));
        }
    }

    // The query value arrives decoded; it goes back out escaped, as one query value
    [TestCase("/season/3", "%2Fseason%2F3")]
    [TestCase("/season/3?tab=bracket&x=1", "%2Fseason%2F3%3Ftab%3Dbracket%26x%3D1")]
    [TestCase("/profile/5#linked", "%2Fprofile%2F5%23linked")]
    [TestCase("/a b", "%2Fa%20b")]
    public async Task ExternalLogin_WithFollowUp_AppendsItEscaped(string followUp, string escaped)
    {
        var props = new AuthenticationProperties();
        _signInManager.ConfigureExternalAuthenticationProperties("Discord", Arg.Any<string>()).Returns(props);

        var result = await _controller.ExternalLogin(followUp);

        Assert.That(result, Is.TypeOf<ChallengeResult>());
        _signInManager.Received(1).ConfigureExternalAuthenticationProperties("Discord", "login?callback=true&followUp=" + escaped);
    }

    [TestCase("https://evil.example/")]
    [TestCase("//evil.example")]
    [TestCase("/\\evil.example")]
    [TestCase("javascript:alert(1)")]
    [TestCase("season/3")]
    [TestCase("")]
    [TestCase("/a\nb")]
    public async Task ExternalLogin_WithAFollowUpOffThisSite_DropsIt(string followUp)
    {
        _signInManager.ConfigureExternalAuthenticationProperties("Discord", Arg.Any<string>()).Returns(new AuthenticationProperties());

        await _controller.ExternalLogin(followUp);

        _signInManager.Received(1).ConfigureExternalAuthenticationProperties("Discord", "login?callback=true");
    }

    [TestCase("/", true)]
    [TestCase("/season/3?tab=bracket", true)]
    [TestCase("//evil.example", false)]
    [TestCase("/\\evil.example", false)]
    [TestCase("https://evil.example", false)]
    [TestCase(null, false)]
    public void IsAppRelativePath_Cases(string? path, bool expected)
        => Assert.That(IdentityController.IsAppRelativePath(path), Is.EqualTo(expected));

    // ---------- Xbox ----------

    private static ExternalLoginInfo XboxInfo() => new(new ClaimsPrincipal(new ClaimsIdentity()), "Xbox", "100", "Xbox");

    // No email: the site never asked Discord for it, and a sign-up must not start failing on one that matches another account
    private static readonly string[] DiscordScopesWithConnections = ["identify", "connections"];

    [TestCase(null)]
    [TestCase("/verify")]
    [TestCase("/season/3")]
    public async Task ExternalLogin_WithDiscord_AlwaysAsksForItsConnectionsToo(string? followUp)
    {
        var properties = new AuthenticationProperties();
        _signInManager.ConfigureExternalAuthenticationProperties("Discord", Arg.Any<string>()).Returns(properties);

        await _controller.ExternalLogin(followUp);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(properties.Items[IdentityController.AskedForConnectionsItem], Is.EqualTo("true"));
            Assert.That(properties.GetParameter<ICollection<string>>("scope"), Is.EquivalentTo(DiscordScopesWithConnections));
        }
    }

    [Test]
    public async Task ExternalLogin_WithXbox_AsksForNothingOfDiscord()
    {
        var properties = new AuthenticationProperties();
        _signInManager.GetExternalAuthenticationSchemesAsync().Returns([new AuthenticationScheme("Xbox", "Xbox", typeof(IAuthenticationHandler))]);
        _signInManager.ConfigureExternalAuthenticationProperties("Xbox", Arg.Any<string>()).Returns(properties);

        await _controller.ExternalLogin("/verify", "Xbox");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(properties.Items, Does.Not.ContainKey(IdentityController.AskedForConnectionsItem));
            Assert.That(properties.GetParameter<ICollection<string>>("scope"), Is.Null);
        }
    }

    [TestCase("Xbox", true)]
    [TestCase("Nope", false)]
    public async Task ExternalLogin_AnotherProvider_HasToBeConfigured(string provider, bool challenged)
    {
        _signInManager.GetExternalAuthenticationSchemesAsync().Returns([new AuthenticationScheme("Xbox", "Xbox", typeof(IAuthenticationHandler))]);
        _signInManager.ConfigureExternalAuthenticationProperties(provider, "login?callback=true").Returns(new AuthenticationProperties());

        var result = await _controller.ExternalLogin(null, provider);

        if (challenged)
            Assert.That(((ChallengeResult)result).AuthenticationSchemes, Is.EqualTo(new[] { provider }));
        else
            result.AssertProblem(StatusCodes.Status400BadRequest);
    }

    [Test]
    public async Task ExternalLoginCallback_Xbox_RefusedByItsService_SignsNobodyIn()
    {
        _signInManager.GetExternalLoginInfoAsync().Returns(XboxInfo());
        _xbox.PrepareSignInAsync(Arg.Any<ExternalLoginInfo>(), Arg.Any<CancellationToken>()).Returns("no");

        var result = await _controller.ExternalLoginCallback(true, CancellationToken.None);

        Assert.That(result.AssertProblem(StatusCodes.Status400BadRequest).Detail, Is.EqualTo("no"));
        await _signInManager.DidNotReceiveWithAnyArgs().ExternalLoginSignInAsync(default!, default!, default, default);
    }

    [TestCase(true, false, null)]
    [TestCase(false, true, "Locked")]
    [TestCase(false, false, "Failed to sign in with Xbox")]
    public async Task ExternalLoginCallback_Xbox_SignsInTheAccountMadeReady(bool succeeds, bool locked, string? refusal)
    {
        _signInManager.GetExternalLoginInfoAsync().Returns(XboxInfo());
        _xbox.PrepareSignInAsync(Arg.Any<ExternalLoginInfo>(), Arg.Any<CancellationToken>()).Returns((string?)null);
        _signInManager.ExternalLoginSignInAsync("Xbox", "100", true, true).Returns(succeeds ? Microsoft.AspNetCore.Identity.SignInResult.Success
            : locked ? Microsoft.AspNetCore.Identity.SignInResult.LockedOut : Microsoft.AspNetCore.Identity.SignInResult.Failed);

        var result = await _controller.ExternalLoginCallback(true, CancellationToken.None);

        if (refusal is null)
            Assert.That(result, Is.TypeOf<EmptyResult>());
        else
            Assert.That(result.AssertProblem(StatusCodes.Status400BadRequest).Detail, Is.EqualTo(refusal));
    }

    // ---------- ExternalLoginCallback ----------

    private static ExternalLoginInfo Info(string? name = "discordName", string? email = "a@b.c")
    {
        var claims = new List<Claim>();
        if (name is not null) claims.Add(new Claim(ClaimTypes.Name, name));
        if (email is not null) claims.Add(new Claim(ClaimTypes.Email, email));
        claims.Add(new Claim("urn:discord:avatar", "abc"));
        return new ExternalLoginInfo(new ClaimsPrincipal(new ClaimsIdentity(claims, "Discord")), "Discord", "key-1", "Discord");
    }

    private void ExternalResult(IdentitySignInResult r) =>
        _signInManager.ExternalLoginSignInAsync("Discord", "key-1", true, true).Returns(r);

    [Test]
    public async Task ExternalLoginCallback_NoInfo_ReturnsMissingInfo()
    {
        _signInManager.GetExternalLoginInfoAsync().Returns((ExternalLoginInfo?)null);

        var result = await _controller.ExternalLoginCallback(false, CancellationToken.None);

        Assert.That(result.AssertProblem(StatusCodes.Status400BadRequest).Detail, Is.EqualTo("Missing info"));
    }

    [TestCase(true, "Identity.Application")]
    [TestCase(false, "Identity.Bearer")]
    public async Task ExternalLoginCallback_ExistingLogin_ReturnsEmptyWithSchemeForUseCookies(bool useCookies, string scheme)
    {
        _signInManager.GetExternalLoginInfoAsync().Returns(Info());
        ExternalResult(IdentitySignInResult.Success);

        var result = await _controller.ExternalLoginCallback(useCookies, CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.TypeOf<EmptyResult>());
            Assert.That(_signInManager.AuthenticationScheme, Is.EqualTo(scheme));
        }
        await _userManager.DidNotReceiveWithAnyArgs().CreateAsync(default!);
    }

    [Test]
    public async Task ExternalLoginCallback_LockedOut_ReturnsLocked()
    {
        _signInManager.GetExternalLoginInfoAsync().Returns(Info());
        ExternalResult(IdentitySignInResult.LockedOut);

        var result = await _controller.ExternalLoginCallback(false, CancellationToken.None);

        Assert.That(result.AssertProblem(StatusCodes.Status400BadRequest).Detail, Is.EqualTo("Locked"));
    }

    [Test]
    public async Task ExternalLoginCallback_RequiresTwoFactor_Returns2FA()
    {
        _signInManager.GetExternalLoginInfoAsync().Returns(Info());
        ExternalResult(IdentitySignInResult.TwoFactorRequired);

        var result = await _controller.ExternalLoginCallback(false, CancellationToken.None);

        Assert.That(result.AssertProblem(StatusCodes.Status400BadRequest).Detail, Is.EqualTo("Requires 2FA"));
    }

    [Test]
    public async Task ExternalLoginCallback_NotAllowed_ReturnsNotAllowed()
    {
        _signInManager.GetExternalLoginInfoAsync().Returns(Info());
        ExternalResult(IdentitySignInResult.NotAllowed);

        var result = await _controller.ExternalLoginCallback(false, CancellationToken.None);

        Assert.That(result.AssertProblem(StatusCodes.Status400BadRequest).Detail, Is.EqualTo("Not allowed"));
    }

    [Test]
    public async Task ExternalLoginCallback_EmailAlreadyUsed_ReturnsAlreadyAUser()
    {
        _signInManager.GetExternalLoginInfoAsync().Returns(Info());
        ExternalResult(IdentitySignInResult.Failed);
        _userManager.FindByEmailAsync("a@b.c").Returns(User.Seed(userName: "other"));

        var result = await _controller.ExternalLoginCallback(false, CancellationToken.None);

        Assert.That(result.AssertProblem(StatusCodes.Status400BadRequest).Detail, Is.EqualTo("Already a user"));
        await _userManager.DidNotReceiveWithAnyArgs().CreateAsync(default!);
    }

    [Test]
    public async Task ExternalLoginCallback_NameAlreadyUsed_ReturnsAlreadyAUser()
    {
        _signInManager.GetExternalLoginInfoAsync().Returns(Info(email: null));
        ExternalResult(IdentitySignInResult.Failed);
        _userManager.FindByNameAsync("discordName").Returns(User.Seed(userName: "discordName", passwordHash: "hash"));

        var result = await _controller.ExternalLoginCallback(false, CancellationToken.None);

        Assert.That(result.AssertProblem(StatusCodes.Status400BadRequest).Detail, Is.EqualTo("Already a user"));
        await _userManager.DidNotReceiveWithAnyArgs().FindByEmailAsync(default!);
        await _userManager.DidNotReceiveWithAnyArgs().AddLoginAsync(default!, default!);
    }

    [TestCase(true, "Identity.Application")]
    [TestCase(false, "Identity.Bearer")]
    public async Task ExternalLoginCallback_UnclaimedNamesake_AddsLoginToThemAndSignsIn(bool useCookies, string scheme)
    {
        var info = Info();
        var namesake = User.Seed(id: 1042, userName: "discordName");
        _signInManager.GetExternalLoginInfoAsync().Returns(info);
        _userManager.FindByNameAsync("discordName").Returns(namesake);
        _userManager.GetLoginsAsync(namesake).Returns(new List<UserLoginInfo>());
        _userManager.AddLoginAsync(namesake, info).Returns(IdentityResult.Success);
        ExternalResult(IdentitySignInResult.Success);

        var result = await _controller.ExternalLoginCallback(useCookies, CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.TypeOf<EmptyResult>());
            Assert.That(_signInManager.AuthenticationScheme, Is.EqualTo(scheme));
        }
        Received.InOrder(() =>
        {
            _ = _userManager.AddLoginAsync(namesake, info);
            _ = _discordLinks.TryLinkAsync(namesake, "Discord", "key-1", "discordName", Arg.Any<CancellationToken>());
            _ = _signInManager.ExternalLoginSignInAsync("Discord", "key-1", true, true);
        });
        await _userManager.DidNotReceiveWithAnyArgs().CreateAsync(default!);
    }

    [Test]
    public async Task ExternalLoginCallback_UnclaimedNamesakeAddLoginFails_ReturnsErrorWithoutNewAccount()
    {
        var info = Info();
        var namesake = User.Seed(id: 1042, userName: "discordName");
        _signInManager.GetExternalLoginInfoAsync().Returns(info);
        _userManager.FindByNameAsync("discordName").Returns(namesake);
        _userManager.GetLoginsAsync(namesake).Returns(new List<UserLoginInfo>());
        _userManager.AddLoginAsync(namesake, info).Returns(IdentityResult.Failed());

        var result = await _controller.ExternalLoginCallback(true, CancellationToken.None);

        Assert.That(result.AssertProblem(StatusCodes.Status400BadRequest).Detail, Is.EqualTo("Failed to add the Discord login to your existing account"));
        await _userManager.DidNotReceiveWithAnyArgs().CreateAsync(default!);
        await _signInManager.DidNotReceiveWithAnyArgs().ExternalLoginSignInAsync(default!, default!, default, default);
    }

    [Test]
    public async Task ExternalLoginCallback_ANamesakeWhoseOnlyLoginIsItsOwnGamertags_IsStillUnclaimed()
    {
        // Every account with a gamertag has that login (the main-account rule): it claims the account for nobody
        var info = Info();
        var namesake = User.Seed(id: 1042, userName: "discordName", xboxUserID: 100);
        _signInManager.GetExternalLoginInfoAsync().Returns(info);
        _userManager.FindByNameAsync("discordName").Returns(namesake);
        _userManager.GetLoginsAsync(namesake).Returns(new List<UserLoginInfo> { new("Xbox", "100", "Xbox") });
        _userManager.AddLoginAsync(namesake, info).Returns(IdentityResult.Success);
        ExternalResult(IdentitySignInResult.Success);

        var result = await _controller.ExternalLoginCallback(true, CancellationToken.None);

        Assert.That(result, Is.TypeOf<EmptyResult>());
        await _userManager.Received(1).AddLoginAsync(namesake, info);
    }

    private static IEnumerable<TestCaseData> ClaimedNamesakes()
    {
        yield return new TestCaseData(User.Seed(userName: "discordName", isDummyUser: true)).SetName("{m}(placeholder)");
        yield return new TestCaseData(User.Seed(userName: "discordName", passwordHash: "hash")).SetName("{m}(password)");
        yield return new TestCaseData(User.Seed(userName: "discordName", email: "x@y.z")).SetName("{m}(email)");
        yield return new TestCaseData(User.Seed(userName: "discordName", discordUserID: 7)).SetName("{m}(discord link)");
    }

    [TestCaseSource(nameof(ClaimedNamesakes))]
    public async Task ExternalLoginCallback_ClaimedNamesake_ReturnsAlreadyAUser(User namesake)
    {
        _signInManager.GetExternalLoginInfoAsync().Returns(Info(email: null));
        ExternalResult(IdentitySignInResult.Failed);
        _userManager.FindByNameAsync("discordName").Returns(namesake);
        _userManager.GetLoginsAsync(namesake).Returns(new List<UserLoginInfo>());

        var result = await _controller.ExternalLoginCallback(false, CancellationToken.None);

        Assert.That(result.AssertProblem(StatusCodes.Status400BadRequest).Detail, Is.EqualTo("Already a user"));
        await _userManager.DidNotReceiveWithAnyArgs().AddLoginAsync(default!, default!);
    }

    [Test]
    public async Task ExternalLoginCallback_NamesakeWithAnotherLogin_ReturnsAlreadyAUser()
    {
        var namesake = User.Seed(userName: "discordName");
        _signInManager.GetExternalLoginInfoAsync().Returns(Info(email: null));
        ExternalResult(IdentitySignInResult.Failed);
        _userManager.FindByNameAsync("discordName").Returns(namesake);
        _userManager.GetLoginsAsync(namesake).Returns(new List<UserLoginInfo> { new("Discord", "other-key", "Discord") });

        var result = await _controller.ExternalLoginCallback(false, CancellationToken.None);

        Assert.That(result.AssertProblem(StatusCodes.Status400BadRequest).Detail, Is.EqualTo("Already a user"));
        await _userManager.DidNotReceiveWithAnyArgs().AddLoginAsync(default!, default!);
    }

    [Test]
    public async Task ExternalLoginCallback_MissingName_Throws()
    {
        _signInManager.GetExternalLoginInfoAsync().Returns(Info(name: null));
        ExternalResult(IdentitySignInResult.Failed);

        var ex = await Assert.ThrowsAsync<Exception>(() => _controller.ExternalLoginCallback(false, CancellationToken.None));
        Assert.That(ex!.Message, Is.EqualTo("Missing name"));
    }

    [Test]
    public async Task ExternalLoginCallback_CreateFails_ReturnsErrors()
    {
        _signInManager.GetExternalLoginInfoAsync().Returns(Info());
        ExternalResult(IdentitySignInResult.Failed);
        _userManager.CreateAsync(Arg.Any<User>()).Returns(IdentityResult.Failed(new IdentityError { Code = "InvalidUserName", Description = "Bad name" }));

        var result = await _controller.ExternalLoginCallback(false, CancellationToken.None);

        Assert.That(result.AssertProblem(StatusCodes.Status400BadRequest).Detail, Is.EqualTo($"Errors: InvalidUserName: Bad name{Environment.NewLine}"));
        await _userManager.DidNotReceiveWithAnyArgs().AddLoginAsync(default!, default!);
    }

    [Test]
    public async Task ExternalLoginCallback_AddLoginFails_ReturnsFailedToAddLogin()
    {
        var info = Info();
        _signInManager.GetExternalLoginInfoAsync().Returns(info);
        ExternalResult(IdentitySignInResult.Failed);
        _userManager.CreateAsync(Arg.Any<User>()).Returns(IdentityResult.Success);
        _userManager.AddToRoleAsync(Arg.Any<User>(), "Player").Returns(IdentityResult.Success);
        _userManager.AddLoginAsync(Arg.Any<User>(), info).Returns(IdentityResult.Failed());

        var result = await _controller.ExternalLoginCallback(false, CancellationToken.None);

        Assert.That(result.AssertProblem(StatusCodes.Status400BadRequest).Detail, Is.EqualTo("Failed to add login"));
        await _signInManager.DidNotReceiveWithAnyArgs().SignInAsync(default!, default(bool), default);
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task ExternalLoginCallback_NewUser_CreatesUserAddsRoleLoginClaimsAndSignsIn(bool useCookies)
    {
        var info = Info();
        _signInManager.GetExternalLoginInfoAsync().Returns(info);
        ExternalResult(IdentitySignInResult.Failed);
        _userManager.CreateAsync(Arg.Any<User>()).Returns(IdentityResult.Success);
        _userManager.AddToRoleAsync(Arg.Any<User>(), "Player").Returns(IdentityResult.Success);
        _userManager.AddLoginAsync(Arg.Any<User>(), info).Returns(IdentityResult.Success);
        var authentication = Substitute.For<IAuthenticationService>();
        _controller.WithAnonymousUser();
        _controller.HttpContext.RequestServices = new ServiceCollection().AddSingleton(authentication).BuildServiceProvider();

        var result = await _controller.ExternalLoginCallback(useCookies, CancellationToken.None);

        // Empty for both: for a bearer token, SignInAsync has already written the response
        Assert.That(result, Is.TypeOf<EmptyResult>());
        // Discord's half-finished sign-in cookie is dropped, before signing in (a bearer sign-in writes the response)
        Received.InOrder(() =>
        {
            _ = authentication.SignOutAsync(Arg.Any<HttpContext>(), IdentityConstants.ExternalScheme, Arg.Any<AuthenticationProperties?>());
            _ = _signInManager.SignInAsync(Arg.Any<User>(), true, null);
        });
        await _userManager.Received(1).CreateAsync(Arg.Is<User>(u => u.UserName == "discordName" && u.Email == "a@b.c"));
        await _userManager.Received(1).AddToRoleAsync(Arg.Is<User>(u => u.UserName == "discordName"), "Player");
        await _userManager.Received(1).AddClaimsAsync(Arg.Any<User>(), Arg.Is<IEnumerable<Claim>>(c => c.Count() == 3));
        await _signInManager.Received(1).SignInAsync(Arg.Is<User>(u => u.UserName == "discordName"), true, null);
    }

    [Test]
    public async Task ExternalLoginCallback_AddRoleFails_ReturnsFailedToAddRole()
    {
        var info = Info();
        _signInManager.GetExternalLoginInfoAsync().Returns(info);
        ExternalResult(IdentitySignInResult.Failed);
        _userManager.CreateAsync(Arg.Any<User>()).Returns(IdentityResult.Success);
        _userManager.AddToRoleAsync(Arg.Any<User>(), "Player").Returns(IdentityResult.Failed(new IdentityError { Code = "x", Description = "y" }));
        _userManager.AddLoginAsync(Arg.Any<User>(), info).Returns(IdentityResult.Success);

        var result = await _controller.ExternalLoginCallback(false, CancellationToken.None);

        Assert.That(result.AssertProblem(StatusCodes.Status400BadRequest).Detail, Is.EqualTo("Failed to add role"));
        await _userManager.DidNotReceiveWithAnyArgs().AddLoginAsync(default!, default!);
        await _signInManager.DidNotReceiveWithAnyArgs().SignInAsync(default!, default(bool), default);
    }

    [TestCase(true, "Identity.Application")]
    [TestCase(false, "Identity.Bearer")]
    public async Task ExternalLoginCallback_FirstSignInOfBotLinkedUser_AddsLoginToThemAndSignsIn(bool useCookies, string scheme)
    {
        var info = Info();
        var botLinked = User.Seed(id: 9, userName: "bob", discordUserID: 1);
        _signInManager.GetExternalLoginInfoAsync().Returns(info);
        _discordLinks.FindBotLinkedUserAsync("Discord", "key-1", Arg.Any<CancellationToken>()).Returns(botLinked);
        _userManager.AddLoginAsync(botLinked, info).Returns(IdentityResult.Success);
        ExternalResult(IdentitySignInResult.Success);

        var result = await _controller.ExternalLoginCallback(useCookies, CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.TypeOf<EmptyResult>());
            Assert.That(_signInManager.AuthenticationScheme, Is.EqualTo(scheme));
        }
        Received.InOrder(() =>
        {
            _ = _userManager.AddLoginAsync(botLinked, info);
            _ = _discordLinks.TryLinkAsync(botLinked, "Discord", "key-1", "discordName", Arg.Any<CancellationToken>());
            _ = _signInManager.ExternalLoginSignInAsync("Discord", "key-1", true, true);
        });
        await _userManager.DidNotReceiveWithAnyArgs().CreateAsync(default!);
        await _userManager.DidNotReceiveWithAnyArgs().AddToRoleAsync(default!, default!);
    }

    [Test]
    public async Task ExternalLoginCallback_BotLinkedAddLoginFails_ReturnsErrorWithoutNewAccount()
    {
        var info = Info();
        var botLinked = User.Seed(id: 9, userName: "bob", discordUserID: 1);
        _signInManager.GetExternalLoginInfoAsync().Returns(info);
        _discordLinks.FindBotLinkedUserAsync("Discord", "key-1", Arg.Any<CancellationToken>()).Returns(botLinked);
        _userManager.AddLoginAsync(botLinked, info).Returns(IdentityResult.Failed());

        var result = await _controller.ExternalLoginCallback(true, CancellationToken.None);

        Assert.That(result.AssertProblem(StatusCodes.Status400BadRequest).Detail, Is.EqualTo("Failed to add the Discord login to your existing account"));
        await _userManager.DidNotReceiveWithAnyArgs().CreateAsync(default!);
        await _signInManager.DidNotReceiveWithAnyArgs().ExternalLoginSignInAsync(default!, default!, default, default);
    }

    [Test]
    public async Task ExternalLoginCallback_ExistingLogin_BackfillsDiscordLinkBeforeSigningIn()
    {
        var user = User.Seed(id: 4, userName: "alice");
        _signInManager.GetExternalLoginInfoAsync().Returns(Info());
        _userManager.FindByLoginAsync("Discord", "key-1").Returns(user);
        ExternalResult(IdentitySignInResult.Success);

        await _controller.ExternalLoginCallback(false, CancellationToken.None);

        Received.InOrder(() =>
        {
            _ = _discordLinks.TryLinkAsync(user, "Discord", "key-1", "discordName", Arg.Any<CancellationToken>());
            _ = _signInManager.ExternalLoginSignInAsync("Discord", "key-1", true, true);
        });
        await _discordLinks.DidNotReceiveWithAnyArgs().FindBotLinkedUserAsync(default!, default!, default);
    }

    [Test]
    public async Task ExternalLoginCallback_NewUser_LinksDiscordInsideTheTransaction()
    {
        var info = Info();
        _signInManager.GetExternalLoginInfoAsync().Returns(info);
        ExternalResult(IdentitySignInResult.Failed);
        _userManager.CreateAsync(Arg.Any<User>()).Returns(IdentityResult.Success);
        _userManager.AddToRoleAsync(Arg.Any<User>(), "Player").Returns(IdentityResult.Success);
        _userManager.AddLoginAsync(Arg.Any<User>(), info).Returns(IdentityResult.Success);
        _controller.WithAnonymousUser();
        _controller.HttpContext.RequestServices = new ServiceCollection().AddSingleton(Substitute.For<IAuthenticationService>()).BuildServiceProvider();

        await _controller.ExternalLoginCallback(true, CancellationToken.None);

        await _discordLinks.Received(1).InTransactionAsync(Arg.Any<Func<Task<bool>>>(), Arg.Any<CancellationToken>());
        Received.InOrder(() =>
        {
            _ = _userManager.AddLoginAsync(Arg.Any<User>(), info);
            _ = _discordLinks.LinkAsync(Arg.Is<User>(u => u.UserName == "discordName"), "Discord", "key-1", "discordName", Arg.Any<CancellationToken>());
            _ = _signInManager.SignInAsync(Arg.Any<User>(), true, null);
        });
        await _discordLinks.DidNotReceiveWithAnyArgs().TryLinkAsync(default!, default!, default!, default, default);
    }

    [Test]
    public async Task ExternalLoginCallback_NewUserFails_DoesNotLinkDiscord()
    {
        _signInManager.GetExternalLoginInfoAsync().Returns(Info());
        ExternalResult(IdentitySignInResult.Failed);
        _userManager.CreateAsync(Arg.Any<User>()).Returns(IdentityResult.Failed());

        await _controller.ExternalLoginCallback(true, CancellationToken.None);

        await _discordLinks.DidNotReceiveWithAnyArgs().LinkAsync(default!, default!, default!, default, default);
    }

    // ---------- Refresh ----------

    private static AuthenticationTicket Ticket(DateTimeOffset? expires)
    {
        var props = new AuthenticationProperties { ExpiresUtc = expires };
        return new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "5")], "Bearer")), props, IdentityConstants.BearerScheme);
    }

    [Test]
    public async Task Refresh_InvalidToken_Challenges()
    {
        _refreshProtector.Unprotect("bad").Returns((AuthenticationTicket?)null);

        var result = await _controller.Refresh(new RefreshRequest { RefreshToken = "bad" });

        Assert.That(result, Is.TypeOf<ChallengeResult>());
        await _signInManager.DidNotReceiveWithAnyArgs().ValidateSecurityStampAsync(default(ClaimsPrincipal));
    }

    [Test]
    public async Task Refresh_NoExpiry_Challenges()
    {
        _refreshProtector.Unprotect("tok").Returns(Ticket(null));

        var result = await _controller.Refresh(new RefreshRequest { RefreshToken = "tok" });

        Assert.That(result, Is.TypeOf<ChallengeResult>());
    }

    [Test]
    public async Task Refresh_Expired_Challenges()
    {
        _refreshProtector.Unprotect("tok").Returns(Ticket(Now));

        var result = await _controller.Refresh(new RefreshRequest { RefreshToken = "tok" });

        Assert.That(result, Is.TypeOf<ChallengeResult>());
        await _signInManager.DidNotReceiveWithAnyArgs().ValidateSecurityStampAsync(default(ClaimsPrincipal));
    }

    [Test]
    public async Task Refresh_SecurityStampInvalid_Challenges()
    {
        var ticket = Ticket(Now.AddMinutes(1));
        _refreshProtector.Unprotect("tok").Returns(ticket);
        _signInManager.ValidateSecurityStampAsync(ticket.Principal).Returns((User?)null);

        var result = await _controller.Refresh(new RefreshRequest { RefreshToken = "tok" });

        Assert.That(result, Is.TypeOf<ChallengeResult>());
    }

    [Test]
    public async Task Refresh_Valid_SignsInNewPrincipalWithBearerScheme()
    {
        var ticket = Ticket(Now.AddDays(1));
        var user = User.Seed(userName: "bob");
        var newPrincipal = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, "bob")], "Bearer"));
        _refreshProtector.Unprotect("tok").Returns(ticket);
        _signInManager.ValidateSecurityStampAsync(ticket.Principal).Returns(user);
        _signInManager.CreateUserPrincipalAsync(user).Returns(newPrincipal);

        var result = await _controller.Refresh(new RefreshRequest { RefreshToken = "tok" });

        var signIn = (MvcSignInResult)result;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(signIn.Principal, Is.SameAs(newPrincipal));
            Assert.That(signIn.AuthenticationScheme, Is.EqualTo(IdentityConstants.BearerScheme));
        }
    }

    // ---------- MetaInfo ----------

    [Test]
    public void MetaInfo_ReflectsRolesNameAndId()
    {
        _controller.WithUser("17", "Bob", "Sysadmin", "Player");

        var meta = _controller.MetaInfo();

        Assert.That(meta, Is.EqualTo(new MetaInfoResponse
        {
            IsSysAdmin = true,
            IsCommissioner = false,
            IsWriter = false,
            IsPlayer = true,
            DisplayName = "Bob",
            UserID = 17,
        }));
    }

    [Test]
    public void MetaInfo_CommissionerOnly()
    {
        _controller.WithUser("3", "Comm", "Commissioner");

        var meta = _controller.MetaInfo();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(meta.IsCommissioner, Is.True);
            Assert.That(meta.IsSysAdmin, Is.False);
            Assert.That(meta.IsPlayer, Is.False);
        }
    }

    [Test]
    public void MetaInfo_WriterOnly()
    {
        _controller.WithUser("4", "Scribe", "Writer");

        var meta = _controller.MetaInfo();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(meta.IsWriter, Is.True);
            Assert.That(meta.IsCommissioner, Is.False);
            Assert.That(meta.IsSysAdmin, Is.False);
        }
    }

    [Test]
    public void MetaInfo_NoNameNoId_DefaultsToFriendAndZero()
    {
        _controller.WithAnonymousUser();

        var meta = _controller.MetaInfo();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(meta.DisplayName, Is.EqualTo("Friend"));
            Assert.That(meta.UserID, Is.Zero);
        }
    }

    [Test]
    public void MetaInfo_NonNumericId_ReturnsZero()
    {
        _controller.WithUser("not-a-number", "Bob");

        Assert.That(_controller.MetaInfo().UserID, Is.Zero);
    }

    [Test]
    public void ExternalLoginCallback_IsPostOnly()
    {
        var attributes = typeof(IdentityController).GetMethod(nameof(IdentityController.ExternalLoginCallback))!
            .GetCustomAttributes(typeof(Microsoft.AspNetCore.Mvc.Routing.HttpMethodAttribute), true)
            .Cast<Microsoft.AspNetCore.Mvc.Routing.HttpMethodAttribute>();
        Assert.That(attributes.SelectMany(a => a.HttpMethods), Is.EquivalentTo(expectedArray));
    }

    [Test]
    public async Task ExternalLoginCallback_UsesCookiesByDefault()
    {
        _signInManager.GetExternalLoginInfoAsync().Returns(Info());
        ExternalResult(IdentitySignInResult.Success);

        await _controller.ExternalLoginCallback();

        Assert.That(_signInManager.AuthenticationScheme, Is.EqualTo(IdentityConstants.ApplicationScheme));
    }

    // ---------- Me ----------

    [Test]
    public void Me_SignedIn_ReturnsMetaInfo()
    {
        _controller.WithUser("17", "Bob", "Commissioner");

        var me = _controller.Me();

        Assert.That(me, Is.EqualTo(new MetaInfoResponse
        {
            IsSysAdmin = false,
            IsCommissioner = true,
            IsWriter = false,
            IsPlayer = false,
            DisplayName = "Bob",
            UserID = 17,
        }));
    }

    [Test]
    public void Me_Visitor_ReturnsNull()
    {
        _controller.WithAnonymousUser();

        Assert.That(_controller.Me(), Is.Null);
    }

    [Test]
    public void Me_NoIdentity_ReturnsNull()
    {
        _controller.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal() } };

        Assert.That(_controller.Me(), Is.Null);
    }

    // ---------- Antiforgery ----------

    [Test]
    public void Antiforgery_ReturnsTheRequestToken()
    {
        _controller.WithAnonymousUser();
        var antiforgery = Substitute.For<Microsoft.AspNetCore.Antiforgery.IAntiforgery>();
        antiforgery.GetAndStoreTokens(_controller.HttpContext)
            .Returns(new Microsoft.AspNetCore.Antiforgery.AntiforgeryTokenSet("request-token", "cookie-token", "form", "X-XSRF-TOKEN"));

        var response = _controller.Antiforgery(antiforgery);

        Assert.That(response.Token, Is.EqualTo("request-token"));
    }

    // ---------- Logout ----------

    [Test]
    public async Task Logout_SignsOutAndReturnsNoContent()
    {
        var result = await _controller.Logout();

        Assert.That(result, Is.TypeOf<NoContentResult>());
        await _signInManager.Received(1).SignOutAsync();
        await _userManager.DidNotReceiveWithAnyArgs().UpdateSecurityStampAsync(default!);
    }

    [Test]
    public async Task Logout_ChangesTheSignedInUsersSecurityStamp()
    {
        var principal = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "5")], "Identity.Application"));
        _controller.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = principal } };
        var user = User.Seed(id: 5, userName: "grif");
        _userManager.GetUserAsync(principal).Returns(user);

        var result = await _controller.Logout();

        Assert.That(result, Is.TypeOf<NoContentResult>());
        await _userManager.Received(1).UpdateSecurityStampAsync(user);
        await _signInManager.Received(1).SignOutAsync();
    }

    // ---------- Authorization attributes ----------

    [Test]
    public void Authorization_OnlyMetaInfoRequiresAuthentication()
    {
        var t = typeof(IdentityController);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(ControllerTestHelpers.ClassAuthorize(t), Is.Null);
            var meta = ControllerTestHelpers.ActionAuthorize(t, nameof(IdentityController.MetaInfo));
            Assert.That(meta, Is.Not.Null);
            Assert.That(meta!.Roles, Is.Null);
            foreach (var action in new[] { "Login", "Register", "ExternalLogin", "ExternalLoginCallback", "Refresh", "ResetPassword", "Me", "Antiforgery", "Logout" })
                Assert.That(ControllerTestHelpers.ActionAuthorize(t, action), Is.Null, action);
        }
    }
}
