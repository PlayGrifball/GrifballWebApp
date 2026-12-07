using GrifballWebApp.Application.Test.TestDoubles;
using GrifballWebApp.Application.TeamStandings;
using GrifballWebApp.Domain.League;

namespace GrifballWebApp.Application.Test;

/// <summary>TeamStandingsService against the fake IApplicationDbContext: every team's record, its one rule
/// (TeamRecord.Of), shared with TeamPageService (TeamHistoryServiceGetAsyncUnitTests covers it there).</summary>
[TestFixture]
internal sealed class TeamStandingsServiceUnitTests : ApplicationDbContextTests
{
    private const int SeasonID = 1;
    private static readonly string[] ExpectedStandingsOrder = { "A", "B", "C" };
    private static readonly (string, int?)[] SheetOrderWithFinishes = [("Defiance", 3), ("Monstars", 1), ("Unranked", null)];
    private static readonly string[] RecordsOrderOfDivisions = ["West Winner", "East Winner", "East Second"];
    private static readonly string[] RecordsOrderOfAFewRanked = ["Best", "Middle", "Seeded Fifth"];
    private static readonly string[] TournamentByFinish = ["Champion", "Runner-up", "Unplaced"];
    private static readonly int[] WeeksOneAndThree = [1, 3];
    private TeamStandingsService _service = null!;

    [SetUp]
    public void SetUp()
    {
        _service = new TeamStandingsService(Context);
    }

    private async Task SeedSeason(int seasonID = SeasonID)
        => await EnsureSeason(seasonID);

    private async Task EnsureSeason(int seasonID)
    {
        Context.Seasons.Add(Season.Seed(seasonName: $"Season {seasonID}", seasonID: seasonID));
        await Context.SaveChangesAsync();
    }

    [Test]
    public async Task GetTeamStandings_NoTeams_ReturnsEmptyArray()
    {
        var result = await _service.GetTeamStandings(SeasonID);

        Assert.That(result, Is.Empty);
    }

    [Test]
    public async Task GetTeamStandings_TeamsWithoutMatches_ReturnsZeroRecords()
    {
        await SeedSeason();
        var team1 = Team.Seed(seasonID: SeasonID, teamName: "Alpha");
        var team2 = Team.Seed(seasonID: SeasonID, teamName: "Beta");
        Context.Teams.AddRange(team1, team2);
        await Context.SaveChangesAsync();

        var result = await _service.GetTeamStandings(SeasonID);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Has.Length.EqualTo(2));
            Assert.That(result[0].TeamName, Is.EqualTo("Alpha"));
            Assert.That(result[0].Wins, Is.Zero);
            Assert.That(result[0].Losses, Is.Zero);
            Assert.That(result[0].RecordFromSource, Is.False);
        }
    }

    [Test]
    public async Task GetTeamStandings_CountsWinsLossesAndForfeitsFromMatches()
    {
        await SeedSeason();
        var alpha = Team.Seed(seasonID: SeasonID, teamName: "Alpha");
        var beta = Team.Seed(seasonID: SeasonID, teamName: "Beta");
        Context.Teams.AddRange(alpha, beta);
        await Context.SaveChangesAsync();

        // Alpha wins at home, wins away, and loses by forfeiting at home: 2 wins, 1 loss
        var homeWin = SeasonMatch.Seed(SeasonID, alpha.TeamID, beta.TeamID, bestOf: 3).WonBy(SeasonMatchSide.Home);
        var awayWin = SeasonMatch.Seed(SeasonID, beta.TeamID, alpha.TeamID, bestOf: 3).WonBy(SeasonMatchSide.Away);
        var forfeit = SeasonMatch.Seed(SeasonID, alpha.TeamID, beta.TeamID, bestOf: 3).Forfeited(Forfeiter.Home);
        Context.SeasonMatches.AddRange(homeWin, awayWin, forfeit);
        await Context.SaveChangesAsync();

        var result = await _service.GetTeamStandings(SeasonID);

        var alphaRecord = result.Single(r => r.TeamName == "Alpha");
        var betaRecord = result.Single(r => r.TeamName == "Beta");
        using (Assert.EnterMultipleScope())
        {
            Assert.That(alphaRecord.Wins, Is.EqualTo(2));
            Assert.That(alphaRecord.Losses, Is.EqualTo(1));
            Assert.That(betaRecord.Wins, Is.EqualTo(1));
            Assert.That(betaRecord.Losses, Is.EqualTo(2));
        }
    }

    [Test]
    public async Task GetTeamStandings_OrdersByWinsDescendingThenLossesAscending()
    {
        await SeedSeason();
        var a = Team.Seed(seasonID: SeasonID, teamName: "A"); // 2 wins, 0 losses
        var b = Team.Seed(seasonID: SeasonID, teamName: "B"); // 2 wins, 1 loss
        var c = Team.Seed(seasonID: SeasonID, teamName: "C"); // 1 win, 0 losses
        Context.Teams.AddRange(a, b, c);
        await Context.SaveChangesAsync();

        Context.SeasonMatches.AddRange(
            SeasonMatch.Seed(SeasonID, a.TeamID, c.TeamID, bestOf: 1).WonBy(SeasonMatchSide.Home),
            SeasonMatch.Seed(SeasonID, a.TeamID, b.TeamID, bestOf: 1).WonBy(SeasonMatchSide.Home),
            SeasonMatch.Seed(SeasonID, b.TeamID, c.TeamID, bestOf: 1).WonBy(SeasonMatchSide.Home),
            SeasonMatch.Seed(SeasonID, b.TeamID, c.TeamID, bestOf: 1).WonBy(SeasonMatchSide.Home));
        await Context.SaveChangesAsync();

        var result = await _service.GetTeamStandings(SeasonID);

        Assert.That(result.Select(r => r.TeamName), Is.EqualTo(ExpectedStandingsOrder));
    }

    [Test]
    public async Task GetTeamStandings_OnlyReturnsTeamsFromSpecifiedSeason()
    {
        await EnsureSeason(1);
        await EnsureSeason(2);
        Context.Teams.AddRange(
            Team.Seed(seasonID: 1, teamName: "Season1Team"),
            Team.Seed(seasonID: 2, teamName: "Season2Team"));
        await Context.SaveChangesAsync();

        var result = await _service.GetTeamStandings(1);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Has.Length.EqualTo(1));
            Assert.That(result[0].TeamName, Is.EqualTo("Season1Team"));
        }
    }

    [Test]
    public async Task GetTeamStandings_ArchivedRecord_UsesRecordedWinsAndLossesInsteadOfMatches()
    {
        await SeedSeason();
        var team = Team.Seed(seasonID: SeasonID, teamName: "Relentless", recordedWins: 9, recordedLosses: 1);
        var opponent = Team.Seed(seasonID: SeasonID, teamName: "Benchwarmers");
        Context.Teams.AddRange(team, opponent);
        await Context.SaveChangesAsync();
        // Even if a match existed it must not be counted: the archived record wins instead
        Context.SeasonMatches.Add(SeasonMatch.Seed(SeasonID, team.TeamID, opponent.TeamID, bestOf: 1).WonBy(SeasonMatchSide.Away));
        await Context.SaveChangesAsync();

        var result = await _service.GetTeamStandings(SeasonID);

        var record = result.Single(r => r.TeamName == "Relentless");
        using (Assert.EnterMultipleScope())
        {
            Assert.That(record.Wins, Is.EqualTo(9));
            Assert.That(record.Losses, Is.EqualTo(1));
            Assert.That(record.RecordFromSource, Is.True);
        }
    }

    private async Task<Team> ArchivedTeam(string name, int wins, int losses, int? rank, int? finish)
    {
        var team = Team.Seed(seasonID: SeasonID, teamName: name, recordedWins: wins, recordedLosses: losses);
        team.RecordArchivedPlacing(rank, finish);
        Context.Teams.Add(team);
        await Context.SaveChangesAsync();
        return team;
    }

    [Test]
    public async Task GetTeamStandings_TheSheetsRanks_OrderTheTeams_AndEachHasItsFinish()
    {
        await SeedSeason();
        // The sheet ranks a team on its tiebreaker above one with more wins, and one it doesn't rank goes last
        await ArchivedTeam("Monstars", 15, 5, rank: 2, finish: 1);
        await ArchivedTeam("Defiance", 14, 6, rank: 1, finish: 3);
        await ArchivedTeam("Unranked", 16, 4, rank: null, finish: null);

        var result = await _service.GetTeamStandings(SeasonID);

        Assert.That(result.Select(r => (r.TeamName, r.Finish)), Is.EqualTo(SheetOrderWithFinishes));
    }

    [Test]
    public async Task GetTeamStandings_RanksOfSeveralDivisions_KeepTheRecordsOrder()
    {
        await SeedSeason();
        // Each division's table ranks from 1st: the season's order is the records'
        await ArchivedTeam("East Winner", 12, 2, rank: 1, finish: null);
        await ArchivedTeam("West Winner", 13, 1, rank: 1, finish: null);
        await ArchivedTeam("East Second", 8, 6, rank: 2, finish: null);

        var result = await _service.GetTeamStandings(SeasonID);

        Assert.That(result.Select(r => r.TeamName), Is.EqualTo(RecordsOrderOfDivisions));
    }

    [Test]
    public async Task GetTeamStandings_AFewRankedTeams_KeepTheRecordsOrder()
    {
        await SeedSeason();
        // One team of three has the sheet's rank: it doesn't lead the season for it
        await ArchivedTeam("Seeded Fifth", 2, 8, rank: 5, finish: null);
        await ArchivedTeam("Best", 9, 1, rank: null, finish: null);
        await ArchivedTeam("Middle", 5, 5, rank: null, finish: null);

        var result = await _service.GetTeamStandings(SeasonID);

        Assert.That(result.Select(r => r.TeamName), Is.EqualTo(RecordsOrderOfAFewRanked));
    }

    [Test]
    public async Task GetTeamStandings_ATournament_IsInTheOrderItFinished_NotItsSeeds()
    {
        // Respawn's TeamInfo: each team's seed going into the bracket ("Seed #") and where it finished
        Context.Seasons.Add(Season.Seed(seasonName: "Respawn Fall Series 2", seasonID: SeasonID, format: SeasonFormat.Tournament));
        await Context.SaveChangesAsync();
        await ArchivedTeam("Runner-up", 3, 2, rank: 1, finish: 2);
        await ArchivedTeam("Unplaced", 0, 2, rank: 2, finish: null);
        await ArchivedTeam("Champion", 6, 1, rank: 3, finish: 1);

        var result = await _service.GetTeamStandings(SeasonID);

        Assert.That(result.Select(r => r.TeamName), Is.EqualTo(TournamentByFinish));
    }

    [Test]
    public async Task GetRaceAsync_PlacesTheTeamsAfterEachWeekOfTheRegularSeason()
    {
        await SeedSeason();
        var start = Context.Seasons.Local.Single().SeasonStart;
        var alpha = Team.Seed(seasonID: SeasonID, teamName: "Alpha");
        var beta = Team.Seed(seasonID: SeasonID, teamName: "Beta");
        var gamma = Team.Seed(seasonID: SeasonID, teamName: "Gamma");
        Context.Teams.AddRange(alpha, beta, gamma);
        await Context.SaveChangesAsync();

        // Week 1: Beta beats Alpha. Week 3: Alpha beats Gamma, Gamma forfeits to Alpha. An undecided match in week 2 and one
        // without a time count for nothing
        Context.SeasonMatches.AddRange(
            SeasonMatch.Seed(SeasonID, alpha.TeamID, beta.TeamID, scheduledTime: start.AddDays(2)).WonBy(SeasonMatchSide.Away),
            SeasonMatch.Seed(SeasonID, alpha.TeamID, gamma.TeamID, scheduledTime: start.AddDays(15)).WonBy(SeasonMatchSide.Home),
            SeasonMatch.Seed(SeasonID, gamma.TeamID, alpha.TeamID, scheduledTime: start.AddDays(16)).Forfeited(Forfeiter.Home),
            SeasonMatch.Seed(SeasonID, beta.TeamID, gamma.TeamID, scheduledTime: start.AddDays(9)),
            SeasonMatch.Seed(SeasonID, beta.TeamID, gamma.TeamID).WonBy(SeasonMatchSide.Home));
        await Context.SaveChangesAsync();

        var race = await _service.GetRaceAsync(SeasonID);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(race.Weeks, Is.EqualTo(WeeksOneAndThree));
            Assert.That(race.Teams.Select(t => (t.TeamName, string.Join(",", t.Places), string.Join(",", t.Wins))), Is.EqualTo(new[]
            {
                // After week 1 Gamma (0-0) is above Alpha (0-1); after week 3 Alpha (2-1) leads
                ("Alpha", "3,1", "0,2"),
                ("Beta", "1,2", "1,1"),
                ("Gamma", "2,3", "0,0"),
            }));
        }
    }

    [Test]
    public async Task GetRaceAsync_IsEmpty_ForASeasonWithoutDecidedMatches_OrNoSuchSeason()
    {
        await SeedSeason();
        Context.Teams.Add(Team.Seed(seasonID: SeasonID, teamName: "Alone"));
        await Context.SaveChangesAsync();

        var race = await _service.GetRaceAsync(SeasonID);
        var none = await _service.GetRaceAsync(99);

        using (Assert.EnterMultipleScope())
        {
            Assert.That((race.Weeks, race.Teams), Is.EqualTo((new List<int>(), new List<StandingsRaceTeamDto>())));
            Assert.That(none.Teams, Is.Empty);
        }
    }
}
