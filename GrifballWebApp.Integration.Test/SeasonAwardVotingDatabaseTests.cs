using GrifballWebApp.Application.Dtos;
using GrifballWebApp.Application.EventOrganizer;
using GrifballWebApp.Application.Profile;
using GrifballWebApp.Application.Seasons;
using GrifballWebApp.Domain.League;
using GrifballWebApp.Domain.Shared;
using GrifballWebApp.Domain.Players;
using GrifballWebApp.Infrastructure;
using GrifballWebApp.Infrastructure.Teams;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using GrifballWebApp.Application.Queries;

namespace GrifballWebApp.Integration.Test;

/// <summary>
/// The season's award voting on a real database, with the season's lock of that provider: a vote cast as staff close the voting is
/// counted or refused (never accepted and lost), two staff closing at once close once, and a user merge with votes moves them without
/// the merge record keeping who voted for whom.
/// </summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class SeasonAwardVotingDatabaseTests
{
    private GrifballContext _context = null!;
    private Season _season = null!;
    private User[] _players = null!;

    [SetUp]
    public async Task SetUp()
    {
        _context = await TestDatabase.NewGrifballContext();
        _season = await _context.AddDraftSeason("Voting");
        // Awards come after the season: it ended yesterday
        _season.WithDates(seasonStart: DateTime.UtcNow.AddDays(-30), seasonEnd: DateTime.UtcNow.AddDays(-1));
        await _context.SaveChangesAsync();
        _players = [await _context.AddUser("a", "Alpha"), await _context.AddUser("b", "Bravo"), await _context.AddUser("c", "Charlie"), await _context.AddUser("d", "Delta")];
        await _context.AddTeam(_season, "Red", _players[0], 1, _players[1]);
        await _context.AddTeam(_season, "Blue", _players[2], 2, _players[3]);
        await using var staff = _context.NewContextLike();
        var voting = Voting(staff);
        await voting.SetUpAsync(_season.SeasonID, new SetUpAwardVoteRequestDto { Name = "MVP", Candidates = AwardCandidates.Player });
        await voting.OpenAsync(_season.SeasonID, DateTime.UtcNow.AddDays(2));
        // A vote already in: Alpha for Bravo
        await voting.CastAsync(_season.SeasonID, _players[0].Id, new CastAwardVoteRequestDto { Award = "MVP", UserID = _players[1].Id });
    }

    [TearDown]
    public async Task TearDown() => await _context.DropDatabaseAndDispose();

    private static SeasonAwardVotingService Voting(GrifballContext context) => new(context, new ContextDatabaseLocks(context));

    private async Task<List<string>> Winners()
    {
        await using var fresh = _context.NewContextLike();
        return await fresh.Seasons.Awards().Where(a => a.SeasonID == _season.SeasonID).Select(a => a.WinnerName).OrderBy(n => n).ToListAsync();
    }

    [Test]
    public async Task AVoteCastAsStaffClose_IsCounted_OrRefused_NeverAcceptedAndLost()
    {
        await using var staff = _context.NewContextLike();
        await using var voter = _context.NewContextLike();

        var results = await Task.WhenAll(
            Run(() => Voting(staff).CloseAsync(_season.SeasonID)),
            Run(() => Voting(voter).CastAsync(_season.SeasonID, _players[2].Id, new CastAwardVoteRequestDto { Award = "MVP", UserID = _players[3].Id })));

        var winners = await Winners();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(results[0], Is.Null, "Staff's close goes through");
            Assert.That(winners.Contains("Delta"), Is.EqualTo(results[1] is null), "Delta won with Charlie's vote exactly when it was accepted");
            Assert.That(winners, Does.Contain("Bravo"));
        }
    }

    [Test]
    public async Task TwoStaffClosingAtOnce_CloseOnce_AndTheOtherIsTold()
    {
        await using var one = _context.NewContextLike();
        await using var two = _context.NewContextLike();

        var results = await Task.WhenAll(Run(() => Voting(one).CloseAsync(_season.SeasonID)), Run(() => Voting(two).CloseAsync(_season.SeasonID)));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(results.Count(r => r is null), Is.EqualTo(1));
            Assert.That(results.Single(r => r is not null), Is.EqualTo("Voting isn't open."));
            Assert.That(await Winners(), Is.EqualTo(new List<string> { "Bravo" }));
        }
    }

    // A command reads first and changes second on one context (/vote cast, /admin awards reopen): what it read must not outlive the lock

    [Test]
    public async Task AVoterWhoReadTheBallotBeforeStaffClosedIt_IsRefused()
    {
        await using var voter = _context.NewContextLike();
        await using var staff = _context.NewContextLike();
        var voting = Voting(voter);
        await voting.GetMineAsync(_season.SeasonID, _players[2].Id);
        await Voting(staff).CloseAsync(_season.SeasonID);

        var refused = await Run(() => voting.CastAsync(_season.SeasonID, _players[2].Id, new CastAwardVoteRequestDto { Award = "MVP", UserID = _players[3].Id }));

        Assert.That(refused, Is.EqualTo("Voting on awards is closed."));
    }

    [Test]
    public async Task ReopeningWhatWasReadBeforeItWasPublished_StillNeedsTheConfirmation()
    {
        await using var one = _context.NewContextLike();
        await using var other = _context.NewContextLike();
        var voting = Voting(one);
        await voting.CloseAsync(_season.SeasonID);
        await voting.GetAsync(_season.SeasonID);
        await new SeasonAwardService(other, new GrifballWebApp.Application.Stats.SeasonStatsService(other), new ContextDatabaseLocks(other)).PublishAsync(_season.SeasonID, null);

        var refused = await Run(() => voting.ReopenAsync(_season.SeasonID, DateTime.UtcNow.AddDays(2), confirmAnnounced: false));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(refused, Does.StartWith("The winners of MVP are announced already."));
            Assert.That(await Winners(), Is.EqualTo(new List<string> { "Bravo" }));
        }
    }

    [Test]
    public async Task AReopenedVote_WaitsBesideTheAnnouncedWinnersOnTheDatabase_AndPublishingReplacesThem()
    {
        await using var staff = _context.NewContextLike();
        var voting = Voting(staff);
        var awards = new SeasonAwardService(staff, new GrifballWebApp.Application.Stats.SeasonStatsService(staff), new ContextDatabaseLocks(staff));
        await voting.CloseAsync(_season.SeasonID);
        await awards.PublishAsync(_season.SeasonID, null);

        await voting.ReopenAsync(_season.SeasonID, DateTime.UtcNow.AddDays(2), confirmAnnounced: true);
        // Charlie's vote for Delta ties Alpha's for Bravo: Bravo is in both the announced award and the new one
        await voting.CastAsync(_season.SeasonID, _players[2].Id, new CastAwardVoteRequestDto { Award = "MVP", UserID = _players[3].Id });
        // A reopened vote ends at its closing time alone: the job's count, three days on
        var later = new FakeTimeProvider(DateTimeOffset.UtcNow.AddDays(3));
        await new SeasonAwardVotingService(staff, new ContextDatabaseLocks(staff), later).CloseDueAsync();
        var waiting = await Winners();
        await awards.PublishAsync(_season.SeasonID, null);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(waiting, Is.EqualTo(new List<string> { "Bravo", "Bravo", "Delta" }));
            Assert.That(await Winners(), Is.EqualTo(new List<string> { "Bravo", "Delta" }));
        }
    }

    [Test]
    public async Task AUserMergeWithVotes_MovesThem_AndTheMergeRecordNeverSaysWhoVotedForWhom()
    {
        var kept = await _context.AddUser("kept", "Kept");
        var time = TimeProvider.System;
        var merges = new UserMergeService(_context, Substitute.For<ICurrentUserService>(), time, new ContextDatabaseLocks(_context));
        var audit = new UserMergeAuditService(_context, time, Substitute.For<ICurrentUserService>());

        // Alpha voted for Bravo: merging Alpha into Kept moves the vote, and merging Bravo moves the vote for them
        await merges.Merge(kept.Id, _players[0].Id);
        await merges.Merge(kept.Id, _players[1].Id);

        await using var fresh = _context.NewContextLike();
        var vote = await fresh.Set<SeasonAwardVote>().AsNoTracking().SingleAsync();
        var records = await fresh.UserMerges.AsNoTracking().ToListAsync();
        var detail = await audit.Get(records[0].UserMergeID);
        using (Assert.EnterMultipleScope())
        {
            Assert.That((vote.VoterUserID, vote.CandidateUserID), Is.EqualTo((kept.Id, kept.Id)));
            Assert.That(records.Select(r => r.Manifest), Has.All.Not.Contain("SeasonAwardVote").And.Not.Contain("VoterUserID").And.Not.Contain("CandidateUserID"));
            Assert.That(System.Text.Json.JsonSerializer.Serialize(detail), Does.Not.Contain("SeasonAwardVote"));
        }

        // The merge is undone: the user is back, and the vote stays with the user kept (what undo records is not who voted)
        await audit.Undo(records[1].UserMergeID, "wrong person");
        await using var after = _context.NewContextLike();
        Assert.That(await after.Users.AnyAsync(u => u.Id == _players[1].Id), Is.True);
    }

    /// <summary>The refusal's words, or null when it went through.</summary>
    private static async Task<string?> Run(Func<Task> action)
    {
        try
        {
            await action();
            return null;
        }
        catch (SeasonRefusedException e)
        {
            return e.Message;
        }
    }
}
