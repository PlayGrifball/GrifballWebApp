using GrifballWebApp.Application.Historical;
using GrifballWebApp.Application.Seasons;
using GrifballWebApp.Server.Historical;
using Microsoft.AspNetCore.Mvc;

namespace GrifballWebApp.Server.Test;

/// <summary>PageSourcesController: a page's sources, or 404 for no such page. On a temp-file SQLite GrifballContext.</summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class PageSourcesControllerUnitTests : SqliteGrifballContextFixture
{
    private Task<ActionResult<PageSourcesDto>> Get(SourcePage page, string key)
        => new PageSourcesController().WithUser("1", "someone")
            .Get(page, key, new HistoricalProvenanceService(Db, new SeasonVisibility(Db)), CancellationToken.None);

    [Test]
    public async Task Get_APlayersPage_IsItsSources()
    {
        var result = await Get(SourcePage.User, "1");

        Assert.That(result.Value?.Total, Is.Zero);
    }

    [Test]
    public async Task Get_NoSuchPage_IsNotFound()
    {
        var result = await Get(SourcePage.Season, "999");

        Assert.That((result.Result as ObjectResult)?.StatusCode, Is.EqualTo(404));
    }
}
