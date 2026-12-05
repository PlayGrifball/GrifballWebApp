using GrifballWebApp.Infrastructure.Jobs;
using Microsoft.Extensions.Logging;
using Quartz;

namespace GrifballWebApp.Infrastructure.HaloInfinite;

/// <summary>Asks Halo whether any stored Xbox account has been renamed (<see cref="GamertagRefreshService"/>); weekly, or by hand
/// from the Jobs page.</summary>
[DisallowConcurrentExecution]
public sealed partial class GamertagRefreshJob(GamertagRefreshService refresh, ILogger<GamertagRefreshJob> logger) : IJob
{
    public static readonly JobKey Key = new("gamertag-refresh", RecurringJobs.Group);

    public static RecurringJob Definition => new()
    {
        Key = Key,
        Description = "Asks Halo for every Xbox account's gamertag, and keeps the old one of each renamed",
        DefaultSchedule = (trigger, now) => trigger
            .StartAt(now + TimeSpan.FromMinutes(30))
            .WithSimpleSchedule(s => s.WithInterval(TimeSpan.FromDays(7)).RepeatForever().WithMisfireInstruction(SimpleTriggerMisfireInstruction.NowWithExistingCount)),
    };

    public async ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken = default)
    {
        var report = await refresh.RefreshAllAsync(cancellationToken);
        foreach (var renamed in report.Renamed)
            LogRenamed(logger, renamed.XboxUserID, renamed.Was, renamed.Now);
        LogRefreshed(logger, report.Checked, report.Renamed.Count);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Xbox account {XboxUserID} was {Was}, is now {Now}")]
    private static partial void LogRenamed(ILogger logger, long xboxUserID, string was, string now);

    [LoggerMessage(Level = LogLevel.Information, Message = "Gamertag refresh: {Checked} accounts checked, {Renamed} renamed")]
    private static partial void LogRefreshed(ILogger logger, int @checked, int renamed);
}
