using GrifballWebApp.Application.Database;
using GrifballWebApp.Application.Extensions;
using GrifballWebApp.Domain.League;
using Microsoft.EntityFrameworkCore;

namespace GrifballWebApp.Application.Teams;

/// <summary>
/// A player joining a team after the draft, or leaving it, as staff see it, in the order they were made. The team's public
/// page shows why those who left did, too.
/// </summary>
public class RosterChangeDto
{
    public required int TeamID { get; init; }
    public required string TeamName { get; init; }
    public required int UserID { get; init; }
    public required string Gamertag { get; init; }
    /// <summary>When (UTC).</summary>
    public required DateTime At { get; init; }
    /// <summary>How the player joined; null for one who left.</summary>
    public RosterJoin? JoinedBy { get; init; }
    /// <summary>Why the player left; null for one who joined.</summary>
    public RosterLeave? LeftBecause { get; init; }
}

/// <summary>Reads the changes of rosters after the draft, from who is on the teams (when and how they joined) and who left them.</summary>
public static class RosterChanges
{
    /// <summary>The team's, the latest made first: one staff dated back is where it was made, not where it is dated.</summary>
    public static async Task<List<RosterChangeDto>> OfTeamAsync(IApplicationDbContext context, int teamID, CancellationToken ct = default)
        => await LoadAsync(context, context.Teams.Where(t => t.TeamID == teamID), ct);

    /// <summary>The season's latest <paramref name="count"/>, the latest made first. A traded player is there once, joining their new team.</summary>
    public static async Task<List<RosterChangeDto>> OfSeasonAsync(IApplicationDbContext context, int seasonID, int count, CancellationToken ct = default)
        => [.. (await LoadAsync(context, context.Teams.Where(t => t.SeasonID == seasonID), ct)).Where(c => c.LeftBecause is not RosterLeave.Traded).Take(count)];

    private static async Task<List<RosterChangeDto>> LoadAsync(IApplicationDbContext context, IQueryable<Team> teams, CancellationToken ct)
    {
        var now = await teams.AsNoTracking().SelectMany(t => t.TeamPlayers)
            .Where(p => p.JoinedAt != null && p.JoinedBy != null && p.JoinedBy != RosterJoin.Drafted)
            .Select(p => new Change
            {
                TeamID = p.TeamID,
                TeamName = p.Team.TeamName,
                UserID = p.UserID,
                Gamertag = p.User.XboxUser != null ? p.User.XboxUser.Gamertag : null,
                Discord = p.User.DiscordUser != null ? p.User.DiscordUser.DiscordUsername : null,
                DisplayName = p.User.DisplayName,
                UserName = p.User.UserName,
                JoinedAt = p.JoinedAt,
                JoinedBy = p.JoinedBy,
                RecordedAt = p.CreatedAt,
            })
            .ToListAsync(ct);
        var former = await teams.AsNoTracking().SelectMany(t => t.FormerPlayers)
            .Select(p => new Change
            {
                TeamID = p.TeamID,
                TeamName = p.Team.TeamName,
                UserID = p.UserID,
                Gamertag = p.User.XboxUser != null ? p.User.XboxUser.Gamertag : null,
                Discord = p.User.DiscordUser != null ? p.User.DiscordUser.DiscordUsername : null,
                DisplayName = p.User.DisplayName,
                UserName = p.User.UserName,
                JoinedAt = p.JoinedAt,
                JoinedBy = p.JoinedBy,
                LeftAt = p.LeftAt,
                LeftBecause = p.LeftBecause,
                RecordedAt = p.CreatedAt,
            })
            .ToListAsync(ct);

        // Made when its row was, for one dated back. Of one who has left since, that row is their leaving's: only the date they joined is left
        static DateTime Made(DateTime recordedAt, DateTime at) => recordedAt > at ? recordedAt : at;
        var joined = now.Select(c => (MadeAt: Made(c.RecordedAt, c.JoinedAt!.Value), Change: c))
            .Concat(former.Where(c => c.JoinedAt is not null && c.JoinedBy is not null and not RosterJoin.Drafted).Select(c => (MadeAt: c.JoinedAt!.Value, Change: c)))
            .Select(c => (c.MadeAt, Change: c.Change.ToDto(c.Change.JoinedAt!.Value, c.Change.JoinedBy, null)));
        var left = former.Select(c => (MadeAt: Made(c.RecordedAt, c.LeftAt), Change: c.ToDto(c.LeftAt, null, c.LeftBecause)));
        return [.. joined.Concat(left).OrderByDescending(c => c.MadeAt).ThenBy(c => c.Change.TeamName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(c => c.Change.Gamertag, StringComparer.OrdinalIgnoreCase).Select(c => c.Change)];
    }

    /// <summary>A time on a team, as the database reads it.</summary>
    private sealed class Change
    {
        public int TeamID { get; init; }
        public required string TeamName { get; init; }
        public int UserID { get; init; }
        public string? Gamertag { get; init; }
        public string? Discord { get; init; }
        public string? DisplayName { get; init; }
        public string? UserName { get; init; }
        public DateTime? JoinedAt { get; init; }
        public RosterJoin? JoinedBy { get; init; }
        public DateTime RecordedAt { get; init; }
        public DateTime LeftAt { get; init; }
        public RosterLeave? LeftBecause { get; init; }

        public RosterChangeDto ToDto(DateTime at, RosterJoin? joinedBy, RosterLeave? leftBecause) => new()
        {
            TeamID = TeamID,
            TeamName = TeamName,
            UserID = UserID,
            Gamertag = UserNames.Pick(Gamertag, Discord, DisplayName, UserName),
            At = at,
            JoinedBy = joinedBy,
            LeftBecause = leftBecause,
        };
    }
}
