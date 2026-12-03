using GrifballWebApp.Application.LateLeague;
using GrifballWebApp.Domain.LateLeague;
using GrifballWebApp.Server.LateLeague;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace GrifballWebApp.Server.Test;

/// <summary>Who may read and change Late League events, and what the actions answer.</summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class LateLeagueEventsControllerUnitTests : SqliteGrifballContextFixture
{
    private static readonly DateTime Now = DateTime.UtcNow;
    private static readonly string[] Renamed = ["Renamed"];

    private LateLeagueEventsController Controller(params string[] roles) => new LateLeagueEventsController(new LateLeagueEventService(Db)).WithUser("1", roles: roles);

    private static SaveLateLeagueEventRequest Request(string name = "Winter wins", int startsInDays = 2) => new()
    {
        Name = name,
        StartsAt = Now.AddDays(startsInDays),
        EndsAt = Now.AddDays(startsInDays + 7),
        Metric = LateLeagueEventMetric.Wins,
        MinGames = 3,
    };

    [TestCase(nameof(LateLeagueEventsController.Create))]
    [TestCase(nameof(LateLeagueEventsController.Edit))]
    [TestCase(nameof(LateLeagueEventsController.Delete))]
    [TestCase(nameof(LateLeagueEventsController.Medals))]
    public void Changing_IsForCommissionersAndSysadmins(string action)
        => Assert.That(ControllerTestHelpers.ActionAuthorize(typeof(LateLeagueEventsController), action)?.Roles, Is.EqualTo("Commissioner,Sysadmin"));

    [TestCase(nameof(LateLeagueEventsController.List))]
    [TestCase(nameof(LateLeagueEventsController.Get))]
    public void Reading_IsForEveryone(string action)
        => Assert.That(ControllerTestHelpers.ActionAllowsAnonymous(typeof(LateLeagueEventsController), action), Is.True);

    [Test]
    public async Task AnEvent_IsCreated_Read_Edited_AndDeleted()
    {
        var controller = Controller("Commissioner");

        var created = (CreatedAtRouteResult)await controller.Create(Request(), CancellationToken.None);
        var id = ((LateLeagueEventDto)created.Value!).LateLeagueEventID;
        var detail = await controller.Get(id, CancellationToken.None);
        var edited = await controller.Edit(id, Request("Renamed"), CancellationToken.None);
        var list = await controller.List(CancellationToken.None);
        var deleted = await controller.Delete(id, CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That((created.RouteName, created.RouteValues!["lateLeagueEventID"]), Is.EqualTo(("GetLateLeagueEvent", id)));
            Assert.That(detail.Value!.Event.Name, Is.EqualTo("Winter wins"));
            Assert.That(detail.Value.Standings, Is.Empty);
            Assert.That(edited.Value!.Name, Is.EqualTo("Renamed"));
            Assert.That(list.Upcoming.Select(e => e.Name), Is.EqualTo(Renamed));
            Assert.That(ControllerTestHelpers.StatusOf(deleted), Is.EqualTo(StatusCodes.Status204NoContent));
            Assert.That(await Db.LateLeagueEvents.AnyAsync(), Is.False);
        }
    }

    [Test]
    public async Task AnEventThereIsNone_IsA404_ToReadChangeOrDelete()
    {
        var controller = Controller("Commissioner");

        using (Assert.EnterMultipleScope())
        {
            (await controller.Get(999, CancellationToken.None)).AssertProblem(StatusCodes.Status404NotFound, "There is no such Late League event");
            (await controller.Edit(999, Request(), CancellationToken.None)).AssertProblem(StatusCodes.Status404NotFound, "There is no such Late League event");
            (await controller.Delete(999, CancellationToken.None)).AssertProblem(StatusCodes.Status404NotFound, "There is no such Late League event");
        }
    }

    [Test]
    public async Task TheMedals_AreListed()
    {
        var medals = await Controller("Sysadmin").Medals(CancellationToken.None);

        Assert.That(medals, Is.Empty);
    }

    [Test]
    public void ARefusedChange_IsA400()
        => Assert.That(GlobalExceptionHandler.Expected(new LateLeagueEventRuleException("An event needs a name."))?.Status, Is.EqualTo(StatusCodes.Status400BadRequest));
}
