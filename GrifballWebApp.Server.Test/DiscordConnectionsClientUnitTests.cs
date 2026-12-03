using GrifballWebApp.Server.Identity;
using System.Net;
using System.Net.Http.Headers;

namespace GrifballWebApp.Server.Test;

/// <summary>DiscordConnectionsClient: which of a person's connections counts as their Xbox account.</summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class DiscordConnectionsClientUnitTests
{
    private sealed class Discord(HttpStatusCode status, string body) : HttpMessageHandler
    {
        public HttpRequestMessage? Request { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Request = request;
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body) });
        }
    }

    private static Task<DiscordXboxConnection?> Ask(string body, HttpStatusCode status = HttpStatusCode.OK, Discord? discord = null)
        => new DiscordConnectionsClient(new HttpClient(discord ?? new Discord(status, body))).VerifiedXboxAsync("the-token");

    [Test]
    public async Task TheFirstVerifiedXboxConnection_IsTheirs()
    {
        var discord = new Discord(HttpStatusCode.OK, """
            [{"id":"1","name":"github-name","type":"github","verified":true},
             {"id":"2","name":"Nobody","type":"xbox","verified":false},
             {"id":"3","name":"Revoked","type":"xbox","verified":true,"revoked":true},
             {"id":"2535400000000001","name":"Sgt Grif","type":"xbox","verified":true,"revoked":false,"visibility":0},
             {"id":"2535400000000002","name":"Second","type":"xbox","verified":true}]
            """);

        var connection = await Ask("", discord: discord);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(connection, Is.EqualTo(new DiscordXboxConnection("2535400000000001", "Sgt Grif")));
            Assert.That(discord.Request!.RequestUri!.ToString(), Is.EqualTo(DiscordConnectionsClient.Endpoint));
            Assert.That(discord.Request.Headers.Authorization, Is.EqualTo(new AuthenticationHeaderValue("Bearer", "the-token")));
        }
    }

    [TestCase("[]")]
    [TestCase("null")]
    [TestCase("""[{"id":"1","name":"x","type":"steam","verified":true}]""")]
    [TestCase("""[{"id":"","name":"x","type":"xbox","verified":true}]""")]
    [TestCase("""[{"id":"1","name":" ","type":"xbox","verified":true}]""")]
    public async Task WithoutAUsableXboxConnection_ThereIsNone(string body)
        => Assert.That(await Ask(body), Is.Null);

    [Test]
    public async Task ARefusal_Throws_WithTheStatusAlone()
    {
        var error = await Assert.ThrowsAsync<HttpRequestException>(() => Ask("""{"message":"401: Unauthorized"}""", HttpStatusCode.Unauthorized));

        Assert.That(error!.Message, Is.EqualTo("Discord refused to list the connections: 401"));
    }
}
