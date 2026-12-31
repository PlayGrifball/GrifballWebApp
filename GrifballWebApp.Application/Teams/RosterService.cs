using GrifballWebApp.Application.Championships;
using GrifballWebApp.Application.Database;
using GrifballWebApp.Application.Queries;
using GrifballWebApp.Domain.League;
using Microsoft.EntityFrameworkCore;

namespace GrifballWebApp.Application.Teams;

/// <summary>
/// Staff's changes of a team's roster once its season's draft is over or the season has started (<see cref="RosterRules"/>): a
/// player added (since an earlier time, for one who has played already), one taken off with a reason (and when, if earlier),
/// another captain. The team page, /admin roster and the agents' tools all use it. Each keeps when and why (<see cref="Team.JoinSince"/>,
/// <see cref="Team.LeaveOn"/>); a refusal is a <see cref="TeamServiceException"/>, its message for whoever asked. Before
/// then, the draft board (<see cref="TeamService"/>) changes the teams. Free agents and substitutes are never put on
/// a roster: they play the matches they are needed for.
/// </summary>
public class RosterService(IApplicationDbContext context, IDatabaseLocks locks, TimeProvider time)
{
    /// <summary>
    /// What the reply says when adding or taking off a player closed a draft board that still worked (<see cref="DraftBoardIsOpenAsync"/>, asked
    /// before the change), as the site's dialog says it beforehand: the first change of the roster ends the draft board for good.
    /// </summary>
    public const string ClosedTheBoard = "This closed the draft board for good: picks and moves are made on the team's page from now on.";

    /// <summary>
    /// Whether the draft board of the team's season still works: adding a player or taking one off now
    /// closes it for good (<see cref="ClosedTheBoard"/>). A change of captain doesn't. Ask before the change.
    /// </summary>
    public async Task<bool> DraftBoardIsOpenAsync(int teamID, CancellationToken ct = default)
    {
        var seasonID = await context.Teams.Where(t => t.TeamID == teamID).Select(t => (int?)t.SeasonID).FirstOrDefaultAsync(ct);
        return seasonID is int id && !await RosterRules.DraftIsOverAsync(context, id, time.GetUtcNow().UtcDateTime, ct);
    }

    /// <summary>What the reply says of a player staff added who hadn't signed up for the season: it doesn't stop them.</summary>
    public const string NotSignedUp = "They hadn't signed up for this season.";

    /// <summary>
    /// Puts the player on the team; refused for one on a team of the season already. <paramref name="joinedAt"/> (UTC): when they
    /// joined, for a player who has played for it already, whose games since then count for it; null: now. Refused more than a
    /// day before the season's start (as its games are), in the future, or while they were on a team of the season (<see cref="Team.JoinSince"/>).
    /// A player who hadn't signed up is added all the same.
    /// </summary>
    /// <returns>Whether the player had signed up for the season: the reply says so when not (<see cref="NotSignedUp"/>).</returns>
    public async Task<bool> AddAsync(int teamID, int userID, DateTime? joinedAt = null, CancellationToken ct = default)
    {
        var signedUp = false;
        await ChangeAsync(teamID, userID, joinedAt is not null, async (team, season) =>
        {
            if (!await context.Users.AnyAsync(u => u.Id == userID, ct))
                throw new TeamServiceException("There is no such player");
            var other = await context.Teams.Rosters().Where(p => p.UserID == userID && p.Team.SeasonID == team.SeasonID && p.TeamID != teamID)
                .Select(p => p.Team.TeamName).FirstOrDefaultAsync(ct);
            if (other is not null)
                throw new TeamServiceException($"That player is on {other}: a player is on one team of a season");
            var leftAnotherAt = await context.Teams.Memberships().Where(m => m.UserID == userID && m.SeasonID == team.SeasonID && m.TeamID != teamID)
                .MaxAsync(m => m.Until, ct);
            var now = Now;
            switch (team.JoinSince(userID, joinedAt is { } at ? Utc(at) : now, season, leftAnotherAt is { } left ? Utc(left) : null, now))
            {
                case TeamRosterResult.AlreadyOnTeam:
                    throw new TeamServiceException("That player is on the team already");
                case TeamRosterResult.BeforeSeason:
                    throw new TeamServiceException("A player can't have joined more than a day before the season started: no game of it can be that early");
                case TeamRosterResult.InTheFuture:
                    throw new TeamServiceException("The time they joined can't be in the future");
                case TeamRosterResult.OnATeamThen:
                    throw new TeamServiceException("That player was on a team of the season then: give a time after they left it");
            }
            signedUp = await context.SeasonSignups.AnyAsync(SeasonSignup.Of(team.SeasonID, userID), ct);
        }, ct);
        return signedUp;
    }

    /// <summary>A time given with no zone is UTC, as the API's are.</summary>
    private static DateTime Utc(DateTime time) => time.Kind is DateTimeKind.Local ? time.ToUniversalTime() : DateTime.SpecifyKind(time, DateTimeKind.Utc);

    /// <summary>
    /// Takes the player off the team, for one of the reasons staff may give (<see cref="RosterLeave.Traded"/> is a trade's);
    /// refused for its captain. <paramref name="leftAt"/> (UTC): when they left, for one who has played for another team since;
    /// null: now. Refused before they joined, or in the future (<see cref="Team.LeaveOn"/>).
    /// </summary>
    public Task RemoveAsync(int teamID, int userID, RosterLeave why, DateTime? leftAt = null, CancellationToken ct = default) => ChangeAsync(teamID, userID, leftAt is not null, (team, season) =>
    {
        if (why is not (RosterLeave.QuitSeasonEarly or RosterLeave.Banned or RosterLeave.RemovedByStaff))
            throw new TeamServiceException("Say why they leave: they quit the season early, were banned, or were removed");
        var now = Now;
        return team.LeaveOn(userID, why, leftAt is { } at ? Utc(at) : now, season, now) switch
        {
            TeamRosterResult.NotOnTeam => throw new TeamServiceException("That player is not on the team"),
            TeamRosterResult.Captain => throw new TeamServiceException("That player is the captain: make another player captain first"),
            TeamRosterResult.InTheFuture => throw new TeamServiceException("The time they left can't be in the future"),
            TeamRosterResult.BeforeTheyJoined => throw new TeamServiceException("That player can't have left before they joined the team"),
            _ => Task.CompletedTask,
        };
    }, ct);

    /// <summary>Makes another of the team's players its captain; the captain before stays on the team. The team's open trades are
    /// closed: both captains agreed to them, and one is another now.</summary>
    public Task ChangeCaptainAsync(int teamID, int userID, CancellationToken ct = default) => ChangeAsync(teamID, userID, false, async (team, _) =>
    {
        if (team.IsCaptainedBy(userID))
            throw new TeamServiceException("That player is the captain already");
        if (team.ChangeCaptain(userID) is TeamCaptainResult.NotOnRoster)
            throw new TeamServiceException("That player is not on the team: a captain is one of its players");
        await Trades.TradeEnds.CaptainReplacedAsync(context, teamID, Now, ct);
    }, ct);

    private DateTime Now => time.GetUtcNow().UtcDateTime;

    /// <summary>
    /// One change at a time per season (as the draft's): each one's checks see the one before it. <paramref name="datedBack"/>: it
    /// gives an earlier time, so who was on the team at its final may have changed for <paramref name="userID"/>, whose title it corrects.
    /// </summary>
    private async Task ChangeAsync(int teamID, int userID, bool datedBack, Func<Team, Season, Task> change, CancellationToken ct)
    {
        var seasonID = await context.Teams.Where(t => t.TeamID == teamID).Select(t => (int?)t.SeasonID).FirstOrDefaultAsync(ct)
            ?? throw new TeamServiceException("There is no such team");
        await using var transaction = await context.Database.BeginTransactionAsync(ct);
        await locks.LockSeasonRowAsync(seasonID, ct);
        var season = await context.Seasons.AsNoTracking().SingleAsync(s => s.SeasonID == seasonID, ct);
        if (season.IsImported)
            throw new TeamServiceException("This season is from the archive: its rosters are those of its sheets");
        if (!await RosterRules.StaffMayChangeAsync(context, seasonID, Now, ct))
            throw new TeamServiceException("The draft isn't over yet: change the teams on the draft board");
        var team = await context.Teams.WithRosterHistory().SingleOrDefaultAsync(t => t.TeamID == teamID, ct)
            ?? throw new TeamServiceException("There is no such team");
        await change(team, season);
        await context.SaveChangesAsync(ct);
        // Dated back, it can change whether this player was on the champions' team at its final: their title only, no one else's
        if (datedBack)
            await new ChampionshipService(context, time).CorrectTitleOfAsync(seasonID, team.TeamID, userID, ct);
        await transaction.CommitAsync(ct);
    }
}
