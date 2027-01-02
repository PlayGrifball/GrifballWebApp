using System.Collections.Frozen;
using GrifballWebApp.Application.Tools;

namespace GrifballWebApp.Application.Chat;

/// <summary>
/// The line a host shows while a reply is on its way (<see cref="ChatReply.OnStatus"/>): that the model is thinking, then what
/// the tool it called does. Fixed text only: never a tool's arguments or result, nor what the model thinks. A host shows it until
/// the answer's text comes, and keeps it out of the conversation.
/// </summary>
public static class ChatStatus
{
    /// <summary>Before the model's first word or tool call.</summary>
    public const string Thinking = "Hmm, thinking…";

    /// <summary>A tool with no line of its own.</summary>
    public const string Working = "Working on it…";

    private const string Pulling = "Asking Halo for games…";

    /// <summary>The tools with a line of their own, by name.</summary>
    public static readonly FrozenDictionary<string, string> Tools = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["who_am_i"] = "Checking who you are…",
        ["get_current_time"] = "Checking the time…",
        ["search"] = "Searching…",
        ["list_seasons"] = "Looking up seasons…",
        ["get_season"] = "Looking up the season…",
        ["get_season_standings"] = "Checking the standings…",
        ["get_season_schedule"] = "Checking the schedule…",
        ["get_season_rules"] = "Reading the rules…",
        ["get_season_availability"] = "Checking availability…",
        ["get_season_match"] = "Looking up the match…",
        ["get_team"] = "Looking up the team…",
        ["get_team_trades"] = "Checking trades…",
        ["get_player"] = "Looking up the player…",
        ["get_player_rank"] = "Checking ranks…",
        ["get_player_image"] = "Fetching a picture…",
        ["get_game"] = "Looking at the game…",
        ["get_recent_games"] = "Looking at recent games…",
        ["get_leaderboards"] = "Checking the leaderboards…",
        ["get_upcoming_events"] = "Checking upcoming events…",
        ["get_queue_status"] = "Checking the queue…",
        ["get_site_link"] = "Finding the page…",
        ["get_my_account"] = "Checking your account…",
        ["get_award_voting"] = "Checking award votes…",
        ["list_slash_commands"] = "Checking the commands…",
        ["suggest_draft_picks"] = "Studying draft picks…",
        ["pull_season_match_games"] = Pulling,
        ["pull_xbox_account_games"] = Pulling,
    }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>
    /// The line for a call of <paramref name="tool"/>; null for one that only offers something under the reply
    /// (<see cref="GrifTools.UnderReplies"/>), which looks nothing up.
    /// </summary>
    public static string? For(string tool)
        => GrifTools.UnderReplies.Contains(tool) ? null : Tools.GetValueOrDefault(tool, Working);

    /// <summary>Whether <paramref name="line"/> is one of these lines.</summary>
    public static bool IsLine(string line) => line == Thinking || line == Working || Tools.Values.Contains(line);
}
