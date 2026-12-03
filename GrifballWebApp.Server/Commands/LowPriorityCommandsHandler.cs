using DiscordInterface.Generated;
using DiscordInterfaces;
using GrifballWebApp.Infrastructure.Discord;
using GrifballWebApp.Server.Extensions;
using GrifballWebApp.Domain.Players;
using GrifballWebApp.Application.Matchmaking;

namespace GrifballWebApp.Server.Commands;

/// <summary>
/// /admin lowpriority: the staff putting a player on Late League low priority, taking them off it, and listing who is on it
/// (<see cref="LowPriorityService"/>). Commissioner or Sysadmin, as on the site; every reply ephemeral.
/// </summary>
public class LowPriorityCommandsHandler
{
    public const string NoneOnIt = "Nobody is on low priority.";

    private readonly DiscordCaller _caller;
    private readonly CommandLookups _lookups;
    private readonly LowPriorityService _lowPriority;

    public LowPriorityCommandsHandler(DiscordCaller caller, CommandLookups lookups, LowPriorityService lowPriority)
    {
        _caller = caller;
        _lookups = lookups;
        _lowPriority = lowPriority;
    }

    /// <summary>The player on low priority for <paramref name="games"/> games, or off it (0).</summary>
    public async Task Set(IDiscordInteractionContext context, string player, int games)
    {
        await context.Defer(ephemeral: true);
        if (await _caller.Require(context, DiscordCaller.Roles.Staff) is null)
            return;
        if (games is < 0 or > User.MaxLowPriorityGames)
        {
            await context.Reply($"Give 0 to {User.MaxLowPriorityGames} games (0 takes them off low priority).");
            return;
        }
        if (await _lookups.Player(player) is not int userID)
        {
            await context.Reply(PlayerCommandsHandler.NoSuchPlayer);
            return;
        }
        LowPriorityChange? change;
        try { change = await _lowPriority.SetAsync(userID, games); }
        catch (QueueBusyException) { await context.Reply(QueueBusyException.Reply); return; }
        await context.Reply(SetReply(change, games));
    }

    /// <summary>Who is on low priority, and the games each has left.</summary>
    public async Task List(IDiscordInteractionContext context)
    {
        await context.Defer(ephemeral: true);
        if (await _caller.Require(context, DiscordCaller.Roles.Staff) is null)
            return;
        var players = await _lowPriority.ListAsync();
        if (players.Count == 0)
        {
            await context.Reply(NoneOnIt);
            return;
        }
        await context.Reply(ListText(players));
    }

    /// <summary>Discord's limit on a message's content.</summary>
    private const int ContentLimit = 2000;

    /// <summary>Who is on low priority, as many as a message holds, then how many more there are on the site.</summary>
    internal static string ListText(IReadOnlyCollection<LowPriorityPlayerDto> players)
        => CommandReplies.Lines([.. players.Select(p => $"- {p.Name ?? $"User {p.UserID}"}: {Games(p.GamesLeft)} left")], NoneOnIt, ContentLimit, head: "On low priority:\n");

    /// <summary>What a set says; no such player when there was none (they went between the lookup and the change).</summary>
    internal static string SetReply(LowPriorityChange? change, int games)
        => change is null ? PlayerCommandsHandler.NoSuchPlayer : Said(change, games);

    /// <summary>What the staff member is told a change did.</summary>
    internal static string Said(LowPriorityChange change, int games) => change.Result switch
    {
        LowPriorityResult.Given => $"On low priority for {Games(games)}. The game forfeited going on it cost {change.MmrForfeited} MMR.",
        LowPriorityResult.Changed => $"Now on low priority for {Games(games)} (no further forfeit).",
        LowPriorityResult.Lifted => "Taken off low priority.",
        _ => games == 0 ? "Not on low priority." : $"Already on low priority for {Games(games)}.",
    };

    private static string Games(int games) => games == 1 ? "1 game" : $"{games} games";
}
