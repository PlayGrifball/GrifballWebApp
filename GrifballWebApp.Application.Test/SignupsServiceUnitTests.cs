using GrifballWebApp.Application.Database;
using GrifballWebApp.Application.Outbox;
using GrifballWebApp.Application.EventOrganizer;
using GrifballWebApp.Application.Signups;
using GrifballWebApp.Application.Teams;
using GrifballWebApp.Application.Test.TestDoubles;
using GrifballWebApp.Domain.League;
using GrifballWebApp.Domain.Players;
using GrifballWebApp.Domain.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;

namespace GrifballWebApp.Application.Test;

/// <summary>SignupsService against the fake IApplicationDbContext: reading a season's signups and a player's timeslots
/// (shifted to their time zone), and signing up or changing a signup with each refusal.</summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
internal sealed class SignupsServiceUnitTests : ApplicationDbContextTests
{
    private static readonly DateTime Now = new(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime SignedUpAt = new(2026, 5, 30, 18, 0, 0, DateTimeKind.Utc);
    private const int SeasonID = 1;
    private const int OtherSeasonID = 2;
    private const int ImportedSeasonID = 3;
    private const int PlayerID = 1;
    private const int PlaceholderID = 2;
    private const int SaturdayLate = 10;
    private const int MondayEarly = 11;
    private const int SundayEarly = 12;
    private const int NotOffered = 13;
    private static readonly int[] OnlySaturdayLate = [SaturdayLate];
    private static readonly int[] BothOffered = [SaturdayLate, MondayEarly];
    private static readonly int[] OfferedAndNot = [SaturdayLate, NotOffered];
    private static readonly int[] NoOptions = [];
    private static readonly DayOfWeek[] ByDay = [DayOfWeek.Sunday, DayOfWeek.Monday, DayOfWeek.Saturday];
    private static readonly int[] OptionsByDay = [SundayEarly, MondayEarly, SaturdayLate];
    private static readonly bool[] OnlyLastChecked = [false, false, true];

    private SignupsService _service = null!;

    /// <summary>The clock the rows are stamped by (CreatedAt): before <see cref="Now"/> until a draft is seeded.</summary>
    private readonly FakeTimeProvider _stamps = new(SignedUpAt);

    protected override IReadOnlyList<IInterceptor> Interceptors => [new AuditInterceptor(Substitute.For<ICurrentUserService>(), _stamps)];

    [SetUp]
    public void SetUp()
    {
        _service = new SignupsService(Context, new FakeTimeProvider(Now));
    }

    /// <summary>A season whose signups are open at <see cref="Now"/> (unless <paramref name="open"/> is false), offering
    /// Saturday 23:00, Monday 01:00 and Sunday 00:30; option 13 exists but the season doesn't offer it.</summary>
    private async Task SeedSeason(bool open = true)
    {
        var season = Season.Seed(seasonName: "S1", seasonID: SeasonID);
        if (open)
        {
            season.Schedule(Now.AddDays(-5), Now.AddDays(5), Now.AddDays(6), Now.AddDays(10), Now.AddDays(60));
            season.Announce(Now.AddDays(-6), Now);
        }
        Context.Seasons.AddRange(season, Season.Seed(seasonName: "S2", seasonID: OtherSeasonID));
        Context.Availability.AddRange(
            AvailabilityOption.Seed(SaturdayLate, DayOfWeek.Saturday, new TimeOnly(23, 0)),
            AvailabilityOption.Seed(MondayEarly, DayOfWeek.Monday, new TimeOnly(1, 0)),
            AvailabilityOption.Seed(SundayEarly, DayOfWeek.Sunday, new TimeOnly(0, 30)),
            AvailabilityOption.Seed(NotOffered, DayOfWeek.Friday, new TimeOnly(20, 0)));
        await Context.SaveChangesAsync();
        Context.AddRange(
            SeasonAvailability.Seed(SeasonID, SaturdayLate),
            SeasonAvailability.Seed(SeasonID, MondayEarly),
            SeasonAvailability.Seed(SeasonID, SundayEarly));
        await Context.SaveChangesAsync();
    }

    private async Task SeedPlayer(bool withGamertag = true)
    {
        var xbox = withGamertag ? XboxUser.FromXbox(500, "Chief") : null;
        Context.Users.Add(User.Seed(userName: "chief", displayName: "Chief Display", xboxUser: xbox, regionID: 3, regionSource: RegionSource.User, id: PlayerID));
        await Context.SaveChangesAsync();
    }

    private Task<SeasonSignup> ReadSignup() => Context.SeasonSignups.AsNoTracking().Include(s => s.SignupAvailability)
        .SingleAsync(s => s.SeasonID == SeasonID && s.UserID == PlayerID);

    private static SignupRequestDto Request(int[] checkedOptions, string? teamName = null, bool willCaptain = false, bool assistance = false) => new()
    {
        SeasonID = SeasonID,
        UserID = PlayerID,
        TeamName = teamName,
        WillCaptain = willCaptain,
        RequiresAssistanceDrafting = assistance,
        Timeslots = checkedOptions.Select(o => new TimeslotDto { OptionID = o, IsChecked = true })
            .Append(new TimeslotDto { OptionID = SundayEarly, IsChecked = false })
            .ToArray(),
    };

    [Test]
    public async Task GetSignups_ReturnsTheSeasonsSignupsNamedAsTheAppNamesThem()
    {
        await SeedSeason();
        await SeedPlayer();
        Context.Users.Add(User.Seed(userName: "placeholder", displayName: "Old Timer", id: PlaceholderID));
        await Context.SaveChangesAsync();
        Context.SeasonSignups.AddRange(
            SeasonSignup.Seed(SeasonID, PlayerID, SignedUpAt, teamName: "Bombers", willCaptain: true, requiresAssistanceDrafting: true),
            SeasonSignup.Seed(SeasonID, PlaceholderID, SignedUpAt),
            SeasonSignup.Seed(OtherSeasonID, PlayerID, SignedUpAt));
        await Context.SaveChangesAsync();

        var signups = (await _service.GetSignups(SeasonID)).OrderBy(s => s.UserID).ToList();

        Assert.That(signups, Has.Count.EqualTo(2));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(signups[0].SeasonID, Is.EqualTo(SeasonID));
            Assert.That(signups[0].UserID, Is.EqualTo(PlayerID));
            Assert.That(signups[0].PersonName, Is.EqualTo("Chief"));
            Assert.That(signups[0].Timestamp, Is.EqualTo(SignedUpAt));
            Assert.That(signups[0].TeamName, Is.EqualTo("Bombers"));
            Assert.That(signups[0].WillCaptain, Is.True);
            Assert.That(signups[0].RequiresAssistanceDrafting, Is.True);
            Assert.That(signups[0].Region, Is.EqualTo("East North America"));
            Assert.That(signups[0].Timeslots, Is.Empty);
            Assert.That(signups[1].PersonName, Is.EqualTo("Old Timer"));
            Assert.That(signups[1].Region, Is.Null);
            Assert.That(signups[1].WillCaptain, Is.False);
        }
    }

    [Test]
    public async Task GetSignups_NoSignups_ReturnsEmpty()
    {
        await SeedSeason();

        var signups = await _service.GetSignups(SeasonID);

        Assert.That(signups, Is.Empty);
    }

    [Test]
    public async Task GetTimeslots_NoOffset_MarksThePlayersChoicesAndOrdersByDay()
    {
        await SeedSeason();
        await SeedPlayer();
        Context.SeasonSignups.Add(SeasonSignup.Seed(SeasonID, PlayerID, SignedUpAt, timeslots: OnlySaturdayLate));
        await Context.SaveChangesAsync();

        var timeslots = await _service.GetTimeslots(SeasonID, 0, PlayerID);

        Assert.That(timeslots, Has.Length.EqualTo(3));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(timeslots.Select(t => t.DayOfWeek), Is.EqualTo(ByDay));
            Assert.That(timeslots.Select(t => t.Time), Is.EqualTo(new[] { new TimeOnly(0, 30), new TimeOnly(1, 0), new TimeOnly(23, 0) }));
            Assert.That(timeslots.Select(t => t.IsChecked), Is.EqualTo(OnlyLastChecked));
            Assert.That(timeslots.Select(t => t.OptionID), Is.EqualTo(OptionsByDay));
        }
    }

    [Test]
    public async Task GetTimeslots_PositiveOffset_WrapsSaturdayNightIntoSunday()
    {
        await SeedSeason();

        var timeslots = await _service.GetTimeslots(SeasonID, 120, PlayerID);

        var saturdayLate = timeslots.Single(t => t.OptionID == SaturdayLate);
        var mondayEarly = timeslots.Single(t => t.OptionID == MondayEarly);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(saturdayLate.DayOfWeek, Is.EqualTo(DayOfWeek.Sunday));
            Assert.That(saturdayLate.Time, Is.EqualTo(new TimeOnly(1, 0)));
            Assert.That(mondayEarly.DayOfWeek, Is.EqualTo(DayOfWeek.Monday));
            Assert.That(mondayEarly.Time, Is.EqualTo(new TimeOnly(3, 0)));
            Assert.That(timeslots.All(t => !t.IsChecked), Is.True);
        }
    }

    [Test]
    public async Task GetTimeslots_NegativeOffset_WrapsSundayMorningBackIntoSaturday()
    {
        await SeedSeason();

        var timeslots = await _service.GetTimeslots(SeasonID, -60, PlayerID);

        var sundayEarly = timeslots.Single(t => t.OptionID == SundayEarly);
        var mondayEarly = timeslots.Single(t => t.OptionID == MondayEarly);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(sundayEarly.DayOfWeek, Is.EqualTo(DayOfWeek.Saturday));
            Assert.That(sundayEarly.Time, Is.EqualTo(new TimeOnly(23, 30)));
            Assert.That(mondayEarly.DayOfWeek, Is.EqualTo(DayOfWeek.Monday));
            Assert.That(mondayEarly.Time, Is.EqualTo(new TimeOnly(0, 0)));
        }
    }

    [Test]
    public async Task GetSignup_NotSignedUp_ReturnsNull()
    {
        await SeedSeason();
        await SeedPlayer();

        var signup = await _service.GetSignup(SeasonID, 0, PlayerID);

        Assert.That(signup, Is.Null);
    }

    [Test]
    public async Task GetSignup_SignedUp_ReturnsItWithItsTimeslots()
    {
        await SeedSeason();
        await SeedPlayer();
        Context.SeasonSignups.Add(SeasonSignup.Seed(SeasonID, PlayerID, SignedUpAt, teamName: "Bombers", willCaptain: true, timeslots: OnlySaturdayLate));
        await Context.SaveChangesAsync();

        var signup = await _service.GetSignup(SeasonID, 0, PlayerID);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(signup!.UserID, Is.EqualTo(PlayerID));
            Assert.That(signup.SeasonID, Is.EqualTo(SeasonID));
            Assert.That(signup.PersonName, Is.EqualTo("Chief"));
            Assert.That(signup.TeamName, Is.EqualTo("Bombers"));
            Assert.That(signup.WillCaptain, Is.True);
            Assert.That(signup.RequiresAssistanceDrafting, Is.False);
            Assert.That(signup.Region, Is.EqualTo("East North America"));
            Assert.That(signup.Timestamp, Is.EqualTo(SignedUpAt));
            Assert.That(signup.Timeslots.Where(t => t.IsChecked).Select(t => t.OptionID), Is.EqualTo(OnlySaturdayLate));
            Assert.That(signup.Timeslots, Has.Length.EqualTo(3));
        }
    }

    [Test]
    public async Task UpsertSignup_NoSuchSeason_Throws()
    {
        var ex = await Assert.ThrowsAsync<Exception>(() => _service.UpsertSignup(Request(NoOptions)));

        var signups = await Context.SeasonSignups.CountAsync();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(ex!.Message, Is.EqualTo("Season does not exist"));
            Assert.That(signups, Is.Zero);
        }
    }

    [Test]
    public async Task UpsertSignup_CaptainsTeamNameTooLong_ThrowsTeamNameTooLong()
    {
        await SeedSeason();
        await SeedPlayer();

        var ex = await Assert.ThrowsAsync<SignupTeamNameTooLongException>(() => _service.UpsertSignup(Request(NoOptions, new string('x', Team.TeamNameMaxLength + 1), willCaptain: true)));

        var signups = await Context.SeasonSignups.CountAsync();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(ex!.Message, Is.EqualTo(SignupTeamNameTooLongException.Reason));
            Assert.That(signups, Is.Zero);
        }
    }

    [Test]
    public async Task UpsertSignup_SignupsClosed_ThrowsSignupsClosed()
    {
        await SeedSeason(open: false);
        await SeedPlayer();

        await Assert.ThrowsAsync<SignupsClosedException>(() => _service.UpsertSignup(Request(NoOptions)));

        Assert.That(await Context.SeasonSignups.CountAsync(), Is.Zero);
    }

    [Test]
    public async Task UpsertSignup_NoGamertag_ThrowsNeedsGamertag()
    {
        await SeedSeason();
        await SeedPlayer(withGamertag: false);

        var ex = await Assert.ThrowsAsync<SignupNeedsGamertagException>(() => _service.UpsertSignup(Request(OnlySaturdayLate)));

        var signups = await Context.SeasonSignups.CountAsync();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(ex!.Message, Is.EqualTo(SignupNeedsGamertagException.Reason));
            Assert.That(signups, Is.Zero);
        }
    }

    [Test]
    public async Task UpsertSignup_TimeslotNotOffered_ThrowsNamingIt()
    {
        await SeedSeason();
        await SeedPlayer();

        var ex = await Assert.ThrowsAsync<Exception>(() => _service.UpsertSignup(Request(OfferedAndNot)));

        var signups = await Context.SeasonSignups.CountAsync();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(ex!.Message, Is.EqualTo($"Cannot add options for season {SeasonID}. The following are not valid {NotOffered}"));
            Assert.That(signups, Is.Zero);
        }
    }

    [Test]
    public async Task UpsertSignup_New_AddsTheSignupWithItsCheckedTimeslots()
    {
        await SeedSeason();
        await SeedPlayer();

        await _service.UpsertSignup(Request(BothOffered, "  Bombers  ", willCaptain: true, assistance: true));

        var saved = await ReadSignup();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(saved.TeamName, Is.EqualTo("Bombers"));
            Assert.That(saved.WillCaptain, Is.True);
            Assert.That(saved.RequiresAssistanceDrafting, Is.True);
            Assert.That(saved.Timestamp, Is.EqualTo(Now));
            Assert.That(saved.SignupAvailability.Select(a => a.AvailabilityOptionID).Order(), Is.EqualTo(BothOffered));
        }
    }

    [Test]
    public async Task UpsertSignup_Existing_ChangesItInPlace()
    {
        await SeedSeason();
        await SeedPlayer();
        Context.SeasonSignups.Add(SeasonSignup.Seed(SeasonID, PlayerID, SignedUpAt, teamName: "Old", willCaptain: true, timeslots: BothOffered));
        await Context.SaveChangesAsync();
        Context.ChangeTracker.Clear();

        await _service.UpsertSignup(Request(OnlySaturdayLate));

        Context.ChangeTracker.Clear();
        var saved = await ReadSignup();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(await Context.SeasonSignups.CountAsync(), Is.EqualTo(1));
            Assert.That(saved.TeamName, Is.Null);
            Assert.That(saved.WillCaptain, Is.False);
            Assert.That(saved.Timestamp, Is.EqualTo(Now));
            Assert.That(saved.SignupAvailability.Select(a => a.AvailabilityOptionID), Is.EqualTo(OnlySaturdayLate));
        }
    }

    private async Task SeedImportedSeason()
    {
        Context.Seasons.Add(Season.Seed(seasonName: "Old", seasonID: ImportedSeasonID, historicalSourceID: "wb/Stats", historicalSourceUrl: "https://sheets/wb", format: SeasonFormat.LeagueSeason));
        await Context.SaveChangesAsync();
    }

    [Test]
    public async Task AddSignupByStaff_AfterSignupsClose_AddsTheSignupAtTheTimeStaffAddedIt()
    {
        await SeedSeason(open: false);
        await SeedPlayer();

        await _service.AddSignupByStaff(Request(BothOffered, "Late", willCaptain: true));

        var saved = await ReadSignup();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(saved.TeamName, Is.EqualTo("Late"));
            Assert.That(saved.Timestamp, Is.EqualTo(Now));
            Assert.That(saved.SignupAvailability.Select(a => a.AvailabilityOptionID).Order(), Is.EqualTo(BothOffered));
        }
    }

    [Test]
    public async Task AddSignupByStaff_Refuses_AnAlreadySignedUpPlayer_NoGamertag_AndANotOfferedTimeslot()
    {
        await SeedSeason(open: false);
        await SeedPlayer(withGamertag: false);

        var noGamertag = await Assert.ThrowsAsync<SeasonRefusedException>(() => _service.AddSignupByStaff(Request(OnlySaturdayLate)));
        var notOffered = await Assert.ThrowsAsync<SeasonRefusedException>(() => _service.AddSignupByStaff(Request(OfferedAndNot)));
        Context.SeasonSignups.Add(SeasonSignup.Seed(SeasonID, PlayerID, SignedUpAt));
        await Context.SaveChangesAsync();
        var already = await Assert.ThrowsAsync<SeasonRefusedException>(() => _service.AddSignupByStaff(Request(OnlySaturdayLate)));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(noGamertag!.Message, Is.EqualTo(SignupsService.PlayerHasNoGamertag), "said to staff, not to the player");
            Assert.That(noGamertag.Status, Is.EqualTo(400));
            Assert.That(notOffered!.Status, Is.EqualTo(400));
            Assert.That(already!.Status, Is.EqualTo(409));
            Assert.That(await Context.SeasonSignups.CountAsync(), Is.EqualTo(1));
        }
    }

    [Test]
    public async Task AddSignupByStaff_ForAnImportedSeason_OrNoSuchPlayerOrSeason_IsRefused()
    {
        await SeedImportedSeason();
        await SeedPlayer();
        const int importedID = ImportedSeasonID;

        var imported = await Assert.ThrowsAsync<SeasonRefusedException>(() => _service.AddSignupByStaff(new SignupRequestDto { SeasonID = importedID, UserID = PlayerID }));
        var noSeason = await Assert.ThrowsAsync<SeasonRefusedException>(() => _service.AddSignupByStaff(new SignupRequestDto { SeasonID = 99, UserID = PlayerID }));
        var noPlayer = await Assert.ThrowsAsync<SeasonRefusedException>(() => _service.AddSignupByStaff(new SignupRequestDto { SeasonID = importedID, UserID = 99 }));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(imported!.Message, Is.EqualTo(SignupsService.ImportedSeason));
            Assert.That(noSeason!.Status, Is.EqualTo(404));
            Assert.That(noPlayer!.Status, Is.EqualTo(404));
            Assert.That(await Context.SeasonSignups.CountAsync(), Is.Zero);
        }
    }

    [Test]
    public async Task ChangeSignupByStaff_AfterSignupsClose_CorrectsItAndKeepsWhenTheyJoined()
    {
        await SeedSeason(open: false);
        await SeedPlayer();
        Context.SeasonSignups.Add(SeasonSignup.Seed(SeasonID, PlayerID, SignedUpAt, teamName: "Old", willCaptain: true, timeslots: BothOffered));
        await Context.SaveChangesAsync();
        Context.ChangeTracker.Clear();

        await _service.ChangeSignupByStaff(Request(OnlySaturdayLate, "New", willCaptain: true, assistance: true));

        Context.ChangeTracker.Clear();
        var saved = await ReadSignup();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(saved.TeamName, Is.EqualTo("New"));
            Assert.That(saved.RequiresAssistanceDrafting, Is.True);
            Assert.That(saved.Timestamp, Is.EqualTo(SignedUpAt));
            Assert.That(saved.SignupAvailability.Select(a => a.AvailabilityOptionID), Is.EqualTo(OnlySaturdayLate));
        }
    }

    [Test]
    public async Task ChangeSignupByStaff_OfAPlayerWithNoSignup_IsRefused()
    {
        await SeedSeason(open: false);
        await SeedPlayer();

        var ex = await Assert.ThrowsAsync<SeasonRefusedException>(() => _service.ChangeSignupByStaff(Request(OnlySaturdayLate)));

        Assert.That(ex!.Status, Is.EqualTo(404));
    }

    [Test]
    public async Task WithdrawSignupByStaff_OffEveryTeam_RemovesTheSignupAndItsTimeslots()
    {
        await SeedSeason(open: false);
        await SeedPlayer();
        Context.SeasonSignups.Add(SeasonSignup.Seed(SeasonID, PlayerID, SignedUpAt, timeslots: BothOffered));
        await Context.SaveChangesAsync();
        Context.ChangeTracker.Clear();

        await _service.WithdrawSignupByStaff(SeasonID, PlayerID, canSignUpAgain: true);

        Assert.That(await Context.SeasonSignups.CountAsync(), Is.Zero);
    }

    [Test]
    public async Task WithdrawSignupByStaff_OfAPlayerOnATeamOfThatSeason_IsRefusedWithTheReason_ButNotOnAnotherSeasonsTeam()
    {
        await SeedSeason(open: false);
        await SeedPlayer();
        Context.SeasonSignups.Add(SeasonSignup.Seed(SeasonID, PlayerID, SignedUpAt));
        var otherTeam = Team.Seed("Other", OtherSeasonID);
        otherTeam.AddPlayer(PlayerID);
        Context.Teams.Add(otherTeam);
        await Context.SaveChangesAsync();
        await _service.WithdrawSignupByStaff(SeasonID, PlayerID, canSignUpAgain: true);
        Context.SeasonSignups.Add(SeasonSignup.Seed(SeasonID, PlayerID, SignedUpAt));
        var team = Team.Seed("Mine", SeasonID);
        team.AddPlayer(PlayerID);
        Context.Teams.Add(team);
        await Context.SaveChangesAsync();

        var ex = await Assert.ThrowsAsync<SeasonRefusedException>(() => _service.WithdrawSignupByStaff(SeasonID, PlayerID, canSignUpAgain: true));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(ex!.Status, Is.EqualTo(409));
            Assert.That(ex.Message, Does.Contain("take them off the roster first"));
            Assert.That(await Context.SeasonSignups.CountAsync(), Is.EqualTo(1));
        }
    }

    [Test]
    public async Task WithdrawSignupByStaff_ForNoSignup_OrAnImportedSeason_IsRefused()
    {
        await SeedImportedSeason();
        await SeedPlayer();
        const int importedID = ImportedSeasonID;
        Context.SeasonSignups.Add(SeasonSignup.Seed(importedID, PlayerID, SignedUpAt));
        await Context.SaveChangesAsync();

        var imported = await Assert.ThrowsAsync<SeasonRefusedException>(() => _service.WithdrawSignupByStaff(importedID, PlayerID, canSignUpAgain: true));
        var none = await Assert.ThrowsAsync<SeasonRefusedException>(() => _service.WithdrawSignupByStaff(importedID, 99, canSignUpAgain: true));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(imported!.Message, Is.EqualTo(SignupsService.ImportedSeason));
            Assert.That(none!.Status, Is.EqualTo(404));
            Assert.That(await Context.SeasonSignups.CountAsync(), Is.EqualTo(1));
        }
    }

    [Test]
    public async Task GetSignupForStaff_GivesThePlayersSignup_OrABlankOneWithTheSeasonsTimeslots()
    {
        await SeedSeason(open: false);
        await SeedPlayer();

        var blank = await _service.GetSignupForStaff(SeasonID, PlayerID, 0);
        Context.SeasonSignups.Add(SeasonSignup.Seed(SeasonID, PlayerID, SignedUpAt, teamName: "Mine", timeslots: OnlySaturdayLate));
        await Context.SaveChangesAsync();
        var existing = await _service.GetSignupForStaff(SeasonID, PlayerID, 0);
        var noPlayer = await Assert.ThrowsAsync<SeasonRefusedException>(() => _service.GetSignupForStaff(SeasonID, 99, 0));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(blank.PersonName, Is.EqualTo("Chief"));
            Assert.That(blank.Timeslots, Has.Length.EqualTo(3));
            Assert.That(blank.Timeslots.Any(t => t.IsChecked), Is.False);
            Assert.That(existing.TeamName, Is.EqualTo("Mine"));
            Assert.That(existing.Timeslots.Where(t => t.IsChecked).Select(t => t.OptionID), Is.EqualTo(OnlySaturdayLate));
            Assert.That(noPlayer!.Status, Is.EqualTo(404));
        }
    }

    private SignupsService WithLocks(IDatabaseLocks locks, IApplicationDbContext? context = null) => new(context ?? Context, new FakeTimeProvider(Now), locks);

    [Test]
    public async Task TheStaffChanges_AllTakeTheSeasonsDraftLock()
    {
        await SeedSeason(open: false);
        await SeedPlayer();
        var locks = Substitute.For<IDatabaseLocks>();
        var service = WithLocks(locks);

        await service.AddSignupByStaff(Request(OnlySaturdayLate));
        await service.ChangeSignupByStaff(Request(BothOffered));
        await service.WithdrawSignupByStaff(SeasonID, PlayerID, canSignUpAgain: true);

        await locks.Received(3).LockSeasonRowAsync(SeasonID, Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task AddSignupByStaff_AFailedSaveWithNoSignupThere_IsRethrown_NotHiddenAsAlreadySignedUp()
    {
        await SeedSeason(open: false);
        await SeedPlayer();
        await using var failing = Context.NewContextLike(new RefusingSaves(c => c.ChangeTracker.Entries<SeasonSignup>().Any(e => e.State == EntityState.Added), "UNIQUE constraint failed"));

        await Assert.ThrowsAsync<DbUpdateException>(() => WithLocks(Substitute.For<IDatabaseLocks>(), failing).AddSignupByStaff(Request(OnlySaturdayLate)));

        Assert.That(await Context.SeasonSignups.AnyAsync(), Is.False);
    }

    [Test]
    public async Task ChangeSignupByStaff_KeepsATimeTheSeasonNoLongerOffers_UnlessItIsNamedUnticked()
    {
        await SeedSeason(open: false);
        await SeedPlayer();
        Context.SeasonSignups.Add(SeasonSignup.Seed(SeasonID, PlayerID, SignedUpAt, timeslots: [SaturdayLate, NotOffered]));
        await Context.SaveChangesAsync();
        Context.ChangeTracker.Clear();

        await _service.ChangeSignupByStaff(Request(BothOffered));
        Context.ChangeTracker.Clear();
        var kept = (await ReadSignup()).SignupAvailability.Select(a => a.AvailabilityOptionID).Order().ToList();

        var request = Request(OnlySaturdayLate);
        request.Timeslots = [.. request.Timeslots, new TimeslotDto { OptionID = NotOffered, IsChecked = false }];
        await _service.ChangeSignupByStaff(request);
        Context.ChangeTracker.Clear();
        var taken = (await ReadSignup()).SignupAvailability.Select(a => a.AvailabilityOptionID).ToList();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(kept, Is.EqualTo(new List<int> { SaturdayLate, MondayEarly, NotOffered }));
            Assert.That(taken, Is.EqualTo(OnlySaturdayLate));
        }
    }

    [Test]
    public async Task GetSignupForStaff_ShowsATimeTheSeasonNoLongerOffers_CheckedAndMarked()
    {
        await SeedSeason(open: false);
        await SeedPlayer();
        Context.SeasonSignups.Add(SeasonSignup.Seed(SeasonID, PlayerID, SignedUpAt, timeslots: [SaturdayLate, NotOffered]));
        await Context.SaveChangesAsync();

        var shown = await _service.GetSignupForStaff(SeasonID, PlayerID, 0);

        var old = shown.Timeslots.Single(t => t.OptionID == NotOffered);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(shown.Timeslots, Has.Length.EqualTo(4));
            Assert.That((old.IsChecked, old.NoLongerOffered, old.DayOfWeek), Is.EqualTo((true, (bool?)true, DayOfWeek.Friday)));
            Assert.That(shown.Timeslots.Where(t => t.OptionID != NotOffered).Select(t => t.NoLongerOffered), Is.All.Null);
        }
    }

    [Test]
    public async Task IsImported_IsTheArchivesSeasonOnly()
    {
        await SeedSeason();
        await SeedImportedSeason();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(await _service.IsImported(ImportedSeasonID), Is.True);
            Assert.That(await _service.IsImported(SeasonID), Is.False);
        }
    }

    [Test]
    public async Task StaffsRefusals_NoSuchSeason_ATooLongCaptainsName_AndATimeTheSeasonLacks_AreTold()
    {
        await SeedSeason(open: false);
        await SeedPlayer();
        Context.SeasonSignups.Add(SeasonSignup.Seed(SeasonID, PlayerID, SignedUpAt));
        await Context.SaveChangesAsync();

        var noSeason = await Assert.ThrowsAsync<SeasonRefusedException>(() => _service.GetSignupForStaff(99, PlayerID, 0));
        await Assert.ThrowsAsync<SignupTeamNameTooLongException>(() => _service.ChangeSignupByStaff(Request(OnlySaturdayLate, new string('x', Team.TeamNameMaxLength + 1), willCaptain: true)));
        var notOffered = await Assert.ThrowsAsync<SeasonRefusedException>(() => _service.ChangeSignupByStaff(Request(OfferedAndNot)));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(noSeason!.Status, Is.EqualTo(404));
            Assert.That(notOffered!.Message, Does.Contain(NotOffered.ToString()));
        }
    }

    /// <summary>A save that fails the first <paramref name="times"/> times it is tried, as a lost race does.</summary>
    private sealed class FailingFirst(int times, bool concurrency = false) : Microsoft.EntityFrameworkCore.Diagnostics.SaveChangesInterceptor
    {
        private int _failed;

        public override ValueTask<Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int>> SavingChangesAsync(
            Microsoft.EntityFrameworkCore.Diagnostics.DbContextEventData eventData, Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
            => _failed++ < times
                ? throw (concurrency ? new DbUpdateConcurrencyException("The row changed") : new DbUpdateException("Another signup got in first"))
                : base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    [Test]
    public async Task UpsertSignup_BeatenByAnotherSave_IsTriedOnceMore_AndSaved()
    {
        await SeedSeason();
        await SeedPlayer();
        await using var racing = Context.NewContextLike(new FailingFirst(1));

        await new SignupsService(racing, new FakeTimeProvider(Now)).UpsertSignup(Request(OnlySaturdayLate, "Mine"));

        Assert.That((await ReadSignup()).TeamName, Is.EqualTo("Mine"));
    }

    [Test]
    public async Task UpsertSignup_AChangeLoadedBeforeStaffWithdrewTheSignup_IsTriedOnceMore_AndSaved()
    {
        await SeedSeason();
        await SeedPlayer();
        Context.SeasonSignups.Add(SeasonSignup.Seed(SeasonID, PlayerID, SignedUpAt, teamName: "Old", willCaptain: true));
        await Context.SaveChangesAsync();
        await using var racing = Context.NewContextLike(new FailingFirst(1, concurrency: true));

        await new SignupsService(racing, new FakeTimeProvider(Now)).UpsertSignup(Request(OnlySaturdayLate, "Mine"));

        Assert.That((await ReadSignup()).TeamName, Is.EqualTo("Mine"));
    }

    [Test]
    public async Task UpsertSignup_ASaveThatKeepsFailing_IsTriedOnceMore_ThenRethrown()
    {
        await SeedSeason();
        await SeedPlayer();
        await using var failing = Context.NewContextLike(new FailingFirst(2));

        await Assert.ThrowsAsync<DbUpdateException>(() => new SignupsService(failing, new FakeTimeProvider(Now)).UpsertSignup(Request(OnlySaturdayLate)));

        Assert.That(await Context.SeasonSignups.AnyAsync(), Is.False);
    }

    [Test]
    public async Task WithdrawSignupByStaff_TakesTheLock_BeforeItReadsTheRoster()
    {
        await SeedSeason(open: false);
        await SeedPlayer();
        Context.SeasonSignups.Add(SeasonSignup.Seed(SeasonID, PlayerID, SignedUpAt));
        await Context.SaveChangesAsync();
        Context.ChangeTracker.Clear();
        // A captain's pick lands as the lock is taken: a withdrawal that read the roster before the lock would miss it
        var locks = Substitute.For<IDatabaseLocks>();
        locks.LockSeasonRowAsync(SeasonID, Arg.Any<CancellationToken>()).Returns(async _ =>
        {
            // Through the service's own context: SQLite has one connection, and a second context would start a nested transaction
            var team = Team.Seed("Mine", SeasonID);
            team.AddPlayer(PlayerID);
            Context.Teams.Add(team);
            await Context.SaveChangesAsync();
        });

        var ex = await Assert.ThrowsAsync<SeasonRefusedException>(() => WithLocks(locks).WithdrawSignupByStaff(SeasonID, PlayerID, canSignUpAgain: true));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(ex!.Status, Is.EqualTo(409));
            Assert.That(await Context.SeasonSignups.CountAsync(), Is.EqualTo(1));
        }
    }

    // The choice at a withdrawal, and telling the player

    private IOutbox _outbox = null!;

    private SignupsService WithOutbox() => new(Context, new FakeTimeProvider(Now), null, _outbox);

    private async Task SeedLinkedPlayer()
    {
        Context.Users.Add(User.Seed(userName: "chief", displayName: "Chief Display", xboxUser: XboxUser.FromXbox(500, "Chief"), discordUser: DiscordUser.FromDiscord(777, "chief#1"), id: PlayerID));
        await Context.SaveChangesAsync();
    }

    private async Task WithASignup(params int[] times)
    {
        Context.SeasonSignups.Add(SeasonSignup.Seed(SeasonID, PlayerID, SignedUpAt, teamName: "Old", willCaptain: true, timeslots: times));
        await Context.SaveChangesAsync();
        Context.ChangeTracker.Clear();
    }

    private Task<bool> Withdrawn() => Context.SignupWithdrawals.AsNoTracking().AnyAsync(w => w.SeasonID == SeasonID && w.UserID == PlayerID);

    [SetUp]
    public void SetUpOutbox() => _outbox = Substitute.For<IOutbox>();

    private List<SignupNoticePayload> Notices() => _outbox.ReceivedCalls()
        .Where(c => c.GetMethodInfo().Name == nameof(IOutbox.EnqueueAsync))
        .Select(c => c.GetArguments()[1]).OfType<SignupNoticePayload>().ToList();

    [Test]
    public async Task Withdrawing_AndChoosingTheyCantSignUpAgain_RefusesTheirOwnSignup_ForThatSeason()
    {
        await SeedSeason();
        await SeedLinkedPlayer();
        await WithASignup(SaturdayLate);

        await _service.WithdrawSignupByStaff(SeasonID, PlayerID, canSignUpAgain: false);
        var refused = await Assert.ThrowsAsync<SignupWithdrawnByStaffException>(() => _service.UpsertSignup(Request(OnlySaturdayLate)));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(await Withdrawn(), Is.True);
            Assert.That(refused!.Message, Is.EqualTo(SignupWithdrawnByStaffException.Reason));
            Assert.That(await Context.SeasonSignups.AnyAsync(), Is.False);
        }
    }

    [Test]
    public async Task Withdrawing_AndChoosingTheyCanSignUpAgain_LeavesNoRow_AndTheyMay()
    {
        await SeedSeason();
        await SeedLinkedPlayer();
        await WithASignup(SaturdayLate);

        await _service.WithdrawSignupByStaff(SeasonID, PlayerID, canSignUpAgain: true);
        await _service.UpsertSignup(Request(OnlySaturdayLate));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(await Withdrawn(), Is.False);
            Assert.That(await Context.SeasonSignups.CountAsync(), Is.EqualTo(1));
        }
    }

    [Test]
    public async Task TheWithdrawalLastsForItsSeasonOnly_AndOnlyForThatPlayer()
    {
        await SeedSeason();
        await SeedLinkedPlayer();
        await WithASignup(SaturdayLate);
        await _service.WithdrawSignupByStaff(SeasonID, PlayerID, canSignUpAgain: false);
        Context.Users.Add(User.Seed(userName: "other", xboxUser: XboxUser.FromXbox(501, "Other"), id: 3));
        await Context.SaveChangesAsync();

        await _service.UpsertSignup(new SignupRequestDto { SeasonID = SeasonID, UserID = 3, Timeslots = [] });
        var other = Season.Seed(seasonName: "Next", seasonID: 9);
        other.Schedule(Now.AddDays(-5), Now.AddDays(5), Now.AddDays(6), Now.AddDays(10), Now.AddDays(60));
        Context.Seasons.Add(other);
        await Context.SaveChangesAsync();
        await _service.UpsertSignup(new SignupRequestDto { SeasonID = 9, UserID = PlayerID, Timeslots = [] });

        Assert.That((await Context.SeasonSignups.AsNoTracking().Select(s => new { s.SeasonID, s.UserID }).OrderBy(x => x.UserID).ToListAsync()).Select(s => (s.SeasonID, s.UserID)), Is.EqualTo(new List<(int, int)> { (9, PlayerID), (SeasonID, 3) }));
    }

    [Test]
    public async Task StaffAddingThemBack_LiftsIt_AndThePlayersOwnChangesWorkAgain()
    {
        await SeedSeason(open: false);
        await SeedLinkedPlayer();
        await WithASignup();
        await _service.WithdrawSignupByStaff(SeasonID, PlayerID, canSignUpAgain: false);

        await _service.AddSignupByStaff(Request(OnlySaturdayLate, "Back"));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(await Withdrawn(), Is.False);
            Assert.That((await ReadSignup()).TeamName, Is.EqualTo("Back"));
        }
    }

    [Test]
    public async Task AllowSignupAgain_LiftsItWithoutAddingASignup_AndTheyMayThenSignUp()
    {
        await SeedSeason();
        await SeedLinkedPlayer();
        await WithASignup();
        await _service.WithdrawSignupByStaff(SeasonID, PlayerID, canSignUpAgain: false);

        var notice = await WithOutbox().AllowSignupAgain(SeasonID, PlayerID);
        await _service.UpsertSignup(Request(OnlySaturdayLate));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(notice, Is.EqualTo(PlayerNotice.Told));
            Assert.That(await Withdrawn(), Is.False);
            Assert.That(Notices().Single().Content, Does.Contain("S1").And.Contain("sign up"));
        }
    }

    [Test]
    public async Task AllowSignupAgain_ForAPlayerWhoCan_IsRefusedAsNothingToLift()
    {
        await SeedSeason();
        await SeedLinkedPlayer();

        var ex = await Assert.ThrowsAsync<SeasonRefusedException>(() => _service.AllowSignupAgain(SeasonID, PlayerID));

        Assert.That(ex!.Status, Is.EqualTo(404));
    }

    [Test]
    public async Task TheStaffWithdrawal_StaffsChoiceIsInTheMessageToThePlayer_WhichNamesTheSeasonAndNoStaffMember()
    {
        await SeedSeason();
        await SeedLinkedPlayer();
        await WithASignup();
        var can = WithOutbox();

        var notice = await can.WithdrawSignupByStaff(SeasonID, PlayerID, canSignUpAgain: false);

        var message = Notices().Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(notice, Is.EqualTo(PlayerNotice.Told));
            Assert.That(message.UserID, Is.EqualTo(PlayerID));
            Assert.That(message.Content, Does.Contain("S1").And.Contain("withdrew").And.Contain("can't sign up again").And.Contain("ask a commissioner"));
            Assert.That(message.Content, Does.Not.Contain("Staffer"));
        }
    }

    [Test]
    public async Task TheStaffAdd_AndCorrection_AreToldToThePlayer_WhatChangedAndNothingWhenNothingDid()
    {
        await SeedSeason(open: false);
        await SeedLinkedPlayer();
        var service = WithOutbox();

        var added = await service.AddSignupByStaff(Request(OnlySaturdayLate, "Crew", willCaptain: true));
        var same = await service.ChangeSignupByStaff(Request(OnlySaturdayLate, "Crew", willCaptain: true));
        var changed = await service.ChangeSignupByStaff(Request(BothOffered, "Crew", willCaptain: true));
        var renamed = await service.ChangeSignupByStaff(Request(BothOffered, "Crew Two", willCaptain: true));

        var messages = Notices().Select(n => n.Content).ToList();
        using (Assert.EnterMultipleScope())
        {
            Assert.That((added, same, changed, renamed), Is.EqualTo((PlayerNotice.Told, PlayerNotice.NothingChanged, PlayerNotice.Told, PlayerNotice.Told)));
            Assert.That(messages, Has.Count.EqualTo(3));
            Assert.That(messages[0], Does.Contain("added you").And.Contain("S1"));
            Assert.That(messages[1], Does.Contain("changed your signup").And.Contain("times you can play").And.Not.Contain("team name"));
            Assert.That(messages[2], Does.Contain("team name").And.Not.Contain("times you can play"));
        }
    }

    [Test]
    public async Task APlayerWithNoDiscordLinked_IsNotTold_AndStaffAreToldSo()
    {
        await SeedSeason(open: false);
        await SeedPlayer();

        var notice = await WithOutbox().AddSignupByStaff(Request(OnlySaturdayLate));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(notice, Is.EqualTo(PlayerNotice.NoDiscordLinked));
            Assert.That(Notices(), Is.Empty);
            Assert.That(await Context.SeasonSignups.CountAsync(), Is.EqualTo(1), "the change stands");
        }
    }

    [Test]
    public async Task ASeasonNotAnnouncedYet_IsNotToldAbout_AndStaffAreToldWhy()
    {
        var season = Season.Seed(seasonName: "Hidden", seasonID: SeasonID).WithDates(seasonStart: Now.AddDays(60), seasonEnd: Now.AddDays(90), signupsOpen: Now.AddDays(10), signupsClose: Now.AddDays(20));
        Context.Seasons.Add(season);
        await Context.SaveChangesAsync();
        await SeedLinkedPlayer();

        var notice = await WithOutbox().AddSignupByStaff(Request([]));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(notice, Is.EqualTo(PlayerNotice.SeasonNotAnnounced));
            Assert.That(Notices(), Is.Empty);
        }
    }

    [Test]
    public void StaffsReply_SaysWhyThePlayerWasntTold()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(PlayerNotices.Say(PlayerNotice.Told), Does.Contain("told").Or.Contain("message"));
            Assert.That(PlayerNotices.Say(PlayerNotice.NoDiscordLinked), Does.Contain("no Discord linked"));
            Assert.That(PlayerNotices.Say(PlayerNotice.SeasonNotAnnounced), Does.Contain("isn't announced"));
            Assert.That(PlayerNotices.Say(PlayerNotice.NothingChanged), Is.Empty);
        }
    }

    [Test]
    public async Task AChangeThatFails_TellsNobody()
    {
        await SeedSeason(open: false);
        await SeedLinkedPlayer();
        await using var failing = Context.NewContextLike(new RefusingSaves(c => c.ChangeTracker.Entries<SeasonSignup>().Any(e => e.State == EntityState.Added), "refused"));

        await Assert.ThrowsAsync<DbUpdateException>(() => new SignupsService(failing, new FakeTimeProvider(Now), null, _outbox).AddSignupByStaff(Request(OnlySaturdayLate)));

        Assert.That(Notices(), Is.Empty, "nothing is queued before the save that holds it");
    }

    [Test]
    public async Task APlayersChangeLoadedBeforeStaffWithdrewThemForGood_IsRefusedWhenItIsTriedAgain()
    {
        await SeedSeason();
        await SeedLinkedPlayer();
        await WithASignup(SaturdayLate);
        var staff = new SignupsService(Context, new FakeTimeProvider(Now));
        // Staff withdraw them (for the season) as the player's save of a change begins
        await using var racing = Context.NewContextLike(new BeforeFirstSave(async ct => await staff.WithdrawSignupByStaff(SeasonID, PlayerID, canSignUpAgain: false, ct: ct)));

        var refused = await Assert.ThrowsAsync<SignupWithdrawnByStaffException>(() => new SignupsService(racing, new FakeTimeProvider(Now)).UpsertSignup(Request(BothOffered, "Mine")));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(refused, Is.Not.Null);
            Assert.That(await Context.SeasonSignups.AnyAsync(), Is.False, "their signup stayed withdrawn");
            Assert.That(await Withdrawn(), Is.True);
        }
    }

    [Test]
    public async Task TheStatusAndTheList_ShowWhoCantSignUpAgain()
    {
        await SeedSeason();
        await SeedLinkedPlayer();
        await WithASignup();
        var before = await _service.GetSignupStatus(SeasonID, PlayerID);
        await _service.WithdrawSignupByStaff(SeasonID, PlayerID, canSignUpAgain: false);

        var after = await _service.GetSignupStatus(SeasonID, PlayerID);
        var list = await _service.GetWithdrawals(SeasonID);
        var other = await _service.GetWithdrawals(OtherSeasonID);

        using (Assert.EnterMultipleScope())
        {
            Assert.That((before.CannotSignUpAgain, after.CannotSignUpAgain), Is.EqualTo((false, true)));
            Assert.That(list.Select(w => (w.UserID, w.PersonName)), Is.EqualTo(new[] { (PlayerID, "Chief") }));
            Assert.That(other, Is.Empty);
        }
    }

    [Test]
    public async Task TheReasonStaffGive_IsTheirOwnToSeeInTheirStatus_StaffsToSeeInTheList_AndInTheMessage_AndInTheRefusal()
    {
        await SeedSeason();
        await SeedLinkedPlayer();
        await WithASignup();

        await WithOutbox().WithdrawSignupByStaff(SeasonID, PlayerID, canSignUpAgain: false, reason: "  No show to the first two games ");
        var status = await _service.GetSignupStatus(SeasonID, PlayerID);
        var list = await _service.GetWithdrawals(SeasonID);
        var refusal = await Assert.ThrowsAsync<SignupWithdrawnByStaffException>(() => _service.UpsertSignup(Request(OnlySaturdayLate)));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(status.Reason, Is.EqualTo("No show to the first two games"));
            Assert.That(list.Single().Reason, Is.EqualTo("No show to the first two games"));
            Assert.That(Notices().Single().Content, Does.Contain("No show to the first two games"));
            Assert.That(refusal!.ForSite(), Does.StartWith(SignupWithdrawnByStaffException.Reason).And.Contain("No show to the first two games"));
            Assert.That(refusal.StaffReason, Is.EqualTo("No show to the first two games"));
        }
    }

    [Test]
    public async Task AWithdrawalWithNoReason_SaysNone_AndAReasonTooLongIsRefused()
    {
        await SeedSeason();
        await SeedLinkedPlayer();
        await WithASignup();

        var tooLong = await Assert.ThrowsAsync<SeasonRefusedException>(() => _service.WithdrawSignupByStaff(SeasonID, PlayerID, canSignUpAgain: false, reason: new string('x', SignupWithdrawal.MaxReasonLength + 1)));
        await _service.WithdrawSignupByStaff(SeasonID, PlayerID, canSignUpAgain: false);
        var status = await _service.GetSignupStatus(SeasonID, PlayerID);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(tooLong!.Status, Is.EqualTo(400));
            Assert.That(status.Reason, Is.Null);
            Assert.That(await Context.SeasonSignups.CountAsync(), Is.Zero, "the refused one withdrew nothing, the second did");
        }
    }

    [Test]
    public async Task TheReason_IsInTheMessageWhenThePlayerCanSignUpAgainToo_ButIsNotKeptOnARow()
    {
        await SeedSeason();
        await SeedLinkedPlayer();
        await WithASignup();

        await WithOutbox().WithdrawSignupByStaff(SeasonID, PlayerID, canSignUpAgain: true, reason: "Duplicate account");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(Notices().Single().Content, Does.Contain("Duplicate account"));
            Assert.That(await Withdrawn(), Is.False);
        }
    }

    [Test]
    public async Task ARequestBuiltFromNoSignup_ChangesNothing_WhenTheyHaveASignupByNow()
    {
        await SeedSeason();
        await SeedLinkedPlayer();
        await WithASignup(SaturdayLate);
        var request = Request(OnlySaturdayLate, "Other");
        request.BuiltFromNoSignup = true;

        await _service.UpsertSignup(request);

        Assert.That((await ReadSignup()).TeamName, Is.EqualTo("Old"), "the signup that was there is kept, not replaced by one built before it");
    }

    [Test]
    public async Task TheSeasonsName_IsSaid_OrSeasonAndItsNumberWhenItHasNone()
    {
        await SeedSeason();
        Context.Seasons.Add(Season.Seed(seasonName: "", seasonID: 77));
        await Context.SaveChangesAsync();

        var named = await _service.SeasonName(SeasonID);
        var unnamed = await _service.SeasonName(77);
        var missing = await _service.SeasonName(9999);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(named, Is.EqualTo("S1"));
            Assert.That(unnamed, Is.EqualTo("Season 77"));
            Assert.That(missing, Is.EqualTo("Season 9999"));
        }
    }

    [Test]
    public async Task AWithdrawalReasonOverThe300Characters_IsRefused_AndNothingIsWithdrawn()
    {
        await SeedSeason();
        await SeedLinkedPlayer();
        await WithASignup();

        var ex = await Assert.ThrowsAsync<SeasonRefusedException>(() => _service.WithdrawSignupByStaff(SeasonID, PlayerID, canSignUpAgain: false, new string('x', 301)));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(ex!.Message, Does.Contain("300"));
            Assert.That(await Withdrawn(), Is.False);
            Assert.That(await Context.SeasonSignups.AnyAsync(), Is.True);
        }
    }

    // Review of the owner's additions: a block already there, a player with both, the order of the messages, what staff are told

    private async Task SeedBlock(string? reason = "Old reason")
    {
        var season = await Context.Seasons.FindAsync(SeasonID);
        Context.SignupWithdrawals.Add(SignupWithdrawal.Record(season!, PlayerID, SignedUpAt, reason)!);
        await Context.SaveChangesAsync();
        Context.ChangeTracker.Clear();
    }

    private Task<List<SignupWithdrawal>> Blocks() => Context.SignupWithdrawals.AsNoTracking().Where(w => w.SeasonID == SeasonID && w.UserID == PlayerID).ToListAsync();

    private List<string?> GroupKeys() => _outbox.ReceivedCalls()
        .Where(c => c.GetMethodInfo().Name == nameof(IOutbox.EnqueueAsync))
        .Select(c => (string?)c.GetArguments()[2]).ToList();

    [Test]
    public async Task Withdrawing_WithTheyCanSignUpAgain_LiftsABlockThatIsAlreadyThere()
    {
        await SeedSeason();
        await SeedLinkedPlayer();
        await WithASignup();
        await SeedBlock();

        await WithOutbox().WithdrawSignupByStaff(SeasonID, PlayerID, canSignUpAgain: true);
        await _service.UpsertSignup(Request(OnlySaturdayLate, "Crew"));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(await Blocks(), Is.Empty, "the player was told they can sign up again, and can");
            Assert.That(await Context.SeasonSignups.AnyAsync(s => s.UserID == PlayerID), Is.True);
        }
    }

    [Test]
    public async Task Withdrawing_WithTheyCantSignUpAgain_UpdatesTheReasonAndTimeOfABlockThatIsAlreadyThere()
    {
        await SeedSeason();
        await SeedLinkedPlayer();
        await WithASignup();
        await SeedBlock("Old reason");

        await WithOutbox().WithdrawSignupByStaff(SeasonID, PlayerID, canSignUpAgain: false, reason: "New reason");

        var blocks = await Blocks();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(blocks, Has.Count.EqualTo(1));
            Assert.That(blocks[0].Reason, Is.EqualTo("New reason"));
            Assert.That(blocks[0].Timestamp, Is.EqualTo(Now));
        }
    }

    [Test]
    public async Task Withdrawing_WithTheyCantSignUpAgain_AndNoReason_ClearsTheOldReasonOfABlockThere()
    {
        await SeedSeason();
        await SeedLinkedPlayer();
        await WithASignup();
        await SeedBlock("Old reason");

        await WithOutbox().WithdrawSignupByStaff(SeasonID, PlayerID, canSignUpAgain: false);

        Assert.That((await Blocks()).Single().Reason, Is.Null, "the page and the list say what the message says");
    }

    [Test]
    public async Task APlayerWithASignupAndABlock_IsNotToldTheyCantSignUp_AndIsNotOnStaffsList()
    {
        await SeedSeason();
        await SeedLinkedPlayer();
        await WithASignup();
        await SeedBlock();

        var status = await _service.GetSignupStatus(SeasonID, PlayerID);
        var listed = await _service.GetWithdrawals(SeasonID);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(status.CannotSignUpAgain, Is.False);
            Assert.That(status.Reason, Is.Null, "nothing of the reason is shown to someone the block doesn't hold");
            Assert.That(listed, Is.Empty);
        }
    }

    [Test]
    public async Task APlayerWithOnlyABlock_IsToldTheyCantSignUp_AndIsOnStaffsList()
    {
        await SeedSeason();
        await SeedLinkedPlayer();
        await SeedBlock("Old reason");

        var status = await _service.GetSignupStatus(SeasonID, PlayerID);
        var listed = await _service.GetWithdrawals(SeasonID);

        using (Assert.EnterMultipleScope())
        {
            Assert.That((status.CannotSignUpAgain, status.Reason), Is.EqualTo((true, (string?)"Old reason")));
            Assert.That(listed.Select(w => w.UserID), Is.EqualTo(new[] { PlayerID }));
        }
    }

    [Test]
    public async Task StaffSeeTheBlock_WhateverTheSignup()
    {
        await SeedSeason();
        await SeedLinkedPlayer();
        await WithASignup();
        await SeedBlock("Old reason");

        var block = await _service.GetBlock(SeasonID, PlayerID);
        var none = await _service.GetBlock(OtherSeasonID, PlayerID);

        using (Assert.EnterMultipleScope())
        {
            Assert.That((block.CannotSignUpAgain, block.Reason), Is.EqualTo((true, (string?)"Old reason")));
            Assert.That(none.CannotSignUpAgain, Is.False);
        }
    }

    [Test]
    public async Task TheMessagesToOnePlayerForASeason_ShareAGroup_SoTheyArriveInOrder()
    {
        await SeedSeason();
        await SeedLinkedPlayer();
        await WithASignup();
        var service = WithOutbox();

        await service.WithdrawSignupByStaff(SeasonID, PlayerID, canSignUpAgain: false);
        await service.AllowSignupAgain(SeasonID, PlayerID);
        await service.AddSignupByStaff(Request(OnlySaturdayLate));

        var groups = GroupKeys();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(groups, Has.Count.EqualTo(3));
            Assert.That(groups[0], Is.Not.Null.And.Not.Empty);
            Assert.That(groups.Distinct().Count(), Is.EqualTo(1), "withdrawn, allowed and added again: one player, one season, one line");
        }
    }

    [Test]
    public async Task TheMessageToAPlayer_IsInAGroupOfItsOwnSeasonAndPlayer()
    {
        await SeedSeason();
        await SeedLinkedPlayer();
        await WithASignup();
        await WithOutbox().WithdrawSignupByStaff(SeasonID, PlayerID, canSignUpAgain: true);
        var inSeason = GroupKeys().Single();
        _outbox.ClearReceivedCalls();

        Context.Users.Add(User.Seed(userName: "other", displayName: "Other", xboxUser: XboxUser.FromXbox(501, "Other"), discordUser: DiscordUser.FromDiscord(778, "other#1"), id: PlayerID + 1));
        await Context.SaveChangesAsync();
        Context.SeasonSignups.Add(SeasonSignup.Seed(SeasonID, PlayerID + 1, SignedUpAt));
        await Context.SaveChangesAsync();
        await WithOutbox().WithdrawSignupByStaff(SeasonID, PlayerID + 1, canSignUpAgain: true);

        Assert.That(GroupKeys().Single(), Is.Not.EqualTo(inSeason), "another player's messages don't wait for this one's");
    }

    [Test]
    public void StaffAreToldTheMessageIsOnItsWay_NotThatItWasSent()
    {
        var said = PlayerNotices.Say(PlayerNotice.Told);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(said, Does.Contain("on its way"));
            Assert.That(said, Does.Contain("private messages are closed"));
            Assert.That(said, Does.Not.Contain("were sent"));
        }
    }

    [Test]
    public void TheNoteThatABlockWasLifted_SaysWhyTheyWereBlocked()
    {
        var withReason = PlayerNotices.BlockLifted(new SignupStatusDto { CannotSignUpAgain = true, Reason = "No show" });
        var withoutReason = PlayerNotices.BlockLifted(new SignupStatusDto { CannotSignUpAgain = true });
        var none = PlayerNotices.BlockLifted(new SignupStatusDto());

        using (Assert.EnterMultipleScope())
        {
            Assert.That(withReason, Does.Contain("couldn't sign up again this season").And.Contain("No show").And.Contain("lifted"));
            Assert.That(withoutReason, Does.Contain("lifted").And.Not.Contain("reason"));
            Assert.That(none, Is.Empty);
        }
    }

    // A draft that is over stays over when someone signs up late (the owner's decision): staff put them on a team with Change Roster

    private const int RedCaptain = 11, RedPick = 12, Unpicked = 13;

    /// <summary>The draft has begun, before the season starts, signups still open: the captains locked, a captain and a pick who signed up, and (unless everyone is placed) one with no team.</summary>
    private async Task SeedDraft(bool everyonePlaced = true)
    {
        await SeedSeason();
        var season = await Context.Seasons.SingleAsync(s => s.SeasonID == SeasonID);
        season.ScheduleSeeded(Now.AddDays(-30), Now.AddDays(3), Now.AddDays(-1), Now.AddDays(5), Now.AddDays(60));
        season.LockCaptains(true);
        await SeedLinkedPlayer();
        foreach (var (id, name) in new[] { (RedCaptain, "cap"), (RedPick, "pick"), (Unpicked, "unpicked") })
            Context.Users.Add(User.Seed(userName: name, displayName: name, id: id, xboxUser: XboxUser.FromXbox(600 + id, name)));
        await Context.SaveChangesAsync();
        var team = Team.Drafted(SeasonID, "Reds", RedCaptain, 1);
        team.Draft(RedPick);
        Context.Teams.Add(team);
        await Context.SaveChangesAsync();
        team.SetCaptain(RedCaptain);
        Context.SeasonSignups.AddRange(SeasonSignup.Seed(SeasonID, RedCaptain, SignedUpAt), SeasonSignup.Seed(SeasonID, RedPick, SignedUpAt));
        if (!everyonePlaced)
            Context.SeasonSignups.Add(SeasonSignup.Seed(SeasonID, Unpicked, SignedUpAt));
        await Context.SaveChangesAsync();
        Context.ChangeTracker.Clear();
        _stamps.SetUtcNow(Now);
    }

    private Task<bool> DraftOver() => RosterRules.DraftIsOverAsync(Context, SeasonID, Now);

    private Task<DateTime?> DraftEndedAt() => Context.Seasons.AsNoTracking().Where(s => s.SeasonID == SeasonID).Select(s => s.DraftEndedAt).SingleAsync();

    private async Task Captains(bool locked)
    {
        (await Context.Seasons.SingleAsync(s => s.SeasonID == SeasonID)).LockCaptains(locked);
        await Context.SaveChangesAsync();
        Context.ChangeTracker.Clear();
    }

    [Test]
    public async Task APlayersOwnLateSignup_LeavesAFinishedDraftOver()
    {
        await SeedDraft();
        var before = await DraftOver();

        await WithOutbox().UpsertSignup(Request(OnlySaturdayLate));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(before, Is.True, "everyone who signed up is on a team");
            Assert.That(await DraftOver(), Is.True);
            Assert.That(await DraftEndedAt(), Is.EqualTo(Now), "remembered when the late signup came");
            Assert.That(await RosterRules.DraftEndAsync(Context, SeasonID, Now), Is.EqualTo(DraftEnd.Reopenable), "staff may still unlock the captains to fix a pick");
            Assert.That(await RosterRules.StaffMayChangeAsync(Context, SeasonID, Now), Is.True, "Change roster stays open");
        }
    }

    [Test]
    public async Task AStaffAddedLateSignup_LeavesAFinishedDraftOver()
    {
        await SeedDraft();

        await WithOutbox().AddSignupByStaff(Request(OnlySaturdayLate));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(await DraftOver(), Is.True);
            Assert.That(await DraftEndedAt(), Is.EqualTo(Now));
        }
    }

    [Test]
    public async Task ASignupWhileTheDraftRuns_IsTakenAsBefore()
    {
        await SeedDraft(everyonePlaced: false);

        await WithOutbox().UpsertSignup(Request(OnlySaturdayLate));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(await DraftOver(), Is.False);
            Assert.That(await DraftEndedAt(), Is.Null);
        }
    }

    [Test]
    public async Task UnlockingTheCaptainsStillReopensIt_AndLockedAgain_TheLateSignupDoesNotKeepItOpen()
    {
        await SeedDraft();
        await WithOutbox().UpsertSignup(Request(OnlySaturdayLate));

        await Captains(locked: false);
        var unlocked = await DraftOver();
        await Captains(locked: true);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(unlocked, Is.False, "staff unlock the captains to fix a pick");
            Assert.That(await DraftOver(), Is.True, "nothing that signed up before it ended has no team");
        }
    }

    [Test]
    public async Task APickTakenBackAfterTheDraftEnded_HasToBeMadeAgain_BeforeItIsOver()
    {
        await SeedDraft();
        await WithOutbox().UpsertSignup(Request(OnlySaturdayLate));
        await Captains(locked: false);
        var team = await Context.Teams.Include(t => t.TeamPlayers).SingleAsync();
        team.Undraft(RedPick);
        await Context.SaveChangesAsync();
        Context.ChangeTracker.Clear();

        await Captains(locked: true);

        Assert.That(await DraftOver(), Is.False, "someone who signed up before it ended has no team");
    }

    // With a clock that moves on every reading, as the real one does: one reading, after the lock, and a signup time that edits leave alone

    [TestCase(true)]
    [TestCase(false)]
    public async Task ALateSignup_LeavesTheDraftOver_ThoughTheClockMovesBetweenReadings(bool byStaff)
    {
        await SeedDraft();
        _stamps.AutoAdvanceAmount = TimeSpan.FromMilliseconds(10);
        var service = new SignupsService(Context, _stamps, null, _outbox);

        if (byStaff)
            await service.AddSignupByStaff(Request(OnlySaturdayLate));
        else
            await service.UpsertSignup(Request(OnlySaturdayLate));
        Context.ChangeTracker.Clear();

        Assert.That(await RosterRules.DraftIsOverAsync(Context, SeasonID, Now.AddMinutes(1)), Is.True, "the late signup doesn't count");
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task TheTimeTheDraftWasFoundOver_IsReadAfterTheSeasonsLock(bool byStaff)
    {
        await SeedDraft();
        var locks = Substitute.For<IDatabaseLocks>();
        locks.LockSeasonRowAsync(SeasonID, Arg.Any<CancellationToken>()).Returns(_ =>
        {
            // Another signup's turn went by while this one waited
            _stamps.Advance(TimeSpan.FromMinutes(1));
            return Task.CompletedTask;
        });
        var service = new SignupsService(Context, _stamps, locks, _outbox);

        if (byStaff)
            await service.AddSignupByStaff(Request(OnlySaturdayLate));
        else
            await service.UpsertSignup(Request(OnlySaturdayLate));

        Assert.That(await DraftEndedAt(), Is.EqualTo(Now.AddMinutes(1)));
    }

    [Test]
    public async Task APickWhoEditsTheirSignupAfterTheDraftEnded_StillCounts_WhenTheirPickIsTakenBack()
    {
        await SeedDraft();
        await WithOutbox().UpsertSignup(Request(OnlySaturdayLate));
        _stamps.Advance(TimeSpan.FromHours(1));
        var edit = Request(OnlySaturdayLate, "Edited");
        edit.UserID = RedPick;
        await new SignupsService(Context, _stamps).UpsertSignup(edit);
        Context.ChangeTracker.Clear();
        await Captains(locked: false);
        var team = await Context.Teams.Include(t => t.TeamPlayers).SingleAsync();
        team.Undraft(RedPick);
        await Context.SaveChangesAsync();
        Context.ChangeTracker.Clear();

        await Captains(locked: true);

        Assert.That(await RosterRules.DraftIsOverAsync(Context, SeasonID, Now.AddHours(2)), Is.False, "they signed up before the draft ended");
    }

    [Test]
    public async Task ASeasonThatNeverRememberedItsDraftsEnd_ReadsAsItDid()
    {
        // As a season already in the database: a signup with no team, however late it came, keeps the draft on
        await SeedDraft();
        Context.SeasonSignups.Add(SeasonSignup.Seed(SeasonID, Unpicked, Now.AddHours(1)));
        await Context.SaveChangesAsync();
        Context.ChangeTracker.Clear();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(await DraftEndedAt(), Is.Null);
            Assert.That(await DraftOver(), Is.False);
        }
    }

    [Test]
    public async Task APlayersNewSignup_TakesTheSeasonsDraftLock_SoAPickCantSlipBesideIt()
    {
        await SeedDraft();
        var locks = Substitute.For<IDatabaseLocks>();

        await WithLocks(locks).UpsertSignup(Request(OnlySaturdayLate));

        await locks.Received().LockSeasonRowAsync(SeasonID, Arg.Any<CancellationToken>());
    }

    [Test]
    public void AStaffReasonShownInDiscord_IsPlainText_NoPings_NoMarkdown()
    {
        var shown = PlainText.ForDiscord("**bold** @everyone <@123> _it_ [x](http://a) `c` ~~s~~ > q || spoiler ||");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(shown, Does.Contain("\\*\\*bold\\*\\*").And.Contain("\\`c\\`").And.Contain("\\~\\~s\\~\\~").And.Contain("\\|\\| spoiler \\|\\|"), "every markdown character is escaped");
            // Ordinal: a culture-aware compare ignores the zero-width space that breaks the ping
            Assert.That(shown.Contains("@everyone", StringComparison.Ordinal) || shown.Contains("<@123>", StringComparison.Ordinal), Is.False);
            Assert.That(shown, Does.Contain("bold").And.Contain("everyone").And.Contain("spoiler"));
        }
    }
}
