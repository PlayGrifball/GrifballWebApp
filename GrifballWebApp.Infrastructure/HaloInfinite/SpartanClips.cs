using System.Data.Common;
using System.Security.Cryptography;
using GrifballWebApp.Application.Jobs;
using GrifballWebApp.Application.MatchDetails;
using GrifballWebApp.Domain.Halo;
using GrifballWebApp.Infrastructure.Jobs;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Quartz;

namespace GrifballWebApp.Infrastructure.HaloInfinite;

public class SpartanClipsOptions
{
    /// <summary>Whether the clips job asks the render service for anything.</summary>
    public bool Enabled { get; set; } = true;
    /// <summary>How often a kept file is asked about again (a newer file may have been made).</summary>
    public TimeSpan RefreshEvery { get; set; } = TimeSpan.FromDays(1);
    /// <summary>How long the render service is left alone after it said it is still making a file, when it does not say.</summary>
    public TimeSpan NotReadyRetryAfter { get; set; } = TimeSpan.FromMinutes(1);
    /// <summary>A class the render service refused (or a refresh it refused) is asked for again after this long.</summary>
    public TimeSpan RetryFailedAfter { get; set; } = TimeSpan.FromHours(1);
}

/// <summary>What a run of the clips job did.</summary>
public sealed class SpartanClipsReport
{
    public bool Disabled { get; set; }
    /// <summary>Weapon classes the render service was asked about.</summary>
    public int Asked { get; set; }
    /// <summary>Files kept (new, newer, or fetched again by a newer version of the app).</summary>
    public int Kept { get; set; }
    /// <summary>Kept files found to be the render service's current ones.</summary>
    public int Unchanged { get; set; }
    /// <summary>Classes the render service is still making the clips of.</summary>
    public int NotReady { get; set; }
    public int Refused { get; set; }
    /// <summary>Set when the render service did not answer: the run stopped there, and what is kept is served as it is.</summary>
    public bool Unreachable { get; set; }
}

/// <summary>
/// Keeps the game's Spartan clips of every weapon class in the database (<see cref="SpartanClips"/>), as the courts' models
/// are, so that the site serves them when the render service is down or building. A class with no file (or a failed one that
/// is due, or a file fetched by an older <see cref="Version"/>) is asked for; a render service still building it answers 503,
/// and is asked again at its Retry-After. A kept file is asked about again every <see cref="SpartanClipsOptions.RefreshEvery"/>
/// with its ETag: a newer file is kept, and a render service that does not answer leaves the kept one served.
/// </summary>
public sealed class SpartanClipsSource(
    GrifballContext context,
    ISpartanAnimations animations,
    IOptions<SpartanClipsOptions> options,
    TimeProvider time,
    ILogger<SpartanClipsSource> logger)
{
    /// <summary>
    /// The version of the app's way of fetching clips. Raise it to have every kept file fetched again (a render service that
    /// now makes better clips), each served as it is until its new one is kept.
    /// </summary>
    public const int Version = 1;

    /// <summary>The shortest and longest the render service is left alone when it says how long it is still building.</summary>
    private static readonly TimeSpan LeastNotReady = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan MostNotReady = TimeSpan.FromMinutes(10);

    private readonly SpartanClipsOptions _options = options.Value;

    public async Task<SpartanClipsReport> RunAsync(CancellationToken ct = default)
    {
        var report = new SpartanClipsReport();
        if (!_options.Enabled)
        {
            report.Disabled = true;
            return report;
        }
        foreach (var weaponClass in SpartanClips.WeaponClasses)
        {
            ct.ThrowIfCancellationRequested();
            // One class at a time: its file is megabytes, not held (nor its row tracked) for the rest of the run
            var clips = await context.SpartanClips.SingleOrDefaultAsync(c => c.WeaponClass == weaponClass, ct);
            if (clips is not null && !clips.IsDue(Now(), Version, _options.RefreshEvery))
                continue;
            report.Asked++;
            // A kept file is only asked about; the render service answers "not modified" without sending it
            var answer = await animations.FetchAsync(weaponClass, clips is { } had && !had.NeedsWholeFile(Version) ? had.RendererETag : null, ct);
            if (answer.Outcome == SpartanAnimationsOutcome.Unreachable)
            {
                // Not asked again for the other classes: they would not answer either. A kept file is served as it is
                report.Unreachable = true;
                logger.LogWarning("The render service did not answer for the {WeaponClass} clips; what is kept keeps being served", weaponClass);
                break;
            }
            if (clips is null)
                context.SpartanClips.Add(clips = SpartanClips.Ask(weaponClass));
            await ApplyAsync(report, clips, answer, ct);
            context.ChangeTracker.Clear();
        }
        return report;
    }

    private DateTime Now() => time.GetUtcNow().UtcDateTime;

    private async Task ApplyAsync(SpartanClipsReport report, SpartanClips clips, SpartanAnimationsAnswer answer, CancellationToken ct)
    {
        var now = Now();
        switch (answer.Outcome)
        {
            case SpartanAnimationsOutcome.File:
                await KeepAsync(report, clips, answer, now, ct);
                return;
            case SpartanAnimationsOutcome.NotModified:
                clips.Confirm(now);
                report.Unchanged++;
                break;
            case SpartanAnimationsOutcome.NotReady:
                var wait = answer.RetryAfter ?? _options.NotReadyRetryAfter;
                clips.NotReady(now + (wait < LeastNotReady ? LeastNotReady : wait > MostNotReady ? MostNotReady : wait));
                report.NotReady++;
                break;
            default:
                clips.Fail(answer.Error ?? "the render service gave no clips", now + _options.RetryFailedAfter);
                report.Refused++;
                logger.LogWarning("The {WeaponClass} clips were refused: {Error}", clips.WeaponClass, answer.Error);
                break;
        }
        await context.SaveChangesAsync(ct);
    }

    /// <summary>
    /// A file from the render service, kept: in place of the one there is (the clips were read without it), the old file's row
    /// deleted and the new one saved together so a reader gets one or the other. A file the same as the kept one is a check.
    /// </summary>
    private async Task KeepAsync(SpartanClipsReport report, SpartanClips clips, SpartanAnimationsAnswer answer, DateTime now, CancellationToken ct)
    {
        var hash = Convert.ToHexStringLower(SHA256.HashData(answer.Bytes!))[..32];
        if (clips.State == SpartanClipsState.Done && clips.Version == Version && clips.ContentHash == hash)
        {
            clips.Confirm(now);
            report.Unchanged++;
            await context.SaveChangesAsync(ct);
            return;
        }
        await using var transaction = await context.Database.BeginTransactionAsync(ct);
        await context.Set<SpartanClipsFile>().Where(f => f.WeaponClass == clips.WeaponClass).ExecuteDeleteAsync(ct);
        clips.Finish(now, Version, answer.Bytes!, hash, answer.ETag);
        await context.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        report.Kept++;
    }
}

/// <summary>
/// Keeps the game's Spartan clips from the render service (<see cref="SpartanClipsSource.RunAsync"/>): every minute a run asks
/// for the weapon classes with none kept, or whose kept file is due to be asked about. When every file is kept and checked
/// lately, a run is one query.
/// </summary>
[DisallowConcurrentExecution]
public sealed class SpartanClipsJob(SpartanClipsSource clips) : IJob
{
    public static readonly JobKey Key = new("spartan-clips", RecurringJobs.Group);

    public static RecurringJob Definition => new()
    {
        Key = Key,
        Description = "Keeps the game's own Spartan clips (one file a weapon class) from the Spartan render service in the database, so the theater view gets them when the render service is down or building, and checks daily for newer ones",
        DefaultSchedule = (trigger, now) => trigger
            .StartAt(now + TimeSpan.FromMinutes(1))
            .WithSimpleSchedule(s => s.WithInterval(TimeSpan.FromMinutes(1)).RepeatForever().WithMisfireInstruction(SimpleTriggerMisfireInstruction.NowWithExistingCount)),
    };

    public async ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken = default)
        => context.Result = Report(await clips.RunAsync(cancellationToken));

    internal static JobRunReport Report(SpartanClipsReport report)
    {
        var summary = report.Disabled ? "The clips job is turned off (SpartanClips:Enabled)"
            : report.Asked == 0 ? "Every weapon class's clips are kept and checked lately"
            : $"{report.Kept} files kept, {report.Unchanged} unchanged, {report.NotReady} not ready at the render service, {report.Refused} refused"
                + (report.Unreachable ? "; the render service did not answer" : "");
        var result = report.Disabled || report.Asked == 0 ? JobRunReport.Skipped(summary)
            : report.Kept + report.Unchanged + report.NotReady == 0 ? JobRunReport.Failed(summary)
            : JobRunReport.Succeeded(summary);
        return result.With("asked", report.Asked).With("kept", report.Kept).With("unchanged", report.Unchanged)
            .With("notReady", report.NotReady).With("refused", report.Refused);
    }
}

/// <summary>The Spartan clips read straight from the database as they are sent: a file is over a megabyte.</summary>
public sealed class SpartanClipFiles(GrifballContext context) : ISpartanClipFiles
{
    public Task<string?> VersionAsync(string weaponClass, CancellationToken ct)
        => context.SpartanClips.AsNoTracking().Where(c => c.WeaponClass == weaponClass && c.State == SpartanClipsState.Done)
            .Select(c => (string?)c.ContentHash).FirstOrDefaultAsync(ct);

    public Task<CourtModelContent?> OpenAsync(string weaponClass, CancellationToken ct)
        => BlobStreams.OpenAsync(context, context.SpartanClips
            .Where(c => c.WeaponClass == weaponClass && c.State == SpartanClipsState.Done && c.File != null)
            .Select(c => c.File!.Content), ct);
}

/// <summary>
/// Runs the clips job now when a visitor finds no clips kept at all (the first visit of a new environment), so that visit
/// does not wait for the next minute's run. At most one request a <see cref="Gap"/> across the pod's visitors.
/// </summary>
public sealed class SpartanClipsNudge(IServiceScopeFactory scopes, TimeProvider time, ILogger<SpartanClipsNudge> logger) : ISpartanClipsNudge
{
    public static readonly TimeSpan Gap = TimeSpan.FromSeconds(30);

    private long _last;

    public async Task NudgeAsync(CancellationToken ct)
    {
        var now = time.GetUtcNow().UtcTicks;
        var last = Interlocked.Read(ref _last);
        if ((last != 0 && now - last < Gap.Ticks) || Interlocked.CompareExchange(ref _last, now, last) != last)
            return;
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<IJobControl>().RunNow(SpartanClipsJob.Key.Group, SpartanClipsJob.Key.Name, null, ct);
        }
        catch (Exception e) when (e is SchedulerException or DbException or InvalidOperationException)
        {
            // The visitor is told to come back either way, and the job runs on its schedule
            logger.LogWarning("Could not ask for a run of the clips job: {Error}", e.GetType().Name);
        }
    }
}
