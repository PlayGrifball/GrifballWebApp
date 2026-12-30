using DiscordInterfaces;
using GrifballWebApp.Infrastructure.Discord;
using NetCord;
using NetCord.Rest;
using NetCord.Services.ApplicationCommands;
using NetCord.Services.ComponentInteractions;

namespace GrifballWebApp.Server.Commands;

/// <summary>
/// NetCord entry point for /trade: wraps the context and hands off to <see cref="TradeCommandsHandler"/>.
/// Keep logic out of here, it is only tested end to end (DiscordTransportTests).
/// </summary>
[SlashCommand("trade", "Trades between a season's teams")]
public class TradeCommands : ApplicationCommandModule<ApplicationCommandContext>
{
    private const string OwnTradeNumber = "The trade's number, from /trade mine";
    private readonly TradeCommandsHandler _handler;

    public TradeCommands(TradeCommandsHandler handler)
    {
        _handler = handler;
    }

    [SubSlashCommand("offer", "Offer one of your players for another team's (captains)")]
    public Task Offer(
        [SlashCommandParameter(Description = "Your player", AutocompleteProviderType = typeof(OwnTradePlayerAutocomplete))] string player,
        [SlashCommandParameter(Name = "for", Description = "The player you want", AutocompleteProviderType = typeof(OtherTradePlayerAutocomplete))] string wanted)
        => _handler.Offer(Context.ToDiscordContext(), player, wanted);

    [SubSlashCommand("mine", "Your team's open trades, to accept, decline or withdraw (captains)")]
    public Task Mine() => _handler.Mine(Context.ToDiscordContext());

    [SubSlashCommand("answer", "Accept or decline a trade offered to your team (captains)")]
    public Task Answer(
        [SlashCommandParameter(Description = OwnTradeNumber)] int trade,
        [SlashCommandParameter(Description = "Accept it (false declines it)")] bool accept)
        => _handler.Answer(Context.ToDiscordContext(), trade, !accept);

    [SubSlashCommand("withdraw", "Take back a trade your team offered, until it is decided (captains)")]
    public Task Withdraw([SlashCommandParameter(Description = OwnTradeNumber)] int trade) => _handler.Answer(Context.ToDiscordContext(), trade, false);

    [SubSlashCommand("list", "A season's trades")]
    public Task List([SlashCommandParameter(Description = "The season (default: the current one)", AutocompleteProviderType = typeof(SeasonAutocomplete))] string? season = null)
        => _handler.List(Context.ToDiscordContext(), season);

    [SubSlashCommand("pending", "Trades waiting for a decision (staff)")]
    public Task Pending() => _handler.Pending(Context.ToDiscordContext());

    [SubSlashCommand("decide", "Approve or reject a trade (staff)")]
    public Task Decide(
        [SlashCommandParameter(Description = "The trade's number, from /trade pending")] int trade,
        [SlashCommandParameter(Description = "Approve it (false rejects it)")] bool approve,
        [SlashCommandParameter(Description = "Notes for the captains", MaxLength = GrifballWebApp.Domain.League.Trade.NotesMaxLength)] string? notes = null)
        => _handler.Decide(Context.ToDiscordContext(), trade, approve, notes);
}

/// <summary>
/// NetCord entry point for the buttons under a trade: wraps the context and hands off to <see cref="TradeCommandsHandler"/>, which
/// checks the caller. Keep logic out of here, it is only tested end to end (DiscordTransportTests).
/// </summary>
public class TradeButtonInteractions : ComponentInteractionModule<ButtonInteractionContext>
{
    private readonly TradeCommandsHandler _handler;

    public TradeButtonInteractions(TradeCommandsHandler handler)
    {
        _handler = handler;
    }

    [ComponentInteraction(DiscordButtonContants.TradeAccept)]
    public Task Accept(int trade) => _handler.Answer(Context.ToDiscordContext(), trade, accept: true);

    [ComponentInteraction(DiscordButtonContants.TradeDecline)]
    public Task Decline(int trade) => _handler.Answer(Context.ToDiscordContext(), trade, accept: false);

    [ComponentInteraction(DiscordButtonContants.TradeWithdraw)]
    public Task Withdraw(int trade) => _handler.Withdraw(Context.ToDiscordContext(), trade);

    [ComponentInteraction(DiscordButtonContants.TradeApprove)]
    public Task Approve(int trade) => _handler.Decide(Context.ToDiscordContext(), trade, approve: true, notes: null);

    [ComponentInteraction(DiscordButtonContants.TradeReject)]
    public Task Reject(int trade) => _handler.OpenRejection(Context.ToDiscordContext(), trade);
}

/// <summary>NetCord entry point for the rejection modal of a trade: hands off to <see cref="TradeCommandsHandler"/>.</summary>
public class TradeModalInteractions : ComponentInteractionModule<ModalInteractionContext>
{
    private readonly TradeCommandsHandler _handler;

    public TradeModalInteractions(TradeCommandsHandler handler)
    {
        _handler = handler;
    }

    [ComponentInteraction(DiscordModalsContants.TradeReject)]
    public Task Reject(int trade) => _handler.SaveRejection(Context.ToDiscordContext(), trade);
}

/// <summary>The choices for /trade offer's player: the caller's own (<see cref="TradeCommandsHandler.Choices"/>).</summary>
public class OwnTradePlayerAutocomplete : IAutocompleteProvider<AutocompleteInteractionContext>
{
    private readonly TradeCommandsHandler _handler;
    public OwnTradePlayerAutocomplete(TradeCommandsHandler handler)
    {
        _handler = handler;
    }

    public async ValueTask<IEnumerable<ApplicationCommandOptionChoiceProperties>?> GetChoicesAsync(ApplicationCommandInteractionDataOption option,
        AutocompleteInteractionContext context)
        => await _handler.Choices(context.User.Id, own: true, option.Value);
}

/// <summary>The choices for the player /trade offer asks for: those of the season's other teams (<see cref="TradeCommandsHandler.Choices"/>).</summary>
public class OtherTradePlayerAutocomplete : IAutocompleteProvider<AutocompleteInteractionContext>
{
    private readonly TradeCommandsHandler _handler;
    public OtherTradePlayerAutocomplete(TradeCommandsHandler handler)
    {
        _handler = handler;
    }

    public async ValueTask<IEnumerable<ApplicationCommandOptionChoiceProperties>?> GetChoicesAsync(ApplicationCommandInteractionDataOption option,
        AutocompleteInteractionContext context)
        => await _handler.Choices(context.User.Id, own: false, option.Value);
}
