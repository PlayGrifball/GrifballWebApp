using GrifballWebApp.Domain.League;
using GrifballWebApp.Application.Identity;
using GrifballWebApp.Application.Seasons;
using GrifballWebApp.Application.Stats;
using GrifballWebApp.Application.Tools;

namespace GrifballWebApp.Server.Test;

/// <summary>The agents' tools for a season's awards (#885): staff's alone, on the awards editor's service, a refusal their answer.</summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class AwardToolsUnitTests : SqliteGrifballContextFixture
{
    private static readonly ToolCaller Commissioner = new(1, [SiteRoles.Commissioner]);
    private static readonly ToolCaller Player = new(3, [SiteRoles.Player]);
    private static readonly string[] StaffRoles = [SiteRoles.Commissioner, SiteRoles.Sysadmin];

    private SeasonAwardService Awards() => new(Db, new SeasonStatsService(Db), NSubstitute.Substitute.For<GrifballWebApp.Application.Database.IDatabaseLocks>());

    private SeasonAwardVotingService Voting() => new(Db, NSubstitute.Substitute.For<GrifballWebApp.Application.Database.IDatabaseLocks>());

    private SeasonService Seasons() => new(Db, new SeasonStatsService(Db), Visibility());

    private SeasonVisibility Visibility() => new(Db);

    private CommissionerAwardTools Giving(ToolCaller caller) => new(caller, Awards(), Voting(), Seasons(), Visibility());

    private StaffAwardTools Reading(ToolCaller caller) => new(caller, Awards(), Voting(), Seasons(), Visibility());

    [Test]
    public async Task EachAwardTool_RefusesACallerWithoutStaffsRoles()
    {
        var refusals = new[]
        {
            await Assert.ThrowsAsync<ToolException>(() => Reading(Player).GetSeasonAwards()),
            await Assert.ThrowsAsync<ToolException>(() => Reading(Player).SuggestSeasonAwards()),
            await Assert.ThrowsAsync<ToolException>(() => Giving(Player).GiveSeasonAward("MVP", [])),
            await Assert.ThrowsAsync<ToolException>(() => Giving(Player).ChangeSeasonAward("MVP", "MVP", [])),
            await Assert.ThrowsAsync<ToolException>(() => Giving(Player).RemoveSeasonAward("MVP")),
            await Assert.ThrowsAsync<ToolException>(() => Giving(Player).PublishSeasonAwards()),
            await Assert.ThrowsAsync<ToolException>(() => Giving(Player).ReopenAwardVoting(DateTime.UtcNow.AddDays(1))),
            await Assert.ThrowsAsync<ToolException>(() => Giving(Player).WithdrawSeasonAwards()),
        };

        Assert.That(refusals.Select(r => r!.Message), Has.All.StartWith("Only a"));
    }

    [Test]
    public async Task Awards_AreGiven_Published_AndRead_ThroughTheTools()
    {
        var season = await AddSeason("Spring");
        var user = await AddUser(7, "Alpha");

        var given = await Giving(Commissioner).GiveSeasonAward("MVP", [new SeasonAwardWinnerRequestDto { UserID = user.Id }], season.SeasonID);
        var drafts = await Reading(Commissioner).GetSeasonAwards(season.SeasonID);
        var changed = await Giving(Commissioner).ChangeSeasonAward("MVP", "MVP", [new SeasonAwardWinnerRequestDto { UserID = user.Id, Value = "3" }], season.SeasonID);
        var published = await Giving(Commissioner).PublishSeasonAwards(null, season.SeasonID);
        var nothing = await Giving(Commissioner).PublishSeasonAwards(null, season.SeasonID);
        var back = await Giving(Commissioner).WithdrawSeasonAwards(["MVP"], season.SeasonID);
        var removed = await Giving(Commissioner).RemoveSeasonAward("MVP", season.SeasonID);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(given, Does.Contain("MVP").And.Contain("draft"));
            Assert.That(drafts.Select(a => (a.Name, a.IsPublished)), Is.EqualTo(new[] { ("MVP", false) }));
            Assert.That(changed, Is.EqualTo("The award MVP is changed."));
            Assert.That(published, Is.EqualTo("Published: MVP."));
            Assert.That(nothing, Is.EqualTo("No draft was left to publish."));
            Assert.That(back, Is.EqualTo("Back to drafts: MVP."));
            Assert.That(removed, Is.EqualTo("The award MVP is removed."));
            Assert.That(await Reading(Commissioner).GetSeasonAwards(season.SeasonID), Is.Empty);
        }
    }

    [Test]
    public async Task TheVoting_IsSetUp_Opened_Moved_Closed_AndRead_ThroughTheTools()
    {
        var season = await AddSeason("Spring");
        var id = season.SeasonID;
        var closes = DateTime.UtcNow.AddDays(2);

        var badKind = await Assert.ThrowsAsync<ToolException>(() => Giving(Commissioner).SetUpAwardVoting("MVP", "Everyone", id));
        var setUp = await Giving(Commissioner).SetUpAwardVoting("MVP", "player", id);
        await Giving(Commissioner).SetUpAwardVoting("Rookie", "Team", id);
        var removed = await Giving(Commissioner).RemoveAwardFromVoting("Rookie", id);
        var before = await Reading(Commissioner).GetSeasonAwardVoting(id);
        var opened = await Giving(Commissioner).OpenAwardVoting(closes, id);
        var moved = await Giving(Commissioner).ChangeAwardVotingClose(closes.AddDays(1), id);
        var during = await Reading(Commissioner).GetSeasonAwardVoting(id);
        var closed = await Giving(Commissioner).CloseAwardVoting(id);
        var after = await Reading(Commissioner).GetSeasonAwardVoting(id);
        var suggestions = await Reading(Commissioner).SuggestSeasonAwards(id);
        var reopened = await Giving(Commissioner).ReopenAwardVoting(closes, seasonID: id);
        var byHand = await Assert.CatchAsync(() => Giving(Commissioner).CloseAwardVoting(id));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(badKind!.Message, Is.EqualTo("Say who can win it: Player or Team."));
            Assert.That(setUp, Is.EqualTo("The award MVP is on the ballot."));
            Assert.That(removed, Is.EqualTo("The award Rookie is off the ballot."));
            Assert.That((before.Stage, before.Awards.Select(a => a.Name)), Is.EqualTo((AwardVotingStage.NotOpened, new List<string> { "MVP" })));
            Assert.That(opened, Is.EqualTo("Voting is open."));
            Assert.That(moved, Is.EqualTo("The closing time is changed."));
            Assert.That((during.Stage, during.ClosesAt), Is.EqualTo((AwardVotingStage.Open, closes.AddDays(1))));
            Assert.That(closed, Does.StartWith("Voting is closed and counted"));
            Assert.That(after.Stage, Is.EqualTo(AwardVotingStage.Closed));
            Assert.That(suggestions, Is.Empty);
            Assert.That(reopened, Is.EqualTo("Voting is open again."));
            Assert.That(byHand!.Message, Does.StartWith("A reopened vote can't be closed by hand"));
        }
    }

    [Test]
    public void TheAwardTools_AreForStaff_AndTheChangingOnesChangeData()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(GrifTools.RolesByName["give_season_award"], Is.EquivalentTo(StaffRoles));
            Assert.That(GrifTools.RolesByName["get_season_awards"], Is.EquivalentTo(StaffRoles));
            Assert.That(GrifTools.IsReadOnlyTool("get_season_awards"), Is.True);
            Assert.That(GrifTools.IsReadOnlyTool("suggest_season_awards"), Is.True);
            Assert.That(GrifTools.IsReadOnlyTool("publish_season_awards"), Is.False);
            Assert.That(GrifTools.IsReadOnlyTool("give_season_award"), Is.False);
        }
    }
}
