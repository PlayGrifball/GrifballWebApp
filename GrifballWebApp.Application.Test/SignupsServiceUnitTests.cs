using GrifballWebApp.Application.Database;
using GrifballWebApp.Application.EventOrganizer;
using GrifballWebApp.Application.Signups;
using GrifballWebApp.Application.Test.TestDoubles;
using GrifballWebApp.Domain.League;
using GrifballWebApp.Domain.Players;
using GrifballWebApp.Domain.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;

namespace GrifballWebApp.Application.Test;

/// <summary>SignupsService against the fake IApplicationDbContext: reading a season's signups and a player's timeslots
/// (shifted to their time zone), and signing up or changing a signup with each refusal.</summary>
[TestFixture]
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
            season.Schedule(Now.AddDays(-5), Now.AddDays(5), Now.AddDays(6), Now.AddDays(10), Now.AddDays(60));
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

        await _service.WithdrawSignupByStaff(SeasonID, PlayerID);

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
        await _service.WithdrawSignupByStaff(SeasonID, PlayerID);
        Context.SeasonSignups.Add(SeasonSignup.Seed(SeasonID, PlayerID, SignedUpAt));
        var team = Team.Seed("Mine", SeasonID);
        team.AddPlayer(PlayerID);
        Context.Teams.Add(team);
        await Context.SaveChangesAsync();

        var ex = await Assert.ThrowsAsync<SeasonRefusedException>(() => _service.WithdrawSignupByStaff(SeasonID, PlayerID));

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

        var imported = await Assert.ThrowsAsync<SeasonRefusedException>(() => _service.WithdrawSignupByStaff(importedID, PlayerID));
        var none = await Assert.ThrowsAsync<SeasonRefusedException>(() => _service.WithdrawSignupByStaff(importedID, 99));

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
        await service.WithdrawSignupByStaff(SeasonID, PlayerID);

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

        var ex = await Assert.ThrowsAsync<SeasonRefusedException>(() => WithLocks(locks).WithdrawSignupByStaff(SeasonID, PlayerID));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(ex!.Status, Is.EqualTo(409));
            Assert.That(await Context.SeasonSignups.CountAsync(), Is.EqualTo(1));
        }
    }
}
