using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Http;
using GrifballWebApp.Server.Signups;
using Microsoft.AspNetCore.Mvc;
using User = GrifballWebApp.Domain.Players.User;
using Team = GrifballWebApp.Domain.League.Team;
using Season = GrifballWebApp.Domain.League.Season;
using DiscordUser = GrifballWebApp.Domain.Players.DiscordUser;
using SignupButtonInteractions = GrifballWebApp.Server.Signups.ButtonInteractions;
using GrifballWebApp.Application.Signups;

namespace GrifballWebApp.Server.Test;

/// <summary>SignupsControllerTests's unit tests: no database, host, file or network. Its other tests stay in
/// GrifballWebApp.Integration.Test.</summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class SignupsControllerUnitTests
{
    // Refused before the service is asked
    private readonly SignupsController _controller = new(null!);

    [Test]
    public void Authorization_SignupAndUpsertRequirePlayerOrSysadmin()
    {
        var t = typeof(SignupsController);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(ControllerTestHelpers.ClassAuthorize(t), Is.Null);
            Assert.That(ControllerTestHelpers.ActionAuthorize(t, nameof(SignupsController.GetSignup))!.Roles, Is.EqualTo("Player,Sysadmin"));
            Assert.That(ControllerTestHelpers.ActionAuthorize(t, nameof(SignupsController.UpsertSignup))!.Roles, Is.EqualTo("Player,Sysadmin"));
            Assert.That(ControllerTestHelpers.ActionAuthorize(t, nameof(SignupsController.GetSignups)), Is.Null);
            // A signed-in player's own timeslots: signed in, any role
            Assert.That(ControllerTestHelpers.ActionAuthorize(t, nameof(SignupsController.GetTimeslots))?.Roles, Is.Null);
            Assert.That(ControllerTestHelpers.ActionAuthorize(t, nameof(SignupsController.GetTimeslots)), Is.Not.Null);
        }
    }

    [Test]
    public void Authorization_StaffSignupActionsRequireCommissionerOrSysadmin()
    {
        var t = typeof(SignupsController);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(ControllerTestHelpers.ActionAuthorize(t, nameof(SignupsController.GetSignupForStaff))!.Roles, Is.EqualTo("Commissioner,Sysadmin"));
            Assert.That(ControllerTestHelpers.ActionAuthorize(t, nameof(SignupsController.AddSignupByStaff))!.Roles, Is.EqualTo("Commissioner,Sysadmin"));
            Assert.That(ControllerTestHelpers.ActionAuthorize(t, nameof(SignupsController.ChangeSignupByStaff))!.Roles, Is.EqualTo("Commissioner,Sysadmin"));
            Assert.That(ControllerTestHelpers.ActionAuthorize(t, nameof(SignupsController.WithdrawSignupByStaff))!.Roles, Is.EqualTo("Commissioner,Sysadmin"));
            Assert.That(ControllerTestHelpers.ActionAuthorize(t, nameof(SignupsController.AllowSignupByStaff))!.Roles, Is.EqualTo("Commissioner,Sysadmin"));
            Assert.That(ControllerTestHelpers.ActionAuthorize(t, nameof(SignupsController.GetWithdrawals))!.Roles, Is.EqualTo("Commissioner,Sysadmin"));
        }
    }

    [Test]
    public async Task UserScopedActions_WithoutUser_Unauthorized()
    {
        _controller.WithAnonymousUser();

        using (Assert.EnterMultipleScope())
        {
            (await _controller.GetTimeslots(1, 0, CancellationToken.None)).AssertProblem(StatusCodes.Status401Unauthorized);
            (await _controller.GetSignup(1, 0, CancellationToken.None)).AssertProblem(StatusCodes.Status401Unauthorized);
            (await _controller.UpsertSignup(1, new SignupBodyDto { WillCaptain = false, RequiresAssistanceDrafting = false }, CancellationToken.None)).AssertProblem(StatusCodes.Status401Unauthorized);
        }
    }

    [Test]
    public async Task UserScopedActions_NonNumericId_Unauthorized()
    {
        _controller.WithUser("abc");

        (await _controller.GetTimeslots(1, 0, CancellationToken.None)).AssertProblem(StatusCodes.Status401Unauthorized);
    }
}

/// <summary>SignupsControllerTests's unit tests on a real GrifballContext (temp-file SQLite, #402), where
/// SignupsService needs nothing more.</summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class SignupsControllerDatabaseUnitTests : SqliteGrifballContextFixture
{
    private SignupsController Controller() => new(new SignupsService(Db, null, null, NSubstitute.Substitute.For<GrifballWebApp.Application.Outbox.IOutbox>()));

    [Test]
    public async Task GetSignups_ReturnsNone_ForASeasonWithNoSignups()
    {
        var result = await Controller().GetSignups(1, CancellationToken.None);

        Assert.That(result, Is.Empty);
    }

    [Test]
    public async Task GetSignup_RepliesNoContent_ForAPlayerWithNoSignup()
    {
        var user = await AddUser(discordUserId: 1, gamertag: "Grifter1");
        var controller = Controller().WithUser(user.Id.ToString());

        var result = await controller.GetSignup(1, 0, CancellationToken.None);

        Assert.That(ControllerTestHelpers.StatusOf(result), Is.EqualTo(StatusCodes.Status204NoContent));
    }

    [Test]
    public async Task GetTimeslots_ReturnsNone_ForASeasonWithNoTimeslots()
    {
        var user = await AddUser(discordUserId: 1, gamertag: "Grifter1");
        var controller = Controller().WithUser(user.Id.ToString());

        var result = await controller.GetTimeslots(1, 0, CancellationToken.None);

        Assert.That(result.Value, Is.Empty);
    }

    [Test]
    public async Task UpsertSignup_SignsTheCallerUp_AndGetSignupIsTheirs()
    {
        var now = new DateTime(2026, 11, 1, 12, 0, 0, DateTimeKind.Utc);
        var season = Season.Seed(seasonName: "Winter").WithDates(signupsOpen: now.AddDays(-1), signupsClose: now.AddDays(5), draftStart: now.AddDays(8),
            seasonStart: now.AddDays(10), seasonEnd: now.AddDays(60));
        Db.Seasons.Add(season);
        await Db.SaveChangesAsync();
        var user = await AddUser(discordUserId: 1, gamertag: "Grifter1");
        var controller = new SignupsController(new SignupsService(Db, new Microsoft.Extensions.Time.Testing.FakeTimeProvider(new DateTimeOffset(now))))
            .WithUser(user.Id.ToString());

        var result = await controller.UpsertSignup(season.SeasonID, new SignupBodyDto { TeamName = "Grifs", WillCaptain = true, RequiresAssistanceDrafting = false },
            CancellationToken.None);
        var signup = await controller.GetSignup(season.SeasonID, 0, CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(ControllerTestHelpers.StatusOf(result), Is.EqualTo(StatusCodes.Status204NoContent));
            var dto = (SignupResponseDto)((OkObjectResult)signup).Value!;
            Assert.That((dto.UserID, dto.PersonName, dto.TeamName, dto.WillCaptain), Is.EqualTo((user.Id, "Grifter1", (string?)"Grifs", true)));
        }
    }

    [Test]
    public async Task TheStaffActions_AddCorrectWithdrawAndAllow_AfterSignupsClose_SayingWhetherThePlayerWasTold()
    {
        var season = await AddSeason("Winter");
        var user = await AddUser(discordUserId: 1, gamertag: "Grifter1");
        var controller = Controller();
        var body = new SignupBodyDto { TeamName = "Late", WillCaptain = true, RequiresAssistanceDrafting = false };

        var blank = await controller.GetSignupForStaff(season.SeasonID, user.Id, 0, CancellationToken.None);
        var added = await controller.AddSignupByStaff(season.SeasonID, user.Id, body, CancellationToken.None);
        body.RequiresAssistanceDrafting = true;
        var changed = await controller.ChangeSignupByStaff(season.SeasonID, user.Id, body, CancellationToken.None);
        var shown = await controller.GetSignupForStaff(season.SeasonID, user.Id, 0, CancellationToken.None);
        var withdrawn = await controller.WithdrawSignupByStaff(season.SeasonID, user.Id, new WithdrawSignupBodyDto { CanSignUpAgain = false, Reason = "Left the league" }, CancellationToken.None);
        var listed = await controller.GetWithdrawals(season.SeasonID, CancellationToken.None);
        var allowed = await controller.AllowSignupByStaff(season.SeasonID, user.Id, CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(blank.PersonName, Is.EqualTo("Grifter1"));
            Assert.That(new[] { added, changed, withdrawn, allowed }.Select(r => r.PlayerNotice), Is.All.Contain("message"));
            Assert.That((shown.TeamName, shown.WillCaptain, shown.RequiresAssistanceDrafting), Is.EqualTo(((string?)"Late", true, true)));
            Assert.That(listed.Select(w => w.UserID), Is.EqualTo(new[] { user.Id }));
            Assert.That(listed.Single().Reason, Is.EqualTo("Left the league"));
            Assert.That(await Db.SeasonSignups.AnyAsync(), Is.False);
            Assert.That(await Db.SignupWithdrawals.AnyAsync(), Is.False);
        }
    }

    [Test]
    public async Task AddingABlockedPlayerBack_OnTheSite_SaysTheBlockIsLifted_AndWhyTheyWereBlocked()
    {
        var season = await AddSeason("Winter");
        var user = await AddUser(discordUserId: 1, gamertag: "Grifter1");
        Db.Set<GrifballWebApp.Domain.League.SignupWithdrawal>().Add(GrifballWebApp.Domain.League.SignupWithdrawal.Record(season, user.Id, DateTime.UtcNow, "No show")!);
        await Db.SaveChangesAsync();

        var added = await Controller().AddSignupByStaff(season.SeasonID, user.Id, new SignupBodyDto { WillCaptain = false, RequiresAssistanceDrafting = false }, CancellationToken.None);

        Assert.That(added.PlayerNotice, Does.Contain("couldn't sign up again this season").And.Contain("No show").And.Contain("lifted"));
    }

    [Test]
    public async Task GetSignupStatus_SaysWhetherTheCallerCantSignUpAgain_AndNeedsASignedInUser()
    {
        var season = await AddSeason("Winter");
        var user = await AddUser(discordUserId: 1, gamertag: "Grifter1");
        Db.Set<GrifballWebApp.Domain.League.SignupWithdrawal>().Add(GrifballWebApp.Domain.League.SignupWithdrawal.Record(season, user.Id, DateTime.UtcNow)!);
        await Db.SaveChangesAsync();

        var status = await Controller().WithUser(user.Id.ToString()).GetSignupStatus(season.SeasonID, CancellationToken.None);
        var anonymous = await Controller().WithAnonymousUser().GetSignupStatus(season.SeasonID, CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(status.Value!.CannotSignUpAgain, Is.True);
            anonymous.AssertProblem(StatusCodes.Status401Unauthorized);
        }
    }
}
