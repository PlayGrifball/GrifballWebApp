using GrifballWebApp.Application.Database;
using GrifballWebApp.Domain.League;
using GrifballWebApp.Domain.Players;
using Microsoft.EntityFrameworkCore;
using GrifballWebApp.Application.Extensions;
using GrifballWebApp.Application.Queries;

namespace GrifballWebApp.Application.Championships;

/// <summary>
/// Championships (<see cref="PlayerChampionship"/>): one row per player on the winning roster of a season's tier, recorded by
/// the season (<see cref="Season.RecordChampions"/>). A season of the app's gets its title when its playoff bracket is decided
/// (<see cref="AwardFromBracketAsync"/>, after every reported, forfeited or undone result); the historical import records
/// the archive's titles itself (<see cref="Season.RecordArchivedChampions"/>).
/// </summary>
public class ChampionshipService
{
    /// <summary>The tier of a season's title when the season has no division: the app's seasons are one open tier.</summary>
    public const string DefaultTier = Season.DefaultChampionTier;

    private readonly IApplicationDbContext _context;

    public ChampionshipService(IApplicationDbContext context)
    {
        _context = context;
    }

    /// <summary>
    /// Makes <paramref name="teamID"/> the champions of the season's tier (its division, <see cref="DefaultTier"/> without
    /// one): a title for each player on the team's roster, its captain flagged, and the tier's titles of anyone else (a
    /// champion a corrected result replaced) go. It goes to the team's roster at <paramref name="wonAt"/> (UTC), so one
    /// corrected since corrects the title. Null, not known: to the roster now, unless the team holds the title already, which then
    /// stays as it is, whoever has joined or left since. A null team takes the tier's titles away. Idempotent: running it again
    /// changes nothing. An imported season keeps its record's titles: null, nothing changed. Saves.
    /// </summary>
    public async Task<ChampionshipChanges?> RecordChampionsAsync(int seasonID, int? teamID, DateTime? wonAt = null, CancellationToken ct = default)
    {
        var season = await _context.Seasons.WithChampionships().SingleAsync(s => s.SeasonID == seasonID, ct);
        if (season.IsImported)
            return null;
        var team = teamID is int id ? await _context.Teams.SingleAsync(t => t.TeamID == id, ct) : null;
        var roster = teamID is int rosterOf ? await RosterAsync(rosterOf, wonAt, ct) : [];
        var changes = season.RecordChampions(team, roster, whenItWon: wonAt is not null);
        await _context.SaveChangesAsync(ct);
        return changes;
    }

    /// <summary>
    /// Awards the season's title from its playoff bracket: the bracket's champion, once it is decided, gets the title of
    /// the season's division (<see cref="DefaultTier"/> without one); an undecided bracket (an undone final, a bracket
    /// made again or reseeded, or none any more) has none. A season imported from the archive keeps its record's titles
    /// (its bracket is rebuilt from game order and decides nothing). Reads what is saved. Returns what changed.
    /// </summary>
    public async Task<ChampionshipChanges?> AwardFromBracketAsync(int seasonID, CancellationToken ct = default)
    {
        // An imported season's titles are its champions record's: RecordChampionsAsync (Season.RecordChampions) keeps them
        var bracket = await _context.SeasonMatches.AsNoTracking()
            .Include(m => m.BracketMatch)
            .Where(m => m.SeasonID == seasonID && m.BracketMatch != null)
            .ToListAsync(ct);
        return DecidingMatchOf(bracket) is { WinnerTeamID: int champion } final
            ? await RecordChampionsAsync(seasonID, champion, await PlayedAtAsync(final, ct), ct)
            : await RecordChampionsAsync(seasonID, null, ct: ct);
    }

    /// <summary>
    /// The team that won the bracket, or null while it is undecided. Double elimination: the grand final's winner when
    /// the winner bracket's champion (the home team) wins it or it was decided by a BYE, otherwise the sudden death's.
    /// Single elimination: the winner of the last round's match. The season's bracket matches, with their slots.
    /// </summary>
    public static int? ChampionOf(IReadOnlyCollection<SeasonMatch> bracket) => DecidingMatchOf(bracket)?.WinnerTeamID;

    /// <summary>The match whose winner won the bracket (<see cref="ChampionOf"/>); null, or one with no winner, while it is undecided.</summary>
    private static SeasonMatch? DecidingMatchOf(IReadOnlyCollection<SeasonMatch> bracket)
    {
        var grandFinal = bracket.FirstOrDefault(m => m.BracketMatch!.Bracket is Bracket.GrandFinal);
        if (grandFinal is not null)
        {
            if (grandFinal.WinnerTeamID is null)
                return null;
            var suddenDeath = bracket.FirstOrDefault(m => m.BracketMatch!.Bracket is Bracket.GrandFinalSuddenDeath);
            if (grandFinal.Winner is SeasonMatchSide.Home || grandFinal.DecidedBy is SeasonMatchDecision.Bye || suddenDeath is null)
                return grandFinal;
            return suddenDeath;
        }

        return bracket.Where(m => m.BracketMatch!.Bracket is Bracket.Winner).MaxBy(m => m.BracketMatch!.RoundNumber);
    }

    /// <summary>When the match was played: its last game with a time, else its scheduled time; null when neither is known.</summary>
    private async Task<DateTime?> PlayedAtAsync(SeasonMatch match, CancellationToken ct)
        => (await _context.SeasonSeriesGames.Where(g => g.SeasonMatchID == match.SeasonMatchID)
            .Select(g => g.Match != null ? g.Match.StartTime : g.RecordedGame!.PlayedAt).ToListAsync(ct)).Max() ?? match.ScheduledTime;

    /// <summary>The team's players at <paramref name="at"/> (null: now), its captain now flagged when among them.</summary>
    private async Task<List<ChampionMember>> RosterAsync(int teamID, DateTime? at, CancellationToken ct)
    {
        var captain = await _context.Teams.Where(t => t.TeamID == teamID).Select(t => t.Captain != null ? (int?)t.Captain.UserID : null).FirstAsync(ct);
        var times = _context.Teams.Where(t => t.TeamID == teamID).Memberships();
        var then = at is DateTime wonAt
            ? times.Where(m => (m.From == null || m.From <= wonAt) && (m.Until == null || m.Until > wonAt))
            : times.Where(m => m.Until == null);
        var players = await _context.Users.AsNoTracking().Where(u => then.Any(m => m.UserID == u.Id)).OrderBy(u => u.Id)
            .Select(u => new
            {
                u.Id,
                Gamertag = u.XboxUser != null ? u.XboxUser.Gamertag : null,
                Discord = u.DiscordUser != null ? u.DiscordUser.DiscordUsername : null,
                u.DisplayName,
                u.UserName,
            })
            .ToListAsync(ct);
        return players.Select(p => new ChampionMember(p.Id, UserNames.Pick(p.Gamertag, p.Discord, p.DisplayName, p.UserName), p.Id == captain)).ToList();
    }
}
