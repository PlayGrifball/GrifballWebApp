using DiscordInterface.Generated;
using GrifballWebApp.Domain.League;
using GrifballWebApp.Domain.Players;
using GrifballWebApp.Domain.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using NetCord.Rest;
using GrifballWebApp.Application.Queries;
using GrifballWebApp.Infrastructure.Outbox;
using GrifballWebApp.Application.Discord;
using GrifballWebApp.Application.Outbox;
using GrifballWebApp.Application.Draft;
using GrifballWebApp.Application.Teams;
using GrifballWebApp.Infrastructure.Discord;
using Microsoft.Extensions.DependencyInjection;

namespace GrifballWebApp.Infrastructure.Teams;

/// <summary>
/// The draft channel's messages, sent through the outbox: queued by <see cref="TeamService"/> in the transaction of the
/// draft change they announce, worked out there (names and the on-deck pick menus as of that change), and sent in
/// order in the season's group.
/// </summary>
public static class DraftOutbox
{
    public const string Post = "draft.post";
    public const string OnDeck = "draft.on-deck";
    public const string Bid = "draft.bid";

    /// <summary>The suggested picks' menu: its placeholder, and its index in its pick menus' IDs (the pool's count from 0).</summary>
    public const string SuggestedPlaceholder = "Pick a suggested player";
    private const int SuggestedMenuIndex = 99;

    /// <summary>The text of the pool's first message after the suggested picks: a retry finds a message Discord has by its text.</summary>
    public const string RestOfThePool = "Or pick from the whole pool:";

    /// <summary>The text of the first message with the players up for bids.</summary>
    public const string BiddingOpen = "The bidding is open. Pick a player to bid on, or bid on the draft board:";
    private const string Completed = "Draft has been completed";

    public static string Group(int seasonId) => $"draft:{seasonId}";

    public static IServiceCollection AddDraftOutboxHandlers(this IServiceCollection services)
        => services
            .AddOutboxHandler<DraftPostHandler>()
            .AddOutboxHandler<DraftBidHandler>()
            .AddOutboxHandler<DraftOutbidHandler>()
            .AddOutboxHandler<DiscordOnDeckMessages>();

    public static Task EnqueuePostAsync(this IOutbox outbox, int seasonId, string content, CancellationToken ct)
        => outbox.EnqueueAsync(Post, new DraftPostPayload(seasonId, content), Group(seasonId), ct);

    // ended, here and in the two below: the bidding of a bid draft ended, or opened again, with the change, which says what comes next
    public static async Task EnqueuePlayerAddedAsync(this IOutbox outbox, GrifballContext context, TeamService teams, AddPlayerToTeamRequestDto dto, DraftHelperService? helper, CancellationToken ct, int? winningBid = null, bool ended = false)
    {
        await outbox.EnqueuePostAsync(dto.SeasonID, $"{await Name(context, dto.PersonID, ct)} has been added to {await Name(context, dto.CaptainID, ct)}'s team{(winningBid is int price ? $" for {price}" : "")}", ct);
        if (!ended)
            await outbox.EnqueueOnDeckAsync(context, teams, dto.SeasonID, helper, ct);
    }

    public static async Task EnqueuePlayerRemovedAsync(this IOutbox outbox, GrifballContext context, TeamService teams, RemovePlayerFromTeamRequestDto dto, DraftHelperService? helper, CancellationToken ct, bool ended = false)
    {
        await outbox.EnqueuePostAsync(dto.SeasonID, $"{await Name(context, dto.PersonID, ct)} has returned to the player pool", ct);
        if (!ended)
            await outbox.EnqueueOnDeckAsync(context, teams, dto.SeasonID, helper, ct);
    }

    public static async Task EnqueuePlayerMovedAsync(this IOutbox outbox, GrifballContext context, TeamService teams, MovePlayerToTeamRequestDto dto, DraftHelperService? helper, CancellationToken ct, bool ended = false)
    {
        await outbox.EnqueuePostAsync(dto.SeasonID, $"{await Name(context, dto.PersonID, ct)} has been moved from {await Name(context, dto.PreviousCaptainID, ct)}'s team to {await Name(context, dto.NewCaptainID, ct)}'s team", ct);
        if (!ended)
            await outbox.EnqueueOnDeckAsync(context, teams, dto.SeasonID, helper, ct);
    }

    /// <param name="ended">The bidding of a bid draft ended with the lock (no one could bid), which says what comes next.</param>
    public static async Task EnqueueLockChangedAsync(this IOutbox outbox, GrifballContext context, TeamService teams, int seasonId, bool locked, DraftHelperService? helper, CancellationToken ct, bool ended = false)
    {
        var bids = await context.BidDraftBoardAsync(seasonId, ct);
        // The open bids' time stopped, or started over
        foreach (var player in bids?.Draft.Players.Where(p => p.HighestBid is not null) ?? [])
            await outbox.EnqueueBidAsync(seasonId, player.UserID, ct);
        if (locked)
        {
            await outbox.EnqueuePostAsync(seasonId, "Captains are now locked", ct);
            if (bids is { Stage: BidDraftStage.Bidding })
                await outbox.EnqueuePlayersUpAsync(teams, seasonId, helper, ct);
            else if (!ended)
                await outbox.EnqueueOnDeckAsync(context, teams, seasonId, helper, ct);
        }
        else
        {
            await outbox.EnqueuePostAsync(seasonId, "Captains are now unlocked. Draft is paused until adjustments are complete", ct);
        }
    }

    /// <summary>
    /// Who is on deck, the draft helper's suggested picks (with <paramref name="helper"/>), and the pick menus of the player pool (25
    /// players a menu, 5 menus a message), as the saved changes
    /// of <paramref name="context"/> have them; or that the draft is over, or no team was found.
    /// </summary>
    public static async Task EnqueueOnDeckAsync(this IOutbox outbox, GrifballContext context, TeamService teams, int seasonId, DraftHelperService? helper, CancellationToken ct)
    {
        var bids = await context.BidDraftBoardAsync(seasonId, ct);
        // The players are up for bids: no one is on deck until that is over
        if (bids?.Draft.IsBidding(bids.Teams) is true)
            return;
        var onDeck = await teams.OnDeck(seasonId, ct);
        if (onDeck is null && bids is not null)
        {
            // No player is left
            await outbox.EnqueueAsync(OnDeck, new DraftOnDeckPayload(seasonId, [new DraftMessage(Completed, [])]), Group(seasonId), ct);
            return;
        }
        if (onDeck is null)
        {
            await outbox.EnqueueAsync(OnDeck, new DraftOnDeckPayload(seasonId, [new DraftMessage("Failed to find team", [])]), Group(seasonId), ct);
            return;
        }

        var pool = (await teams.GetPlayerPool(seasonId, ct)).OrderBy(x => x.Name).ToList();
        if (pool.Count == 0)
        {
            await outbox.EnqueueAsync(OnDeck, new DraftOnDeckPayload(seasonId, [new DraftMessage(Completed, [])]), Group(seasonId), ct);
            return;
        }

        var menus = Menus(pool, "Make pick", index => DiscordStringMenuContants.DraftPickWithParams(seasonId, onDeck.Captain.UserID, index));

        // The draft helper's picks first (who is on deck, then each with its reasons, and a menu of them), then the pool's menus
        // in groups of 5; the pool's first message says who is on deck without suggestions, else that the rest is the pool (text a
        // retry finds it by)
        var onDeckName = await Name(context, onDeck.Captain.UserID, ct);
        var messages = new List<DraftMessage>();
        if (helper is not null && await helper.SuggestAsync(seasonId, onDeck.TeamID, DraftHelperService.DefaultSuggestions, ct) is { Picks.Count: > 0 } suggested)
        {
            var lines = suggested.Picks.Select((p, i) => $"{i + 1}. {p.Name}: {string.Join("; ", p.Reasons.Take(2))}");
            messages.Add(new DraftMessage($"{onDeckName} is on deck. Suggested picks:\n{string.Join('\n', lines)}",
                [new DraftMenu(DiscordStringMenuContants.DraftPickWithParams(seasonId, onDeck.Captain.UserID, SuggestedMenuIndex), SuggestedPlaceholder,
                    [.. suggested.Picks.Select(p => new DraftMenuOption(p.Name, p.UserID.ToString()))])]));
        }
        var poolFirst = messages.Count == 0 ? $"{onDeckName} is on deck" : RestOfThePool;
        messages.AddRange(menus
            .Select((menu, index) => new { menu, index })
            .GroupBy(x => x.index / 5)
            .Select((g, index) => new DraftMessage(index == 0 ? poolFirst : null, [.. g.Select(x => x.menu)])));
        await outbox.EnqueueAsync(OnDeck, new DraftOnDeckPayload(seasonId, messages), Group(seasonId), ct);
    }

    /// <summary>The pool's menus, 25 players each, named by their first and last player.</summary>
    private static List<DraftMenu> Menus(List<PlayerDto> pool, string action, Func<int, string> customId, Func<PlayerDto, string?>? describe = null)
        => [.. pool.Chunk(25).Select((players, index) => new DraftMenu(customId(index), $"{action} - {Short(players[0].Name)} - {Short(players[^1].Name)}",
            [.. players.Select(x => new DraftMenuOption(x.Name, x.PersonID.ToString(), describe?.Invoke(x)))]))];

    private static string Short(string name) => name[..Math.Min(4, name.Length)];

    /// <summary>That the bidding is open, with menus of the players up, each with their stats (with <paramref name="helper"/>): picking one asks for the bid.</summary>
    public static async Task EnqueuePlayersUpAsync(this IOutbox outbox, TeamService teams, int seasonId, DraftHelperService? helper, CancellationToken ct)
    {
        var careers = helper is null ? null : (await helper.PoolAsync(seasonId, ct)).ToDictionary(p => p.UserID, p => p.Career);
        // Discord's limit for the line below a choice: 100 characters
        string? Stats(PlayerDto player) => careers is null ? null
            : careers.GetValueOrDefault(player.PersonID)?.InWords() is { } line ? line[..Math.Min(line.Length, 100)] : "No stats yet";
        var pool = (await teams.GetPlayerPool(seasonId, ct)).OrderBy(x => x.Name).ToList();
        var messages = Menus(pool, "Bid on", index => DiscordStringMenuContants.DraftBidWithParams(seasonId, index), Stats)
            .Chunk(5)
            .Select((menus, index) => new DraftMessage(index == 0 ? BiddingOpen : null, [.. menus]))
            .ToList();
        await outbox.EnqueueAsync(OnDeck, new DraftOnDeckPayload(seasonId, messages.Count > 0 ? messages : [new DraftMessage(Completed, [])]), Group(seasonId), ct);
    }

    /// <summary>What the bidding on a player has come to (<see cref="DraftBidHandler"/>): one message a player, edited, in a group of its own.</summary>
    public static Task EnqueueBidAsync(this IOutbox outbox, int seasonId, int userId, CancellationToken ct)
        => outbox.EnqueueAsync(Bid, new DraftBidPayload(seasonId, userId), BidGroup(seasonId, userId), ct);

    public static string BidGroup(int seasonId, int userId) => $"draft-bid:{seasonId}:{userId}";

    /// <summary>Staff ended the bidding (then who is on deck for the players left), or opened it again.</summary>
    public static async Task EnqueueBiddingEndedAsync(this IOutbox outbox, GrifballContext context, TeamService teams, BidDraft draft, DraftHelperService? helper, CancellationToken ct)
    {
        if (await context.BidDraftBoardAsync(draft.SeasonID, ct) is not { CaptainsLocked: true } board)
            return;
        if (board.Stage is BidDraftStage.Bidding)
        {
            await outbox.EnqueuePlayersUpAsync(teams, draft.SeasonID, helper, ct);
            return;
        }
        await outbox.EnqueuePostAsync(draft.SeasonID, "The bidding is over", ct);
        await outbox.EnqueueOnDeckAsync(context, teams, draft.SeasonID, helper, ct);
    }

    private static Task<string> Name(GrifballContext context, int userId, CancellationToken ct) => DiscordMention.ForUser(context, userId, ct);
}

public sealed record DraftPostPayload(int SeasonId, string Content);

/// <summary>A choice of a menu: <paramref name="Description"/>, a line below its label.</summary>
public sealed record DraftMenuOption(string Label, string Value, string? Description = null);

public sealed record DraftMenu(string CustomId, string Placeholder, List<DraftMenuOption> Options);

/// <summary>One message to the draft channel: its content (none for a message of more pick menus), its menus, and its buttons.</summary>
public sealed record DraftMessage(string? Content, List<DraftMenu> Menus, List<DraftButton>? Buttons = null);

public sealed record DraftButton(string CustomId, string Label);

public sealed record DraftOnDeckPayload(int SeasonId, List<DraftMessage> Messages);

public sealed record DraftOnDeckResult(int Posted);

/// <summary>Finds what an earlier try sent: the bot's message in the draft channel with that content, since it was queued.</summary>
public abstract class DraftChannelHandler<TPayload>(IDiscordRestClient discord, IOptions<DiscordOptions> options) : OutboxHandler<TPayload>
{
    protected IDiscordRestClient Discord { get; } = discord;

    protected ulong DraftChannel => options.Value.DraftChannel;

    /// <summary>Sends <paramref name="message"/>, unless (on a retry) the bot already sent one with its content after it was queued.</summary>
    protected async Task SendOnceAsync(OutboxMessage outboxMessage, MessageProperties message, CancellationToken ct)
    {
        if (outboxMessage.Attempts > 1 && message.Content is { } content)
        {
            // Draft messages repeat ("Captains are now locked"): only one sent since this was queued counts.
            var since = new DateTimeOffset(outboxMessage.CreatedAt, TimeSpan.Zero).AddSeconds(-5);
            if (await Discord.FindBotPostAsync(DraftChannel, x => x.Content == content && x.CreatedAt >= since, ct, count: 20) is not null)
                return;
        }
        await Discord.SendMessageAsync(DraftChannel, message, cancellationToken: ct);
    }
}

public sealed record DraftBidPayload(int SeasonId, int UserId);

/// <summary>A player's message: <paramref name="Over"/>, they were sold, and a later bid on them gets a new one.</summary>
public sealed record DraftBidResult(ulong MessageId, bool Over);

/// <summary>
/// A player's message in the draft channel, saying what the bidding on them has come to: posted at their first bid, then edited with
/// each change, as the database has it when it is sent. A burst of bids is one edit: only the last queued for the player is sent.
/// No one is mentioned.
/// </summary>
public sealed class DraftBidHandler(IDiscordRestClient discord, IOptions<DiscordOptions> options) : OutboxHandler<DraftBidPayload>
{
    public override string Kind => DraftOutbox.Bid;

    // A later one says it all again
    public override bool DeadLetterSkipsGroup => false;

    protected override async Task<OutboxOutcome> HandleAsync(OutboxMessage message, DraftBidPayload payload, GrifballContext context, CancellationToken ct)
    {
        if (await context.Outbox.AnyAsync(m => m.GroupKey == message.GroupKey && m.Sequence > message.Sequence && m.SentAt == null, ct))
            return OutboxOutcome.Done;
        var last = GetResult<DraftBidResult>(message)
            ?? await context.SentResultAsync<DraftBidResult>(DraftOutbox.BidGroup(payload.SeasonId, payload.UserId), DraftOutbox.Bid, ct);
        var (content, state) = await Read(payload, context, ct);
        // Nothing was said of them yet, and there is no bid to tell of
        if (state is not State.Bid && last is null or { Over: true })
            return OutboxOutcome.Done;
        var messageId = last is { Over: false } ? last.MessageId : (ulong?)null;
        var channel = options.Value.DraftChannel;
        var properties = DiscordOnDeckMessages.Render(content);
        // An edit keeps what it doesn't name: a player sold has no Bid button
        properties.Components ??= [];
        // A team's name is its captain's own text
        properties.AllowedMentions = AllowedMentionsProperties.None;
        IDiscordRestMessage sent;
        try
        {
            sent = await discord.UpsertMessageAsync(channel, messageId, properties, null, ct);
        }
        catch (Exception ex) when (messageId is not null && DiscordPosts.IsNotFound(ex))
        {
            sent = await discord.UpsertMessageAsync(channel, null, properties, null, ct);
        }
        SetResult(message, new DraftBidResult(sent.Id, state is State.Sold));
        return OutboxOutcome.Done;
    }

    private enum State { NoBid, Bid, Sold }

    private static async Task<(DraftMessage Content, State State)> Read(DraftBidPayload payload, GrifballContext context, CancellationToken ct)
    {
        var (seasonId, userId) = payload;
        var name = await context.Users.AsNoTracking().Where(u => u.Id == userId).Select(User.Named).Select(n => n.Name).FirstOrDefaultAsync(ct) ?? "A player";
        var sold = await context.Teams.Rosters().Where(p => p.Team.SeasonID == seasonId && p.UserID == userId)
            .Select(p => new { p.Team.TeamName, p.WinningBid }).FirstOrDefaultAsync(ct);
        if (sold is not null)
            return (new DraftMessage($"**{name}**: {(sold.WinningBid is int price ? $"sold to {sold.TeamName} for {price}" : $"picked by {sold.TeamName}")}", []), State.Sold);

        // Staff withdrew them: nothing to bid on
        if (!await context.SeasonSignups.AnyAsync(SeasonSignup.Of(seasonId, userId), ct))
            return (new DraftMessage($"**{name}**: signup withdrawn", [], []), State.NoBid);

        var draft = await context.BidDrafts.AsNoTracking().Include(d => d.Players.Where(p => p.UserID == userId)).FirstOrDefaultAsync(d => d.SeasonID == seasonId, ct);
        // None to press once the season is drafted in turns
        List<DraftButton> button = await context.Seasons.AnyAsync(s => s.SeasonID == seasonId && s.DraftType == DraftType.Bid, ct)
            ? [new DraftButton(DiscordButtonContants.DraftBidWithParams(seasonId, userId), "Bid")]
            : [];
        if (draft?.OpenBidOn(userId) is not { } bid)
            return (new DraftMessage($"**{name}**: no bid", [], button), State.NoBid);
        var team = await context.Teams.AsNoTracking().Where(t => t.TeamID == bid.TeamID).Select(t => t.TeamName).FirstOrDefaultAsync(ct) ?? "a team";
        var ends = bid.EndsAt is { } at ? $"won <t:{new DateTimeOffset(at, TimeSpan.Zero).ToUnixTimeSeconds()}:R> unless someone bids {draft.LowestBidOn(userId)} or more" : "paused";
        return (new DraftMessage($"**{name}**: {bid.HighestBid} by {team}, {ends}", [], button), State.Bid);
    }
}

public sealed class DraftPostHandler(IDiscordRestClient discord, IOptions<DiscordOptions> options) : DraftChannelHandler<DraftPostPayload>(discord, options)
{
    public override string Kind => DraftOutbox.Post;

    // The on-deck message after it still goes.
    public override bool DeadLetterSkipsGroup => false;

    protected override async Task<OutboxOutcome> HandleAsync(OutboxMessage message, DraftPostPayload payload, GrifballContext context, CancellationToken ct)
    {
        await SendOnceAsync(message, new MessageProperties().WithContent(payload.Content), ct);
        return OutboxOutcome.Done;
    }
}

/// <summary>
/// The on-deck messages (<see cref="DraftOutbox.EnqueueOnDeckAsync"/>): sent one at a time, keeping how many went (in the result) between them, so a retry carries on
/// from the first one not sent.
/// </summary>
public sealed class DiscordOnDeckMessages(IDiscordRestClient discord, IOptions<DiscordOptions> options, TimeProvider time) : DraftChannelHandler<DraftOnDeckPayload>(discord, options)
{
    public override string Kind => DraftOutbox.OnDeck;

    public override bool DeadLetterSkipsGroup => false;

    protected override async Task<OutboxOutcome> HandleAsync(OutboxMessage message, DraftOnDeckPayload payload, GrifballContext context, CancellationToken ct)
    {
        var posted = GetResult<DraftOnDeckResult>(message)?.Posted ?? 0;
        if (posted >= payload.Messages.Count)
            return OutboxOutcome.Done;

        await SendOnceAsync(message, Render(payload.Messages[posted]), ct);
        posted++;
        SetResult(message, new DraftOnDeckResult(posted));
        return posted < payload.Messages.Count ? OutboxOutcome.ContinueLater(time.GetUtcNow().UtcDateTime) : OutboxOutcome.Done;
    }

    public static MessageProperties Render(DraftMessage draftMessage)
    {
        var message = new MessageProperties();
        if (draftMessage.Menus.Count > 0)
        {
            message = message.WithComponents(draftMessage.Menus.Select(menu => new StringMenuProperties(menu.CustomId)
            {
                Placeholder = menu.Placeholder,
                CustomId = menu.CustomId,
                Options = [.. menu.Options.Select(x => new StringMenuSelectOptionProperties(x.Label, x.Value) { Description = x.Description })],
            }).ToList());
        }
        if (draftMessage.Buttons is { Count: > 0 } buttons)
            message = message.WithComponents([new ActionRowProperties([.. buttons.Select(b => new ButtonProperties(b.CustomId, b.Label, NetCord.ButtonStyle.Primary))])]);
        if (draftMessage.Content is not null)
            message = message.WithContent(draftMessage.Content);
        return message;
    }
}
