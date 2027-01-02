using GrifballWebApp.Application.Database;
using GrifballWebApp.Application.Queries;
using Microsoft.EntityFrameworkCore;

namespace GrifballWebApp.Application.Teams;

/// <summary>
/// What a season's award voting and its awards ask when teams go (a captain removed in the draft, the season editor's Copy Teams, which
/// replaces them): one check, worded, for both. Votes for a team matter while voting is open and not counted; once it is counted the
/// votes for a team that goes go with it. An award that names a team stops its removal, for staff to change or remove the award first.
/// </summary>
public static class TeamRemoval
{
    /// <summary>
    /// Why <paramref name="teamIDs"/> (all the season's teams when null) can't go, in words; null when they can.
    /// <paramref name="which"/> is how the answer calls them ("this team", "a team of this season").
    /// </summary>
    public static async Task<string?> WhyNotAsync(IApplicationDbContext context, int seasonID, IReadOnlyCollection<int>? teamIDs, string which, CancellationToken ct = default)
    {
        if (await context.Seasons.AnyAsync(s => s.SeasonID == seasonID && s.AwardVotingOpenedAt != null && s.AwardVotingClosedAt == null, ct))
            return "Award voting is open: its teams can't be removed until voting is closed.";
        var named = await context.Seasons.Awards()
            .Where(a => a.SeasonID == seasonID && a.TeamID != null && (teamIDs == null || teamIDs.Contains(a.TeamID.Value)))
            .Select(a => a.Name).Distinct().ToListAsync(ct);
        return named.Count == 0 ? null : $"The award {string.Join(", ", named)} names {which}: change or remove the award first.";
    }

    /// <summary>The votes for <paramref name="teamIDs"/> (all the season's teams when null) go, as the teams do: only once voting is counted (<see cref="WhyNotAsync"/>).</summary>
    public static async Task DropVotesAsync(IApplicationDbContext context, int seasonID, IReadOnlyCollection<int>? teamIDs, CancellationToken ct = default)
    {
        if (seasonID == 0)
            return;
        var season = await context.Seasons.WithVoting().FirstOrDefaultAsync(s => s.SeasonID == seasonID, ct);
        if (season is null)
            return;
        var ids = teamIDs ?? await context.Teams.Where(t => t.SeasonID == seasonID).Select(t => t.TeamID).ToListAsync(ct);
        season.RemoveVotesForTeams(ids);
    }
}
