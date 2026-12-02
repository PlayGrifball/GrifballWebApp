using GrifballWebApp.Application.LateLeague;
using GrifballWebApp.Application.Test.TestDoubles;
using GrifballWebApp.Domain.Archive;
using GrifballWebApp.Domain.Halo;
using GrifballWebApp.Domain.LateLeague;
using GrifballWebApp.Domain.Players;
using GrifballWebApp.Domain.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace GrifballWebApp.Application.Test;

/// <summary>
/// Late League events against the fake IApplicationDbContext (SQLite): the list by phase, the staff's changes, and the standings
/// each metric gives over the queue's games in the window: reported games with a box score, games decided by vote with none, the
/// window's edges, and what is left out (a game still being played or called off, an archive season's).
/// </summary>
[TestFixture]
internal sealed class LateLeagueEventServiceTests : ApplicationDbContextTests
{
    private static readonly DateTime Start = new(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime End = Start.AddDays(7);
    private static readonly string[] Names = ["Alice", "Bob", "Cara", "Dan"];
    private static readonly string[] AliceAndBob = ["Alice", "Bob"];
    private static readonly string[] JustNow = ["Now"];
    private static readonly string[] SoonThenLater = ["Soon", "Later"];
    private static readonly string[] OldThenOlder = ["Old", "Older"];
    private static readonly string[] JustCurrent = ["Current"];
    private static readonly string[] WinterThenAutumn = ["Winter Wins", "Autumn Kills"];
    private static readonly string[] JustWinter = ["Winter Wins"];
    private static readonly string[] MedalNames = ["Killing Spree", "Pancake"];
    private const long Spree = 1;
    private const long Pancake = 2;

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(Start.AddDays(3)));
    private LateLeagueEventService _service = null!;

    private sealed record Line(int User, int Kills = 0, int Deaths = 0, int Goals = 0, int Stops = 0, MedalCount[]? Medals = null);

    [SetUp]
    public async Task SetUp()
    {
        _service = new LateLeagueEventService(Context, _time);
        for (var i = 1; i <= Names.Length; i++)
        {
            var xbox = XboxUser.FromXbox(i * 10, Names[i - 1]);
            Context.XboxUsers.Add(xbox);
            Context.Users.Add(User.Seed(userName: Names[i - 1].ToLowerInvariant(), xboxUser: xbox, id: i));
        }
        Context.MedalTypes.Add(MedalType.Imported(1, "Spree"));
        Context.MedalDifficulties.Add(MedalDifficulty.Imported(1, "Normal"));
        Context.Medals.AddRange(
            Medal.Imported(Spree, "Killing Spree", "5 kills in a row", spriteIndex: 0, sortingWeight: 0, medalDifficultyID: 1, medalTypeID: 1, personalScore: 0),
            Medal.Imported(Pancake, "Pancake", "From above", spriteIndex: 0, sortingWeight: 0, medalDifficultyID: 1, medalTypeID: 1, personalScore: 0));
        await Context.SaveChangesAsync();
    }

    private static SaveLateLeagueEventRequest Request(LateLeagueEventMetric metric = LateLeagueEventMetric.Wins, int minGames = 0, long? medalID = null,
        DateTime? start = null, DateTime? end = null, string name = "Winter") => new()
    {
        Name = name,
        StartsAt = start ?? Start,
        EndsAt = end ?? End,
        Metric = metric,
        MinGames = minGames,
        MedalID = medalID,
    };

    /// <summary>A queue game reported with the Halo match it was: the first line's players won, the second's lost.</summary>
    private async Task<MatchedMatch> Game(DateTime startedAt, Line[] winners, Line[] losers)
    {
        var halo = Match.Seed(Guid.NewGuid(), startTime: startedAt, endTime: startedAt.AddMinutes(10), duration: TimeSpan.FromMinutes(10));
        halo.AddTeam(0, 5, Outcomes.Won);
        halo.AddTeam(1, 3, Outcomes.Lost);
        var decoded = new Dictionary<MatchParticipant, DecodedScore>();
        foreach (var (team, lines) in new[] { (0, winners), (1, losers) })
        {
            foreach (var line in lines)
            {
                var player = halo.AddParticipant(team, line.User * 10L, new MatchParticipantStats { Kills = line.Kills, Deaths = line.Deaths }, line.Medals);
                decoded[player] = new DecodedScore(line.Goals, CarrierKills: line.Stops);
            }
        }
        halo.Decode(CustomScoreLayout.B, decoded);
        Context.Matches.Add(halo);
        var match = MatchedMatch.Start(winners.Select(l => l.User), losers.Select(l => l.User), startedAt);
        match.Report(halo.MatchID);
        Context.MatchedMatches.Add(match);
        await Context.SaveChangesAsync();
        return match;
    }

    private async Task<MatchedMatch> VoteGame(DateTime startedAt, int[] home, int[] away, MatchedSide winner)
    {
        var match = MatchedMatch.Start(home, away, startedAt);
        match.DecideByVote(winner);
        Context.MatchedMatches.Add(match);
        await Context.SaveChangesAsync();
        return match;
    }

    private static Line[] Of(params int[] users) => [.. users.Select(u => new Line(u))];

    private async Task<LateLeagueEventDetailDto> Standings(SaveLateLeagueEventRequest request)
    {
        var created = await _service.CreateAsync(request);
        return (await _service.GetAsync(created.LateLeagueEventID))!;
    }

    private static (string Name, int Rank, decimal Value) S(string name, int rank, decimal value) => (name, rank, value);

    private static IEnumerable<(string Name, int Rank, decimal Value)> Shown(LateLeagueEventDetailDto detail)
        => detail.Standings.Select(s => (s.Gamertag, s.Rank ?? 0, s.Value));

    /// <summary>Two games with a box score each: Alice 2 wins, Bob and Cara 1, Dan none.</summary>
    private async Task SeedBoxScores()
    {
        await Game(Start.AddHours(1),
            [new Line(1, Kills: 10, Deaths: 2, Goals: 3, Stops: 4), new Line(2, Kills: 5, Deaths: 5, Goals: 1)],
            [new Line(3, Kills: 8, Deaths: 4, Goals: 2, Stops: 1), new Line(4, Kills: 2, Deaths: 10)]);
        await Game(Start.AddHours(2),
            [new Line(3, Kills: 5, Deaths: 3, Goals: 2, Stops: 2), new Line(1, Kills: 4, Deaths: 4, Goals: 1)],
            [new Line(2, Kills: 3, Deaths: 6, Stops: 1), new Line(4, Kills: 1, Deaths: 8)]);
    }

    private static IEnumerable<TestCaseData> MetricCases()
    {
        yield return new TestCaseData(LateLeagueEventMetric.Wins, 0,
            new[] { S("Alice", 1, 2), S("Bob", 2, 1), S("Cara", 2, 1), S("Dan", 4, 0) }).SetName("Wins: ties share a rank, the next skips them");
        yield return new TestCaseData(LateLeagueEventMetric.WinPercent, 1,
            new[] { S("Alice", 1, 100m), S("Bob", 2, 50m), S("Cara", 2, 50m), S("Dan", 4, 0m) }).SetName("Win percent");
        yield return new TestCaseData(LateLeagueEventMetric.Goals, 0,
            new[] { S("Alice", 1, 4), S("Cara", 1, 4), S("Bob", 3, 1), S("Dan", 4, 0) }).SetName("Goals");
        yield return new TestCaseData(LateLeagueEventMetric.Kills, 0,
            new[] { S("Alice", 1, 14), S("Cara", 2, 13), S("Bob", 3, 8), S("Dan", 4, 3) }).SetName("Kills");
        yield return new TestCaseData(LateLeagueEventMetric.CarrierKills, 0,
            new[] { S("Alice", 1, 4), S("Cara", 2, 3), S("Bob", 3, 1), S("Dan", 4, 0) }).SetName("Stops");
        yield return new TestCaseData(LateLeagueEventMetric.KdRatio, 0,
            new[] { S("Alice", 1, 2.33m), S("Cara", 2, 1.86m), S("Bob", 3, 0.73m), S("Dan", 4, 0.17m) }).SetName("K/D");
    }

    [TestCaseSource(nameof(MetricCases))]
    public async Task Standings_RankByTheMetric_OverTheGamesInTheWindow(LateLeagueEventMetric metric, int minGames, (string Name, int Rank, decimal Value)[] expected)
    {
        await SeedBoxScores();

        var detail = await Standings(Request(metric, minGames));

        Assert.That(Shown(detail), Is.EqualTo(expected));
    }

    [Test]
    public async Task Standings_LineHasGamesWinsAndLosses()
    {
        await SeedBoxScores();

        var detail = await Standings(Request());

        var bob = detail.Standings.Single(s => s.Gamertag == "Bob");
        Assert.That((bob.UserID, bob.Games, bob.Wins, bob.Losses), Is.EqualTo((2, 2, 1, 1)));
    }

    [Test]
    public async Task Standings_OnlyGamesStartedFromTheStartUpToTheEndCount()
    {
        await Game(Start.AddSeconds(-1), Of(1), Of(2));
        await Game(Start, Of(1), Of(2));
        await Game(End.AddSeconds(-1), Of(1), Of(2));
        await Game(End, Of(1), Of(2));

        var detail = await Standings(Request());

        Assert.That(Shown(detail), Is.EqualTo(new[] { S("Alice", 1, 2), S("Bob", 2, 0) }), "Two games: the start's and the one a second before the end");
    }

    [Test]
    public async Task Standings_LeaveOutGamesStillBeingPlayedCalledOffOrOfAnArchiveSeason()
    {
        await Game(Start.AddHours(1), Of(1), Of(2));
        Context.MatchedMatches.Add(MatchedMatch.Start([3], [4], Start.AddHours(2)));
        var calledOff = MatchedMatch.Start([3], [4], Start.AddHours(3));
        calledOff.Cancel();
        Context.MatchedMatches.Add(calledOff);
        var season = MatchmakingSeason.Seed("Old season", Start.AddYears(-5), Start.AddYears(-4));
        Context.MatchmakingSeasons.Add(season);
        await Context.SaveChangesAsync();
        var archive = RecordedGame.Seed("old/1", gameVersionID: 1);
        var home = archive.SeedSide(0, outcome: Outcomes.Won);
        archive.SeedPlayer(new RecordedPlayerLine(3, 0, "Cara", 10, 4, 2), home);
        Context.MatchedMatches.Add(MatchedMatch.Archive(archive, season.MatchmakingSeasonID, Start.AddHours(4)));
        await Context.SaveChangesAsync();

        var detail = await Standings(Request());

        Assert.That(Shown(detail).Select(s => s.Name), Is.EqualTo(AliceAndBob));
    }

    [Test]
    public async Task Standings_PlayersBelowTheMinimumGamesAreUnrankedAfterTheRanked()
    {
        await Game(Start.AddHours(1), [new Line(1, Goals: 1), new Line(2, Goals: 2)], [new Line(3), new Line(4, Goals: 9)]);
        await Game(Start.AddHours(2), [new Line(1, Goals: 1), new Line(3)], [new Line(2, Goals: 2)]);

        var detail = await Standings(Request(LateLeagueEventMetric.Goals, minGames: 2));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(detail.Standings.Select(s => (s.Gamertag, s.Rank)), Is.EqualTo(new[] { ("Bob", (int?)1), ("Alice", 2), ("Cara", 3), ("Dan", null) }));
            Assert.That(detail.Standings[^1].Value, Is.EqualTo(9m), "Dan's goals are shown though he is not ranked");
        }
    }

    [Test]
    public async Task Standings_AGameDecidedByVoteCountsAsAGameAWinOrALossOnly()
    {
        await Game(Start.AddHours(1), [new Line(1, Kills: 10, Deaths: 2, Goals: 3)], [new Line(2, Kills: 1, Deaths: 9)]);
        await VoteGame(Start.AddHours(2), home: [1, 3], away: [2, 4], MatchedSide.Home);

        var kills = await Standings(Request(LateLeagueEventMetric.Kills));
        var wins = await Standings(Request(LateLeagueEventMetric.Wins, name: "Wins"));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(Shown(kills), Is.EqualTo(new[] { S("Alice", 1, 10), S("Bob", 2, 1), S("Cara", 3, 0), S("Dan", 3, 0) }), "No box score: no kills");
            Assert.That(wins.Standings.Select(s => (s.Gamertag, s.Games, s.Wins, s.Losses)),
                Is.EqualTo(new[] { ("Alice", 2, 2, 0), ("Cara", 1, 1, 0), ("Dan", 1, 0, 1), ("Bob", 2, 0, 2) }));
        }
    }

    [Test]
    public async Task Standings_MmrGainedAddsWhatEachGameChanged_AGameBeforeItWasKeptAddsNothing()
    {
        var first = await Game(Start.AddHours(1), Of(1, 2), Of(3, 4));
        var second = await Game(Start.AddHours(2), Of(3, 1), Of(2, 4));
        await Game(Start.AddHours(3), Of(4), Of(3));
        first.RecordMmrChange(1, 20);
        first.RecordMmrChange(2, 18);
        first.RecordMmrChange(3, -15);
        second.RecordMmrChange(3, 16);
        second.RecordMmrChange(1, 12);
        second.RecordMmrChange(2, -14);
        second.RecordMmrChange(4, -12);
        await Context.SaveChangesAsync();

        var detail = await Standings(Request(LateLeagueEventMetric.MmrGained));

        Assert.That(Shown(detail), Is.EqualTo(new[] { S("Alice", 1, 32), S("Bob", 2, 4), S("Cara", 3, 1), S("Dan", 4, -12) }));
    }

    [Test]
    public async Task Standings_MedalCountsTheMedalOverTheGamesInTheWindowOnly()
    {
        await Game(Start.AddHours(1), [new Line(1, Medals: [new MedalCount(Spree, 3)]), new Line(2, Medals: [new MedalCount(Spree, 1), new MedalCount(Pancake, 4)])], Of(3, 4));
        await Game(Start.AddHours(2), [new Line(1, Medals: [new MedalCount(Spree, 2)])], Of(2));
        await Game(Start.AddHours(-1), [new Line(1, Medals: [new MedalCount(Spree, 10)])], Of(2));

        var detail = await Standings(Request(LateLeagueEventMetric.Medal, medalID: Spree));

        Assert.That(Shown(detail), Is.EqualTo(new[] { S("Alice", 1, 5), S("Bob", 2, 1), S("Cara", 3, 0), S("Dan", 3, 0) }));
    }

    [Test]
    public async Task Standings_AnEventNobodyPlayedInIsEmpty()
        => Assert.That((await Standings(Request())).Standings, Is.Empty);

    [Test]
    public async Task List_SplitsByPhase_TheCurrentTheUpcomingSoonestFirstThePastLatestFirst()
    {
        await _service.CreateAsync(Request(name: "Now", start: Start, end: End));
        await _service.CreateAsync(Request(name: "Later", start: Start.AddDays(10), end: Start.AddDays(12)));
        await _service.CreateAsync(Request(name: "Soon", start: Start.AddDays(5), end: Start.AddDays(6)));
        await _service.CreateAsync(Request(name: "Old", start: Start.AddDays(-10), end: Start.AddDays(-9)));
        await _service.CreateAsync(Request(name: "Older", start: Start.AddDays(-20), end: Start.AddDays(-19)));

        var list = await _service.ListAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(list.Current.Select(e => e.Name), Is.EqualTo(JustNow));
            Assert.That(list.Upcoming.Select(e => e.Name), Is.EqualTo(SoonThenLater));
            Assert.That(list.Past.Select(e => e.Name), Is.EqualTo(OldThenOlder));
            Assert.That((list.Current[0].Phase, list.Upcoming[0].Phase, list.Past[0].Phase),
                Is.EqualTo((LateLeagueEventPhase.Current, LateLeagueEventPhase.Upcoming, LateLeagueEventPhase.Past)));
            Assert.That((list.Current[0].CanDelete, list.Upcoming[0].CanDelete), Is.EqualTo((false, true)));
        }
    }

    [Test]
    public async Task Get_AnEventThereIsNone_IsNull()
        => Assert.That(await _service.GetAsync(999), Is.Null);

    [Test]
    public async Task Create_KeepsTheEvent_WithItsMedalsName()
    {
        var created = await _service.CreateAsync(Request(LateLeagueEventMetric.Medal, medalID: Pancake));

        var stored = await Context.LateLeagueEvents.AsNoTracking().SingleAsync();
        using (Assert.EnterMultipleScope())
        {
            Assert.That((created.MedalID, created.MedalName), Is.EqualTo(((long?)Pancake, "Pancake")));
            Assert.That((stored.Name, stored.Metric, stored.StartsAt, stored.EndsAt, stored.MedalID), Is.EqualTo(("Winter", LateLeagueEventMetric.Medal, Start, End, (long?)Pancake)));
            Assert.That((await _service.ListAsync()).Current.Single().MedalName, Is.EqualTo("Pancake"));
        }
    }

    [Test]
    public async Task Create_RefusesAMedalThereIsNone_AndWhatTheEventRefuses()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(async () => await _service.CreateAsync(Request(LateLeagueEventMetric.Medal, medalID: 999)), Throws.TypeOf<LateLeagueEventRuleException>());
            Assert.That(async () => await _service.CreateAsync(Request(name: " ")), Throws.TypeOf<LateLeagueEventRuleException>());
            Assert.That(async () => await _service.CreateAsync(null!), Throws.ArgumentNullException);
            Assert.That(await Context.LateLeagueEvents.AnyAsync(), Is.False);
        }
    }

    [Test]
    public async Task Edit_ChangesTheEvent_AndAnEventThereIsNoneIsNull()
    {
        var created = await _service.CreateAsync(Request(start: Start.AddDays(5), end: Start.AddDays(6)));

        var edited = await _service.EditAsync(created.LateLeagueEventID, Request(LateLeagueEventMetric.Kills, 2, name: "Renamed", start: Start.AddDays(5), end: Start.AddDays(8)));
        var none = await _service.EditAsync(999, Request());

        using (Assert.EnterMultipleScope())
        {
            Assert.That((edited!.Name, edited.Metric, edited.MinGames, edited.EndsAt), Is.EqualTo(("Renamed", LateLeagueEventMetric.Kills, 2, Start.AddDays(8))));
            Assert.That(none, Is.Null);
        }
    }

    [Test]
    public async Task Edit_OnceStarted_RefusesAChangeOfMetric_AndRefusesAMedalThereIsNone()
    {
        var created = await _service.CreateAsync(Request());

        using (Assert.EnterMultipleScope())
        {
            Assert.That(async () => await _service.EditAsync(created.LateLeagueEventID, Request(LateLeagueEventMetric.Kills)), Throws.TypeOf<LateLeagueEventRuleException>());
            Assert.That(async () => await _service.EditAsync(created.LateLeagueEventID, Request(LateLeagueEventMetric.Medal, medalID: 999)), Throws.TypeOf<LateLeagueEventRuleException>());
            Assert.That(async () => await _service.EditAsync(created.LateLeagueEventID, null!), Throws.ArgumentNullException);
        }
    }

    [Test]
    public async Task Delete_BeforeItStarts_RemovesIt_OnceStartedIsRefused_AndNoneIsFalse()
    {
        var upcoming = await _service.CreateAsync(Request(start: Start.AddDays(5), end: Start.AddDays(6)));
        var current = await _service.CreateAsync(Request(name: "Current"));

        var deleted = await _service.DeleteAsync(upcoming.LateLeagueEventID);
        var none = await _service.DeleteAsync(999);

        using (Assert.EnterMultipleScope())
        {
            Assert.That((deleted, none), Is.EqualTo((true, false)));
            Assert.That(await Context.LateLeagueEvents.Select(e => e.Name).ToListAsync(), Is.EqualTo(JustCurrent));
            Assert.That(async () => await _service.DeleteAsync(current.LateLeagueEventID), Throws.TypeOf<LateLeagueEventRuleException>());
        }
    }

    [Test]
    public async Task GetDefaultEventID_IsTheCurrentOneThatStartedLast_ElseTheLatestPast_ElseTheNextUpcoming_ElseNone()
    {
        Assert.That(await _service.GetDefaultEventIDAsync(), Is.Null);

        var soon = await _service.CreateAsync(Request(name: "Soon", start: Start.AddDays(5), end: Start.AddDays(6)));
        Assert.That(await _service.GetDefaultEventIDAsync(), Is.EqualTo(soon.LateLeagueEventID), "Only an upcoming one");

        await _service.CreateAsync(Request(name: "Older", start: Start.AddDays(-20), end: Start.AddDays(-19)));
        var old = await _service.CreateAsync(Request(name: "Old", start: Start.AddDays(-10), end: Start.AddDays(-9)));
        Assert.That(await _service.GetDefaultEventIDAsync(), Is.EqualTo(old.LateLeagueEventID), "Past beats upcoming: the latest to have ended");

        await _service.CreateAsync(Request(name: "First", start: Start, end: End));
        var second = await _service.CreateAsync(Request(name: "Second", start: Start.AddDays(1), end: End));
        Assert.That(await _service.GetDefaultEventIDAsync(), Is.EqualTo(second.LateLeagueEventID), "Current beats past: the one that started last");
    }

    [Test]
    public async Task Autocomplete_OffersTheStartedEvents_CurrentFirst_ByNameTyped()
    {
        await _service.CreateAsync(Request(name: "Winter Wins", start: Start, end: End));
        await _service.CreateAsync(Request(name: "Autumn Kills", start: Start.AddDays(-20), end: Start.AddDays(-10)));
        await _service.CreateAsync(Request(name: "Spring Wins", start: Start.AddDays(20), end: Start.AddDays(30)));

        var all = await _service.AutocompleteAsync(null);
        var wins = await _service.AutocompleteAsync(" wins ");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(all.Select(e => e.Name), Is.EqualTo(WinterThenAutumn), "Not the one that has not started");
            Assert.That(wins.Select(e => e.Name), Is.EqualTo(JustWinter));
        }
    }

    [Test]
    public async Task Medals_AreListedByName()
        => Assert.That((await _service.MedalsAsync()).Select(m => m.MedalName), Is.EqualTo(MedalNames));
}
