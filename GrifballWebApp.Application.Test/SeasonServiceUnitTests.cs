using GrifballWebApp.Application.Seasons;
using GrifballWebApp.Application.Stats;
using GrifballWebApp.Application.Test.TestDoubles;
using GrifballWebApp.Domain.League;
using GrifballWebApp.Domain.Players;
using Microsoft.Extensions.Time.Testing;

namespace GrifballWebApp.Application.Test;

[TestFixture]
internal sealed class SeasonServiceUnitTests : ApplicationDbContextTests
{
    private static readonly DateTime Now = new(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc);
    private FakeTimeProvider _time = null!;
    private SeasonService _service = null!;

    [SetUp]
    public void SetUp()
    {
        _time = new FakeTimeProvider(Now);
        var stats = new SeasonStatsService(Context, _time);
        _service = new SeasonService(Context, stats, new GrifballWebApp.Application.Seasons.SeasonVisibility(Context, _time), _time);
    }

    [Test]
    public async Task GetCurrentSeasonID_NoneRunning_ReturnsZero()
    {
        var id = await _service.GetCurrentSeasonID();

        Assert.That(id, Is.Zero);
    }

    [Test]
    public async Task GetCurrentSeasonID_SeasonRunning_ReturnsItsID()
    {
        var season = Season.Seed(seasonName: "Current", seasonID: 1);
        season.Schedule(Now.AddDays(-30), Now.AddDays(-20), Now.AddDays(-10), Now.AddDays(-5), Now.AddDays(30));
        Context.Seasons.Add(season);
        await Context.SaveChangesAsync();

        var id = await _service.GetCurrentSeasonID();

        Assert.That(id, Is.EqualTo(1));
    }

    [Test]
    public async Task GetSeasonName_Found_ReturnsName()
    {
        Context.Seasons.Add(Season.Seed(seasonName: "Winter Cup", seasonID: 1));
        await Context.SaveChangesAsync();

        var name = await _service.GetSeasonName(1);

        Assert.That(name, Is.EqualTo("Winter Cup"));
    }

    [Test]
    public async Task GetSeasonName_NotFound_ReturnsNull()
    {
        var name = await _service.GetSeasonName(999);

        Assert.That(name, Is.Null);
    }

    [Test]
    public async Task GetSeasonSummary_NoSuchSeason_ReturnsNull()
    {
        var summary = await _service.GetSeasonSummary(999);

        Assert.That(summary, Is.Null);
    }

    [Test]
    public async Task GetSeasonSummary_EmptySeason_ReturnsZeroCounts()
    {
        Context.Seasons.Add(Season.Seed(seasonName: "S1", seasonID: 1));
        await Context.SaveChangesAsync();

        var summary = await _service.GetSeasonSummary(1);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(summary!.TeamCount, Is.Zero);
            Assert.That(summary.SignupCount, Is.Zero);
            Assert.That(summary.MatchCount, Is.Zero);
            Assert.That(summary.BracketMatchCount, Is.Zero);
            Assert.That(summary.PlayerStatCount, Is.Zero);
            Assert.That(summary.Champions, Is.Empty);
        }
    }

    [Test]
    public async Task GetSeasonSummary_CountsTeamsSignupsAndMatches()
    {
        Context.Seasons.Add(Season.Seed(seasonName: "S1", seasonID: 1));
        var home = Team.Seed(teamName: "Home", seasonID: 1, teamID: 10);
        var away = Team.Seed(teamName: "Away", seasonID: 1, teamID: 20);
        Context.Teams.AddRange(home, away);
        Context.Users.Add(User.Seed(userName: "signer", id: 1));
        Context.Add(SeasonSignup.Seed(1, 1));
        Context.SeasonMatches.Add(SeasonMatch.Between(1, 10, 20, bestOf: 3));
        await Context.SaveChangesAsync();

        var summary = await _service.GetSeasonSummary(1);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(summary!.TeamCount, Is.EqualTo(2));
            Assert.That(summary.SignupCount, Is.EqualTo(1));
            Assert.That(summary.MatchCount, Is.EqualTo(1));
            Assert.That(summary.BracketMatchCount, Is.Zero);
        }
    }

    [Test]
    public async Task GetSeasonSummary_CountsTheBracketMatchesWithATime_ButNoBye()
    {
        Context.Seasons.Add(Season.Seed(seasonName: "S1", seasonID: 1));
        Context.Teams.Add(Team.Seed(teamName: "Home", seasonID: 1, teamID: 10));
        var time = new DateTime(2026, 3, 2, 1, 0, 0, DateTimeKind.Utc);
        SeasonMatch Slot(int number, DateTime? at) => SeasonMatch.Seed(1, 10, null, bestOf: 3, scheduledTime: at,
            bracketMatch: MatchBracketInfo.Seeded(Bracket.Winner, roundNumber: 1, matchNumber: number, homeSeed: number * 2 - 1, awaySeed: number * 2));
        var bye = Slot(3, time);
        bye.PlaceBye(SeasonMatchSide.Away);
        Context.SeasonMatches.AddRange(Slot(1, time), Slot(2, null), bye);
        await Context.SaveChangesAsync();

        var summary = await _service.GetSeasonSummary(1);

        Assert.That((summary!.MatchCount, summary.BracketMatchCount, summary.ScheduledBracketMatchCount), Is.EqualTo((0, 3, 1)));
    }

    [Test]
    public async Task GetSeasonSummary_GivesTheSeasonsAwards_EachWithItsWinners_InTheSourcesOrder()
    {
        var season = Season.Seed(seasonName: "S1", seasonID: 1, historicalSourceID: "wb/Stats");
        var team = Team.Seed(teamName: "Ram Ranch", seasonID: 1, teamID: 10);
        Context.Seasons.Add(season);
        Context.Teams.Add(team);
        Context.Users.AddRange(User.Seed(userName: "luxe", id: 1), User.Seed(userName: "mav", id: 2), User.Seed(userName: "novice", id: 3));
        await Context.SaveChangesAsync();
        season.RecordArchivedAwards(
        [
            new SeasonAwardWinner("MVP", "yLuxe", 1, null),
            new SeasonAwardWinner("Best Duo", "Mavbrid", 2, team),
            new SeasonAwardWinner("Team Most Goals", "Ram Ranch", null, team, "9"),
            new SeasonAwardWinner("Best Duo", "MysticalNovice", 3, null),
        ]);
        await Context.SaveChangesAsync();

        var summary = await _service.GetSeasonSummary(1);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(summary!.Awards.Select(a => a.Name), Is.EqualTo(AwardsInOrder), "By where each award is first listed");
            Assert.That(summary.Awards[1].Winners.Select(w => (w.UserID, w.TeamID, w.Name, w.TeamName, w.Value)), Is.EqualTo(new (int?, int?, string, string?, string?)[]
            {
                (2, 10, "Mavbrid", "Ram Ranch", null), (3, null, "MysticalNovice", null, null),
            }));
            Assert.That(summary.Awards[2].Winners.Single().UserID, Is.Null, "A team's award");
            Assert.That(summary.Awards[2].Winners.Single().Value, Is.EqualTo("9"));
        }
    }

    private static readonly string[] AwardsInOrder = ["MVP", "Best Duo", "Team Most Goals"];

    [Test]
    public async Task GetSeasonTeams_NoSuchSeason_ReturnsNull()
    {
        var teams = await _service.GetSeasonTeams(999);

        Assert.That(teams, Is.Null);
    }

    // GetSeasonTeams' non-null path isn't covered here: its team projection (AsSplitQuery, with Players and Titles
    // each a nested collection) needs APPLY on SQLite ("Translating this query requires the SQL APPLY operation,
    // which is not supported on SQLite"), which only Infrastructure's DbContextOptionsBuilder provides
    // (ReplaceService<IQueryTranslationPostprocessorFactory, SqliteQueryTranslationPostprocessorFactory>, in
    // DatabaseProviderExtensions.UseGrifballDatabase) - see UserManagementServiceUnitTests' GetUsers/GetUser note
    // for the same gap. GrifballWebApp.Integration.Test covers GetSeasonTeams against the real providers.

    [Test]
    public async Task GetSeasons_FiltersByEnded()
    {
        var ended = Season.Seed(seasonName: "Ended", seasonID: 1);
        ended.Schedule(Now.AddDays(-60), Now.AddDays(-50), Now.AddDays(-40), Now.AddDays(-30), Now.AddDays(-10));
        var current = Season.Seed(seasonName: "Current", seasonID: 2);
        current.Schedule(Now.AddDays(-30), Now.AddDays(-20), Now.AddDays(-10), Now.AddDays(-5), Now.AddDays(30));
        Context.Seasons.AddRange(ended, current);
        await Context.SaveChangesAsync();

        var result = await _service.GetSeasons(new SeasonListFilter { Ended = true });

        Assert.That(result.Results.Select(s => s.SeasonID), Is.EqualTo(OnlyEndedSeason));
    }

    private static readonly int[] OnlyEndedSeason = [1];

    [Test]
    public async Task GetSeasonPlayerStats_NoGamesOrStats_ReturnsEmpty()
    {
        Context.Seasons.Add(Season.Seed(seasonName: "S1", seasonID: 1));
        await Context.SaveChangesAsync();

        var stats = await _service.GetSeasonPlayerStats(1);

        Assert.That(stats, Is.Empty);
    }
}
