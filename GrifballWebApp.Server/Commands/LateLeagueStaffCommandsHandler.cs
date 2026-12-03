using DiscordInterface.Generated;
using DiscordInterfaces;
using GrifballWebApp.Domain.LateLeague;
using GrifballWebApp.Domain.Players;
using GrifballWebApp.Infrastructure.Discord;
using GrifballWebApp.Application.Matchmaking;
using GrifballWebApp.Server.Extensions;
using NetCord;
using NetCord.Rest;
using NetCord.Services.ApplicationCommands;
using System.Text;

namespace GrifballWebApp.Server.Commands;

/// <summary>
/// /admin lateleague, /admin strike and /admin rating: the staff's controls of Late League's matches and queue, its strikes and
/// bans, and its MMR (<see cref="LateLeagueStaffService"/>, <see cref="PlayerStrikeService"/>, <see cref="MmrAdjustmentService"/>).
/// Commissioner or Sysadmin, as on the site; every reply ephemeral.
/// </summary>
public class LateLeagueStaffCommandsHandler
{
    public const string NoSuchPlayer = PlayerCommandsHandler.NoSuchPlayer;
    public const string NoSuchMatch = "I found no such Late League match: pick one from the list.";
    public const string MatchOver = "That match is over already.";
    public const string QueueWasEmpty = "The queue is empty.";
    public const string OneBanOnly = "Give a ban of hours, or of days, or until lifted: not more than one.";
    public const string NoBansInForce = "They have no ban in force.";
    public const string NoStrikes = "They have no strikes.";

    private readonly DiscordCaller _caller;
    private readonly CommandLookups _lookups;
    private readonly LateLeagueStaffService _staff;
    private readonly PlayerStrikeService _strikes;
    private readonly MmrAdjustmentService _ratings;

    public LateLeagueStaffCommandsHandler(DiscordCaller caller, CommandLookups lookups, LateLeagueStaffService staff, PlayerStrikeService strikes, MmrAdjustmentService ratings)
    {
        _caller = caller;
        _lookups = lookups;
        _staff = staff;
        _strikes = strikes;
        _ratings = ratings;
    }

    /// <summary>The match a command names: a choice's "id:12", or typed digits ("12" or "#12"); null for anything else.</summary>
    internal static int? MatchOf(string input)
    {
        var typed = input.Trim();
        if (typed.StartsWith(CommandLookups.ChoicePrefix, StringComparison.Ordinal))
            typed = typed[CommandLookups.ChoicePrefix.Length..];
        return int.TryParse(typed.TrimStart('#'), out var id) && id > 0 ? id : null;
    }

    /// <summary>Ends the match with the winner given.</summary>
    public async Task EndMatch(IDiscordInteractionContext context, string match, MatchedSide winner)
    {
        await context.Defer(ephemeral: true);
        if (await _caller.Require(context, DiscordCaller.Roles.Staff) is null)
            return;
        if (MatchOf(match) is not int id)
        {
            await context.Reply(NoSuchMatch);
            return;
        }
        MatchEnd end;
        try { end = await _staff.DecideAsync(id, winner); }
        catch (QueueBusyException) { await context.Reply(QueueBusyException.Reply); return; }
        await context.Reply(end.Result switch
        {
            MatchEndResult.Ended => $"Match #{id} ended: {winner} won, decided by staff. Its players' MMR and record changed as a vote's result does.",
            MatchEndResult.NotActive => MatchOver,
            _ => NoSuchMatch,
        });
    }

    /// <summary>Calls the match off, putting its players back at the front of the queue when asked.</summary>
    public async Task CancelMatch(IDiscordInteractionContext context, string match, bool requeue)
    {
        await context.Defer(ephemeral: true);
        if (await _caller.Require(context, DiscordCaller.Roles.Staff) is null)
            return;
        if (MatchOf(match) is not int id)
        {
            await context.Reply(NoSuchMatch);
            return;
        }
        MatchEnd end;
        try { end = await _staff.CancelAsync(id, requeue); }
        catch (QueueBusyException) { await context.Reply(QueueBusyException.Reply); return; }
        await context.Reply(end.Result switch
        {
            MatchEndResult.Ended => requeue ? $"Match #{id} canceled; {Players(end.Requeued)} back at the front of the queue." : $"Match #{id} canceled.",
            MatchEndResult.NotActive => MatchOver,
            _ => NoSuchMatch,
        });
    }

    /// <summary>Swaps two players of the match between its sides.</summary>
    public async Task SwapPlayers(IDiscordInteractionContext context, string match, string player, string other)
    {
        await context.Defer(ephemeral: true);
        if (await _caller.Require(context, DiscordCaller.Roles.Staff) is null)
            return;
        if (MatchOf(match) is not int id)
        {
            await context.Reply(NoSuchMatch);
            return;
        }
        if (await _lookups.Player(player) is not int first || await _lookups.Player(other) is not int second)
        {
            await context.Reply(NoSuchPlayer);
            return;
        }
        SwapResult? swap;
        try { swap = await _staff.SwapAsync(id, first, second); }
        catch (QueueBusyException) { await context.Reply(QueueBusyException.Reply); return; }
        await context.Reply(swap switch
        {
            SwapResult.Swapped => $"Swapped them in match #{id}.",
            SwapResult.MatchOver => MatchOver,
            SwapResult.SamePlayer => "Give two different players.",
            SwapResult.NotAPlayer => "Both must be players of that match.",
            SwapResult.Kicked => "A player who was kicked out of the match can't be swapped.",
            SwapResult.SameSide => "They are on the same side: nothing to swap.",
            _ => NoSuchMatch,
        });
    }

    /// <summary>Adds a player to the queue, by the rules of joining it.</summary>
    public async Task QueueAdd(IDiscordInteractionContext context, string player)
    {
        await context.Defer(ephemeral: true);
        if (await _caller.Require(context, DiscordCaller.Roles.Staff) is null)
            return;
        if (await _lookups.Player(player) is not int userID)
        {
            await context.Reply(NoSuchPlayer);
            return;
        }
        QueueJoinResult? added;
        try { added = await _staff.AddToQueueAsync(userID); }
        catch (QueueBusyException) { await context.Reply(QueueBusyException.Reply); return; }
        if (added is not { } result)
        {
            await context.Reply(NoSuchPlayer);
            return;
        }
        await context.Reply(result switch
        {
            QueueJoinResult.Joined => "Added to the queue.",
            QueueJoinResult.NoGamertag => "They have no gamertag linked.",
            QueueJoinResult.InMatch => "They are in a match.",
            QueueJoinResult.AlreadyInQueue => "They are in the queue already.",
            _ => "They are banned from the queue.",
        });
    }

    /// <summary>Takes a player off the queue.</summary>
    public async Task QueueRemove(IDiscordInteractionContext context, string player)
    {
        await context.Defer(ephemeral: true);
        if (await _caller.Require(context, DiscordCaller.Roles.Staff) is null)
            return;
        if (await _lookups.Player(player) is not int userID)
        {
            await context.Reply(NoSuchPlayer);
            return;
        }
        bool removed;
        try { removed = await _staff.RemoveFromQueueAsync(userID); }
        catch (QueueBusyException) { await context.Reply(QueueBusyException.Reply); return; }
        await context.Reply(removed ? "Taken off the queue." : "They are not in the queue.");
    }

    /// <summary>Empties the queue.</summary>
    public async Task QueueClear(IDiscordInteractionContext context)
    {
        await context.Defer(ephemeral: true);
        if (await _caller.Require(context, DiscordCaller.Roles.Staff) is null)
            return;
        int cleared;
        try { cleared = await _staff.ClearQueueAsync(); }
        catch (QueueBusyException) { await context.Reply(QueueBusyException.Reply); return; }
        await context.Reply(cleared == 0 ? QueueWasEmpty : $"The queue is cleared: {Players(cleared)} taken off it.");
    }

    /// <summary>Gives a player a strike, with a ban of some hours or days, or until lifted, or none.</summary>
    public async Task GiveStrike(IDiscordInteractionContext context, string player, string reason, int hours, int days, bool untilLifted)
    {
        await context.Defer(ephemeral: true);
        if (await _caller.Require(context, DiscordCaller.Roles.Staff) is not { } staff)
            return;
        if (StrikeInputProblem(reason, hours, days, untilLifted) is { } problem)
        {
            await context.Reply(problem);
            return;
        }
        var ban = BanOf(hours, days, untilLifted);
        if (ban is null)
        {
            await context.Reply($"A ban lasts at most {(int)PlayerStrike.MaxBan.TotalDays} days: give more for until lifted.");
            return;
        }
        if (await _lookups.Player(player) is not int userID)
        {
            await context.Reply(NoSuchPlayer);
            return;
        }
        GrifballWebApp.Application.Matchmaking.StrikeGiven? given;
        try { given = await _strikes.GiveAsync(userID, reason, ban, staff.UserID); }
        catch (QueueBusyException) { await context.Reply(QueueBusyException.Reply); return; }
        await context.Reply(StrikeReply(given));
    }

    /// <summary>What a strike given says; no such player when there was none (they went between the lookup and the strike).</summary>
    internal static string StrikeReply(GrifballWebApp.Application.Matchmaking.StrikeGiven? given)
        => given is null ? NoSuchPlayer : StrikeGiven(given.Strike, given.RemovedFromQueue);

    /// <summary>What an MMR adjustment says; no such player when there was none (they went between the lookup and the change).</summary>
    internal static string AdjustmentReply(MmrAdjustmentDto? adjustment, int change)
        => adjustment is null ? NoSuchPlayer
            : $"MMR {adjustment.MmrBefore} -> {adjustment.MmrAfter} ({(change > 0 ? "+" : "")}{change}). Wins, losses and streaks are unchanged.";

    /// <summary>Why a strike's reason or ban options are refused; null when they are fine.</summary>
    internal static string? StrikeInputProblem(string reason, int hours, int days, bool untilLifted)
    {
        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length > PlayerStrike.ReasonMaxLength)
            return $"Give a reason of 1 to {PlayerStrike.ReasonMaxLength} characters.";
        var bans = (hours > 0 ? 1 : 0) + (days > 0 ? 1 : 0) + (untilLifted ? 1 : 0);
        return bans > 1 || hours < 0 || days < 0 ? OneBanOnly : null;
    }

    /// <summary>What the staff member is told a strike did.</summary>
    internal static string StrikeGiven(PlayerStrikeDto strike, bool removedFromQueue)
    {
        var sb = new StringBuilder("Strike given");
        sb.Append(strike.BanKind switch
        {
            StrikeBanKind.ForATime => $", banned from the queue until {Timestamp(strike.BanEndsAt!.Value, "R")}.",
            StrikeBanKind.UntilLifted => ", banned from the queue until lifted.",
            _ => " (no ban).",
        });
        if (removedFromQueue)
            sb.Append(" They were taken off the queue.");
        return sb.ToString();
    }

    /// <summary>Lifts the bans in force on a player.</summary>
    public async Task LiftBan(IDiscordInteractionContext context, string player)
    {
        await context.Defer(ephemeral: true);
        if (await _caller.Require(context, DiscordCaller.Roles.Staff) is not { } staff)
            return;
        if (await _lookups.Player(player) is not int userID || await _strikes.LiftBansAsync(userID, staff.UserID) is not { } lifted)
        {
            await context.Reply(NoSuchPlayer);
            return;
        }
        await context.Reply(lifted == 0 ? NoBansInForce : lifted == 1 ? "Ban lifted." : $"{lifted} bans lifted.");
    }

    /// <summary>A player's strikes, newest first.</summary>
    public async Task ListStrikes(IDiscordInteractionContext context, string player)
    {
        await context.Defer(ephemeral: true);
        if (await _caller.Require(context, DiscordCaller.Roles.Staff) is null)
            return;
        if (await _lookups.Player(player) is not int userID)
        {
            await context.Reply(NoSuchPlayer);
            return;
        }
        var strikes = await _strikes.ListAsync(userID);
        if (strikes.Count == 0)
        {
            await context.Reply(NoStrikes);
            return;
        }
        var sb = new StringBuilder(strikes.Count == 1 ? "1 strike:" : $"{strikes.Count} strikes{(strikes.Count > MaxListed ? $" (the latest {MaxListed})" : "")}:");
        foreach (var strike in strikes.Take(MaxListed))
            sb.Append("\n- ").Append(Line(strike));
        await context.Reply(sb.ToString());
    }

    /// <summary>Moves a player's MMR up or down.</summary>
    public async Task AdjustRating(IDiscordInteractionContext context, string player, int change, string reason)
    {
        await context.Defer(ephemeral: true);
        if (await _caller.Require(context, DiscordCaller.Roles.Staff) is not { } staff)
            return;
        if (change == 0 || Math.Abs(change) > Domain.Players.User.MaxMmrAdjustment)
        {
            await context.Reply($"Give a change of 1 to {Domain.Players.User.MaxMmrAdjustment} MMR, up or down.");
            return;
        }
        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length > MmrAdjustment.ReasonMaxLength)
        {
            await context.Reply($"Give a reason of 1 to {MmrAdjustment.ReasonMaxLength} characters.");
            return;
        }
        if (await _lookups.Player(player) is not int userID)
        {
            await context.Reply(NoSuchPlayer);
            return;
        }
        MmrAdjustmentDto? adjustment;
        try { adjustment = await _ratings.AdjustAsync(userID, change, reason, staff.UserID); }
        catch (QueueBusyException) { await context.Reply(QueueBusyException.Reply); return; }
        await context.Reply(AdjustmentReply(adjustment, change));
    }

    /// <summary>How many strikes a list shows: a reply is at most 2000 characters.</summary>
    private const int MaxListed = 8;

    /// <summary>The ban asked for; null for one longer than a ban may be.</summary>
    internal static StrikeBan? BanOf(int hours, int days, bool untilLifted)
    {
        if (untilLifted)
            return StrikeBan.UntilLifted;
        // The raw numbers first: a TimeSpan of a huge count throws
        var totalHours = (long)hours + days * 24L;
        if (totalHours > PlayerStrike.MaxBanHours)
            return null;
        return totalHours <= 0 ? StrikeBan.None : StrikeBan.For(TimeSpan.FromHours(totalHours));
    }

    /// <summary>A strike as one line of a list.</summary>
    internal static string Line(PlayerStrikeDto strike)
    {
        var ban = strike.BanKind switch
        {
            StrikeBanKind.None => "no ban",
            _ when strike.LiftedAt is { } lifted => $"ban lifted {Timestamp(lifted, "R")} by {strike.LiftedByName ?? "staff"}",
            StrikeBanKind.UntilLifted => "banned until lifted",
            _ when strike.BanInForce => $"banned until {Timestamp(strike.BanEndsAt!.Value, "R")}",
            _ => $"ban ended {Timestamp(strike.BanEndsAt!.Value, "R")}",
        };
        var reason = strike.Reason.Length > 120 ? strike.Reason[..120] + "..." : strike.Reason;
        return $"{Timestamp(strike.GivenAt, "d")} by {strike.GivenByName ?? "staff"}: {reason} ({ban})";
    }

    private static string Timestamp(DateTime utc, string style)
        => $"<t:{new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc)).ToUnixTimeSeconds()}:{style}>";

    private static string Players(int count) => count == 1 ? "1 player" : $"{count} players";
}

/// <summary>The choices for /admin lateleague's match options: the active matches, "#12: A, B vs C, D", those with a player whose name has what was typed.</summary>
public class StaffLateLeagueMatchAutocomplete : IAutocompleteProvider<AutocompleteInteractionContext>
{
    /// <summary>Discord shows at most 25 choices, each name at most 100 characters.</summary>
    private const int MaxChoices = 25;
    private const int MaxName = 100;

    private readonly LateLeagueStaffService _staff;
    public StaffLateLeagueMatchAutocomplete(LateLeagueStaffService staff)
    {
        _staff = staff;
    }

    public async ValueTask<IEnumerable<ApplicationCommandOptionChoiceProperties>?> GetChoicesAsync(ApplicationCommandInteractionDataOption option,
        AutocompleteInteractionContext context)
        => await Choices(option.Value);

    /// <summary>The choices for what was typed: a match's value is "id:12" (<see cref="CommandLookups.ChoiceValue(int)"/>).</summary>
    public async Task<List<ApplicationCommandOptionChoiceProperties>> Choices(string? input)
    {
        var typed = (input ?? "").Trim();
        return (await _staff.ActiveMatchesAsync())
            .Select(m => (m.MatchID, Name: m.Summarize()))
            .Where(m => typed.Length == 0 || m.Name.Contains(typed, StringComparison.OrdinalIgnoreCase))
            .Take(MaxChoices)
            .Select(m => new ApplicationCommandOptionChoiceProperties(m.Name.Length > MaxName ? m.Name[..(MaxName - 3)] + "..." : m.Name, CommandLookups.ChoiceValue(m.MatchID)))
            .ToList();
    }
}
