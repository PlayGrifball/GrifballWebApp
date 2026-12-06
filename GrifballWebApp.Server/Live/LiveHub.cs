using GrifballWebApp.Application.Live;
using GrifballWebApp.Application.Seasons;
using GrifballWebApp.Server.SignalR;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging;
using TypedSignalR.Client;

namespace GrifballWebApp.Server.Live;

/// <summary>
/// The site's live updates, one connection a tab: a page watches the topics of what it shows (<see cref="Watch"/>, kept in
/// <see cref="LiveWatchers"/>) and, once a change is committed (<see cref="LiveDelivery"/>), is sent the data of a topic many
/// watch (<see cref="ILiveHubClient.Snapshot"/>) or told another changed, to load it again (<see cref="ILiveHubClient.Changed"/>);
/// a player's own queue place comes to them whatever they watch. And who is on the site: each tab says which page it shows
/// (<see cref="Viewing"/>), and every tab is sent the count and the pages, as the footer shows them
/// (<see cref="ILiveHubClient.Presence"/>, <see cref="PresenceTracker"/>). And what those who may make draft moves are
/// dragging (<see cref="Dragging"/>), relayed through the draft topic's group to the others watching that draft, on any
/// process; nothing of it is saved. Signed in or out; a connection is its user's (the session cookie), so the client connects
/// again on a sign-in or out.
/// </summary>
public class LiveHub(LiveTopicAccess access, HubUser user, LiveWatchers watchers, PresenceTracker presence, PresencePages pages,
    DraftDragAccess draggers, ILogger<LiveHub> logger) : Hub<ILiveHubClient>, ILiveHubServer
{
    /// <summary>The season whose draft the others see this connection dragging on, while they do.</summary>
    private const string DraggingKey = "live-dragging";

    public const string Path = "LiveHub";

    /// <summary>The most topics a connection watches at once: a page watches a few.</summary>
    public const int MaxWatched = 32;

    private const string WatchedKey = "live-watched";

    private HashSet<string> Watched
    {
        get
        {
            if (Context.Items.TryGetValue(WatchedKey, out var watched) && watched is HashSet<string> set)
                return set;
            var created = new HashSet<string>(StringComparer.Ordinal);
            Context.Items[WatchedKey] = created;
            return created;
        }
    }

    public async Task<List<string>> Watch(List<string> topics)
    {
        var refused = new List<string>();
        foreach (var topic in topics.Distinct(StringComparer.Ordinal))
        {
            var watched = Watched;
            if (watched.Contains(topic))
                continue;
            // The caller's roles now (HubSessionFilter), not as the connection's claims had them
            if (watched.Count >= MaxWatched || !await access.MayWatch(topic, user.Roles, Context.ConnectionAborted))
            {
                refused.Add(topic);
                continue;
            }
            watchers.Watch(topic, Context.ConnectionId, SeasonVisibility.For(user.Roles));
            watched.Add(topic);
            if (IsDraft(topic))
                await BestEffort(() => Groups.AddToGroupAsync(Context.ConnectionId, topic, Context.ConnectionAborted), topic);
        }
        return refused;
    }

    public async Task Unwatch(List<string> topics)
    {
        foreach (var topic in topics.Distinct(StringComparer.Ordinal))
        {
            if (!Watched.Remove(topic))
                continue;
            watchers.Unwatch(topic, Context.ConnectionId);
            if (!IsDraft(topic))
                continue;
            if (DraggingSeason is int seasonID && topic == LiveTopics.Draft(seasonID))
                await DragEnded();
            await BestEffort(() => Groups.RemoveFromGroupAsync(Context.ConnectionId, topic, Context.ConnectionAborted), topic);
        }
    }

    public async Task Dragging(int seasonID, DraftDrag drag)
    {
        var topic = LiveTopics.Draft(seasonID);
        // Watching it: a draft the caller may see
        var name = Watched.Contains(topic) && user.State.UserId is int userID
            ? await draggers.Dragger(seasonID, userID, user.Roles, drag, Context.ConnectionAborted)
            : null;
        // One drag a connection: one on another season's draft, or one no longer the caller's to make, is over
        if (name is null || (DraggingSeason is int before && before != seasonID))
            await DragEnded();
        if (name is null)
            return;
        Context.Items[DraggingKey] = seasonID;
        await BestEffort(() => Clients.OthersInGroup(topic).DraftDragged(new DraftDragSeen(seasonID, Context.ConnectionId, name, drag)), topic);
    }

    public async Task DragEnded()
    {
        // Not asked who may: a captain's pick ends their turn before their drag ends
        if (DraggingSeason is not int seasonID)
            return;
        Context.Items.Remove(DraggingKey);
        var topic = LiveTopics.Draft(seasonID);
        await BestEffort(() => Clients.OthersInGroup(topic).DraftDragEnded(Context.ConnectionId), topic);
    }

    /// <summary>
    /// The live drags go through the backplane, which can fail (Redis down); watching, which needs none, goes on. Logged,
    /// not thrown.
    /// </summary>
    private async Task BestEffort(Func<Task> send, string topic)
    {
        try
        {
            await send();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Could not relay {Topic}'s live drags", topic);
        }
    }

    private int? DraggingSeason => Context.Items.TryGetValue(DraggingKey, out var season) ? season as int? : null;

    private static bool IsDraft(string topic) => LiveTopics.Split(topic).Kind == LiveTopics.DraftKind;

    public async Task<PresenceSnapshot> Viewing(string path)
    {
        // Shown decides the route everyone may see (a hidden season's own staff area, #435): a failure there is the
        // caller's. Subject is cosmetic alone (the footer's label); a failed or slow name lookup must not keep the
        // tab off the page it is really on, so it is caught here and the page is shown with no subject.
        var shown = await pages.Shown(path, Context.ConnectionAborted);
        string? subject;
        try
        {
            subject = await pages.Subject(shown, Context.ConnectionAborted);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !Context.ConnectionAborted.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Could not name {Shown}'s subject", shown);
            subject = null;
        }
        await presence.Viewing(Context.ConnectionId, user.State.UserId, shown, subject, Context.ConnectionAborted);
        return presence.Current;
    }

    public override Task OnConnectedAsync()
    {
        // A signed-in user's own changes (their queue place) come to their connections of this hub
        watchers.Connected(Context.ConnectionId, user.State.UserId);
        return base.OnConnectedAsync();
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        presence.Left(Context.ConnectionId);
        watchers.Disconnected(Context.ConnectionId);
        foreach (var topic in Watched)
            watchers.Unwatch(topic, Context.ConnectionId);
        await DragEnded();
        await base.OnDisconnectedAsync(exception);
    }
}

/// <summary>Methods that can be invoked on back end server (the typed client's hub proxy).</summary>
[Hub]
public interface ILiveHubServer
{
    /// <summary>
    /// Watches <paramref name="topics"/> (LiveTopics' names) until <see cref="Unwatch"/> or the connection ends. Returns those
    /// refused: one the caller may not see (a season not announced yet, a staff page's), one not spelled as the app spells it,
    /// or one past <see cref="LiveHub.MaxWatched"/>.
    /// </summary>
    Task<List<string>> Watch(List<string> topics);

    /// <summary>Stops watching <paramref name="topics"/>.</summary>
    Task Unwatch(List<string> topics);

    /// <summary>The tab shows the page at <paramref name="path"/> (the route, no query) now. Returns who is on the site.</summary>
    Task<PresenceSnapshot> Viewing(string path);

    /// <summary>
    /// The caller is dragging <paramref name="drag"/> on the season's draft board now: shown to the others watching that
    /// draft, if the caller watches it and may make the move (<see cref="DraftDragAccess"/>). Said again while the drag lasts.
    /// </summary>
    Task Dragging(int seasonID, DraftDrag drag);

    /// <summary>The caller's drag is over, dropped or not.</summary>
    Task DragEnded();
}

/// <summary>Methods that can be invoked on front end client (the typed client's receiver).</summary>
[Receiver]
public interface ILiveHubClient
{
    /// <summary>What <paramref name="topic"/> names changed: a page showing it loads it again.</summary>
    Task Changed(string topic);

    /// <summary>
    /// What <paramref name="topic"/> names changed, and here it is: <paramref name="data"/>, its LiveSnapshots payload as the API
    /// gives it (JSON: DraftLiveDto, SeasonLiveDto, SeasonsLiveDto or QueueLiveDto, by the topic), for the pages many watch.
    /// </summary>
    Task Snapshot(string topic, string data);

    /// <summary>Who is on the site now.</summary>
    Task Presence(PresenceSnapshot snapshot);

    /// <summary>Someone else is dragging on a draft board this connection watches.</summary>
    Task DraftDragged(DraftDragSeen seen);

    /// <summary>The drag of the connection <paramref name="connectionID"/> is over.</summary>
    Task DraftDragEnded(string connectionID);
}
