using GrifballWebApp.Domain.Shared;

namespace GrifballWebApp.Domain.Halo;

/// <summary>
/// The 3D model of the court a map is, for the replay's theater view: asked of the render service once for a map's
/// version (every match on it shares it), and kept (<see cref="MapCourtModelFile"/>).
/// <list type="bullet">
/// <item>asked for (<see cref="Request"/>), with the render service's ID for the job;</item>
/// <item>done with its file (<see cref="Finish"/>), or failed (<see cref="Fail"/>), to be asked for again
/// (<see cref="RequestAgain"/>) once <see cref="RetryAfter"/> has passed;</item>
/// <item>asked for again, too, when it is done but was asked for another way than models now are
/// (<see cref="Recipe"/>): the file it has is kept, and served, until the new one is done;</item>
/// <item>and when the staff asked for a done one to be made once more (<see cref="MapCourtModelPriority"/>).</item>
/// </list>
/// Bookkeeping of the film job with a whole file, so no history is kept.
/// </summary>
[AggregateRoot]
public class MapCourtModel
{
    public const int MaxRenderIDLength = 100;
    public const int MaxErrorLength = 500;
    public const int MaxRecipeLength = 100;

    /// <summary>For EF. A model begins through <see cref="Request"/>.</summary>
    private MapCourtModel() { }

    /// <summary>The model asked of the render service the way <paramref name="recipe"/> says, which answers by
    /// <paramref name="renderID"/>.</summary>
    public static MapCourtModel Request(Guid mapAssetID, Guid mapVersionID, DateTime now, string renderID, string recipe)
    {
        var model = new MapCourtModel { MapAssetID = mapAssetID, MapVersionID = mapVersionID };
        model.Ask(now, renderID, recipe);
        return model;
    }

    public Guid MapAssetID { get; private set; }
    public Guid MapVersionID { get; private set; }
    public MapCourtModelState State { get; private set; }
    /// <summary>The render service's ID for the job that makes (or made) the model.</summary>
    public string RenderID { get; private set; } = "";
    /// <summary>
    /// What the model was last asked of the render service with (how far around the court it reaches, and which
    /// version of the app's way of making models), in the asker's own words: a model asked another way than models now
    /// are is made again. Empty for a model made before this was kept.
    /// </summary>
    public string Recipe { get; private set; } = "";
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

    /// <summary>The model the render service made (<paramref name="content"/>: a GLB), and its phone copy when it made one.</summary>
    public void Finish(DateTime now, byte[] content, int placed, int skipped, byte[]? phoneContent = null)
    {
        RequireRendering();
        ArgumentNullException.ThrowIfNull(content);
        if (content.Length == 0)
            throw new ArgumentException("A model has content", nameof(content));
        if (phoneContent is { Length: 0 })
            throw new ArgumentException("A phone copy has content", nameof(phoneContent));
        ArgumentOutOfRangeException.ThrowIfNegative(placed);
        ArgumentOutOfRangeException.ThrowIfNegative(skipped);
        // A model made again keeps its file's row: only what is in it changes
        if (File is null)
            File = new MapCourtModelFile(this, content, phoneContent);
        else
            File.Replace(content, phoneContent);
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

    /// <summary>Whether the model is to be asked for again: it is done, but was asked another way than
    /// <paramref name="recipe"/> (a failed one is due by its <see cref="RetryAfter"/>).</summary>
    public bool IsOutdated(string recipe) => State == MapCourtModelState.Done && !string.Equals(Recipe, recipe, StringComparison.Ordinal);

    /// <summary>Whether the film job asks for the model again at <paramref name="now"/> by itself: a failed one once its
    /// <see cref="RetryAfter"/> has passed, a done one that was asked another way than <paramref name="recipe"/>.</summary>
    public bool IsDue(DateTime now, string recipe) => State == MapCourtModelState.Failed ? !(RetryAfter > now) : IsOutdated(recipe);

    /// <summary>Asked for again: after a failure, a done one that was asked another way than <paramref name="recipe"/>, or
    /// a done one the staff asked to have made once more (<paramref name="staffAsked"/>: a
    /// <see cref="MapCourtModelPriority"/>). A done one's file stays until the new one is done.</summary>
    public void RequestAgain(DateTime now, string renderID, string recipe, bool staffAsked = false)
    {
        var again = State == MapCourtModelState.Failed || IsOutdated(recipe) || (staffAsked && State == MapCourtModelState.Done);
        if (!again)
            throw new InvalidOperationException($"The court model of map {MapAssetID} is {State}: only a failed one, one asked for another way, or one the staff asked for is asked for again");
        Ask(now, renderID, recipe);
    }

    private void Ask(DateTime now, string renderID, string recipe)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(renderID);
        if (renderID.Length > MaxRenderIDLength)
            throw new ArgumentException($"A render ID is at most {MaxRenderIDLength} characters", nameof(renderID));
        ArgumentException.ThrowIfNullOrWhiteSpace(recipe);
        if (recipe.Length > MaxRecipeLength)
            throw new ArgumentException($"A recipe is at most {MaxRecipeLength} characters", nameof(recipe));
        Recipe = recipe;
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

    internal MapCourtModelFile(MapCourtModel model, byte[] content, byte[]? phoneContent)
    {
        Model = model;
        MapAssetID = model.MapAssetID;
        MapVersionID = model.MapVersionID;
        Content = content;
        PhoneContent = phoneContent;
    }

    public Guid MapAssetID { get; private set; }
    public Guid MapVersionID { get; private set; }
    public byte[] Content { get; private set; } = [];
    /// <summary>
    /// The model's phone copy (a GLB): the same court, its pictures already as small as a phone keeps them, so a phone
    /// never downloads or decodes the large ones. Null when the render service made none (an older one, or its step
    /// failed): a phone is then given <see cref="Content"/>.
    /// </summary>
    public byte[]? PhoneContent { get; private set; }

    public MapCourtModel Model { get; private set; } = null!;

    /// <summary>The model made again: its new file in place of the old.</summary>
    internal void Replace(byte[] content, byte[]? phoneContent)
    {
        Content = content;
        PhoneContent = phoneContent;
    }
}
