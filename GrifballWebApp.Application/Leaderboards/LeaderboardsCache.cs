using GrifballWebApp.Application.DomainEvents;
using GrifballWebApp.Domain.Archive;
using GrifballWebApp.Domain.Halo;
using GrifballWebApp.Domain.LateLeague;
using GrifballWebApp.Domain.League;
using GrifballWebApp.Domain.Players;
using GrifballWebApp.Domain.Shared;
using Microsoft.Extensions.Caching.Hybrid;

namespace GrifballWebApp.Application.Leaderboards;

/// <summary>How <see cref="LeaderboardsService"/> caches its boards, careers and title counts.</summary>
public static class LeaderboardsCache
{
    /// <summary>The tag of every leaderboards entry: removing it drops them all, every scope's.</summary>
    public const string Tag = "leaderboards";

    /// <summary>How long an entry is kept, in this process and in Redis alike, when nothing drops it sooner.</summary>
    public static readonly TimeSpan Expiration = TimeSpan.FromMinutes(5);

    public static readonly HybridCacheEntryOptions Entry = new() { Expiration = Expiration, LocalCacheExpiration = Expiration };

    public static readonly IReadOnlyCollection<string> Tags = [Tag];

    /// <summary>
    /// Whether a domain event changes what the leaderboards count or show: a season's stats, titles, format or visibility,
    /// a game, a Late League result, or a player's name.
    /// </summary>
    public static bool Changes(IDomainEvent domainEvent) => domainEvent is
        // League: results, stats, titles, and the seasons and teams the boards name
        SeasonEdited or SeasonAnnounced or SeasonChampionsChanged or TeamRenamed or TeamArchiveRecorded
        or SeasonMatchResultChanged or SeasonMatchDecided or SeasonMatchReopened or SeriesGamesChanged or PlayerSeasonStatsChanged
        // Late League's games and stats
        or LateLeagueMatchDecided or LateLeagueGameRecorded or MatchmakingPlayerStatsChanged or MatchmakingSeasonChanged
        // The games themselves: the archive's (an import) and Halo's
        or RecordedGameChanged or HaloMatchChanged
        // The names the boards show, and merged players' careers
        or UserChanged or XboxUserChanged or DiscordUserChanged or UserMergeChanged;
}

/// <summary>
/// Drops the cached leaderboards once a change they count is committed (<see cref="LeaderboardsCache.Changes"/>), so a
/// reported result or an import shows on the next read, not after the expiry. Here and in Redis; another API pod's own
/// copy (scaled out) still lasts until it expires. Once a dispatch (scoped: one save's events), however many of its
/// events change them, so an import's thousands of games don't each write to Redis.
/// </summary>
public sealed class LeaderboardsCacheInvalidation(HybridCache cache) : IDomainEventHandler<IDomainEvent>
{
    private bool _removed;

    public async Task Handle(IDomainEvent domainEvent, CancellationToken cancellationToken)
    {
        if (_removed || !LeaderboardsCache.Changes(domainEvent))
            return;
        await cache.RemoveByTagAsync(LeaderboardsCache.Tag, cancellationToken);
        _removed = true;
    }
}
