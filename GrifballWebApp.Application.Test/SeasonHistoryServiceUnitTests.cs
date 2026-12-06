using GrifballWebApp.Application.Seasons;
using GrifballWebApp.Application.Test.TestDoubles;
using GrifballWebApp.Domain.League;
using GrifballWebApp.Domain.Players;
using GrifballWebApp.Domain.Shared;
using Microsoft.Extensions.Time.Testing;

namespace GrifballWebApp.Application.Test;

/// <summary>SeasonHistoryService against the fake IApplicationDbContext: the seasons a viewer may see with their sizes, and
/// the season before a season with its signups.</summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
internal sealed class SeasonHistoryServiceUnitTests : ApplicationDbContextTests
{
    private static readonly DateTime Now = new(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc);
    private FakeTimeProvider _time = null!;
    private SeasonHistoryService _service = null!;

    [SetUp]
    public async Task SetUp()
    {
        _time = new FakeTimeProvider(Now);
        _service = new SeasonHistoryService(Context, new SeasonVisibility(Context, _time));
        Context.Users.AddRange(Enumerable.Range(1, 5).Select(i => User.Seed(userName: $"u{i}", id: i)));
        await Context.SaveChangesAsync();
    }

    /// <summary>A season of the default league starting <paramref name="startsInDays"/> from now, announced or not.</summary>
    private async Task<Season> AddSeason(int id, int startsInDays, bool announced = true, int leagueID = League.DefaultLeagueID)
    {
        var start = Now.AddDays(startsInDays);
        var season = Season.Seed(seasonName: $"Season {id}", seasonID: id, leagueID: leagueID);
        season.Schedule(start.AddDays(-30), start.AddDays(-20), start.AddDays(-10), start, start.AddDays(30));
        season.AnnounceAt(announced ? start.AddDays(-30) : null);
        Context.Seasons.Add(season);
        await Context.SaveChangesAsync();
        return season;
    }

    [Test]
    public async Task GetAsync_GivesTheSeasonsOldestFirst_WithTheirTeamsAndPlayers_HidingUnannouncedOnesFromThePublic()
    {
        var later = await AddSeason(2, startsInDays: -10);
        var earlier = await AddSeason(1, startsInDays: -100);
        await AddSeason(3, startsInDays: 60, announced: false);
        var team = Team.Seed("Reds", seasonID: later.SeasonID, teamID: 10);
        Context.Teams.AddRange(team, Team.Seed("Blues", seasonID: later.SeasonID, teamID: 11));
        await Context.SaveChangesAsync();
        Context.AddRange(TeamPlayer.Seed(teamID: 10, userID: 1), TeamPlayer.Seed(teamID: 10, userID: 2));
        // The earlier season has stat rows but no rosters (an archive season): 3 players
        foreach (var user in new[] { 3, 4, 5 })
            Context.Add(PlayerSeasonStat.Seed(new StatSheetTotals { Gamertag = $"P{user}", GamesPlayed = 1 }, seasonID: earlier.SeasonID, userID: user));
        await Context.SaveChangesAsync();

        var shown = await _service.GetAsync(SeasonViewer.Public);
        var staff = await _service.GetAsync(SeasonViewer.Staff);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(shown.Select(s => (s.SeasonID, s.Teams, s.Players)), Is.EqualTo(new[] { (1, 0, 3), (2, 2, 2) }));
            Assert.That(shown[1].Start, Is.EqualTo(Now.AddDays(-10)));
            Assert.That(staff.Select(s => s.SeasonID), Is.EqualTo(new[] { 1, 2, 3 }));
        }
    }

    [Test]
    public async Task GetPreviousSignupsAsync_GivesTheLeaguesLastSeasonBeforeIt_ThatHadSignups()
    {
        var oldest = await AddSeason(1, startsInDays: -200);
        await AddSeason(2, startsInDays: -100);
        var current = await AddSeason(3, startsInDays: 10);
        Context.AddRange(
            SeasonSignup.Seed(oldest.SeasonID, 2, Now.AddDays(-230)),
            SeasonSignup.Seed(oldest.SeasonID, 1, Now.AddDays(-240)));
        await Context.SaveChangesAsync();

        var previous = await _service.GetPreviousSignupsAsync(current.SeasonID, SeasonViewer.Public);

        Assert.That(previous, Is.Not.Null);
        using (Assert.EnterMultipleScope())
        {
            // Season 2 had no signups: season 1 is the one to compare with
            Assert.That((previous!.SeasonID, previous.SeasonName), Is.EqualTo((1, "Season 1")));
            Assert.That(previous.Timestamps, Is.EqualTo(new[] { Now.AddDays(-240), Now.AddDays(-230) }));
        }
    }

    [Test]
    public async Task GetPreviousSignupsAsync_IsNull_WithoutAnEarlierSeason_OrForASeasonTheViewerMayNotSee()
    {
        var first = await AddSeason(1, startsInDays: -10);
        var hidden = await AddSeason(2, startsInDays: 60, announced: false);
        Context.Add(SeasonSignup.Seed(first.SeasonID, 1, Now.AddDays(-30)));
        await Context.SaveChangesAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(await _service.GetPreviousSignupsAsync(first.SeasonID, SeasonViewer.Public), Is.Null);
            Assert.That(await _service.GetPreviousSignupsAsync(hidden.SeasonID, SeasonViewer.Public), Is.Null);
            Assert.That(await _service.GetPreviousSignupsAsync(hidden.SeasonID, SeasonViewer.Staff), Is.Not.Null);
        }
    }
}
