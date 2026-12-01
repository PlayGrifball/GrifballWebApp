using DiscordInterfaces;
using GrifballWebApp.Server.Matchmaking;
using NetCord.Services.ApplicationCommands;

namespace GrifballWebApp.Server;

/// <summary>
/// NetCord entry point for the slash commands: wraps the context and hands off to <see cref="DiscordCommandsHandler"/>
/// and <see cref="DiscordVerifyPrompt"/>. Keep logic out of here, it is only tested end to end (DiscordTransportTests).
/// </summary>
public class DiscordCommands : ApplicationCommandModule<ApplicationCommandContext>
{
    private readonly DiscordCommandsHandler _handler;
    private readonly DiscordVerifyPrompt _verifyPrompt;
    public DiscordCommands(DiscordCommandsHandler handler, DiscordVerifyPrompt verifyPrompt)
    {
        _handler = handler;
        _verifyPrompt = verifyPrompt;
    }

    [SlashCommand("matches", "Get recent matches")]
    public async Task RecentMatches([SlashCommandParameter(Description = "Gamertag to search matches for", AutocompleteProviderType = typeof(GamertagAutocomplete))] string? gamertag = null)
    {
        await _handler.RecentMatches(Context.ToDiscordContext(), gamertag);
    }

    [SlashCommand("verify", "Prove your gamertag: sign in with Xbox, or use the Xbox account connected to your Discord")]
    public async Task Verify()
    {
        await _verifyPrompt.Reply(Context.ToDiscordContext());
    }
}
