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
        // As the API answers: a field at its default is left out, so the first tab (gid 0) has no sheetId
        _handler.Respond = _ => """{"sheets":[{"properties":{"title":"Stats"}},{"properties":{"sheetId":1897324,"title":"Game Results"}},{"properties":{"sheetId":5}}]}""";

        var gids = await Tabs().Gids("abc", CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(gids, Is.EqualTo(new Dictionary<string, string> { ["Stats"] = "0", ["Game Results"] = "1897324" }), "no sheetId is gid 0; a tab without a title is left out");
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

    [Test]
    public void KeyPath_IsTheExportsKeyFile_OnlyWhenItIsThere()
    {
        var file = Path.GetTempFileName();
        try
        {
            string? KeyPath(string? key) => GoogleSheetTabs.KeyPath(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["GoogleSheets:Key"] = key }).Build());

            using (Assert.EnterMultipleScope())
            {
                Assert.That((KeyPath(null), KeyPath("  ")), Is.EqualTo(((string?)null, (string?)null)));
                Assert.That(KeyPath(file), Is.EqualTo(file));
                Assert.That(KeyPath(file + ".missing"), Is.Null, "an optional secret not there: the chart still names its path");
            }
        }
        finally
        {
            File.Delete(file);
        }
    }
}
