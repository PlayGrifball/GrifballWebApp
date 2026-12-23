using GrifballWebApp.Domain.Shared;

namespace GrifballWebApp.Domain.Halo;

/// <summary>
/// The staff's ask that the court model of a map's version be made next: ahead of every map that waits its turn in the
/// film job's own order (the most-played map first), the newest ask first. Kept apart from <see cref="MapCourtModel"/>,
/// which is the bookkeeping of a render the render service was asked for: a map nobody asked the render service about
/// yet has no model, and can be put ahead all the same.
/// <list type="bullet">
/// <item>asked (<see cref="Ask"/>), or asked once more to go ahead of the newer asks (<see cref="AskAgain"/>);</item>
/// <item>gone once the film job has asked the render service for the model, or the staff took the ask back.</item>
/// </list>
/// </summary>
[AggregateRoot]
public class MapCourtModelPriority
{
    /// <summary>For EF. An ask begins through <see cref="Ask"/>.</summary>
    private MapCourtModelPriority() { }

    /// <summary>The staff ask for the model of the map's version next.</summary>
    public static MapCourtModelPriority Ask(Guid mapAssetID, Guid mapVersionID, DateTime now)
    {
        if (mapAssetID == Guid.Empty)
            throw new ArgumentException("An ask names its map", nameof(mapAssetID));
        if (mapVersionID == Guid.Empty)
            throw new ArgumentException("An ask names its map's version", nameof(mapVersionID));
        return new MapCourtModelPriority { MapAssetID = mapAssetID, MapVersionID = mapVersionID, AskedAt = now };
    }

    public Guid MapAssetID { get; private set; }
    public Guid MapVersionID { get; private set; }
    /// <summary>When the staff asked: the newest ask is made first.</summary>
    public DateTime AskedAt { get; private set; }

    /// <summary>Asked once more: ahead of the asks made since.</summary>
    public void AskAgain(DateTime now)
    {
        if (now > AskedAt)
            AskedAt = now;
    }

    /// <summary>
    /// Whether the staff may ask for the model of a map's version next, where its model stands (<paramref name="model"/>:
    /// null for a map with none yet). One being rendered is already with the render service; a done one is only made
    /// once more when that is what was asked (<paramref name="again"/>), and only a done one is.
    /// </summary>
    /// <exception cref="MapCourtModelPriorityException">The ask is refused.</exception>
    public static void Require(MapCourtModel? model, string recipe, bool again)
    {
        if (model?.State == MapCourtModelState.Rendering)
            throw new MapCourtModelPriorityException("That court model is being rendered now.");
        if (again && model?.State != MapCourtModelState.Done)
            throw new MapCourtModelPriorityException("Only a finished court model is rendered again: ask for this one next instead.");
        if (!again && model is { State: MapCourtModelState.Done } && !model.IsOutdated(recipe))
            throw new MapCourtModelPriorityException("That court model is finished: ask for it to be rendered again instead.");
    }
}

/// <summary>An ask for a court model next that is refused: its message is written for the staff.</summary>
public class MapCourtModelPriorityException(string message) : Exception(message);
