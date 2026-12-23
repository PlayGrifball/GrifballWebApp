using System.Text.Json;
using GrifballWebApp.Application.Database;
using GrifballWebApp.Domain.Halo;
using Microsoft.EntityFrameworkCore;

namespace GrifballWebApp.Application.MatchDetails;

/// <summary>A match's replay file as it is kept: compressed (<see cref="MatchReplay.ContentEncoding"/>), with its size
/// before compression and when it was decoded (its version: a later decode is another file).</summary>
public sealed record MatchReplayFile(byte[] Content, int Length, DateTime DecodedAt);

/// <summary>A court model's file, open for reading: let go of (its place in the database with it) once it is sent.</summary>
public sealed class CourtModelContent(Stream content, Func<ValueTask> release) : IAsyncDisposable
{
    public Stream Content { get; } = content;

    public async ValueTask DisposeAsync()
    {
        await Content.DisposeAsync();
        await release();
    }
}

/// <summary>The courts' 3D models as they are kept, opened to be sent without being read whole first.</summary>
public interface ICourtModelFiles
{
    /// <summary>The model (a GLB) of the court a map's version is, or with <paramref name="phone"/> its phone copy (the
    /// model itself when it has none); null when there is none (yet).</summary>
    Task<CourtModelContent?> OpenAsync(Guid mapAssetID, Guid mapVersionID, bool phone, CancellationToken ct);
}

/// <summary>The replays decoded from matches' theater films (docs/replays.md), for the match page's viewers.</summary>
public class MatchReplayService
{
    private readonly IApplicationDbContext _context;

    public MatchReplayService(IApplicationDbContext context)
    {
        _context = context;
    }

    /// <summary>The replay of the match; null for a match without one (no film, or one not decoded).</summary>
    public async Task<MatchReplayFile?> GetAsync(Guid matchID, CancellationToken ct = default)
    {
        var replay = await _context.MatchFilms
            .Where(f => f.MatchID == matchID && f.Replay != null && f.DecodedAt != null)
            .Select(f => new { f.Replay!.Content, f.Replay.Length, DecodedAt = f.DecodedAt!.Value })
            .FirstOrDefaultAsync(ct);
        return replay is null ? null : new MatchReplayFile(replay.Content, replay.Length, replay.DecodedAt);
    }

    /// <summary>What the match page says of the match's replay; null for a match without one.</summary>
    public async Task<MatchDetailsReplayDto?> DescribeAsync(Guid matchID, CancellationToken ct = default)
    {
        var replay = await _context.MatchFilms
            .Where(f => f.MatchID == matchID && f.Replay != null && f.DecodedAt != null)
            .Select(f => new
            {
                f.Replay!.Format,
                DecodedAt = f.DecodedAt!.Value,
                f.Replay.Court,
                f.Replay.MapAssetID,
                f.Replay.MapVersionID,
                HasCourtModel = _context.MapCourtModels.Any(m => m.MapAssetID == f.Replay.MapAssetID && m.MapVersionID == f.Replay.MapVersionID && m.File != null),
            })
            .FirstOrDefaultAsync(ct);
        return replay is null ? null : new MatchDetailsReplayDto
        {
            Format = replay.Format,
            DecodedAt = replay.DecodedAt,
            Court = ReadCourt(replay.Court),
            MapAssetID = replay.MapAssetID,
            MapVersionID = replay.MapVersionID,
            HasCourtModel = replay.HasCourtModel,
            Map = replay.MapAssetID is { } asset && replay.MapVersionID is { } version ? await DescribeMapAsync(asset, version, ct) : null,
        };
    }

    /// <summary>What Halo's map service said of a map's version, with its author's gamertag when the site knows them;
    /// null until it has been read.</summary>
    public async Task<MatchMapDto?> DescribeMapAsync(Guid mapAssetID, Guid mapVersionID, CancellationToken ct = default)
    {
        var info = await _context.MapInfos.AsNoTracking()
            .FirstOrDefaultAsync(m => m.AssetID == mapAssetID && m.VersionID == mapVersionID && m.Name != null, ct);
        if (info is null)
            return null;
        return new MatchMapDto
        {
            Name = info.Name!,
            Description = info.Description,
            AuthorGamertag = await AuthorGamertagAsync(info, ct),
            IsLatestVersion = info.IsLatest,
            WaypointUrl = info.WaypointUrl,
            ThumbnailUrl = info.ThumbnailUrl,
        };
    }

    /// <summary>
    /// What Halo said of the game mode's version a match was played in: its name, author and Waypoint page once read;
    /// marked not published when Halo has none (its author took it down: Waypoint has no page either); null until asked.
    /// </summary>
    public async Task<MatchModeDto?> DescribeModeAsync(Guid? modeAssetID, Guid? modeVersionID, CancellationToken ct = default)
    {
        if (modeAssetID is not { } asset || modeVersionID is not { } version)
            return null;
        var info = await _context.ModeInfos.AsNoTracking().FirstOrDefaultAsync(m => m.AssetID == asset && m.VersionID == version, ct);
        if (info is null)
            return null;
        if (info.Name is null)
            return new MatchModeDto { Published = false, AssetID = asset };
        return new MatchModeDto
        {
            Published = true,
            AssetID = asset,
            Name = info.Name,
            Description = info.Description,
            AuthorGamertag = await AuthorGamertagAsync(info, ct),
            IsLatestVersion = info.IsLatest,
            WaypointUrl = info.WaypointUrl,
        };
    }

    /// <summary>The gamertag of an asset's author when the site knows their Xbox account.</summary>
    private Task<string?> AuthorGamertagAsync(UgcInfo info, CancellationToken ct) => info.AuthorXuid is { } xuid
        ? _context.XboxUsers.Where(x => x.XboxUserID == xuid).Select(x => (string?)x.Gamertag).FirstOrDefaultAsync(ct)
        : Task.FromResult<string?>(null);

    /// <summary>
    /// When the 3D model of the court a map's version is was made (the file kept: one being made again is still the
    /// older one); null when there is none (yet). It names the file: a model made again is another.
    /// </summary>
    public Task<DateTime?> CourtModelRenderedAtAsync(Guid mapAssetID, Guid mapVersionID, CancellationToken ct = default)
        => _context.MapCourtModels
            .Where(m => m.MapAssetID == mapAssetID && m.MapVersionID == mapVersionID && m.File != null)
            .Select(m => m.RenderedAt)
            .FirstOrDefaultAsync(ct);

    /// <summary>
    /// A court as the page draws it, from the decoder's court file (JSON: <c>goals</c> each with <c>team</c>,
    /// <c>at</c> [x, y, z] and <c>radius</c>; <c>ball</c> [x, y, z]; <c>spawns</c> each with <c>team</c>, <c>at</c> and
    /// <c>initial</c>). Null for none, and for a file that isn't one.
    /// </summary>
    public static MatchReplayCourtDto? ReadCourt(string? court)
    {
        if (string.IsNullOrWhiteSpace(court))
            return null;
        try
        {
            using var document = JsonDocument.Parse(court);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return null;
            return new MatchReplayCourtDto
            {
                Goals = [.. Items(root, "goals").Select(goal => Spot(goal, "at") is { } at && Team(goal) is { } team
                    ? new MatchReplayGoalDto { Team = team, X = at.X, Y = at.Y, Z = at.Z, Radius = Number(goal, "radius") ?? 0 }
                    : null).OfType<MatchReplayGoalDto>()],
                Ball = Spot(root, "ball"),
                Spawns = [.. Items(root, "spawns").Select(spawn => Spot(spawn, "at") is { } at && Team(spawn) is { } team
                    ? new MatchReplaySpawnDto { Team = team, X = at.X, Y = at.Y, Z = at.Z, Initial = spawn.TryGetProperty("initial", out var initial) && initial.ValueKind == JsonValueKind.True }
                    : null).OfType<MatchReplaySpawnDto>()],
            };
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static IEnumerable<JsonElement> Items(JsonElement parent, string name)
        => parent.TryGetProperty(name, out var list) && list.ValueKind == JsonValueKind.Array
            ? list.EnumerateArray().Where(item => item.ValueKind == JsonValueKind.Object)
            : [];

    private static int? Team(JsonElement item)
        => item.TryGetProperty("team", out var team) && team.ValueKind == JsonValueKind.Number && team.TryGetInt32(out var id) ? id : null;

    private static double? Number(JsonElement item, string name)
        => item.TryGetProperty(name, out var number) && number.ValueKind == JsonValueKind.Number ? number.GetDouble() : null;

    /// <summary>The [x, y, z] under <paramref name="name"/>; null when it isn't three numbers.</summary>
    private static MatchReplaySpotDto? Spot(JsonElement parent, string name)
    {
        if (!parent.TryGetProperty(name, out var at) || at.ValueKind != JsonValueKind.Array || at.GetArrayLength() != 3)
            return null;
        var numbers = at.EnumerateArray().ToList();
        return numbers.TrueForAll(n => n.ValueKind == JsonValueKind.Number)
            ? new MatchReplaySpotDto { X = numbers[0].GetDouble(), Y = numbers[1].GetDouble(), Z = numbers[2].GetDouble() }
            : null;
    }
}
