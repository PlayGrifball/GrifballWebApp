using System.ComponentModel.DataAnnotations;
using System.Globalization;
using GrifballWebApp.Application.Historical;
using GrifballWebApp.Application.Queries;
using GrifballWebApp.Domain.Players;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Surprenant.Grunt.Core;
using GruntUser = Surprenant.Grunt.Models.User;

namespace GrifballWebApp.Infrastructure.HaloInfinite;

public class GamertagRefreshOptions
{
    /// <summary>Accounts asked about in one call. Halo counts calls, not accounts; it returned every one of 100.</summary>
    public int BatchSize { get; set; } = 50;
    /// <summary>At most this many calls a minute, spread evenly: Halo's profile limit is about 20, shared with every gamertag lookup.</summary>
    public int CallsPerMinute { get; set; } = 5;
    /// <summary>The least a full refresh waits after a 429 (going over locks the profile calls for some minutes).</summary>
    public TimeSpan ThrottledWait { get; set; } = TimeSpan.FromMinutes(5);
    /// <summary>A batch throttled this many times in a row ends the run, which fails.</summary>
    public int ThrottledAttempts { get; set; } = 5;
    /// <summary>This many batches failing in a row ends the run: Halo, or the gateway, is down.</summary>
    public int FailedBatchesInARow { get; set; } = 3;
}

/// <summary>What Halo said about one account's gamertag.</summary>
public class GamertagCheckDto
{
    public required long XboxUserID { get; set; }
    /// <summary>The gamertag stored before the check.</summary>
    public required string Was { get; set; }
    /// <summary>The gamertag it has now.</summary>
    public required string Now { get; set; }
    public bool Renamed { get; set; }
}

public class CheckGamertagRequest
{
    /// <summary>An XUID, or a gamertag (the one stored, a past one, or one the account has taken since).</summary>
    [Required]
    [MaxLength(50)]
    public string Account { get; set; } = "";
}

public class GamertagRefreshReport
{
    public int Checked { get; set; }
    public List<GamertagCheckDto> Renamed { get; } = [];
    public int FailedBatches { get; set; }
}

/// <summary>A refresh that couldn't ask Halo about everything; what it did learn is saved.</summary>
public class GamertagRefreshException(string message) : Exception(message);

/// <summary>
/// Asks Halo, by XUID and in batches, what gamertag stored Xbox accounts have now, and applies each change through
/// <see cref="XboxUser.Renamed"/>, so the old one goes into the account's gamertag history. Nothing else notices a rename
/// unless someone looks the new name up (<see cref="GetsertXboxUserService"/>).
/// </summary>
public class GamertagRefreshService
{
    public const string Throttled = "Halo is throttling profile lookups; try again in a few minutes.";
    public const string Unknown = "No stored Xbox account is, or was, that.";

    /// <summary>Digits this long are an XUID: no gamertag is.</summary>
    private const int XuidLength = 15;

    private readonly GrifballContext _context;
    private readonly IHaloInfiniteClient _halo;
    private readonly GamertagRefreshOptions _options;
    private readonly TimeProvider _time;

    public GamertagRefreshService(GrifballContext context, IHaloInfiniteClient halo, IOptions<GamertagRefreshOptions> options, TimeProvider time)
    {
        _context = context;
        _halo = halo;
        _options = options.Value;
        _time = time;
    }

    /// <summary>Waits between calls and after a 429; replaceable in tests.</summary>
    public Func<TimeSpan, CancellationToken, Task> Delay { get; set; } = (delay, ct) => Task.Delay(delay, ct);

    /// <summary>Every stored account, a batch at a time, each batch saved as it is answered. Throws
    /// <see cref="GamertagRefreshException"/> when some couldn't be asked about.</summary>
    public async Task<GamertagRefreshReport> RefreshAllAsync(CancellationToken ct = default)
    {
        var ids = await _context.XboxUsers.OrderBy(x => x.XboxUserID).Select(x => x.XboxUserID).ToListAsync(ct);
        var gap = TimeSpan.FromMinutes(1) / Math.Max(1, _options.CallsPerMinute);
        var report = new GamertagRefreshReport();
        var failedInARow = 0;
        var first = true;
        foreach (var batch in ids.Chunk(Math.Max(1, _options.BatchSize)))
        {
            if (!first)
                await Delay(gap, ct);
            first = false;
            if (await AskPatientlyAsync(batch, ct) is not { } users)
            {
                report.FailedBatches++;
                if (++failedInARow >= _options.FailedBatchesInARow)
                    break;
                continue;
            }
            failedInARow = 0;
            var checks = await ApplyAsync(users, ct);
            report.Checked += checks.Count;
            report.Renamed.AddRange(checks.Where(c => c.Renamed));
        }
        if (report.FailedBatches > 0)
            throw new GamertagRefreshException($"{report.FailedBatches} batches of gamertags couldn't be asked about; {report.Checked} accounts checked, {report.Renamed.Count} renamed");
        return report;
    }

    /// <summary>
    /// Checks what a sysadmin names, now: an XUID; a stored gamertag, current or past (every account that is or was it); else
    /// whoever holds the gamertag on Halo, when the app knows that account. Throws <see cref="GamertagClaimException"/> with
    /// the reason when it can't.
    /// </summary>
    public async Task<List<GamertagCheckDto>> CheckAsync(string account, CancellationToken ct = default)
    {
        var text = account.Trim();
        var ids = await StoredAsync(text, ct);
        if (ids.Count == 0)
            ids = await HeldOnHaloAsync(text, ct);
        var response = await _halo.Users(ids.Take(Math.Max(1, _options.BatchSize)).Select(Key));
        if (response?.Error is { Code: 429 })
            throw new GamertagClaimException(Throttled);
        if (response?.Result is not { } users)
            throw new GamertagClaimException("Halo couldn't be asked: " + HaloErrors.Describe(response?.Error?.Message));
        return await ApplyAsync(users, ct);
    }

    private static string Key(long xuid) => xuid.ToString(CultureInfo.InvariantCulture);

    private async Task<List<long>> StoredAsync(string text, CancellationToken ct)
    {
        if (text.Length >= XuidLength && long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var xuid))
            return await _context.XboxUsers.Where(x => x.XboxUserID == xuid).Select(x => x.XboxUserID).ToListAsync(ct);
        var normalized = XboxGamertagHistory.Normalize(text);
        var current = await _context.XboxUsers.Where(x => x.Gamertag == text).Select(x => x.XboxUserID).ToListAsync(ct);
        var past = await _context.XboxUsers.PastGamertags().Where(h => h.NormalizedGamertag == normalized).Select(h => h.XboxUserID).ToListAsync(ct);
        return current.Union(past).ToList();
    }

    private async Task<List<long>> HeldOnHaloAsync(string gamertag, CancellationToken ct)
    {
        if (!XboxUser.IsPossibleGamertag(gamertag))
            throw new GamertagClaimException(Unknown);
        var response = await _halo.UserByGamertag(gamertag);
        if (response?.Error is { Code: 429 })
            throw new GamertagClaimException(Throttled);
        if (long.TryParse(response?.Result?.xuid, NumberStyles.None, CultureInfo.InvariantCulture, out var xuid)
            && await _context.XboxUsers.AnyAsync(x => x.XboxUserID == xuid, ct))
            return [xuid];
        throw new GamertagClaimException(Unknown);
    }

    /// <summary>A batch's users, waiting out 429s; null when Halo couldn't answer it.</summary>
    private async Task<List<GruntUser>?> AskPatientlyAsync(long[] batch, CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            var response = await _halo.Users(batch.Select(Key));
            if (response?.Error is not { Code: 429 } throttled)
                return response?.Result;
            if (attempt >= _options.ThrottledAttempts)
                return null;
            var asked = throttled.RetryAfter ?? TimeSpan.Zero;
            await Delay(asked > _options.ThrottledWait ? asked : _options.ThrottledWait, ct);
        }
    }

    /// <summary>Stores what Halo gave: each account's gamertag when it differs, the old one into its history. Saves.</summary>
    private async Task<List<GamertagCheckDto>> ApplyAsync(List<GruntUser> users, CancellationToken ct)
    {
        var given = users.Where(u => !string.IsNullOrWhiteSpace(u.gamertag) && long.TryParse(u.xuid, out _))
            .GroupBy(u => long.Parse(u.xuid, CultureInfo.InvariantCulture))
            .ToDictionary(g => g.Key, g => g.First().gamertag);
        var ids = given.Keys.ToList();
        var accounts = await _context.XboxUsers.WithPastGamertags().Where(x => ids.Contains(x.XboxUserID)).OrderBy(x => x.XboxUserID).ToListAsync(ct);
        var now = _time.GetUtcNow().UtcDateTime;
        var checks = new List<GamertagCheckDto>();
        foreach (var account in accounts)
        {
            var gamertag = given[account.XboxUserID];
            var check = new GamertagCheckDto { XboxUserID = account.XboxUserID, Was = account.Gamertag, Now = gamertag, Renamed = account.Gamertag != gamertag };
            if (check.Renamed)
                account.Renamed(gamertag, now);
            checks.Add(check);
        }
        await _context.SaveChangesAsync(ct);
        _context.ChangeTracker.Clear();
        return checks;
    }
}
