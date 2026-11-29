using System.Text.Json;
using GrifballWebApp.Application.HaloInfinite;
using GrifballWebApp.Application.Historical;
using GrifballWebApp.Application.Profile;
using GrifballWebApp.Domain.Archive;
using GrifballWebApp.Historical.Import;
using GrifballWebApp.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace GrifballWebApp.HistoricalArchive.Test;

/// <summary>
/// The archive imported again, as the daily refresh does: on a copy of the imported database each, so the other tests read
/// the first import alone. The same archive changes nothing; an archive that lost most of a season's rows is only reported
/// by a dry run, and stopped for review by the guardrail.
/// </summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
public class ArchiveRerunTests
{
    private string _copy = null!;

    [SetUp]
    public void SetUp()
    {
        _copy = Path.Combine(Path.GetDirectoryName(Archive.DatabasePath)!, $"rerun-{Guid.NewGuid():N}.db");
        File.Copy(Archive.DatabasePath, _copy);
    }

    [TearDown]
    public void TearDown()
    {
        foreach (var suffix in new[] { "", "-wal", "-shm" })
            File.Delete(_copy + suffix);
    }

    private GrifballContext Context()
        => new(new DbContextOptionsBuilder<GrifballContext>().UseGrifballDatabase(DatabaseProvider.Sqlite, $"Data Source={_copy};Pooling=False").Options);

    private static HistoricalImportService Import(GrifballContext context)
        => new(context, Substitute.For<IDataPullService>(), Options.Create(new HistoricalImportOptions { MatchPullAttempts = 1 }),
            NullLogger<HistoricalImportService>.Instance, new GamertagMatching(context), TimeProvider.System, Substitute.For<IUserMergeService>());

    /// <summary>A copy of the archive the build made, to change without changing the one the other tests read.</summary>
    private static HistoricalArchiveInput ArchiveCopy()
        => JsonSerializer.Deserialize<HistoricalArchiveInput>(JsonSerializer.Serialize(Archive.Build.Input, HistoricalArchiveInput.JsonOptions), HistoricalArchiveInput.JsonOptions)!;

    private sealed record Counts(int Seasons, int Teams, int Stats, int Users, int Games, int Matches, int Created);

    private static async Task<Counts> CountsOf(GrifballContext context) => new(
        await context.Seasons.CountAsync(), await context.Teams.CountAsync(), await context.PlayerSeasonStats.CountAsync(), await context.Users.CountAsync(),
        await context.RecordedGames.CountAsync(), await context.SeasonMatches.CountAsync(),
        await context.HistoricalProvenance.CountAsync(p => p.Kind == HistoricalProvenanceKind.Created));

    /// <summary>The season of the archive with the most stat lines in one entry, and that entry, cut to a third of its lines.</summary>
    private static (HistoricalArchiveInput Archive, string SeasonName) LosingMostOfASeason()
    {
        var archive = ArchiveCopy();
        var entry = archive.Seasons.Seasons.Where(s => !s.IsPlayoffs && !HistoricalKeys.IsLateLeague(s.League, s.Format, s.SeasonName))
            .OrderByDescending(s => s.Players.Count).First();
        var kept = entry.Players.Take(entry.Players.Count / 3).ToList();
        entry.Players.Clear();
        entry.Players.AddRange(kept);
        return (archive, entry.SeasonName);
    }

    [Test]
    public async Task ImportingTheSameArchiveAgain_ChangesNothing_ButWhereEachRowWasLastRead()
    {
        await using var context = Context();
        var before = await CountsOf(context);
        var firstRun = await context.HistoricalProvenance.Where(p => p.Kind == HistoricalProvenanceKind.Read).Select(p => p.RunID).Distinct().ToListAsync();

        var report = await Import(context).Run(ArchiveCopy(), new HistoricalImportRunOptions());

        var after = await CountsOf(context);
        var readRuns = await context.HistoricalProvenance.Where(p => p.Kind == HistoricalProvenanceKind.Read).Select(p => p.RunID).Distinct().ToListAsync();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.Errors, Is.Empty);
            Assert.That((report.SeasonsCreated, report.TeamsCreated, report.StatsInserted, report.DummyUsersCreated, report.SeasonMatchesCreated),
                Is.EqualTo((0, 0, 0, 0, 0)), "nothing made again");
            Assert.That((report.TeamsRemoved, report.StatsRemoved, report.SeasonMatchesRemoved, report.RecordedGamesRemoved, report.SeasonsRetired),
                Is.EqualTo((0, 0, 0, 0, 0)), "nothing taken away");
            Assert.That(after, Is.EqualTo(before), "the same rows, and the same cells that made them");
            Assert.That(readRuns.Intersect(firstRun), Is.Empty, "every row read again names this run as where it was last read");
        }
    }

    [Test]
    public async Task ADryRunOfAnArchiveThatLostRows_SaysWhatItWouldRemove_AndChangesNothing()
    {
        var (archive, seasonName) = LosingMostOfASeason();
        await using var context = Context();
        var before = await CountsOf(context);

        var report = await Import(context).Run(archive, new HistoricalImportRunOptions { DryRun = true });

        var removal = report.SeasonRemovals.SingleOrDefault(r => r.SeasonName == seasonName);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.Errors, Is.Empty);
            Assert.That(removal?.StatsRemoved, Is.GreaterThan(0), $"{seasonName}: the stat lines it would remove");
            Assert.That(removal?.Stopped, Is.False, "a dry run stops nothing: it removes nothing");
            Assert.That(await CountsOf(context), Is.EqualTo(before), "rolled back, every season");
        }
    }

    [Test]
    public async Task AGuardedRunOfAnArchiveThatLostRows_StopsThatSeasonForReview()
    {
        var (archive, seasonName) = LosingMostOfASeason();
        await using var context = Context();
        var statsBefore = await context.PlayerSeasonStats.CountAsync(s => s.Season.SeasonName == seasonName);

        var report = await Import(context).Run(archive, new HistoricalImportRunOptions { Guardrail = new HistoricalGuardrailOptions() });

        var removal = report.SeasonRemovals.SingleOrDefault(r => r.SeasonName == seasonName);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.Errors, Is.Empty);
            Assert.That(removal?.Stopped, Is.True, $"{seasonName}: more than a fifth of its lines gone");
            Assert.That(report.Warnings, Has.Some.Contains("stopped for review"));
            Assert.That(await context.PlayerSeasonStats.CountAsync(s => s.Season.SeasonName == seasonName), Is.EqualTo(statsBefore), "its rows stay until a sysadmin decides");
        }
    }
}
