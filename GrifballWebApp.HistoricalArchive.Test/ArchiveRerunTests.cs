using System.Text.Json;
using System.Text.Json.Nodes;
using GrifballWebApp.Application.HaloInfinite;
using GrifballWebApp.Application.Historical;
using GrifballWebApp.Application.Profile;
using GrifballWebApp.Domain.Archive;
using GrifballWebApp.Domain.League;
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
/// by a dry run, and stopped for review by the guardrail; a season renamed, merged into another or with a team renamed
/// leaves no row of what it was.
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

    /// <summary>The archive the build made as JSON, to change an entry's init-only names; <see cref="InputOf"/> reads it back.</summary>
    private static JsonNode ArchiveNode() => JsonSerializer.SerializeToNode(Archive.Build.Input, HistoricalArchiveInput.JsonOptions)!;

    private static HistoricalArchiveInput InputOf(JsonNode archive) => archive.Deserialize<HistoricalArchiveInput>(HistoricalArchiveInput.JsonOptions)!;

    /// <summary>The archive's season entries with their JSON, in the same order.</summary>
    private static List<(ArchiveSeason Entry, JsonObject Json)> Entries(JsonNode archive)
        => [.. Archive.Build.Input.Seasons.Seasons.Zip(archive["Seasons"]!["Seasons"]!.AsArray(), (e, j) => (e, j!.AsObject()))];

    /// <summary>An entry's sheet key, as the import keys it.</summary>
    private static string? KeyOf(ArchiveSeason entry)
        => entry.HistoricalSourceId ?? (entry.SourceWorkbook is null || entry.SourceSheet is null ? null : HistoricalKeys.SeasonSourceId(entry.SourceWorkbook, entry.SourceSheet));

    private sealed record SeasonRow(int SeasonID, string Key, string Name);

    /// <summary>The imported seasons with stats (or without), with season matches and no titles, whose every entry is keyed
    /// as the season and replaces no other sheet.</summary>
    private static async Task<List<SeasonRow>> PlainSeasons(GrifballContext context, bool withStats)
    {
        var seasons = await context.Seasons.AsNoTracking().Where(Season.ImportedFromArchive)
            .Where(s => !s.PlayerChampionships.Any() && context.SeasonMatches.Any(m => m.SeasonID == s.SeasonID)
                && context.PlayerSeasonStats.Any(p => p.SeasonID == s.SeasonID) == withStats)
            .OrderBy(s => s.SeasonID)
            .Select(s => new SeasonRow(s.SeasonID, s.HistoricalSourceID!, s.SeasonName)).ToListAsync();
        var entries = Archive.Build.Input.Seasons.Seasons;
        return [.. seasons.Where(s => entries.Any(e => KeyOf(e) == s.Key)
            && entries.Where(e => e.SeasonName == s.Name).All(e => KeyOf(e) == s.Key && e.AlsoFromSheets.Count == 0 && !HistoricalKeys.IsLateLeague(e.League, e.Format, e.SeasonName)))];
    }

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

    /// <summary>The first plain season with stats, and the archive with it renamed: "Summer League 2011" is "Summer League
    /// 2011 (Renamed)" now, keyed by another part of the same sheet.</summary>
    private static async Task<(SeasonRow Season, string Key, HistoricalArchiveInput Archive)> Renamed(GrifballContext context)
    {
        var season = (await PlainSeasons(context, withStats: true))[0];
        var archive = ArchiveNode();
        var key = season.Key.Split('#')[0] + "#renamed";
        foreach (var (_, json) in Entries(archive).Where(e => KeyOf(e.Entry) == season.Key))
        {
            json["SeasonName"] = season.Name + " (Renamed)";
            json["HistoricalSourceId"] = key;
        }
        return (season, key, InputOf(archive));
    }

    /// <summary>A season of matches only, and the archive with it made one with a season of its league with stats: its
    /// entries take that season's name.</summary>
    private static async Task<(SeasonRow Leftover, string Into, HistoricalArchiveInput Archive)> Merged(GrifballContext context)
    {
        var entries = Archive.Build.Input.Seasons.Seasons;
        var (leftover, into) = (await PlainSeasons(context, withStats: false))
            .Select(s => (Leftover: s, League: entries.First(e => KeyOf(e) == s.Key).League))
            .Select(s => (s.Leftover, Into: entries.FirstOrDefault(e => !e.IsPlayoffs && e.Players.Count > 0 && e.League == s.League
                && e.SeasonName != s.Leftover.Name && !HistoricalKeys.IsLateLeague(e.League, e.Format, e.SeasonName))?.SeasonName))
            .First(m => m.Into is not null);
        var archive = ArchiveNode();
        foreach (var (_, json) in Entries(archive).Where(e => KeyOf(e.Entry) == leftover.Key))
            json["SeasonName"] = into;
        return (leftover, into!, InputOf(archive));
    }

    [Test]
    public async Task ADryRunOfASeasonSplitIntoTiers_ShowsTheRetirement_AndChangesNothing()
    {
        await using var context = Context();
        var (season, _, archive) = await Renamed(context);
        var before = await CountsOf(context);

        var report = await Import(context).Run(archive, new HistoricalImportRunOptions { DryRun = true });

        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.Errors, Is.Empty);
            Assert.That(report.SeasonRemovals.Select(r => r.SeasonKey), Does.Contain(season.Key), $"{season.Name}: would be retired");
            Assert.That(report.Warnings, Has.Some.Contains("applying this retires it"));
            Assert.That(await CountsOf(context), Is.EqualTo(before), "rolled back");
        }
    }

    [Test]
    public async Task ADryRunOfASeasonMergedIntoAnother_ShowsTheRetirement_AndChangesNothing()
    {
        await using var context = Context();
        var (leftover, into, archive) = await Merged(context);
        var before = await CountsOf(context);

        var report = await Import(context).Run(archive, new HistoricalImportRunOptions { DryRun = true });

        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.SeasonRemovals.Select(r => r.SeasonKey), Does.Contain(leftover.Key), $"{leftover.Name}: would be retired, part of {into}");
            Assert.That(report.SeasonsRetired, Is.GreaterThan(0));
            Assert.That(await CountsOf(context), Is.EqualTo(before), "rolled back");
        }
    }

    [Test]
    public async Task ASeasonSplitIntoTiers_RetiresTheSeasonItWas()
    {
        await using var context = Context();
        var (season, key, archive) = await Renamed(context);

        var report = await Import(context).Run(archive, new HistoricalImportRunOptions());

        var successor = await context.Seasons.AsNoTracking().SingleOrDefaultAsync(s => s.HistoricalSourceID == key);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.Errors, Is.Empty);
            Assert.That(successor?.SeasonName, Is.EqualTo(season.Name + " (Renamed)"), "the season it is now");
            Assert.That(report.SeasonRemovals.Select(r => r.SeasonKey), Does.Contain(season.Key), $"{season.Name}: retired");
            Assert.That(await context.Seasons.AnyAsync(s => s.SeasonID == season.SeasonID), Is.False, $"{season.Name}: gone");
            Assert.That(await context.SeasonMatches.AnyAsync(m => m.SeasonID == season.SeasonID), Is.False, "with its schedule");
            Assert.That(await context.Teams.AnyAsync(t => t.SeasonID == season.SeasonID), Is.False, "and its teams");
        }
    }

    [Test]
    public async Task ASeasonMergedIntoAnother_RetiresTheSeasonItsSheetMade()
    {
        await using var context = Context();
        var (leftover, into, archive) = await Merged(context);

        var report = await Import(context).Run(archive, new HistoricalImportRunOptions());

        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.SeasonRemovals.Select(r => r.SeasonKey), Does.Contain(leftover.Key), $"{leftover.Name}: retired, part of {into} now");
            Assert.That(await context.Seasons.AnyAsync(s => s.SeasonID == leftover.SeasonID), Is.False, $"{leftover.Name}: gone");
            Assert.That(await context.Seasons.AnyAsync(s => s.SeasonName == into), Is.True, "the season it is part of now");
        }
    }

    [Test]
    public async Task ATeamRenamed_TakesTheOldTeamAndItsBracketAway()
    {
        await using var context = Context();
        // A bracket's team with no title, whose name no other team has: renamed everywhere the archive names it
        var slots = context.SeasonMatches.Where(m => m.BracketMatch != null);
        var bracketTeams = slots.Select(m => m.HomeTeamID).Concat(slots.Select(m => m.AwayTeamID));
        var teams = await context.Teams.AsNoTracking()
            .Where(t => t.Season.HistoricalSourceID != null && !t.PlayerChampionships.Any())
            .OrderBy(t => t.TeamID).Select(t => new { t.TeamID, t.TeamName, t.SeasonID, InBracket = bracketTeams.Contains(t.TeamID) }).ToListAsync();
        var team = teams.First(t => t.InBracket && t.TeamName.Length > 6 && t.TeamName.All(c => char.IsAsciiLetterOrDigit(c) || c == ' ')
            && teams.Count(o => string.Equals(o.TeamName, t.TeamName, StringComparison.OrdinalIgnoreCase)) == 1);
        var renamed = team.TeamName + " Renamed";
        var json = JsonSerializer.Serialize(Archive.Build.Input, HistoricalArchiveInput.JsonOptions)
            .Replace($"\"{team.TeamName}\"", $"\"{renamed}\"", StringComparison.Ordinal);

        var report = await Import(context).Run(JsonSerializer.Deserialize<HistoricalArchiveInput>(json, HistoricalArchiveInput.JsonOptions)!, new HistoricalImportRunOptions());

        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.Errors, Is.Empty);
            Assert.That(report.TeamsRemoved, Is.GreaterThan(0), $"{team.TeamName}: removed");
            Assert.That(await context.Teams.AnyAsync(t => t.TeamID == team.TeamID), Is.False, $"{team.TeamName}: gone");
            Assert.That(await context.Teams.AnyAsync(t => t.SeasonID == team.SeasonID && t.TeamName == renamed), Is.True, "the team it is now");
            Assert.That(await context.SeasonMatches.AnyAsync(m => m.HomeTeamID == team.TeamID || m.AwayTeamID == team.TeamID), Is.False, "none of its matches");
        }
    }
}
