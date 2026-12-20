using GrifballWebApp.Application.Brackets;
using GrifballWebApp.Application.Championships;
using GrifballWebApp.Application.Test.TestDoubles;
using GrifballWebApp.Application.TeamStandings;
using GrifballWebApp.Domain.League;
using Microsoft.EntityFrameworkCore;

namespace GrifballWebApp.Application.Test;

/// <summary>
/// The rules every bracket CreateBracket draws must keep, checked for every team count from 2 to 64 and a few bigger
/// ones, rather than the hand-worked answers of BracketServiceUnitTests: the bracket is the smallest power of two that
/// holds everyone, each seed is in exactly one first-round slot, each match pairs seeds that add up to the size + 1, a
/// seed past the team count is a BYE and no match is a BYE against a BYE, the top k seeds are in k different sections
/// (so seeds 1 and 2 can only meet in the final), and the rounds after the first form one knockout tree.
/// </summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
internal sealed class BracketSeedingPropertyTests : ApplicationDbContextTests
{
    private BracketService _service = null!;

    [SetUp]
    public void SetUp()
    {
        _service = new BracketService(Context, new TeamStandingsService(Context), new ChampionshipService(Context));
    }

    /// <summary>Every count a season plausibly has, then either side of the bigger powers of two.</summary>
    private static IEnumerable<int> TeamCounts() => Enumerable.Range(2, 63).Concat([100, 127, 128, 129, 256]);

    private static int BracketSize(int teams)
    {
        var size = 2;
        while (size < teams)
            size *= 2;
        return size;
    }

    private async Task<List<MatchBracketInfo>> DrawSingleElimination(int teams)
    {
        var season = Season.Seed(seasonName: $"{teams} teams");
        Context.Seasons.Add(season);
        await Context.SaveChangesAsync();
        await _service.CreateBracket(teams, season.SeasonID, doubleElimination: false, bestOf: 1);
        return await Context.Set<MatchBracketInfo>().Include(x => x.SeasonMatch)
            .Where(x => x.SeasonMatch.SeasonID == season.SeasonID).AsNoTracking().ToListAsync();
    }

    private static List<MatchBracketInfo> FirstRound(List<MatchBracketInfo> bracket)
        => bracket.Where(x => x.RoundNumber == 1).OrderBy(x => x.MatchNumber).ToList();

    /// <summary>The first round's seeds, slot by slot: match m's home then away.</summary>
    private static List<int> Slots(List<MatchBracketInfo> round1)
        => round1.SelectMany(x => new[] { x.HomeTeamSeedNumber!.Value, x.AwayTeamSeedNumber!.Value }).ToList();

    [TestCaseSource(nameof(TeamCounts))]
    public async Task CreateBracket_HoldsEverySeedOnceInTheSmallestBracket_ForAnyTeamCount(int teams)
    {
        var round1 = FirstRound(await DrawSingleElimination(teams));
        var size = BracketSize(teams);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(round1, Has.Count.EqualTo(size / 2));
            Assert.That(Slots(round1), Is.EquivalentTo(Enumerable.Range(1, size)), "each seed from 1 to the bracket size, once");
        }
    }

    [TestCaseSource(nameof(TeamCounts))]
    public async Task CreateBracket_PairsSeedsAddingUpToSizePlusOne_ForAnyTeamCount(int teams)
    {
        var round1 = FirstRound(await DrawSingleElimination(teams));
        var size = BracketSize(teams);

        Assert.That(round1.Select(x => x.HomeTeamSeedNumber + x.AwayTeamSeedNumber), Is.All.EqualTo(size + 1));
    }

    [TestCaseSource(nameof(TeamCounts))]
    public async Task CreateBracket_MakesOnlySeedsPastTheTeamsByesAndNeverTwoInAMatch_ForAnyTeamCount(int teams)
    {
        var round1 = FirstRound(await DrawSingleElimination(teams));

        using (Assert.EnterMultipleScope())
        {
            foreach (var match in round1)
            {
                Assert.That(match.SeasonMatch.HomeTeamResult == SeasonMatchResult.Bye, Is.EqualTo(match.HomeTeamSeedNumber > teams), $"match {match.MatchNumber} home");
                Assert.That(match.SeasonMatch.AwayTeamResult == SeasonMatchResult.Bye, Is.EqualTo(match.AwayTeamSeedNumber > teams), $"match {match.MatchNumber} away");
                Assert.That(match.HomeTeamSeedNumber > teams && match.AwayTeamSeedNumber > teams, Is.False, $"match {match.MatchNumber} is a BYE against a BYE");
            }
        }
    }

    [TestCaseSource(nameof(TeamCounts))]
    public async Task CreateBracket_SpreadsTheTopSeedsIntoSeparateSections_ForAnyTeamCount(int teams)
    {
        var slots = Slots(FirstRound(await DrawSingleElimination(teams)));
        var size = slots.Count;

        using (Assert.EnterMultipleScope())
        {
            // Cut the bracket into k equal sections: seeds 1 to k each have one of their own, so none of them can meet
            // before the round of k (k = 2: seeds 1 and 2 only meet in the final)
            for (var k = 2; k <= size; k *= 2)
            {
                var sectionSize = size / k;
                var sections = Enumerable.Range(1, k).Select(seed => slots.IndexOf(seed) / sectionSize);
                Assert.That(sections, Is.Unique, $"the top {k} seeds in {k} sections");
            }
        }
    }

    [TestCaseSource(nameof(TeamCounts))]
    public async Task CreateBracket_FormsOneKnockoutTree_ForAnyTeamCount(int teams)
    {
        var bracket = await DrawSingleElimination(teams);
        var size = BracketSize(teams);
        var rounds = (int)Math.Log2(size);
        var fedBy = bracket.Where(x => x.RoundNumber > 1)
            .SelectMany(x => new[] { x.HomeTeamPreviousMatchBracketInfoID, x.AwayTeamPreviousMatchBracketInfoID })
            .ToList();
        var final = bracket.Where(x => x.RoundNumber == rounds).ToList();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(bracket, Has.Count.EqualTo(size - 1), "a knockout of size teams plays size - 1 matches");
            for (var round = 1; round <= rounds; round++)
                Assert.That(bracket.Count(x => x.RoundNumber == round), Is.EqualTo(size >> round), $"round {round} halves the one before");
            Assert.That(final, Has.Count.EqualTo(1), "one final");
            // Every match but the final sends its winner on to exactly one later match, from the round just after it
            Assert.That(fedBy, Is.Unique.And.None.Null);
            Assert.That(fedBy, Is.EquivalentTo(bracket.Where(x => x.RoundNumber < rounds).Select(x => (int?)x.MatchBracketInfoID)));
            foreach (var match in bracket.Where(x => x.RoundNumber > 1))
            {
                var home = bracket.Single(x => x.MatchBracketInfoID == match.HomeTeamPreviousMatchBracketInfoID);
                var away = bracket.Single(x => x.MatchBracketInfoID == match.AwayTeamPreviousMatchBracketInfoID);
                Assert.That((home.RoundNumber, away.RoundNumber), Is.EqualTo((match.RoundNumber - 1, match.RoundNumber - 1)), $"round {match.RoundNumber} match {match.MatchNumber}");
            }
        }
    }
}
