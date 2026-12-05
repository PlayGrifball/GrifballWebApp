using GrifballWebApp.Application.Profile;
using GrifballWebApp.Domain.Players;
using GrifballWebApp.Infrastructure;
using GrifballWebApp.Server.Matchmaking;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace GrifballWebApp.Server.Test;

/// <summary>
/// DiscordSetGamertag's unit tests, on a real GrifballContext (temp-file SQLite, #402). The "linked elsewhere"
/// refusal substitutes UserManager, as the Identity controller tests already do; the account-creation path needs a
/// real one (<see cref="RealUsers"/>) so CreateAsync's save really links the new user to the Discord row the handler
/// goes on to read (discordUser.User), which only EF's own relationship fixup sets. TempResponse/ModifyTempResponse's
/// 5-second wait is zeroed assembly-wide (AssemblySetUp).
/// </summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class DiscordSetGamertagUnitTests : SqliteGrifballContextFixture
{
    private static UserManager<User> Users() => Substitute.For<UserManager<User>>(
        Substitute.For<IUserStore<User>>(), null, null, null, null, null, null, null, null);

    /// <summary>Identity's own EF store, over this test's SQLite context: CreateAsync, AddToRoleAsync, AddLoginAsync
    /// and AddClaimsAsync really save through it, no new test infrastructure.</summary>
    private UserManager<User> RealUsers() => new(
        new UserStore<User, Role, GrifballContext, int, UserClaim, UserRole, UserLogin, IdentityUserToken<int>, IdentityRoleClaim<int>>(Db),
        Options.Create(new IdentityOptions()),
        new PasswordHasher<User>(),
        [],
        [],
        new UpperInvariantLookupNormalizer(),
        new IdentityErrorDescriber(),
        null!,
        NullLogger<UserManager<User>>.Instance);

    /// <summary>Discord user 555555 linked to an archive placeholder, and signed in on the site as SiteUser.</summary>
    private async Task<(User Placeholder, User SiteAccount, UserManager<User> Users)> PlaceholderAndSiteAccount()
    {
        var placeholder = User.ImportPlaceholder("historical:OldTag", "OldTag", null);
        placeholder.LinkDiscord(DiscordUser.FromDiscord(555555, "NewPlayer"));
        var siteAccount = User.Register("SiteUser");
        Db.Users.AddRange(placeholder, siteAccount);
        await Db.SaveChangesAsync();
        var users = Users();
        users.FindByLoginAsync("Discord", "555555").Returns(siteAccount);
        return (placeholder, siteAccount, users);
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task SetGamertagForDiscordUser_ANewAccountWhoseMergeConflicts_StillHasADiscordSignIn(bool placeholderHasTheLogin)
    {
        var placeholder = User.ImportPlaceholder("historical:OldTag", "OldTag", null);
        placeholder.LinkDiscord(DiscordUser.FromDiscord(555555, "NewPlayer"));
        Db.Users.Add(placeholder);
        await Db.SaveChangesAsync();
        if (!placeholderHasTheLogin)
        {
            await Db.UserLogins.Where(l => l.UserId == placeholder.Id).ExecuteDeleteAsync();
            Db.ChangeTracker.Clear();
        }
        var merges = Substitute.For<IUserMergeService>();
        merges.Merge(Arg.Any<int>(), Arg.Any<int>(), Arg.Any<MergeOptions?>(), Arg.Any<CancellationToken>()).ThrowsAsync(new MergeConflictException("Both played."));

        var refusal = await new DiscordSetGamertag(Db, RealUsers(), Substitute.For<ISetGamertagService>(), merges)
            .SetGamertagForDiscordUser(555555, "NewPlayer", "NewGamertag");

        var made = await Db.Users.AsNoTracking().SingleAsync(u => u.UserName == "NewPlayer");
        using (Assert.EnterMultipleScope())
        {
            Assert.That(refusal, Does.Contain("could not be joined"));
            Assert.That((await Db.UserLogins.AsNoTracking().SingleAsync(l => l.ProviderKey == "555555")).UserId, Is.EqualTo(made.Id));
        }
    }

    [Test]
    public async Task SetGamertagForDiscordUser_MakesAnAccountForSomeoneWithNone_NamedAfterTheirDiscordUsername()
    {
        var setGamertag = Substitute.For<ISetGamertagService>();
        setGamertag.SetGamertag(Arg.Any<int>(), "NewGamertag", Arg.Any<CancellationToken>()).Returns((string?)null);

        var refusal = await new DiscordSetGamertag(Db, RealUsers(), setGamertag, Substitute.For<IUserMergeService>())
            .SetGamertagForDiscordUser(555555, "TheirName", "NewGamertag");

        var created = await Db.Users.SingleAsync(u => u.DiscordUserID == 555555);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(refusal, Is.Null);
            Assert.That(created.UserName, Is.EqualTo("TheirName"));
        }
        await setGamertag.Received(1).SetGamertag(created.Id, "NewGamertag", Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task SetGamertagForDiscordUser_WithNoAccountAndNoUsername_AsksForTheUsername()
    {
        var users = Users();
        var setGamertag = Substitute.For<ISetGamertagService>();

        var refusal = await new DiscordSetGamertag(Db, users, setGamertag, Substitute.For<IUserMergeService>())
            .SetGamertagForDiscordUser(555555, null, "NewGamertag");

        Assert.That(refusal, Is.EqualTo(DiscordSetGamertag.NeedsDiscordUsername));
        await users.DidNotReceiveWithAnyArgs().CreateAsync(default!);
        await setGamertag.DidNotReceiveWithAnyArgs().SetGamertag(default, default!);
    }

    [Test]
    public async Task SetGamertagForDiscordUser_TakesTheAccountSignedInWithTheirDiscord_WithoutAUsername()
    {
        var siteAccount = User.Register("SiteUser");
        Db.Users.Add(siteAccount);
        await Db.SaveChangesAsync();
        var users = Users();
        users.FindByLoginAsync("Discord", "555555").Returns(siteAccount);
        var setGamertag = Substitute.For<ISetGamertagService>();
        setGamertag.SetGamertag(siteAccount.Id, "NewGamertag", Arg.Any<CancellationToken>()).Returns((string?)null);

        var refusal = await new DiscordSetGamertag(Db, users, setGamertag, Substitute.For<IUserMergeService>())
            .SetGamertagForDiscordUser(555555, null, "NewGamertag");

        Db.ChangeTracker.Clear();
        var linked = (await Db.Users.SingleAsync(u => u.Id == siteAccount.Id)).DiscordUserID;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(refusal, Is.Null);
            Assert.That(linked, Is.EqualTo(555555));
        }
    }

    [Test]
    public async Task SetGamertagForDiscordUser_RefusesAnAccountLinkedToAnotherDiscord_InTheSysadminsWords()
    {
        var users = Users();
        var elsewhere = User.Register("someoneElse");
        elsewhere.LinkDiscord(DiscordUser.FromDiscord(111, "other"));
        users.FindByLoginAsync("Discord", "909090").Returns(elsewhere);

        var refusal = await new DiscordSetGamertag(Db, users, Substitute.For<ISetGamertagService>(), Substitute.For<IUserMergeService>())
            .SetGamertagForDiscordUser(909090, "TheirName", "NewGamertag");

        Assert.That(refusal, Is.EqualTo(DiscordSetGamertag.TheirsLinkedToOtherDiscord));
    }

    [Test]
    public async Task SetGamertagForDiscordUser_MergesAPlaceholderLinkedToThem_IntoTheirAccount()
    {
        var (placeholder, siteAccount, users) = await PlaceholderAndSiteAccount();
        var merges = Substitute.For<IUserMergeService>();
        merges.Merge(siteAccount.Id, placeholder.Id, Arg.Any<MergeOptions?>(), Arg.Any<CancellationToken>()).Returns(async _ =>
        {
            placeholder.UnlinkDiscord();
            await Db.SaveChangesAsync();
            siteAccount.TakeLogin(await Db.UserLogins.SingleAsync(l => l.UserId == placeholder.Id), placeholder);
            siteAccount.LinkDiscord(555555);
            await Db.SaveChangesAsync();
        });
        var setGamertag = Substitute.For<ISetGamertagService>();
        setGamertag.SetGamertag(Arg.Any<int>(), "NewGamertag", Arg.Any<CancellationToken>()).Returns((string?)null);

        var refusal = await new DiscordSetGamertag(Db, users, setGamertag, merges).SetGamertagForDiscordUser(555555, "NewPlayer", "NewGamertag");

        Assert.That(refusal, Is.Null);
        await merges.Received(1).Merge(siteAccount.Id, placeholder.Id, Arg.Is<MergeOptions?>(o => o != null && o.Reason == "Discord set gamertag by a sysadmin"), Arg.Any<CancellationToken>());
        await setGamertag.Received(1).SetGamertag(siteAccount.Id, "NewGamertag", Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task SetGamertagForDiscordUser_WhenThePlaceholderCantBeMerged_SaysSoAboutThem()
    {
        var (_, _, users) = await PlaceholderAndSiteAccount();
        var merges = Substitute.For<IUserMergeService>();
        merges.Merge(Arg.Any<int>(), Arg.Any<int>(), Arg.Any<MergeOptions?>(), Arg.Any<CancellationToken>()).ThrowsAsync(new MergeConflictException("Both played in Winter."));

        var refusal = await new DiscordSetGamertag(Db, users, Substitute.For<ISetGamertagService>(), merges).SetGamertagForDiscordUser(555555, "NewPlayer", "NewGamertag");

        Assert.That(refusal, Is.EqualTo("Their account was made, but their past records could not be joined to it: Both played in Winter. Merge them on the site."));
    }

    [Test]
    public async Task NoDiscordGamertagSetter_RefusesEverything()
    {
        var refusal = await new NoDiscordGamertagSetter().SetGamertagForDiscordUser(1, "x", "y");

        Assert.That(refusal, Is.EqualTo(NoDiscordGamertagSetter.Refusal));
    }

    [Test]
    public async Task SetGamertagForDiscordUser_WhenTheAccountCantBeMade_SaysSo_AndSetsNothing()
    {
        var users = Users();
        users.CreateAsync(Arg.Any<User>()).Returns(IdentityResult.Failed(new IdentityError { Description = "Bad name" }));
        var setGamertag = Substitute.For<ISetGamertagService>();

        var refusal = await new DiscordSetGamertag(Db, users, setGamertag, Substitute.For<IUserMergeService>())
            .SetGamertagForDiscordUser(555555, "NewPlayer", "NewGamertag");

        Assert.That(refusal, Is.EqualTo("Failed to create user account"));
        await setGamertag.DidNotReceiveWithAnyArgs().SetGamertag(default, default!);
    }
}
