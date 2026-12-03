using GrifballWebApp.Application.Database;
using GrifballWebApp.Application.Discord;
using GrifballWebApp.Application.Outbox;
using GrifballWebApp.Domain.LateLeague;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace GrifballWebApp.Application.LateLeague;

/// <summary>
/// Announces a Late League event once it has started: the events started and not ended that are not announced yet get a
/// post in the events channel (<see cref="DiscordOptions.EventsChannel"/>), queued on the outbox in the same commit that
/// marks them announced (<see cref="LateLeagueEvent.MarkAnnounced"/>), so each is announced once. With no channel set nothing is
/// queued, and they are marked all the same. An event that ended unannounced (the job was off) never is.
/// </summary>
public class LateLeagueEventAnnouncements
{
    private readonly IApplicationDbContext _context;
    private readonly IOutbox _outbox;
    private readonly IOptions<DiscordOptions> _options;
    private readonly TimeProvider _time;

    public LateLeagueEventAnnouncements(IApplicationDbContext context, IOutbox outbox, IOptions<DiscordOptions> options, TimeProvider? time = null)
    {
        _context = context;
        _outbox = outbox;
        _options = options;
        _time = time ?? TimeProvider.System;
    }

    /// <summary>Announces the events due; how many it marked.</summary>
    public async Task<int> AnnounceStartedAsync(CancellationToken ct = default)
    {
        var now = _time.GetUtcNow().UtcDateTime;
        var due = await _context.LateLeagueEvents
            .Where(e => e.AnnouncedAt == null && e.StartsAt <= now && e.EndsAt > now)
            .OrderBy(e => e.StartsAt).ThenBy(e => e.LateLeagueEventID)
            .ToListAsync(ct);
        if (due.Count == 0)
            return 0;
        var post = _options.Value.EventsChannel is not 0;
        foreach (var e in due)
        {
            if (post)
                await _outbox.EnqueueAsync(LateLeagueEventOutbox.Announce, new LateLeagueEventAnnouncePayload(e.LateLeagueEventID), $"lateleague.event:{e.LateLeagueEventID}", ct);
            e.MarkAnnounced(now);
        }
        await _context.SaveChangesAsync(ct);
        return due.Count;
    }
}
