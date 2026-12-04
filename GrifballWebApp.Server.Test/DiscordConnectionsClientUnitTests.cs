using GrifballWebApp.Application.Identity;
using GrifballWebApp.Server.Identity;
using Microsoft.Extensions.Logging;
using System.Net;
using System.Net.Http.Headers;

namespace GrifballWebApp.Server.Test;

/// <summary>DiscordConnectionsClient: which of a person's connections count as Xbox accounts of theirs, and what is logged of them.</summary>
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

    private sealed class Log : ILogger<DiscordConnectionsClient>
    {
        public List<string> Lines { get; } = [];
        public bool Listening { get; init; } = true;
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => Listening;
        void ILogger.Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => Lines.Add(formatter(state, exception));
    }

    private static Task<IReadOnlyList<DiscordXboxConnection>> Ask(string body, HttpStatusCode status = HttpStatusCode.OK, Discord? discord = null, Log? log = null)
        => new DiscordConnectionsClient(new HttpClient(discord ?? new Discord(status, body)), log ?? new Log()).VerifiedXboxesAsync("the-token");

    private const string Several = """
        [{"id":"1","name":"github-name","type":"github","verified":true},
         {"id":"2","name":"Nobody","type":"xbox","verified":false},
         {"id":"3","name":"Revoked","type":"xbox","verified":true,"revoked":true},
         {"id":"2535400000000001","name":"Sgt Grif","type":"xbox","verified":true,"revoked":false,"visibility":0,"access_token":"secret-value"},
         {"id":"2535400000000002","name":"Second","type":"xbox","verified":true}]
        """;

    [Test]
    public async Task EveryVerifiedXboxConnection_IsTheirs_InDiscordsOrder()
    {
        var discord = new Discord(HttpStatusCode.OK, Several);

        var connections = await Ask("", discord: discord);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(connections, Is.EqualTo(new[] { new DiscordXboxConnection("2535400000000001", "Sgt Grif"), new DiscordXboxConnection("2535400000000002", "Second") }));
            Assert.That(discord.Request!.RequestUri!.ToString(), Is.EqualTo(DiscordConnectionsClient.Endpoint));
            Assert.That(discord.Request.Headers.Authorization, Is.EqualTo(new AuthenticationHeaderValue("Bearer", "the-token")));
        }
    }

    [Test]
    public async Task EachXboxEntry_IsLoggedWhole_WithoutAnyToken()
    {
        var log = new Log();

        await Ask(Several, log: log);

        var all = string.Join('\n', log.Lines);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(log.Lines, Has.Count.EqualTo(5), "the summary and the four Xbox entries");
            Assert.That(all, Does.Contain("github, xbox, xbox, xbox, xbox"));
            Assert.That(all, Does.Contain("2535400000000001").And.Contain("\"visibility\":0").And.Contain("Revoked"));
            Assert.That(all, Does.Not.Contain("github-name"));
            Assert.That(all, Does.Not.Contain("secret-value").And.Not.Contain("the-token"));
        }
    }

    [Test]
    public async Task WithNobodyListening_NothingIsLogged()
    {
        var log = new Log { Listening = false };

        var connections = await Ask(Several, log: log);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(connections, Has.Count.EqualTo(2));
            Assert.That(log.Lines, Is.Empty);
        }
    }

    [TestCase("[]")]
    [TestCase("null")]
    [TestCase("[null]")]
    [TestCase("""[{"id":"1","name":"x","type":"steam","verified":true}]""")]
    [TestCase("""[{"id":"","name":"x","type":"xbox","verified":true}]""")]
    [TestCase("""[{"id":"1","name":" ","type":"xbox","verified":true}]""")]
    public async Task WithoutAUsableXboxConnection_ThereIsNone(string body)
        => Assert.That(await Ask(body), Is.Empty);

    [Test]
    public async Task ARefusal_Throws_WithTheStatusAlone()
    {
        var error = await Assert.ThrowsAsync<HttpRequestException>(() => Ask("""{"message":"401: Unauthorized"}""", HttpStatusCode.Unauthorized));

        Assert.That(error!.Message, Is.EqualTo("Discord refused to list the connections: 401"));
    }
}
