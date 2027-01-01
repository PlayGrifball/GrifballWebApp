using NSubstitute;
using GrifballWebApp.Application.Database;
using GrifballWebApp.Application.EventOrganizer;
using GrifballWebApp.Application.Queries;
using GrifballWebApp.Application.Seasons;
using GrifballWebApp.Application.Stats;
using GrifballWebApp.Application.Test.TestDoubles;
using GrifballWebApp.Domain.League;
using GrifballWebApp.Domain.Players;
using GrifballWebApp.Domain.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace GrifballWebApp.Application.Test;

/// <summary>The awards staff give a season (#885): who and what a request names, what is saved, what each refusal says, and what the leaders could be given.</summary>
[TestFixture]
internal sealed class SeasonAwardServiceUnitTests : ApplicationDbContextTests
{
    private static readonly DateTime Now = new(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc);
    private SeasonAwardService _service = null!;
    private Season _season = null!;
    private Team _red = null!;

    [SetUp]
    public async Task SetUp()
    {
        _service = new SeasonAwardService(Context, new SeasonStatsService(Context, new FakeTimeProvider(Now)), Substitute.For<IDatabaseLocks>());
        _season = Season.Seed(seasonName: "Spring", seasonID: 1);
        _red = Team.Seed(teamName: "Red", seasonID: 1, teamID: 10);
        Context.Seasons.Add(_season);
        Context.Teams.Add(_red);
        Context.Users.AddRange(User.Seed(userName: "a", displayName: "Alpha", id: 1), User.Seed(userName: "b", displayName: "Bravo", id: 2));
        await Context.SaveChangesAsync();
    }

    private static SeasonAwardRequestDto Request(string name, params SeasonAwardWinnerRequestDto[] winners) => new() { Name = name, Winners = [.. winners] };

    private static SeasonAwardWinnerRequestDto Player(int userID, int? teamID = null, string? value = null) => new() { UserID = userID, TeamID = teamID, Value = value };

    [Test]
    public async Task Give_SavesADraft_ListedByTheNamesItShows()
    {
        await _service.GiveAsync(1, Request("MVP", Player(1, 10, "12"), new SeasonAwardWinnerRequestDto { TeamID = 10 }));

        var awards = await _service.GetAsync(1);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(awards, Has.Count.EqualTo(1));
            Assert.That((awards[0].Name, awards[0].IsPublished, awards[0].GivenByStaff), Is.EqualTo(("MVP", false, true)));
            Assert.That(awards[0].Winners.Select(w => (w.Name, w.UserID, w.TeamID, w.TeamName, w.Value)), Is.EqualTo(new (string, int?, int?, string?, string?)[]
            {
                ("Alpha", 1, 10, "Red", "12"), ("Red", null, 10, "Red", null),
            }));
        }
    }

    [Test]
    public async Task APublishedAward_ReachesTheSeasonSummary_AndADraftDoesNot()
    {
        await _service.GiveAsync(1, Request("MVP", Player(1)));
        await _service.GiveAsync(1, Request("Rookie", Player(2)));
        var seasons = new SeasonService(Context, new SeasonStatsService(Context, new FakeTimeProvider(Now)), new SeasonVisibility(Context, new FakeTimeProvider(Now)), new FakeTimeProvider(Now));

        var before = (await seasons.GetSeasonSummary(1))!.Awards.Select(a => a.Name).ToList();
        var published = await _service.PublishAsync(1, ["MVP"]);
        var after = (await seasons.GetSeasonSummary(1))!.Awards.Select(a => a.Name).ToList();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(before, Is.Empty);
            Assert.That(published, Is.EqualTo(new List<string> { "MVP" }));
            Assert.That(after, Is.EqualTo(new List<string> { "MVP" }));
            Assert.That((await _service.GetAsync(1)).Select(a => (a.Name, a.IsPublished)), Is.EqualTo(new[] { ("MVP", true), ("Rookie", false) }));
        }
    }

    [Test]
    public async Task Change_Remove_Arrange_AndWithdraw_WorkOnTheNamedAward()
    {
        await _service.GiveAsync(1, Request("MVP", Player(1)));
        await _service.GiveAsync(1, Request("Rookie", Player(2)));
        await _service.PublishAsync(1, null);

        await _service.ChangeAsync(1, "Rookie", Request("Rookie of the Year", Player(2), Player(1)));
        await _service.ArrangeAsync(1, ["Rookie of the Year", "MVP"]);
        var taken = await _service.WithdrawAsync(1, ["MVP"]);
        await _service.RemoveAsync(1, "mvp");

        var awards = await _service.GetAsync(1);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(awards.Select(a => (a.Name, a.IsPublished)), Is.EqualTo(new[] { ("Rookie of the Year", true) }));
            Assert.That(awards[0].Winners.Select(w => w.Name), Is.EqualTo(new List<string> { "Bravo", "Alpha" }));
            Assert.That(taken, Is.EqualTo(new List<string> { "MVP" }));
        }
    }

    [Test]
    public async Task ARefusal_SaysWhy_AndSavesNothing()
    {
        Context.Seasons.Add(Season.Seed(seasonName: "Other", seasonID: 2));
        await Context.SaveChangesAsync();
        await _service.GiveAsync(1, Request("MVP", Player(1)));
        var otherSeasonsTeam = Team.Seed(teamName: "Other", seasonID: 2, teamID: 20);
        Context.Teams.Add(otherSeasonsTeam);
        await Context.SaveChangesAsync();

        async Task<SeasonRefusedException> Refused(Func<Task> act) => (await Assert.ThrowsAsync<SeasonRefusedException>(() => act()))!;

        using (Assert.EnterMultipleScope())
        {
            Assert.That((await Refused(() => _service.GiveAsync(1, Request("mvp", Player(2))))).Message, Is.EqualTo("The season has an award called mvp already."));
            Assert.That((await Refused(() => _service.GiveAsync(1, Request("Best", Player(1), Player(1))))).Message, Is.EqualTo("A winner is listed twice for one award."));
            Assert.That((await Refused(() => _service.GiveAsync(1, Request("Best")))).Message, Is.EqualTo("An award needs at least one winner."));
            Assert.That((await Refused(() => _service.GiveAsync(1, Request(" ", Player(1))))).Message, Is.EqualTo("An award needs a name."));
            Assert.That((await Refused(() => _service.GiveAsync(1, Request("Best", Player(1, 20))))).Message, Is.EqualTo("A winner's team isn't one of this season's."));
            Assert.That((await Refused(() => _service.GiveAsync(1, Request("Best", new SeasonAwardWinnerRequestDto())))).Message, Is.EqualTo("Each winner is a player, a team, or a player of a team."));
            Assert.That((await Refused(() => _service.GiveAsync(1, Request("Best", Player(99))))).Message, Does.StartWith("There is no such player"));
            Assert.That((await Refused(() => _service.GiveAsync(1, Request("Best", Player(1, 999))))).Message, Is.EqualTo("There is no such team."));
            var missing = await Refused(() => _service.RemoveAsync(1, "Nothing"));
            Assert.That((missing.Status, missing.Message), Is.EqualTo((404, "Staff gave no award called Nothing (the archive's can't be changed here).")));
            Assert.That((await Refused(() => _service.GetAsync(99))).Status, Is.EqualTo(404));
            Assert.That((await _service.GetAsync(1)).Select(a => a.Name), Is.EqualTo(new List<string> { "MVP" }));
        }
    }

    [Test]
    public async Task Suggest_GivesTheLeaders_UnderANameAPastSeasonUsed_AndNoneForAStatNoPastAwardNamed()
    {
        var past = Season.Seed(seasonName: "Winter", seasonID: 2, historicalSourceID: "wb/Stats");
        Context.Seasons.Add(past);
        await Context.SaveChangesAsync();
        past.RecordArchivedAwards(
        [
            new SeasonAwardWinner("MVP", "Alpha", 1, null),
            new SeasonAwardWinner("Most Kills", "Alpha", 1, null),
            new SeasonAwardWinner("Most Kills (one game)", "Bravo", 2, null, "134"),
            new SeasonAwardWinner("Most Assists", "Bravo", 2, null),
        ]);
        Context.PlayerSeasonStats.AddRange(
            PlayerSeasonStat.Seed(new StatSheetTotals { Gamertag = "Alpha", GamesPlayed = 10, Kills = 90, Assists = 5, Goals = 3 }, seasonID: 1, userID: 1, gameVersionID: 6, teamID: 10),
            PlayerSeasonStat.Seed(new StatSheetTotals { Gamertag = "Bravo", GamesPlayed = 10, Kills = 40, Assists = 30, Goals = 8 }, seasonID: 1, userID: 2, gameVersionID: 6));
        await Context.SaveChangesAsync();

        var suggestions = await _service.SuggestAsync(1);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(suggestions.Select(s => (s.Name, s.Winners.Single().Name)), Is.EqualTo(new[] { ("Most Kills", "Alpha"), ("Most Assists", "Bravo") }),
                "No Goals suggestion: no past award names goals; the one-game record is not a season award");
            Assert.That(suggestions[0].Winners.Single().TeamName, Is.EqualTo("Red"));
            Assert.That(suggestions[0].Basis, Is.EqualTo("Kills in the regular season: 90"));
        }
    }

    [Test]
    public async Task Suggest_LeavesOutAnAwardTheSeasonHas_AndAnswersNothingWithoutPastAwards()
    {
        Context.PlayerSeasonStats.Add(PlayerSeasonStat.Seed(new StatSheetTotals { Gamertag = "Alpha", GamesPlayed = 10, Kills = 90 }, seasonID: 1, userID: 1, gameVersionID: 6));
        await Context.SaveChangesAsync();
        Assert.That(await _service.SuggestAsync(1), Is.Empty, "No past award names anything");

        var past = Season.Seed(seasonName: "Winter", seasonID: 2, historicalSourceID: "wb/Stats");
        Context.Seasons.Add(past);
        await Context.SaveChangesAsync();
        past.RecordArchivedAwards([new SeasonAwardWinner("Most Kills", "Alpha", 1, null)]);
        await Context.SaveChangesAsync();
        Assert.That(await _service.SuggestAsync(1), Has.Count.EqualTo(1));

        await _service.GiveAsync(1, Request("most kills", Player(1)));
        Assert.That(await _service.SuggestAsync(1), Is.Empty, "Already given, by whatever case");
    }

    [Test]
    public async Task Suggest_NamesEveryStatAPastAwardNamed_AndTheKdOfThoseWhoPlayedMost()
    {
        var past = Season.Seed(seasonName: "Winter", seasonID: 2, historicalSourceID: "wb/Stats");
        Context.Seasons.Add(past);
        await Context.SaveChangesAsync();
        past.RecordArchivedAwards(
        [
            new SeasonAwardWinner("Most Goals", "Alpha", 1, null), new SeasonAwardWinner("Most Carrier Kills", "Alpha", 1, null),
            new SeasonAwardWinner("Most Sprees", "Alpha", 1, null), new SeasonAwardWinner("Best K/D", "Alpha", 1, null),
        ]);
        Context.PlayerSeasonStats.AddRange(
            PlayerSeasonStat.Seed(new StatSheetTotals { Gamertag = "Alpha", GamesPlayed = 10, Kills = 60, Deaths = 20, Goals = 9, CarrierKills = 4, Sprees = 3 }, seasonID: 1, userID: 1, gameVersionID: 6, teamID: 10),
            PlayerSeasonStat.Seed(new StatSheetTotals { Gamertag = "Bravo", GamesPlayed = 1, Kills = 30, Deaths = 1, Goals = 1, CarrierKills = 1, Sprees = 1 }, seasonID: 1, userID: 2, gameVersionID: 6));
        await Context.SaveChangesAsync();

        var suggestions = await _service.SuggestAsync(1);

        Assert.That(suggestions.Select(s => (s.Name, s.Winners.Single().Name, s.Basis)), Is.EquivalentTo(new List<(string, string, string)>
        {
            ("Most Goals", "Alpha", "Goals in the regular season: 9"), ("Most Carrier Kills", "Alpha", "Carrier kills in the regular season: 4"),
            ("Most Sprees", "Alpha", "Sprees in the regular season: 3"), ("Best K/D", "Alpha", "K/D in the regular season: 3.00"),
        }), "Bravo's one game is under half of the most played: no K/D for them");
    }

    [Test]
    public async Task AnAward_WithMoreWinnersThanTheMost_IsRefused()
    {
        var request = new SeasonAwardRequestDto { Name = "Everyone", Winners = [.. Enumerable.Range(1, SeasonAwardService.MostWinners + 1).Select(i => new SeasonAwardWinnerRequestDto { UserID = i })] };

        var refused = await Assert.ThrowsAsync<SeasonRefusedException>(() => _service.GiveAsync(1, request));

        Assert.That(refused!.Message, Is.EqualTo($"An award has up to {SeasonAwardService.MostWinners} winners."));
    }
}
