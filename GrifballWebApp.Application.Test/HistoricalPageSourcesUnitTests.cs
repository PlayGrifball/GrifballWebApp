using GrifballWebApp.Application.Historical;
using GrifballWebApp.Application.Seasons;
using GrifballWebApp.Application.Test.TestDoubles;
using GrifballWebApp.Domain.Archive;
using GrifballWebApp.Domain.Halo;
using GrifballWebApp.Domain.LateLeague;
using GrifballWebApp.Domain.League;
using GrifballWebApp.Domain.Players;
using GrifballWebApp.Domain.Shared;

namespace GrifballWebApp.Application.Test;

/// <summary>HistoricalProvenanceService.ForPage: the sheets and cells behind each page, as everyone sees them. Against the
/// fake SQLite context.</summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
internal sealed class HistoricalPageSourcesUnitTests : ApplicationDbContextTests
{
    private static readonly DateTime At = new(2026, 11, 28, 12, 0, 0, DateTimeKind.Utc);
    private static readonly Guid Run = Guid.Parse("0b4a7c1e-91f3-4d6a-8e25-5c3f0d2a7b19");
    private static readonly Guid HaloMatch = Guid.Parse("7d1f0a52-3b7e-4a43-9a6f-1c2d3e4f5a6b");

    private static readonly string[] SeasonEntities = ["Season", "Team", "TeamPlayer", "SeasonMatch", "PlayerSeasonStat", "RecordedGame"];
    private static readonly string[] TeamEntities = ["Team", "TeamPlayer", "SeasonMatch", "PlayerSeasonStat"];
    private static readonly string[] SeasonMatchEntities = ["SeasonMatch", "RecordedGame", "RecordedGameParticipant", "Match"];
    private static readonly string[] MatchEntities = ["Match"];
    private static readonly string[] UserEntities = ["User", "TeamPlayer", "PlayerSeasonStat", "RecordedGameParticipant"];
    private static readonly string[] HiddenUserEntities = ["User"];
    private static readonly string[] MiddleEntities = ["Team", "TeamPlayer"];
    private static readonly string[] MatchmakingEntities = ["MatchmakingSeason"];

    private HistoricalProvenanceService _service = null!;

    [SetUp]
    public void SetUp() => _service = new HistoricalProvenanceService(Context, new SeasonVisibility(Context));

    private void Row(string entity, object key, HistoricalProvenanceKind kind = HistoricalProvenanceKind.Created, string? detail = null)
        => Context.HistoricalProvenance.Add(HistoricalProvenance.Record(entity, key.ToString()!, kind, Run, At, "wl23", "Stats", "A5:K5", "text", detail, 3, 4));

    private sealed record Seeded(Season Season, Team Team, TeamPlayer Player, PlayerSeasonStat Stat, SeasonMatch Match,
        RecordedGame Game, User User);

    /// <summary>A season with a team, its player's stat row and a series of one recorded game and one Halo match, each with a
    /// provenance row.</summary>
    private async Task<Seeded> SeedSeason(bool announced = true)
    {
        var season = Season.Seed(seasonName: "Winter League");
        if (!announced)
            season.WithDates(seasonStart: DateTime.UtcNow.AddYears(1), seasonEnd: DateTime.UtcNow.AddYears(2));
        var user = User.Seed(userName: "player");
        var team = Team.Seed(teamName: "Hammers", season: season);
        var player = TeamPlayer.Seed(team: team, user: user);
        var stat = PlayerSeasonStat.Seed(new StatSheetTotals { Gamertag = "Player" }, gameVersionID: 1, season: season, user: user, team: team);
        Context.AddRange(season, user, team, player, stat);
        await Context.SaveChangesAsync();

        var game = RecordedGame.Seed("wl23/2", seasonID: season.SeasonID);
        var line = game.SeedPlayer(new RecordedPlayerLine(user.Id, null, "Player", 1, 2, 3));
        var match = SeasonMatch.Seed(season, team, null);
        match.AddGame(game, 1);
        match.AddGame(Domain.Halo.Match.Seed(HaloMatch), 2);
        Context.Add(match);
        await Context.SaveChangesAsync();

        Row("Season", season.SeasonID);
        Row("Team", team.TeamID);
        Row("TeamPlayer", player.TeamPlayerID);
        Row("PlayerSeasonStat", stat.PlayerSeasonStatID);
        Row("SeasonMatch", match.SeasonMatchID);
        Row("RecordedGame", game.RecordedGameID);
        Row("RecordedGameParticipant", line.RecordedGameParticipantID);
        Row("Match", HaloMatch);
        Row("User", user.Id);
        // Another page's rows, which no page of this season lists
        Row("Season", season.SeasonID + 100);
        Row("Team", team.TeamID + 100);
        await Context.SaveChangesAsync();
        return new Seeded(season, team, player, stat, match, game, user);
    }

    private async Task<List<string>> Entities(SourcePage page, object key, SeasonViewer viewer = SeasonViewer.Public)
        => (await _service.ForPage(page, key.ToString()!, viewer, 0, 100, CancellationToken.None))!.Rows.Select(r => r.Entity).ToList();

    [Test]
    public async Task ForPage_EachPage_ListsItsOwnRowsFirst_ThenWhatItShows()
    {
        var seeded = await SeedSeason();

        var season = await Entities(SourcePage.Season, seeded.Season.SeasonID);
        var team = await Entities(SourcePage.Team, seeded.Team.TeamID);
        var match = await Entities(SourcePage.SeasonMatch, seeded.Match.SeasonMatchID);
        var halo = await Entities(SourcePage.Match, HaloMatch);
        var user = await Entities(SourcePage.User, seeded.User.Id);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(season, Is.EqualTo(SeasonEntities));
            Assert.That(team, Is.EqualTo(TeamEntities));
            Assert.That(match, Is.EqualTo(SeasonMatchEntities));
            Assert.That(halo, Is.EqualTo(MatchEntities));
            Assert.That(user, Is.EqualTo(UserEntities));
        }
    }

    [Test]
    public async Task ForPage_ASeasonNotAnnounced_IsStaffsAlone()
    {
        var seeded = await SeedSeason(announced: false);

        var season = await _service.ForPage(SourcePage.Season, seeded.Season.SeasonID.ToString(), SeasonViewer.Public, 0, 100, CancellationToken.None);
        var team = await _service.ForPage(SourcePage.Team, seeded.Team.TeamID.ToString(), SeasonViewer.Public, 0, 100, CancellationToken.None);
        var match = await _service.ForPage(SourcePage.SeasonMatch, seeded.Match.SeasonMatchID.ToString(), SeasonViewer.Public, 0, 100, CancellationToken.None);
        var halo = await _service.ForPage(SourcePage.Match, HaloMatch.ToString(), SeasonViewer.Public, 0, 100, CancellationToken.None);
        var user = await Entities(SourcePage.User, seeded.User.Id);
        var staff = await Entities(SourcePage.Season, seeded.Season.SeasonID, SeasonViewer.Staff);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(season, Is.Null);
            Assert.That(team, Is.Null);
            Assert.That(match, Is.Null);
            Assert.That(halo, Is.Null);
            Assert.That(user, Is.EqualTo(HiddenUserEntities), "nothing of the season on the player's page");
            Assert.That(staff, Does.Contain("Season"));
        }
    }

    [Test]
    public async Task ForPage_APageAtATime_AcrossEntities_WithTheTotal()
    {
        var seeded = await SeedSeason();
        var key = seeded.Season.SeasonID.ToString();

        var counted = await _service.ForPage(SourcePage.Season, key, SeasonViewer.Public, 0, 0, CancellationToken.None);
        var middle = await _service.ForPage(SourcePage.Season, key, SeasonViewer.Public, 1, 2, CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That((counted!.Total, counted.Rows.Count), Is.EqualTo((6, 0)));
            Assert.That(middle!.Total, Is.EqualTo(6));
            Assert.That(middle.Rows.Select(r => r.Entity), Is.EqualTo(MiddleEntities));
        }
    }

    [Test]
    public async Task ForPage_AChange_IsListedWithoutItsDetail_WhichCanNameALogin()
    {
        var user = User.Seed(userName: "secretlogin");
        Context.Add(user);
        await Context.SaveChangesAsync();
        Row("User", user.Id, detail: "Placeholder for Player");
        Row("User", user.Id, HistoricalProvenanceKind.Changed, "merged in: the players list gives secretlogin's Discord ID");
        await Context.SaveChangesAsync();

        var sources = await _service.ForPage(SourcePage.User, user.Id.ToString(), SeasonViewer.Public, 0, 100, CancellationToken.None);

        Assert.That(sources!.Rows.Select(r => (r.Kind, r.Detail)), Is.EqualTo(new[]
        {
            (HistoricalProvenanceKind.Created, (string?)"Placeholder for Player"),
            (HistoricalProvenanceKind.Changed, null),
        }));
    }

    [Test]
    public async Task ForPage_AMatchmakingSeason_ListsItsRows()
    {
        var season = MatchmakingSeason.Seed("Late League");
        Context.Add(season);
        await Context.SaveChangesAsync();
        Row("MatchmakingSeason", season.MatchmakingSeasonID);
        await Context.SaveChangesAsync();

        Assert.That(await Entities(SourcePage.MatchmakingSeason, season.MatchmakingSeasonID), Is.EqualTo(MatchmakingEntities));
    }

    [TestCase(SourcePage.Season, "999")]
    [TestCase(SourcePage.MatchmakingSeason, "999")]
    [TestCase(SourcePage.Season, "abc")]
    [TestCase(SourcePage.Match, "999")]
    public async Task ForPage_NoSuchPage_IsNull(SourcePage page, string key)
        => Assert.That(await _service.ForPage(page, key, SeasonViewer.Public, 0, 100, CancellationToken.None), Is.Null);
}
