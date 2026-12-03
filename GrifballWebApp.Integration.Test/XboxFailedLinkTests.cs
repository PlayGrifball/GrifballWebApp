using GrifballWebApp.Server.Identity;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OAuth;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using System.Net;

namespace GrifballWebApp.Integration.Test;

/// <summary>A Microsoft sign-in that comes back to /signin-xbox and fails goes back where it started: through the real OAuth handler.</summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class XboxFailedLinkTests
{
    private sealed class Xbox : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var url = request.RequestUri!.ToString();
            if (url == XboxAuthentication.TokenEndpoint)
                return Json(HttpStatusCode.OK, """{"access_token":"msa","token_type":"Bearer"}""");
            // No Xbox profile on the Microsoft account: XSTS refuses
            return url == XboxAuthentication.UserTokenEndpoint
                ? Json(HttpStatusCode.OK, """{"Token":"user"}""")
                : Json(HttpStatusCode.Unauthorized, """{"XErr":2148916233}""");
        }

        private static Task<HttpResponseMessage> Json(HttpStatusCode status, string body)
            => Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json") });
    }

    [TestCase("profile/5?linkCallback=true", "/profile/5?xboxError=noProfile")]
    [TestCase("login?callback=true", "/login?xboxError=noProfile")]
    public async Task AnAccountXboxRefuses_GoesBackWhereItStarted(string startedFrom, string expected)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Xbox:ClientId"] = "id", ["Xbox:ClientSecret"] = "secret" }).Build();
        builder.Services.AddAuthentication().AddCookie(IdentityConstants.ExternalScheme).AddXbox(configuration);
        builder.Services.PostConfigure<OAuthOptions>(XboxAuthentication.Scheme, o => o.Backchannel = new HttpClient(new Xbox()));
        await using var app = builder.Build();
        app.UseAuthentication();
        app.MapGet("/challenge", () => Results.Challenge(new AuthenticationProperties { RedirectUri = startedFrom }, [XboxAuthentication.Scheme]));
        await app.StartAsync();
        using var client = app.GetTestClient();

        using var challenge = await client.GetAsync("/challenge");
        var state = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(challenge.Headers.Location!.Query)["state"].ToString();
        using var back = new HttpRequestMessage(HttpMethod.Get, $"{XboxAuthentication.CallbackPath}?code=abc&state={Uri.EscapeDataString(state)}");
        back.Headers.Add("Cookie", string.Join("; ", challenge.Headers.GetValues("Set-Cookie").Select(c => c.Split(';')[0])));
        using var response = await client.SendAsync(back);

        Assert.That(response.Headers.Location?.ToString(), Is.EqualTo(expected));
    }
}
