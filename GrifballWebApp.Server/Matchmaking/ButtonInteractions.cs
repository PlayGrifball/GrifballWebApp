using DiscordInterfaces;
using NetCord.Services.ComponentInteractions;
using GrifballWebApp.Infrastructure.Discord;

namespace GrifballWebApp.Server.Matchmaking;

/// <summary>
/// NetCord entry point for the matchmaking buttons: wraps the context and hands off to <see cref="MatchmakingButtonHandler"/>.
/// Keep logic out of here, it is only tested end to end (DiscordTransportTests).
/// </summary>
public class ButtonInteractions : ComponentInteractionModule<ButtonInteractionContext>
{
    private readonly MatchmakingButtonHandler _handler;
    private readonly DiscordVerifyPrompt _verifyPrompt;

    public ButtonInteractions(MatchmakingButtonHandler handler, DiscordVerifyPrompt verifyPrompt)
    {
        _handler = handler;
        _verifyPrompt = verifyPrompt;
    }

    [ComponentInteraction(DiscordButtonContants.SetGamertag)]
    public async Task Verify()
    {
        await _verifyPrompt.Reply(Context.ToDiscordContext());
    }

    [ComponentInteraction(DiscordButtonContants.JoinQueue)]
    public async Task JoinQueue()
    {
        await _handler.JoinQueue(Context.ToDiscordContext());
    }

    [ComponentInteraction(DiscordButtonContants.LeaveQueue)]
    public async Task LeaveQueue()
    {
        await _handler.LeaveQueue(Context.ToDiscordContext());
    }

    [ComponentInteraction(DiscordButtonContants.VoteForWinner)]
    public async Task VoteForWinner(int matchId, string winner)
    {
        await _handler.VoteForWinner(Context.ToDiscordContext(), matchId, winner);
    }
}
