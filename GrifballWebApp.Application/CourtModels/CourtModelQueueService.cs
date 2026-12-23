using GrifballWebApp.Application.Database;
using GrifballWebApp.Domain.Halo;
using Microsoft.EntityFrameworkCore;

namespace GrifballWebApp.Application.CourtModels;

/// <summary>A line of the staff's court models page: a map's version replays were played on, and its court model.</summary>
public class CourtModelQueueItemDto
{
    public Guid MapAssetID { get; set; }
    public Guid MapVersionID { get; set; }
    /// <summary>The map's name as Halo's map service gave it; null until it was read (the page shows the IDs).</summary>
    public string? MapName { get; set; }
    public CourtModelQueueState State { get; set; }
    /// <summary>The replays with a court played on this version.</summary>
    public int Games { get; set; }
    /// <summary>Its place in the film job's queue, 1 for the one asked for first; null when there is nothing to ask for
    /// (being rendered, done, or failed and not due yet).</summary>
    public int? QueuePosition { get; set; }
    /// <summary>When the staff asked for it next (or again); null when they did not, or once the render service has it.</summary>
    public DateTime? AskedNextAt { get; set; }
    /// <summary>When the render service was last asked for it; null when it never was.</summary>
    public DateTime? RequestedAt { get; set; }
    /// <summary>When the model the site serves was made; null when there is none.</summary>
    public DateTime? RenderedAt { get; set; }
    /// <summary>When a failed one is asked for again by itself.</summary>
    public DateTime? RetryAfter { get; set; }
    /// <summary>Why the last render failed.</summary>
    public string? Error { get; set; }
}

/// <summary>A map's version no replay with a court was played on: the film job makes no model of it.</summary>
public class CourtModelNotFoundException(Guid mapAssetID, Guid mapVersionID)
    : Exception($"No replay with a court was played on map {mapAssetID} version {mapVersionID}");

/// <summary>
/// The staff's court models page (commissioners and sysadmins: the controller's role check): the film job's queue as it
/// stands, and putting a map's version at its front (<see cref="MapCourtModelPriority"/>).
/// </summary>
public class CourtModelQueueService
{
    private readonly IApplicationDbContext _context;
    private readonly ICourtModelRecipe _recipe;
    private readonly TimeProvider _time;

    public CourtModelQueueService(IApplicationDbContext context, ICourtModelRecipe recipe, TimeProvider? time = null)
    {
        _context = context;
        _recipe = recipe;
        _time = time ?? TimeProvider.System;
    }

    /// <summary>Every map's version replays were played on, in the film job's order: what it asks for next first.</summary>
    public async Task<List<CourtModelQueueItemDto>> ListAsync(CancellationToken ct = default)
    {
        var queue = await CourtModelQueue.ReadAsync(_context, _recipe.Current, _time.GetUtcNow().UtcDateTime, ct);
        var names = await _context.MapInfos.AsNoTracking().Where(m => m.Name != null)
            .ToDictionaryAsync(m => (m.MapAssetID, m.MapVersionID), m => m.Name, ct);
        var position = 0;
        return [.. queue.Select(e => new CourtModelQueueItemDto
        {
            MapAssetID = e.MapAssetID,
            MapVersionID = e.MapVersionID,
            MapName = names.GetValueOrDefault((e.MapAssetID, e.MapVersionID)),
            State = e.State,
            Games = e.Games,
            QueuePosition = e.Due ? ++position : null,
            AskedNextAt = e.AskedAt,
            RequestedAt = e.Model?.RequestedAt,
            RenderedAt = e.Model?.RenderedAt,
            RetryAfter = e.Model?.RetryAfter,
            Error = e.Model?.Error,
        })];
    }

    /// <summary>
    /// Puts the map's version at the front of the queue, ahead of the ones asked for before it: one not rendered (or
    /// failed, or outdated), or with <paramref name="again"/> a finished one, to be made once more.
    /// </summary>
    /// <exception cref="CourtModelNotFoundException">No replay with a court was played on it.</exception>
    /// <exception cref="MapCourtModelPriorityException">Its model is being rendered, or is not one <paramref name="again"/> is for.</exception>
    public async Task RenderNextAsync(Guid mapAssetID, Guid mapVersionID, bool again, CancellationToken ct = default)
    {
        var now = _time.GetUtcNow().UtcDateTime;
        if (!await IsPlayedAsync(mapAssetID, mapVersionID, ct))
            throw new CourtModelNotFoundException(mapAssetID, mapVersionID);
        var model = await _context.MapCourtModels.AsNoTracking().FirstOrDefaultAsync(m => m.MapAssetID == mapAssetID && m.MapVersionID == mapVersionID, ct);
        MapCourtModelPriority.Require(model, _recipe.Current, again);

        var ask = await _context.MapCourtModelPriorities.FirstOrDefaultAsync(p => p.MapAssetID == mapAssetID && p.MapVersionID == mapVersionID, ct);
        if (ask is null)
            _context.MapCourtModelPriorities.Add(MapCourtModelPriority.Ask(mapAssetID, mapVersionID, now));
        else
            ask.AskAgain(now);
        await _context.SaveChangesAsync(ct);
    }

    /// <summary>Takes the staff's ask back: the map's version waits its own turn again. Nothing to do when it was not asked for.</summary>
    public async Task CancelAsync(Guid mapAssetID, Guid mapVersionID, CancellationToken ct = default)
    {
        var ask = await _context.MapCourtModelPriorities.FirstOrDefaultAsync(p => p.MapAssetID == mapAssetID && p.MapVersionID == mapVersionID, ct);
        if (ask is null)
            return;
        _context.MapCourtModelPriorities.Remove(ask);
        await _context.SaveChangesAsync(ct);
    }

    private Task<bool> IsPlayedAsync(Guid mapAssetID, Guid mapVersionID, CancellationToken ct)
        => _context.MatchFilms.AnyAsync(f => f.Replay != null && f.Replay.Court != null && f.Replay.MapAssetID == mapAssetID && f.Replay.MapVersionID == mapVersionID, ct);
}
