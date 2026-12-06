            else if (answer.ServerError || answer.Refused)
            {
                // Asked again next month, not next week; a refusal is no error of Halo's, so it is not counted as one
                await StampAsync([(xuid, Outcome.Broken)], _time.GetUtcNow().UtcDateTime, ct);
                if (answer.ServerError)
                    run.Report.Broken++;
            }
            else
                break; // throttled, unreachable, or about who asks (401, 403): nothing more to ask nowusing System.ComponentModel.DataAnnotations;
using System.Globalization;
using GrifballWebApp.Application.Historical;
using GrifballWebApp.Application.Queries;
using GrifballWebApp.Domain.Players;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Surprenant.Grunt.Core;
using GruntUser = Surprenant.Grunt.Models.User;

namespace GrifballWebApp.Infrastructure.HaloInfinite;

public class GamertagRefreshOptions
{
    /// <summary>Off, the job asks Halo nothing (a sysadmin's check of one account still does).</summary>
    public bool Enabled { get; set; } = true;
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
    /// <summary>An account Halo returns a server error for alone is left out of the regular batches and asked again, alone, once its last check is this old.</summary>
    public TimeSpan HaloErrorsRecheckAfter { get; set; } = TimeSpan.FromDays(30);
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
    /// <summary>Accounts asked about that Halo gave no gamertag for.</summary>
    public int Missing { get; set; }
    public List<GamertagCheckDto> Renamed { get; } = [];
    /// <summary>Accounts Halo returned a server error for when asked about alone (a broken account is marked, and no failed batch).</summary>
    public int Broken { get; set; }
    /// <summary>Accounts with a server error before that Halo answered for this time.</summary>
    public int Recovered { get; set; }
    public int FailedBatches { get; set; }
    /// <summary>Why the first batch that failed did (no account named): for the failed run to say.</summary>
    public string? FirstFailure { get; set; }
}

/// <summary>A refresh that couldn't ask Halo about everything; what it did learn is saved.</summary>
public class GamertagRefreshException(string message) : Exception(message);

/// <summary>
/// Asks Halo, by XUID and in batches, what gamertag stored Xbox accounts have now, and applies each change through
/// <see cref="XboxUser.Renamed"/>, so the old one goes into the account's gamertag history. Nothing else notices a rename
/// unless someone looks the new name up (<see cref="GetsertXboxUserService"/>).
/// </summary>
public partial class GamertagRefreshService
{
    public const string Throttled = "Halo is throttling profile lookups; try again in a few minutes.";
    public const string Unknown = "No stored Xbox account is, or was, that.";
    public const string NoGamertag = "Halo gave no gamertag for that account.";
    public const string NoLongerResolvesOnHalo = "Halo says that account no longer resolves: it gave no gamertag (Unknown), and the gamertag stored is kept.";
    public const string HaloReturnsAnError = "Halo returns an error for that account: it is asked about alone, and again about once a month.";
    private const string CouldNotAsk = "Halo couldn't be asked: ";

    /// <summary>Digits this long are an XUID: no gamertag is.</summary>
    private const int XuidLength = 15;

    private readonly GrifballContext _context;
    private readonly IHaloInfiniteClient _halo;
    private readonly GamertagRefreshOptions _options;
    private readonly TimeProvider _time;
    private readonly ILogger<GamertagRefreshService> _log;

    public GamertagRefreshService(GrifballContext context, IHaloInfiniteClient halo, IOptions<GamertagRefreshOptions> options, TimeProvider time, ILogger<GamertagRefreshService>? log = null)
    {
        _context = context;
        _halo = halo;
        _options = options.Value;
        _time = time;
        _log = log ?? NullLogger<GamertagRefreshService>.Instance;
    }

    /// <summary>Waits between calls and after a 429; replaceable in tests.</summary>
    public Func<TimeSpan, CancellationToken, Task> Delay { get; set; } = (delay, ct) => Task.Delay(delay, ct);

    /// <summary>Called after the check stamps are read and before they are saved; replaceable in tests, to be another writer's.</summary>
    public Func<CancellationToken, Task> BeforeSavingStamps { get; set; } = _ => Task.CompletedTask;

    /// <summary>Every stored account, in an order of its own each run (a run cut short doesn't always leave the same ones), a batch at a time, each batch saved as it is answered. Throws
    /// <see cref="GamertagRefreshException"/> when some couldn't be asked about.</summary>
    public async Task<GamertagRefreshReport> RefreshAllAsync(CancellationToken ct = default)
    {
        // Xbox's own XUIDs only: a preview's made-up players have negative ones. An account Halo returns a server error for alone
        // is left out, so it never ruins a batch again: it is asked again, alone, below.
        var broken = _context.XboxUserGamertagChecks.Where(c => c.HaloErrors).Select(c => c.XboxUserID);
        var ids = await _context.XboxUsers.Where(x => x.XboxUserID > 0 && !broken.Contains(x.XboxUserID)).Select(x => x.XboxUserID).ToArrayAsync(ct);
        Random.Shared.Shuffle(ids); // NOSONAR(S2245): an order to work through, nothing secret
        var run = new Run(new GamertagRefreshReport());
        var report = run.Report;
        var gaveUp = await AskInBatchesAsync(ids, run, ct);
        // Halo is down or throttling when the run gave up: the re-asks wait for the next one
        if (!gaveUp)
        {
            await AskBrokenAgainAsync(run, ct);
            await ProveAsync(run, ct);
        }
        DiscardUnproven(run);
        if (report.Broken > 0)
            LogBrokenAccounts(report.Broken);
        if (report.FailedBatches > 0)
            throw new GamertagRefreshException($"{report.FailedBatches} batches of gamertags couldn't be asked about; {report.Checked} accounts checked, {report.Renamed.Count} renamed. First failure: {report.FirstFailure}");
        return report;
    }

    /// <summary>Asks about the accounts a batch at a time, a call each turn; true when the run gave up (too many batches in a row
    /// failed or unproven): Halo is down or throttling.</summary>
    private async Task<bool> AskInBatchesAsync(long[] ids, Run run, CancellationToken ct)
    {
        var failedInARow = 0;
        foreach (var batch in ids.Chunk(Math.Max(1, _options.BatchSize)))
        {
            if (run.Asked)
                await Delay(Gap, ct);
            run.Outage = false;
            var done = await TryBatchAsync(batch, run, ct);
            // A batch whose broken accounts are not proven yet (nothing has answered since their errors) counts toward the
            // failures in a row, not as a failed batch: the next answer proves them
            if (done && run.Candidates.Count == 0)
            {
                failedInARow = 0;
                continue;
            }
            if (!done)
                run.Report.FailedBatches++;
            if (++failedInARow >= _options.FailedBatchesInARow)
                return true;
        }
        return false;
    }

    /// <summary>The accounts Halo returns a server error for, asked about again alone once their last check is old enough. A real
    /// answer clears their flags (and renames as usual); another server error moves the check time only; a throttle or an
    /// outage changes nothing and ends the re-asks.</summary>
    private async Task AskBrokenAgainAsync(Run run, CancellationToken ct)
    {
        var cutoff = _time.GetUtcNow().UtcDateTime - _options.HaloErrorsRecheckAfter;
        var due = await _context.XboxUserGamertagChecks.Where(c => c.HaloErrors && c.CheckedAt <= cutoff && c.XboxUserID > 0)
            .OrderBy(c => c.CheckedAt).Select(c => c.XboxUserID).ToArrayAsync(ct);
        foreach (var xuid in due)
        {
            if (run.Asked)
                await Delay(Gap, ct);
            var answer = await AskPatientlyAsync([xuid], run, ct);
            if (answer.Users is not null)
            {
                if (await ApplyBatchAsync([xuid], answer.Users, run, ct) && answer.Users.Any(u => u.xuid == Key(xuid)))
                    run.Report.Recovered++;
            }
            else if (answer.ServerError)
            {
                await StampAsync([(xuid, Outcome.Broken)], _time.GetUtcNow().UtcDateTime, ct);
                run.Report.Broken++;
            }
            else if (answer.Wait is not null || answer.Unreachable)
                break;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Gamertag refresh: Halo returns a server error for {Count} accounts asked about alone; they are left out of the regular batches")]
    private partial void LogBrokenAccounts(int count);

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
        ids = ids.Take(Math.Max(1, _options.BatchSize)).ToList();
        // An account Halo returns a server error for is asked about alone, whatever else the name found: it would fail the others'
        var broken = await _context.XboxUserGamertagChecks.Where(c => c.HaloErrors && ids.Contains(c.XboxUserID)).Select(c => c.XboxUserID).ToListAsync(ct);
        var tally = new CheckTally();
        var rest = ids.Except(broken).ToArray();
        var groups = broken.Select(b => new[] { b }).ToList();
        if (rest.Length > 0)
            groups.Insert(0, rest);
        foreach (var asking in groups)
        {
            if (tally.Asked)
                await Delay(Gap, ct);
            tally.Asked = true;
            await CheckGroupAsync(asking, broken.Contains(asking[0]), tally, ct);
        }
        if (tally.Checks.Count > 0)
            return tally.Checks;
        throw new GamertagClaimException(tally.StillBroken ? HaloReturnsAnError : tally.Unresolved > 0 ? NoLongerResolvesOnHalo : NoGamertag);
    }

    private sealed class CheckTally
    {
        public List<GamertagCheckDto> Checks { get; } = [];
        public int Unresolved { get; set; }
        public bool StillBroken { get; set; }
        public bool Asked { get; set; }
    }

    /// <summary>One call of a check: a batch of accounts, or one with HaloErrors asked alone (a server error for it again only moves
    /// its check time).</summary>
    private async Task CheckGroupAsync(long[] asking, bool isBroken, CheckTally tally, CancellationToken ct)
    {
        var answer = await AskAsync(asking, ct);
        if (isBroken && answer.ServerError)
        {
            await StampAsync([(asking[0], Outcome.Broken)], _time.GetUtcNow().UtcDateTime, ct);
            tally.StillBroken = true;
            return;
        }
        if (answer.Wait is not null)
            throw new GamertagClaimException(Throttled);
        if (answer.Users is null)
            throw new GamertagClaimException(CouldNotAsk + answer.Why);
        var applied = await ApplyAsync(answer.Users, ct);
        tally.Checks.AddRange(applied.Checks);
        tally.Unresolved += applied.Unresolved;
    }

    private TimeSpan Gap => TimeSpan.FromMinutes(1) / Math.Max(1, _options.CallsPerMinute);

    private static string Key(long xuid) => xuid.ToString(CultureInfo.InvariantCulture);

    private async Task<List<long>> StoredAsync(string text, CancellationToken ct)
    {
        if (text.Length >= XuidLength && long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var xuid))
            return await _context.XboxUsers.Where(x => x.XboxUserID == xuid).Select(x => x.XboxUserID).ToListAsync(ct);
        var normalized = XboxGamertagHistory.Normalize(text);
        var current = await _context.XboxUsers.Where(x => x.Gamertag == text).UnlessAnotherHoldsTheGamertag(_context).Select(x => x.XboxUserID).ToListAsync(ct);
        var past = await _context.XboxUsers.PastGamertags().Where(h => h.NormalizedGamertag == normalized).Select(h => h.XboxUserID).ToListAsync(ct);
        return current.Union(past).ToList();
    }

    private async Task<List<long>> HeldOnHaloAsync(string gamertag, CancellationToken ct)
    {
        if (!XboxUser.IsPossibleGamertag(gamertag))
            throw new GamertagClaimException(Unknown);
        Surprenant.Grunt.Models.HaloApiResultContainer<GruntUser, Surprenant.Grunt.Models.HaloApiErrorContainer>? response;
        try
        {
            response = await _halo.UserByGamertag(gamertag);
        }
        catch (Exception e) when (IsUnreachable(e, ct))
        {
            throw new GamertagClaimException(CouldNotAsk + e.Message);
        }
        if (response?.Error is { Code: 429 })
            throw new GamertagClaimException(Throttled);
        // Anything but an answer about the gamertag (success, or Halo's 404) says nothing about whose it is
        if (response?.Result is null && response?.Error is { Code: not 404 and not (>= 200 and < 300) } failed)
            throw new GamertagClaimException(CouldNotAsk + HaloErrors.Describe(failed.Message));
        if (long.TryParse(response?.Result?.xuid, NumberStyles.None, CultureInfo.InvariantCulture, out var xuid)
            && await _context.XboxUsers.AnyAsync(x => x.XboxUserID == xuid, ct))
            return [xuid];
        throw new GamertagClaimException(Unknown);
    }

    /// <summary>What one run knows: its report, whether it has asked Halo anything yet (so the next call waits its turn), and the
    /// accounts Halo may be failing for alone, which only a later answer proves.</summary>
    private sealed class Run(GamertagRefreshReport report)
    {
        public GamertagRefreshReport Report { get; } = report;
        public bool Asked { get; set; }
        /// <summary>Accounts that got a server error twice alone: marked broken once a later call (of any account) is answered.</summary>
        public List<long> Candidates { get; } = [];
        public string? CandidateWhy { get; set; }
        /// <summary>An account Halo answered for in this run, asked again when nothing else is left to prove the candidates.</summary>
        public long? ProofXuid { get; set; }
        /// <summary>The batch in hand looks like an outage: its remaining asks are given up.</summary>
        public bool Outage { get; set; }
    }

    /// <summary>Levels of a split in a row whose two halves both failed, after which the batch is taken for an outage: one such
    /// level may be two broken accounts in different halves, the next is Halo down. Bounds the calls an outage costs.</summary>
    private const int OutageLevels = 2;

    /// <summary>Asks about a batch and stores the answer; false when Halo couldn't be asked. A batch Halo refuses (a 4xx), or
    /// answers with a server error (a 5xx, or no answer from an unreachable gateway), is asked again in halves, so one account
    /// Halo won't answer for costs only itself.</summary>
    private async Task<bool> TryBatchAsync(long[] batch, Run run, CancellationToken ct)
        => await ResolveAsync(batch, await AskPatientlyAsync(batch, run, ct), run, 0, ct);

    private async Task<bool> ResolveAsync(long[] batch, Answer answer, Run run, int bothFailed, CancellationToken ct)
    {
        if (answer.Users is { } users)
            return await ApplyBatchAsync(batch, users, run, ct);
        if (batch.Length == 1)
            return await ResolveOneAsync(batch, answer, run, ct);
        if (!answer.Splittable)
            return Failed(batch, run.Report, answer.Why);
        var half = batch.Length / 2;
        long[][] halves = [batch[..half], batch[half..]];
        var answers = new Answer[2];
        var done = true;
        for (var i = 0; i < halves.Length; i++)
        {
            await Delay(Gap, ct);
            answers[i] = await AskPatientlyAsync(halves[i], run, ct);
            if (answers[i].Users is { } halfUsers)
                done &= await ApplyBatchAsync(halves[i], halfUsers, run, ct);
        }
        // Halo answering for either half says it is up, and the other half has an account it fails for; both failing again and
        // again says it is not
        var levels = answers.All(a => a.Failing) ? bothFailed + 1 : 0;
        if (levels >= OutageLevels)
        {
            run.Outage = true;
            return Failed(batch, run.Report, answers[0].Why);
        }
        for (var i = 0; i < halves.Length && !run.Outage; i++)
        {
            if (answers[i].Users is null)
                done &= await ResolveAsync(halves[i], answers[i], run, levels, ct);
        }
        return done && !run.Outage;
    }

    /// <summary>One account that Halo didn't give an answer for. A 4xx is its own refusal (no gamertag given). A server error twice
    /// in a row (a repeat, not a throttle) makes it a candidate for broken: marked once a later call is answered, which says Halo
    /// is up and fails for this account alone; an outage answers nothing, and nothing is marked.</summary>
    private async Task<bool> ResolveOneAsync(long[] batch, Answer answer, Run run, CancellationToken ct)
    {
        if (answer.Refused)
        {
            run.Report.Missing++;
            return true;
        }
        if (!answer.ServerError)
            return Failed(batch, run.Report, answer.Why);
        await Delay(Gap, ct);
        var again = await AskPatientlyAsync(batch, run, ct);
        if (again.Users is { } users)
            return await ApplyBatchAsync(batch, users, run, ct);
        if (again.Refused)
        {
            run.Report.Missing++;
            return true;
        }
        if (!again.ServerError)
            return Failed(batch, run.Report, again.Why);
        if (!run.Candidates.Contains(batch[0]))
            run.Candidates.Add(batch[0]);
        run.CandidateWhy ??= again.Why;
        return true;
    }

    /// <summary>A call was answered (users, or a refusal of what was asked): Halo is up, so the accounts that got a server error
    /// before it, asked alone twice, are broken.</summary>
    private async Task ProveAsync(Run run, CancellationToken ct)
    {
        if (run.Candidates.Count == 0 || run.ProofXuid is not { } proof)
            return;
        await Delay(Gap, ct);
        await AskPatientlyAsync([proof], run, ct);
    }

    private async Task CommitCandidatesAsync(Run run, CancellationToken ct)
    {
        if (run.Candidates.Count == 0)
            return;
        var now = _time.GetUtcNow().UtcDateTime;
        await StampAsync(run.Candidates.Select(c => (c, Outcome.Broken)).ToList(), now, ct);
        run.Report.Broken += run.Candidates.Count;
        run.Candidates.Clear();
    }

    /// <summary>Candidates nothing answered after: nothing is marked, and the run fails (Halo failed, not the accounts).</summary>
    private void DiscardUnproven(Run run)
    {
        if (run.Candidates.Count == 0)
            return;
        run.Report.FailedBatches++;
        Failed(run.Candidates.ToArray(), run.Report, run.CandidateWhy ?? "Halo gave no answer");
        run.Candidates.Clear();
    }

    private async Task<bool> ApplyBatchAsync(long[] batch, List<GruntUser> users, Run run, CancellationToken ct)
    {
        run.ProofXuid ??= batch[0];
        Applied applied;
        try
        {
            applied = await ApplyAsync(users, ct);
        }
        catch (DbUpdateException)
        {
            // Someone else renamed one of them meanwhile: the next run asks again
            _context.ChangeTracker.Clear();
            return Failed(batch, run.Report, "the save failed on a concurrent change");
        }
        var checks = applied.Checks;
        run.Report.Checked += checks.Count;
        run.Report.Missing += batch.Length - checks.Count;
        run.Report.Renamed.AddRange(checks.Where(c => c.Renamed));
        return true;
    }

    /// <summary>A batch that could not be asked about or saved: said once, with why and how many accounts it covered, and the first
    /// reason kept for the run to fail with. Never names an account.</summary>
    private bool Failed(long[] batch, GamertagRefreshReport report, string reason)
    {
        report.FirstFailure ??= reason;
        LogBatchFailed(batch.Length, reason);
        return false;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Gamertag refresh: a batch of {Count} accounts could not be completed: {Reason}")]
    private partial void LogBatchFailed(int count, string reason);

    private async Task<Answer> AskPatientlyAsync(long[] batch, Run run, CancellationToken ct)
    {
        run.Asked = true;
        var answer = await AskAsync(batch, ct);
        var attempts = 1;
        while (answer.Wait is { } asked && attempts < _options.ThrottledAttempts)
        {
            await Delay(asked > _options.ThrottledWait ? asked : _options.ThrottledWait, ct);
            answer = await AskAsync(batch, ct);
            attempts++;
        }
        if (answer.Wait is not null)
            return answer with { Why = $"Halo throttled the profile lookup {attempts} times" };
        // Halo is up: the accounts it failed for alone before this call are broken
        if (answer.Users is not null || answer.Refused)
            await CommitCandidatesAsync(run, ct);
        return answer;
    }

    /// <summary>What a call came to: the users; or throttled (the wait Halo asked for), refused (a 4xx about what was asked), a
    /// server error (a 5xx), unreachable (no answer at all); or none of those: not answered.</summary>
    private sealed record Answer(List<GruntUser>? Users = null, TimeSpan? Wait = null, bool Refused = false, bool ServerError = false, bool Unreachable = false, string Why = "Halo gave no answer")
    {
        /// <summary>No users and no refusal of what was asked: Halo, or the way to it, failed.</summary>
        public bool Failing => Users is null && !Refused;
        /// <summary>Worth asking again in halves: one account in it may be what Halo chokes on.</summary>
        public bool Splittable => Refused || ServerError || Unreachable;
    }

    private async Task<Answer> AskAsync(long[] batch, CancellationToken ct)
    {
        try
        {
            var response = await _halo.Users(batch.Select(Key));
            if (response?.Error is { Code: 429 } throttled)
                return new(Wait: throttled.RetryAfter ?? TimeSpan.Zero);
            if (response?.Result is { } users)
                return new(users);
            // 401 and 403 are about who asks, not what
            var refused = response?.Error?.Code is >= 400 and < 500 and not 401 and not 403;
            return new(Refused: refused, ServerError: response?.Error?.Code is >= 500, Why: HaloErrors.Describe(response?.Error?.Message));
        }
        catch (Exception e) when (IsUnreachable(e, ct))
        {
            return new(Unreachable: true, Why: $"Halo could not be reached: {e.Message}");
        }
    }

    private static bool IsUnreachable(Exception e, CancellationToken ct)
        => e is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested;

    /// <summary>Halo says "Unknown" (or nothing) for an account it cannot resolve: that is no gamertag, and no rename.</summary>
    private static bool IsGamertag(string? gamertag)
        => !string.IsNullOrWhiteSpace(gamertag) && !string.Equals(gamertag.Trim(), "Unknown", StringComparison.OrdinalIgnoreCase);

    /// <summary>How an account came out of a call: Halo gave a gamertag, gave none (Unknown), or returned a server error for it alone.</summary>
    private enum Outcome { Resolved, Unresolved, Broken }

    /// <summary>What was stored: the accounts Halo gave a gamertag for, and how many it answered for without one.</summary>
    private sealed record Applied(List<GamertagCheckDto> Checks, int Unresolved);

    /// <summary>Stores what Halo gave: each account's gamertag when it differs, the old one into its history, and when each was
    /// checked. An account Halo answered for without a gamertag keeps its own, and is marked as no longer resolving. Saves.</summary>
    private async Task<Applied> ApplyAsync(List<GruntUser> users, CancellationToken ct)
    {
        // Null: Halo answered without a gamertag (a real one in another entry for the account wins)
        var given = users.Where(u => long.TryParse(u.xuid, out _))
            .GroupBy(u => long.Parse(u.xuid, CultureInfo.InvariantCulture))
            .ToDictionary(g => g.Key, g => g.FirstOrDefault(u => IsGamertag(u.gamertag))?.gamertag);
        var ids = given.Keys.ToList();
        var accounts = await _context.XboxUsers.WithPastGamertags().Where(x => ids.Contains(x.XboxUserID)).OrderBy(x => x.XboxUserID).ToListAsync(ct);
        var now = _time.GetUtcNow().UtcDateTime;
        var checks = new List<GamertagCheckDto>();
        var unresolved = 0;
        var answered = new List<(long XboxUserID, Outcome Outcome)>();
        foreach (var account in accounts)
        {
            var gamertag = given[account.XboxUserID];
            if (gamertag is null)
                unresolved++;
            else
            {
                var check = new GamertagCheckDto { XboxUserID = account.XboxUserID, Was = account.Gamertag, Now = gamertag,
                    Renamed = XboxGamertagHistory.Normalize(account.Gamertag) != XboxGamertagHistory.Normalize(gamertag) };
                // A new spelling alone is stored too (XboxUser.Renamed records no history for it)
                if (account.Gamertag != gamertag)
                    account.Renamed(gamertag, now);
                checks.Add(check);
            }
            answered.Add((account.XboxUserID, gamertag is not null ? Outcome.Resolved : Outcome.Unresolved));
        }
        await _context.SaveChangesAsync(ct);
        _context.ChangeTracker.Clear();
        await StampAsync(answered, now, ct);
        return new Applied(checks, unresolved);
    }

    /// <summary>Stamps each account Halo answered for, whether or not it changed, apart from the renames: bookkeeping must not sink
    /// them or fail a check. A stamp another writer made first (the key is taken) is read again and updated; a second failure
    /// is given up on, said once with the count.</summary>
    private async Task StampAsync(List<(long XboxUserID, Outcome Outcome)> answered, DateTime now, CancellationToken ct)
    {
        if (answered.Count == 0)
            return;
        var ids = answered.Select(a => a.XboxUserID).ToList();
        for (var attempt = 1; attempt <= 2; attempt++)
        {
            var stamps = await _context.XboxUserGamertagChecks.Where(c => ids.Contains(c.XboxUserID)).ToDictionaryAsync(c => c.XboxUserID, ct);
            foreach (var (xboxUserID, outcome) in answered)
            {
                if (!stamps.TryGetValue(xboxUserID, out var stamp))
                    _context.XboxUserGamertagChecks.Add(outcome == Outcome.Broken ? XboxUserGamertagCheck.FirstBroken(xboxUserID, now) : XboxUserGamertagCheck.First(xboxUserID, now, outcome == Outcome.Resolved));
                else if (outcome == Outcome.Broken)
                    stamp.Broke(now);
                else
                    stamp.Checked(now, outcome == Outcome.Resolved);
            }
            await BeforeSavingStamps(ct);
            try
            {
                await _context.SaveChangesAsync(ct);
                _context.ChangeTracker.Clear();
                return;
            }
            catch (DbUpdateException)
            {
                _context.ChangeTracker.Clear();
            }
        }
        LogStampsNotSaved(answered.Count);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Gamertag refresh: the checks of {Count} accounts could not be stamped")]
    private partial void LogStampsNotSaved(int count);
}
