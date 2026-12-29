using GrifballWebApp.Application.Database;
using GrifballWebApp.Application.Queries;
using GrifballWebApp.Domain.League;
using Microsoft.EntityFrameworkCore;

namespace GrifballWebApp.Application.Teams;

/// <summary>
/// Staff's changes of a team's roster once its season has started: a player added, one taken off with a reason, another
/// captain. The team page, /admin roster and the agents' tools all use it. Each keeps when and why (<see cref="Team.Join"/>,
/// <see cref="Team.Leave"/>); a refusal is a <see cref="TeamServiceException"/>, its message for whoever asked. Before the
/// season starts, the draft board (<see cref="TeamService"/>) changes the teams. Free agents and substitutes are never put on
/// a roster: they play the matches they are needed for.
/// </summary>
public class RosterService(IApplicationDbContext context, IDatabaseLocks locks, TimeProvider time)
{
    /// <summary>Puts the player on the team; refused for one on a team of the season already.</summary>
    public Task AddAsync(int teamID, int userID, CancellationToken ct = default) => ChangeAsync(teamID, async team =>
    {
        if (!await context.Users.AnyAsync(u => u.Id == userID, ct))
            throw new TeamServiceException("There is no such player");
        var other = await context.Teams.Rosters().Where(p => p.UserID == userID && p.Team.SeasonID == team.SeasonID && p.TeamID != teamID)
            .Select(p => p.Team.TeamName).FirstOrDefaultAsync(ct);
        if (other is not null)
            throw new TeamServiceException($"That player is on {other}: a player is on one team of a season");
        if (team.Join(userID, RosterJoin.AddedByStaff, Now) is TeamRosterResult.AlreadyOnTeam)
            throw new TeamServiceException("That player is on the team already");
    }, ct);

    /// <summary>
    /// Takes the player off the team, for one of the reasons staff may give (<see cref="RosterLeave.Traded"/> is a trade's);
    /// refused for its captain.
    /// </summary>
    public Task RemoveAsync(int teamID, int userID, RosterLeave why, CancellationToken ct = default) => ChangeAsync(teamID, team =>
    {
        if (why is not (RosterLeave.QuitSeasonEarly or RosterLeave.Banned or RosterLeave.RemovedByStaff))
            throw new TeamServiceException("Say why they leave: they quit the season early, were banned, or were removed");
        return team.Leave(userID, why, Now) switch
        {
            TeamRosterResult.NotOnTeam => throw new TeamServiceException("That player is not on the team"),
            TeamRosterResult.Captain => throw new TeamServiceException("That player is the captain: make another player captain first"),
            _ => Task.CompletedTask,
        };
    }, ct);

    /// <summary>Makes another of the team's players its captain; the captain before stays on the team.</summary>
    public Task ChangeCaptainAsync(int teamID, int userID, CancellationToken ct = default) => ChangeAsync(teamID, team =>
    {
        if (team.IsCaptainedBy(userID))
            throw new TeamServiceException("That player is the captain already");
        if (team.ChangeCaptain(userID) is TeamCaptainResult.NotOnRoster)
            throw new TeamServiceException("That player is not on the team: a captain is one of its players");
        return Task.CompletedTask;
    }, ct);

    private DateTime Now => time.GetUtcNow().UtcDateTime;

    /// <summary>One change at a time per season (as the draft's): each one's checks see the one before it.</summary>
    private async Task ChangeAsync(int teamID, Func<Team, Task> change, CancellationToken ct)
    {
        var seasonID = await context.Teams.Where(t => t.TeamID == teamID).Select(t => (int?)t.SeasonID).FirstOrDefaultAsync(ct)
            ?? throw new TeamServiceException("There is no such team");
        await using var transaction = await context.Database.BeginTransactionAsync(ct);
        await locks.LockSeasonRowAsync(seasonID, ct);
        var season = await context.Seasons.AsNoTracking().SingleAsync(s => s.SeasonID == seasonID, ct);
        if (season.IsImported)
            throw new TeamServiceException("This season is from the archive: its rosters are those of its sheets");
        if (season.SeasonStart > Now)
            throw new TeamServiceException("The season hasn't started: change its teams on the draft board");
        var team = await context.Teams.WithRoster().SingleOrDefaultAsync(t => t.TeamID == teamID, ct)
            ?? throw new TeamServiceException("There is no such team");
        await change(team);
        await context.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }
}
