using GrifballWebApp.Application.Historical;
using GrifballWebApp.Application.Profile;
using GrifballWebApp.Application.Test.TestDoubles;
using GrifballWebApp.Domain.Archive;
using GrifballWebApp.Domain.Players;
using GrifballWebApp.Domain.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;

namespace GrifballWebApp.Application.Test;

[TestFixture]
internal sealed class GamertagClaimServiceUnitTests : ApplicationDbContextTests
{
    private static readonly DateTime Now = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private IUserMergeService _mergeService = null!;
    private ICurrentUserService _currentUser = null!;
    private FakeTimeProvider _time = null!;
    private GamertagClaimService _service = null!;

    [SetUp]
    public void SetUp()
    {
        _mergeService = Substitute.For<IUserMergeService>();
        _currentUser = Substitute.For<ICurrentUserService>();
        _currentUser.GetCurrentUserId().Returns(9);
        _time = new FakeTimeProvider(Now);
        _service = new GamertagClaimService(Context, _mergeService, _currentUser, _time);
    }

    private async Task<User> SeedPlaceholder(string gamertag = "OldName", int id = 100)
    {
        var placeholder = User.Seed(userName: $"historical:{gamertag}", displayName: gamertag, isDummyUser: true, id: id);
        Context.Users.Add(placeholder);
        await Context.SaveChangesAsync();
        return placeholder;
    }

    private async Task SeedXboxUser(long xuid, string gamertag)
    {
        Context.XboxUsers.Add(XboxUser.FromXbox(xuid, gamertag));
        await Context.SaveChangesAsync();
    }

    /// <summary>A roster-match suggestion, with the Xbox account and the placeholder it points at (both foreign keys
    /// SQLite enforces) seeded alongside it.</summary>
    private async Task<GamertagClaim> SeedRosterMatchClaim(long xboxUserID, string gamertag, int placeholderUserID)
    {
        await SeedXboxUser(xboxUserID, gamertag);
        await SeedPlaceholder(gamertag, placeholderUserID);
        var claim = GamertagClaim.Suggest(GamertagClaimKind.RosterMatch, xboxUserID, gamertag, gamertag.ToUpperInvariant(), placeholderUserID);
        Context.GamertagClaims.Add(claim);
        await Context.SaveChangesAsync();
        return claim;
    }

    [Test]
    public async Task List_FiltersByStatus()
    {
        var pending = await SeedRosterMatchClaim(1, "Alpha", 100);
        var approved = await SeedRosterMatchClaim(2, "Bravo", 101);
        approved.Approve(9, Now);
        await Context.SaveChangesAsync();

        var result = await _service.List(GamertagClaimStatus.Pending, ct: CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Has.Count.EqualTo(1));
            Assert.That(result[0].Gamertag, Is.EqualTo(pending.Gamertag));
        }
    }

    [Test]
    public async Task List_FiltersByKind()
    {
        var roster = await SeedRosterMatchClaim(1, "Alpha", 100);
        await SeedXboxUser(2, "Bravo");
        await SeedPlaceholder("Bravo", 101);
        Context.GamertagClaims.Add(GamertagClaim.FromXuidLookup(2, "Bravo", "BRAVO", 101, "Bravo", Now));
        await Context.SaveChangesAsync();

        var result = await _service.List(null, GamertagClaimKind.RosterMatch, CancellationToken.None);

        Assert.That(result.Select(c => c.GamertagClaimID), Is.EqualTo(new[] { roster.GamertagClaimID }));
    }

    [Test]
    public async Task List_NamesTheUserApprovingWouldMergeThePlaceholderInto()
    {
        var held = await SeedRosterMatchClaim(1, "Alpha", 100);
        Context.Users.Add(User.Seed(userName: "holder", displayName: "Holder", xboxUser: await Context.XboxUsers.SingleAsync(x => x.XboxUserID == 1), id: 50));
        await Context.SaveChangesAsync();
        var unheld = await SeedRosterMatchClaim(2, "Bravo", 101);

        var result = await _service.List(GamertagClaimStatus.Pending, null, CancellationToken.None);

        var intoHolder = result.Single(c => c.GamertagClaimID == held.GamertagClaimID);
        var intoNobody = result.Single(c => c.GamertagClaimID == unheld.GamertagClaimID);
        using (Assert.EnterMultipleScope())
        {
            Assert.That((intoHolder.MergeIntoUserID, intoHolder.UserName), Is.EqualTo(((int?)50, "Holder")));
            Assert.That((intoNobody.MergeIntoUserID, intoNobody.UserName), Is.EqualTo(((int?)null, (string?)null)), "approving ties the placeholder to the account instead");
        }
    }

    [Test]
    public async Task Reopen_ARejectedClaim_IsPendingAgain()
    {
        var claim = await SeedRosterMatchClaim(1, "Alpha", 100);
        await _service.Reject(claim.GamertagClaimID, "not them", CancellationToken.None);

        await _service.Reopen(claim.GamertagClaimID, CancellationToken.None);

        var reread = await Context.GamertagClaims.AsNoTracking().SingleAsync();
        Assert.That((reread.Status, reread.DecidedAt, reread.RejectionReason), Is.EqualTo((GamertagClaimStatus.Pending, (DateTime?)null, (string?)null)));
    }

    [Test]
    public async Task Reopen_WhenTheSameClaimIsOpenAgain_IsAConflict_AndChangesNothing()
    {
        var rejected = await SeedRosterMatchClaim(1, "Alpha", 100);
        await _service.Reject(rejected.GamertagClaimID, null, CancellationToken.None);
        var again = GamertagClaim.Suggest(GamertagClaimKind.RosterMatch, 1, "Alpha", "ALPHA", 100);
        Context.GamertagClaims.Add(again);
        await Context.SaveChangesAsync();

        var ex = await Assert.ThrowsAsync<GamertagClaimConflictException>(() => _service.Reopen(rejected.GamertagClaimID, CancellationToken.None));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(ex!.Message, Does.Contain($"claim {again.GamertagClaimID}"));
            Assert.That((await Context.GamertagClaims.AsNoTracking().SingleAsync(c => c.GamertagClaimID == rejected.GamertagClaimID)).Status, Is.EqualTo(GamertagClaimStatus.Rejected));
        }
    }

    [TestCase(true, TestName = "Reopen_APlaceholderLinkedToAnXboxAccountSince_IsRefused")]
    [TestCase(false, TestName = "Reopen_APlaceholderAStandingMergeTookSince_IsRefused")]
    public async Task Reopen_APlaceholderSettledSince_IsRefused(bool linked)
    {
        // A merge or another claim's approval settled the placeholder: approving this one now would write the gamertag
        // where that decision said it doesn't belong
        var claim = await SeedRosterMatchClaim(1, "Alpha", 100);
        await _service.Reject(claim.GamertagClaimID, null, CancellationToken.None);
        if (linked)
        {
            (await Context.Users.SingleAsync(u => u.Id == 100)).TieToXbox(1);
        }
        else
        {
            Context.Users.Add(User.Seed(userName: "target", id: 50));
            Context.UserMerges.Add(UserMerge.Record(Now, MergeTrigger.Manual, 9, null, 100, "historical:Alpha", 50, "target", "{}", 0, 0, 0));
        }
        await Context.SaveChangesAsync();

        var ex = await Assert.ThrowsAsync<GamertagClaimException>(() => _service.Reopen(claim.GamertagClaimID, CancellationToken.None));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(ex!.Message, Does.Contain("was merged, deleted or linked to an Xbox account since"));
            Assert.That((await Context.GamertagClaims.AsNoTracking().SingleAsync()).Status, Is.EqualTo(GamertagClaimStatus.Rejected));
        }
    }

    [Test]
    public async Task Reopen_ATwinReopenedBetweenTheCheckAndTheSave_IsAConflict_NotAnError()
    {
        // Two rejected copies of one claim; a second sysadmin reopens the other just as this reopen saves
        var mine = await SeedRosterMatchClaim(1, "Alpha", 100);
        await _service.Reject(mine.GamertagClaimID, null, CancellationToken.None);
        var twin = GamertagClaim.Suggest(GamertagClaimKind.RosterMatch, 1, "Alpha", "ALPHA", 100);
        twin.Reject(null, 9, Now);
        Context.GamertagClaims.Add(twin);
        await Context.SaveChangesAsync();
        await using var racing = Context.NewContextLike(new BeforeFirstSave(async ct =>
        {
            await using var other = Context.NewContextLike();
            var theirs = await other.GamertagClaims.SingleAsync(c => c.GamertagClaimID == twin.GamertagClaimID, ct);
            theirs.Reopen(placeholderUndecided: true, []);
            await other.SaveChangesAsync(ct);
        }));
        var service = new GamertagClaimService(racing, _mergeService, _currentUser, _time);

        var ex = await Assert.ThrowsAsync<GamertagClaimConflictException>(() => service.Reopen(mine.GamertagClaimID, CancellationToken.None));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(ex!.Message, Does.Contain("meanwhile"));
            Assert.That((await Context.GamertagClaims.AsNoTracking().SingleAsync(c => c.GamertagClaimID == mine.GamertagClaimID)).Status,
                Is.EqualTo(GamertagClaimStatus.Rejected));
        }
    }

    [Test]
    public async Task Reopen_AClaimWhosePlaceholderIsGone_IsRefused()
    {
        Context.Users.Add(User.Seed(userName: "claimant", id: 30));
        await Context.SaveChangesAsync();
        var gone = GamertagClaim.ClaimedByUser(30, "Old Me", "OLD ME");
        gone.Reject(null, 9, Now);
        Context.GamertagClaims.Add(gone);
        await Context.SaveChangesAsync();

        var ex = await Assert.ThrowsAsync<GamertagClaimException>(() => _service.Reopen(gone.GamertagClaimID, CancellationToken.None));

        Assert.That(ex!.Message, Does.Contain("there is nothing left to decide"));
    }

    [Test]
    public async Task List_APlaceholderThatIsTheAccountsUserAlready_MergesIntoNoOne()
    {
        Context.XboxUsers.Add(XboxUser.FromXbox(1, "Alpha"));
        await Context.SaveChangesAsync();
        Context.Users.Add(User.Seed(userName: "historical:Alpha", displayName: "Alpha", isDummyUser: true, xboxUser: await Context.XboxUsers.SingleAsync(), id: 100));
        Context.GamertagClaims.Add(GamertagClaim.FromXuidLookup(1, "Alpha", "ALPHA", 100, "Alpha", Now));
        await Context.SaveChangesAsync();

        var listed = (await _service.List(GamertagClaimStatus.Pending, ct: CancellationToken.None)).Single();

        Assert.That((listed.UserID, listed.MergeIntoUserID), Is.EqualTo(((int?)100, (int?)null)));
    }

    [Test]
    public async Task Reopen_AClaimNotRejected_IsAConflict_OneNotThereIsRefused()
    {
        // Not rejected (any more): someone reopened or decided it first, so the page shows the list as it is now
        var pending = await SeedRosterMatchClaim(1, "Alpha", 100);

        var notRejected = await Assert.ThrowsAsync<GamertagClaimConflictException>(() => _service.Reopen(pending.GamertagClaimID, CancellationToken.None));
        var missing = await Assert.ThrowsAsync<GamertagClaimException>(() => _service.Reopen(999, CancellationToken.None));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(notRejected!.Message, Is.EqualTo($"Claim {pending.GamertagClaimID} isn't rejected (any more)"));
            Assert.That(missing!.Message, Is.EqualTo("There is no claim 999"));
        }
    }

    [Test]
    public async Task List_NoFilter_ReturnsAll()
    {
        await SeedRosterMatchClaim(1, "Alpha", 100);

        var result = await _service.List(null, ct: CancellationToken.None);

        Assert.That(result, Has.Count.EqualTo(1));
    }

    [Test]
    public async Task Reject_NotFound_Throws()
    {
        var ex = await Assert.ThrowsAsync<GamertagClaimException>(() => _service.Reject(999, "nope", CancellationToken.None));
        Assert.That(ex!.Message, Does.Contain("999"));
    }

    [Test]
    public async Task Reject_Pending_Rejects()
    {
        var claim = await SeedRosterMatchClaim(1, "Alpha", 100);

        await _service.Reject(claim.GamertagClaimID, "not a match", CancellationToken.None);

        Context.ChangeTracker.Clear();
        var reread = await Context.GamertagClaims.SingleAsync();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(reread.Status, Is.EqualTo(GamertagClaimStatus.Rejected));
            Assert.That(reread.RejectionReason, Is.EqualTo("not a match"));
            Assert.That(reread.DecidedByUserID, Is.EqualTo(9));
        }
    }

    [Test]
    public async Task Reject_AlreadyRejected_Throws()
    {
        var claim = await SeedRosterMatchClaim(1, "Alpha", 100);
        await _service.Reject(claim.GamertagClaimID, null, CancellationToken.None);

        var ex = await Assert.ThrowsAsync<GamertagClaimException>(() => _service.Reject(claim.GamertagClaimID, null, CancellationToken.None));
        Assert.That(ex!.Message, Does.Contain("already rejected"));
    }

    [Test]
    public async Task Approve_NotFound_Throws()
    {
        var ex = await Assert.ThrowsAsync<GamertagClaimException>(() => _service.Approve(999, CancellationToken.None));
        Assert.That(ex!.Message, Does.Contain("999"));
    }

    [Test]
    public async Task Approve_AlreadyApproved_Throws()
    {
        var claim = await SeedRosterMatchClaim(1, "Alpha", 100);
        claim.Approve(9, Now);
        await Context.SaveChangesAsync();

        var ex = await Assert.ThrowsAsync<GamertagClaimException>(() => _service.Approve(claim.GamertagClaimID, CancellationToken.None));
        Assert.That(ex!.Message, Does.Contain("already approved"));
    }

    [Test]
    public async Task Approve_UserClaim_MergesPlaceholderIntoClaimant()
    {
        var placeholder = await SeedPlaceholder("OldName", 100);
        var claimant = User.Seed(userName: "claimant", displayName: "Claimant", id: 5);
        Context.Users.Add(claimant);
        var claim = GamertagClaim.ClaimedByUser(claimantUserID: 5, xboxUserID: null, gamertag: "OldName", normalizedGamertag: "OLDNAME",
            placeholderUserID: 100, firstSeen: null, lastSeen: null);
        Context.GamertagClaims.Add(claim);
        await Context.SaveChangesAsync();

        await _service.Approve(claim.GamertagClaimID, CancellationToken.None);

        Context.ChangeTracker.Clear();
        var reread = await Context.GamertagClaims.SingleAsync();
        Assert.That(reread.Status, Is.EqualTo(GamertagClaimStatus.Approved));
        await _mergeService.Received().Merge(5, 100, Arg.Is<MergeOptions>(o => o.Trigger == MergeTrigger.UserClaim), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task Approve_XuidLookup_NoOwner_TiesPlaceholderToAccount()
    {
        var xbox = XboxUser.FromXbox(777, "NewHolder");
        Context.XboxUsers.Add(xbox);
        var placeholder = await SeedPlaceholder("OldName", 100);
        var claim = GamertagClaim.FromXuidLookup(777, "OldName", "OLDNAME", 100, "NewHolder", Now);
        Context.GamertagClaims.Add(claim);
        await Context.SaveChangesAsync();

        await _service.Approve(claim.GamertagClaimID, CancellationToken.None);

        Context.ChangeTracker.Clear();
        var reread = await Context.GamertagClaims.SingleAsync();
        Assert.That(reread.Status, Is.EqualTo(GamertagClaimStatus.Approved));
        var reloadedPlaceholder = await Context.Users.FindAsync(100);
        Assert.That(reloadedPlaceholder!.XboxUserID, Is.EqualTo(777L));
        await _mergeService.DidNotReceiveWithAnyArgs().Merge(default, default, default, default);
    }

    [Test]
    public async Task Approve_RejectsTheOtherPendingClaimsOnThePlaceholder_AsDuplicates_SayingWhichWasApproved()
    {
        // A roster match and an Xbox lookup on one placeholder: approving the lookup settles the placeholder, so the roster
        // match is rejected, with the reason shown on the page instead of nothing
        await SeedXboxUser(777, "NewHolder");
        await SeedXboxUser(888, "Guessed");
        await SeedPlaceholder("OldName", 100);
        await SeedPlaceholder("Other", 101);
        var lookup = GamertagClaim.FromXuidLookup(777, "OldName", "OLDNAME", 100, "NewHolder", Now);
        var guess = GamertagClaim.Suggest(GamertagClaimKind.RosterMatch, 888, "OldName", "OLDNAME", 100);
        var elsewhere = GamertagClaim.Suggest(GamertagClaimKind.RosterMatch, 777, "Other", "OTHER", 101);
        Context.GamertagClaims.AddRange(lookup, guess, elsewhere);
        await Context.SaveChangesAsync();

        await _service.Approve(lookup.GamertagClaimID, CancellationToken.None);

        Context.ChangeTracker.Clear();
        var claims = await Context.GamertagClaims.AsNoTracking().ToDictionaryAsync(c => c.GamertagClaimID);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(claims[guess.GamertagClaimID].Status, Is.EqualTo(GamertagClaimStatus.Rejected));
            Assert.That(claims[guess.GamertagClaimID].RejectionReason, Is.EqualTo($"Duplicate: claim {lookup.GamertagClaimID} on the same placeholder was approved"));
            Assert.That(claims[elsewhere.GamertagClaimID].Status, Is.EqualTo(GamertagClaimStatus.Pending), "another placeholder's claim is left alone");
        }
    }

    [Test]
    public async Task Approve_XuidLookup_OfAnAccountSomeoneSignsInWith_IsAConflict()
    {
        Context.XboxUsers.Add(XboxUser.FromXbox(777, "NewHolder"));
        var person = User.Seed(userName: "person", id: 7);
        Context.Users.Add(person);
        await SeedPlaceholder("OldName", 100);
        Context.UserLogins.Add(new UserLogin { UserId = 7, LoginProvider = "Xbox", ProviderKey = "777" });
        var claim = GamertagClaim.FromXuidLookup(777, "OldName", "OLDNAME", 100, "NewHolder", Now);
        Context.GamertagClaims.Add(claim);
        await Context.SaveChangesAsync();

        await Assert.ThrowsAsync<GamertagClaimConflictException>(() => _service.Approve(claim.GamertagClaimID, CancellationToken.None));
    }

    [Test]
    public async Task AddHistory_NoSuchAccount_Throws()
    {
        var request = new AddGamertagHistoryRequest { XboxUserID = 123, Gamertag = "Gamertag" };

        var ex = await Assert.ThrowsAsync<GamertagClaimException>(() => _service.AddHistory(request, CancellationToken.None));
        Assert.That(ex!.Message, Does.Contain("123"));
    }

    [Test]
    public async Task AddHistory_Success_RecordsPastGamertag()
    {
        var xbox = XboxUser.FromXbox(123, "CurrentName");
        Context.XboxUsers.Add(xbox);
        await Context.SaveChangesAsync();
        var request = new AddGamertagHistoryRequest { XboxUserID = 123, Gamertag = "OldName", Note = "known from season 1" };

        await _service.AddHistory(request, CancellationToken.None);

        var past = await _service.PastGamertags(123, null, CancellationToken.None);
        Assert.That(past!.PastGamertags.Single().Gamertag, Is.EqualTo("OldName"));
    }

    [Test]
    public async Task PastGamertags_NoSuchAccount_ReturnsNull()
    {
        var result = await _service.PastGamertags(999, null, CancellationToken.None);

        Assert.That(result, Is.Null);
    }

    [Test]
    public async Task RemoveHistory_NotFound_Throws()
    {
        var ex = await Assert.ThrowsAsync<GamertagClaimException>(() => _service.RemoveHistory(999, CancellationToken.None));
        Assert.That(ex!.Message, Does.Contain("999"));
    }

    [Test]
    public async Task RemoveHistory_Manual_Removes()
    {
        var xbox = XboxUser.FromXbox(123, "CurrentName");
        Context.XboxUsers.Add(xbox);
        await Context.SaveChangesAsync();
        await _service.AddHistory(new AddGamertagHistoryRequest { XboxUserID = 123, Gamertag = "OldName" }, CancellationToken.None);
        var historyId = (await _service.PastGamertags(123, null, CancellationToken.None))!.PastGamertags.Single().XboxGamertagHistoryID;

        await _service.RemoveHistory(historyId, CancellationToken.None);

        var past = await _service.PastGamertags(123, null, CancellationToken.None);
        Assert.That(past!.PastGamertags, Is.Empty);
    }
}
