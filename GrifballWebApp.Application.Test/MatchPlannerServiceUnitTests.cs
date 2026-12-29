using GrifballWebApp.Application.EventOrganizer;
using GrifballWebApp.Application.MatchPlanner;
using GrifballWebApp.Application.Seasons;
using GrifballWebApp.Application.Test.TestDoubles;
using GrifballWebApp.Domain.League;
using GrifballWebApp.Domain.Players;
using Microsoft.EntityFrameworkCore;

namespace GrifballWebApp.Application.Test;

/// <summary>MatchPlannerService against the fake IApplicationDbContext: the regular season's schedule (its bracket
/// is BracketService's, covered there).</summary>
[TestFixture]
internal sealed class MatchPlannerServiceUnitTests : ApplicationDbContextTests
{
    private const int SeasonID = 1;
    private MatchPlannerService _service = null!;
    private int _nextUserId = 1;
    private int _nextTeamId = 1;
    private static readonly string[] ExpectedTeamLabels =
    {
        "Gamer Tag's Team", "Discord (discord name)", "Display (Display Name)", "Plain (plain-user)", "No captain",
    };

    [SetUp]
    public void SetUp()
    {
        _service = new MatchPlannerService(Context);
    }

    private async Task SeedSeason()
    {
        Context.Seasons.Add(Season.Seed(seasonName: "S1", seasonID: SeasonID));
        await Context.SaveChangesAsync();
    }

    private async Task<Team> SeedTeam(string teamName, XboxUser? xboxUser = null, DiscordUser? discordUser = null,
        string? displayName = null, string? userName = null)
    {
        var teamID = _nextTeamId++;
        var team = Team.Seed(teamName: teamName, seasonID: SeasonID, teamID: teamID);
        Context.Teams.Add(team);
        await Context.SaveChangesAsync();

        if (userName is not null || xboxUser is not null || discordUser is not null || displayName is not null)
        {
            var userID = _nextUserId++;
            if (xboxUser is not null)
                Context.XboxUsers.Add(xboxUser);
            if (discordUser is not null)
                Context.DiscordUsers.Add(discordUser);
            var user = User.Seed(userName: userName ?? $"user{userID}", displayName: displayName, xboxUser: xboxUser, discordUser: discordUser, id: userID);
            Context.Users.Add(user);
            await Context.SaveChangesAsync();
            Context.Add(TeamPlayer.Seed(teamID: teamID, userID: userID));
            await Context.SaveChangesAsync();
            team.SetCaptain(userID);
            await Context.SaveChangesAsync();
        }
        return team;
    }

    private Task<List<SeasonMatch>> LoadMatches() => Context.SeasonMatches.Where(m => m.SeasonID == SeasonID).ToListAsync();

    [Test]
    public async Task CreateSeasonMatches_RoundRobin_CreatesMatchForEveryOrderedPair()
    {
        await SeedSeason();
        var a = await SeedTeam("A");
        await SeedTeam("B");
        await SeedTeam("C");

        await _service.CreateSeasonMatches(SeasonID, homeMatchesPerTeam: 1, bestOf: 3);

        var matches = await LoadMatches();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(matches, Has.Count.EqualTo(6)); // 3 teams, each hosts the other 2 once
            Assert.That(matches.All(m => m.BestOf == 3), Is.True);
            Assert.That(matches.Count(m => m.HomeTeamID == a.TeamID), Is.EqualTo(2));
            Assert.That(matches.Select(m => (m.HomeTeamID, m.AwayTeamID)).Distinct().ToList(), Has.Count.EqualTo(6));
        }
    }

    [Test]
    public async Task CreateSeasonMatches_HomeMatchesPerTeamMultiplier_RepeatsEachPairing()
    {
        await SeedSeason();
        await SeedTeam("A");
        await SeedTeam("B");

        await _service.CreateSeasonMatches(SeasonID, homeMatchesPerTeam: 3, bestOf: 1);

        var matches = await LoadMatches();
        Assert.That(matches, Has.Count.EqualTo(6)); // 2 teams * 3 home matches each
    }

    [Test]
    public async Task CreateSeasonMatches_Recreate_ReplacesPreviousMatches()
    {
        await SeedSeason();
        await SeedTeam("A");
        await SeedTeam("B");
        await _service.CreateSeasonMatches(SeasonID, homeMatchesPerTeam: 1, bestOf: 1);

        await _service.CreateSeasonMatches(SeasonID, homeMatchesPerTeam: 2, bestOf: 5);

        var matches = await LoadMatches();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(matches, Has.Count.EqualTo(4));
            Assert.That(matches.All(m => m.BestOf == 5), Is.True);
        }
    }

    [Test]
    public async Task CreateSeasonMatches_AlreadyPlayed_ThrowsConflictAndKeepsExistingMatches()
    {
        await SeedSeason();
        var a = await SeedTeam("A");
        await SeedTeam("B");
        await _service.CreateSeasonMatches(SeasonID, homeMatchesPerTeam: 1, bestOf: 1);
        Context.ChangeTracker.Clear();
        var played = await Context.SeasonMatches.SingleAsync(m => m.HomeTeamID == a.TeamID);
        played.WonBy(SeasonMatchSide.Home);
        await Context.SaveChangesAsync();

        var ex = await Assert.ThrowsAsync<SeasonRefusedException>(
            () => _service.CreateSeasonMatches(SeasonID, homeMatchesPerTeam: 1, bestOf: 3));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(ex!.Message, Is.EqualTo(MatchPlannerService.PlayedMatches));
            Assert.That(ex.Status, Is.EqualTo(409));
            Assert.That(await Context.SeasonMatches.CountAsync(m => m.SeasonID == SeasonID), Is.EqualTo(2));
        }
    }

    [Test]
    public async Task GetUnscheduledMatches_NoMatches_ReturnsEmptyList()
    {
        await SeedSeason();

        var result = await _service.GetUnscheduledMatches(SeasonID);

        Assert.That(result, Is.Empty);
    }

    [Test]
    public async Task GetUnscheduledMatches_NamesCaptainsEachWayAndOrdersByTeamLabel()
    {
        await SeedSeason();
        await SeedTeam("Gamer Tag's Team", xboxUser: XboxUser.FromXbox(100, "Gamer Tag"));
        await SeedTeam("Discord", discordUser: DiscordUser.FromDiscord(200, "discord name"));
        await SeedTeam("Display", displayName: "Display Name");
        await SeedTeam("Plain", userName: "plain-user");
        await SeedTeam("No captain"); // no user: stays uncaptained
        await _service.CreateSeasonMatches(SeasonID, homeMatchesPerTeam: 1, bestOf: 1);

        var result = await _service.GetUnscheduledMatches(SeasonID);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Has.Count.EqualTo(20)); // 5 teams, each hosts the other 4
            Assert.That(result.Select(m => m.HomeTeam).Distinct(), Is.EquivalentTo(ExpectedTeamLabels));
            Assert.That(result.Select(m => m.HomeTeam), Is.Ordered, "ordered by home team label");
            Assert.That(result.All(m => m.Complete is false), Is.True);
        }
    }

    [Test]
    public async Task GetUnscheduledMatches_DecidedMatch_IsComplete()
    {
        await SeedSeason();
        var a = await SeedTeam("A");
        await SeedTeam("B");
        await _service.CreateSeasonMatches(SeasonID, homeMatchesPerTeam: 1, bestOf: 1);
        Context.ChangeTracker.Clear();
        var match = await Context.SeasonMatches.SingleAsync(m => m.HomeTeamID == a.TeamID);
        match.WonBy(SeasonMatchSide.Home);
        await Context.SaveChangesAsync();

        var result = await _service.GetUnscheduledMatches(SeasonID);

        // Two teams, one home match each: A's (decided) and B's (not)
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Has.Count.EqualTo(2));
            Assert.That(result.Single(m => m.SeasonMatchID == match.SeasonMatchID).Complete, Is.True);
            Assert.That(result.Single(m => m.SeasonMatchID != match.SeasonMatchID).Complete, Is.False);
        }
    }

    [Test]
    public async Task GetScheduledMatches_NoScheduledMatches_ReturnsEmptyList()
    {
        await SeedSeason();
        await SeedTeam("A");
        await SeedTeam("B");
        await _service.CreateSeasonMatches(SeasonID, homeMatchesPerTeam: 1, bestOf: 1);

        var result = await _service.GetScheduledMatches(SeasonID);

        Assert.That(result, Is.Empty);
    }

    [Test]
    public async Task GetScheduledAndUnscheduledMatches_NameASideWithoutATeam_Unknown()
    {
        await SeedSeason();
        var a = await SeedTeam("A");
        Context.SeasonMatches.AddRange(
            SeasonMatch.Seed(SeasonID, a.TeamID, null, scheduledTime: MatchDay),
            SeasonMatch.Seed(SeasonID, null, null));
        await Context.SaveChangesAsync();

        var scheduled = (await _service.GetScheduledMatches(SeasonID)).Single();
        var unscheduled = (await _service.GetUnscheduledMatches(SeasonID)).Single();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(scheduled.HomeTeam, Is.EqualTo("A"));
            Assert.That(scheduled.AwayTeam, Is.EqualTo(MissingTeam.Unknown));
            Assert.That(scheduled.AwayCaptain, Is.Empty);
            Assert.That(unscheduled.HomeTeam, Is.EqualTo(MissingTeam.Unknown));
            Assert.That(unscheduled.AwayTeam, Is.EqualTo(MissingTeam.Unknown));
        }
    }

    [Test]
    public async Task GetScheduledMatches_OrdersByScheduledTimeAndExcludesUnscheduled()
    {
        await SeedSeason();
        var a = await SeedTeam("A");
        var b = await SeedTeam("B");
        await SeedTeam("C");
        await _service.CreateSeasonMatches(SeasonID, homeMatchesPerTeam: 1, bestOf: 1);
        var matches = await LoadMatches();
        var later = matches.First(m => m.HomeTeamID == a.TeamID);
        var earlier = matches.First(m => m.HomeTeamID == b.TeamID && m.AwayTeamID != a.TeamID);
        await _service.UpdateMatchTime(new UpdateMatchTimeDto { SeasonMatchID = later.SeasonMatchID, Time = new DateTime(2026, 3, 1, 0, 0, 0, DateTimeKind.Utc) });
        await _service.UpdateMatchTime(new UpdateMatchTimeDto { SeasonMatchID = earlier.SeasonMatchID, Time = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc) });

        var result = await _service.GetScheduledMatches(SeasonID);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Has.Count.EqualTo(2));
            Assert.That(result[0].SeasonMatchID, Is.EqualTo(earlier.SeasonMatchID));
            Assert.That(result[0].Time, Is.EqualTo(new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc)));
            Assert.That(result[1].SeasonMatchID, Is.EqualTo(later.SeasonMatchID));
        }
    }

    private static readonly DateTime MatchDay = new(2026, 3, 2, 1, 0, 0, DateTimeKind.Utc);

    [Test]
    public async Task GetSeasonCalendar_HasEveryMatchWithATime_ThePlayoffsToo_ButNoByes_SoonestFirst()
    {
        await SeedSeason();
        var a = await SeedTeam("A");
        var b = await SeedTeam("B");
        var playoff = SeasonMatch.Seed(SeasonID, a.TeamID, null, bestOf: 3, scheduledTime: MatchDay.AddDays(7),
            bracketMatch: MatchBracketInfo.Seeded(Bracket.Winner, roundNumber: 1, matchNumber: 1, homeSeed: 1, awaySeed: 2));
        var played = SeasonMatch.Between(SeasonID, a.TeamID, b.TeamID, bestOf: 3, scheduledTime: MatchDay).WonBy(SeasonMatchSide.Home);
        var bye = SeasonMatch.Seed(SeasonID, b.TeamID, null, bestOf: 3, scheduledTime: MatchDay);
        bye.PlaceBye(SeasonMatchSide.Away);
        Context.SeasonMatches.AddRange(playoff, played, bye, SeasonMatch.Between(SeasonID, b.TeamID, a.TeamID, bestOf: 3));
        await Context.SaveChangesAsync();

        var matches = (await _service.GetSeasonCalendar(SeasonID)).Matches;

        Assert.That(matches.Select(m => m.SeasonMatchID), Is.EqualTo(new[] { played.SeasonMatchID, playoff.SeasonMatchID }));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(matches[0].Time, Is.EqualTo(MatchDay));
            Assert.That(matches[0].Playoffs, Is.False);
            Assert.That(matches[0].HomeTeamID, Is.EqualTo(a.TeamID));
            Assert.That(matches[0].HomeTeamName, Is.EqualTo("A"));
            Assert.That(matches[0].HomeScore, Is.EqualTo(2));
            Assert.That(matches[0].HomeResult, Is.EqualTo(SeasonMatchResult.Won));
            Assert.That(matches[0].AwayTeamID, Is.EqualTo(b.TeamID));
            Assert.That(matches[0].AwayTeamName, Is.EqualTo("B"));
            Assert.That(matches[0].AwayScore, Is.Zero);
            Assert.That(matches[0].AwayResult, Is.EqualTo(SeasonMatchResult.Loss));
            Assert.That(matches[1].Playoffs, Is.True);
            Assert.That(matches[1].HomeTeamName, Is.EqualTo("A"));
            Assert.That(matches[1].AwayTeamID, Is.Null, "its team is still to come");
            Assert.That(matches[1].AwayTeamName, Is.Null);
        }
    }

    [Test]
    public async Task GetSeasonCalendar_CountsTheApprovedMoves_OfEachMatch()
    {
        await SeedSeason();
        var a = await SeedTeam("A", userName: "asker");
        var b = await SeedTeam("B");
        var match = SeasonMatch.Between(SeasonID, a.TeamID, b.TeamID, bestOf: 3, scheduledTime: MatchDay);
        Context.SeasonMatches.Add(match);
        await Context.SaveChangesAsync();
        var asker = a.Captain!.UserID;
        foreach (var (days, approved) in new[] { (1, true), (2, false), (3, true) })
        {
            var request = MatchReschedule.Request(match, MatchDay.AddDays(days), "busy", asker, MatchDay).Reschedule!;
            request.Decide(approved, asker, null, MatchDay);
            await Context.SaveChangesAsync();
        }

        var shown = (await _service.GetSeasonCalendar(SeasonID)).Matches.Single();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(shown.TimesRescheduled, Is.EqualTo(2));
            Assert.That(shown.Time, Is.EqualTo(MatchDay.AddDays(3)));
        }
    }

    [Test]
    public async Task GetSeasonCalendar_HasTheSeasonsDates_ButNotAnImportedOnes()
    {
        Context.Seasons.AddRange(
            Season.Seed(seasonName: "S1", seasonID: SeasonID).WithDates(signupsOpen: MatchDay, signupsClose: MatchDay.AddDays(1), draftStart: MatchDay.AddDays(2),
                seasonStart: MatchDay.AddDays(3), seasonEnd: MatchDay.AddDays(30)),
            Season.Seed(seasonName: "Archive", seasonID: 2, historicalSourceID: "archive"));
        await Context.SaveChangesAsync();

        var dates = (await _service.GetSeasonCalendar(SeasonID)).Dates!;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(dates.SignupsOpen, Is.EqualTo(MatchDay));
            Assert.That(dates.SignupsClose, Is.EqualTo(MatchDay.AddDays(1)));
            Assert.That(dates.DraftStart, Is.EqualTo(MatchDay.AddDays(2)));
            Assert.That(dates.SeasonStart, Is.EqualTo(MatchDay.AddDays(3)));
            Assert.That(dates.SeasonEnd, Is.EqualTo(MatchDay.AddDays(30)));
            Assert.That((await _service.GetSeasonCalendar(2)).Dates, Is.Null);
        }
    }

    [Test]
    public async Task UpdateMatchTime_ExistingMatch_UpdatesScheduledTime()
    {
        await SeedSeason();
        var a = await SeedTeam("A");
        var b = await SeedTeam("B");
        var match = SeasonMatch.Between(SeasonID, a.TeamID, b.TeamID, bestOf: 3);
        Context.SeasonMatches.Add(match);
        await Context.SaveChangesAsync();
        var newTime = new DateTime(2026, 5, 1, 0, 0, 0, DateTimeKind.Utc);

        await _service.UpdateMatchTime(new UpdateMatchTimeDto { SeasonMatchID = match.SeasonMatchID, Time = newTime });

        Context.ChangeTracker.Clear();
        var updated = await Context.SeasonMatches.SingleAsync(m => m.SeasonMatchID == match.SeasonMatchID);
        Assert.That(updated.ScheduledTime, Is.EqualTo(newTime));
    }

    [Test]
    public async Task UpdateMatchTime_MatchNotFound_DoesNothing()
    {
        await SeedSeason();
        var a = await SeedTeam("A");
        var b = await SeedTeam("B");
        var scheduled = new DateTime(2026, 4, 1, 20, 0, 0, DateTimeKind.Utc);
        var match = SeasonMatch.Between(SeasonID, a.TeamID, b.TeamID, bestOf: 3);
        match.ScheduleAt(scheduled);
        Context.SeasonMatches.Add(match);
        await Context.SaveChangesAsync();

        await _service.UpdateMatchTime(new UpdateMatchTimeDto { SeasonMatchID = match.SeasonMatchID + 1, Time = new DateTime(2026, 5, 1, 0, 0, 0, DateTimeKind.Utc) });

        Context.ChangeTracker.Clear();
        var matches = await Context.SeasonMatches.AsNoTracking().ToListAsync();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(matches, Has.Count.EqualTo(1), "No match made for the unknown id");
            Assert.That(matches[0].ScheduledTime, Is.EqualTo(scheduled), "Nor another match moved");
        }
    }
}
