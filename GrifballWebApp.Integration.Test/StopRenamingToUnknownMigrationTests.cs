using GrifballWebApp.Domain.Players;
using GrifballWebApp.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace GrifballWebApp.Integration.Test;

/// <summary>
/// The StopRenamingToUnknown migration puts an account Halo's "Unknown" renamed back to the gamertag it last had (the history row
/// seen last, whatever its source), removes that row only when the rename made it, marks the account as no longer resolving, and
/// removes detected renames to Unknown from the history. It touches nothing else, alike on whichever database the suite runs on.
/// </summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class StopRenamingToUnknownMigrationTests
{
    private static readonly DateTime At = new(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);

    private const long RenamedOnce = 2535400000000001;
    private const long RenamedTwice = 2535400000000002;
    private const long ManualOnly = 2535400000000003;
    private const long NoHistory = 2535400000000004;
    private const long Ordinary = 2535400000000005;
    private const long BackAndForth = 2535400000000006;
    private const long UnknownTwice = 2535400000000007;
    private const long Claimed = 2535400000000008;
    private const long BackToTheName = 2535400000000009;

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

    private async Task<List<long>> Flagged()
        => await _context.XboxUserGamertagChecks.AsNoTracking().Where(c => c.NoLongerResolves).Select(c => c.XboxUserID).OrderBy(x => x).ToListAsync();

    private async Task<List<(long, string, string)>> State()
    {
        var state = new List<(long, string, string)>();
        foreach (var id in await _context.XboxUsers.AsNoTracking().Select(x => x.XboxUserID).OrderBy(x => x).ToListAsync())
            state.Add((id, await GamertagOf(id), string.Join("|", await HistoryOf(id))));
        return state;
    }

    private async Task<(IMigrator Migrator, string Before)> MigrateToBefore()
    {
        var migrator = _context.GetService<IMigrator>();
        var migrations = _context.Database.GetMigrations().ToList();
        var mine = migrations.Single(m => m.EndsWith("_StopRenamingToUnknown"));
        var before = migrations[migrations.IndexOf(mine) - 1];
        await migrator.MigrateAsync(before);
        return (migrator, before);
    }

    private async Task Seed(params XboxUser[] accounts)
    {
        _context.XboxUsers.AddRange(accounts);
        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();
    }

    private static XboxUser Account(long xuid, string gamertag, params (string Gamertag, int Day)[] renames)
    {
        var account = XboxUser.FromXbox(xuid, gamertag);
        foreach (var (name, day) in renames)
            account.Renamed(name, At.AddDays(day));
        return account;
    }

    [Test]
    public async Task AnAccountRenamedToUnknown_IsPutBackToTheNameItLastHad_AndOnlyTheRowTheRenameMadeGoes()
    {
        var (migrator, _) = await MigrateToBefore();
        var manualOnly = Account(ManualOnly, "Unknown");
        _ = manualOnly.RecordPastGamertag("Manual Name", null, null, GamertagHistorySource.Manual);
        var claimed = Account(Claimed, "Claimed Name");
        _ = claimed.RecordPastGamertag("Claimed Name", null, null, GamertagHistorySource.Manual);
        claimed.Renamed("Unknown", At);
        await Seed(
            Account(RenamedOnce, "Real One", ("Unknown", 0)),
            Account(RenamedTwice, "First Name", ("Second Name", -2), ("UNKNOWN", 0)),
            manualOnly,
            Account(NoHistory, "unknown"),
            Account(Ordinary, "Old Ordinary", ("New Ordinary", 0)),
            // A -> B -> A -> Unknown: the history row of A is the one widened last, the newest row by id is B
            Account(BackAndForth, "Name A", ("Name B", -3), ("Name A", -2), ("Unknown", 0)),
            // A -> Unknown -> A -> Unknown: the newest row by id is the Unknown one
            Account(UnknownTwice, "Name A", ("Unknown", -3), ("Name A", -2), ("Unknown", 0)),
            claimed,
            // Back to the name after Unknown: only the detected rename to Unknown is left behind
            Account(BackToTheName, "Name C", ("Unknown", -2), ("Name C", 0)));

        await migrator.MigrateAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(await GamertagOf(RenamedOnce), Is.EqualTo("Real One"));
            Assert.That(await HistoryOf(RenamedOnce), Is.Empty);
            Assert.That(await GamertagOf(RenamedTwice), Is.EqualTo("Second Name"), "The row seen last, not the first");
            Assert.That(await HistoryOf(RenamedTwice), Is.EqualTo(new List<string> { "First Name" }));
            Assert.That(await GamertagOf(ManualOnly), Is.EqualTo("Manual Name"), "Whatever its source");
            Assert.That(await HistoryOf(ManualOnly), Is.EqualTo(new List<string> { "Manual Name" }), "A row a sysadmin made stays");
            Assert.That(await GamertagOf(NoHistory), Is.EqualTo("unknown"), "Nothing to restore");
            Assert.That(await GamertagOf(Ordinary), Is.EqualTo("New Ordinary"));
            Assert.That(await HistoryOf(Ordinary), Is.EqualTo(new List<string> { "Old Ordinary" }));
            Assert.That(await GamertagOf(BackAndForth), Is.EqualTo("Name A"), "Not Name B, which it had given up");
            Assert.That(await HistoryOf(BackAndForth), Is.EqualTo(new List<string> { "Name B" }));
            Assert.That(await GamertagOf(UnknownTwice), Is.EqualTo("Name A"));
            Assert.That(await HistoryOf(UnknownTwice), Is.Empty, "Neither the restored row nor the rows named Unknown stay");
            Assert.That(await GamertagOf(Claimed), Is.EqualTo("Claimed Name"));
            Assert.That(await HistoryOf(Claimed), Is.EqualTo(new List<string> { "Claimed Name" }), "A claim's row is not the rename's to delete");
            Assert.That(await GamertagOf(BackToTheName), Is.EqualTo("Name C"));
            Assert.That(await HistoryOf(BackToTheName), Is.EqualTo(new List<string> { "Name C" }), "The detected rename to Unknown goes");
            Assert.That(await Flagged(), Is.EqualTo(new List<long> { RenamedOnce, RenamedTwice, ManualOnly, NoHistory, BackAndForth, UnknownTwice, Claimed }),
                "Every account that was called Unknown is marked, restored or not; no other");
        }
    }

    [Test]
    public async Task RunningItAgain_ChangesNothingMore()
    {
        var (migrator, before) = await MigrateToBefore();
        await Seed(
            Account(RenamedOnce, "Real One", ("Unknown", 0)),
            Account(BackAndForth, "Name A", ("Name B", -3), ("Name A", -2), ("Unknown", 0)),
            Account(NoHistory, "unknown"),
            Account(BackToTheName, "Name C", ("Unknown", -2), ("Name C", 0)));
        await migrator.MigrateAsync();
        var first = await State();

        // Downgrading drops the stamps and nothing else; the data fix then runs on the data it left
        await migrator.MigrateAsync(before);
        await migrator.MigrateAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(await State(), Is.EqualTo(first));
            Assert.That(await Flagged(), Is.EqualTo(new List<long> { NoHistory }), "Only the account still called Unknown is marked again");
        }
    }
}
