using GrifballWebApp.Application.Database;
using GrifballWebApp.Domain.Halo;
using Microsoft.EntityFrameworkCore;

namespace GrifballWebApp.Application.CourtModels;

/// <summary>What a court model is asked of the render service with now (the film job's own words): a done one that was
/// asked another way is outdated, and made again.</summary>
public interface ICourtModelRecipe
{
    string Current { get; }
}

/// <summary>Where the court model of a map's version stands, as the staff are told.</summary>
public enum CourtModelQueueState
{
    /// <summary>Not asked of the render service yet.</summary>
    Waiting,
    /// <summary>The render service has the job.</summary>
    Rendering,
    Done,
    /// <summary>The render failed: asked for again later.</summary>
    Failed,
    /// <summary>Done, but asked another way than models now are: made again, its file served meanwhile.</summary>
    Outdated,
}

/// <summary>
/// A map's version some replay with a court was played on, with where its court model stands: one line of the film
/// job's queue.
/// </summary>
/// <param name="MapAssetID">The map.</param>
/// <param name="MapVersionID">Its version.</param>
/// <param name="Games">The replays with a court played on it.</param>
/// <param name="Model">Its model; null when the render service was never asked for it.</param>
/// <param name="AskedAt">When the staff asked for it next; null when they did not.</param>
/// <param name="State">Where its model stands, as the staff are told.</param>
/// <param name="Due">Whether the film job asks the render service for it on its next runs.</param>
public sealed record CourtModelQueueEntry(Guid MapAssetID, Guid MapVersionID, int Games, MapCourtModel? Model, DateTime? AskedAt, CourtModelQueueState State, bool Due);

/// <summary>
/// The order the film job asks the render service for the courts' models in, the one the staff are shown: the maps the
/// staff asked for next first (the newest ask first), then the map with the most replays, ties by the map's and its
/// version's IDs. The maps with nothing to ask for (being rendered, done, or failed and not due yet) follow in the same
/// order.
/// </summary>
public static class CourtModelQueue
{
    public static async Task<List<CourtModelQueueEntry>> ReadAsync(IApplicationDbContext context, string recipe, DateTime now, CancellationToken ct = default)
    {
        // A handful of maps: counted by the database, put in order here, where every database orders a Guid alike
        var played = await context.MatchFilms
            .Where(f => f.Replay != null && f.Replay.Court != null && f.Replay.MapAssetID != null && f.Replay.MapVersionID != null)
            .GroupBy(f => new { f.Replay!.MapAssetID, f.Replay.MapVersionID })
            .Select(g => new { g.Key.MapAssetID, g.Key.MapVersionID, Games = g.Count() })
            .ToListAsync(ct);
        // Without their files (megabytes each)
        var models = await context.MapCourtModels.AsNoTracking().ToDictionaryAsync(m => (m.MapAssetID, m.MapVersionID), ct);
        var asks = await context.MapCourtModelPriorities.AsNoTracking().ToDictionaryAsync(p => (p.MapAssetID, p.MapVersionID), p => p.AskedAt, ct);

        return [.. played
            .Select(p =>
            {
                var key = (p.MapAssetID!.Value, p.MapVersionID!.Value);
                var model = models.GetValueOrDefault(key);
                DateTime? askedAt = asks.TryGetValue(key, out var asked) ? asked : null;
                var due = model?.State != MapCourtModelState.Rendering && (askedAt is not null || model is null || model.IsDue(now, recipe));
                return new CourtModelQueueEntry(key.Item1, key.Item2, p.Games, model, askedAt, StateOf(model, recipe), due);
            })
            .OrderByDescending(e => e.Due)
            .ThenByDescending(e => e.Due ? e.AskedAt : null)
            .ThenByDescending(e => e.Games)
            .ThenBy(e => e.MapAssetID)
            .ThenBy(e => e.MapVersionID)];
    }

    private static CourtModelQueueState StateOf(MapCourtModel? model, string recipe) => model?.State switch
    {
        null => CourtModelQueueState.Waiting,
        MapCourtModelState.Rendering => CourtModelQueueState.Rendering,
        MapCourtModelState.Failed => CourtModelQueueState.Failed,
        _ => model.IsOutdated(recipe) ? CourtModelQueueState.Outdated : CourtModelQueueState.Done,
    };
}
