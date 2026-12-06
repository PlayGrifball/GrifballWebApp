using GrifballWebApp.Infrastructure.Jobs;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Quartz;

namespace GrifballWebApp.Infrastructure.HaloInfinite;

/// <summary>Asks Halo whether any stored Xbox account has been renamed (<see cref="GamertagRefreshService"/>); weekly, or by hand
/// from the Jobs page.</summary>
[DisallowConcurrentExecution]
public sealed partial class GamertagRefreshJob(GamertagRefreshService refresh, IOptions<GamertagRefreshOptions> options, ILogger<GamertagRefreshJob> logger) : IJob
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
        if (!options.Value.Enabled)
        {
            context.Result = "Off (GamertagRefresh:Enabled)";
            return;
        }
        var report = await refresh.RefreshAllAsync(cancellationToken);
        context.Result = $"{report.Checked} accounts checked, {report.Renamed.Count} renamed, {report.Missing} with no gamertag given";
        if (report.Broken > 0 || report.Recovered > 0)
            context.Result += $", {report.Broken} broken (Halo returns an error for them alone), {report.Recovered} no longer broken";
        foreach (var renamed in report.Renamed)
            LogRenamed(logger, renamed.XboxUserID, renamed.Was, renamed.Now);
        LogRefreshed(logger, report.Checked, report.Renamed.Count, report.Broken, report.Recovered);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Xbox account {XboxUserID} was {Was}, is now {Now}")]
    private static partial void LogRenamed(ILogger logger, long xboxUserID, string was, string now);

    [LoggerMessage(Level = LogLevel.Information, Message = "Gamertag refresh: {Checked} accounts checked, {Renamed} renamed, {Broken} broken, {Recovered} no longer broken")]
    private static partial void LogRefreshed(ILogger logger, int @checked, int renamed, int broken, int recovered);
}
