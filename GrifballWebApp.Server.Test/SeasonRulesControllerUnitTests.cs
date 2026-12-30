using GrifballWebApp.Application.Rules;
using GrifballWebApp.Domain.League;
using GrifballWebApp.Server.Rules;
using Microsoft.AspNetCore.Http;

namespace GrifballWebApp.Server.Test;

/// <summary>Who reads a season's rules, who writes them, and what the actions answer (<see cref="SeasonRulesController"/>).</summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class SeasonRulesControllerUnitTests : SqliteGrifballContextFixture
{
    private const string Text = """{"type":"doc","content":[{"type":"paragraph","content":[{"type":"text","text":"Hi"}]}]}""";

    private SeasonRulesController Controller(params string[] roles) => new SeasonRulesController(new SeasonRulesService(Db)).WithUser("1", roles: roles);

    private async Task<int> AddSeason(string name)
    {
        var season = Season.Seed(seasonName: name);
        Db.Seasons.Add(season);
        await Db.SaveChangesAsync();
        return season.SeasonID;
    }

    [TestCase(nameof(SeasonRulesController.Write))]
    [TestCase(nameof(SeasonRulesController.Publish))]
    [TestCase(nameof(SeasonRulesController.Unpublish))]
    [TestCase(nameof(SeasonRulesController.Copy))]
    public void Changing_IsForCommissionersAndSysadmins_AndOpenToTheirAgents(string action)
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(ControllerTestHelpers.ActionAuthorize(typeof(SeasonRulesController), action)?.Roles, Is.EqualTo("Commissioner,Sysadmin"));
            Assert.That(ControllerTestHelpers.ActionAllowsAccessToken(typeof(SeasonRulesController), action), Is.True);
        }
    }

    [Test]
    public void Reading_IsForEveryone()
        => Assert.That(ControllerTestHelpers.ActionAllowsAnonymous(typeof(SeasonRulesController), nameof(SeasonRulesController.Get)), Is.True);

    [Test]
    public async Task Rules_AreWritten_Published_Read_Unpublished_AndCopied_AgainstTheVersionRead()
    {
        var one = await AddSeason("One");
        var two = await AddSeason("Two");
        var staff = Controller("Commissioner");

        var drafted = await staff.Write(one, new SaveSeasonRulesRequest { Content = Text }, CancellationToken.None);
        var publishedRules = await staff.Publish(one, new SeasonRulesVersionRequest { Version = drafted.Version }, CancellationToken.None);
        var readByAnyone = await Controller().Get(one, CancellationToken.None);
        var copied = await staff.Copy(two, new CopySeasonRulesRequest { FromSeasonID = one }, CancellationToken.None);
        var unpublished = await staff.Unpublish(one, new SeasonRulesVersionRequest { Version = publishedRules.Version }, CancellationToken.None);
        var hiddenFromAnyone = await Controller().Get(one, CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(drafted.IsPublished, Is.False);
            Assert.That(publishedRules.IsPublished, Is.True);
            Assert.That(readByAnyone.Content, Is.Not.Null);
            Assert.That((copied.SeasonID, copied.IsPublished), Is.EqualTo((two, false)));
            Assert.That(unpublished.IsPublished, Is.False);
            Assert.That(hiddenFromAnyone.Content, Is.Null);
        }
    }

    [Test]
    public async Task ASaveFromAnOlderVersion_IsAConflict_ThatTheApiAnswersWith409()
    {
        var season = await AddSeason("One");
        var staff = Controller("Sysadmin");
        var first = await staff.Write(season, new SaveSeasonRulesRequest { Content = Text }, CancellationToken.None);
        await staff.Write(season, new SaveSeasonRulesRequest { Content = Text, Version = first.Version }, CancellationToken.None);

        var stale = await Assert.ThrowsAsync<SeasonRulesConflictException>(() => staff.Write(season, new SaveSeasonRulesRequest { Content = Text, Version = first.Version }, CancellationToken.None));

        var problem = GlobalExceptionHandler.Expected(stale!);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(problem?.Status, Is.EqualTo(StatusCodes.Status409Conflict));
            Assert.That(stale!.Message, Is.EqualTo(SeasonRulesService.Conflict));
        }
    }
}
