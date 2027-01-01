using GrifballWebApp.Application.Seasons;
using GrifballWebApp.Infrastructure.Jobs;
using Quartz;

namespace GrifballWebApp.Infrastructure.Events;

/// <summary>
/// Closes the award voting whose closing time has passed and counts it (<see cref="SeasonAwardVotingService.CloseDueAsync"/>): the winners
/// become drafts for staff to publish. Every minute by default.
/// </summary>
public sealed class AwardVotingJob : IJob
{
    public static readonly JobKey Key = new("award-voting", RecurringJobs.Group);

    public static RecurringJob Definition { get; } = new()
    {
        Key = Key,
        Description = "Closes the award voting whose closing time has passed, and counts it",
        // Ticks missed while no worker was up are skipped: the next one closes what is due
        DefaultSchedule = (trigger, now) => trigger
            .StartAt(now)
            .WithSimpleSchedule(s => s.WithInterval(TimeSpan.FromMinutes(1)).RepeatForever().WithMisfireInstruction(SimpleTriggerMisfireInstruction.NextWithRemainingCount)),
    };

    private readonly SeasonAwardVotingService _voting;
    private readonly RepeatedFailures _failures;

    public AwardVotingJob(SeasonAwardVotingService voting, RepeatedFailures failures)
    {
        _voting = voting;
        _failures = failures;
    }

    public ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken = default)
    {
        // Every minute: not traced
        JobTracing.DontRecordThisRun();
        return _failures.RunAsync(context, ct => _voting.CloseDueAsync(ct), cancellationToken);
    }
}
