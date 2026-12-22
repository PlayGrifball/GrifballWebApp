using System.Text.Json;
using GrifballWebApp.Application.Database;
using GrifballWebApp.Domain.Players;
using Microsoft.EntityFrameworkCore;

namespace GrifballWebApp.Application.Spartan;

/// <summary>What a user's Spartan stands at: their own choice if they made one, and the render of it, with the weapon its stance holds.</summary>
public sealed record SpartanProfileDto(
    SpartanChoice? Choice,
    bool HasEquippedSet,
    string? RenderState,
    DateTime? RenderedAt,
    string? RenderError,
    IReadOnlyList<string> Files,
    string? Weapon = null,
    int? QueuePosition = null,
    DateTime? RetryAt = null,
    SpartanProgressDto? Progress = null);

/// <summary>A Halo item the editor shows: a helmet, a coating (<see cref="StyleId"/> is what the render service calls it), ...</summary>
public sealed record HaloItemDto(int Id, string Type, string Name, int? StyleId, bool HasImage);

/// <summary>How many renders a requeue put back in the line, or why it was refused (<see cref="Problem"/>).</summary>
public sealed record RequeueRendersResult(int Queued, string? Problem);

public enum SetSpartanOutcome { Saved, Invalid, CatalogUnavailable, NoSuchUser }

public sealed record SetSpartanResult(SetSpartanOutcome Outcome, IReadOnlyList<string> Problems);

/// <summary>A rendered file of a user's Spartan, and when its render was made (null for none recorded).</summary>
public sealed record SpartanFileDto(string ContentType, byte[] Content, DateTime? RenderedAt = null);

/// <summary>
/// A user's Spartan on their profile: the one they have equipped in Halo Infinite unless they choose another (checked against
/// the render service's catalog), and its render, which the render job makes.
/// </summary>
public class SpartanService(IApplicationDbContext context, ISpartanCatalogSource catalogs, TimeProvider time, SpartanRenderProgress progress)
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// The names a render's files can have. <c>glb-lite</c> is the model's light version (one mesh, one small set of
    /// pictures, the stance alone), which the render service makes beside a posed Spartan's model: a viewer that shows
    /// several Spartans at once (a replay's theater) takes it when there is one. <c>fp-arms</c> is the first-person arms: the
    /// Spartan's own gloves, arms and shoulders on the game's first-person skeleton, holding its Gravity Hammer and Energy Sword
    /// (hidden until shown), which a replay's theater shows when it looks through that player's eyes. <c>glb-phone</c> is the
    /// light version's phone copy: the same model, its pictures already as small as a phone keeps them (a phone that
    /// decoded eight Spartans' large pictures only to shrink them ran out of memory), which a phone's theater takes.
    /// </summary>
    public static readonly IReadOnlyList<string> FileNames =
        [Glb, "glb-lite", "glb-phone", FirstPersonArms, "stance-body", "stance-head", "neutral-body", "neutral-head"];

    /// <summary>The files of a render with no stance: the model (with its hammer and sword poses), the first-person arms and the
    /// neutral pictures.</summary>
    public static readonly IReadOnlyList<string> NeutralFileNames = [Glb, FirstPersonArms, "neutral-body", "neutral-head"];

    /// <summary>
    /// Files a render may be without and still be the Spartan's: one made before them (or by a render service rolled back)
    /// is not made again on every request for that alone. <see cref="RequeueRenders"/> asks for them on purpose.
    /// </summary>
    public static readonly IReadOnlyList<string> OptionalFileNames = ["glb-phone"];

    /// <summary>The first-person arms' file (a GLB), which every render has.</summary>
    public const string FirstPersonArms = "fp-arms";

    private const string Glb = "glb";

    /// <summary>The picture only a render with a stance has: how a render shows it has one.</summary>
    private const string StanceBodyFile = "stance-body";

    public Task<SpartanCatalog?> Catalog(CancellationToken ct = default) => catalogs.Get(ct);

    public async Task<SpartanProfileDto?> Get(int userId, CancellationToken ct = default)
    {
        var user = await context.Users.Where(u => u.Id == userId).Select(u => new { u.XboxUserID }).FirstOrDefaultAsync(ct);
        if (user is null)
            return null;
        var json = await context.UserSpartans.Where(s => s.UserId == userId).Select(s => s.ChoiceJson).FirstOrDefaultAsync(ct);
        var hasEquipped = user.XboxUserID is long xuid
            && await context.XboxUserArmor.AnyAsync(a => a.XboxUserID == xuid && a.Status != XboxUserArmorStatus.NotFound && a.CoreId != null, ct);
        var render = await context.UserSpartanRenders.Where(r => r.UserId == userId)
            .Select(r => new { r.State, r.RequestedAt, r.Asked, r.RenderedAt, r.Error, r.Weapon, Files = r.Files.Select(f => f.Name).ToList() })
            .FirstOrDefaultAsync(ct);
        var now = time.GetUtcNow().UtcDateTime;
        var waiting = render?.State == UserSpartanRenderState.Requested;
        // A render asked for later than now hit a passing problem and waits to be tried again: it is in no line yet
        var retryAt = waiting && render!.RequestedAt > now ? render.RequestedAt : (DateTime?)null;
        int? position = waiting && retryAt is null ? 1 + await AheadOf(userId, render!.Asked, render.RequestedAt, ct) : null;
        return new SpartanProfileDto(
            json is null ? null : JsonSerializer.Deserialize<SpartanChoice>(json, Json),
            hasEquipped,
            render?.State.ToString(),
            render?.RenderedAt,
            render?.Error,
            FileNames.Where(n => render?.Files.Contains(n) == true).ToList(),
            render?.Weapon,
            position,
            retryAt,
            render?.State == UserSpartanRenderState.Rendering ? progress.Of(userId) : null);
    }

    /// <summary>
    /// The renders made before one asked for at <paramref name="asked"/>: those running, those a person asked for when
    /// nobody asked for this one (<paramref name="byAPerson"/>), and of its own kind those waiting longer.
    /// </summary>
    private Task<int> AheadOf(int userId, bool byAPerson, DateTime asked, CancellationToken ct)
        => context.UserSpartanRenders.CountAsync(r => r.UserId != userId
            && (r.State == UserSpartanRenderState.Rendering
                || (r.State == UserSpartanRenderState.Requested
                    && ((r.Asked && !byAPerson)
                        || (r.Asked == byAPerson && (r.RequestedAt < asked || (r.RequestedAt == asked && r.UserId < userId)))))), ct);

    /// <summary>Halo's items that have a name, for the editor to name and picture what it offers.</summary>
    public async Task<IReadOnlyList<HaloItemDto>> Items(CancellationToken ct = default)
        => await context.HaloItems.Where(i => i.Name != null).OrderBy(i => i.Type).ThenBy(i => i.Name).ThenBy(i => i.Id)
            .Select(i => new HaloItemDto(i.Id, i.Type, i.Name!, i.StyleId, i.Image != null))
            .ToListAsync(ct);

    public Task<SpartanFileDto?> ItemImage(int id, CancellationToken ct = default)
        => context.HaloItems.Where(i => i.Id == id && i.Image != null)
            .Select(i => new SpartanFileDto(i.ImageContentType!, i.Image!)).FirstOrDefaultAsync(ct);

    /// <summary>Saves the user's own Spartan if the render service can render it, and asks for its render.</summary>
    public async Task<SetSpartanResult> Set(int userId, SpartanChoice choice, CancellationToken ct = default)
    {
        if (!await context.Users.AnyAsync(u => u.Id == userId, ct))
            return new(SetSpartanOutcome.NoSuchUser, []);
        var catalog = await catalogs.Get(ct);
        if (catalog is null)
            return new(SetSpartanOutcome.CatalogUnavailable, []);
        var problems = SpartanChoiceValidator.Validate(choice, catalog);
        if (problems.Count > 0)
            return new(SetSpartanOutcome.Invalid, problems);
        var json = JsonSerializer.Serialize(choice, Json);
        if (json.Length > Domain.Players.UserSpartan.MaxChoiceLength)
            return new(SetSpartanOutcome.Invalid, ["That Spartan is too long to keep"]);

        var now = time.GetUtcNow().UtcDateTime;
        var row = await context.UserSpartans.FirstOrDefaultAsync(s => s.UserId == userId, ct);
        if (row is null)
            context.UserSpartans.Add(new Domain.Players.UserSpartan { UserId = userId, ChoiceJson = json, UpdatedAt = now });
        else
        {
            row.ChoiceJson = json;
            row.UpdatedAt = now;
        }
        await AskForRender(userId, now, ct);
        await context.SaveChangesAsync(ct);
        return new(SetSpartanOutcome.Saved, []);
    }

    /// <summary>Goes back to the equipped set; false when there is no such user.</summary>
    public async Task<bool> Clear(int userId, CancellationToken ct = default)
    {
        if (!await context.Users.AnyAsync(u => u.Id == userId, ct))
            return false;
        var row = await context.UserSpartans.FirstOrDefaultAsync(s => s.UserId == userId, ct);
        if (row is not null)
            context.UserSpartans.Remove(row);
        if (await context.UserSpartanRenders.AnyAsync(r => r.UserId == userId, ct))
            await AskForRender(userId, time.GetUtcNow().UtcDateTime, ct);
        await context.SaveChangesAsync(ct);
        return true;
    }

    /// <summary>Asks for the render of the user's Spartan (again); false when there is no such user.</summary>
    public async Task<bool> RequestRender(int userId, CancellationToken ct = default)
    {
        if (!await context.Users.AnyAsync(u => u.Id == userId, ct))
            return false;
        var render = await AskForRender(userId, time.GetUtcNow().UtcDateTime, ct);
        // Asked for by hand: made anew even when the Spartan is the one the files already show
        render.LoadoutKey = null;
        await context.SaveChangesAsync(ct);
        return true;
    }

    /// <summary>
    /// Puts the finished renders without a file called <paramref name="missingFile"/> (every finished render when null) back in
    /// the line, for when what a render makes has changed (a new file): in the background, made anew even where the Spartan
    /// is the one the files show. One statement, so a few thousand renders are no more work than one. Refuses a name no
    /// render file has. A file only a stance render makes (not one of <see cref="NeutralFileNames"/>) is asked of the renders that
    /// have a stance, shown by their stance picture: one without a stance never gets it, so asking again would only remake it.
    /// </summary>
    public async Task<RequeueRendersResult> RequeueRenders(string? missingFile, CancellationToken ct = default)
    {
        if (missingFile is not null && !FileNames.Contains(missingFile))
            return new(0, $"There is no render file '{missingFile}': the files are {string.Join(", ", FileNames)}");
        var madeByEveryRender = missingFile is not null && NeutralFileNames.Contains(missingFile);
        var now = time.GetUtcNow().UtcDateTime;
        var queued = await context.UserSpartanRenders
            .Where(r => r.State == UserSpartanRenderState.Done
                && (missingFile == null
                    || (!r.Files.Any(f => f.Name == missingFile) && (madeByEveryRender || r.Files.Any(f => f.Name == StanceBodyFile)))))
            .ExecuteUpdateAsync(u => u
                .SetProperty(r => r.State, UserSpartanRenderState.Requested)
                .SetProperty(r => r.RequestedAt, now)
                .SetProperty(r => r.LoadoutKey, (string?)null)
                .SetProperty(r => r.Asked, false)
                .SetProperty(r => r.Error, (string?)null), ct);
        return new(queued, null);
    }

    private async Task<Domain.Players.UserSpartanRender> AskForRender(int userId, DateTime now, CancellationToken ct)
    {
        var render = await context.UserSpartanRenders.FirstOrDefaultAsync(r => r.UserId == userId, ct);
        if (render is null)
        {
            render = new Domain.Players.UserSpartanRender { UserId = userId };
            context.UserSpartanRenders.Add(render);
        }
        render.State = UserSpartanRenderState.Requested;
        render.RequestedAt = now;
        // A person is waiting for this one: made before those the render job asks for on its own
        render.Asked = true;
        render.Error = null;
        return render;
    }
}

/// <summary>A user's rendered file, open for reading: let go of (its place in the database with it) once it is sent.</summary>
public sealed class SpartanFileContent(string contentType, DateTime? renderedAt, MatchDetails.CourtModelContent content) : IAsyncDisposable
{
    public string ContentType { get; } = contentType;
    /// <summary>When its render was made; null for none recorded.</summary>
    public DateTime? RenderedAt { get; } = renderedAt;
    public Stream Content => content.Content;

    public ValueTask DisposeAsync() => content.DisposeAsync();
}

/// <summary>The users' rendered Spartan files as they are kept, opened to be sent without being read whole first.</summary>
public interface ISpartanFiles
{
    /// <summary>The named file of the user's render; null when there is none.</summary>
    Task<SpartanFileContent?> OpenAsync(int userId, string name, CancellationToken ct);
}
