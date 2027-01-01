using DiscordInterfaces;
using GrifballWebApp.Infrastructure.Discord;
using NetCord.Services.ApplicationCommands;
using NetCord.Services.ComponentInteractions;

namespace GrifballWebApp.Server.Commands;

/// <summary>
/// NetCord entry point for /draft: wraps the context and hands off to <see cref="BidDraftCommandsHandler"/>.
/// Keep logic out of here, it is only tested end to end (DiscordTransportTests).
/// </summary>
[SlashCommand("draft", "A bid draft: its board, and your bids")]
public class DraftCommands : ApplicationCommandModule<ApplicationCommandContext>
{
    private const string SeasonDescription = "The season (default: the next to start)";
    private readonly BidDraftCommandsHandler _handler;

    public DraftCommands(BidDraftCommandsHandler handler)
    {
        _handler = handler;
    }

    [SubSlashCommand("board", "The captains' money and the open bids")]
    public Task Board([SlashCommandParameter(Description = SeasonDescription, AutocompleteProviderType = typeof(SeasonAutocomplete))] string? season = null)
        => _handler.Board(Context.ToDiscordContext(), season);

    [SubSlashCommand("bid", "Bid on a player")]
    public Task Bid(
        [SlashCommandParameter(Description = "The player", AutocompleteProviderType = typeof(DraftPlayerAutocomplete))] string player,
        [SlashCommandParameter(Description = "Your bid")] int amount,
        [SlashCommandParameter(Description = "Staff only: the captain the bid is for (default: you)", AutocompleteProviderType = typeof(DraftCaptainAutocomplete))] string? captain = null,
        [SlashCommandParameter(Description = SeasonDescription, AutocompleteProviderType = typeof(StaffSeasonAutocomplete))] string? season = null)
        => _handler.Bid(Context.ToDiscordContext(), player, amount, captain, season);
}

/// <summary>NetCord entry point for the Bid button of the draft channel's bids.</summary>
public class DraftBidButtonInteractions(BidDraftCommandsHandler handler) : ComponentInteractionModule<ButtonInteractionContext>
{
    [ComponentInteraction(DiscordButtonContants.DraftBid)]
    public Task DraftBid(int seasonId, int playerId) => handler.OpenBidForm(Context.ToDiscordContext(), seasonId, playerId);
}

/// <summary>NetCord entry point for the form a bid is made in.</summary>
public class DraftBidModalInteractions(BidDraftCommandsHandler handler) : ComponentInteractionModule<ModalInteractionContext>
{
    [ComponentInteraction(DiscordModalsContants.DraftBid)]
    public Task DraftBid(int seasonId, int playerId) => handler.SaveBid(Context.ToDiscordContext(), seasonId, playerId);
}
