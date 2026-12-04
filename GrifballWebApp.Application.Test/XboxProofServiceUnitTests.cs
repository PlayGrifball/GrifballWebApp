using GrifballWebApp.Application.HaloInfinite;
using GrifballWebApp.Application.Historical;
using GrifballWebApp.Application.Identity;
using GrifballWebApp.Application.Profile;
using GrifballWebApp.Application.Queries;
using GrifballWebApp.Domain.Archive;
using GrifballWebApp.Domain.Shared;
using GrifballWebApp.Application.Test.TestDoubles;
using GrifballWebApp.Domain.Players;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace GrifballWebApp.Application.Test;

/// <summary>
/// XboxProofService: a proven Xbox account is tied to the user and verified, a holder nobody signs in to is merged in, and
/// everything that is somebody else's or a sysadmin's call is refused, changing nothing.
/// </summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
internal sealed class XboxProofServiceUnitTests : ApplicationDbContextTests
{
    private const long Xuid = 100;
    private static readonly DateTime Now = new(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);

    private IGetsertXboxUserService _xboxUsers = null!;
    private XboxProofService _service = null!;

    [SetUp]
    public async Task SetUp()
    {
        Context.XboxUsers.AddRange(XboxUser.FromXbox(Xuid, "Proven"), XboxUser.FromXbox(200, "Typed"));
        await Context.SaveChangesAsync();
        _xboxUsers = Substitute.For<IGetsertXboxUserService>();
        _xboxUsers.GetsertXboxUserByXuid(Xuid, Arg.Any<CancellationToken>())
            .Returns(_ => Context.XboxUsers.FirstAsync(x => x.XboxUserID == Xuid));
        _service = new XboxProofService(Context, _xboxUsers, new UserMergeService(Context, Substitute.For<ICurrentUserService>()),
            new GamertagMatching(Context), new FakeTimeProvider(Now), NullLogger<XboxProofService>.Instance);
    }

    private async Task<User> Add(User user)
    {
        Context.Users.Add(user);
        await Context.SaveChangesAsync();
        return user;
    }

    private Task<User> Reload(int id) => Context.Users.AsNoTracking().FirstAsync(u => u.Id == id);

    [Test]
    public async Task Prove_MergesAPlaceholderHoldingTheAccount()
    {
        var user = await Add(User.Seed(userName: "alice"));
        var placeholder = await Add(User.ImportPlaceholder("historical:Proven", "Proven", Xuid));

        var result = await _service.Prove(user.Id, Xuid);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.Outcome, Is.EqualTo(XboxProofOutcome.Verified));
            Assert.That(await Context.Users.AnyAsync(u => u.Id == placeholder.Id), Is.False);
            Assert.That((await Context.UserMerges.SingleAsync()).Trigger, Is.EqualTo(MergeTrigger.XboxProof));
        }
    }

    [TestCase("password")]
    [TestCase("login")]
    [TestCase("discord")]
    public async Task Prove_RefusesAHolderSomebodySignsInTo(string signIn)
    {
        var user = await Add(User.Seed(userName: "alice"));
        if (signIn == "discord")
            Context.DiscordUsers.Add(DiscordUser.FromDiscord(7, "bob"));
        var holder = await Add(User.Seed(userName: "bob", xboxUserID: Xuid,
            passwordHash: signIn == "password" ? "hash" : null, discordUserID: signIn == "discord" ? 7 : null));
        if (signIn == "login")
        {
            Context.UserLogins.Add(new UserLogin { UserId = holder.Id, LoginProvider = "Discord", ProviderKey = "7" });
            await Context.SaveChangesAsync();
        }

        var result = await _service.Prove(user.Id, Xuid);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.EqualTo(new XboxProofResult(XboxProofOutcome.HeldByAccount, XboxProofService.HeldByAccount)));
            Assert.That((await Reload(user.Id)).XboxUserID, Is.Null);
            Assert.That((await Reload(holder.Id)).XboxUserID, Is.EqualTo(Xuid));
        }
    }

    [Test]
    public async Task Prove_LeavesALockedHolderToASysadmin()
    {
        var user = await Add(User.Seed(userName: "alice"));
        var holder = User.Seed(userName: "historical:Banned", isDummyUser: true, xboxUserID: Xuid);
        holder.LockoutEnd = new DateTimeOffset(Now.AddYears(1));
        await Add(holder);

        var result = await _service.Prove(user.Id, Xuid);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.EqualTo(new XboxProofResult(XboxProofOutcome.Refused, XboxProofService.HolderNeedsSysadmin)));
            Assert.That(await Context.Users.AnyAsync(u => u.Id == holder.Id), Is.True);
        }
    }

    [Test]
    public async Task Prove_RefusesAPlaceholderAsTheUser()
    {
        var placeholder = await Add(User.ImportPlaceholder("historical:Old", "Old", null));

        var result = await _service.Prove(placeholder.Id, Xuid);

        Assert.That(result.Outcome, Is.EqualTo(XboxProofOutcome.Refused));
    }

    [Test]
    public async Task Prove_WhenTheLookupFails_SaysToTryAgain()
    {
        var user = await Add(User.Seed(userName: "alice"));
        _xboxUsers.GetsertXboxUserByXuid(300, Arg.Any<CancellationToken>()).ThrowsAsync(new HttpRequestException("down"));

        var result = await _service.Prove(user.Id, 300);

        Assert.That(result, Is.EqualTo(new XboxProofResult(XboxProofOutcome.Refused, XboxProofService.LookupFailed)));
    }

    [Test]
    public async Task Prove_LeavesAStaffHolderToASysadmin()
    {
        var user = await Add(User.Seed(userName: "alice"));
        var holder = await Add(User.Seed(userName: "historical:Staff", isDummyUser: true, xboxUserID: Xuid));
        var role = new Role { Name = SiteRoles.Commissioner };
        Context.Roles.Add(role);
        await Context.SaveChangesAsync();
        Context.UserRoles.Add(new UserRole { UserId = holder.Id, RoleId = role.Id });
        await Context.SaveChangesAsync();

        var result = await _service.Prove(user.Id, Xuid);

        Assert.That(result.Refusal, Is.EqualTo(XboxProofService.HolderNeedsSysadmin));
    }

    [Test]
    public async Task Prove_LeavesASecondDiscordAccountToASysadmin()
    {
        Context.DiscordUsers.AddRange(DiscordUser.FromDiscord(7, "alice"), DiscordUser.FromDiscord(8, "old"));
        var user = await Add(User.Seed(userName: "alice", discordUserID: 7));
        await Add(User.Seed(userName: "historical:Proven", isDummyUser: true, xboxUserID: Xuid, discordUserID: 8));

        var result = await _service.Prove(user.Id, Xuid);

        Assert.That(result.Refusal, Is.EqualTo(XboxProofService.HolderNeedsSysadmin));
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task Prove_AMergeThatCantBeMade_IsRefused(bool accessToken)
    {
        var user = await Add(User.Seed(userName: "alice"));
        await Add(User.ImportPlaceholder("historical:Proven", "Proven", Xuid));
        var merges = Substitute.For<IUserMergeService>();
        Exception failure = accessToken ? new MergeDeniedToAccessTokenException() : new MergeConflictException("two teams");
        merges.Merge(default, default, default, default).ReturnsForAnyArgs(Task.FromException(failure));
        var service = new XboxProofService(Context, _xboxUsers, merges, new GamertagMatching(Context), new FakeTimeProvider(Now), NullLogger<XboxProofService>.Instance);

        var result = await service.Prove(user.Id, Xuid);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.Outcome, Is.EqualTo(XboxProofOutcome.Refused));
            Assert.That(result.Refusal, Does.Contain(accessToken ? "access token" : "two teams"));
        }
    }

    private XboxProofService With(IUserMergeService merges, Microsoft.Extensions.Logging.ILogger<XboxProofService>? logger = null)
        => new(Context, _xboxUsers, merges, new GamertagMatching(Context), new FakeTimeProvider(Now), logger ?? NullLogger<XboxProofService>.Instance);

    [TestCase(false, TestName = "Prove_AFailureItDoesNotKnow_RollsBackWhatItChanged_ThenFails")]
    [TestCase(true, TestName = "Prove_AFailureAfterTheMergeRolledBackItself_StillFailsWithTheOriginal")]
    public async Task Prove_AFailureItDoesNotKnow_ForgetsWhatItChanged_ThenFails(bool mergeRolledBack)
    {
        var user = await Add(User.Seed(userName: "alice"));
        await Add(User.ImportPlaceholder("historical:Proven", "Proven", Xuid));
        var merges = Substitute.For<IUserMergeService>();
        merges.Merge(default, default, default, default).ReturnsForAnyArgs(async _ =>
        {
            if (mergeRolledBack)
                await Context.RollbackTransactionAsync();
            throw new InvalidOperationException("boom");
        });

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => With(merges).Prove(user.Id, Xuid));

        var tracked = Context.ChangeTracker.Entries().Count();
        var tied = (await Reload(user.Id)).XboxUserID;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(error!.Message, Is.EqualTo("boom"));
            Assert.That(tracked, Is.Zero);
            Assert.That(tied, Is.Null);
        }
    }

    [TestCase(null, XboxProofOutcome.Verified, Xuid, Description = "No Xbox account: it is their main one")]
    [TestCase(Xuid, XboxProofOutcome.Verified, Xuid, Description = "Theirs already")]
    [TestCase(200L, XboxProofOutcome.HasAnother, 200L, Description = "They have a main already: it stays, and this is one more of theirs")]
    public async Task Prove_GivesTheAccountToAUserWithNone_AndLeavesAMainTheyHave(long? has, XboxProofOutcome expected, long main)
    {
        var user = await Add(User.Seed(userName: "alice", xboxUserID: has));
        await Add(User.ImportPlaceholder("historical:Proven", "Proven", null));

        var result = await _service.Prove(user.Id, Xuid);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.Outcome, Is.EqualTo(expected));
            Assert.That((await Reload(user.Id)).XboxUserID, Is.EqualTo(main));
            Assert.That(await Context.GamertagClaims.CountAsync(), Is.EqualTo(has is null ? 1 : 0), "Claims are made when it becomes theirs, not each time they sign in");
        }
    }

    [TestCase(true, 1, Description = "They asked: as setting a gamertag again, the claim is made again")]
    [TestCase(false, 0, Description = "A sign-in that found the account: what a sysadmin turned down stays turned down")]
    public async Task Prove_MakesARejectedClaimAgain_OnlyWhenThePersonAsked(bool asked, int claimsMade)
    {
        var user = await Add(User.Seed(userName: "alice"));
        var namesake = await Add(User.ImportPlaceholder("historical:Proven", "Proven", null));
        var rejected = GamertagClaim.Suggest(GamertagClaimKind.SetGamertag, Xuid, "Proven", HistoricalKeys.Normalize("Proven"), namesake.Id);
        rejected.Reject("someone else", null, Now.AddDays(-1));
        Context.GamertagClaims.Add(rejected);
        await Context.SaveChangesAsync();

        var result = await _service.Prove(user.Id, Xuid, asked);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.Outcome, Is.EqualTo(XboxProofOutcome.Verified));
            Assert.That(await Context.GamertagClaims.CountAsync(c => c.GamertagClaimID != rejected.GamertagClaimID), Is.EqualTo(claimsMade));
        }
    }

    [Test]
    public async Task Prove_AnotherAccountWhosePlaceholderHoldsIt_BringsItsPast_AndLeavesTheMainTheyHave()
    {
        var user = await Add(User.Seed(userName: "alice", xboxUserID: 200));
        var placeholder = await Add(User.ImportPlaceholder("historical:Proven", "Proven", Xuid));

        var result = await _service.Prove(user.Id, Xuid);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.EqualTo(new XboxProofResult(XboxProofOutcome.HasAnother, XboxProofService.HasAnother)));
            Assert.That((await Reload(user.Id)).XboxUserID, Is.EqualTo(200));
            Assert.That(await Context.Users.AnyAsync(u => u.Id == placeholder.Id), Is.False, "Its past is theirs: nothing is left to be made someone else's account");
            Assert.That((await Context.UserMerges.SingleAsync()).Trigger, Is.EqualTo(MergeTrigger.XboxProof));
        }
    }

    [TestCase(null, false, Description = "Their only Xbox login")]
    [TestCase(200L, false, Description = "One beside their main")]
    [TestCase(null, true, Description = "A placeholder of the import holds the account too")]
    public async Task Prove_AnAccountSomeoneElseSignsInWith_IsTheirs_AndKeepsItsLogin(long? theirMain, bool placeholder)
    {
        var user = await Add(User.Seed(userName: "alice"));
        var bob = await Add(User.Seed(userName: "bob", xboxUserID: theirMain));
        Context.UserLogins.Add(new UserLogin { UserId = bob.Id, LoginProvider = "Xbox", ProviderKey = "100" });
        await Context.SaveChangesAsync();
        if (placeholder)
            await Add(User.ImportPlaceholder("historical:Proven", "Proven", Xuid));

        var result = await _service.Prove(user.Id, Xuid, asked: false);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.EqualTo(new XboxProofResult(XboxProofOutcome.HeldByAccount, XboxProofService.HeldByAccount)));
            Assert.That((await Reload(user.Id)).XboxUserID, Is.Null);
            Assert.That(await Context.UserLogins.AsNoTracking().CountAsync(l => l.UserId == bob.Id && l.ProviderKey == "100"), Is.EqualTo(1));
        }
    }

    [Test]
    public async Task Prove_AnotherAccountThanTheirMain_SaysToLinkIt_NeverToSignInWithIt()
    {
        // Signing in with an Xbox account nobody has makes a new player: the advice must not send them there
        var user = await Add(User.Seed(userName: "alice", xboxUserID: 200));

        var result = await _service.Prove(user.Id, Xuid);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.Refusal, Does.Contain("Linked accounts"));
            Assert.That(result.Refusal, Does.Not.Contain("sign in with Xbox").IgnoreCase);
        }
    }

    [Test]
    public async Task ProveDiscordConnection_ASecondAccountAPlaceholderHolds_ChangesNothing()
    {
        // Told they have another gamertag: nothing may have happened meanwhile. Linking Xbox is how they add it
        var user = await Add(User.Seed(userName: "alice", xboxUserID: 200));
        var placeholder = await Add(User.ImportPlaceholder("historical:Proven", "Proven", Xuid));

        var result = await _service.ProveDiscordConnection(user.Id, Xuid.ToString(), "Proven");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.EqualTo(new XboxProofResult(XboxProofOutcome.HasAnother, XboxProofService.HasAnother)));
            Assert.That(await Context.Users.AnyAsync(u => u.Id == placeholder.Id), Is.True);
            Assert.That((await Reload(user.Id)).XboxUserID, Is.EqualTo(200));
        }
    }

    [Test]
    public async Task ProveDiscordConnections_AStaleFirstConnection_DoesntKeepTheSecondOut()
    {
        var user = await Add(User.Seed(userName: "alice"));
        _xboxUsers.GetsertXboxUserByXuid(999, Arg.Any<CancellationToken>()).ThrowsAsync(new HttpRequestException("Bad Request"));
        _xboxUsers.GetsertXboxUserByGamertag("Proven", Arg.Any<CancellationToken>())
            .Returns(async _ => ((XboxUser?)await Context.XboxUsers.FirstAsync(x => x.XboxUserID == Xuid), (string?)null));

        var result = await _service.ProveDiscordConnections(user.Id, [new("999", "Proven"), new(Xuid.ToString(), "Proven")]);

        var saved = await Reload(user.Id);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.Outcome, Is.EqualTo(XboxProofOutcome.Verified));
            Assert.That(saved.XboxUserID, Is.EqualTo(Xuid));
        }
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task ProveDiscordConnections_AnAccountSomebodyElseHolds_DoesntKeepAFreeOneOut(bool heldFirst)
    {
        var user = await Add(User.Seed(userName: "alice"));
        await Add(User.Seed(userName: "bob", xboxUserID: 200, passwordHash: "hash"));
        _xboxUsers.GetsertXboxUserByXuid(200, Arg.Any<CancellationToken>())
            .Returns(_ => Context.XboxUsers.FirstAsync(x => x.XboxUserID == 200));
        DiscordXboxConnection held = new("200", "Typed"), free = new(Xuid.ToString(), "Proven");

        var result = await _service.ProveDiscordConnections(user.Id, heldFirst ? [held, free] : [free, held]);

        var saved = await Reload(user.Id);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.Outcome, Is.EqualTo(XboxProofOutcome.Verified));
            Assert.That(saved.XboxUserID, Is.EqualTo(Xuid));
        }
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task ProveDiscordConnections_WhenNoneCanBeProved_NamesTheAccountThatHoldsOne(bool heldFirst)
    {
        var user = await Add(User.Seed(userName: "alice"));
        await Add(User.Seed(userName: "bob", xboxUserID: 200, passwordHash: "hash"));
        // A locked placeholder holds the other: a sysadmin's call, which is the lesser of the two things to say
        var locked = await Add(User.ImportPlaceholder("historical:Proven", "Proven", Xuid));
        locked.LockoutEnd = new DateTimeOffset(Now.AddDays(1));
        await Context.SaveChangesAsync();
        _xboxUsers.GetsertXboxUserByXuid(200, Arg.Any<CancellationToken>())
            .Returns(_ => Context.XboxUsers.FirstAsync(x => x.XboxUserID == 200));
        DiscordXboxConnection held = new("200", "Typed"), sysadmins = new(Xuid.ToString(), "Proven");

        var result = await _service.ProveDiscordConnections(user.Id, heldFirst ? [held, sysadmins] : [sysadmins, held]);

        var saved = await Reload(user.Id);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.EqualTo(new XboxProofResult(XboxProofOutcome.HeldByAccount, XboxProofService.HeldByAccount)));
            Assert.That(saved.XboxUserID, Is.Null);
        }
    }

    [Test]
    public async Task ProveDiscordConnections_AMainThatIsAnyOfThem_IsConfirmed()
    {
        var user = await Add(User.Seed(userName: "alice", xboxUserID: Xuid));
        _xboxUsers.GetsertXboxUserByXuid(200, Arg.Any<CancellationToken>())
            .Returns(_ => Context.XboxUsers.FirstAsync(x => x.XboxUserID == 200));

        var result = await _service.ProveDiscordConnections(user.Id, [new("200", "Typed"), new(Xuid.ToString(), "Proven")]);

        Assert.That(result.Outcome, Is.EqualTo(XboxProofOutcome.Verified));
    }

    [Test]
    public async Task ProveDiscordConnections_WhenNoneSettles_SaysWhyTheFirstDidnt()
    {
        var user = await Add(User.Seed(userName: "alice"));
        _xboxUsers.GetsertXboxUserByGamertag("Somebody Else", Arg.Any<CancellationToken>())
            .Returns(async _ => ((XboxUser?)await Context.XboxUsers.FirstAsync(x => x.XboxUserID == 200), (string?)null));
        _xboxUsers.GetsertXboxUserByGamertag("Ghost", Arg.Any<CancellationToken>()).ThrowsAsync(new HttpRequestException("down"));

        var result = await _service.ProveDiscordConnections(user.Id, [new("x", "Ghost"), new(Xuid.ToString(), "Somebody Else")]);

        Assert.That(result, Is.EqualTo(new XboxProofResult(XboxProofOutcome.Refused, XboxProofService.StaleConnection)));
    }

    /// <summary>A logger that is listening, as production's is: its log calls run.</summary>
    private sealed class ListeningLogger<T> : Microsoft.Extensions.Logging.ILogger<T>
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => true;
        public void Log<TState>(Microsoft.Extensions.Logging.LogLevel logLevel, Microsoft.Extensions.Logging.EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) => formatter(state, exception);
    }

    [Test]
    public async Task ProveDiscordConnection_LogsWhatItFinds_WhenListenedTo()
    {
        var user = await Add(User.Seed(userName: "alice"));

        var result = await With(Substitute.For<IUserMergeService>(), new ListeningLogger<XboxProofService>()).ProveDiscordConnection(user.Id, Xuid.ToString(), "Proven");

        Assert.That(result.Outcome, Is.EqualTo(XboxProofOutcome.Verified));
    }

    [Test]
    public async Task Prove_RefusedHalfWay_ForgetsWhatItChanged()
    {
        var user = await Add(User.Seed(userName: "alice"));
        await Add(User.ImportPlaceholder("historical:Proven", "Proven", Xuid));
        var merges = Substitute.For<IUserMergeService>();
        merges.Merge(default, default, default, default).ReturnsForAnyArgs(Task.FromException(new MergeConflictException("two teams")));
        var service = new XboxProofService(Context, _xboxUsers, merges, new GamertagMatching(Context), new FakeTimeProvider(Now), NullLogger<XboxProofService>.Instance);

        await service.Prove(user.Id, Xuid);

        var tracked = Context.ChangeTracker.Entries().Count();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(tracked, Is.Zero, "A later save would write what was rolled back");
            Assert.That((await Reload(user.Id)).XboxUserID, Is.Null);
        }
    }

    [Test]
    public async Task Prove_RefusesAUserThatIsGone()
    {
        var result = await _service.Prove(999, Xuid);

        Assert.That(result.Outcome, Is.EqualTo(XboxProofOutcome.Refused));
    }

    [Test]
    public async Task Prove_APastGamertagsPlaceholderThatCantBeMerged_RefusesItAll()
    {
        var user = await Add(User.Seed(userName: "alice"));
        var account = await Context.XboxUsers.WithPastGamertags().FirstAsync(x => x.XboxUserID == Xuid);
        account.RecordPastGamertag("Old Name", null, null, GamertagHistorySource.Manual);
        await Context.SaveChangesAsync();
        await Add(User.ImportPlaceholder("historical:Old Name", "Old Name", null));
        var merges = Substitute.For<IUserMergeService>();
        merges.Merge(default, default, default, default).ReturnsForAnyArgs(Task.FromException(new MergeConflictException("two teams")));
        var service = new XboxProofService(Context, _xboxUsers, merges, new GamertagMatching(Context), new FakeTimeProvider(Now), NullLogger<XboxProofService>.Instance);

        var result = await service.Prove(user.Id, Xuid);

        var saved = await Reload(user.Id);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.Refusal, Does.Contain("two teams"));
            Assert.That(saved.XboxUserID, Is.Null);
        }
    }

    [Test]
    public async Task ProveDiscordConnection_AnIdThatIsTheXuidOfItsGamertag_Verifies()
    {
        var user = await Add(User.Seed(userName: "alice"));

        var result = await _service.ProveDiscordConnection(user.Id, Xuid.ToString(), "PROVEN");

        var saved = await Reload(user.Id);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.Outcome, Is.EqualTo(XboxProofOutcome.Verified));
            Assert.That(saved.XboxUserID, Is.EqualTo(Xuid));
        }
        await _xboxUsers.DidNotReceiveWithAnyArgs().GetsertXboxUserByGamertag(default!, default);
    }

    [Test]
    public async Task ProveDiscordConnection_ARenamedAccount_IsProvenWhenItsNewNameIsThatSameAccount()
    {
        // The site's row still has the old gamertag: Discord's name is the newer word, and the lookup by it lands on the same XUID
        var user = await Add(User.Seed(userName: "alice"));
        _xboxUsers.GetsertXboxUserByGamertag("New Name", Arg.Any<CancellationToken>())
            .Returns(async _ => ((XboxUser?)await Context.XboxUsers.FirstAsync(x => x.XboxUserID == Xuid), (string?)null));

        var result = await _service.ProveDiscordConnection(user.Id, Xuid.ToString(), "New Name");

        var saved = await Reload(user.Id);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.Outcome, Is.EqualTo(XboxProofOutcome.Verified));
            Assert.That(saved.XboxUserID, Is.EqualTo(Xuid));
        }
    }

    [TestCase(false, TestName = "ProveDiscordConnection_ANumericIdTheSiteCantLookUp_IsNeverProvenByItsNameAlone")]
    [TestCase(true, TestName = "ProveDiscordConnection_ANumericIdTheSiteCantLookUp_NorItsName_IsRefused")]
    public async Task ProveDiscordConnection_ANumericIdThatCantBeLookedUp_IsRefused(bool nameFailsToo)
    {
        // Halo is down, or the id is no account: the name may be someone else's, so it settles nothing by itself
        var user = await Add(User.Seed(userName: "alice"));
        _xboxUsers.GetsertXboxUserByXuid(999, Arg.Any<CancellationToken>()).ThrowsAsync(new HttpRequestException("down"));
        if (nameFailsToo)
            _xboxUsers.GetsertXboxUserByGamertag("Proven", Arg.Any<CancellationToken>()).ThrowsAsync(new HttpRequestException("down"));
        else
            _xboxUsers.GetsertXboxUserByGamertag("Proven", Arg.Any<CancellationToken>())
                .Returns(async _ => ((XboxUser?)await Context.XboxUsers.FirstAsync(x => x.XboxUserID == Xuid), (string?)null));

        var result = await _service.ProveDiscordConnection(user.Id, "999", "Proven");

        var saved = await Reload(user.Id);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.Outcome, Is.EqualTo(XboxProofOutcome.Refused));
            Assert.That(saved.XboxUserID, Is.Null);
        }
    }

    [TestCase("not-a-number", "Proven")]
    public async Task ProveDiscordConnection_OtherwiseLooksUpTheGamertagDiscordVerified(string id, string gamertag)
    {
        var user = await Add(User.Seed(userName: "alice"));
        _xboxUsers.GetsertXboxUserByGamertag(gamertag, Arg.Any<CancellationToken>())
            .Returns(async _ => ((XboxUser?)await Context.XboxUsers.FirstAsync(x => x.XboxUserID == Xuid), (string?)null));

        var result = await _service.ProveDiscordConnection(user.Id, id, gamertag);

        var tied = (await Reload(user.Id)).XboxUserID;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.Outcome, Is.EqualTo(XboxProofOutcome.Verified));
            Assert.That(tied, Is.EqualTo(Xuid));
        }
    }

    [Test]
    public async Task ProveDiscordConnection_AnIdThatIsAnotherAccountsXuid_IsRefused_NeverFallingBackToTheName()
    {
        // The connection's name is stale (it was renamed, or the id is not an Xbox account of theirs): trusting the name
        // would prove whoever holds it now
        var user = await Add(User.Seed(userName: "alice"));
        _xboxUsers.GetsertXboxUserByGamertag("Somebody Else", Arg.Any<CancellationToken>())
            .Returns(async _ => ((XboxUser?)await Context.XboxUsers.FirstAsync(x => x.XboxUserID == 200), (string?)null));

        var result = await _service.ProveDiscordConnection(user.Id, Xuid.ToString(), "Somebody Else");

        var saved = await Reload(user.Id);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.EqualTo(new XboxProofResult(XboxProofOutcome.Refused, XboxProofService.StaleConnection)));
            Assert.That(saved.XboxUserID, Is.Null);
        }
    }

    [TestCase(null, XboxProofOutcome.Verified, TestName = "ProveDiscordConnection_WhenItMayNotReplace_StillTiesAFreeUser")]
    [TestCase(Xuid, XboxProofOutcome.Verified, TestName = "ProveDiscordConnection_WhenItMayNotReplace_ConfirmsTheSameTiedAccount")]
    [TestCase(200L, XboxProofOutcome.HasAnother, TestName = "ProveDiscordConnection_WhenItMayNotReplace_LeavesAnotherTiedAccountAlone")]
    public async Task ProveDiscordConnection_WhenItMayNotReplace_NeverSwapsATiedAccount(long? tied, XboxProofOutcome expected)
    {
        var user = await Add(User.Seed(userName: "alice", xboxUserID: tied));

        var result = await _service.ProveDiscordConnection(user.Id, Xuid.ToString(), "Proven", asked: false);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.Outcome, Is.EqualTo(expected));
            Assert.That((await Reload(user.Id)).XboxUserID, Is.EqualTo(expected == XboxProofOutcome.Verified ? Xuid : tied));
        }
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task ProveDiscordConnection_AGamertagTheSiteCantFind_IsRefused(bool lookupThrows)
    {
        var user = await Add(User.Seed(userName: "alice"));
        if (lookupThrows)
            _xboxUsers.GetsertXboxUserByGamertag("Ghost", Arg.Any<CancellationToken>()).ThrowsAsync(new HttpRequestException("down"));
        else
            _xboxUsers.GetsertXboxUserByGamertag("Ghost", Arg.Any<CancellationToken>()).Returns(Task.FromResult<(XboxUser?, string?)>((null, "Did not find that gamertag")));

        var result = await _service.ProveDiscordConnection(user.Id, "x", "Ghost");

        var tied = (await Reload(user.Id)).XboxUserID;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.EqualTo(new XboxProofResult(XboxProofOutcome.Refused, XboxProofService.LookupFailed)));
            Assert.That(tied, Is.Null);
        }
    }
}

internal static class OneDiscordConnection
{
    /// <summary>Someone with a single Xbox connection on their Discord.</summary>
    public static Task<XboxProofResult> ProveDiscordConnection(this XboxProofService service, int userId, string connectionId, string gamertag, bool asked = true)
        => service.ProveDiscordConnections(userId, [new DiscordXboxConnection(connectionId, gamertag)], asked);
}

/// <summary>XboxProofService when the database refuses a save part way.</summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
internal sealed class XboxProofServiceSaveFailureUnitTests : ApplicationDbContextTests
{
    private bool _refusing;
    private bool _rollbackFails;
    private bool _queriesFailOnceRefused;
    private bool _queriesFail;

    protected override IReadOnlyList<Microsoft.EntityFrameworkCore.Diagnostics.IInterceptor> Interceptors =>
    [
        new RefusingSaves(_ =>
        {
            _queriesFail = _refusing && _queriesFailOnceRefused;
            return _refusing;
        }),
        new FailingRollbacks(() => _rollbackFails),
        new FailingQueries(() => _queriesFail),
    ];

    [TestCase(true, false, TestName = "Prove_ASaveRefused_WhenTheRollbackFailsToo_StillFailsWithTheSavesError")]
    [TestCase(false, true, TestName = "Prove_ASaveRefused_WhenTheDatabaseCantBeAskedWhy_StillFailsWithTheSavesError")]
    public async Task Prove_ASaveRefused_OnAConnectionThatIsGone_FailsWithTheSavesError(bool rollbackFails, bool queriesFail)
    {
        var (service, user) = await Arrange();
        _rollbackFails = rollbackFails;
        _queriesFailOnceRefused = queriesFail;

        var error = await Assert.ThrowsAsync<DbUpdateException>(() => service.Prove(user.Id, 100));

        (_refusing, _rollbackFails, _queriesFail) = (false, false, false);
        Assert.That(error!.Message, Is.EqualTo(RefusingSaves.DefaultMessage));
    }

    private async Task<(XboxProofService Service, User User)> Arrange()
    {
        var xbox = XboxUser.FromXbox(100, "Proven");
        var user = User.Seed(userName: "alice");
        Context.XboxUsers.Add(xbox);
        Context.Users.Add(user);
        await Context.SaveChangesAsync();
        var xboxUsers = Substitute.For<IGetsertXboxUserService>();
        xboxUsers.GetsertXboxUserByXuid(100, Arg.Any<CancellationToken>()).Returns(xbox);
        _refusing = true;
        return (new XboxProofService(Context, xboxUsers, Substitute.For<IUserMergeService>(), new GamertagMatching(Context),
            new FakeTimeProvider(), NullLogger<XboxProofService>.Instance), user);
    }

    [Test]
    public async Task Prove_ASaveRefusedBecauseAnotherSignInTookTheAccount_IsARefusal_WithNothingTrackedOrSaved()
    {
        var (service, user) = await Arrange();
        // What the other sign-in left: the account is somebody else's now
        _refusing = false;
        Context.Users.Add(User.Seed(userName: "historical:Proven", isDummyUser: true, xboxUserID: 100));
        await Context.SaveChangesAsync();
        _refusing = true;

        var result = await service.Prove(user.Id, 100);

        var tracked = Context.ChangeTracker.Entries().Count();
        _refusing = false;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.EqualTo(new XboxProofResult(XboxProofOutcome.Refused, XboxProofService.ChangedMeanwhile)));
            Assert.That(tracked, Is.Zero);
            Assert.That((await Context.Users.AsNoTracking().SingleAsync(u => u.Id == user.Id)).XboxUserID, Is.Null);
        }
    }

    [Test]
    public async Task Prove_ASaveTheDatabaseRefusesForAnotherReason_Fails_WithNothingTrackedOrSaved()
    {
        // Nobody else has the account: it lost no race, so it isn't told to try again
        var (service, user) = await Arrange();

        await Assert.ThrowsAsync<DbUpdateException>(() => service.Prove(user.Id, 100));

        var tracked = Context.ChangeTracker.Entries().Count();
        _refusing = false;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(tracked, Is.Zero);
            Assert.That((await Context.Users.AsNoTracking().SingleAsync(u => u.Id == user.Id)).XboxUserID, Is.Null);
        }
    }
}
