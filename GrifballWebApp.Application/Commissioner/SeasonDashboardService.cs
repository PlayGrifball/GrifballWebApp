using GrifballWebApp.Application.Database;
using GrifballWebApp.Application.Queries;
using GrifballWebApp.Application.Teams;
using GrifballWebApp.Domain.League;
using Microsoft.EntityFrameworkCore;

namespace GrifballWebApp.Application.Commissioner;

/// <summary>
/// A season as the commissioner dashboard shows it (#880): its stage, its counts, and a checklist of what the stage needs,
/// so it only asks for what is due. For staff: it shows seasons not announced yet.
/// </summary>
public class SeasonDashboardService
{
    /// <summary>The fewest captains (and teams) a season can be drafted with.</summary>
    public const int FewestCaptains = 2;

    /// <summary>How many of the season's latest roster changes it shows.</summary>
    public const int RecentRosterChangeCount = 8;

    private readonly IApplicationDbContext _context;
    private readonly TimeProvider _time;

    public SeasonDashboardService(IApplicationDbContext context, TimeProvider? time = null)
    {
        _context = context;
        _time = time ?? TimeProvider.System;
    }

    /// <summary>The seasons to pick from, latest first: those run on the site, not the archive's.</summary>
    public Task<List<DashboardSeasonDto>> ListAsync(CancellationToken ct = default)
        => AppSeasons()
            .OrderByDescending(s => s.SeasonStart).ThenByDescending(s => s.SeasonID)
            .Select(s => new DashboardSeasonDto { SeasonID = s.SeasonID, SeasonName = s.SeasonName })
            .ToListAsync(ct);

    /// <summary>
    /// The season asked for; without one, or when there is no such season, the running one, else the next to start, else the
    /// one that ended last. Null when there is none at all.
    /// </summary>
    public async Task<SeasonDashboardDto?> GetAsync(int? seasonID, CancellationToken ct = default)
    {
        var now = _time.GetUtcNow().UtcDateTime;
        var season = (seasonID is int id ? await _context.Seasons.AsNoTracking().FirstOrDefaultAsync(s => s.SeasonID == id, ct) : null)
            ?? await Default(now, ct);
        if (season is null)
            return null;

        var counts = await CountsOf(season.SeasonID, now, ct);
        var matches = await _context.SeasonMatches.AsNoTracking().Where(m => m.SeasonID == season.SeasonID)
            .Where(m => m.HomeTeamResult != SeasonMatchResult.Bye && m.AwayTeamResult != SeasonMatchResult.Bye)
            .Select(m => new MatchState(
                m.BracketMatch != null,
                m.HomeTeamResult != null || m.AwayTeamResult != null,
                m.HomeTeamID != null && m.AwayTeamID != null,
                m.ScheduledTime != null,
                m.BracketMatch != null
                    && ((m.BracketMatch.HomeTeamSeedNumber != null && m.HomeTeamID == null)
                        || (m.BracketMatch.AwayTeamSeedNumber != null && m.AwayTeamID == null))))
            .ToListAsync(ct);

        var hasRules = await _context.SeasonRules.AsNoTracking().AnyAsync(r => r.SeasonID == season.SeasonID && r.PublishedAt != null, ct);
        var isOver = await _context.Seasons.Where(Season.OverAt(now)).AnyAsync(s => s.SeasonID == season.SeasonID, ct);
        var reachedPlayoffs = await _context.Seasons.Where(Season.ReachedPlayoffs).AnyAsync(s => s.SeasonID == season.SeasonID, ct);
        var stage = StageOf(season, reachedPlayoffs, now);
        var (nextLabel, nextAt) = Next(season, now);
        var shortTeams = stage is SeasonStage.RegularSeason or SeasonStage.Playoffs && !season.IsImported ? await ShortTeams(season.SeasonID, ct) : [];
        return new SeasonDashboardDto
        {
            SeasonID = season.SeasonID,
            SeasonName = season.SeasonName,
            Stage = stage,
            NextLabel = nextLabel,
            NextAt = nextAt,
            SignupCount = counts.Signups,
            WillCaptainCount = counts.WillCaptain,
            TeamCount = counts.Teams,
            MatchCount = matches.Count,
            DecidedMatchCount = matches.Count(m => m.Decided),
            Checklist = season.IsImported ? [] : [.. await Checklist(season, stage, counts with { IsOver = isOver }, matches, hasRules, now, ct), .. ShortTeamsCheck(season.SeasonID, shortTeams)],
            RosterChanges = await RosterChanges.OfSeasonAsync(_context, season.SeasonID, RecentRosterChangeCount, ct),
            ShortTeams = shortTeams,
        };
    }

    private async Task<Counts> CountsOf(int seasonID, DateTime now, CancellationToken ct)
        => await _context.Seasons.AsNoTracking().Where(s => s.SeasonID == seasonID)
            .Select(s => new Counts(
                s.SeasonSignups.Count,
                s.SeasonSignups.Count(x => x.WillCaptain),
                s.Teams.Count,
                s.SeasonAvailability.Any(),
                s.PlayerChampionships.Any(),
                s.Awards.Any(),
                s.Awards.Where(a => a.IsDraft).Select(a => a.Name).Distinct().Count(),
                s.Ballots.Any(),
                s.AwardVotingOpenedAt != null && s.AwardVotingClosedAt == null && s.AwardVotingClosesAt > now ? s.AwardVotingClosesAt : null,
                s.AwardVotingOpenedAt != null))
            .FirstAsync(ct);

    private sealed record Counts(int Signups, int WillCaptain, int Teams, bool HasTimeslots, bool HasChampions, bool HasAwards, int DraftAwards, bool HasBallots, DateTime? VotingClosesAt, bool VotingOpened, bool IsOver = false);

    private sealed record MatchState(bool InBracket, bool Decided, bool HasBothTeams, bool HasTime, bool AwaitsSeed);

    private IQueryable<Season> AppSeasons() => _context.Seasons.AsNoTracking().Where(s => s.HistoricalSourceID == null);

    private async Task<Season?> Default(DateTime now, CancellationToken ct)
        => await AppSeasons().Where(Season.RunningAt(now)).OrderByDescending(s => s.SeasonStart).ThenByDescending(s => s.SeasonID).FirstOrDefaultAsync(ct)
            ?? await AppSeasons().Where(Season.NotStartedAt(now)).OrderBy(s => s.SeasonStart).ThenBy(s => s.SeasonID).FirstOrDefaultAsync(ct)
            ?? await AppSeasons().OrderByDescending(s => s.SeasonEnd).ThenByDescending(s => s.SeasonID).FirstOrDefaultAsync(ct);

    /// <summary>A running season is in its playoffs once its matches have come to them (<see cref="Season.ReachedPlayoffs"/>).</summary>
    private static SeasonStage StageOf(Season season, bool reachedPlayoffs, DateTime now) => season.PhaseAt(now) switch
    {
        SeasonPhase.Upcoming => SeasonStage.Upcoming,
        SeasonPhase.SignupsOpen => SeasonStage.SignupsOpen,
        SeasonPhase.Drafting => SeasonStage.Drafting,
        SeasonPhase.Ended => SeasonStage.Ended,
        _ => reachedPlayoffs ? SeasonStage.Playoffs : SeasonStage.RegularSeason,
    };

    /// <summary>The season's next date to come, by time: late signups may close after the draft starts.</summary>
    private static (string? Label, DateTime? At) Next(Season season, DateTime now)
    {
        (string Label, DateTime At)[] dates =
        [
            ("Signups open", season.SignupsOpen),
            ("Signups close", season.SignupsClose),
            ("Draft starts", season.DraftStart),
            ("Season starts", season.SeasonStart),
            ("Season ends", season.SeasonEnd),
        ];
        var coming = dates.Where(d => d.At > now).OrderBy(d => d.At).ToList();
        return coming.Count == 0 ? (null, null) : (coming[0].Label, coming[0].At);
    }

    private async Task<List<SeasonCheckDto>> Checklist(Season season, SeasonStage stage, Counts counts, List<MatchState> matches, bool hasRules, DateTime now, CancellationToken ct)
        => [.. await StageChecklist(season, stage, counts, matches, hasRules, now, ct), .. AwardChecks(season.SeasonID, counts)];

    /// <summary>
    /// What the awards ask of staff: once the season is over (<see cref="Season.IsOverAt"/>), awards set up or given, and those waiting to be
    /// published (a vote's winners are drafts too); at any stage, voting that is open (and when it closes).
    /// </summary>
    private static SeasonCheckDto[] AwardChecks(int id, Counts counts)
    {
        var link = $"/seasonAwardsEdit/{id}";
        List<SeasonCheckDto> checks = [];
        // Done with an award given or drafted, or voting open: awards put to the vote and never opened, or a vote that gave none, leave a season without
        if (counts.IsOver)
            checks.Add(Check("Awards set up for voting, or given", counts.HasAwards || counts.VotingClosesAt is not null, link, AwardsMissing(counts)));
        if (counts.VotingClosesAt is { } closes)
            checks.Add(Check("Award voting is open", false, link, $"closes {closes:yyyy-MM-dd HH:mm} UTC"));
        if (counts.IsOver && counts.DraftAwards > 0)
            checks.Add(Check("Awards published", false, link, $"{counts.DraftAwards} not published"));
        return [.. checks];
    }

    private async Task<List<SeasonCheckDto>> StageChecklist(Season season, SeasonStage stage, Counts counts, List<MatchState> matches, bool hasRules, DateTime now, CancellationToken ct)
    {
        var id = season.SeasonID;
        var isTournament = season.Format is SeasonFormat.Tournament;
        return stage switch
        {
            SeasonStage.Upcoming =>
            [
                Check("Public by the time signups open", season.IsPublicBySignups(now), $"/seasonEdit/{id}"),
                Check("Times players can pick are set", counts.HasTimeslots, $"/seasonAvailability/{id}"),
            ],
            SeasonStage.SignupsOpen =>
            [
                Check("Public", season.IsPublicAsOf(now), $"/seasonEdit/{id}"),
                Check("Times players can pick are set", counts.HasTimeslots, $"/seasonAvailability/{id}"),
                Check($"At least {FewestCaptains} players willing to captain", counts.WillCaptain >= FewestCaptains, $"/season/{id}/signups", $"{counts.WillCaptain} so far"),
                RulesPublished(id, hasRules),
            ],
            SeasonStage.Drafting =>
            [
                Check($"At least {FewestCaptains} captains added", counts.Teams >= FewestCaptains, $"/season/{id}/draft", $"{counts.Teams} so far"),
                Check("Captains locked", season.CaptainsLocked, $"/season/{id}/draft"),
                await EveryoneOnATeam(id, ct),
                RulesPublished(id, hasRules),
            ],
            SeasonStage.RegularSeason when isTournament =>
            [
                await EveryoneOnATeam(id, ct),
                Check("Bracket created", matches.Exists(m => m.InBracket), $"/season/{id}?tab=bracket"),
                RulesPublished(id, hasRules),
            ],
            SeasonStage.RegularSeason =>
            [
                await EveryoneOnATeam(id, ct),
                Check("Matches created", matches.Exists(m => !m.InBracket), $"/season/{id}?tab=schedule"),
                .. EveryMatchHasATime(id, matches),
                // Asked for only once it is due: when the regular matches are played
                .. matches.Count > 0 && matches.TrueForAll(m => m.Decided)
                    ? new[] { Check("Playoff bracket created", false, $"/season/{id}?tab=bracket") } : [],
                RulesPublished(id, hasRules),
            ],
            SeasonStage.Playoffs =>
            [
                None("Bracket seeded", matches.Count(m => m.AwaitsSeed), "not seeded", $"/season/{id}?tab=bracket"),
                .. EveryMatchHasATime(id, matches),
                RulesPublished(id, hasRules),
            ],
            _ =>
            [
                None("Every match has a result", matches.Count(m => m.HasBothTeams && !m.Decided), "without a result", $"/season/{id}?tab=schedule"),
                Check("Champions recorded", counts.HasChampions, $"/season/{id}?tab=bracket"),
            ],
        };
    }

    /// <summary>From signups opening on, the rules players play under can be read: optional, and never among what needs attention.</summary>
    private static SeasonCheckDto RulesPublished(int seasonID, bool published)
        => new() { Title = "Rules published", Done = published, Link = $"/seasonRulesEdit/{seasonID}", Optional = true };

    /// <summary>
    /// The teams with fewer players than the season's usual team: the size most of its teams have (the larger of two as
    /// common), so one team with a player more doesn't make the rest short.
    /// </summary>
    private async Task<List<ShortTeamDto>> ShortTeams(int seasonID, CancellationToken ct)
    {
        var teams = await _context.Teams.AsNoTracking().Where(t => t.SeasonID == seasonID)
            .Select(t => new { t.TeamID, t.TeamName, Players = t.TeamPlayers.Count })
            .ToListAsync(ct);
        if (teams.Count == 0)
            return [];
        var usual = teams.GroupBy(t => t.Players).OrderByDescending(g => g.Count()).ThenByDescending(g => g.Key).First().Key;
        return [.. teams.Where(t => t.Players < usual).OrderBy(t => t.Players).ThenBy(t => t.TeamName, StringComparer.OrdinalIgnoreCase)
            .Select(t => new ShortTeamDto { TeamID = t.TeamID, TeamName = t.TeamName, PlayerCount = t.Players, Missing = usual - t.Players })];
    }

    /// <summary>Asked for only while a team is short of a player: its page for one, the season's teams for more.</summary>
    private static SeasonCheckDto[] ShortTeamsCheck(int seasonID, List<ShortTeamDto> shortTeams) => shortTeams.Count == 0 ? [] :
    [
        Check("Every team has its players", false, shortTeams.Count == 1 ? $"/season/{seasonID}/team/{shortTeams[0].TeamID}" : $"/season/{seasonID}/teams",
            shortTeams.Count == 1 ? $"{shortTeams[0].TeamName} is short" : $"{shortTeams.Count} teams are short"),
    ];

    /// <summary>Everyone who signed up is on a team, or was: a player who left one isn't waiting to be drafted.</summary>
    private async Task<SeasonCheckDto> EveryoneOnATeam(int seasonID, CancellationToken ct)
    {
        var rostered = _context.Teams.Where(t => t.SeasonID == seasonID).Memberships();
        var without = await _context.SeasonSignups.AsNoTracking()
            .CountAsync(s => s.SeasonID == seasonID && !rostered.Any(p => p.UserID == s.UserID), ct);
        return None("Everyone who signed up is on a team", without, "without a team", $"/season/{seasonID}/draft");
    }

    /// <summary>
    /// Every match that can be played: a bracket match still waiting for a team needs no time yet. Not asked for while there is
    /// none, so a season with no schedule isn't told its times are done.
    /// </summary>
    private static SeasonCheckDto[] EveryMatchHasATime(int seasonID, List<MatchState> matches)
        => matches.Exists(m => m.HasBothTeams)
            ? [None("Every match has a time", matches.Count(m => m.HasBothTeams && !m.Decided && !m.HasTime), "without a time", $"/season/{seasonID}?tab=schedule")]
            : [];

    /// <summary>Which step of the awards is missing.</summary>
    private static string AwardsMissing(Counts counts)
        => !counts.HasBallots ? "no award set up or given" : !counts.VotingOpened ? "voting not opened" : "no award given";

    private static SeasonCheckDto Check(string title, bool done, string link, string? detail = null)
        => new() { Title = title, Done = done, Detail = done ? null : detail, Link = link };

    /// <summary>Done when there are none left: "3 without a team".</summary>
    private static SeasonCheckDto None(string title, int left, string what, string link) => Check(title, left == 0, link, $"{left} {what}");
}
