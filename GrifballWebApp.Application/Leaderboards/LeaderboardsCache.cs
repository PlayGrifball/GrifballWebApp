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
    /// <summary>How long an entry is kept, in this process and in Redis alike, when no change makes a new generation sooner.</summary>
    public static readonly TimeSpan Expiration = TimeSpan.FromMinutes(5);

    public static readonly HybridCacheEntryOptions Entry = new() { Expiration = Expiration, LocalCacheExpiration = Expiration };

    /// <summary>
    /// An entry's key: its generation (<see cref="ILeaderboardsGeneration"/>) first, so a new generation reads none of
    /// the entries before it, on any pod, and a computation that started before the change fills only its old key.
    /// </summary>
    public static string Key(long generation, string kind, string scope) => $"leaderboards:v3:{generation}:{kind}:{scope}";

    /// <summary>
    /// Whether a domain event changes what the leaderboards count or show: a season's stats, titles, dates, format or
    /// visibility, a team, a game, a Late League result, or a player's name.
    /// </summary>
    public static bool Changes(IDomainEvent domainEvent) => domainEvent is
        // League: results, stats, titles, and the seasons and teams the boards name and order by
        SeasonEdited or SeasonScheduled or SeasonAnnounced or SeasonChampionsChanged
        or TeamRenamed or TeamDisbanded or TeamArchiveRecorded
        or SeasonMatchResultChanged or SeasonMatchDecided or SeasonMatchReopened or SeasonMatchCanceled or SeriesGamesChanged
        or PlayerSeasonStatsChanged
        // Late League's games and stats
        or LateLeagueMatchDecided or LateLeagueGameRecorded or MatchmakingPlayerStatsChanged or MatchmakingSeasonChanged
        // The games themselves: the archive's (an import) and Halo's
        or RecordedGameChanged or HaloMatchChanged
        // The names the boards show, and merged players' careers
        or UserChanged or XboxUserChanged or DiscordUserChanged or UserMergeChanged;
}

/// <summary>
/// The leaderboards cache's generation, part of every key (<see cref="LeaderboardsCache.Key"/>): a change they count
/// makes a new one, which every reader sees at once. Scaled out, Redis's (every pod shares it); else this process's.
/// </summary>
public interface ILeaderboardsGeneration
{
    /// <summary>The current generation; null when it can't be read (Redis down), when the boards are computed, not cached.</summary>
    Task<long?> CurrentAsync(CancellationToken cancellationToken);

    /// <summary>Makes a new generation.</summary>
    Task NextAsync(CancellationToken cancellationToken);
}

/// <summary>The generation of a single process (no Redis).</summary>
public sealed class MemoryLeaderboardsGeneration : ILeaderboardsGeneration
{
    private long _generation;

    public Task<long?> CurrentAsync(CancellationToken cancellationToken) => Task.FromResult<long?>(Interlocked.Read(ref _generation));

    public Task NextAsync(CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _generation);
        return Task.CompletedTask;
    }
}

/// <summary>
/// Makes a new leaderboards generation once a change they count is committed (<see cref="LeaderboardsCache.Changes"/>),
/// so a reported result or an import shows on the next read, on every pod. Once a dispatch (scoped: one save's
/// events), however many of its events change them, so an import's thousands of games make one; a generation that can't
/// be made (Redis down) is logged once, and the entries expire as before.
/// </summary>
public sealed class LeaderboardsCacheInvalidation(ILeaderboardsGeneration generation, ILogger<LeaderboardsCacheInvalidation> logger)
    : IDomainEventHandler<IDomainEvent>
{
    private bool _done;

    public async Task Handle(IDomainEvent domainEvent, CancellationToken cancellationToken)
    {
        if (_done || !LeaderboardsCache.Changes(domainEvent))
            return;
        _done = true;
        try
        {
            await generation.NextAsync(cancellationToken);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogWarning(e, "Could not make a new leaderboards generation; the cached boards show until they expire");
        }
    }
}
