using GrifballWebApp.Server.Identity;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OAuth;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using System.Net;
using System.Security.Claims;
using System.Text.Json;

namespace GrifballWebApp.Server.Test;

/// <summary>XboxAuthentication: the provider is offered only with a Microsoft app, and a sign-in's claims come from Xbox's
/// two token exchanges.</summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class XboxAuthenticationUnitTests
{
    private const string UserToken = """{"Token":"user-token"}""";

    private sealed class Xbox(HttpStatusCode xstsStatus, string xsts) : HttpMessageHandler
    {
        public List<(string Url, string Body)> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var url = request.RequestUri!.ToString();
            Requests.Add((url, await request.Content!.ReadAsStringAsync(cancellationToken)));
            return url == XboxAuthentication.UserTokenEndpoint
                ? new(HttpStatusCode.OK) { Content = new StringContent(UserToken) }
                : new(xstsStatus) { Content = new StringContent(xsts) };
        }
    }

    private static OAuthCreatingTicketContext Context(Xbox xbox)
    {
        var options = new OAuthOptions { Backchannel = new HttpClient(xbox) };
        var identity = new ClaimsIdentity("Xbox");
        return new OAuthCreatingTicketContext(new ClaimsPrincipal(identity), new AuthenticationProperties(), new DefaultHttpContext(),
            new AuthenticationScheme("Xbox", "Xbox", typeof(OAuthHandler<OAuthOptions>)), options, options.Backchannel,
            OAuthTokenResponse.Success(JsonDocument.Parse("""{"access_token":"msa-token"}""")), default);
    }

    [Test]
    public async Task TheClaims_AreTheXuidAndGamertag()
    {
        var xbox = new Xbox(HttpStatusCode.OK, """{"DisplayClaims":{"xui":[{"xid":"2533274800000000","gtg":"Some Tag"}]}}""");
        var context = Context(xbox);

        await XboxAuthentication.AddXboxClaims(context);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(context.Identity!.FindFirst(ClaimTypes.NameIdentifier)?.Value, Is.EqualTo("2533274800000000"));
            Assert.That(context.Identity.FindFirst(ClaimTypes.Name)?.Value, Is.EqualTo("Some Tag"));
            Assert.That(xbox.Requests.Select(r => r.Url), Is.EqualTo(new[] { XboxAuthentication.UserTokenEndpoint, XboxAuthentication.XstsEndpoint }));
            Assert.That(xbox.Requests[0].Body, Does.Contain("\"RpsTicket\":\"d=msa-token\""));
            Assert.That(xbox.Requests[1].Body, Does.Contain("\"UserTokens\":[\"user-token\"]"));
        }
    }

    [TestCase("""{"DisplayClaims":{"xui":[{"gtg":"Some Tag"}]}}""")]
    [TestCase("""{"DisplayClaims":{"xui":[{"xid":"1"}]}}""")]
    public async Task ASignInWithoutBoth_Fails(string xsts)
        => await Assert.ThrowsAsync<AuthenticationFailureException>(() => XboxAuthentication.AddXboxClaims(Context(new Xbox(HttpStatusCode.OK, xsts))));

    [Test]
    public async Task ARefusal_SaysWhy_WithoutTheBody()
    {
        var xbox = new Xbox(HttpStatusCode.Unauthorized, """{"XErr":2148916233,"Message":"secret"}""");

        var error = await Assert.ThrowsAsync<AuthenticationFailureException>(() => XboxAuthentication.AddXboxClaims(Context(xbox)));

        Assert.That(error!.Message, Is.EqualTo("Xbox refused the sign-in: 401 XErr 2148916233"));
    }

    [TestCase(null, 0)]
    [TestCase("client", 1)]
    public async Task TheProvider_IsOfferedOnlyWithAClientId(string? clientId, int schemes)
    {
        var services = new ServiceCollection();
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Xbox:ClientId"] = clientId, ["Xbox:ClientSecret"] = "secret" }).Build();
        services.AddAuthentication().AddXbox(configuration);
        await using var provider = services.BuildServiceProvider();

        var all = await provider.GetRequiredService<IAuthenticationSchemeProvider>().GetAllSchemesAsync();

        Assert.That(all.Count(s => s.Name == XboxAuthentication.Scheme), Is.EqualTo(schemes));
    }

    [TestCase("""{"Message":"secret"}""")]
    [TestCase("not json")]
    public async Task ARefusalWithoutAnXErr_GivesTheStatusAlone(string body)
    {
        var error = await Assert.ThrowsAsync<AuthenticationFailureException>(
            () => XboxAuthentication.AddXboxClaims(Context(new Xbox(HttpStatusCode.BadGateway, body))));

        Assert.That(error!.Message.TrimEnd(), Is.EqualTo("Xbox refused the sign-in: 502"));
    }

    [Test]
    public async Task TheProvider_AsksForXboxSignIn_OnItsOwnCallback()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDataProtection();
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Xbox:ClientId"] = "client", ["Xbox:ClientSecret"] = "secret" }).Build();
        services.AddAuthentication().AddXbox(configuration);
        await using var provider = services.BuildServiceProvider();

        var options = provider.GetRequiredService<IOptionsMonitor<OAuthOptions>>().Get(XboxAuthentication.Scheme);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(options.CallbackPath.Value, Is.EqualTo("/signin-xbox"));
            Assert.That(string.Join(' ', options.Scope), Is.EqualTo("XboxLive.signin"));
            Assert.That(options.AuthorizationEndpoint, Is.EqualTo(XboxAuthentication.AuthorizationEndpoint));
            Assert.That(options.UsePkce, Is.True);
        }
    }

    [Test]
    public async Task AClientIdWithoutASecret_Fails()
    {
        var services = new ServiceCollection();
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Xbox:ClientId"] = "client" }).Build();
        services.AddAuthentication().AddXbox(configuration);
        await using var provider = services.BuildServiceProvider();

        Assert.That(() => provider.GetRequiredService<IOptionsMonitor<OAuthOptions>>().Get(XboxAuthentication.Scheme),
            Throws.Exception.With.Message.EqualTo("Xbox:ClientSecret is missing"));
    }

    [TestCase("Xbox refused the sign-in: 401 XErr 2148916233", "noProfile")]
    [TestCase("Xbox refused the sign-in: 401 XErr 2148916238", "child")]
    [TestCase("Xbox refused the sign-in: 502 ", "failed")]
    [TestCase("Access was denied by the resource owner or by the remote server.", "failed")]
    public async Task AFailedSignIn_GoesBackToTheLoginPage_SayingWhich_NeverABareError(string failure, string expected)
    {
        var http = new DefaultHttpContext();
        var context = new RemoteFailureContext(http, new AuthenticationScheme("Xbox", "Xbox", typeof(OAuthHandler<OAuthOptions>)), new OAuthOptions(),
            new AuthenticationFailureException(failure));

        await XboxAuthentication.BackWithTheError(context);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(http.Response.Headers.Location.ToString(), Is.EqualTo("/login?xboxError=" + expected));
            Assert.That(context.Result?.Handled, Is.True);
        }
    }

    [TestCase("profile/5?linkCallback=true", "/profile/5?xboxError=failed")]
    [TestCase("login?callback=true&followUp=%2Fverify", "/login?xboxError=failed")]
    public async Task AFailedSignIn_GoesBackWhereALinkStarted(string startedFrom, string expected)
    {
        // A signed-in player linking from their profile is not sent to the login page
        var http = new DefaultHttpContext();
        var context = new RemoteFailureContext(http, new AuthenticationScheme("Xbox", "Xbox", typeof(OAuthHandler<OAuthOptions>)), new OAuthOptions(),
            new AuthenticationFailureException("Access was denied by the resource owner or by the remote server."))
        {
            Properties = new AuthenticationProperties { RedirectUri = startedFrom },
        };

        await XboxAuthentication.BackWithTheError(context);

        Assert.That(http.Response.Headers.Location.ToString(), Is.EqualTo(expected));
    }
}
