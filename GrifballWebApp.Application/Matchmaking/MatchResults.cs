using GrifballWebApp.Application.Database;
using GrifballWebApp.Application.Discord;
using GrifballWebApp.Domain.LateLeague;
using GrifballWebApp.Domain.Players;
using Microsoft.Extensions.Options;

namespace GrifballWebApp.Application.Matchmaking;

/// <summary>What a Late League match's result does to its players: their MMR, wins and losses, saved with the match.</summary>
public static class MatchResults
{
    /// <summary>
    /// The MMR of a match decided with no match on record (by vote or by staff), saved with it. Kicked players didn't play the
    /// match out: they neither win nor lose it (as the stats count it).
    /// </summary>
    public static Task RecordDecidedAsync(IOptions<DiscordOptions> discordOptions, IApplicationDbContext context, MatchedMatch match, CancellationToken ct)
        => RecordAsync(discordOptions, context, match, match.VoteWinners().Select(x => x.User), match.VoteLosers().Select(x => x.User), ct);

    /// <summary>
    /// The players' MMR, by the result, saved with it: the end post and its thread close are LateLeagueMatchDecided's (with each
    /// player's LateLeagueGameRecorded), queued as it saves.
    /// </summary>
    public static async Task RecordAsync(IOptions<DiscordOptions> discordOptions, IApplicationDbContext context, MatchedMatch match, IEnumerable<User> winners, IEnumerable<User> losers, CancellationToken ct)
    {
        var rules = discordOptions.Value.LateLeagueRules();

        foreach (var player in winners)
            match.RecordMmrChange(player.Id, player.RecordLateLeagueWin(rules));

        foreach (var player in losers)
            match.RecordMmrChange(player.Id, -player.RecordLateLeagueLoss(rules));

        await context.SaveChangesAsync(ct);
    }
}
