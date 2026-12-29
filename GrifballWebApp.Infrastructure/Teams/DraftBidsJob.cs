using GrifballWebApp.Application.Draft;
using GrifballWebApp.Infrastructure.Jobs;
using Quartz;

namespace GrifballWebApp.Infrastructure.Teams;

/// <summary>
/// Sells the players of bid drafts whose highest bid has stood its time (<see cref="BidDraftService.SellDueAsync"/>), every 5
/// seconds by default. A bid after its time is refused at once, whenever this runs.
/// </summary>
public sealed class DraftBidsJob : IJob
{
    public static readonly JobKey Key = new("draft-bids", RecurringJobs.Group);

    public static readonly RecurringJob Definition = new()
    {
        Key = Key,
        Description = "Gives each player of a bid draft to the team whose bid stood its time",
        // Ticks missed while no worker was up are skipped: the next one sells what is due
        DefaultSchedule = (trigger, now) => trigger
            .StartAt(now)
            .WithSimpleSchedule(s => s.WithInterval(TimeSpan.FromSeconds(5)).RepeatForever().WithMisfireInstruction(SimpleTriggerMisfireInstruction.NextWithRemainingCount)),
    };

    private readonly BidDraftService _bids;
    private readonly RepeatedFailures _failures;

    public DraftBidsJob(BidDraftService bids, RepeatedFailures failures)
    {
        _bids = bids;
        _failures = failures;
    }

    public ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken = default)
    {
        // Every 5 seconds: not traced
        JobTracing.DontRecordThisRun();
        return _failures.RunAsync(context, ct => _bids.SellDueAsync(ct), cancellationToken);
    }
}
