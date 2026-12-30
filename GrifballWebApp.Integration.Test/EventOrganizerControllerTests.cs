using StatusCodes = Microsoft.AspNetCore.Http.StatusCodes;
using GrifballWebApp.Infrastructure;
using GrifballWebApp.Server.EventOrganizer;
using GrifballWebApp.Domain.League;
using GrifballWebApp.Domain.Players;
using GrifballWebApp.Domain.Shared;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using GrifballWebApp.Application.EventOrganizer;

namespace GrifballWebApp.Integration.Test;

[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class EventOrganizerControllerTests
{
    private GrifballContext _context;
    private EventOrganizerController _controller;

    [SetUp]
    public async Task Setup()
    {
        _context = await TestDatabase.NewGrifballContext();
        _controller = new EventOrganizerController(new EventOrganizerService(_context));
    }

    [TearDown]
    public async Task TearDown() => await _context.DropDatabaseAndDispose();

    private static SeasonDto Dto(string name, int id = 0) => new()
    {
        SeasonID = id,
        SeasonName = name,
        GameVersionID = 6,
        SignupsOpen = new DateTime(2030, 1, 1),
        PublicAt = new DateTime(2030, 1, 1),
        SignupsClose = new DateTime(2030, 1, 10),
        DraftStart = new DateTime(2030, 1, 12),
        SeasonStart = new DateTime(2030, 1, 15),
        SeasonEnd = new DateTime(2030, 3, 1),
    };

    [Test]
    public async Task TheSeasonEditorsChoices_AreTheGamesAndLeagues()
    {
        var games = await _controller.GetGameVersions(CancellationToken.None);
        var leagues = await _controller.GetLeagues(CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(games.Select(g => g.GameVersionID), Is.EquivalentTo(await _context.GameVersions.Select(g => g.GameVesionID).ToListAsync()));
            Assert.That(games.Select(g => g.GameVersionID), Is.Ordered);
            Assert.That(leagues.Select(l => l.LeagueID), Does.Contain(League.DefaultLeagueID));
            Assert.That(leagues.Select(l => l.Name), Has.None.Empty);
        }
    }

    [Test]
    public async Task UpsertThenGet_RoundTripsSeason()
    {
        var id = (await _controller.UpsertSeason(Dto("Round Trip"), CancellationToken.None)).Created();

        var one = (await _controller.GetSeason(id, CancellationToken.None)).Value;
        var all = await _controller.GetSeasons(CancellationToken.None);
        var dto = Dto("Round Trip");
        dto.SeasonID = id;
        var saved = await _controller.UpsertSeason(dto, CancellationToken.None);

        Assert.That(one, Is.Not.Null);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(one!.SeasonName, Is.EqualTo("Round Trip"));
            Assert.That(one.DraftStart, Is.EqualTo(new DateTime(2030, 1, 12)));
            Assert.That(all.Select(s => s.SeasonID), Does.Contain(id));
            // Saving an existing season is a 200 with its ID, not a 201
            Assert.That(saved.Result, Is.Null);
            Assert.That(saved.Value, Is.EqualTo(id));
        }
    }

    [Test]
    public async Task GetSeason_Missing_IsNotFound()
    {
        var result = await _controller.GetSeason(98765, CancellationToken.None);
        result.AssertProblem(StatusCodes.Status404NotFound, "There is no such season");
    }

    [Test]
    public async Task UpsertSeason_CopyFromMissingSeason_Throws()
    {
        var dto = Dto("New");
        dto.CopyFromSeasonID = 999999;

        var ex = await Assert.ThrowsAsync<SeasonRefusedException>(() => _controller.UpsertSeason(dto, CancellationToken.None));
        Assert.That(ex!.Message, Is.EqualTo("Cannot copy from season 999999, it was not found"));
    }

    [Test]
    public async Task UpsertSeason_CopyAll_CopiesAvailabilitySignupsTeamsAndCaptain()
    {
        var source = await TeamsTestData.AddCurrentSeason(_context, "Source Season");
        var options = await SignupTestData.Options(_context, source, (DayOfWeek.Monday, new TimeOnly(3, 17)), (DayOfWeek.Tuesday, new TimeOnly(3, 17)));
        var team = await TeamsTestData.AddTeamWithCaptain(_context, source, "CapGT", 31);
        _context.Set<TeamAvailability>().Add(TeamAvailability.Seed(teamID: team.TeamID, availabilityOptionID: options[0].AvailabilityOptionID));
        var signupUser = User.Seed(userName: "signupper");
        _context.Users.Add(signupUser);
        await _context.SaveChangesAsync();
        var signup = SeasonSignup.Seed(source.SeasonID, signupUser.Id, timestamp: DateTime.UtcNow, teamName: "SignupTeam", willCaptain: true, timeslots: [options[1].AvailabilityOptionID]);
        _context.SeasonSignups.Add(signup);
        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();

        var dto = Dto("Copied Season");
        dto.CopyFromSeasonID = source.SeasonID;
        dto.CopyAvailability = true;
        dto.CopySignups = true;
        dto.CopyTeams = true;
        var newId = (await _controller.UpsertSeason(dto, CancellationToken.None)).Created();

        _context.ChangeTracker.Clear();
        var copied = await _context.Seasons
            .Include(s => s.SeasonAvailability)
            .Include(s => s.SeasonSignups).ThenInclude(s => s.SignupAvailability)
            .Include(s => s.Teams).ThenInclude(t => t.TeamPlayers)
            .Include(s => s.Teams).ThenInclude(t => t.TeamAvailability)
            .Include(s => s.Teams).ThenInclude(t => t.Captain)
            .SingleAsync(s => s.SeasonID == newId);

        Assert.That(newId, Is.Not.EqualTo(source.SeasonID));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(copied.SeasonName, Is.EqualTo("Copied Season"));
            Assert.That(copied.SeasonAvailability.Select(a => a.AvailabilityOptionID), Is.EquivalentTo(options.Select(o => o.AvailabilityOptionID)));
            Assert.That(copied.SeasonSignups.Single().TeamName, Is.EqualTo("SignupTeam"));
            Assert.That(copied.SeasonSignups.Single().SignupAvailability.Single().AvailabilityOptionID, Is.EqualTo(options[1].AvailabilityOptionID));
            var copiedTeam = copied.Teams.Single();
            Assert.That(copiedTeam.TeamID, Is.Not.EqualTo(team.TeamID));
            Assert.That(copiedTeam.TeamName, Is.EqualTo("Team CapGT"));
            Assert.That(copiedTeam.TeamAvailability.Single().AvailabilityOptionID, Is.EqualTo(options[0].AvailabilityOptionID));
            Assert.That(copiedTeam.Captain, Is.Not.Null);
            Assert.That(copiedTeam.Captain.TeamID, Is.EqualTo(copiedTeam.TeamID));
        }
        // source untouched
        Assert.That(await _context.Teams.CountAsync(t => t.SeasonID == source.SeasonID), Is.EqualTo(1));
    }

    [Test]
    public async Task UpsertSeason_CopyTeamsOverASeasonsOwn_WithAnOpenTrade_ReplacesThem()
    {
        var source = await TeamsTestData.AddCurrentSeason(_context, "Teams Source");
        await TeamsTestData.AddTeamWithCaptain(_context, source, "Kept", 41);
        var target = await TeamsTestData.AddCurrentSeason(_context, "Teams Target");
        async Task<(Team Team, int Captain, int Player)> TradingTeam(string name, long xuid)
        {
            var captain = await _context.AddUser($"cap{name}");
            var player = await _context.AddUser($"player{name}");
            var team = await _context.AddTeam(target, name, captain, (int)xuid);
            team.Draft(player.Id);
            await _context.SaveChangesAsync();
            return (team, captain.Id, player.Id);
        }
        var reds = await TradingTeam("Reds", 1);
        var blues = await TradingTeam("Blues", 2);
        var when = new TradeSeason(target, RostersOpen: true, ReachedPlayoffs: false, DateTime.UtcNow);
        _context.Trades.Add(Trade.Offer(when, reds.Team, reds.Player, blues.Team, blues.Player, reds.Captain).Trade!);
        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();

        var dto = Dto("Teams Target", target.SeasonID);
        dto.CopyFromSeasonID = source.SeasonID;
        dto.CopyTeams = true;
        await _controller.UpsertSeason(dto, CancellationToken.None);

        _context.ChangeTracker.Clear();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(await _context.Trades.AnyAsync(), Is.False);
            Assert.That(await _context.Teams.Where(t => t.SeasonID == target.SeasonID).Select(t => t.TeamName).ToListAsync(), Is.EqualTo(new List<string> { "Team Kept" }));
        }
    }

    [Test]
    public async Task UpsertSeason_ExistingSeason_CopyAvailabilityOnly_ReplacesAvailability()
    {
        var source = await TeamsTestData.AddCurrentSeason(_context, "Avail Source");
        var srcOpts = await SignupTestData.Options(_context, source, (DayOfWeek.Friday, new TimeOnly(5, 17)));
        var target = await TeamsTestData.AddCurrentSeason(_context, "Avail Target");
        await SignupTestData.Options(_context, target, (DayOfWeek.Sunday, new TimeOnly(6, 17)));
        _context.ChangeTracker.Clear();

        var dto = Dto("Avail Target", target.SeasonID);
        dto.CopyFromSeasonID = source.SeasonID;
        dto.CopyAvailability = true;
        await _controller.UpsertSeason(dto, CancellationToken.None);

        _context.ChangeTracker.Clear();
        var ids = await _context.Set<SeasonAvailability>().Where(x => x.SeasonID == target.SeasonID).Select(x => x.AvailabilityOptionID).ToListAsync();
        Assert.That(ids, Is.EqualTo(new[] { srcOpts[0].AvailabilityOptionID }));
    }
}
