using DiscordInterfaces;
using NetCord.Services.ApplicationCommands;

namespace GrifballWebApp.Server.Commands;

/// <summary>
/// NetCord entry point for /vote: a season's players voting on its awards (#885). Wraps the context and hands off to
/// <see cref="VoteCommandsHandler"/>. Keep logic out of here, it is only tested end to end (DiscordTransportTests).
/// </summary>
[SlashCommand("vote", "Vote on a season's awards (only you see the replies)")]
public class VoteCommands : ApplicationCommandModule<ApplicationCommandContext>
{
    private const string SeasonDescription = "The season (default: the current one)";
    private readonly VoteCommandsHandler _handler;

    public VoteCommands(VoteCommandsHandler handler)
    {
        _handler = handler;
    }

    [SubSlashCommand("show", "The awards open to your vote, and who you chose")]
    public Task Show([SlashCommandParameter(Description = SeasonDescription, AutocompleteProviderType = typeof(SeasonAutocomplete))] string? season = null)
        => _handler.Show(Context.ToDiscordContext(), season);

    [SubSlashCommand("cast", "Vote on an award, or change your vote (one vote an award, until voting closes)")]
    public Task Cast(
        [SlashCommandParameter(Description = "The award, as /vote show lists it")] string award,
        [SlashCommandParameter(Description = "The player (a gamertag) or the team you choose", AutocompleteProviderType = typeof(AwardCandidateAutocomplete))] string candidate,
        [SlashCommandParameter(Description = SeasonDescription, AutocompleteProviderType = typeof(SeasonAutocomplete))] string? season = null)
        => _handler.Cast(Context.ToDiscordContext(), season, award, candidate);
}
