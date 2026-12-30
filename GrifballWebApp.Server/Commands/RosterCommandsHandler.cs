using DiscordInterface.Generated;
using GrifballWebApp.Application.Extensions;
using GrifballWebApp.Application.Seasons;
using GrifballWebApp.Application.Teams;
using GrifballWebApp.Domain.League;
using NetCord.Services.ApplicationCommands;

namespace GrifballWebApp.Server.Commands;

/// <summary>Why /admin roster remove takes a player off a team.</summary>
public enum RosterRemoveReason
{
    [SlashCommandChoice(Name = "Quit the season early")] QuitSeasonEarly,
    [SlashCommandChoice(Name = "Banned")] Banned,
    [SlashCommandChoice(Name = "Removed by staff")] RemovedByStaff,
}

/// <summary>
/// /admin roster: a team's roster once its draft is over or its season has started, as its page changes it (<see cref="RosterService"/>, whose
/// refusal is the reply). Commissioner or Sysadmin, as on the site; every reply ephemeral.
/// </summary>
public class RosterCommandsHandler(DiscordCaller caller, CommandLookups lookups, RosterService rosters)
{
    public const string NoSuchTeam = TeamCommandsHandler.NoSuchTeam;
    public const string NoSuchPlayer = PlayerCommandsHandler.NoSuchPlayer;
    public const string NoSuchTime = "I couldn't read that time. Use UTC like 2026-11-20 20:00.";
    public const string Added = "Added to the team.";
    public const string Removed = "Taken off the team. Their games for it still count for it.";
    public const string CaptainChanged = "The team has a new captain.";

    /// <summary>Adds the player, since <paramref name="joined"/> (UTC, as typed) when given, else now.</summary>
    public Task Add(IDiscordInteractionContext context, string team, string player, string? joined = null)
    {
        var (since, unreadable) = Typed(joined);
        var added = since is { } time ? $"Added to the team, since {time.DiscordTimeEmbed()}." : Added;
        // A player who hadn't signed up is added all the same, and the reply says so
        return Change(context, team, player, async (t, p) =>
        {
            var open = await rosters.DraftBoardIsOpenAsync(t);
            var reply = await rosters.AddAsync(t, p, since) ? added : $"{added} {RosterService.NotSignedUp}";
            return open ? $"{reply} {RosterService.ClosedTheBoard}" : reply;
        }, unreadable);
    }

    /// <summary>Takes the player off, who left at <paramref name="left"/> (UTC, as typed) when given, else now.</summary>
    public Task Remove(IDiscordInteractionContext context, string team, string player, RosterRemoveReason reason, string? left = null)
    {
        var (on, unreadable) = Typed(left);
        var removed = on is { } time ? $"Taken off the team, since {time.DiscordTimeEmbed()}. Their games for it before then still count for it." : Removed;
        return Change(context, team, player, async (t, p) =>
        {
            var open = await rosters.DraftBoardIsOpenAsync(t);
            await rosters.RemoveAsync(t, p, reason switch
            {
                RosterRemoveReason.QuitSeasonEarly => RosterLeave.QuitSeasonEarly,
                RosterRemoveReason.Banned => RosterLeave.Banned,
                _ => RosterLeave.RemovedByStaff,
            }, on);
            return open ? $"{removed} {RosterService.ClosedTheBoard}" : removed;
        }, unreadable);
    }

    /// <summary>The time typed (null for none), and the reply when it can't be read.</summary>
    private static (DateTime? Time, string? Unreadable) Typed(string? time)
    {
        if (time is null)
            return (null, null);
        return CommandLookups.TryParseUtc(time, out var utc) ? (utc, null) : (null, NoSuchTime);
    }

    public Task Captain(IDiscordInteractionContext context, string team, string player)
        => Change(context, team, player, async (t, p) =>
        {
            await rosters.ChangeCaptainAsync(t, p);
            return CaptainChanged;
        });

    private async Task Change(IDiscordInteractionContext context, string team, string player, Func<int, int, Task<string>> change, string? refusal = null)
    {
        await context.Defer(ephemeral: true);
        if (await caller.Require(context, DiscordCaller.Roles.Staff) is null)
            return;
        if (refusal is not null)
        {
            await context.Reply(refusal);
            return;
        }
        if (await lookups.Team(team, SeasonViewer.Staff) is not { } found)
        {
            await context.Reply(NoSuchTeam);
            return;
        }
        if (await lookups.Player(player) is not int userID)
        {
            await context.Reply(NoSuchPlayer);
            return;
        }
        await context.Reply(await change(found.TeamID, userID));
    }
}
