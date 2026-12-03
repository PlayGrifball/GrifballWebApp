using GrifballWebApp.Application.Database;
using GrifballWebApp.Application.Identity;
using GrifballWebApp.Application.Profile;
using GrifballWebApp.Domain.Players;
using GrifballWebApp.Domain.Shared;
using GrifballWebApp.Infrastructure;
using Microsoft.EntityFrameworkCore;
using NSubstitute;

namespace GrifballWebApp.Integration.Test;

/// <summary>A person's own merge of two accounts they signed in to: what is offered, what is left to a sysadmin.</summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class SelfMergeServiceTests
{
    private GrifballContext _context;
    private SelfMergeService _service;
    private User _mine;
    private User _other;

    [SetUp]
    public async Task Setup()
    {
        _context = await TestDatabase.NewGrifballContext();
        _service = new SelfMergeService(_context, new UserMergeService(_context, Substitute.For<ICurrentUserService>()), TimeProvider.System);
        _mine = User.Seed(userName: "mine", normalizedUserName: "MINE", displayName: "Mine");
        _other = User.Seed(userName: "other", normalizedUserName: "OTHER", displayName: "Other Name");
        _context.Users.AddRange(_mine, _other);
        await _context.SaveChangesAsync();
    }

    [TearDown]
    public async Task TearDown() => await _context.DropDatabaseAndDispose();

    private async Task Login(User user, string provider, string key)
    {
        _context.UserLogins.Add(new UserLogin { UserId = user.Id, LoginProvider = provider, ProviderKey = key, ProviderDisplayName = provider });
        await _context.SaveChangesAsync();
    }

    [Test]
    public async Task ALoginAnotherAccountHas_IsOffered_ByItsDisplayName_NeverItsLoginName()
    {
        await Login(_other, "Discord", "7");

        var offer = await _service.Offer(_mine.Id, "Discord", "7");

        Assert.That(offer, Is.EqualTo(new SelfMergeOffer(_other.Id, "Other Name", null)));
    }

    [Test]
    public async Task ADiscordTheBotLinkedToAnotherAccount_IsOffered_ByItsLogin()
    {
        _context.DiscordUsers.Add(DiscordUser.FromDiscord(7, "otherdiscord"));
        _context.Users.Add(User.Seed(userName: "linked", normalizedUserName: "LINKED", discordUserID: 7));
        await _context.SaveChangesAsync();

        var offer = await _service.Offer(_mine.Id, "Discord", "7");

        Assert.That((offer?.Name, offer?.Refusal), Is.EqualTo(("otherdiscord", (string?)null)));
    }

    [Test]
    public async Task ASignInNobodyElseHas_IsNoOffer()
    {
        await Login(_mine, "Discord", "7");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(await _service.Offer(_mine.Id, "Discord", "7"), Is.Null);
            Assert.That(await _service.Offer(_mine.Id, "Xbox", "100"), Is.Null);
        }
    }

    [Test]
    public async Task Merge_JoinsTheOtherIntoMine_Audited()
    {
        await Login(_other, "Discord", "7");

        var refusal = await _service.Merge(_mine.Id, _other.Id);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(refusal, Is.Null);
            Assert.That(await _context.Users.AnyAsync(u => u.Id == _other.Id), Is.False);
            Assert.That((await _context.UserLogins.AsNoTracking().SingleAsync()).UserId, Is.EqualTo(_mine.Id));
            Assert.That((await _context.UserMerges.SingleAsync()).Trigger, Is.EqualTo(MergeTrigger.SelfService));
        }
    }

    private async Task AssertSysadmins(string expected)
    {
        var refusal = await _service.Merge(_mine.Id, _other.Id);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(refusal, Is.EqualTo(expected));
            Assert.That(await _context.Users.CountAsync(u => u.Id == _other.Id), Is.EqualTo(1), "Nothing merged");
        }
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task ALockedAccount_IsASysadmins(bool mine)
    {
        (mine ? _mine : _other).LockoutEnd = DateTimeOffset.UtcNow.AddYears(1);
        await _context.SaveChangesAsync();

        await AssertSysadmins(SelfMergeService.Locked);
    }

    [Test]
    public async Task AStaffAccountMergedAway_IsASysadmins()
    {
        var role = await _context.Roles.FirstAsync(r => r.Name == SiteRoles.Commissioner);
        _context.UserRoles.Add(new UserRole { UserId = _other.Id, RoleId = role.Id });
        await _context.SaveChangesAsync();

        await AssertSysadmins(SelfMergeService.RolesLost);
    }

    [TestCase(false, TestName = "ARoleOnlyTheOtherAccountHas_IsASysadmins")]
    [TestCase(true, TestName = "ARoleBothAccountsHave_MergesFreely")]
    public async Task ARoleTheMergeWouldDrop_IsASysadmins(bool mineHasItToo)
    {
        // A merge deletes the roles of the account merged away: the blog's Writer as much as staff
        var role = await _context.Roles.FirstAsync(r => r.Name == SiteRoles.Writer);
        _context.UserRoles.Add(new UserRole { UserId = _other.Id, RoleId = role.Id });
        if (mineHasItToo)
            _context.UserRoles.Add(new UserRole { UserId = _mine.Id, RoleId = role.Id });
        await _context.SaveChangesAsync();

        var refusal = await _service.Merge(_mine.Id, _other.Id);

        Assert.That(refusal, Is.EqualTo(mineHasItToo ? null : SelfMergeService.RolesLost));
    }

    [TestCase("Discord", SelfMergeService.TwoDiscords)]
    [TestCase("Xbox", SelfMergeService.TwoXboxes)]
    public async Task TwoAccountsOfAProvider_AreASysadmins(string provider, string expected)
    {
        await Login(_mine, provider, "1");
        await Login(_other, provider, "2");

        await AssertSysadmins(expected);
    }

    [Test]
    public async Task ATypedXboxAccountThatDiffers_IsASysadmins()
    {
        _context.XboxUsers.Add(XboxUser.FromXbox(1, "Typed"));
        _mine.TieToXbox(1);
        await _context.SaveChangesAsync();
        await Login(_other, "Xbox", "2");

        await AssertSysadmins(SelfMergeService.TwoXboxes);
    }

    [Test]
    public async Task AnAccountThatIsGone_SaysSo()
    {
        Assert.That(await _service.Merge(_mine.Id, 999), Is.EqualTo(SelfMergeService.Gone));
    }

    [Test]
    public async Task WhatTheMergeItselfRefuses_IsPassedOn()
    {
        var merges = Substitute.For<IUserMergeService>();
        merges.Merge(default, default, default, default).ReturnsForAnyArgs(Task.FromException(new MergeConflictException("a match started")));
        merges.ConflictAsync(default, default, default).ReturnsForAnyArgs((string?)null);

        var refusal = await new SelfMergeService(_context, merges, TimeProvider.System).Merge(_mine.Id, _other.Id);

        Assert.That(refusal, Is.EqualTo("a match started"));
    }

    [TestCase("Xbox", "Discord")]
    [TestCase("Discord", "Xbox")]
    public async Task TwoAccountsOfAProviderOnOneSideOnly_MergeFreely(string both, string theirs)
    {
        // Several accounts of a provider are allowed: only the two sides having different ones needs a sysadmin
        await Login(_mine, both, "1");
        await Login(_mine, both, "2");
        await Login(_other, theirs, "3");

        var refusal = await _service.Merge(_mine.Id, _other.Id);

        Assert.That(refusal, Is.Null);
    }

    [Test]
    public async Task AnAccountWithNoNameToShow_IsStillOffered()
    {
        var nameless = User.Seed(userName: "nameless", normalizedUserName: "NAMELESS");
        _context.Users.Add(nameless);
        await _context.SaveChangesAsync();
        await Login(nameless, "Google", "g");

        var offer = await _service.Offer(_mine.Id, "Google", "g");

        Assert.That(offer?.Name, Is.EqualTo("your other account"));
    }
}
