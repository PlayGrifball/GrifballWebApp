using System.Globalization;
using System.Linq.Expressions;
using GrifballWebApp.Application.Database;
using GrifballWebApp.Domain.League;
using GrifballWebApp.Domain.Players;
using GrifballWebApp.Domain.Shared;
using Microsoft.EntityFrameworkCore;
using GrifballWebApp.Application.Historical;
using GrifballWebApp.Application.Queries;
using GrifballWebApp.Application.Seasons;

namespace GrifballWebApp.Application.Search;

/// <summary>
/// The quick search behind the Ctrl+K navigator: players by their current gamertag, Discord or display name and their
/// past gamertags (<see cref="Domain.Players.XboxGamertagHistory"/>), teams by name (each season's team on its own,
/// linking to that season's roster) and seasons by name or by a year they ran in. Text compares case-insensitively
/// on every database (the context's collation), so plain Contains/StartsWith are used.
/// </summary>
public class QuickSearchService
{
    /// <summary>The most hits of each kind returned.</summary>
    public const int Limit = 8;
    /// <summary>The fewest characters searched for (a year is searched for whatever its length).</summary>
    public const int MinLength = 2;
    /// <summary>The longest query searched for; a longer one is cut to this length.</summary>
    public const int MaxLength = 64;

    private readonly IApplicationDbContext _context;
    private readonly SeasonVisibility _visibility;

    public QuickSearchService(IApplicationDbContext context, SeasonVisibility visibility)
    {
        _visibility = visibility;
        _context = context;
    }

    /// <summary>
    /// The hits for <paramref name="query"/>; none of any kind when it is shorter than <see cref="MinLength"/>. Teams and seasons
    /// are of the seasons <paramref name="viewer"/> may see (staff: those not announced yet too, #435).
    /// </summary>
    public async Task<QuickSearchDto> SearchAsync(string? query, SeasonViewer viewer = SeasonViewer.Public, CancellationToken ct = default)
    {
        if (Clean(query) is not { } q)
            return new QuickSearchDto { Players = [], Teams = [], Seasons = [] };

        return new QuickSearchDto
        {
            Players = await SearchPlayers(q, Limit, ct),
            Teams = await SearchTeams(q, viewer, ct),
            Seasons = await SearchSeasons(q, viewer, ct),
        };
    }

    /// <summary>The player hits alone, by the same rules: the leaderboards' player search.</summary>
    public Task<QuickSearchPlayerDto[]> SearchPlayersAsync(string? query, CancellationToken ct = default)
        => SearchPlayersAsync(query, Limit, ct);

    /// <summary>The player hits alone, capped at <paramref name="limit"/> (null: all matching players).</summary>
    public async Task<QuickSearchPlayerDto[]> SearchPlayersAsync(string? query, int? limit, CancellationToken ct = default)
        => Clean(query) is { } q ? await SearchPlayers(q, limit, ct) : [];

    /// <summary>The query trimmed and cut to <see cref="MaxLength"/>; null when shorter than <see cref="MinLength"/>.</summary>
    private static string? Clean(string? query)
    {
        var q = (query ?? "").Trim();
        if (q.Length > MaxLength)
            q = q[..MaxLength].TrimEnd();
        return q.Length < MinLength ? null : q;
    }

    private static readonly string[] ExcludedDummyUserNames =
    [
        "HISTORICAL:TOTAL",
        "HISTORICAL:TOTALS",
        "HISTORICAL:TOTAL:",
        "HISTORICAL:TOTALS:",
        "HISTORICAL:AVERAGE",
        "HISTORICAL:AVERAGES",
        "HISTORICAL:AVERAGE:",
        "HISTORICAL:AVERAGES:",
        "HISTORICAL:SUBTOTAL",
        "HISTORICAL:SUBTOTALS",
        "HISTORICAL:SUB TOTAL",
        "HISTORICAL:SUB TOTALS",
        "HISTORICAL:SUB-TOTAL",
        "HISTORICAL:SUB-TOTALS",
        "HISTORICAL:SUB AVERAGE",
        "HISTORICAL:SUB AVERAGES",
        "HISTORICAL:SUBAVERAGE",
        "HISTORICAL:SUBAVERAGES",
        "HISTORICAL:TEAM TOTAL",
        "HISTORICAL:TEAM TOTALS",
        "HISTORICAL:TEAM AVERAGE",
        "HISTORICAL:TEAM AVERAGES",
        "HISTORICAL:GRAND TOTAL",
        "HISTORICAL:GRAND TOTALS",
        "HISTORICAL:GRAND-TOTAL",
        "HISTORICAL:GRAND-TOTALS",
        "HISTORICAL:GRAND AVERAGE",
        "HISTORICAL:GRAND AVERAGES",
        "HISTORICAL:LEAGUE TOTAL",
        "HISTORICAL:LEAGUE TOTALS",
        "HISTORICAL:LEAGUE AVERAGE",
        "HISTORICAL:LEAGUE AVERAGES",
        "HISTORICAL:LEAGUE AVERAGE:",
        "HISTORICAL:LEAGUE AVERAGES:",
        "HISTORICAL:LEAGUE TOTALS PER MINUTE",
        "HISTORICAL:LEAGUE TOTALS PER GAME",
        "HISTORICAL:SEASON TOTAL",
        "HISTORICAL:SEASON TOTALS",
        "HISTORICAL:SEASON AVERAGE",
        "HISTORICAL:SEASON AVERAGES",
        "HISTORICAL:COMBINED TOTAL",
        "HISTORICAL:COMBINED TOTALS",
        "HISTORICAL:COMBINED AVERAGE",
        "HISTORICAL:COMBINED AVERAGES",
        "HISTORICAL:OVERALL TOTAL",
        "HISTORICAL:OVERALL TOTALS",
        "HISTORICAL:OVERALL AVERAGE",
        "HISTORICAL:OVERALL AVERAGES",
        "HISTORICAL:PLAYOFF TOTAL",
        "HISTORICAL:PLAYOFF TOTALS",
        "HISTORICAL:PLAYOFF AVERAGE",
        "HISTORICAL:PLAYOFF AVERAGES",
        "HISTORICAL:PLAYOFFS TOTAL",
        "HISTORICAL:PLAYOFFS TOTALS",
        "HISTORICAL:PLAYOFFS AVERAGE",
        "HISTORICAL:PLAYOFFS AVERAGES",
        "HISTORICAL:REGULAR SEASON TOTAL",
        "HISTORICAL:REGULAR SEASON TOTALS",
        "HISTORICAL:REGULAR SEASON AVERAGE",
        "HISTORICAL:REGULAR SEASON AVERAGES",
        "HISTORICAL:TEAM STATS",
        "HISTORICAL:TOTAL KILLS",
        "HISTORICAL:TOTAL DEATHS",
        "HISTORICAL:TOTAL GAMES",
        "HISTORICAL:TOTAL STATS",
        "HISTORICAL:TOTAL SCORE",
        "HISTORICAL:TOTAL COST",
    ];

    /// <summary>Excludes dummy placeholders whose normalized user name is a known summary/totals label.</summary>
    private static Expression<Func<User, bool>> IsNotTotalsPlaceholder() =>
        u => !(u.IsDummyUser
            && u.XboxUserID == null
            && u.DiscordUserID == null
            && u.NormalizedUserName != null
            && (ExcludedDummyUserNames.Contains(u.NormalizedUserName)
                || u.NormalizedUserName.StartsWith("HISTORICAL:TOTAL STATS ")
                || u.NormalizedUserName.StartsWith("HISTORICAL:TOTALS FOR ")
                || u.NormalizedUserName.StartsWith("HISTORICAL:TOTAL FOR TEAM ")
                || u.NormalizedUserName.StartsWith("HISTORICAL:TOTAL - ")
                || u.NormalizedUserName.StartsWith("HISTORICAL:TOTALS - ")
                || u.NormalizedUserName.StartsWith("HISTORICAL:TOTAL: ")
                || u.NormalizedUserName.StartsWith("HISTORICAL:TOTALS: ")
                || u.NormalizedUserName.StartsWith("HISTORICAL:SUBTOTAL (")
                || u.NormalizedUserName.StartsWith("HISTORICAL:SUBTOTAL(")
                || u.NormalizedUserName.StartsWith("HISTORICAL:TOTAL (")
                || u.NormalizedUserName.StartsWith("HISTORICAL:TOTALS (")));

    /// <summary>The most players listed for a search of three or more characters: far beyond any name searched for, and a bound on
    /// what an anonymous request can make the server load.</summary>
    public const int ManyLimit = 100;

    private sealed class PlayerCandidate
    {
        public int Id { get; init; }
        public string? UserName { get; init; }
        public string Name { get; init; } = "";
        public bool HasXbox { get; init; }
        public bool HasDiscord { get; init; }
        public bool IsDummyUser { get; init; }
        public string Matched { get; init; } = "";
        public int Rank { get; init; }

        public bool IsRealPlayer => !(IsDummyUser && !HasXbox && !HasDiscord
            && HistoricalKeys.IsTotalsLabel(User.PlaceholderGamertagOf(UserName) ?? Name));
    }

    private static async Task<List<PlayerCandidate>> FetchCurrentPlayersAsync(IQueryable<PlayerCandidate> query, int? limit, CancellationToken ct)
    {
        if (limit is not int max)
            return (await query.ToListAsync(ct)).Where(u => u.IsRealPlayer).ToList();

        // Over-fetch in pages so any unseen summary-label dummy rows filtered in memory cannot starve Take(max)
        var results = new List<PlayerCandidate>(max);
        var batchSize = Math.Max(max * 4, 32);
        var skip = 0;
        var more = true;
        while (more && results.Count < max)
        {
            var batch = await query.Skip(skip).Take(batchSize).ToListAsync(ct);
            results.AddRange(batch.Where(u => u.IsRealPlayer).Take(max - results.Count));
            skip += batchSize;
            more = batch.Count == batchSize;
        }
        return results;
    }

    /// <summary>
    /// Players whose current name (gamertag, Discord name or display name) or a past gamertag holds the query: those
    /// with the name matched starting with it first, then by that name. A player whose current name holds the query is
    /// listed by it, never by a past gamertag. A past gamertag that is their current one (normalized as the profile
    /// does, <see cref="HistoricalKeys.Normalize"/>) is not an alias.
    /// </summary>
    private async Task<QuickSearchPlayerDto[]> SearchPlayers(string q, int? limit, CancellationToken ct)
    {
        // Ranked in the database by the same keys as the merged list below, so the few taken are the first of it
        var currentQuery = _context.Users.AsNoTracking()
            .Where(NameHolds(q))
            .Where(IsNotTotalsPlaceholder())
            .Select(ModelRules.Inline((User u) => new PlayerCandidate
            {
                Id = u.Id,
                UserName = u.UserName,
                Name = u.XboxUser!.Gamertag ?? u.DiscordUser!.DiscordUsername ?? u.DisplayName ?? "",
                HasXbox = u.XboxUserID != null,
                HasDiscord = u.DiscordUserID != null,
                IsDummyUser = u.IsDummyUser,
                // The name the query matched: the first starting with it, else the first holding it
                Matched = u.Apply(NameStartingWith(q, NameHolding(q))),
                Rank = u.Apply(NameStarts(q)) ? 0 : 1,
            }))
            .OrderBy(u => u.Rank).ThenBy(u => u.Matched).ThenBy(u => u.Id);

        var current = await FetchCurrentPlayersAsync(currentQuery, limit, ct);

        // From the past gamertags holding the query (not every player's history), of players whose current names do
        // not; one row per player below, so a renamer's many aliases take no room
        var pastRows = await (
                from h in _context.XboxUsers.PastGamertags().Where(h => h.Gamertag.Contains(q))
                join u in _context.Users.AsNoTracking().Where(NameLacks(q)) on (long?)h.XboxUserID equals u.XboxUserID
                select new
                {
                    u.Id,
                    Name = u.XboxUser!.Gamertag ?? u.DiscordUser!.DiscordUsername ?? u.DisplayName ?? "",
                    Current = u.XboxUser!.Gamertag,
                    h.Gamertag,
                    h.NormalizedGamertag,
                    Rank = h.Gamertag.StartsWith(q) ? 0 : 1,
                })
            .ToListAsync(ct);
        var past = pastRows
            .Where(h => h.NormalizedGamertag != HistoricalKeys.Normalize(h.Current))
            .GroupBy(h => h.Id)
            .Select(g => g.OrderBy(h => h.Rank).ThenBy(h => h.Gamertag, StringComparer.OrdinalIgnoreCase).First());

        var merged = current
            .Select(u => (u.Rank, Dto: new QuickSearchPlayerDto
            {
                UserID = u.Id,
                Name = u.Name,
                PastGamertag = null,
                MatchedName = string.Equals(u.Matched, u.Name, StringComparison.OrdinalIgnoreCase) ? null : u.Matched,
                Kind = u.HasXbox ? QuickSearchPlayerKind.Xbox : u.IsDummyUser ? QuickSearchPlayerKind.Archive : null,
            }))
            // A past gamertag is found through the player's Xbox account's history: they have one
            .Concat(past.Select(h => (h.Rank, Dto: new QuickSearchPlayerDto { UserID = h.Id, Name = h.Name, PastGamertag = h.Gamertag, Kind = QuickSearchPlayerKind.Xbox })))
            .OrderBy(p => p.Rank)
            .ThenBy(p => p.Dto.PastGamertag ?? p.Dto.MatchedName ?? p.Dto.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(p => p.Dto.UserID);

        var players = (limit is int cap ? merged.Take(cap) : merged)
            .Select(p => p.Dto)
            .ToArray();

        await AddArchiveYears(players, ct);
        return players;
    }

    /// <summary>The archive players' years, from the seasons they played or won a title in: chunked queries for those listed.</summary>
    private async Task AddArchiveYears(QuickSearchPlayerDto[] players, CancellationToken ct)
    {
        var archive = players.Where(p => p.Kind == QuickSearchPlayerKind.Archive).Select(p => p.UserID).ToList();
        if (archive.Count == 0)
            return;

        var years = new Dictionary<int, string>();
        foreach (var batch in archive.Chunk(500))
        {
            var starts = await _context.PlayerSeasonStats.AsNoTracking().Where(s => batch.Contains(s.UserID)).Select(s => new { s.UserID, s.Season.SeasonStart })
                .Concat(_context.Seasons.Championships().Where(c => batch.Contains(c.UserID)).Select(c => new { c.UserID, c.Season.SeasonStart }))
                .ToListAsync(ct);
            foreach (var g in starts.GroupBy(s => s.UserID))
                years[g.Key] = YearSpan(g.Min(s => s.SeasonStart).Year, g.Max(s => s.SeasonStart).Year);
        }
        foreach (var p in players)
            p.Years = years.GetValueOrDefault(p.UserID);
    }

    /// <summary>Whether one of the player's current names starts with the query.</summary>
    private static Expression<Func<User, bool>> NameStarts(string q) =>
        u => (u.XboxUser != null && u.XboxUser.Gamertag.StartsWith(q))
            || (u.DiscordUser != null && u.DiscordUser.DiscordUsername.StartsWith(q))
            || (u.DisplayName != null && u.DisplayName.StartsWith(q));

    /// <summary>The first of the player's current names (gamertag, Discord name, display name) starting with the query, else <paramref name="otherwise"/>.</summary>
    private static Expression<Func<User, string>> NameStartingWith(string q, Expression<Func<User, string>> otherwise) =>
        u => u.XboxUser != null && u.XboxUser.Gamertag.StartsWith(q) ? u.XboxUser.Gamertag
            : u.DiscordUser != null && u.DiscordUser.DiscordUsername.StartsWith(q) ? u.DiscordUser.DiscordUsername
            : u.DisplayName != null && u.DisplayName.StartsWith(q) ? u.DisplayName
            : u.Apply(otherwise);

    /// <summary>The first of the player's current names holding the query (the display name, or none, when no other does).</summary>
    private static Expression<Func<User, string>> NameHolding(string q) =>
        u => u.XboxUser != null && u.XboxUser.Gamertag.Contains(q) ? u.XboxUser.Gamertag
            : u.DiscordUser != null && u.DiscordUser.DiscordUsername.Contains(q) ? u.DiscordUser.DiscordUsername
            : u.DisplayName ?? "";

    /// <summary>"2009", or "2009–2011" across years.</summary>
    public static string YearSpan(int first, int last) => first == last ? first.ToString(CultureInfo.InvariantCulture) : $"{first}–{last}";

    /// <summary>Whether one of the player's current names (gamertag, Discord name or display name) holds the query.</summary>
    private static Expression<Func<User, bool>> NameHolds(string q) =>
        u => (u.XboxUser != null && u.XboxUser.Gamertag.Contains(q))
            || (u.DiscordUser != null && u.DiscordUser.DiscordUsername.Contains(q))
            || (u.DisplayName != null && u.DisplayName.Contains(q));

    /// <summary>The players <see cref="NameHolds"/> leaves out: the past-gamertag search's, so no player is listed twice.</summary>
    private static Expression<Func<User, bool>> NameLacks(string q)
    {
        var holds = NameHolds(q);
        return Expression.Lambda<Func<User, bool>>(Expression.Not(holds.Body), holds.Parameters);
    }

    /// <summary>Teams whose name holds the query, of seasons <paramref name="viewer"/> may see (<see cref="SeasonVisibility.Visible"/>):
    /// names starting with it first, then the latest season's first.</summary>
    private Task<QuickSearchTeamDto[]> SearchTeams(string q, SeasonViewer viewer, CancellationToken ct)
    {
        var visibleSeasons = _visibility.Visible(viewer);
        return _context.Teams.AsNoTracking()
            .Where(t => t.TeamName.Contains(q))
            .Where(t => visibleSeasons.Any(s => s.SeasonID == t.SeasonID))
            .OrderBy(t => t.TeamName.StartsWith(q) ? 0 : 1).ThenByDescending(t => t.Season.SeasonEnd).ThenBy(t => t.TeamName).ThenBy(t => t.TeamID)
            .Take(Limit)
            .Select(t => new QuickSearchTeamDto { TeamID = t.TeamID, TeamName = t.TeamName, SeasonID = t.SeasonID, SeasonName = t.Season.SeasonName })
            .ToArrayAsync(ct);
    }

    /// <summary>
    /// Seasons <paramref name="viewer"/> may see (<see cref="SeasonVisibility.Visible"/>) whose name holds the query or, when it is
    /// a year, that ran in that year: names starting with it first, then the latest first.
    /// </summary>
    private Task<QuickSearchSeasonDto[]> SearchSeasons(string q, SeasonViewer viewer, CancellationToken ct)
    {
        var seasons = _visibility.Visible(viewer);

        if (TryParseYear(q, out var year))
        {
            var from = new DateTime(year, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            var to = from.AddYears(1);
            seasons = seasons.Where(s => s.SeasonName.Contains(q) || (s.SeasonStart < to && s.SeasonEnd >= from));
        }
        else
        {
            seasons = seasons.Where(s => s.SeasonName.Contains(q));
        }

        return seasons
            .OrderBy(s => s.SeasonName.StartsWith(q) ? 0 : 1).ThenByDescending(s => s.SeasonEnd).ThenByDescending(s => s.SeasonID)
            .Take(Limit)
            // YearSpan runs in the final projection, on the rows read
            .Select(s => new QuickSearchSeasonDto { SeasonID = s.SeasonID, SeasonName = s.SeasonName, Start = s.SeasonStart, End = s.SeasonEnd, Years = YearSpan(s.SeasonStart.Year, s.SeasonEnd.Year) })
            .ToArrayAsync(ct);
    }

    /// <summary>Whether the query is a four-digit year the league could have played in.</summary>
    public static bool TryParseYear(string q, out int year)
    {
        year = 0;
        return q.Length == 4
            && int.TryParse(q, NumberStyles.None, CultureInfo.InvariantCulture, out year)
            && year is >= 2000 and <= 2999;
    }
}
