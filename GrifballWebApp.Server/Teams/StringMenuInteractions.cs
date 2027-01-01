using DiscordInterfaces;
using NetCord.Services.ComponentInteractions;
using GrifballWebApp.Infrastructure.Discord;
using GrifballWebApp.Server.Commands;

namespace GrifballWebApp.Server.Teams;

/// <summary>
/// NetCord entry point for the draft pick string menu: wraps the context and hands off to <see cref="DraftStringMenuHandler"/>.
/// Keep logic out of here, it is only tested end to end (DiscordTransportTests).
/// </summary>
public class StringMenuInteractions : ComponentInteractionModule<StringMenuInteractionContext>
{
    private readonly DraftStringMenuHandler _handler;
    private readonly BidDraftCommandsHandler _bids;

    public StringMenuInteractions(DraftStringMenuHandler handler, BidDraftCommandsHandler bids)
    {
        _handler = handler;
        _bids = bids;
    }

    [ComponentInteraction(DiscordStringMenuContants.DraftBid)]
    public Task DraftBid(int seasonId, int _)
        => _bids.OpenBidForm(Context.ToDiscordContext(), seasonId, int.Parse(Context.SelectedValues[0], System.Globalization.CultureInfo.InvariantCulture));

    // The last segment of the custom ID (the menu's index) only keeps the IDs unique; the pick doesn't need it
    [ComponentInteraction(DiscordStringMenuContants.DraftPick)]
    public async Task DraftPick(int seasonId, int captainId, int _)
    {
        await _handler.DraftPick(Context.ToDiscordContext(), seasonId, captainId);
    }
}
