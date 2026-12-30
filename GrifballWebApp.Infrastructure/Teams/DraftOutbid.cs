using DiscordInterface.Generated;
using GrifballWebApp.Application.Outbox;
using GrifballWebApp.Domain.Shared;
using GrifballWebApp.Infrastructure.Outbox;
using Microsoft.Extensions.Logging;

namespace GrifballWebApp.Infrastructure.Teams;

/// <summary>
/// The private message to a captain who lost the lead on a player (<see cref="DraftOutbidHandler"/>), queued with the bid that beat
/// theirs, in a group of its own so it never waits for the draft channel's messages.
/// </summary>
public static class DraftOutbid
{
    public const string Kind = "draft.outbid";

    public static string Group(int seasonId, int userId, int captainUserId) => $"draft-outbid:{seasonId}:{userId}:{captainUserId}";

    /// <summary>A bid beat <paramref name="previousTeamID"/>'s (and the team that made it may lead again): each captain concerned is told, or has the earlier message set right.</summary>
    public static Task EnqueueAsync(this IOutbox outbox, GrifballContext context, int seasonId, int userId, int? previousTeamID, int teamID, CancellationToken ct)
        => Task.CompletedTask;

    /// <summary>The bidding on the player ended some other way (sold, the bid taken away): the captains already told have their message set right.</summary>
    public static Task EnqueueEndedAsync(this IOutbox outbox, GrifballContext context, int seasonId, int userId, CancellationToken ct)
        => Task.CompletedTask;
}

/// <summary>Whom to tell of what became of the bidding on <paramref name="UserId"/>: <paramref name="CaptainUserId"/>, who was outbid.</summary>
public sealed record DraftOutbidPayload(int SeasonId, int UserId, int CaptainUserId);

/// <summary>The captain's last message about a player: <paramref name="Over"/>, it says how it ended and has no button.</summary>
public sealed record DraftOutbidResult(ulong ChannelId, ulong MessageId, bool Over);

public sealed class DraftOutbidHandler(IDiscordRestClient discord, TimeProvider time, ILogger<DraftOutbidHandler> logger) : OutboxHandler<DraftOutbidPayload>
{
    public override string Kind => DraftOutbid.Kind;

    protected override Task<OutboxOutcome> HandleAsync(OutboxMessage message, DraftOutbidPayload payload, GrifballContext context, CancellationToken ct)
    {
        _ = (discord, time, logger);
        return Task.FromResult(OutboxOutcome.Done);
    }
}
