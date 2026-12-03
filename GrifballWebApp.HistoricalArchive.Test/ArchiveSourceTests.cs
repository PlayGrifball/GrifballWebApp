namespace GrifballWebApp.HistoricalArchive.Test;

/// <summary>The copy of the sources, and the build of the import's input from it.</summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
public class ArchiveSourceTests
{
    /// <summary>
    /// A copy with the database's snapshots has every source the import reads. A copy without them (downloaded only, as
    /// on GitHub's runners) can't have a sheet that went private or was deleted, which only the database still has: those
    /// are a warning (the fill's problems say why each failed), and their seasons are left out of the run.
    /// </summary>
    [Test]
    public void Copy_HasEverySourceTheImportReads()
    {
        var missing = ArchiveSnapshots.ImportedEntries().Select(e => e.HistoricalSourceID).Where(id => !Archive.Snapshots.Manifest.ContainsKey(id)).ToList();
        if (!Archive.Snapshots.HasDatabaseSnapshots && missing.Count > 0)
            Assert.Warn($"Not in a copy without the database's snapshots, so not imported in this run: {string.Join(", ", missing)}");
        else
            Assert.That(missing, Is.Empty, "Sources with a config that the copy has no content of");
    }

    /// <summary>
    /// What the build leaves out because the sheet itself has no more (each sorted in docs/historical-import.md, "Build
    /// warnings the sheets account for"), as the build words it: a count that changes, or any other warning, fails.
    /// </summary>
    private static readonly string[] Accepted =
    [
        // Results naming one team: a blank winner or loser cell
        "2021-wl21-legacy-stats/Game Results: 16 results naming one team only left out",
        // Per-game rows of one side only: a game stopped after 77 seconds, and the last rows of a tab
        "2022-h3-action-stats/Match_History: 1 games with only one side left out",
        "late-league-aspence-main/H3S7_MatchH: 1 games with only one side left out",
        // Block titles "A vs B No Stats" (one "5-0 NO STATS"): no player won, so no winner
        "2019-sl19-schedule-stats/Game Results: 11 games titled \"vs\" with no winner left out",
        // grifball.com: games entered twice (their lines the 18), and guests and copied rows under one gamertag
        "history-grifball-com-db: Matches: 2 game(s) listed twice, skipped",
        "history-grifball-com-db: Matches: 23 second player line(s) for a player in one game, skipped",
        "history-grifball-com-db: Matches: 18 player line(s) of no listed game or of neither side, skipped",
        // grifball.info: all-time totals (-1), Summer League 2011 again (14, read from the agla_* tables), a row of
        // NULLs ("rush"), and rows that don't say enough or say it twice
        "history-grifball-info-db: hr_pstats: 4737 row(s) of season -1, which its config doesn't name, skipped",
        "history-grifball-info-db: hr_pstats: 363 row(s) of season 14, which its config doesn't name, skipped",
        "history-grifball-info-db: agla_playerstats: 1 row(s) of season rush, which its config doesn't name, skipped",
        "history-grifball-info-db: gb_teamstats: 193 game(s) of season 14, which hr_pstats's config doesn't name, skipped",
        "history-grifball-info-db: gb_teamstats: 128 row(s) without both sides or a result, skipped",
        "history-grifball-info-db: h_games: 2 row(s) without both sides or a result, skipped",
        "history-grifball-info-db: h_games: 18 second player line(s) for a player in one game, skipped",
        "history-grifball-info-db: agla_gamesreported: 13 game(s) of season (none), which agla_playerstats's config doesn't name, skipped",
        "history-grifball-info-db: agla_gamesreported: 5 second player line(s) for a player in one game, skipped",
        // Schedules: a result without a score, and meetings the sheets have no game (left) to date
        "2017-ggl-sml17-standings/Schedule: results not read: TANK over JFLB",
        "2017-ggl-sml17-standings/Schedule: 14 of 44 scheduled meetings date no game",
        "2019-sl19-schedule-stats/Schedule: 5 of 55 scheduled meetings date no game",
        "2020-fl20-pc-schedule-stats/Full Schedule: 2 of 56 scheduled meetings date no game",
        "2020-wl20-reach-pc-schedule/Full Schedule: 7 of 28 scheduled meetings date no game",
        "2021-wl21-schedule/Legacy Schedule: 10 of 46 scheduled meetings date no game",
        "2023-gwl-sl23-reach-stats/Schedule: 4 of 61 scheduled meetings date no game",
        // SL23's list of every pair's rescheduled dates, below its weeks
        "2023-gwl-sl23-reach-stats/Schedule: 9 row(s) of matches below a week's row not read (under no day)",
    ];

    /// <summary>The build's warnings are exactly those the sheets account for (<see cref="Accepted"/>), each once. Of a
    /// copy without a source (see <see cref="Copy_HasEverySourceTheImportReads"/>), the warnings of the sources it has whose
    /// config names none it lacks, and not those saying they lack one.</summary>
    [Test]
    public void Build_HasNoWarnings()
    {
        var entries = ArchiveSnapshots.ImportedEntries().ToList();
        var missing = entries.Select(e => e.HistoricalSourceID).Where(id => !Archive.Snapshots.Manifest.ContainsKey(id)).ToList();
        var withoutOne = entries.Where(e => missing.Exists(id => e.HistoricalSourceID == id || e.Config!.ToJson().Contains(id, StringComparison.OrdinalIgnoreCase)))
            .Select(e => e.HistoricalSourceID).ToHashSet(StringComparer.OrdinalIgnoreCase);
        // A warning starts with its source's ID
        bool Comparable(string warning) => !withoutOne.Contains(warning.Split('/', ':')[0]) && !missing.Exists(id => warning.Contains(id, StringComparison.OrdinalIgnoreCase));

        Assert.That(Archive.Build.Warnings.Where(Comparable), Is.EquivalentTo(Accepted.Where(Comparable)),
            "What the build could not read (a missing tab, an unreadable snapshot, a link without a match)");
    }

    [Test]
    public void Build_HasSeasonsOfEverySourceWithStats()
    {
        var withStats = ArchiveSnapshots.ImportedEntries().Where(e => e.Config!.Tabs.Count > 0 || e.Config.Tables.Count > 0).Select(e => e.HistoricalSourceID);
        var built = Archive.Build.Input.Seasons.Seasons.Select(s => s.SourceWorkbook).ToHashSet(StringComparer.OrdinalIgnoreCase);

        Assert.That(withStats.Where(id => !built.Contains(id)), Is.Empty, "Sources whose stats tabs or tables made no season");
    }
}
