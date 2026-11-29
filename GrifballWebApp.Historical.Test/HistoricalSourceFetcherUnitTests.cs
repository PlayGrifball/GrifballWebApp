using GrifballWebApp.Historical.Sources;

namespace GrifballWebApp.Historical.Test;

[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
public class HistoricalSourceFetcherUnitTests
{
    [Test]
    public void Configure_GivesTheClientTheRefreshsUserAgentTimeoutAndBuffer()
    {
        using var client = new HttpClient();

        HistoricalSourceFetcher.Configure(client);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(client.DefaultRequestHeaders.UserAgent.ToString(), Is.EqualTo("GrifballWebApp/1.0 (historical archive)"));
            Assert.That(client.Timeout, Is.EqualTo(TimeSpan.FromMinutes(2)));
            Assert.That(client.MaxResponseContentBufferSize, Is.EqualTo(64 * 1024 * 1024));
        }
    }

    // As Google's editor page embeds its tabs (an Excel file in Drive, WL23's schedule, trimmed): each tab's gid and name in a
    // JSON string inside the page's own; a hidden tab too. Names made up to show the escapes: an & and a quote, and one escaped wrongly (left out).
    private const string EditPage = """
        <html><script>var x = [[21350203,"[4,0,\"1548123440\",[{\"1\":[[0,0,\"Game History\"],[{\"1\":6,\"2\":0,\"9\":0}]]}],1000,32]"],
        [21350203,"[4,0,\"865256829\",[{\"1\":[[0,0,\"Schedule\"],[{\"1\":2}]]}],1000,26]"],
        [21350203,"[4,0,\"42\",[{\"1\":[[0,0,\"Stats \\u0026 Standings\"]]}]]"],
        [21350203,"[4,0,\"43\",[{\"1\":[[0,0,\"The \\\"Real\\\" Stats\"]]}]]"],
        [21350203,"[4,0,\"44\",[{\"1\":[[0,0,\"Bad \\x\"]]}]]"]];</script></html>
        """;

    [Test]
    public async Task PageTabGids_ReadEachTabsGidAndName_FromTheEditorsPage()
    {
        var asked = new List<string>();
        var fetcher = new HistoricalSourceFetcher(new HttpClient(new HistoricalSourcesFakeHandler(request =>
        {
            asked.Add(request.RequestUri!.ToString());
            return HistoricalSourcesFakeHandler.Ok(System.Text.Encoding.UTF8.GetBytes(EditPage), "text/html");
        })));

        var gids = await fetcher.PageTabGids("10wxiYzEgZb4H6cZhZMw0v-k0yrDvaOpi", CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(gids, Is.EqualTo(new Dictionary<string, string>
            {
                ["Game History"] = "1548123440", ["Schedule"] = "865256829", ["Stats & Standings"] = "42", ["The \"Real\" Stats"] = "43",
            }));
            Assert.That(asked.Single(), Is.EqualTo("https://docs.google.com/spreadsheets/d/10wxiYzEgZb4H6cZhZMw0v-k0yrDvaOpi/edit"));
        }
    }

    [Test]
    public async Task PageTabGids_APageWithoutTabs_OrRefused_IsNone()
    {
        var empty = new HistoricalSourceFetcher(new HttpClient(new HistoricalSourcesFakeHandler(_ =>
            HistoricalSourcesFakeHandler.Ok(System.Text.Encoding.UTF8.GetBytes("<html>sign in</html>"), "text/html"))));
        var refused = new HistoricalSourceFetcher(new HttpClient(new HistoricalSourcesFakeHandler(_ =>
            HistoricalSourcesFakeHandler.Status(System.Net.HttpStatusCode.NotFound))));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(await empty.PageTabGids("k", CancellationToken.None), Is.Null);
            Assert.That(await refused.PageTabGids("k", CancellationToken.None), Is.Null);
        }
    }
}
