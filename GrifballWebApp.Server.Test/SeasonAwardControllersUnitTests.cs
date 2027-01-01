using GrifballWebApp.Application.Database;
using GrifballWebApp.Application.Identity;
using GrifballWebApp.Application.Queries;
using GrifballWebApp.Application.Seasons;
using GrifballWebApp.Application.Stats;
using GrifballWebApp.Application.Tools;
using GrifballWebApp.Domain.League;
using GrifballWebApp.Domain.Players;
using GrifballWebApp.Server.Seasons;
using Microsoft.EntityFrameworkCore;
using NSubstitute;

namespace GrifballWebApp.Server.Test;

/// <summary>
/// The season awards' controllers (staff give, change, remove, arrange, publish and withdraw awards, and run the voting; a player votes) and the
/// agents' tool that reads a player's own choices, over the real services on a temp-file SQLite GrifballContext.
/// </summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class SeasonAwardControllersUnitTests : SqliteGrifballContextFixture
{
    private readonly IDatabaseLocks _locks = Substitute.For<IDatabaseLocks>();
    private Season _season = null!;
    private User _alpha = null!;
    private User _bravo = null!;

    [SetUp]
    public async Task SetUpSeason()
    {
        _season = await AddSeason("Spring");
        var red = await AddTeam(_season, "Red");
        var blue = await AddTeam(_season, "Blue");
        _alpha = await AddUser(1, "Alpha");
        _bravo = await AddUser(2, "Bravo");
        Db.Set<TeamPlayer>().AddRange(TeamPlayer.Seed(red.TeamID, _alpha.Id), TeamPlayer.Seed(blue.TeamID, _bravo.Id));
        await Db.SaveChangesAsync();
    }

    private SeasonAwardsController Awards() => new(new SeasonAwardService(Db, new SeasonStatsService(Db), _locks));

    private SeasonAwardVotingController Voting(int? voterID = null)
        => new SeasonAwardVotingController(new SeasonAwardVotingService(Db, _locks)).WithUser(voterID?.ToString());

    [Test]
    public async Task StaffReopenClosedVoting_ThroughTheVotingApi()
    {
        var id = _season.SeasonID;
        await Voting().SetUpSeasonAwardVote(id, new SetUpAwardVoteRequestDto { Name = "MVP" }, CancellationToken.None);
        await Voting().OpenSeasonAwardVoting(id, new AwardVotingCloseRequestDto { ClosesAt = DateTime.UtcNow.AddDays(1) }, CancellationToken.None);
        await Voting().CloseSeasonAwardVoting(id, CancellationToken.None);

        await Voting().ReopenSeasonAwardVoting(id, new ReopenAwardVotingRequestDto { ClosesAt = DateTime.UtcNow.AddDays(2) }, CancellationToken.None);

        var state = (await Voting().GetSeasonAwardVoting(id, CancellationToken.None)).Value!;
        Assert.That((state.Stage, state.IsReopened), Is.EqualTo((AwardVotingStage.Open, true)));
    }

    private static SeasonAwardRequestDto Request(string name, params int[] userIDs)
        => new() { Name = name, Winners = [.. userIDs.Select(id => new SeasonAwardWinnerRequestDto { UserID = id })] };

    [Test]
    public async Task StaffGive_Change_Arrange_Publish_Withdraw_AndRemoveAwards_ThroughTheAwardsApi()
    {
        var awards = Awards();
        var id = _season.SeasonID;

        await awards.GiveSeasonAward(id, Request("MVP", _alpha.Id), CancellationToken.None);
        await awards.GiveSeasonAward(id, Request("Rookie", _bravo.Id), CancellationToken.None);
        await awards.ChangeSeasonAward(id, "Rookie", Request("Best Rookie", _bravo.Id), CancellationToken.None);
        await awards.ArrangeSeasonAwards(id, new SeasonAwardNamesDto { Names = ["Best Rookie", "MVP"] }, CancellationToken.None);
        var drafts = await awards.GetStaffSeasonAwards(id, CancellationToken.None);
        var published = await awards.PublishSeasonAwards(id, new SeasonAwardNamesDto { Names = ["MVP"] }, CancellationToken.None);
        var withdrawn = await awards.WithdrawSeasonAwards(id, new SeasonAwardNamesDto(), CancellationToken.None);
        await awards.RemoveSeasonAward(id, "MVP", CancellationToken.None);
        var suggestions = await awards.GetSuggestedSeasonAwards(id, CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(drafts.Select(a => a.Name), Is.EqualTo(new List<string> { "Best Rookie", "MVP" }));
            Assert.That(published.Names, Is.EqualTo(new List<string> { "MVP" }));
            Assert.That(withdrawn.Names, Is.EqualTo(new List<string> { "MVP" }));
            Assert.That((await awards.GetStaffSeasonAwards(id, CancellationToken.None)).Select(a => a.Name), Is.EqualTo(new List<string> { "Best Rookie" }));
            Assert.That(suggestions, Is.Empty);
        }
    }

    [Test]
    public async Task Staff_SetUp_Open_Move_Close_AndReadTheVoting_ThroughTheVotingApi()
    {
        var voting = Voting();
        var id = _season.SeasonID;
        var closes = DateTime.UtcNow.AddDays(2);

        await voting.SetUpSeasonAwardVote(id, new SetUpAwardVoteRequestDto { Name = "MVP", Candidates = AwardCandidates.Player }, CancellationToken.None);
        await voting.SetUpSeasonAwardVote(id, new SetUpAwardVoteRequestDto { Name = "Rookie", Candidates = AwardCandidates.Player }, CancellationToken.None);
        await voting.RemoveSeasonAwardVote(id, "Rookie", CancellationToken.None);
        var notOpened = await voting.GetSeasonAwardVoting(id, CancellationToken.None);
        await voting.OpenSeasonAwardVoting(id, new AwardVotingCloseRequestDto { ClosesAt = closes }, CancellationToken.None);
        await voting.ChangeSeasonAwardVotingClose(id, new AwardVotingCloseRequestDto { ClosesAt = closes.AddDays(1) }, CancellationToken.None);
        var open = await voting.GetSeasonAwardVoting(id, CancellationToken.None);
        await voting.CloseSeasonAwardVoting(id, CancellationToken.None);
        var closed = await voting.GetSeasonAwardVoting(id, CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(notOpened.Stage, Is.EqualTo(AwardVotingStage.NotOpened));
            Assert.That(notOpened.Awards.Select(a => a.Name), Is.EqualTo(new List<string> { "MVP" }));
            Assert.That((open.Stage, open.ClosesAt), Is.EqualTo((AwardVotingStage.Open, closes.AddDays(1))));
            Assert.That(closed.Stage, Is.EqualTo(AwardVotingStage.Closed));
        }
    }

    [Test]
    public async Task APlayerVotes_ReadsTheirOwnChoices_AndNoCountOrOtherVoteIsInTheAnswer()
    {
        await Voting().SetUpSeasonAwardVote(_season.SeasonID, new SetUpAwardVoteRequestDto { Name = "MVP", Candidates = AwardCandidates.Player }, CancellationToken.None);
        await Voting().OpenSeasonAwardVoting(_season.SeasonID, new AwardVotingCloseRequestDto { ClosesAt = DateTime.UtcNow.AddDays(1) }, CancellationToken.None);

        await Voting(_alpha.Id).CastAwardVote(_season.SeasonID, new CastAwardVoteRequestDto { Award = "MVP", UserID = _bravo.Id }, CancellationToken.None);
        var mine = (await Voting(_alpha.Id).GetMyAwardVoting(_season.SeasonID, CancellationToken.None)).Value!;
        var theirs = (await Voting(_bravo.Id).GetMyAwardVoting(_season.SeasonID, CancellationToken.None)).Value!;
        var nobody = (await Voting(0).GetMyAwardVoting(_season.SeasonID, CancellationToken.None)).Value!;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(mine.CanVote, Is.True);
            Assert.That(mine.Awards.Single().MyUserID, Is.EqualTo(_bravo.Id));
            Assert.That(theirs.Awards.Single().MyUserID, Is.Null, "Bravo sees nothing of Alpha's vote");
            Assert.That(nobody.CanVote, Is.False);
        }
    }

    [Test]
    public async Task TheReadingTool_GivesAPlayerTheirOwnBallot_AndIsRefusedInAPublicChannel()
    {
        await Voting().SetUpSeasonAwardVote(_season.SeasonID, new SetUpAwardVoteRequestDto { Name = "MVP", Candidates = AwardCandidates.Player }, CancellationToken.None);
        await Voting().OpenSeasonAwardVoting(_season.SeasonID, new AwardVotingCloseRequestDto { ClosesAt = DateTime.UtcNow.AddDays(1) }, CancellationToken.None);
        var visibility = new SeasonVisibility(Db);
        var seasons = new SeasonService(Db, new SeasonStatsService(Db), visibility);
        var voting = new SeasonAwardVotingService(Db, _locks);
        var player = new ToolCaller(_alpha.Id, [SiteRoles.Player]);

        var ballot = await new AwardVotingReadTools(player, voting, seasons, visibility).GetAwardVoting(_season.SeasonID);
        var refused = await Assert.ThrowsAsync<ToolException>(() => new AwardVotingReadTools(player with { InPublic = true }, voting, seasons, visibility).GetAwardVoting(_season.SeasonID));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(ballot.Awards.Select(a => a.Name), Is.EqualTo(new List<string> { "MVP" }));
            Assert.That(refused!.Message, Does.Contain("yours alone"));
        }
    }

    [Test]
    public async Task AUserMerge_MovesAVotersVoteAndTheVotesForThem_NothingIsCountedOrShown()
    {
        await Voting().SetUpSeasonAwardVote(_season.SeasonID, new SetUpAwardVoteRequestDto { Name = "MVP", Candidates = AwardCandidates.Player }, CancellationToken.None);
        await Voting().OpenSeasonAwardVoting(_season.SeasonID, new AwardVotingCloseRequestDto { ClosesAt = DateTime.UtcNow.AddDays(1) }, CancellationToken.None);
        await Voting(_alpha.Id).CastAwardVote(_season.SeasonID, new CastAwardVoteRequestDto { Award = "MVP", UserID = _bravo.Id }, CancellationToken.None);
        var kept = await AddUser(9, "Kept");
        Db.ChangeTracker.Clear();

        var season = await Db.Seasons.WithVoting().SingleAsync(s => s.SeasonID == _season.SeasonID);
        var changed = season.MergeVotes(_alpha.Id, kept.Id) + season.MergeVotes(_bravo.Id, kept.Id);
        await Db.SaveChangesAsync();

        Db.ChangeTracker.Clear();
        var vote = await Db.Set<SeasonAwardVote>().SingleAsync();
        Assert.That((changed, vote.VoterUserID, vote.CandidateUserID), Is.EqualTo((2, kept.Id, kept.Id)));
    }
}
