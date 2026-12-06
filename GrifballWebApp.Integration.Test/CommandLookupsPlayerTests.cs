using GrifballWebApp.Application.Seasons;
using GrifballWebApp.Application.XboxAccounts;
using GrifballWebApp.Domain.Players;
using GrifballWebApp.Infrastructure;
using GrifballWebApp.Server.Commands;

namespace GrifballWebApp.Integration.Test;

/// <summary>
/// The player a staff command's typed gamertag is: of two users whose accounts share a gamertag, the one whose account holds it,
/// not one Halo no longer resolves, whichever was made first.
/// </summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class CommandLookupsPlayerTests
{
    private GrifballContext _context = null!;
    private CommandLookups _lookups = null!;

    [SetUp]
    public async Task SetUp()
    {
        _context = await TestDatabase.NewGrifballContext();
        _lookups = new CommandLookups(_context, null!, new XboxAccountService(_context), new SeasonVisibility(_context));
    }

    [TearDown]
    public async Task TearDown() => await _context.DropDatabaseAndDispose();

    private async Task Flag(long xuid)
    {
        _context.XboxUserGamertagChecks.Add(XboxUserGamertagCheck.First(xuid, new DateTime(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc), resolved: false));
        await _context.SaveChangesAsync();
    }

    [Test]
    public async Task Player_TwoUsersShareAGamertag_IsTheOneWhoseAccountHoldsIt_NotTheFlaggedOneMadeFirst()
    {
        var stale = User.Seed(userName: "a", xboxUser: XboxUser.FromXbox(1, "Same Name"));
        _context.Users.Add(stale);
        await _context.SaveChangesAsync();
        var holder = User.Seed(userName: "b", xboxUser: XboxUser.FromXbox(2, "Same Name"));
        _context.Users.Add(holder);
        await _context.SaveChangesAsync();
        await Flag(1);

        Assert.That(await _lookups.Player("Same Name"), Is.EqualTo(holder.Id));
    }

    [Test]
    public async Task Player_OnlyAFlaggedAccountHasTheGamertag_IsStillItsUser()
    {
        var user = User.Seed(userName: "a", xboxUser: XboxUser.FromXbox(1, "Stale Name"));
        _context.Users.Add(user);
        await _context.SaveChangesAsync();
        await Flag(1);

        Assert.That(await _lookups.Player("Stale Name"), Is.EqualTo(user.Id));
    }
}
