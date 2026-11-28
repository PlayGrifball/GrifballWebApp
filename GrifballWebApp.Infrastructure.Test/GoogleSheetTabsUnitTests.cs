using System.Net;
using GrifballWebApp.Infrastructure.Excel;
using Microsoft.Extensions.Configuration;

namespace GrifballWebApp.Infrastructure.Test;

/// <summary>GoogleSheetTabs: a workbook's tabs' gids through the Sheets API, on a fake handler (no key file, no network).</summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class GoogleSheetTabsUnitTests
{
    private readonly FakeSheetsHandler _handler = new();

    private GoogleSheetTabs Tabs() => new(FakeSheetsHttpClientFactory.SheetsServiceOn(_handler));

    [Test]
    public async Task Gids_AreEachTabsIDByItsName_AskingForNothingElse()
    {
        _handler.Respond = _ => """{"sheets":[{"properties":{"sheetId":0,"title":"Stats"}},{"properties":{"sheetId":1897324,"title":"Game Results"}},{"properties":{"title":"No ID"}}]}""";

        var gids = await Tabs().Gids("abc", CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(gids, Is.EqualTo(new Dictionary<string, string> { ["Stats"] = "0", ["Game Results"] = "1897324" }), "a tab without an ID is left out");
            Assert.That(_handler.Requests.Single().Url, Does.Contain("/v4/spreadsheets/abc").And.Contain("fields=sheets.properties(sheetId,title)"));
        }
    }

    [Test]
    public async Task Gids_ASheetTheAccountCantOpen_IsNone()
    {
        _handler.Status = HttpStatusCode.Forbidden;
        _handler.Respond = _ => """{"error":{"code":403,"message":"The caller does not have permission","status":"PERMISSION_DENIED"}}""";

        Assert.That(await Tabs().Gids("private", CancellationToken.None), Is.Null);
    }

    [TestCase(null, null)]
    [TestCase("  ", null)]
    [TestCase("/etc/google-credentials/grifball.json", "/etc/google-credentials/grifball.json")]
    public void KeyPath_IsTheExportsKeyFile_WhenSet(string? key, string? expected)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["GoogleSheets:Key"] = key }).Build();

        Assert.That(GoogleSheetTabs.KeyPath(configuration), Is.EqualTo(expected));
    }
}
