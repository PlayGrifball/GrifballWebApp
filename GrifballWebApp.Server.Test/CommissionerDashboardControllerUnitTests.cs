using GrifballWebApp.Server.Commissioner;
using Microsoft.EntityFrameworkCore;
using GrifballWebApp.Infrastructure.Outbox;
using GrifballWebApp.Application.Outbox;
using GrifballWebApp.Application.Commissioner;
using GrifballWebApp.Application.Reschedule;
using NSubstitute;

namespace GrifballWebApp.Server.Test;

/// <summary>CommissionerDashboardControllerTests's unit tests: no database, host, file or network. Its other tests
/// stay in GrifballWebApp.Integration.Test.</summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class CommissionerDashboardControllerUnitTests
{
    [Test]
    public void Controller_RequiresCommissionerOrSysadmin()
    {
        Assert.That(ControllerTestHelpers.ClassAuthorize(typeof(CommissionerDashboardController))!.Roles, Is.EqualTo("Commissioner,Sysadmin"));
    }
}

/// <summary>CommissionerDashboardControllerTests's database-backed unit tests: a real GrifballContext (temp-file
/// SQLite, #402) for RescheduleService, which needs nothing else for these reads.</summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class CommissionerDashboardControllerDatabaseUnitTests : SqliteGrifballContextFixture
{
    private CommissionerDashboardController Controller(params string[] roles)
    {
        var reschedules = new RescheduleService(Db, Substitute.For<IOutbox>());
        return new CommissionerDashboardController(new GrifballWebApp.Application.Commissioner.CommissionerDashboardService(reschedules, new GrifballWebApp.Application.EventOrganizer.EventOrganizerService(Db),
            new GrifballWebApp.Application.StatFlags.StaffStatFlagService(Db), new GrifballWebApp.Application.Commissioner.SeasonDashboardService(Db), new GrifballWebApp.Application.Audit.StaffActionService(Db), Db), reschedules).WithUser("1", roles: roles);
    }

    [Test]
    public async Task GetDashboardData_ReturnsEmptySummary_WhenThereIsNothingPendingOrOverdue()
    {
        var data = await Controller().GetDashboardData(null, CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(data.PendingReschedules, Is.Empty);
            Assert.That(data.OverdueMatches, Is.Empty);
            Assert.That(data.Summary.PendingRescheduleCount, Is.Zero);
            Assert.That(data.Summary.OverdueMatchCount, Is.Zero);
            Assert.That(data.Summary.CriticalOverdueCount, Is.Zero);
            Assert.That(data.Summary.OpenStatFlagCount, Is.Zero);
        }
    }

    [TestCase("Commissioner", false)]
    [TestCase("Sysadmin", true)]
    public async Task GetDashboardData_ListsPendingGamertagClaims_ForASysadminAlone(string role, bool listed)
    {
        var claimant = await AddUser(discordUserId: 5, gamertag: "Claimant");
        Db.GamertagClaims.Add(GrifballWebApp.Domain.Archive.GamertagClaim.ClaimedByUser(claimant.Id, "Old Timer", "OLDTIMER"));
        await Db.SaveChangesAsync();

        var data = await Controller(role).GetDashboardData(null, CancellationToken.None);

        Assert.That(data.Attention.Select(a => (a.Title, a.Link)),
            Is.EqualTo(listed ? new[] { ("1 gamertag claim to decide", "/usermanagement/claims") } : []));
    }

    [Test]
    public async Task GetOverdueMatches_ReturnsNone_WhenThereAreNoMatches()
    {
        var result = await Controller().GetOverdueMatches(CancellationToken.None);

        Assert.That(result, Is.Empty);
    }
}
