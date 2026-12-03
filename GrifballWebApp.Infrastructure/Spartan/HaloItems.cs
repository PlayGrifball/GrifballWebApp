using GrifballWebApp.Domain.Players;
using GrifballWebApp.Infrastructure.HaloInfinite;
using GrifballWebApp.Infrastructure.Jobs;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Quartz;
using Surprenant.Grunt.Core;
using Surprenant.Grunt.Models;

namespace GrifballWebApp.Infrastructure.Spartan;

public sealed class HaloItemOptions
{
    public bool Enabled { get; set; } = true;
    /// <summary>Items one run reads: a definition and a picture each.</summary>
    public int ItemsPerRun { get; set; } = 60;
    public int ItemsPerMinute { get; set; } = 30;
    /// <summary>Halo's list of items is read again after this long, for the new ones.</summary>
    public TimeSpan ListAgainAfter { get; set; } = TimeSpan.FromDays(1);
    public TimeSpan RetryFailedAfter { get; set; } = TimeSpan.FromDays(1);
}

public sealed class HaloItemReport
{
    public int Listed { get; set; }
    public int Read { get; set; }
    public int Failed { get; set; }
    public int Due { get; set; }
    public bool Disabled { get; set; }
    public bool ListFailed { get; set; }
    public TimeSpan? ThrottledFor { get; set; }
}

/// <summary>What the item job remembers between runs: when it listed Halo's items, and how long Halo told it to wait.</summary>
public sealed class HaloItemState
{
    private readonly Lock _lock = new();
    private DateTimeOffset _listed;
    private DateTimeOffset _until;

    public bool ListDue(DateTimeOffset now, TimeSpan every)
    {
        lock (_lock)
            return now - _listed >= every;
    }

    public void WasListed(DateTimeOffset now)
    {
        lock (_lock)
            _listed = now;
    }

    public TimeSpan? Waiting(DateTimeOffset now)
    {
        lock (_lock)
            return _until > now ? _until - now : null;
    }

    public void Wait(DateTimeOffset now, TimeSpan wait)
    {
        lock (_lock)
            _until = now + wait;
    }
}

/// <summary>Keeps the names and pictures of Halo's customization items (<see cref="HaloItem"/>), a few a run: Halo's budget for them is small.</summary>
public sealed class HaloItemSource(GrifballContext context, IHaloInfiniteClient halo, IOptions<HaloItemOptions> options, TimeProvider time, HaloItemState state)
{
    private readonly HaloItemOptions _options = options.Value;

    /// <summary>Waits between two items (the throttle); replaceable in tests.</summary>
    public Func<TimeSpan, CancellationToken, Task> Delay { get; set; } = (delay, ct) => Task.Delay(delay, ct);

    public async Task<HaloItemReport> RunAsync(CancellationToken ct = default)
    {
        var report = new HaloItemReport();
        if (!_options.Enabled)
        {
            report.Disabled = true;
            return report;
        }
        if (state.Waiting(time.GetUtcNow()) is { } waiting)
        {
            report.ThrottledFor = waiting;
            return report;
        }
        if (state.ListDue(time.GetUtcNow(), _options.ListAgainAfter) && await TryListAsync(report, ct))
            return report;

        var retry = time.GetUtcNow().UtcDateTime - _options.RetryFailedAfter;
        var due = context.HaloItems.Where(i => i.CheckedAt == null || (i.Failed && i.CheckedAt < retry));
        report.Due = await due.CountAsync(ct);
        // Coatings first: without them the editor has only numbers to show
        var items = await due.OrderBy(i => i.Type == "ArmorCoating" || i.Type == "WeaponCoating" ? 0 : 1).ThenBy(i => i.Id)
            .Take(Math.Max(1, _options.ItemsPerRun)).ToListAsync(ct);
        var gap = TimeSpan.FromMinutes(1) / Math.Max(1, _options.ItemsPerMinute);
        var first = true;
        foreach (var item in items)
        {
            if (!first)
                await Delay(gap, ct);
            first = false;
            if (await ReadAsync(item, report, ct))
                break;
            await context.SaveChangesAsync(ct);
        }
        return report;
    }

    /// <summary>
    /// Lists Halo's items; true when Halo throttled the run. A list that cannot be read just now is asked for again next
    /// run, and this one goes on to the items already listed.
    /// </summary>
    private async Task<bool> TryListAsync(HaloItemReport report, CancellationToken ct)
    {
        try
        {
            return await ListAsync(report, ct);
        }
        catch (Exception e) when (!ct.IsCancellationRequested && Passing(e))
        {
            report.ListFailed = true;
            return false;
        }
    }

    /// <summary>Adds the items Halo lists that are not kept yet. True when Halo throttled the run.</summary>
    private async Task<bool> ListAsync(HaloItemReport report, CancellationToken ct)
    {
        var response = await halo.GameCmsGetCustomizationCatalog(string.Empty);
        if (Throttled(response.Error, report))
            return true;
        if (response.Result?.Items is not { } listed)
            throw new HttpRequestException("Halo gave no list of its items");
        var known = (await context.HaloItems.Select(i => i.Path).ToListAsync(ct)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var item in listed)
        {
            var path = item.ItemPath?.Trim().TrimStart('/');
            if (string.IsNullOrEmpty(path) || path.Length > HaloItem.MaxPathLength || !HaloItem.Types.Contains(item.ItemType, StringComparer.Ordinal) || !known.Add(path))
                continue;
            context.HaloItems.Add(HaloItem.Listed(path, item.ItemType));
            report.Listed++;
        }
        await context.SaveChangesAsync(ct);
        state.WasListed(time.GetUtcNow());
        return false;
    }

    /// <summary>One item's definition and picture. True when Halo throttled the run (nothing recorded for the item).</summary>
    private async Task<bool> ReadAsync(HaloItem item, HaloItemReport report, CancellationToken ct)
    {
        try
        {
            var response = await halo.GameCmsGetItem(item.Path, string.Empty);
            if (Throttled(response.Error, report))
                return true;
            if (response.Result is not { } definition)
                throw new HttpRequestException("Halo gave no definition");
            var common = definition.CommonData;
            byte[]? image = null;
            if (common?.DisplayPath?.Media?.MediaUrl?.Path is { Length: > 0 } imagePath)
            {
                var picture = await halo.GameCmsGetImage(imagePath);
                if (Throttled(picture.Error, report))
                    return true;
                // A picture Halo does not have is none; one it could not give just now leaves the item to be read again
                if (picture.Result is null && picture.Error is not { Code: 404 })
                    throw new HttpRequestException("Halo gave no picture");
                image = picture.Result;
            }
            var type = image is null ? null : XboxImageSource.SniffContentType(image);
            item.Read(common?.Title?.Value, definition.StyleId?.MIdentifier, image, type, time.GetUtcNow().UtcDateTime);
            report.Read++;
        }
        catch (Exception e) when (!ct.IsCancellationRequested && Passing(e))
        {
            item.ReadFailed(time.GetUtcNow().UtcDateTime);
            report.Failed++;
        }
        return false;
    }

    private static bool Passing(Exception e) => e is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException;

    private bool Throttled(HaloApiErrorContainer? error, HaloItemReport report)
    {
        if (error is not { Code: 429 })
            return false;
        var wait = error.RetryAfter is { } w && w > TimeSpan.Zero ? w : TimeSpan.FromMinutes(1);
        report.ThrottledFor = wait;
        state.Wait(time.GetUtcNow(), wait);
        return true;
    }
}

/// <summary>Reads the names and pictures of Halo's customization items for the Spartan editor (<see cref="HaloItemSource"/>), every five minutes.</summary>
[DisallowConcurrentExecution]
public sealed partial class HaloItemJob(HaloItemSource items, ILogger<HaloItemJob> logger) : IJob
{
    public static readonly JobKey Key = new("halo-items", RecurringJobs.Group);

    public static RecurringJob Definition => new()
    {
        Key = Key,
        Description = "Fetches and keeps the names and pictures of Halo Infinite's armor and coatings, for the Spartan editor",
        DefaultSchedule = (trigger, now) => trigger
            .StartAt(now + TimeSpan.FromMinutes(6))
            .WithSimpleSchedule(s => s.WithInterval(TimeSpan.FromMinutes(5)).RepeatForever().WithMisfireInstruction(SimpleTriggerMisfireInstruction.NowWithExistingCount)),
    };

    public async ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken = default)
    {
        var report = await items.RunAsync(cancellationToken);
        context.Result = Report(report, logger);
    }

    internal static JobRunReport Report(HaloItemReport report, ILogger logger)
    {
        if (report.ThrottledFor is { } wait)
            LogThrottled(logger, wait);
        var summary = report.Disabled ? "The Halo item job is turned off (HaloItems:Enabled)"
            : $"{report.Read} of {report.Due} items read, {report.Failed} failed, {report.Listed} new"
              + (report.ListFailed ? "; Halo's list could not be read" : "")
              + (report.ThrottledFor is { } w ? $"; Halo is throttling, stopped (wait {w})" : "");
        var result = report.Disabled || (report.Due == 0 && report.Listed == 0 && !report.ListFailed) ? JobRunReport.Skipped(summary)
            : (report.Failed > 0 || report.ListFailed) && report.Read == 0 ? JobRunReport.Failed(summary)
            : JobRunReport.Succeeded(summary);
        return result.With("listed", report.Listed).With("due", report.Due).With("read", report.Read).With("failed", report.Failed);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Halo item job: Halo is throttling, waiting {Wait}")]
    private static partial void LogThrottled(ILogger logger, TimeSpan wait);
}
