using DiscordInterface.Generated;
using DiscordInterfaces;
using GrifballWebApp.Application;
using GrifballWebApp.Server.Commands;

namespace GrifballWebApp.Server.Matchmaking;

/// <summary>
/// What the bot says to someone who wants to set their gamertag: it isn't typed any more, it is proven, on the site (Sign in
/// with Xbox, or the Xbox account connected to their Discord). Behind /verify, the Verify Gamertag button and anywhere the
/// bot used to ask for a gamertag. Only a sysadmin sets one for someone else (<see cref="DiscordSetGamertag"/>).
/// </summary>
public class DiscordVerifyPrompt
{
    private readonly UrlService _urls;

    public DiscordVerifyPrompt(UrlService urls) => _urls = urls;

    /// <summary>The words, with the page to verify on.</summary>
    public string Message => $"Your gamertag is proven, not typed: sign in with Xbox, or use the Xbox account connected to your Discord. {_urls.Verify()}";

    /// <summary>Answers an interaction with it, for only the person who asked. Kept, not a temporary reply: the link must outlast five seconds.</summary>
    public async Task Reply(IDiscordInteractionContext context)
    {
        // Deferred first, as every command is: Discord gives an interaction three seconds
        await context.Defer(ephemeral: true);
        await context.Reply(Message);
    }
}
