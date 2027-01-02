using GrifballWebApp.Domain.League;
using GrifballWebApp.Domain.Shared;

namespace GrifballWebApp.Domain.Test;

/// <summary>
/// The awards staff give a season by hand (#885): a name, one or more winners, a value, their order; prepared as drafts and
/// published when staff say so. The historical import never changes or removes them, and they never touch the archive's.
/// </summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
public class SeasonStaffAwardTests
{
    private static Season Organized() => Season.Seed("Spring 2027", seasonID: 7);

    private static Season Imported() => Season.Seed("Winter League 2023", seasonID: 8, historicalSourceID: "wb/Stats");

    private static Team TeamOf(Season season, int teamID) => Team.Seed(teamID: teamID, seasonID: season.SeasonID, teamName: $"Team {teamID}");

    private static SeasonAwardWinner Player(string name, int userID, Team? team = null, string? value = null) => new(name, name, userID, team, value);

    private static IReadOnlyList<IDomainEvent> Events(Season season) => ((IHasDomainEvents)season).DomainEvents;

    private static void Clear(Season season) => ((IHasDomainEvents)season).ClearDomainEvents();

    private static string[] Listed(Season season) => [.. season.Awards.OrderBy(a => a.GivenByStaff).ThenBy(a => a.Position).Select(a => $"{a.Name}: {a.WinnerName}")];

    [Test]
    public void GiveAward_AddsADraftOfStaffs_LastInTheList()
    {
        var season = Organized();
        var team = TeamOf(season, 4);
        Clear(season);

        var first = season.GiveAward("MVP", [Player("yLuxe", 1, team, " 12 ")]);
        var second = season.GiveAward("Best Duo", [Player("Mavbrid", 2), Player("MysticalNovice", 3)]);

        using (Assert.EnterMultipleScope())
        {
            Assert.That((first, second), Is.EqualTo((SeasonAwardResult.Done, SeasonAwardResult.Done)));
            Assert.That(Listed(season), Is.EqualTo(new List<string> { "MVP: yLuxe", "Best Duo: Mavbrid", "Best Duo: MysticalNovice" }));
            Assert.That(season.Awards.All(a => a.GivenByStaff && a.IsDraft), Is.True, "Prepared first");
            Assert.That(season.Awards.OrderBy(a => a.Position).Select(a => a.Position), Is.EqualTo(new List<int> { 1, 2, 3 }));
            var mvp = season.Awards.Single(a => a.Name == "MVP");
            Assert.That((mvp.UserID, mvp.TeamID, mvp.Value), Is.EqualTo(((int?)1, (int?)4, "12")));
            Assert.That(Events(season).OfType<SeasonAwardsChanged>().SelectMany(e => e.UserIDs ?? []), Is.Empty, "Drafts are staff's: no player is named to the public live topics");
        }
    }

    [Test]
    public void GiveAward_AllowsATeamsAward()
    {
        var season = Organized();
        var team = TeamOf(season, 4);

        var result = season.GiveAward("Best Team Name", [new SeasonAwardWinner("Best Team Name", team.TeamName, null, team)]);

        var award = season.Awards.Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.EqualTo(SeasonAwardResult.Done));
            Assert.That((award.UserID, award.TeamID, award.WinnerName), Is.EqualTo(((int?)null, (int?)4, "Team 4")));
        }
    }

    [Test]
    public void GiveAward_Refuses_WhatCantBeAnAward_AndChangesAndRaisesNothing()
    {
        var season = Organized();
        season.GiveAward("MVP", [Player("A", 1)]);
        Clear(season);
        var otherSeasons = Team.Seed(teamID: 5, seasonID: 99, teamName: "Elsewhere");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(season.GiveAward(" ", [Player("A", 1)]), Is.EqualTo(SeasonAwardResult.NameNeeded));
            Assert.That(season.GiveAward("Best", []), Is.EqualTo(SeasonAwardResult.WinnersNeeded));
            Assert.That(season.GiveAward("Best", [new SeasonAwardWinner("Best", "A", null, null)]), Is.EqualTo(SeasonAwardResult.WinnerUnknown));
            Assert.That(season.GiveAward("Best", [new SeasonAwardWinner("Best", " ", 1, null)]), Is.EqualTo(SeasonAwardResult.WinnerUnknown));
            Assert.That(season.GiveAward("Best", [Player("A", 1, otherSeasons)]), Is.EqualTo(SeasonAwardResult.TeamOfAnotherSeason));
            Assert.That(season.GiveAward("Best", [Player("A", 1), Player("a", 2)]), Is.EqualTo(SeasonAwardResult.DuplicateWinner));
            Assert.That(season.GiveAward("mvp", [Player("B", 2)]), Is.EqualTo(SeasonAwardResult.NameTaken), "Whatever the case");
            Assert.That(Listed(season), Is.EqualTo(new List<string> { "MVP: A" }));
            Assert.That(Events(season), Is.Empty);
        }
    }

    [Test]
    public void GiveAward_RefusesAName_TheArchiveHas()
    {
        var season = Imported();
        season.RecordArchivedAwards([new SeasonAwardWinner("MVP", "yLuxe", 1, null)]);

        var result = season.GiveAward("MVP", [Player("B", 2)]);

        Assert.That(result, Is.EqualTo(SeasonAwardResult.NameTaken));
    }

    [Test]
    public void ChangeAward_RenamesIt_KeepsWinnersItKeeps_AndAddsOrDropsTheRest()
    {
        var season = Organized();
        season.GiveAward("MVP", [Player("A", 1)]);
        season.GiveAward("Best Duo", [Player("B", 2), Player("C", 3)]);
        season.GiveAward("Rookie", [Player("D", 4)]);
        var duoB = season.Awards.Single(a => a.WinnerName == "B");
        season.PublishAwards(DateTime.UtcNow.AddYears(20), ["Best Duo"]);
        Clear(season);

        var result = season.ChangeAward("best duo", "Best Pair", [Player("E", 5), Player("b", 2, value: "#1")]);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.EqualTo(SeasonAwardResult.Done));
            Assert.That(Listed(season), Is.EqualTo(new List<string> { "MVP: A", "Best Pair: E", "Best Pair: B", "Rookie: D" }), "Its place in the list and its winners' order kept");
            Assert.That(season.Awards, Does.Contain(duoB), "A winner kept keeps its row");
            Assert.That(duoB.Value, Is.EqualTo("#1"));
            Assert.That(season.Awards.Where(a => a.Name == "Best Pair").All(a => !a.IsDraft), Is.True, "It stays published, a new winner too");
            Assert.That(season.Awards.Single(a => a.Name == "MVP").IsDraft, Is.True);
            Assert.That(season.Awards.Select(a => a.Position).Order(), Is.EqualTo(new List<int> { 1, 2, 3, 4 }));
            Assert.That(Events(season).OfType<SeasonAwardsChanged>().Single().UserIDs, Is.EquivalentTo(new List<int> { 2, 3, 5 }));
        }
    }

    [Test]
    public void ChangeAward_Refuses_AnAwardStaffDidntGive_AnotherAwardsName_AndWhatCantBeAnAward()
    {
        var season = Imported();
        season.RecordArchivedAwards([new SeasonAwardWinner("MVP", "yLuxe", 1, null)]);
        season.GiveAward("Rookie", [Player("D", 4)]);
        season.GiveAward("Best Duo", [Player("B", 2)]);
        Clear(season);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(season.ChangeAward("MVP", "MVP", [Player("B", 2)]), Is.EqualTo(SeasonAwardResult.NoSuchAward), "The archive's is the import's");
            Assert.That(season.ChangeAward("Nothing", "Nothing", [Player("B", 2)]), Is.EqualTo(SeasonAwardResult.NoSuchAward));
            Assert.That(season.ChangeAward("Rookie", "best duo", [Player("D", 4)]), Is.EqualTo(SeasonAwardResult.NameTaken));
            Assert.That(season.ChangeAward("Rookie", "MVP", [Player("D", 4)]), Is.EqualTo(SeasonAwardResult.NameTaken));
            Assert.That(season.ChangeAward("Rookie", "Rookie", []), Is.EqualTo(SeasonAwardResult.WinnersNeeded));
            Assert.That(season.ChangeAward("Rookie", "ROOKIE", [Player("D", 4)]), Is.EqualTo(SeasonAwardResult.Done), "Its own name in another case is fine");
            Assert.That(Listed(season), Is.EqualTo(new List<string> { "MVP: yLuxe", "ROOKIE: D", "Best Duo: B" }));
        }
    }

    [Test]
    public void RemoveAward_TakesAllItsWinners_AndTheOthersCloseUp()
    {
        var season = Organized();
        season.GiveAward("MVP", [Player("A", 1)]);
        season.GiveAward("Best Duo", [Player("B", 2), Player("C", 3)]);
        season.GiveAward("Rookie", [Player("D", 4)]);
        Clear(season);

        var result = season.RemoveAward("best duo");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.EqualTo(SeasonAwardResult.Done));
            Assert.That(Listed(season), Is.EqualTo(new List<string> { "MVP: A", "Rookie: D" }));
            Assert.That(season.Awards.Select(a => a.Position).Order(), Is.EqualTo(new List<int> { 1, 2 }));
            Assert.That(Events(season).OfType<SeasonAwardsChanged>().Single().UserIDs ?? [], Is.Empty, "A draft was taken away: no player is named");
            Assert.That(season.RemoveAward("Best Duo"), Is.EqualTo(SeasonAwardResult.NoSuchAward));
        }
    }

    [Test]
    public void RemoveAward_NeverTakesTheArchives()
    {
        var season = Imported();
        season.RecordArchivedAwards([new SeasonAwardWinner("MVP", "yLuxe", 1, null)]);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(season.RemoveAward("MVP"), Is.EqualTo(SeasonAwardResult.NoSuchAward));
            Assert.That(season.Awards, Has.Count.EqualTo(1));
        }
    }

    [Test]
    public void ArrangeAwards_SetsTheOrder_NamedFirst_AndSaysNothingWhenItIsTheSame()
    {
        var season = Organized();
        season.GiveAward("MVP", [Player("A", 1)]);
        season.GiveAward("Best Duo", [Player("B", 2), Player("C", 3)]);
        season.GiveAward("Rookie", [Player("D", 4)]);
        Clear(season);

        var same = season.ArrangeAwards(["MVP", "Best Duo", "Rookie"]);
        var sameEvents = Events(season).Count;
        var result = season.ArrangeAwards(["rookie", "Best Duo"]);

        using (Assert.EnterMultipleScope())
        {
            Assert.That((same, result), Is.EqualTo((SeasonAwardResult.Done, SeasonAwardResult.Done)));
            Assert.That(sameEvents, Is.Zero);
            Assert.That(Listed(season), Is.EqualTo(new List<string> { "Rookie: D", "Best Duo: B", "Best Duo: C", "MVP: A" }));
            Assert.That(season.ArrangeAwards(["Nothing"]), Is.EqualTo(SeasonAwardResult.NoSuchAward));
            Assert.That(Events(season).OfType<SeasonAwardsChanged>(), Has.Exactly(1).Items);
        }
    }

    [Test]
    public void PublishAwards_ShowsTheNamedDrafts_OrAllOfThem_AndSaysSo()
    {
        var season = Organized();
        season.GiveAward("MVP", [Player("A", 1)]);
        season.GiveAward("Best Duo", [Player("B", 2), Player("C", 3)]);
        season.GiveAward("Rookie", [Player("D", 4)]);
        Clear(season);

        var some = season.PublishAwards(DateTime.UtcNow.AddYears(20), ["best duo", "Nothing"]);
        var drafts = season.Awards.Where(a => a.IsDraft).Select(a => a.Name).Distinct().Order().ToList();
        var published = Events(season).OfType<SeasonAwardsPublished>().Single();
        var none = season.PublishAwards(DateTime.UtcNow.AddYears(20), ["Best Duo"]);
        var rest = season.PublishAwards(DateTime.UtcNow.AddYears(20));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(some, Is.EqualTo(new List<string> { "Best Duo" }));
            Assert.That(drafts, Is.EqualTo(new List<string> { "MVP", "Rookie" }));
            Assert.That(published.Names, Is.EqualTo(new List<string> { "Best Duo" }));
            Assert.That(published.UserIDs, Is.EqualTo(new List<int> { 2, 3 }));
            Assert.That(none, Is.Empty, "Already published");
            Assert.That(rest, Is.EqualTo(new List<string> { "MVP", "Rookie" }));
            Assert.That(season.Awards.Any(a => a.IsDraft), Is.False);
            Assert.That(Events(season).OfType<SeasonAwardsPublished>(), Has.Exactly(2).Items, "Nothing raised for the call that published none");
        }
    }

    [Test]
    public void WithdrawAwards_TakesPublishedOnesBackToDrafts()
    {
        var season = Organized();
        season.GiveAward("MVP", [Player("A", 1)]);
        season.GiveAward("Rookie", [Player("D", 4)]);
        season.PublishAwards(DateTime.UtcNow.AddYears(20));
        Clear(season);

        var taken = season.WithdrawAwards(["MVP"]);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(taken, Is.EqualTo(new List<string> { "MVP" }));
            Assert.That(season.Awards.Single(a => a.Name == "MVP").IsDraft, Is.True);
            Assert.That(season.Awards.Single(a => a.Name == "Rookie").IsDraft, Is.False);
            Assert.That(Events(season).OfType<SeasonAwardsChanged>().Single().UserIDs, Is.EqualTo(new List<int> { 1 }));
            Assert.That(season.WithdrawAwards(["MVP"]), Is.Empty);
        }
    }

    [Test]
    public void RecordArchivedAwards_NeverChangesOrRemovesWhatStaffGave_AndLeavesOutAWinnerOfTheirs()
    {
        var season = Imported();
        season.RecordArchivedAwards([new SeasonAwardWinner("MVP", "yLuxe", 1, null), new SeasonAwardWinner("Best Duo", "Mavbrid", 2, null)]);
        season.GiveAward("Rookie of the Year", [Player("Newbie", 9)]);
        var rookie = season.Awards.Single(a => a.Name == "Rookie of the Year");

        var changes = season.RecordArchivedAwards(
        [
            new SeasonAwardWinner("MVP", "yLuxe", 1, null),
            new SeasonAwardWinner("Rookie of the Year", "newbie", 3, null),
        ]);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(changes, Is.EqualTo(new AwardChanges(0, 0, 1)), "Only the archive's Best Duo, which it no longer lists, goes");
            Assert.That(season.Awards, Does.Contain(rookie));
            Assert.That((rookie.UserID, rookie.IsDraft, rookie.GivenByStaff), Is.EqualTo(((int?)9, true, true)));
            Assert.That(season.Awards.Where(a => !a.GivenByStaff).Select(a => a.Name), Is.EqualTo(new List<string> { "MVP" }));
        }
    }

    [Test]
    public void RemoveArchivedAwardsOf_KeepsAPlayerOfStaffsAwardWithoutTheTeam()
    {
        var season = Imported();
        season.GiveAward("Rookie", [Player("D", 4, TeamOf(season, 4))]);

        var removed = season.RemoveArchivedAwardsOf([4]);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(removed, Is.Zero);
            Assert.That(season.Awards.Single().TeamID, Is.Null);
            Assert.That(season.Awards.Single().UserID, Is.EqualTo(4));
        }
    }

    [Test]
    public void MergeAwards_MovesStaffsAwardsToo_AndTellsBothPlayers()
    {
        var season = Organized();
        season.GiveAward("MVP", [Player("A", 1)]);
        Clear(season);

        var moved = season.MergeAwards(1, 3);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(moved, Is.EqualTo(1));
            Assert.That(season.Awards.Single().UserID, Is.EqualTo(3));
            Assert.That(season.Awards.Single().IsDraft, Is.True, "Still a draft");
            Assert.That(Events(season).OfType<SeasonAwardsChanged>().Single().UserIDs, Is.EquivalentTo(new List<int> { 1, 3 }));
        }
    }

    [Test]
    public void ADraftNamesNoPlayerInItsEvent_ButAPublishedAwardsChangeDoes()
    {
        var season = Season.Seed("Spring", seasonID: 7);
        season.GiveAward("MVP", [new SeasonAwardWinner("MVP", "Alpha", 1, null)]);
        season.ChangeAward("MVP", "MVP", [new SeasonAwardWinner("MVP", "Bravo", 2, null)]);
        season.PublishAwards(DateTime.UtcNow.AddYears(20));
        season.ChangeAward("MVP", "MVP", [new SeasonAwardWinner("MVP", "Charlie", 3, null)]);

        var changes = Events(season).OfType<SeasonAwardsChanged>().ToList();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(changes[0].UserIDs, Is.Null.Or.Empty, "Given as a draft");
            Assert.That(changes[1].UserIDs, Is.Null.Or.Empty, "Changed as a draft");
            Assert.That(changes[2].UserIDs, Is.EquivalentTo(new List<int> { 2, 3 }), "Changed once published: its old and new winners");
        }
    }
}
