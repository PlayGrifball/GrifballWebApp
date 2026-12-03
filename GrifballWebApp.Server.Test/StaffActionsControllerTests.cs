using GrifballWebApp.Application.Audit;
using GrifballWebApp.Application.Dtos;
using GrifballWebApp.Domain.Players;
using GrifballWebApp.Server.Audit;

namespace GrifballWebApp.Server.Test;

/// <summary>StaffActionsController: staff only, a token may read it, and it answers the page the service reads.</summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class StaffActionsControllerUnitTests : SqliteGrifballContextFixture
{
    [Test]
    public void Controller_RequiresCommissionerOrSysadmin()
        => Assert.That(ControllerTestHelpers.ClassAuthorize(typeof(StaffActionsController))!.Roles, Is.EqualTo("Commissioner,Sysadmin"));

    // Reading the log changes nothing, so a token may (the one choice every staff-only action makes, #549)
    [Test]
    public void List_AllowsAnAccessToken()
        => Assert.That(ControllerTestHelpers.ActionAllowsAccessToken(typeof(StaffActionsController), nameof(StaffActionsController.List)), Is.True);

    [Test]
    public async Task List_AnswersThePageTheServiceReads_NewestFirst()
    {
        var staff = Domain.Players.User.Seed(userName: "commish-login", displayName: "Commish");
        Db.Users.Add(staff);
        await Db.SaveChangesAsync();
        var at = new DateTime(2026, 12, 2, 10, 0, 0, DateTimeKind.Utc);
        Db.StaffActions.AddRange(StaffAction.Record(staff.Id, at, "Season created", "Winter", "/season/1"), StaffAction.Record(staff.Id, at.AddHours(1), "Season edited", "Winter"));
        await Db.SaveChangesAsync();

        var page = await new StaffActionsController(new StaffActionService(Db)).List(new PaginationFilter(1, 1), CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(page.TotalCount, Is.EqualTo(2));
            Assert.That(page.Results.Select(a => (a.Action, a.ActorName)), Is.EqualTo(new[] { ("Season edited", "Commish") }));
        }
    }
}
