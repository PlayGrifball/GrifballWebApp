using System.Net;
using System.Text.Json;
using DiscordInterface.Generated;
using GrifballWebApp.Application.Outbox;
using GrifballWebApp.Domain.League;
using GrifballWebApp.Domain.Shared;
using GrifballWebApp.Infrastructure.Outbox;
using GrifballWebApp.Infrastructure.Teams;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NetCord.Rest;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using DiscordUser = GrifballWebApp.Domain.Players.DiscordUser;
using User = GrifballWebApp.Domain.Players.User;

namespace GrifballWebApp.Infrastructure.Test;

/// <summary>
/// The private message to a captain who lost the lead on a player: queued with the bid that beat theirs, and sent as a new message each
/// time (an edit alerts no one) with the earlier one for that player deleted; set right, without its button, once the bidding on
/// the player ends another way. Nothing for a captain with no Discord linked or closed messages, a bid whose time is up, or a draft paused.
/// </summary>
[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class DraftOutbidTests : SqliteContextFixture
{
    private const long CaptainDiscord = 4242;
    private const ulong DmChannel = 777UL;
    private readonly IDiscordRestClient _discord = Substitute.For<IDiscordRestClient>();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 11, 13, 9, 0, 30, TimeSpan.Zero));
    private Season _season = null!;
    private User _reds = null!, _blues = null!, _player = null!;
    private Team _redsTeam = null!, _bluesTeam = null!;
    private BidDraft _draft = null!;

    private DateTime Now => _time.GetUtcNow().UtcDateTime;

    [SetUp]
    public async Task SetUp()
    {
        var channel = Substitute.For<IDiscordDMChannel>();
        channel.Id.Returns(DmChannel);
        _discord.GetDMChannelAsync(Arg.Any<ulong>(), Arg.Any<RestRequestProperties>(), Arg.Any<CancellationToken>()).Returns(channel);
        var sent = Substitute.For<IDiscordRestMessage>();
        sent.Id.Returns(900UL);
        _discord.SendMessageAsync(Arg.Any<ulong>(), Arg.Any<MessageProperties>(), Arg.Any<RestRequestProperties>(), Arg.Any<CancellationToken>()).Returns(sent);
        _discord.UpsertMessageAsync(Arg.Any<ulong>(), Arg.Any<ulong?>(), Arg.Any<MessageProperties>(), Arg.Any<RestRequestProperties>(), Arg.Any<CancellationToken>()).Returns(sent);

        _season = Season.Seed(seasonName: "Bids");
        _season.ChooseDraftType(DraftType.Bid, hasPicks: false);
        _reds = User.Seed(userName: "reds", displayName: "Reds Cap", discordUser: DiscordUser.FromDiscord(CaptainDiscord, "reds"));
        _blues = User.Seed(userName: "blues", displayName: "Blues Cap", discordUser: DiscordUser.FromDiscord(4343, "blues"));
        _player = User.Seed(userName: "eli", displayName: "Elite Eli");
        Context.Seasons.Add(_season);
        Context.Users.AddRange(_reds, _blues, _player);
        await Context.SaveChangesAsync();
        _redsTeam = Team.Drafted(_season.SeasonID, "Reds Crew", _reds.Id, 1);
        _bluesTeam = Team.Drafted(_season.SeasonID, "Blues Crew", _blues.Id, 2);
        _draft = BidDraft.Of(_season.SeasonID);
        Context.Teams.AddRange(_redsTeam, _bluesTeam);
        Context.BidDrafts.Add(_draft);
        await Context.SaveChangesAsync();
        _redsTeam.SetCaptain(_reds.Id);
        _bluesTeam.SetCaptain(_blues.Id);
        await Context.SaveChangesAsync();
    }

    private DraftOutbidHandler Handler() => new(_discord, _time, NullLogger<DraftOutbidHandler>.Instance);

    private async Task BidAsync(Team team, int amount)
    {
        _draft.Bid(team, [_redsTeam, _bluesTeam], _player.Id, amount, Now);
        await Context.SaveChangesAsync();
    }

    private OutboxMessage Message(int captainUserId, int sequence = 1)
        => new()
        {
            Kind = DraftOutbid.Kind,
            Payload = JsonSerializer.Serialize(new DraftOutbidPayload(_season.SeasonID, _player.Id, captainUserId), OutboxJson.Options),
            GroupKey = DraftOutbid.Group(_season.SeasonID, _player.Id, captainUserId),
            Sequence = sequence,
            CreatedAt = Now,
        };

    private async Task EarlierMessageAsync(int captainUserId, bool over = false)
    {
        Context.Outbox.Add(new OutboxMessage
        {
            Kind = DraftOutbid.Kind,
            Payload = "{}",
            GroupKey = DraftOutbid.Group(_season.SeasonID, _player.Id, captainUserId),
            Sequence = 0,
            Status = OutboxStatus.Sent,
            Result = JsonSerializer.Serialize(new DraftOutbidResult(DmChannel, 555, over), OutboxJson.Options),
        });
        await Context.SaveChangesAsync();
    }

    [Test]
    public async Task TheCaptainOutbid_IsSentANewPrivateMessage_WithWhatIsLeftAndTheBidButton_AndTheEarlierOneIsDeleted()
    {
        await BidAsync(_redsTeam, 100);
        await BidAsync(_bluesTeam, 350);
        await EarlierMessageAsync(_reds.Id);
        var message = Message(_reds.Id);

        var outcome = await Handler().HandleAsync(message, Context, CancellationToken.None);

        Assert.That(outcome, Is.EqualTo(OutboxOutcome.Done));
        await _discord.Received(1).GetDMChannelAsync((ulong)CaptainDiscord, Arg.Any<RestRequestProperties>(), Arg.Any<CancellationToken>());
        await _discord.Received(1).DeleteMessageAsync(DmChannel, 555UL, Arg.Any<RestRequestProperties>(), Arg.Any<CancellationToken>());
        await _discord.Received(1).SendMessageAsync(DmChannel, Arg.Is<MessageProperties>(m =>
            m.Content!.Contains("You've been outbid on") && m.Content.Contains("350 by Blues Crew") && m.Content.Contains(":R>") && m.Content.Contains("600 left") && m.Components!.Count() == 1),
            Arg.Any<RestRequestProperties>(), Arg.Any<CancellationToken>());
        Assert.That(JsonSerializer.Deserialize<DraftOutbidResult>(message.Result!, OutboxJson.Options), Is.EqualTo(new DraftOutbidResult(DmChannel, 900, false)));
    }

    [Test]
    public async Task ABurstOfBids_SendsOnlyTheNewest()
    {
        await BidAsync(_redsTeam, 100);
        await BidAsync(_bluesTeam, 350);
        Context.Outbox.Add(Message(_reds.Id, sequence: 5));
        await Context.SaveChangesAsync();

        await Handler().HandleAsync(Message(_reds.Id, sequence: 4), Context, CancellationToken.None);

        await _discord.DidNotReceiveWithAnyArgs().SendMessageAsync(default, default!, default, default);
    }

    [Test]
    public async Task WhenTheirTimeIsUp_OrTheDraftIsPaused_NothingIsSent()
    {
        await BidAsync(_redsTeam, 100);
        await BidAsync(_bluesTeam, 350);
        _draft.Pause();
        await Context.SaveChangesAsync();
        await Handler().HandleAsync(Message(_reds.Id), Context, CancellationToken.None);

        _draft.Resume(Now);
        await Context.SaveChangesAsync();
        _time.Advance(TimeSpan.FromMinutes(6));
        await Handler().HandleAsync(Message(_reds.Id), Context, CancellationToken.None);

        await _discord.DidNotReceiveWithAnyArgs().SendMessageAsync(default, default!, default, default);
    }

    [Test]
    public async Task ACaptainWhoLeadsAgain_OrWhosePlayerWasSoldOrLostTheirBid_HasTheLastMessageEditedWithNoButton()
    {
        await BidAsync(_redsTeam, 100);
        await BidAsync(_bluesTeam, 350);
        await BidAsync(_redsTeam, 360);
        await EarlierMessageAsync(_reds.Id);
        var message = Message(_reds.Id);

        await Handler().HandleAsync(message, Context, CancellationToken.None);

        await _discord.Received(1).UpsertMessageAsync(DmChannel, 555UL, Arg.Is<MessageProperties>(m =>
            m.Content!.Contains("lead") && (m.Components == null || !m.Components.Any())),
            Arg.Any<RestRequestProperties>(), Arg.Any<CancellationToken>());
        await _discord.DidNotReceiveWithAnyArgs().SendMessageAsync(default, default!, default, default);
        Assert.That(JsonSerializer.Deserialize<DraftOutbidResult>(message.Result!, OutboxJson.Options)!.Over, Is.True);
    }

    [Test]
    public async Task WhenTheBidIsTakenAway_TheLastMessageIsSetRight_AndNoNewOneIsSent()
    {
        await BidAsync(_redsTeam, 100);
        await BidAsync(_bluesTeam, 350);
        _draft.RemoveBid(_player.Id);
        await Context.SaveChangesAsync();
        await EarlierMessageAsync(_reds.Id);

        await Handler().HandleAsync(Message(_reds.Id), Context, CancellationToken.None);

        await _discord.Received(1).UpsertMessageAsync(DmChannel, 555UL, Arg.Is<MessageProperties>(m => m.Content!.Contains("taken away")), Arg.Any<RestRequestProperties>(), Arg.Any<CancellationToken>());
        await _discord.DidNotReceiveWithAnyArgs().SendMessageAsync(default, default!, default, default);
    }

    [TestCase(350, "Elite Eli was sold to Blues Crew for 350.")]
    [TestCase(null, "Elite Eli was picked by Blues Crew.")]
    public async Task OnceThePlayerIsOnATeam_TheLastMessageSaysWhose_AndIsLeftThen(int? price, string text)
    {
        await BidAsync(_redsTeam, 100);
        _draft.RemoveBid(_player.Id);
        if (price is int paid)
            _bluesTeam.Draft(_player.Id, paid);
        else
            _bluesTeam.Draft(_player.Id);
        await Context.SaveChangesAsync();
        await EarlierMessageAsync(_reds.Id);
        // Deleted by the captain meanwhile: no failure either
        _discord.UpsertMessageAsync(Arg.Any<ulong>(), Arg.Any<ulong?>(), Arg.Any<MessageProperties>(), Arg.Any<RestRequestProperties>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new RestException(HttpStatusCode.NotFound, "Not Found", new RestError(10008, "Unknown Message", null)));
        var message = Message(_reds.Id);

        await Handler().HandleAsync(message, Context, CancellationToken.None);

        await _discord.Received(1).UpsertMessageAsync(DmChannel, 555UL, Arg.Is<MessageProperties>(m => m.Content == text), Arg.Any<RestRequestProperties>(), Arg.Any<CancellationToken>());
        Assert.That(JsonSerializer.Deserialize<DraftOutbidResult>(message.Result!, OutboxJson.Options)!.Over, Is.True);
    }

    [Test]
    public async Task AnEarlierMessageTheCaptainDeleted_IsNoFailure()
    {
        await BidAsync(_redsTeam, 100);
        await BidAsync(_bluesTeam, 350);
        await EarlierMessageAsync(_reds.Id);
        _discord.DeleteMessageAsync(Arg.Any<ulong>(), Arg.Any<ulong>(), Arg.Any<RestRequestProperties>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new RestException(HttpStatusCode.NotFound, "Not Found", new RestError(10008, "Unknown Message", null)));
        var message = Message(_reds.Id);

        await Handler().HandleAsync(message, Context, CancellationToken.None);

        Assert.That(JsonSerializer.Deserialize<DraftOutbidResult>(message.Result!, OutboxJson.Options), Is.EqualTo(new DraftOutbidResult(DmChannel, 900, false)));
    }

    [TestCase(HttpStatusCode.InternalServerError)]
    [TestCase(HttpStatusCode.Forbidden)]
    public async Task AnEarlierMessageThatCannotBeDeleted_KeepsTheNewOneSentOnce(HttpStatusCode status)
    {
        await BidAsync(_redsTeam, 100);
        await BidAsync(_bluesTeam, 350);
        await EarlierMessageAsync(_reds.Id);
        _discord.DeleteMessageAsync(Arg.Any<ulong>(), Arg.Any<ulong>(), Arg.Any<RestRequestProperties>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new RestException(status, "Failed", new RestError(0, "Failed", null)));
        var message = Message(_reds.Id);

        OutboxOutcome? outcome = null;
        try
        {
            outcome = await Handler().HandleAsync(message, Context, CancellationToken.None);
        }
        catch (RestException)
        {
            // The dispatcher would try again, and send it again
        }

        using (Assert.EnterMultipleScope())
        {
            Assert.That(outcome, Is.EqualTo(OutboxOutcome.Done));
            Assert.That(JsonSerializer.Deserialize<DraftOutbidResult>(message.Result!, OutboxJson.Options), Is.EqualTo(new DraftOutbidResult(DmChannel, 900, false)));
        }
    }

    [Test]
    public async Task ASeasonDraftedInTurnsNow_SendsNothing_AndTheMessageWaitsTenMinutesAtMost()
    {
        var snake = Season.Seed(seasonName: "Turns");
        Context.Seasons.Add(snake);
        await Context.SaveChangesAsync();
        var message = Message(_reds.Id);
        message.Payload = JsonSerializer.Serialize(new DraftOutbidPayload(snake.SeasonID, _player.Id, _reds.Id), OutboxJson.Options);

        await Handler().HandleAsync(message, Context, CancellationToken.None);

        await _discord.DidNotReceiveWithAnyArgs().SendMessageAsync(default, default!, default, default);
        Assert.That((Handler().MaxAge, Handler().DeadLetterSkipsGroup), Is.EqualTo((TimeSpan.FromMinutes(10), false)));
    }

    [Test]
    public async Task ACaptainWithNoDiscordLinked_OrClosedMessages_IsNoFailure()
    {
        await BidAsync(_redsTeam, 100);
        await BidAsync(_bluesTeam, 350);
        // The player has no Discord linked
        Assert.That(await Handler().HandleAsync(Message(_player.Id), Context, CancellationToken.None), Is.EqualTo(OutboxOutcome.Done));
        await _discord.DidNotReceiveWithAnyArgs().GetDMChannelAsync(default(ulong), default, default);

        _discord.SendMessageAsync(Arg.Any<ulong>(), Arg.Any<MessageProperties>(), Arg.Any<RestRequestProperties>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new RestException(HttpStatusCode.Forbidden, "Forbidden", new RestError(50007, "Cannot send messages to this user", null)));
        Assert.That(await Handler().HandleAsync(Message(_reds.Id), Context, CancellationToken.None), Is.EqualTo(OutboxOutcome.Done));
    }

    [Test]
    public async Task TheBidThatBeatsAnother_QueuesAMessageForTheCaptainOutbid_AndForTheCaptainWhoLeadsAgainOnlyWhenTheyWereTold()
    {
        await Outbox().EnqueueAsync(Context, _season.SeasonID, _player.Id, _redsTeam.TeamID, _bluesTeam.TeamID, CancellationToken.None);
        await Context.SaveChangesAsync();
        var first = await Context.Outbox.AsNoTracking().Where(m => m.Kind == DraftOutbid.Kind).Select(m => m.GroupKey).ToListAsync();

        // Blues were told earlier: now they lead again, which Reds' bid beat
        await EarlierMessageAsync(_blues.Id);
        await Outbox().EnqueueAsync(Context, _season.SeasonID, _player.Id, _bluesTeam.TeamID, _redsTeam.TeamID, CancellationToken.None);
        await Context.SaveChangesAsync();
        var second = await Context.Outbox.AsNoTracking().Where(m => m.Kind == DraftOutbid.Kind && m.Status == OutboxStatus.Pending).Select(m => m.GroupKey).ToListAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(first, Is.EqualTo(new[] { DraftOutbid.Group(_season.SeasonID, _player.Id, _reds.Id) }));
            Assert.That(second, Is.EquivalentTo(new[] { DraftOutbid.Group(_season.SeasonID, _player.Id, _reds.Id), DraftOutbid.Group(_season.SeasonID, _player.Id, _blues.Id) }));
        }
    }

    [Test]
    public async Task ACaptainToldBefore_WhoLeadsAgain_HasTheirMessageSetRight_BesideTheOneOutbidNow()
    {
        await EarlierMessageAsync(_reds.Id);

        await Outbox().EnqueueAsync(Context, _season.SeasonID, _player.Id, _bluesTeam.TeamID, _redsTeam.TeamID, CancellationToken.None);
        await Context.SaveChangesAsync();

        var queued = await Context.Outbox.AsNoTracking().Where(m => m.Kind == DraftOutbid.Kind && m.Status == OutboxStatus.Pending).Select(m => m.GroupKey).ToListAsync();
        Assert.That(queued, Is.EquivalentTo(new[] { DraftOutbid.Group(_season.SeasonID, _player.Id, _blues.Id), DraftOutbid.Group(_season.SeasonID, _player.Id, _reds.Id) }));
    }

    [Test]
    public async Task AFirstBid_QueuesNothing_AndAnEndedBiddingQueuesOnlyForCaptainsAlreadyTold()
    {
        await Outbox().EnqueueAsync(Context, _season.SeasonID, _player.Id, previousTeamID: null, _bluesTeam.TeamID, CancellationToken.None);
        await Context.SaveChangesAsync();
        var first = await Context.Outbox.AsNoTracking().Where(m => m.Kind == DraftOutbid.Kind).Select(m => m.GroupKey).ToListAsync();
        await EarlierMessageAsync(_reds.Id);

        await Outbox().EnqueueEndedAsync(Context, _season.SeasonID, _player.Id, CancellationToken.None);
        await Context.SaveChangesAsync();
        var ended = await Context.Outbox.AsNoTracking().Where(m => m.Kind == DraftOutbid.Kind && m.Status == OutboxStatus.Pending).Select(m => m.GroupKey).ToListAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(first, Is.Empty, "A first bid beats no one, and no one has a message to set right");
            Assert.That(ended, Does.Contain(DraftOutbid.Group(_season.SeasonID, _player.Id, _reds.Id)));
        }
    }

    private ContextOutbox Outbox() => new(Context);
}
