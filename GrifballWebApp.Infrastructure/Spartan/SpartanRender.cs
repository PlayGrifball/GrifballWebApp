using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GrifballWebApp.Application.Spartan;
using GrifballWebApp.Domain.Players;
using GrifballWebApp.Infrastructure.HaloInfinite;
using GrifballWebApp.Infrastructure.Jobs;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PlayGrifball.InfiniteSpartanRender.Client;
using Quartz;

namespace GrifballWebApp.Infrastructure.Spartan;

public class SpartanRenderOptions
{
    /// <summary>Whether the render job renders anything.</summary>
    public bool Enabled { get; set; } = true;
    /// <summary>Spartans one run renders (a render takes minutes).</summary>
    public int UsersPerRun { get; set; } = 2;
    /// <summary>A render that takes longer than this fails.</summary>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromMinutes(30);
    /// <summary>A render that hit a passing problem (Halo or the render service not answering) is tried again after this long.</summary>
    public TimeSpan RetryAfter { get; set; } = TimeSpan.FromMinutes(10);
    /// <summary>A render that failed for taking too long is asked for again this long after it did: each try holds the job up to <see cref="Timeout"/>.</summary>
    public TimeSpan TimedOutRetryAfter { get; set; } = TimeSpan.FromHours(1);
    /// <summary>
    /// Models kept before they shared their pictures that one run (every two minutes) takes the pictures out of: tens of
    /// megabytes each, read and written whole. 0 stops it; it goes on where it was once this is more again.
    /// </summary>
    public int OldModelsPerRun { get; set; } = 3;
}

public sealed class SpartanRenderReport
{
    public int Done { get; set; }
    public int Failed { get; set; }
    public int Retrying { get; set; }
    public int Marked { get; set; }
    /// <summary>Files kept before models shared their pictures, whose pictures this run took out.</summary>
    public int Split { get; set; }
    /// <summary>Shared pictures no file has shown for long, deleted.</summary>
    public int PicturesLetGo { get; set; }
    public bool Disabled { get; set; }
    public bool CatalogUnavailable { get; set; }
    public int Waiting { get; set; }
    /// <summary>One line per user a run rendered for: whose render it was and how it went.</summary>
    public List<string> Lines { get; } = [];
}

/// <summary>
/// Makes the renders users asked for (their choice made, their equipped set changed, or their own request): the Spartan is the
/// user's choice or else the set they have equipped, rendered by the Spartan render service in the stance they have equipped and
/// in the neutral one, and the files are kept (<see cref="UserSpartanFile"/>).
/// </summary>
public sealed class SpartanRenderSource(
    GrifballContext context,
    SpartanArmorMapper mapper,
    ISpartanCatalogSource catalogs,
    InfiniteSpartanRenderClient client,
    IOptions<SpartanRenderOptions> options,
    TimeProvider time,
    XboxArmorThrottle throttle,
    ILogger<SpartanRenderSource> logger,
    Application.Spartan.SpartanRenderProgress progress,
    SpartanPictureStore pictures)
{
    /// <summary>Users who show their equipped set and have no render row yet are queued this many at a time.</summary>
    private const int NewRendersPerRun = 100;

    private readonly SpartanRenderOptions _options = options.Value;

    public async Task<SpartanRenderReport> RunAsync(CancellationToken ct = default)
    {
        var report = new SpartanRenderReport();
        if (!_options.Enabled)
        {
            report.Disabled = true;
            return report;
        }
        var now = time.GetUtcNow().UtcDateTime;
        await TidyPicturesAsync(report, ct);
        report.Marked = await AskAgainForChangedSetsAsync(ct);

        // Each with its user's display name for the report, in the same query
        var due = await context.UserSpartanRenders
            // The job never runs twice at once, so one still being rendered as a run begins is a run's that was cut off (the
            // server restarted while it waited): taken up again. The render service still has what it made meanwhile
            .Where(r => (r.State == UserSpartanRenderState.Requested && r.RequestedAt <= now) || r.State == UserSpartanRenderState.Rendering)
            // Those a person asked for first, then the job's own, each the longest waiting first
            .OrderByDescending(r => r.Asked).ThenBy(r => r.RequestedAt)
            .Take(Math.Max(1, _options.UsersPerRun))
            .Select(r => new { Render = r, Name = r.User.DisplayName })
            .ToListAsync(ct);
        report.Waiting = due.Count;
        if (due.Count == 0)
            return report;

        var catalog = await catalogs.Get(ct);
        if (catalog is null)
        {
            report.CatalogUnavailable = true;
            return report;
        }
        foreach (var (render, name) in due.Select(d => (d.Render, d.Name)))
        {
            _lastError = null;
            var outcome = await RenderAsync(render, catalog, ct);
            var error = JobSummary.Shorten(_lastError ?? "no reason given", LineErrorLength);
            switch (outcome)
            {
                case Outcome.Done: report.Done++; break;
                case Outcome.Retry: report.Retrying++; break;
                default: report.Failed++; break;
            }
            var who = $"{name ?? "User"} (#{render.UserId})";
            report.Lines.Add(outcome switch
            {
                Outcome.Done => $"{who}: rendered",
                Outcome.Retry => $"{who}: will try again, {error}",
                _ => $"{who}: failed, {error}",
            });
        }
        return report;
    }

    /// <summary>The upkeep of the models' shared pictures. The renders people wait for are made whether or not it works.</summary>
    private async Task TidyPicturesAsync(SpartanRenderReport report, CancellationToken ct)
    {
        try
        {
            report.Split = await pictures.SplitOldFilesAsync(_options.OldModelsPerRun, ct);
            report.PicturesLetGo = await pictures.LetGoOfUnusedAsync(ct);
        }
        catch (Exception e) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning(e, "The Spartans' shared pictures were not tidied up; the next run tries again");
            context.ChangeTracker.Clear();
        }
    }

    private const int LineErrorLength = 120;

    /// <summary>The text of the last failure or retry a render recorded, read for the run's report (the row can be stale after a re-request).</summary>
    private string? _lastError;

    /// <summary>
    /// Renders are asked for the users who show their equipped set and have none yet, and again when the armor job saw the set
    /// change since the last one (a failed render too: its problem may have been the set). A render that failed for taking
    /// too long is asked for again as it is.
    /// </summary>
    private async Task<int> AskAgainForChangedSetsAsync(CancellationToken ct)
    {
        var now = time.GetUtcNow().UtcDateTime;
        var missing = await context.Users
            .Where(u => u.XboxUserID != null && !context.UserSpartanRenders.Any(r => r.UserId == u.Id)
                && context.XboxUserArmor.Any(a => a.XboxUserID == u.XboxUserID && a.Status != XboxUserArmorStatus.NotFound && a.CoreId != null))
            .OrderBy(u => u.Id)
            .Select(u => u.Id)
            .Take(NewRendersPerRun)
            .ToListAsync(ct);
        foreach (var userId in missing)
            context.UserSpartanRenders.Add(new UserSpartanRender { UserId = userId, State = UserSpartanRenderState.Requested, RequestedAt = now });

        // A render that took too long is a failure, but a passing one: it is asked for again after a wait, behind those already waiting
        var timedOutBefore = now - _options.TimedOutRetryAfter;
        var stale = await context.UserSpartanRenders
            .Where(r => (r.State == UserSpartanRenderState.Failed && r.Error == TooLongText && r.RequestedAt <= timedOutBefore)
                || (!context.UserSpartans.Any(s => s.UserId == r.UserId)
                    && ((r.State == UserSpartanRenderState.Done && r.RenderedAt != null
                            && context.Users.Any(u => u.Id == r.UserId && context.XboxUserArmor.Any(a => a.XboxUserID == u.XboxUserID && a.ChangedAt > r.RenderedAt)))
                        || (r.State == UserSpartanRenderState.Failed
                            && context.Users.Any(u => u.Id == r.UserId && context.XboxUserArmor.Any(a => a.XboxUserID == u.XboxUserID
                                && a.Status != XboxUserArmorStatus.NotFound && a.CoreId != null && a.ChangedAt > r.RequestedAt))))))
            .ToListAsync(ct);
        foreach (var render in stale)
        {
            render.State = UserSpartanRenderState.Requested;
            render.RequestedAt = now;
            // The job's own asking, not the person's: behind the renders people wait for
            render.Asked = false;
        }
        if (missing.Count + stale.Count > 0)
            await context.SaveChangesAsync(ct);
        return missing.Count + stale.Count;
    }

    private enum Outcome { Done, Failed, Retry }

    /// <summary>One user's render: done when its files are stored (or already were).</summary>
    private async Task<Outcome> RenderAsync(UserSpartanRender render, Application.Spartan.SpartanCatalog catalog, CancellationToken ct)
    {
        var asked = render.RequestedAt;
        try
        {
            return await MakeAsync(render, asked, catalog, ct);
        }
        catch (HttpRequestException e) when (!ct.IsCancellationRequested)
        {
            Throttle((e as HaloAnswerException)?.Wait);
            return await RetryLaterAsync(render, asked, e.Message, ct);
        }
        catch (SpartanRenderException e) when (!ct.IsCancellationRequested && (int)e.StatusCode is 429 or >= 500)
        {
            Throttle(e.RetryAfter);
            logger.LogWarning(e, "The render service could not render for user {UserId} just now", render.UserId);
            return await RetryLaterAsync(render, asked, "The render service is not answering", ct);
        }
        catch (DbUpdateException e)
        {
            logger.LogWarning(e, "The files of user {UserId}'s render could not be saved", render.UserId);
            // What did not save must not ride along with the next user's save, and this render must not stay Rendering
            foreach (var entry in context.ChangeTracker.Entries().Where(x => x.State is EntityState.Added or EntityState.Modified or EntityState.Deleted).ToList())
                entry.State = EntityState.Detached;
            return await RetryLaterAsync(render, asked, "The render could not be saved", ct);
        }
        catch (TaskCanceledException e) when (e.InnerException is TimeoutException && !ct.IsCancellationRequested)
        {
            // One request that timed out, not the whole render
            logger.LogWarning(e, "A request for user {UserId}'s render timed out", render.UserId);
            return await RetryLaterAsync(render, asked, "Halo or the render service did not answer in time", ct);
        }
        catch (Exception e) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning(e, "The render for user {UserId} failed", render.UserId);
            return await FailAsync(render, asked, FailureText(e), ct);
        }
    }

    private void Throttle(TimeSpan? wait)
    {
        if (wait is { } w)
            throttle.Wait(time.GetUtcNow(), w);
    }

    private const string TooLongText = "The render took too long";

    private static string FailureText(Exception e) => e switch
    {
        OperationCanceledException => TooLongText,
        SpartanRenderException or InvalidOperationException => e.Message,
        _ => "The render failed",
    };

    private async Task<Outcome> MakeAsync(UserSpartanRender render, DateTime asked, Application.Spartan.SpartanCatalog catalog, CancellationToken ct)
    {
        var plan = await WhatToRenderAsync(render.UserId, catalog, ct);
        // Every plan without a choice says why
        if (plan.Choice is not { } choice)
            return await NothingToRenderAsync(render, asked, plan.Problem!, plan.Passing, ct);

        var stance = plan.Stance;
        var key = KeyOf(choice, stance, plan.Weapon, plan.WeaponCoating, plan.ExtraPoses, plan.WeaponCoatings);
        var have = await context.UserSpartanFiles.Where(f => f.UserId == render.UserId).Select(f => f.Name).ToListAsync(ct);
        var needed = (stance is null ? SpartanService.NeutralFileNames : SpartanService.FileNames).Except(SpartanService.OptionalFileNames);
        if (render.LoadoutKey == key && needed.All(have.Contains))
        {
            if (plan.Unanswered is { } missing)
                return await RetryLaterAsync(render, asked, IncompleteText(missing), ct);
            render.State = UserSpartanRenderState.Done;
            render.RenderedAt = time.GetUtcNow().UtcDateTime;
            render.Error = null;
            render.Weapon = plan.Weapon;
            await context.SaveChangesAsync(ct);
            return Outcome.Done;
        }

        render.State = UserSpartanRenderState.Rendering;
        await context.SaveChangesAsync(ct);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(_options.Timeout);
        Dictionary<string, SpartanFileDto> files;
        try
        {
            files = await MakeFilesAsync(render.UserId, plan, render.Asked, timeout.Token);
        }
        finally
        {
            progress.Finished(render.UserId);
        }

        await using var transaction = await context.Database.BeginTransactionAsync(ct);
        await DeleteFilesAsync(render.UserId, ct);
        foreach (var (name, file) in files)
            await pictures.KeepAsync(new UserSpartanFile { UserId = render.UserId, Name = name, ContentType = file.ContentType, Content = file.Content }, ct);
        await context.SaveChangesAsync(ct);
        // The files are a model and pictures, megabytes: not held for the rest of the run
        DetachFiles(render.UserId);

        // A choice made while this rendered asks again: the update only finishes the request this render began from
        var renderedAt = time.GetUtcNow().UtcDateTime;
        await context.UserSpartanRenders.Where(r => r.UserId == render.UserId).ExecuteUpdateAsync(u => u
            .SetProperty(r => r.State, r => r.RequestedAt == asked ? UserSpartanRenderState.Done : UserSpartanRenderState.Requested)
            .SetProperty(r => r.RenderedAt, renderedAt)
            // A key forgotten while this rendered ("Render again") stays forgotten, so the next run renders anew
            .SetProperty(r => r.LoadoutKey, r => r.RequestedAt != asked && r.LoadoutKey == null ? null : key)
            .SetProperty(r => r.Weapon, plan.Weapon)
            .SetProperty(r => r.Error, (string?)null), ct);
        // The pictures are kept, but without something the player has equipped: asked for again, along with saving the files
        var outcome = plan.Unanswered is { } unanswered ? await RetryLaterAsync(render, asked, IncompleteText(unanswered), ct) : Outcome.Done;
        await transaction.CommitAsync(ct);
        await context.Entry(render).ReloadAsync(ct);
        return outcome;
    }

    private static string IncompleteText(string why) => $"Rendered without all that is equipped: {why}";

    /// <summary>Why Halo gave no answer for something equipped that the render being planned goes without; null when it answered.</summary>
    private string? _unanswered;

    private async Task<Outcome> NothingToRenderAsync(UserSpartanRender render, DateTime asked, string problem, bool passing, CancellationToken ct)
    {
        if (passing)
            return await RetryLaterAsync(render, asked, problem, ct);
        // Without a choice or a known set the pictures shown would be an old Spartan's
        if (!await context.UserSpartans.AnyAsync(s => s.UserId == render.UserId, ct))
            await DeleteFilesAsync(render.UserId, ct);
        return await FailAsync(render, asked, problem, ct);
    }

    private async Task DeleteFilesAsync(int userId, CancellationToken ct)
    {
        await context.UserSpartanFiles.Where(f => f.UserId == userId).ExecuteDeleteAsync(ct);
        DetachFiles(userId);
    }

    private void DetachFiles(int userId)
    {
        foreach (var tracked in context.ChangeTracker.Entries<UserSpartanFile>().Where(e => e.Entity.UserId == userId).ToList())
            tracked.State = EntityState.Detached;
        foreach (var tracked in context.ChangeTracker.Entries<UserSpartanFilePicture>().Where(e => e.Entity.UserId == userId).ToList())
            tracked.State = EntityState.Detached;
    }

    // A passing problem is not the user's to fix: the render waits its turn again instead of being marked failed. Like Fail, it
    // only settles the request this render began from: one made while it ran stands.
    private async Task<Outcome> RetryLaterAsync(UserSpartanRender render, DateTime asked, string error, CancellationToken ct)
    {
        var now = time.GetUtcNow();
        var until = now.UtcDateTime + (throttle.Remaining(now) is { } remaining && remaining > _options.RetryAfter ? remaining : _options.RetryAfter);
        var text = Cut(error);
        _lastError = text;
        await context.UserSpartanRenders.Where(r => r.UserId == render.UserId && r.RequestedAt == asked)
            .ExecuteUpdateAsync(u => u
                .SetProperty(r => r.State, UserSpartanRenderState.Requested)
                .SetProperty(r => r.RequestedAt, until)
                .SetProperty(r => r.Error, text), ct);
        await ReloadAsync(render, ct);
        return Outcome.Retry;
    }

    private async Task<Outcome> FailAsync(UserSpartanRender render, DateTime asked, string error, CancellationToken ct)
    {
        var text = Cut(error);
        _lastError = text;
        // The wait before a timed-out render is asked for again counts from when it failed
        var since = text == TooLongText ? time.GetUtcNow().UtcDateTime : asked;
        await context.UserSpartanRenders.Where(r => r.UserId == render.UserId && r.RequestedAt == asked)
            .ExecuteUpdateAsync(u => u
                .SetProperty(r => r.RequestedAt, since)
                .SetProperty(r => r.State, UserSpartanRenderState.Failed)
                .SetProperty(r => r.Error, text), ct);
        await ReloadAsync(render, ct);
        return Outcome.Failed;
    }

    private static string Cut(string error) => error.Length > 500 ? error[..500] : error;

    private async Task ReloadAsync(UserSpartanRender render, CancellationToken ct)
    {
        if (context.Entry(render).State != EntityState.Detached)
            await context.Entry(render).ReloadAsync(ct);
    }

    private sealed record Plan(SpartanChoice? Choice, int? Stance, string? Problem = null, bool Passing = false, string? Weapon = null, string? WeaponCoating = null,
        IReadOnlyList<int>? ExtraPoses = null, IReadOnlyDictionary<string, string>? WeaponCoatings = null, string? Unanswered = null);

    /// <summary>Grifball's own weapons: every model also carries the poses that hold them, each weapon in the player's coating for it.</summary>
    internal static readonly string[] ExtraPoseWeapons = ["Gravity Hammer", "Energy Sword"];

    private async Task<Plan> WhatToRenderAsync(int userId, Application.Spartan.SpartanCatalog catalog, CancellationToken ct)
    {
        var xuid = await context.Users.Where(u => u.Id == userId).Select(u => u.XboxUserID).FirstOrDefaultAsync(ct);
        var armor = xuid is long id ? await context.XboxUserArmor.AsNoTracking().FirstOrDefaultAsync(a => a.XboxUserID == id && a.Status != XboxUserArmorStatus.NotFound && a.CoreId != null, ct) : null;
        var json = await context.UserSpartans.Where(s => s.UserId == userId).Select(s => s.ChoiceJson).FirstOrDefaultAsync(ct);

        if (json is null)
        {
            if (armor is null)
                return new(null, null, "No equipped Spartan is known for this account yet");
            var equipped = await mapper.Map(armor, catalog, ct);
            if (equipped is null)
                return new(null, null, "The render service does not have the equipped core yet", Passing: true);
            var (weapon, coating) = await WeaponOfAsync(armor, equipped.WeaponTagId, equipped.Choice, catalog, false, ct);
            var (poses, coatings) = await ExtrasAsync(armor, equipped.Choice, catalog, false, ct);
            return new(equipped.Choice, equipped.Stance, Weapon: weapon, WeaponCoating: coating, ExtraPoses: poses, WeaponCoatings: coatings);
        }
        var choice = JsonSerializer.Deserialize<SpartanChoice>(json, SpartanService.Json)!;
        var problems = SpartanChoiceValidator.Validate(choice, catalog);
        if (problems.Count > 0)
            return new(null, null, string.Join("; ", problems));
        _unanswered = null;
        var pose = await PoseOfAsync(armor, ct);
        var (held, heldCoating) = await WeaponOfAsync(armor, pose.WeaponTagId, choice, catalog, true, ct);
        var (extra, extraCoatings) = await ExtrasAsync(armor, choice, catalog, true, ct);
        return new(choice, pose.Stance, Weapon: held, WeaponCoating: heldCoating, ExtraPoses: extra, WeaponCoatings: extraCoatings, Unanswered: _unanswered);
    }

    // The poses that hold Grifball's weapons, and each of those weapons' coatings
    private async Task<(List<int> Poses, Dictionary<string, string> Coatings)> ExtrasAsync(XboxUserArmor? armor, SpartanChoice choice,
        Application.Spartan.SpartanCatalog catalog, bool tolerant, CancellationToken ct)
    {
        var weapons = (catalog.Weapons ?? []).Where(w => ExtraPoseWeapons.Contains(w.Name, StringComparer.Ordinal)).ToList();
        var poses = (catalog.Poses ?? []).Where(p => p.Weapon is { } held && weapons.Any(w => w.Name == held)).Select(p => p.Stance).Take(16).ToList();
        var coatings = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var weapon in weapons)
        {
            if (await CoatingOfAsync(weapon, armor, choice, tolerant, ct) is { } coating)
                coatings[weapon.Name] = coating;
        }
        return (poses, coatings);
    }

    // The user's own Spartan needs nothing from Halo but the pose they have equipped: without an answer, only the neutral pose
    // is made for now
    private async Task<SpartanPose> PoseOfAsync(XboxUserArmor? armor, CancellationToken ct)
    {
        if (armor is null)
            return new(null, null);
        try
        {
            return await mapper.PoseOf(armor, ct);
        }
        catch (HttpRequestException e) when (!ct.IsCancellationRequested)
        {
            Unanswered(e);
            return new(null, null);
        }
    }

    private void Unanswered(HttpRequestException e)
    {
        Throttle((e as HaloAnswerException)?.Wait);
        _unanswered ??= e.Message;
    }

    // The weapon the pose holds, and its coating
    private async Task<(string? Weapon, string? Coating)> WeaponOfAsync(XboxUserArmor? armor, int? weaponTagId, SpartanChoice choice,
        Application.Spartan.SpartanCatalog catalog, bool tolerant, CancellationToken ct)
        => catalog.WeaponOf(weaponTagId) is { } weapon ? (weapon.Name, await CoatingOfAsync(weapon, armor, choice, tolerant, ct)) : (null, null);

    // The coating the player chose for a weapon, else the one equipped on it in Halo, else none (its default). A player's own
    // Spartan is rendered even when Halo does not answer (tolerant); an equipped set waits for Halo like the rest of it.
    private async Task<string?> CoatingOfAsync(Application.Spartan.SpartanCatalogWeapon weapon, XboxUserArmor? armor, SpartanChoice choice, bool tolerant,
        CancellationToken ct)
    {
        if (choice.WeaponCoatings is { } chosen && chosen.TryGetValue(weapon.Name, out var coating) && weapon.Coatings.Contains(coating, StringComparer.Ordinal))
            return coating;
        if (armor is null || weapon.CoreType is null)
            return null;
        try
        {
            var equipped = await mapper.WeaponCoatingOf(armor, weapon.CoreType, ct);
            return equipped is not null && weapon.Coatings.Contains(equipped, StringComparer.Ordinal) ? equipped : null;
        }
        catch (HttpRequestException e) when (tolerant && !ct.IsCancellationRequested)
        {
            Unanswered(e);
            return null;
        }
    }

    /// <summary>How often a running render is asked how far it has got.</summary>
    internal static readonly TimeSpan ProgressEvery = TimeSpan.FromSeconds(5);

    /// <summary>Waits between two looks at a running set; replaceable in tests.</summary>
    public Func<TimeSpan, CancellationToken, Task> Delay { get; set; } = (delay, ct) => Task.Delay(delay, ct);

    // The set, looked at until it is made or failed, telling how many of its items are ready
    private async Task<SpartanSet> FollowAsync(int userId, SpartanSet set, CancellationToken ct)
    {
        while (true)
        {
            progress.Report(userId, set.Items.Count(i => i.State == "done"), set.Items.Count);
            if (set.IsDone || set.IsFailed)
                return set;
            await Delay(ProgressEvery, ct);
            // A set the service forgot (it restarted) is a passing problem: the render is asked for again
            set = await client.GetSetAsync(set.Id, ct) ?? throw new HttpRequestException("The render service lost track of this render");
        }
    }

    /// <summary>
    /// The files of a user's Spartan, from the render service. One a person <paramref name="asked"/> for is made ahead of
    /// what the render service does in the background (the courts' models); the job's own waits behind them.
    /// </summary>
    private async Task<Dictionary<string, SpartanFileDto>> MakeFilesAsync(int userId, Plan plan, bool asked, CancellationToken ct)
    {
        var choice = plan.Choice!;
        var priority = asked ? SpartanPriority.Asked : null;
        var armor = choice.Armor?.ToDictionary(p => p.Key, p => p.Value) ?? [];
        var parts = (choice.Parts ?? []).Select(p => new SpartanPart(p.Region, p.Permutation)).ToList();
        var body = choice.WithChosenBody();
        var files = new Dictionary<string, SpartanFileDto>();
        if (plan.Stance is int id)
        {
            var set = await client.SubmitSetAsync(new SpartanSetRequest
            {
                Core = choice.Core, Armor = armor, Parts = parts, Coating = choice.Coating, Visor = choice.Visor, DisableDamage = choice.DisableDamage, Stance = id,
                BodyType = body.BodyType, LeftArm = body.LeftArm, RightArm = body.RightArm, LeftLeg = body.LeftLeg, RightLeg = body.RightLeg,
                Weapon = plan.Weapon, WeaponCoating = plan.WeaponCoating, Priority = priority,
                ExtraPoses = plan.ExtraPoses is { Count: > 0 } extra ? [.. extra] : null,
                WeaponCoatings = plan.WeaponCoatings is { Count: > 0 } coatings ? coatings.ToDictionary(c => c.Key, c => c.Value) : null,
            }, ct);
            set = await FollowAsync(userId, set, ct);
            if (set.IsFailed)
                throw new InvalidOperationException("The render service could not render this Spartan");
            foreach (var item in set.Items)
                files[item.Name] = new SpartanFileDto(ContentTypeOf(item.Output), await client.GetFileAsync(item, ct));
            return files;
        }
        // The first-person arms (size "fp") are a GLB too: the arm pieces of the same loadout, holding the hammer and the sword
        // in the coatings the model's poses give them (a set makes them as its seventh item)
        var made = new[] { ("glb", "glb", "body", "small"), (SpartanService.FirstPersonArms, "glb", "body", FirstPersonSize), ("neutral-body", "png", "body", "small"), ("neutral-head", "png", "head", "small") };
        foreach (var (name, output, framing, size) in made)
        {
            progress.Report(userId, files.Count, made.Length);
            // Without a pose of their own, the model still carries the hammer and sword poses
            var model = output == "glb";
            var bytes = await client.RenderAsync(new SpartanLoadout
            {
                Core = choice.Core, Armor = armor, Parts = parts, Coating = choice.Coating, Visor = choice.Visor, DisableDamage = choice.DisableDamage, Output = output, Framing = framing, Priority = priority, Size = size,
                BodyType = body.BodyType, LeftArm = body.LeftArm, RightArm = body.RightArm, LeftLeg = body.LeftLeg, RightLeg = body.RightLeg,
                // The arms hold no pose: only their weapons' coatings
                ExtraPoses = model && size != FirstPersonSize && plan.ExtraPoses is { Count: > 0 } extra ? [.. extra] : null,
                WeaponCoatings = model && plan.WeaponCoatings is { Count: > 0 } coatings ? coatings.ToDictionary(c => c.Key, c => c.Value) : null,
            }, TimeSpan.FromSeconds(5), ct);
            files[name] = new SpartanFileDto(ContentTypeOf(output), bytes);
        }
        return files;
    }

    /// <summary>The render service's size of the first-person arms (its client's <c>SpartanLoadout.FirstPerson</c>, in a later
    /// release of it than the one used here).</summary>
    internal const string FirstPersonSize = "fp";

    private static string ContentTypeOf(string output) => output == "glb" ? "model/gltf-binary" : "image/png";

    internal static string KeyOf(SpartanChoice choice, int? stance, string? weapon = null, string? weaponCoating = null,
        IReadOnlyList<int>? extraPoses = null, IReadOnlyDictionary<string, string>? weaponCoatings = null)
    {
        var canonical = JsonSerializer.Serialize(new
        {
            choice.Core,
            Armor = (choice.Armor ?? new Dictionary<string, string>()).OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => $"{p.Key}={p.Value}"),
            Parts = (choice.Parts ?? []).OrderBy(p => p.Region).Select(p => $"{p.Region}:{p.Permutation}"),
            choice.Coating,
            choice.Visor,
            choice.DisableDamage,
            Stance = stance,
            Weapon = weapon,
            WeaponCoating = weaponCoating,
            ExtraPoses = (extraPoses ?? []).Order(),
            WeaponCoatings = (weaponCoatings ?? new Dictionary<string, string>()).OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => $"{p.Key}={p.Value}"),
        });
        // The body joins the key only when it is not the default, so a Spartan with the default body keeps the key (and the
        // render) it had before bodies were rendered
        var body = choice.WithChosenBody();
        if (choice.HasChosenBody())
            canonical += JsonSerializer.Serialize(new { body.BodyType, body.LeftArm, body.RightArm, body.LeftLeg, body.RightLeg });
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
    }
}

/// <summary>
/// Renders the Spartans users asked for (<see cref="SpartanRenderSource.RunAsync"/>): every two minutes a run takes the oldest
/// asked for and has the render service make them. When none is waiting, a run is one query.
/// </summary>
[DisallowConcurrentExecution]
public sealed class SpartanRenderJob(SpartanRenderSource renders, ILogger<SpartanRenderJob> logger) : IJob
{
    public static readonly JobKey Key = new("spartan-render", RecurringJobs.Group);

    public static RecurringJob Definition => new()
    {
        Key = Key,
        Description = "Renders the Spartans users asked for (their own choice or their equipped set) with the Spartan render service and keeps the pictures and models",
        DefaultSchedule = (trigger, now) => trigger
            .StartAt(now + TimeSpan.FromMinutes(5))
            .WithSimpleSchedule(s => s.WithInterval(TimeSpan.FromMinutes(2)).RepeatForever().WithMisfireInstruction(SimpleTriggerMisfireInstruction.NowWithExistingCount)),
    };

    public async ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken = default)
    {
        var report = await renders.RunAsync(cancellationToken);
        context.Result = Report(report, logger);
    }

    private static string RunSummary(SpartanRenderReport report)
    {
        var summary = $"{report.Done} rendered, {report.Failed} failed";
        if (report.Retrying > 0)
            summary += $", {report.Retrying} to try again";
        return report.Lines.Count == 0 ? summary : JobSummary.Shorten(summary + ". " + string.Join("; ", report.Lines), JobSummary.MaxLength);
    }

    internal static JobRunReport Report(SpartanRenderReport report, ILogger logger)
    {
        var summary = report.Disabled ? "The Spartan render job is turned off (SpartanRender:Enabled)"
            : report.CatalogUnavailable ? "The Spartan render service is not available; the renders wait"
            : report.Waiting == 0 ? "No Spartan render is waiting"
            : RunSummary(report);
        if (report.CatalogUnavailable)
            logger.LogWarning("Spartan render job: the render service's catalog could not be read");
        var result = report.Disabled || report.Waiting == 0 ? JobRunReport.Skipped(summary)
            : report.CatalogUnavailable || (report.Failed + report.Retrying > 0 && report.Done == 0) ? JobRunReport.Failed(summary)
            : JobRunReport.Succeeded(summary);
        return result.With("waiting", report.Waiting).With("done", report.Done).With("failed", report.Failed).With("retrying", report.Retrying).With("marked", report.Marked)
            .With("split", report.Split).With("picturesLetGo", report.PicturesLetGo);
    }
}
