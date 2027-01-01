using DiscordInterface.Generated;
using GrifballWebApp.Application;
using GrifballWebApp.Application.Extensions;
using GrifballWebApp.Application.Discord;
using GrifballWebApp.Application.DomainEvents;
using GrifballWebApp.Application.Outbox;
using GrifballWebApp.Domain.League;
using GrifballWebApp.Domain.Shared;
using GrifballWebApp.Infrastructure.Outbox;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using NetCord;
using NetCord.Rest;

namespace GrifballWebApp.Infrastructure.Events;

/// <summary>The awards of a season staff published, as the events channel posts them: who won each.</summary>
public sealed record SeasonAwardsAnnouncement(int SeasonId, string SeasonName, List<string> Lines);

/// <summary>
/// The events channel hears of awards when staff publish them (#885): queued on the outbox before the change commits, so it is sent
/// once it has and never for one rolled back. The channel is public, so a season not announced yet posts nothing: staff prepare
/// its awards unseen.
/// </summary>
public sealed class SeasonAwardsDiscordPosts(GrifballContext context, IOutbox outbox, TimeProvider? time = null) : IBeforeCommitHandler<SeasonAwardsPublished>
{
    private readonly TimeProvider _time = time ?? TimeProvider.System;

    public async Task Handle(SeasonAwardsPublished domainEvent, IReadOnlyList<IDomainEvent> commit, CancellationToken cancellationToken)
    {
        var season = domainEvent.Season;
        if (!await context.Seasons.Where(Season.PublicAsOf(_time.GetUtcNow().UtcDateTime)).AnyAsync(s => s.SeasonID == season.SeasonID, cancellationToken))
            return;
        var lines = domainEvent.Names
            .Select(name => $"**{name}**: {string.Join(", ", season.Awards.Where(a => a.IsNamed(name) && !a.IsDraft).OrderBy(a => a.Position).Select(Winner))}")
            .ToList();
        await outbox.EnqueueAsync(EventsOutbox.SeasonAwards, new SeasonAwardsAnnouncement(season.SeasonID, season.SeasonName, lines), EventsOutbox.AwardsGroup(season.SeasonID), cancellationToken);
    }

    /// <summary>"Name" with the value when the award has one ("Name (134)").</summary>
    private static string Winner(SeasonAward award) => string.IsNullOrWhiteSpace(award.Value) ? award.WinnerName : $"{award.WinnerName} ({award.Value})";
}

/// <summary>Posts a season's published awards in the events channel (<see cref="DiscordOptions.EventsChannel"/>; none set, nothing sent), with a link to its page.</summary>
public sealed class SeasonAwardsAnnouncementHandler(IDiscordRestClient discord, IOptions<DiscordOptions> options, IConfiguration configuration) : OutboxHandler<SeasonAwardsAnnouncement>
{
    /// <summary>An embed's description holds 4096 characters.</summary>
    private const int DescriptionLimit = 4000;

    public override string Kind => EventsOutbox.SeasonAwards;

    protected override async Task<OutboxOutcome> HandleAsync(OutboxMessage message, SeasonAwardsAnnouncement payload, GrifballContext context, CancellationToken ct)
    {
        var channel = options.Value.EventsChannel;
        if (channel is 0)
            return OutboxOutcome.Done;
        var urls = new UrlService((configuration["BaseUrl"] ?? throw new InvalidOperationException("Missing BaseUrl from configuration")).TrimEnd('/'));
        var url = urls.Season(payload.SeasonId);
        var description = string.Join("\n", payload.Lines);
        if (description.Length > DescriptionLimit)
            description = description[..DescriptionLimit].TrimEnd() + "…";
        var title = $"{payload.SeasonName} awards";
        // A retry finds the message an earlier try sent
        if (message.Attempts > 1)
        {
            var since = new DateTimeOffset(message.CreatedAt, TimeSpan.Zero).AddSeconds(-5);
            if (await discord.FindBotPostAsync(channel, x => x.Content == $"{title}: {url}" && x.Embeds.Any(e => e.Description == description) && x.CreatedAt >= since, ct, count: 20) is not null)
                return OutboxOutcome.Done;
        }

        var embed = new EmbedProperties { Color = new Color(250, 168, 26), Title = title, Description = description };
        await discord.SendMessageAsync(channel, new MessageProperties().WithContent($"{title}: {url}").WithEmbeds([embed]).WithAllowedMentions(AllowedMentionsProperties.None), cancellationToken: ct);
        return OutboxOutcome.Done;
    }
}

/// <summary>Award voting that opened, as the events channel posts it: the awards and when voting closes.</summary>
public sealed record AwardVotingAnnouncement(int SeasonId, string SeasonName, List<string> Awards, DateTime ClosesAt, bool Reopened = false);

/// <summary>
/// The events channel hears when voting on awards opens, or opens again (#885): queued on the outbox before the change commits, so it is sent once it has and
/// never for one rolled back. A season not announced yet posts nothing.
/// </summary>
public sealed class AwardVotingDiscordPosts(GrifballContext context, IOutbox outbox, TimeProvider? time = null) : IBeforeCommitHandler<AwardVotingChanged>
{
    private readonly TimeProvider _time = time ?? TimeProvider.System;

    public async Task Handle(AwardVotingChanged domainEvent, IReadOnlyList<IDomainEvent> commit, CancellationToken cancellationToken)
    {
        var season = domainEvent.Season;
        if (domainEvent.Change is not (AwardVotingChange.Opened or AwardVotingChange.Reopened) || season.AwardVotingClosesAt is not { } closesAt
            || !await context.Seasons.Where(Season.PublicAsOf(_time.GetUtcNow().UtcDateTime)).AnyAsync(s => s.SeasonID == season.SeasonID, cancellationToken))
            return;
        var leftOff = season.AwardsLeftOffBallot();
        var awards = season.Ballots.OrderBy(b => b.Position).Select(b => b.Name).Where(name => !leftOff.Contains(name)).ToList();
        // Every award decided by staff: nothing to vote on until they add one
        if (awards.Count == 0)
            return;
        await outbox.EnqueueAsync(EventsOutbox.AwardVoting, new AwardVotingAnnouncement(season.SeasonID, season.SeasonName, awards, closesAt, domainEvent.Change is AwardVotingChange.Reopened), EventsOutbox.AwardsGroup(season.SeasonID), cancellationToken);
    }
}

/// <summary>Posts that voting on a season's awards is open, with a button that opens the ballot on the site (<see cref="DiscordOptions.EventsChannel"/>; none set, nothing sent).</summary>
public sealed class AwardVotingAnnouncementHandler(IDiscordRestClient discord, IOptions<DiscordOptions> options, IConfiguration configuration) : OutboxHandler<AwardVotingAnnouncement>
{
    public override string Kind => EventsOutbox.AwardVoting;

    protected override async Task<OutboxOutcome> HandleAsync(OutboxMessage message, AwardVotingAnnouncement payload, GrifballContext context, CancellationToken ct)
    {
        var channel = options.Value.EventsChannel;
        if (channel is 0)
            return OutboxOutcome.Done;
        var urls = new UrlService((configuration["BaseUrl"] ?? throw new InvalidOperationException("Missing BaseUrl from configuration")).TrimEnd('/'));
        var ballot = urls.Page($"season/{payload.SeasonId}/vote");
        var content = $"Voting on {payload.SeasonName}'s awards is open{(payload.Reopened ? " again" : "")}: {ballot}";
        var description = $"Players of the season: choose the winners of {string.Join(", ", payload.Awards)}.\nVoting closes {payload.ClosesAt.DiscordTimeEmbed()}.";
        // A retry finds the message an earlier try sent: the same words and the same description (another post about the season has neither)
        if (message.Attempts > 1)
        {
            var since = new DateTimeOffset(message.CreatedAt, TimeSpan.Zero).AddSeconds(-5);
            if (await discord.FindBotPostAsync(channel, x => x.Content == content && x.Embeds.Any(e => e.Description == description) && x.CreatedAt >= since, ct, count: 20) is not null)
                return OutboxOutcome.Done;
        }
        var embed = new EmbedProperties
        {
            Color = new Color(250, 168, 26),
            Title = $"Vote on {payload.SeasonName}'s awards",
            Description = description,
        };
        await discord.SendMessageAsync(channel, new MessageProperties().WithContent(content)
            .WithEmbeds([embed]).WithComponents([new ActionRowProperties([new LinkButtonProperties(ballot, "Open the ballot")])]).WithAllowedMentions(AllowedMentionsProperties.None), cancellationToken: ct);
        return OutboxOutcome.Done;
    }
}
