using GrifballWebApp.Domain.Players;
using GrifballWebApp.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace GrifballWebApp.Integration.Test;

/// <summary>
/// The StopRenamingToUnknown migration puts an account Halo's "Unknown" renamed back to the gamertag it had (its latest detected
/// rename in the history), removing that history row, and touches nothing else, alike on whichever database the suite runs on.
/// </summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class StopRenamingToUnknownMigrationTests
{
    private static readonly DateTime At = new(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);

    private GrifballContext _context;

    [SetUp]
    public async Task SetUp() => _context = await TestDatabase.NewGrifballContext();

    [TearDown]
    public async Task TearDown() => await _context.DropDatabaseAndDispose();

    private async Task<List<string>> HistoryOf(long xuid)
        => await _context.XboxUsers.AsNoTracking().Where(x => x.XboxUserID == xuid).SelectMany(x => x.PastGamertags).OrderBy(h => h.XboxGamertagHistoryID)
            .Select(h => h.Gamertag).ToListAsync();

    private async Task<string> GamertagOf(long xuid)
        => (await _context.XboxUsers.AsNoTracking().SingleAsync(x => x.XboxUserID == xuid)).Gamertag;

    [Test]
    public async Task AnAccountRenamedToUnknown_IsPutBack_AndOnlyThatHistoryRowGoes_ElseNothingChanges()
    {
        var migrator = _context.GetService<IMigrator>();
        var migrations = _context.Database.GetMigrations().ToList();
        var mine = migrations.Single(m => m.EndsWith("_StopRenamingToUnknown"));
        await migrator.MigrateAsync(migrations[migrations.IndexOf(mine) - 1]);

        var renamedOnce = XboxUser.FromXbox(2535400000000001, "Real One");
        renamedOnce.Renamed("Unknown", At);
        var renamedTwice = XboxUser.FromXbox(2535400000000002, "First Name");
        renamedTwice.Renamed("Second Name", At.AddDays(-2));
        renamedTwice.Renamed("UNKNOWN", At);
        var manualOnly = XboxUser.FromXbox(2535400000000003, "Unknown");
        _ = manualOnly.RecordPastGamertag("Manual Name", null, null, GamertagHistorySource.Manual);
        var noHistory = XboxUser.FromXbox(2535400000000004, "unknown");
        var ordinary = XboxUser.FromXbox(2535400000000005, "Old Ordinary");
        ordinary.Renamed("New Ordinary", At);
        _context.XboxUsers.AddRange(renamedOnce, renamedTwice, manualOnly, noHistory, ordinary);
        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();

        await migrator.MigrateAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(await GamertagOf(2535400000000001), Is.EqualTo("Real One"));
            Assert.That(await HistoryOf(2535400000000001), Is.Empty);
            Assert.That(await GamertagOf(2535400000000002), Is.EqualTo("Second Name"));
            Assert.That(await HistoryOf(2535400000000002), Is.EqualTo(new List<string> { "First Name" }));
            Assert.That(await GamertagOf(2535400000000003), Is.EqualTo("Unknown"));
            Assert.That(await HistoryOf(2535400000000003), Is.EqualTo(new List<string> { "Manual Name" }));
            Assert.That(await GamertagOf(2535400000000004), Is.EqualTo("unknown"));
            Assert.That(await _context.XboxUserGamertagChecks.AsNoTracking().OrderBy(c => c.XboxUserID).Select(c => new { c.XboxUserID, c.NoLongerResolves }).ToListAsync(),
                Is.EqualTo(new[] { new { XboxUserID = 2535400000000001, NoLongerResolves = true }, new { XboxUserID = 2535400000000002, NoLongerResolves = true } }),
                "Only the accounts put back are marked as no longer resolving");
            Assert.That(await GamertagOf(2535400000000005), Is.EqualTo("New Ordinary"));
            Assert.That(await HistoryOf(2535400000000005), Is.EqualTo(new List<string> { "Old Ordinary" }));
        }
    }
}
