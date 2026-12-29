using GrifballWebApp.Application.Database;
using GrifballWebApp.Application.Queries;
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

        var counts = await _context.Seasons.AsNoTracking().Where(s => s.SeasonID == season.SeasonID)
            .Select(s => new Counts(
                s.SeasonSignups.Count,
                s.SeasonSignups.Count(x => x.WillCaptain),
                s.Teams.Count,
                s.SeasonAvailability.Any(),
                s.PlayerChampionships.Any(),
                s.Awards.Any(),
                s.Awards.Where(a => a.IsDraft).Select(a => a.Name).Distinct().Count(),
                s.Ballots.Any(),
                s.AwardVotingOpenedAt != null && s.AwardVotingClosedAt == null && s.AwardVotingClosesAt > now ? s.AwardVotingClosesAt : null))
            .FirstAsync(ct);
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

        var stage = StageOf(season, matches, now);
        var (nextLabel, nextAt) = Next(season, now);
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
            Checklist = season.IsImported ? [] : await Checklist(season, stage, counts, matches, now, ct),
        };
    }

    private sealed record Counts(int Signups, int WillCaptain, int Teams, bool HasTimeslots, bool HasChampions, bool HasAwards, int DraftAwards, bool HasBallots, DateTime? VotingClosesAt);

    private sealed record MatchState(bool InBracket, bool Decided, bool HasBothTeams, bool HasTime, bool AwaitsSeed);

    private IQueryable<Season> AppSeasons() => _context.Seasons.AsNoTracking().Where(s => s.HistoricalSourceID == null);

    private async Task<Season?> Default(DateTime now, CancellationToken ct)
        => await AppSeasons().Where(Season.RunningAt(now)).OrderByDescending(s => s.SeasonStart).ThenByDescending(s => s.SeasonID).FirstOrDefaultAsync(ct)
            ?? await AppSeasons().Where(Season.NotStartedAt(now)).OrderBy(s => s.SeasonStart).ThenBy(s => s.SeasonID).FirstOrDefaultAsync(ct)
            ?? await AppSeasons().OrderByDescending(s => s.SeasonEnd).ThenByDescending(s => s.SeasonID).FirstOrDefaultAsync(ct);

    /// <summary>A running season is in its playoffs once it has a bracket and no regular match is left to play.</summary>
    private static SeasonStage StageOf(Season season, List<MatchState> matches, DateTime now) => season.PhaseAt(now) switch
    {
        SeasonPhase.Upcoming => SeasonStage.Upcoming,
        SeasonPhase.SignupsOpen => SeasonStage.SignupsOpen,
        SeasonPhase.Drafting => SeasonStage.Drafting,
        SeasonPhase.Ended => SeasonStage.Ended,
        _ => matches.Exists(m => m.InBracket) && matches.TrueForAll(m => m.InBracket || m.Decided) ? SeasonStage.Playoffs : SeasonStage.RegularSeason,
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

    private async Task<List<SeasonCheckDto>> Checklist(Season season, SeasonStage stage, Counts counts, List<MatchState> matches, DateTime now, CancellationToken ct)
        => [.. await StageChecklist(season, stage, counts, matches, now, ct), .. AwardChecks(season.SeasonID, counts)];

    /// <summary>What the awards ask of staff at any stage: voting that is open (and when it closes), and awards waiting to be published (a vote's winners are drafts too).</summary>
    private static SeasonCheckDto[] AwardChecks(int id, Counts counts)
    {
        var link = $"/seasonAwardsEdit/{id}";
        List<SeasonCheckDto> checks = [];
        if (counts.VotingClosesAt is { } closes)
            checks.Add(Check("Award voting is open", false, link, $"closes {closes:yyyy-MM-dd HH:mm} UTC"));
        if (counts.DraftAwards > 0)
            checks.Add(Check("Awards published", false, link, $"{counts.DraftAwards} not published"));
        return [.. checks];
    }

    private async Task<List<SeasonCheckDto>> StageChecklist(Season season, SeasonStage stage, Counts counts, List<MatchState> matches, DateTime now, CancellationToken ct)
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
            ],
            SeasonStage.Drafting =>
            [
                Check($"At least {FewestCaptains} captains added", counts.Teams >= FewestCaptains, $"/season/{id}/draft", $"{counts.Teams} so far"),
                Check("Captains locked", season.CaptainsLocked, $"/season/{id}/draft"),
                await EveryoneOnATeam(id, ct),
            ],
            SeasonStage.RegularSeason when isTournament =>
            [
                await EveryoneOnATeam(id, ct),
                Check("Bracket created", matches.Exists(m => m.InBracket), $"/season/{id}?tab=bracket"),
            ],
            SeasonStage.RegularSeason =>
            [
                await EveryoneOnATeam(id, ct),
                Check("Matches created", matches.Exists(m => !m.InBracket), $"/season/{id}?tab=schedule"),
                .. EveryMatchHasATime(id, matches),
                // Asked for only once it is due: when the regular matches are played
                .. matches.Count > 0 && matches.TrueForAll(m => m.Decided)
                    ? new[] { Check("Playoff bracket created", false, $"/season/{id}?tab=bracket") } : [],
            ],
            SeasonStage.Playoffs =>
            [
                None("Bracket seeded", matches.Count(m => m.AwaitsSeed), "not seeded", $"/season/{id}?tab=bracket"),
                .. EveryMatchHasATime(id, matches),
            ],
            _ =>
            [
                None("Every match has a result", matches.Count(m => m.HasBothTeams && !m.Decided), "without a result", $"/season/{id}?tab=schedule"),
                Check("Champions recorded", counts.HasChampions, $"/season/{id}?tab=bracket"),
                Check("Awards set up for voting, or given", counts.HasAwards || counts.HasBallots, $"/seasonAwardsEdit/{id}"),
            ],
        };
    }

    private async Task<SeasonCheckDto> EveryoneOnATeam(int seasonID, CancellationToken ct)
    {
        var rostered = _context.Teams.Where(t => t.SeasonID == seasonID).Rosters();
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

    private static SeasonCheckDto Check(string title, bool done, string link, string? detail = null)
        => new() { Title = title, Done = done, Detail = done ? null : detail, Link = link };

    /// <summary>Done when there are none left: "3 without a team".</summary>
    private static SeasonCheckDto None(string title, int left, string what, string link) => Check(title, left == 0, link, $"{left} {what}");
}
