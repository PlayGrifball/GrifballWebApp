using System.Globalization;
using DiscordInterface.Generated;
using DiscordInterfaces;
using GrifballWebApp.Application;
using GrifballWebApp.Application.Extensions;
using GrifballWebApp.Application.Trades;
using GrifballWebApp.Domain.League;
using GrifballWebApp.Infrastructure.Discord;
using GrifballWebApp.Server.Extensions;
using NetCord;
using NetCord.Rest;

namespace GrifballWebApp.Server.Commands;

/// <summary>
/// /trade and the buttons under a trade: what the team page, the season's trades and the staff's trades page do, on the same
/// service, whose refusals are the reply (DiscordInteractionPipeline). Only /trade list is the channel's to read, so it shows
/// the approved ones alone. <see cref="TradeCommands"/> only wraps its context and calls these.
/// </summary>
public class TradeCommandsHandler
{
    public const string NoSuchPlayer = "I found no single player for that who can be traded: pick one from the list. Only a team's captain can offer, once the draft is over or the season has started, and until the playoffs start.";
    public const string NoTradeWaiting = "No trade with that number waits for a decision: /trade pending lists the ones that do.";
    public const string NotesInput = "notes";

    /// <summary>The most trades of a list with buttons under it: a message holds five rows.</summary>
    private const int Rows = 5;
    private const int MaxChoices = 25;

    private readonly DiscordCaller _caller;
    private readonly CommandLookups _lookups;
    private readonly TradeService _trades;
    private readonly UrlService _urls;

    public TradeCommandsHandler(DiscordCaller caller, CommandLookups lookups, TradeService trades, UrlService urls)
    {
        _caller = caller;
        _lookups = lookups;
        _trades = trades;
        _urls = urls;
    }

    /// <summary>A player the caller can offer (their own team's) or ask for (another's), in the season it is.</summary>
    private sealed record Tradable(int SeasonID, int UserID, string Name, string TeamName)
    {
        /// <summary>A picked choice's value: a player may be on teams of two seasons, so it names both.</summary>
        public string Value => string.Create(CultureInfo.InvariantCulture, $"{CommandLookups.ChoicePrefix}{SeasonID}-{UserID}");
    }

    private async Task<List<Tradable>> Tradables(int captainUserID, bool own)
        => [.. (await _trades.TradableForAsync(captainUserID)).SelectMany(s => (own ? s.Teams.Take(1) : s.Teams.Skip(1))
            .SelectMany(t => t.Players.Select(p => new Tradable(s.SeasonID, p.UserID, p.Name, t.TeamName))))];

    /// <summary>The choices for one of /trade offer's players, as "Player (Team)".</summary>
    public async Task<List<ApplicationCommandOptionChoiceProperties>> Choices(ulong discordUserID, bool own, string? input)
    {
        if (await _caller.Find(discordUserID) is not { } caller)
            return [];
        var typed = (input ?? "").Trim();
        return [.. (await Tradables(caller.UserID, own))
            .Where(p => p.Name.Contains(typed, StringComparison.OrdinalIgnoreCase) || p.TeamName.Contains(typed, StringComparison.OrdinalIgnoreCase))
            .Take(MaxChoices)
            .Select(p => new ApplicationCommandOptionChoiceProperties(CommandLookups.ChoiceName($"{p.Name} ({p.TeamName})"), p.Value))];
    }

    /// <summary>The player picked, or the only one so named.</summary>
    private static Tradable? Named(List<Tradable> players, string input)
    {
        var typed = input.Trim();
        var named = players.Where(p => p.Value == typed || p.Name.Equals(typed, StringComparison.OrdinalIgnoreCase)).Take(2).ToList();
        return named.Count == 1 ? named[0] : null;
    }

    public async Task Offer(IDiscordInteractionContext context, string player, string wanted)
    {
        await context.Defer(ephemeral: true);
        if (await _caller.Require(context, DiscordCaller.Roles.Anyone) is not { } caller)
            return;
        var mine = Named(await Tradables(caller.UserID, own: true), player);
        var theirs = mine is null ? null : Named([.. (await Tradables(caller.UserID, own: false)).Where(p => p.SeasonID == mine.SeasonID)], wanted);
        if (mine is null || theirs is null)
        {
            await context.Reply(NoSuchPlayer);
            return;
        }
        var id = await _trades.OfferAsync(mine.SeasonID, new OfferTradeDto { PlayerUserID = mine.UserID, OtherPlayerUserID = theirs.UserID }, caller.UserID);
        await context.Reply($"Trade #{id} is offered: {mine.Name} for {theirs.Name} of {theirs.TeamName}. Their captain answers it next.");
    }

    /// <summary>The open trades of the caller's teams, each with the buttons they may use.</summary>
    public async Task Mine(IDiscordInteractionContext context)
    {
        await context.Defer(ephemeral: true);
        if (await _caller.Require(context, DiscordCaller.Roles.Anyone) is not { } caller)
            return;
        // What waits for their answer first: only the first few have buttons, and the rest is for /trade answer and withdraw
        var open = (await _trades.ListOpenOfAsync(caller.UserID)).OrderByDescending(t => t.CanAnswer).ToList();
        var url = open.Select(t => t.SeasonID).Distinct().ToList() is [var season] ? _urls.SeasonTrades(season) : _urls.Page("seasons");
        await context.Reply(WithButtons("Your open trades", url, "You have no open trades.", open, t =>
        [
            .. t.CanAnswer && t.WhyNotPossible is null ? [Button(DiscordButtonContants.TradeAccept, "Accept", t, ButtonStyle.Success)] : Array.Empty<ButtonProperties>(),
            .. t.CanAnswer ? [Button(DiscordButtonContants.TradeDecline, "Decline", t, ButtonStyle.Danger)] : Array.Empty<ButtonProperties>(),
            .. t.CanWithdraw ? [Button(DiscordButtonContants.TradeWithdraw, "Withdraw", t, ButtonStyle.Secondary)] : Array.Empty<ButtonProperties>(),
        ]));
    }

    /// <summary>A season's approved trades, for the channel.</summary>
    public async Task List(IDiscordInteractionContext context, string? season)
    {
        await context.Defer(ephemeral: false);
        if (await _lookups.SeasonFor(context, season) is not int seasonID)
            return;
        var trades = await _trades.ListAsync(seasonID, new TradeViewer(null, false));
        await context.Reply(CommandReplies.Embed("Trades", _urls.SeasonTrades(seasonID),
            CommandReplies.Lines([.. trades.Select(t => $"{Line(t)} · {t.DecidedAt!.Value.DiscordTimeEmbed()}")], "No trades this season.")));
    }

    public async Task Pending(IDiscordInteractionContext context)
    {
        await context.Defer(ephemeral: true);
        if (await _caller.Require(context, DiscordCaller.Roles.Staff) is not { } caller)
            return;
        await context.Reply(WithButtons("Trades to decide", _urls.Page("trades"), "No trade is waiting for a decision.", await _trades.ListWaitingAsync(caller.UserID), t =>
        [
            .. t.CanDecide && t.WhyNotPossible is null ? [Button(DiscordButtonContants.TradeApprove, "Approve", t, ButtonStyle.Success)] : Array.Empty<ButtonProperties>(),
            .. t.CanDecide ? [Button(DiscordButtonContants.TradeReject, "Reject", t, ButtonStyle.Danger)] : Array.Empty<ButtonProperties>(),
        ], t => t.CanDecide ? null : "You are part of it: someone else on staff decides it."));
    }

    public async Task Answer(IDiscordInteractionContext context, int tradeID, bool accept)
    {
        await context.Defer(ephemeral: true);
        if (await _caller.Require(context, DiscordCaller.Roles.Anyone) is not { } caller)
            return;
        await _trades.AnswerAsync(tradeID, accept, caller.UserID);
        await context.Reply(accept ? "Accepted. A commissioner decides it next." : "Declined.");
    }

    public async Task Withdraw(IDiscordInteractionContext context, int tradeID)
    {
        await context.Defer(ephemeral: true);
        if (await _caller.Require(context, DiscordCaller.Roles.Anyone) is not { } caller)
            return;
        await _trades.WithdrawAsync(tradeID, caller.UserID);
        await context.Reply("Withdrawn.");
    }

    public async Task Decide(IDiscordInteractionContext context, int tradeID, bool approve, string? notes)
    {
        await context.Defer(ephemeral: true);
        if (await _caller.Require(context, DiscordCaller.Roles.Staff) is not { } caller)
            return;
        await _trades.DecideAsync(tradeID, new DecideTradeDto { Approve = approve, Notes = notes }, caller.UserID);
        await context.Reply(approve ? "Approved: both players have changed teams." : "Rejected.");
    }

    /// <summary>A trade's Reject button: a modal for the notes its captains read.</summary>
    public async Task OpenRejection(IDiscordInteractionContext context, int tradeID)
    {
        if (await _caller.RequireBeforeResponding(context, DiscordCaller.Roles.Staff) is null)
            return;
        if (!await _trades.AwaitsDecisionAsync(tradeID))
        {
            await context.EphemeralResponse(NoTradeWaiting);
            return;
        }
        var modal = new ModalProperties(DiscordModalsContants.TradeRejectWithParams(tradeID), $"Reject trade #{tradeID}")
        {
            new LabelProperties("Notes for the captains", new TextInputProperties(NotesInput, TextInputStyle.Paragraph)
            {
                Required = false,
                MaxLength = Trade.NotesMaxLength,
            }),
        };
        await context.Interaction.SendResponseAsync(InteractionCallback.Modal(modal));
    }

    public Task SaveRejection(IDiscordModalInteractionContext context, int tradeID)
        => Decide(context, tradeID, approve: false, ModalAnswers.Text(context.Components, NotesInput));

    private string Line(TradeDto trade) => $"{Side(trade.Team)} for {Side(trade.OtherTeam)}";

    private string Side(TradeSideDto side) => $"{side.Player.LinkMarkdown(_urls.Profile(side.PlayerUserID))} ({side.TeamName})";

    private static ButtonProperties Button(string button, string label, TradeDto trade, ButtonStyle style)
        => new(DiscordButtonContants.TradeWithParams(button, trade.TradeID), $"{label} #{trade.TradeID}", style);

    /// <summary>The trades, as many as fit, each with its number for the commands; the first <see cref="Rows"/> with their buttons.</summary>
    private CommandView WithButtons(string title, string url, string empty, List<TradeDto> trades, Func<TradeDto, ButtonProperties[]> buttons,
        Func<TradeDto, string?>? note = null)
    {
        var shown = trades.Take(Rows).ToList();
        var lines = trades.Select(t => $"**#{t.TradeID}** {Line(t)}"
            + (t.Status is TradeStatus.Accepted ? " · both captains agree" : "")
            + (t.WhyNotPossible is { } why ? $"\n{why}" : "")
            + (note?.Invoke(t) is { } said ? $"\n{said}" : "")).ToList();
        return new CommandView(CommandReplies.Embed(title, url, CommandReplies.Lines(lines, empty)),
            [.. shown.Select(buttons).Where(b => b.Length > 0).Select(b => new ActionRowProperties(b))]);
    }
}
