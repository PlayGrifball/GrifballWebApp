using GrifballWebApp.Domain.Shared;

namespace GrifballWebApp.Domain.Halo;

/// <summary>
/// The 3D model of the court a map is, for the replay's theater view: asked of the render service once for a map's
/// version (every match on it shares it), and kept (<see cref="MapCourtModelFile"/>).
/// <list type="bullet">
/// <item>asked for (<see cref="Request"/>), with the render service's ID for the job;</item>
/// <item>done with its file (<see cref="Finish"/>), or failed (<see cref="Fail"/>), to be asked for again
/// (<see cref="RequestAgain"/>) once <see cref="RetryAfter"/> has passed.</item>
/// </list>
/// Bookkeeping of the film job with a whole file, so no history is kept.
/// </summary>
[AggregateRoot]
public class MapCourtModel
{
    public const int MaxRenderIDLength = 100;
    public const int MaxErrorLength = 500;

    /// <summary>For EF. A model begins through <see cref="Request"/>.</summary>
    private MapCourtModel() { }

    /// <summary>The model asked of the render service, which answers by <paramref name="renderID"/>.</summary>
    public static MapCourtModel Request(Guid mapAssetID, Guid mapVersionID, DateTime now, string renderID)
    {
        var model = new MapCourtModel { MapAssetID = mapAssetID, MapVersionID = mapVersionID };
        model.Ask(now, renderID);
        return model;
    }

    public Guid MapAssetID { get; private set; }
    public Guid MapVersionID { get; private set; }
    public MapCourtModelState State { get; private set; }
    /// <summary>The render service's ID for the job that makes (or made) the model.</summary>
    public string RenderID { get; private set; } = "";
    /// <summary>When the render service was last asked for it.</summary>
    public DateTime RequestedAt { get; private set; }
    /// <summary>When the file was kept; null until it is.</summary>
    public DateTime? RenderedAt { get; private set; }
    /// <summary>When a failed model is asked for again (State Failed).</summary>
    public DateTime? RetryAfter { get; private set; }
    /// <summary>Why it failed (State Failed).</summary>
    public string? Error { get; private set; }
    /// <summary>How many of the map's objects the model has, and how many it lacks because the render service has no
    /// model of them.</summary>
    public int Placed { get; private set; }
    public int Skipped { get; private set; }

    public MapCourtModelFile? File { get; private set; }

    /// <summary>The model the render service made (<paramref name="content"/>: a GLB).</summary>
    public void Finish(DateTime now, byte[] content, int placed, int skipped)
    {
        RequireRendering();
        ArgumentNullException.ThrowIfNull(content);
        if (content.Length == 0)
            throw new ArgumentException("A model has content", nameof(content));
        ArgumentOutOfRangeException.ThrowIfNegative(placed);
        ArgumentOutOfRangeException.ThrowIfNegative(skipped);
        File = new MapCourtModelFile(this, content);
        State = MapCourtModelState.Done;
        RenderedAt = now;
        RetryAfter = null;
        Error = null;
        Placed = placed;
        Skipped = skipped;
    }

    /// <summary>The render service could not make it (or never answered): asked for again once
    /// <paramref name="retryAfter"/> has passed.</summary>
    public void Fail(DateTime now, string error, DateTime retryAfter)
    {
        RequireRendering();
        ArgumentException.ThrowIfNullOrWhiteSpace(error);
        State = MapCourtModelState.Failed;
        RequestedAt = now;
        RetryAfter = retryAfter;
        Error = error.Length <= MaxErrorLength ? error : error[..MaxErrorLength];
    }

    /// <summary>Asked for again after a failure.</summary>
    public void RequestAgain(DateTime now, string renderID)
    {
        if (State != MapCourtModelState.Failed)
            throw new InvalidOperationException($"The court model of map {MapAssetID} is {State}: only a failed one is asked for again");
        Ask(now, renderID);
    }

    private void Ask(DateTime now, string renderID)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(renderID);
        if (renderID.Length > MaxRenderIDLength)
            throw new ArgumentException($"A render ID is at most {MaxRenderIDLength} characters", nameof(renderID));
        State = MapCourtModelState.Rendering;
        RenderID = renderID;
        RequestedAt = now;
        RetryAfter = null;
        Error = null;
    }

    private void RequireRendering()
    {
        if (State != MapCourtModelState.Rendering)
            throw new InvalidOperationException($"The court model of map {MapAssetID} is {State}: only one being rendered is finished or failed");
    }
}

public enum MapCourtModelState
{
    /// <summary>The render service has the job.</summary>
    Rendering = 1,
    /// <summary>Its file is kept.</summary>
    Done = 2,
    /// <summary>The render failed; <see cref="MapCourtModel.Error"/> says why, and it is asked for again after
    /// <see cref="MapCourtModel.RetryAfter"/>.</summary>
    Failed = 3,
}

/// <summary>A court model's file (a GLB), kept apart so that reading where a model stands does not read megabytes. Made
/// only by its model.</summary>
[AggregatePart(typeof(MapCourtModel))]
public class MapCourtModelFile
{
    public const string ContentType = "model/gltf-binary";

    /// <summary>For EF.</summary>
    private MapCourtModelFile() { }

    internal MapCourtModelFile(MapCourtModel model, byte[] content)
    {
        Model = model;
        MapAssetID = model.MapAssetID;
        MapVersionID = model.MapVersionID;
        Content = content;
    }

    public Guid MapAssetID { get; private set; }
    public Guid MapVersionID { get; private set; }
    public byte[] Content { get; private set; } = [];

    public MapCourtModel Model { get; private set; } = null!;
}
