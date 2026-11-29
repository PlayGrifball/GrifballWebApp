using System.Globalization;
using System.Text.RegularExpressions;
using GrifballWebApp.Domain.Archive;
using GrifballWebApp.Domain.LateLeague;
using GrifballWebApp.Domain.League;
using GrifballWebApp.Domain.Players;
using GrifballWebApp.Infrastructure;
using GrifballWebApp.Infrastructure.Excel;
using Microsoft.EntityFrameworkCore;

namespace GrifballWebApp.HistoricalArchive.Test;

/// <summary>
/// Where the import says each row of the whole archive came from (HistoricalProvenance): every row it made has a row of
/// provenance, the cells each names hold the text it kept (the sheets' own row numbers, their empty rows counted), and
/// each names the snapshot it was read from. Each test names what falls short.
/// </summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
public partial class ArchiveProvenanceTests
{
    /// <summary>The most of each kind of shortfall a failure lists.</summary>
    private const int Listed = 20;

    private static async Task<HashSet<string>> Keys(GrifballContext context, string entity)
        => (await context.HistoricalProvenance.AsNoTracking().Where(p => p.Entity == entity).Select(p => p.EntityKey).Distinct().ToListAsync()).ToHashSet();

    private static async Task<List<string>> Without<T>(GrifballContext context, IQueryable<int> ids) where T : class
    {
        var keys = await Keys(context, typeof(T).Name);
        return [.. (await ids.ToListAsync()).Select(id => id.ToString(CultureInfo.InvariantCulture)).Where(id => !keys.Contains(id))];
    }

    [Test]
    public async Task EveryRowTheImportMade_SaysWhereItCameFrom()
    {
        await using var context = Archive.NewContext();
        var imported = context.Seasons.Where(s => s.HistoricalSourceID != null);
        var shortfalls = new Dictionary<string, List<string>>
        {
            [nameof(Season)] = await Without<Season>(context, imported.Select(s => s.SeasonID)),
            [nameof(MatchmakingSeason)] = await Without<MatchmakingSeason>(context, context.MatchmakingSeasons.Where(s => s.HistoricalSourceID != null).Select(s => s.MatchmakingSeasonID)),
            [nameof(Team)] = await Without<Team>(context, context.Teams.Where(t => imported.Any(s => s.SeasonID == t.SeasonID)).Select(t => t.TeamID)),
            [nameof(TeamPlayer)] = await Without<TeamPlayer>(context, context.Set<TeamPlayer>().Where(p => imported.Any(s => s.SeasonID == p.Team.SeasonID)).Select(p => p.TeamPlayerID)),
            [nameof(PlayerSeasonStat)] = await Without<PlayerSeasonStat>(context, context.PlayerSeasonStats.Select(p => p.PlayerSeasonStatID)),
            [nameof(MatchmakingPlayerStat)] = await Without<MatchmakingPlayerStat>(context, context.MatchmakingPlayerStats.Select(p => p.MatchmakingPlayerStatID)),
            [nameof(MatchmakingLadderRank)] = await Without<MatchmakingLadderRank>(context, context.MatchmakingLadderRanks.Select(r => r.MatchmakingLadderRankID)),
            [nameof(SeasonMatch)] = await Without<SeasonMatch>(context, context.SeasonMatches.Where(m => imported.Any(s => s.SeasonID == m.SeasonID)).Select(m => m.SeasonMatchID)),
            [nameof(RecordedGame)] = await Without<RecordedGame>(context, context.RecordedGames.Select(g => g.RecordedGameID)),
            [nameof(PlayerChampionship)] = await Without<PlayerChampionship>(context, context.Set<PlayerChampionship>().Select(c => c.PlayerChampionshipID)),
            [nameof(SeasonAward)] = await Without<SeasonAward>(context, context.Set<SeasonAward>().Select(a => a.SeasonAwardID)),
            // The placeholders the import made: every real user here is one
            [nameof(User)] = await Without<User>(context, context.Users.Where(u => u.IsDummyUser).Select(u => u.Id)),
        };

        using (Assert.EnterMultipleScope())
        {
            foreach (var (entity, missing) in shortfalls)
                Assert.That(missing, Is.Empty, $"{entity}: {missing.Count} without provenance, e.g. {string.Join(", ", missing.Take(Listed))}");
        }
    }

    [Test]
    public async Task EachCellRowsNamed_HoldTheTextTheyKept()
    {
        await using var context = Archive.NewContext();
        var rows = await context.HistoricalProvenance.AsNoTracking()
            .Where(p => p.Cells != null && p.Value != null && p.Sheet != null)
            .Select(p => new { p.Entity, p.EntityKey, p.SourceID, p.Sheet, p.Cells, p.Value })
            .Distinct()
            .ToListAsync();
        var wrong = new List<string>();
        var checkedCells = 0;
        foreach (var content in Archive.Snapshots.Contents())
        {
            var ofSource = rows.Where(r => r.SourceID == content.Source.HistoricalSourceID).ToList();
            if (ofSource.Count == 0 || SheetWorkbook.Read(content.Content, content.Source.CsvSheetName) is not { } workbook)
                continue;
            foreach (var row in ofSource)
            {
                // One row (a row, a cell): a block of rows or a column (a game, a draft board's team) keeps its rows' text another way
                if (Single(row.Cells!) is not var (column, number, lastColumn) || row.Value!.Contains('\n') || workbook.Sheet(row.Sheet!) is not { } sheet)
                    continue;
                var index = Enumerable.Range(0, sheet.Rows.Count).Where(r => sheet.RowNumber(r) == number).DefaultIfEmpty(-1).First();
                // The cells from the first to the last, as the parsers join them (a whole row's range ends at its last cell with text)
                var text = index < 0 ? "" : string.Join(" | ", Enumerable.Range(column, lastColumn - column + 1).Select(c => sheet.Cell(index, c)));
                checkedCells++;
                if (!Same(text, row.Value))
                    wrong.Add($"{row.SourceID}/{row.Sheet}!{row.Cells} ({row.Entity} {row.EntityKey}): kept \"{row.Value}\", the sheet has \"{text}\"");
            }
        }

        using (Assert.EnterMultipleScope())
        {
            Assert.That(checkedCells, Is.GreaterThan(0), "cells to check");
            Assert.That(wrong, Is.Empty, $"{wrong.Count} of {checkedCells} cells don't hold what was kept, e.g.\n{string.Join("\n", wrong.Take(Listed))}");
        }
    }

    [Test]
    public async Task EachRow_NamesTheSnapshotItWasReadFrom()
    {
        await using var context = Archive.NewContext();
        var snapshots = Archive.Build.Input.SnapshotIDs!;
        var rows = await context.HistoricalProvenance.AsNoTracking()
            .Select(p => new { p.SourceID, p.HistoricalSourceSnapshotID }).Distinct().ToListAsync();

        var wrong = rows.Where(r => !snapshots.TryGetValue(r.SourceID, out var id) || r.HistoricalSourceSnapshotID != id)
            .Select(r => $"{r.SourceID}: snapshot {r.HistoricalSourceSnapshotID?.ToString(CultureInfo.InvariantCulture) ?? "none"}").ToList();

        Assert.That(wrong, Is.Empty, "a source the build read names the snapshot it read; every other source is none of the build's");
    }

    /// <summary>A one-row reference: "C4" or "A5:K5" (its first and last column, on the same row); null for any other.</summary>
    private static (int Column, int Row, int LastColumn)? Single(string cells)
    {
        var m = OneRow().Match(cells);
        if (!m.Success || (m.Groups["lastRow"].Success && m.Groups["lastRow"].Value != m.Groups["row"].Value))
            return null;
        var column = ColumnIndex(m.Groups["column"].Value);
        return (column, int.Parse(m.Groups["row"].Value, CultureInfo.InvariantCulture), m.Groups["last"].Success ? ColumnIndex(m.Groups["last"].Value) : column);
    }

    private static int ColumnIndex(string letters) => letters.Aggregate(0, (n, c) => n * 26 + (c - 'A' + 1)) - 1;

    /// <summary>The kept text is the sheet's, trimmed and cut to its column.</summary>
    private static bool Same(string sheet, string kept)
    {
        var text = sheet.Trim();
        return text == kept || (kept.Length == HistoricalProvenance.MaxValueLength && text.StartsWith(kept, StringComparison.Ordinal));
    }

    [GeneratedRegex(@"^(?<column>[A-Z]+)(?<row>\d+)(?::(?<last>[A-Z]+)(?<lastRow>\d+))?$")]
    private static partial Regex OneRow();
}
