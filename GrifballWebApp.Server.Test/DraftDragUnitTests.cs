using GrifballWebApp.Application.Database;
using GrifballWebApp.Application.Identity;
using GrifballWebApp.Application.Live;
using GrifballWebApp.Application.Seasons;
using GrifballWebApp.Application.Teams;
using GrifballWebApp.Domain.League;
using GrifballWebApp.Domain.Players;
using GrifballWebApp.Server.Live;
using GrifballWebApp.Server.SignalR;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace GrifballWebApp.Server.Test;

/// <summary>The draft board's live drags (LiveHub's Dragging and DragEnded): whose are relayed, to whom, and when they end.</summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class DraftDragUnitTests : SqliteGrifballContextFixture
{
    private const string Connection = "conn";
    private static readonly DraftDrag Player = new(IsTeam: false, PersonID: 7, OverCaptainID: null, OverPool: false);
    private static readonly DraftDrag WholeTeam = new(IsTeam: true, PersonID: 3, OverCaptainID: null, OverPool: true);

    private readonly IHubCallerClients<ILiveHubClient> _clients = Substitute.For<IHubCallerClients<ILiveHubClient>>();
    private readonly ILiveHubClient _others = Substitute.For<ILiveHubClient>();
    private readonly IGroupManager _groups = Substitute.For<IGroupManager>();

    private TeamService Teams() => new(Db, Substitute.For<IDatabaseLocks>());

    private LiveHub Hub(int? userID, params string[] roles)
    {
        var user = new HubUser();
        user.Set(new HubUserState(userID, roles));
        var context = Substitute.For<HubCallerContext>();
        context.ConnectionId.Returns(Connection);
        context.Items.Returns(new Dictionary<object, object?>());
        _clients.OthersInGroup(Arg.Any<string>()).Returns(_others);
        var visibility = new SeasonVisibility(Db);
        var tracker = new PresenceTracker(new MemoryPresenceStore(), Substitute.For<IHubContext<LiveHub, ILiveHubClient>>(),
            Substitute.For<IServiceScopeFactory>(), TimeProvider.System, NullLogger<PresenceTracker>.Instance);
        return new LiveHub(new LiveTopicAccess(visibility, Db), user, new LiveWatchers(), tracker, new PresencePages(visibility, Db),
            new DraftDragAccess(Teams(), Db), NullLogger<LiveHub>.Instance)
        { Context = context, Clients = _clients, Groups = _groups };
    }

    /// <summary>A season with one captain, on deck, and whether the captains are locked.</summary>
    private async Task<(Season Season, User Captain, DraftDrag Pick)> Draft(bool locked)
    {
        var season = await AddDraftSeason("Drafting");
        var captain = await AddUser(11, "On Deck");
        Db.Add(SeasonSignup.Seed(season.SeasonID, captain.Id, teamName: "Reds"));
        await Db.SaveChangesAsync();
        await Teams().AddCaptain(new CaptainPlacementDto { SeasonID = season.SeasonID, PersonID = captain.Id, OrderNumber = 1 }, resortOnly: false);
        var pooled = await AddUser(13, "In The Pool");
        Db.Add(SeasonSignup.Seed(season.SeasonID, pooled.Id));
        await Db.SaveChangesAsync();
        if (locked)
            await Teams().LockCaptains(season.SeasonID, true);
        return (season, captain, new DraftDrag(IsTeam: false, pooled.Id, captain.Id, OverPool: false));
    }

    private int Shown => _others.ReceivedCalls().Count(c => c.GetMethodInfo().Name == nameof(ILiveHubClient.DraftDragged));

    [Test]
    public async Task ASysadminsDrag_IsShownToo()
    {
        var (season, _, pick) = await Draft(locked: false);
        var sysadmin = await AddUser(98, "Admin");

        Assert.That(await new DraftDragAccess(Teams(), Db).Dragger(season.SeasonID, sysadmin.Id, [SiteRoles.Sysadmin], pick), Is.EqualTo("Admin"));
    }

    [Test]
    public async Task ACommissionersDrag_IsShownToTheOthersOnThatDraft_UnderTheirShownName()
    {
        var season = await AddDraftSeason("Drafting");
        var commissioner = await AddUser(10, "The Boss");
        var hub = Hub(commissioner.Id, SiteRoles.Commissioner);
        await hub.Watch([LiveTopics.Draft(season.SeasonID)]);

        await hub.Dragging(season.SeasonID, WholeTeam);

        using (Assert.EnterMultipleScope())
        {
            _clients.Received(1).OthersInGroup(LiveTopics.Draft(season.SeasonID));
            await _others.Received(1).DraftDragged(new DraftDragSeen(season.SeasonID, Connection, "The Boss", WholeTeam));
            await _groups.Received(1).AddToGroupAsync(Connection, LiveTopics.Draft(season.SeasonID), Arg.Any<CancellationToken>());
        }
    }

    [Test]
    public async Task TheCaptainOnDeck_ShowsAPlayerOnceLocked_NeverATeam()
    {
        var (season, captain, pick) = await Draft(locked: true);
        var hub = Hub(captain.Id, SiteRoles.Player);
        await hub.Watch([LiveTopics.Draft(season.SeasonID)]);

        await hub.Dragging(season.SeasonID, WholeTeam);
        var afterTeam = Shown;
        await hub.Dragging(season.SeasonID, pick);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(afterTeam, Is.Zero);
            await _others.Received(1).DraftDragged(new DraftDragSeen(season.SeasonID, Connection, "On Deck", pick));
        }
    }

    [Test]
    public async Task ACaptain_BeforeTheLock_ShowsNothing()
    {
        var (season, captain, pick) = await Draft(locked: false);
        var hub = Hub(captain.Id, SiteRoles.Player);
        await hub.Watch([LiveTopics.Draft(season.SeasonID)]);

        await hub.Dragging(season.SeasonID, pick);

        Assert.That(Shown, Is.Zero);
    }

    [Test]
    public async Task APlayerNotOnDeck_AGuest_AndOneNotWatching_ShowNothing()
    {
        var (season, _, _) = await Draft(locked: true);
        var other = await AddUser(12, "Bystander");
        var player = Hub(other.Id, SiteRoles.Player);
        await player.Watch([LiveTopics.Draft(season.SeasonID)]);
        var guest = Hub(null);
        await guest.Watch([LiveTopics.Draft(season.SeasonID)]);
        var notWatching = Hub(other.Id, SiteRoles.Commissioner);

        await player.Dragging(season.SeasonID, Player);
        await guest.Dragging(season.SeasonID, Player);
        await notWatching.Dragging(season.SeasonID, Player);

        Assert.That(_others.ReceivedCalls(), Is.Empty);
    }

    [TestCase("ended")]
    [TestCase("unwatched")]
    [TestCase("disconnected")]
    public async Task AShownDrag_IsEndedForTheOthers_Once(string how)
    {
        var season = await AddDraftSeason("Drafting");
        var commissioner = await AddUser(10, "The Boss");
        var hub = Hub(commissioner.Id, SiteRoles.Commissioner);
        var topic = LiveTopics.Draft(season.SeasonID);
        await hub.Watch([topic]);
        await hub.Dragging(season.SeasonID, Player);

        if (how == "ended")
            await hub.DragEnded();
        else if (how == "unwatched")
            await hub.Unwatch([topic]);
        else
            await hub.OnDisconnectedAsync(null);
        await hub.DragEnded();

        await _others.Received(1).DraftDragEnded(Connection);
    }

    [Test]
    public async Task ADrag_NoLongerTheCallersToMake_IsEnded()
    {
        var (season, captain, pick) = await Draft(locked: true);
        var hub = Hub(captain.Id, SiteRoles.Player);
        await hub.Watch([LiveTopics.Draft(season.SeasonID)]);
        await hub.Dragging(season.SeasonID, pick);
        await Teams().LockCaptains(season.SeasonID, false);

        await hub.Dragging(season.SeasonID, pick);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(Shown, Is.EqualTo(1));
            await _others.Received(1).DraftDragEnded(Connection);
        }
    }

    [Test]
    public async Task ADragOnAnotherDraft_EndsTheOneBefore()
    {
        var first = await AddSeason("First");
        var second = await AddSeason("Second");
        var commissioner = await AddUser(10, "The Boss");
        var hub = Hub(commissioner.Id, SiteRoles.Commissioner);
        await hub.Watch([LiveTopics.Draft(first.SeasonID), LiveTopics.Draft(second.SeasonID)]);
        await hub.Dragging(first.SeasonID, Player);

        await hub.Dragging(second.SeasonID, Player);

        using (Assert.EnterMultipleScope())
        {
            await _others.Received(1).DraftDragEnded(Connection);
            Assert.That(Shown, Is.EqualTo(2));
        }
    }

    [TestCase("a player already on a team")]
    [TestCase("onto another team")]
    [TestCase("someone not signed up")]
    public async Task TheCaptainOnDeck_ShowsOnlyAPickTheyCouldMake(string move)
    {
        var (season, captain, pick) = await Draft(locked: true);
        var hub = Hub(captain.Id, SiteRoles.Player);
        await hub.Watch([LiveTopics.Draft(season.SeasonID)]);
        var drag = move switch
        {
            "a player already on a team" => pick with { PersonID = captain.Id },
            "onto another team" => pick with { OverCaptainID = pick.PersonID },
            _ => pick with { PersonID = 9999 },
        };

        await hub.Dragging(season.SeasonID, drag);

        Assert.That(Shown, Is.Zero);
    }

    [Test]
    public async Task TheBackplaneDown_WatchingAndDraggingStillWork()
    {
        var season = await AddDraftSeason("Drafting");
        var commissioner = await AddUser(10, "The Boss");
        var hub = Hub(commissioner.Id, SiteRoles.Commissioner);
        var down = new InvalidOperationException("the backplane is down");
        _groups.AddToGroupAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).ThrowsAsync(down);
        _groups.RemoveFromGroupAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).ThrowsAsync(down);
        _others.DraftDragged(Arg.Any<DraftDragSeen>()).ThrowsAsync(down);
        _others.DraftDragEnded(Arg.Any<string>()).ThrowsAsync(down);
        var topic = LiveTopics.Draft(season.SeasonID);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(await hub.Watch([topic, LiveTopics.Queue]), Is.Empty);
            Assert.That(async () => await hub.Dragging(season.SeasonID, Player), Throws.Nothing);
            Assert.That(async () => await hub.Unwatch([topic, LiveTopics.Queue]), Throws.Nothing);
        }
    }

    [Test]
    public async Task Unwatching_ADraft_LeavesItsGroup()
    {
        var season = await AddDraftSeason("Drafting");
        var hub = Hub(null);
        var topic = LiveTopics.Draft(season.SeasonID);
        await hub.Watch([topic, LiveTopics.Queue]);

        await hub.Unwatch([topic, LiveTopics.Queue]);

        using (Assert.EnterMultipleScope())
        {
            await _groups.Received(1).RemoveFromGroupAsync(Connection, topic, Arg.Any<CancellationToken>());
            await _groups.DidNotReceive().AddToGroupAsync(Connection, LiveTopics.Queue, Arg.Any<CancellationToken>());
        }
    }
}
