using DiscordInterface.Generated;
using GrifballWebApp.Application;
using GrifballWebApp.Application.Discord;
using GrifballWebApp.Application.Extensions;
using GrifballWebApp.Application.LateLeague;
using GrifballWebApp.Application.Outbox;
using GrifballWebApp.Domain.Shared;
using GrifballWebApp.Infrastructure.Outbox;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NetCord;
using NetCord.Rest;

namespace GrifballWebApp.Infrastructure.Matchmaking;

public static class LateLeagueEventOutboxExtensions
{
    public static IServiceCollection AddLateLeagueEventOutboxHandlers(this IServiceCollection services)
        => services.AddOutboxHandler<LateLeagueEventAnnouncementHandler>();
}

/// <summary>
/// Announces a Late League event that has started in the events channel (<see cref="DiscordOptions.EventsChannel"/>; none set,
/// nothing sent): its name, what it ranks by, its window, its minimum games and a link to its page.
/// </summary>
public sealed class LateLeagueEventAnnouncementHandler(IDiscordRestClient discord, IOptions<DiscordOptions> options, IConfiguration configuration)
    : OutboxHandler<LateLeagueEventAnnouncePayload>
{
    public override string Kind => LateLeagueEventOutbox.Announce;

    protected override async Task<OutboxOutcome> HandleAsync(OutboxMessage message, LateLeagueEventAnnouncePayload payload, GrifballContext context, CancellationToken ct)
    {
        var channel = options.Value.EventsChannel;
        if (channel is 0)
            return OutboxOutcome.Done;
        var e = await context.LateLeagueEvents.AsNoTracking().FirstOrDefaultAsync(x => x.LateLeagueEventID == payload.LateLeagueEventID, ct);
        if (e is null)
            return OutboxOutcome.Done;
        var medalName = e.MedalID is long medalID
            ? await context.Medals.AsNoTracking().Where(m => m.MedalID == medalID).Select(m => m.MedalName).FirstOrDefaultAsync(ct)
            : null;
        var dto = LateLeagueEventDto.From(e, medalName, e.StartsAt);

        var urls = new UrlService((configuration["BaseUrl"] ?? throw new InvalidOperationException("Missing BaseUrl from configuration")).TrimEnd('/'));
        var url = urls.LateLeagueEvent(dto.LateLeagueEventID);
        var content = $"Late League event **{dto.Name}** has started!\n"
            + (dto.Description is { } description ? $"{description}\n" : "")
            + $"Ranked by: {LateLeagueEventText.Ranks(dto)}, with {LateLeagueEventText.MinimumGames(dto.MinGames)}\n"
            + $"Games from {dto.StartsAt.DiscordTimeEmbed()} to {dto.EndsAt.DiscordTimeEmbed()} count.\n"
            + url;
        // A retry finds the message an earlier try sent
        if (message.Attempts > 1)
        {
            var since = new DateTimeOffset(message.CreatedAt, TimeSpan.Zero).AddSeconds(-5);
            if (await discord.FindBotPostAsync(channel, x => x.Content.Contains(url, StringComparison.Ordinal) && x.CreatedAt >= since, ct, count: 20) is not null)
                return OutboxOutcome.Done;
        }

        await discord.SendMessageAsync(channel, new MessageProperties().WithContent(content).WithAllowedMentions(AllowedMentionsProperties.None), cancellationToken: ct);
        return OutboxOutcome.Done;
    }
}
