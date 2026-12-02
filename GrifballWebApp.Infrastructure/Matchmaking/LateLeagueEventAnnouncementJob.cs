using GrifballWebApp.Application.LateLeague;
using GrifballWebApp.Infrastructure.Jobs;
using Quartz;

namespace GrifballWebApp.Infrastructure.Matchmaking;

/// <summary>
/// Announces the Late League events that have started (<see cref="LateLeagueEventAnnouncements.AnnounceStartedAsync"/>),
/// every minute by default. Discord only: off (no trigger) while Discord is.
/// </summary>
public sealed class LateLeagueEventAnnouncementJob : IJob
{
    public static readonly JobKey Key = new("late-league-event-announcements", RecurringJobs.Group);

    public static RecurringJob Definition(bool enabled) => new()
    {
        Key = Key,
        Description = "Announces Late League events that have started in the Discord events channel",
        Enabled = enabled,
        // Ticks missed while no worker was up are skipped: the next one announces what is due
        DefaultSchedule = (trigger, now) => trigger
            .StartAt(now)
            .WithSimpleSchedule(s => s.WithInterval(TimeSpan.FromMinutes(1)).RepeatForever().WithMisfireInstruction(SimpleTriggerMisfireInstruction.NextWithRemainingCount)),
    };

    private readonly LateLeagueEventAnnouncements _announcements;

    public LateLeagueEventAnnouncementJob(LateLeagueEventAnnouncements announcements)
    {
        _announcements = announcements;
    }

    public async ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken = default)
        => await _announcements.AnnounceStartedAsync(cancellationToken);
}
