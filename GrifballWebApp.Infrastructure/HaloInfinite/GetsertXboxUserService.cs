using GrifballWebApp.Domain.Players;
using Microsoft.EntityFrameworkCore;
using Surprenant.Grunt.Core;
using GrifballWebApp.Application.HaloInfinite;
using GrifballWebApp.Application.Queries;
using Microsoft.Extensions.Logging;

namespace GrifballWebApp.Infrastructure.HaloInfinite;

public class GetsertXboxUserService : IGetsertXboxUserService
{
    private readonly ILogger<GetsertXboxUserService> _logger;
    private readonly GrifballContext _grifballContext;
    private readonly IHaloInfiniteClient _haloInfiniteClient;
    private readonly TimeProvider _timeProvider;
    public GetsertXboxUserService(ILogger<GetsertXboxUserService> logger, GrifballContext context, IHaloInfiniteClient haloInfiniteClient, TimeProvider timeProvider)
    {
        _timeProvider = timeProvider;
        _logger = logger;
        _grifballContext = context;
        _haloInfiniteClient = haloInfiniteClient;
    }

    public async Task<(XboxUser?, string?)> GetsertXboxUserByGamertag(string gamertag, CancellationToken ct = default)
    {
        var xboxUser = await _grifballContext.XboxUsers
            .Include(x => x.User) // Include user so we know if the gamertag is already associated with a user
            .Where(x => x.Gamertag == gamertag)
            // An account Halo no longer resolves is not who holds the gamertag now: Halo says who does
            .HoldingTheirGamertag(_grifballContext)
            .FirstOrDefaultAsync(ct);

        if (xboxUser is not null)
            return (xboxUser, null);

        var response = await _haloInfiniteClient.UserByGamertag(gamertag);

        if (response is null || response.Result is null || string.IsNullOrEmpty(response.Result.gamertag))
        {
            return (null, "Did not find that gamertag");
        }

        var parsed = long.TryParse(response.Result.xuid, out var xboxUserID);

        if (parsed is false)
            return (null, "Failed to parse xuid. Contact sysadmin");

        // Not found by gamertag, but the account may be known under the name it had before it was renamed: it is the
        // same xuid, so the stored gamertag is brought up to date instead of inserting the xuid again.
        var renamed = await _grifballContext.XboxUsers
            .Include(x => x.User)
            .WithPastGamertags()
            .Where(x => x.XboxUserID == xboxUserID)
            .FirstOrDefaultAsync(ct);
        if (renamed is not null)
        {
            // The name it had goes into its gamertag history (XboxUser.Renamed). XboxUsers' own row history has the old name
            // too, but the gamertag history is the one place every way of knowing a past gamertag meets (renames, approved
            // claims, sysadmins' entries), normalized and bounded by LastSeen, which the import and set-gamertag match
            // against alike on both databases; reading renames from the row history alone would mean two sources with
            // different shapes for one question.
            renamed.Renamed(response.Result.gamertag, _timeProvider.GetUtcNow().UtcDateTime);
            // Halo has just resolved the account, so it is no longer one Halo cannot resolve (when it was checked stays)
            var unresolved = await _grifballContext.XboxUserGamertagChecks.FirstOrDefaultAsync(c => c.XboxUserID == xboxUserID && c.NoLongerResolves, ct);
            unresolved?.Checked(unresolved.CheckedAt, resolved: true);
            await _grifballContext.SaveChangesAsync(ct);
            return (renamed, null);
        }

        var newXboxUser = XboxUser.FromXbox(xboxUserID, response.Result.gamertag);

        _grifballContext.XboxUsers.Add(newXboxUser);
        await _grifballContext.SaveChangesAsync(ct);

        return (newXboxUser, null);
    }

    public async Task<XboxUser[]> GetsertXboxUsersByXuid(long[] xuid, CancellationToken ct = default)
    {
        var existing = await _grifballContext.XboxUsers
            .Where(x => xuid.Contains(x.XboxUserID))
            .ToArrayAsync(ct);

        var missing = xuid
            .Where(x => !existing.Select(x => x.XboxUserID).Contains(x))
            .ToArray();

        if (missing.Length == 0)
            return existing;

        // Prep the XUIDs as strings for the API call
        var xuidStr = xuid
            .Except(existing.Select(x => x.XboxUserID)) // But do not query for existing users.
            .Select(x => x.ToString());
        var users = await _haloInfiniteClient.Users(xuidStr);

        if (users.Result is null)
            throw new Exception("Failed to resolve gamertag: " + HaloErrors.Describe(users.Error?.Message));

        // A user Halo gives with a blank gamertag is as good as missing: no account is stored without one (XboxUser.FromXbox)
        var stillMissing = missing
            .Where(x => !users.Result.Any(u => u.xuid == x.ToString() && !string.IsNullOrWhiteSpace(u.gamertag)))
            .ToArray();

        if (stillMissing.Length > 0)
            throw new Exception("Failed to find the following xbox users: " + string.Join(',', stillMissing));

        var newXboxUsers = new List<XboxUser>();
        foreach (var user in users.Result)
        {
            var newXboxUser = XboxUser.FromXbox(long.Parse(user.xuid), user.gamertag);
            _grifballContext.XboxUsers.Add(newXboxUser);
            newXboxUsers.Add(newXboxUser);
        }
        
        await _grifballContext.SaveChangesAsync(ct);

        return existing.Concat(newXboxUsers).ToArray();
    }

    public async Task<XboxUser> GetsertXboxUserByXuid(long xuid, CancellationToken ct = default)
    {
        var xboxUser = await _grifballContext.XboxUsers
            .Where(x => x.XboxUserID == xuid)
            .FirstOrDefaultAsync(ct);

        if (xboxUser is not null)
            return xboxUser;

        var xuidStr = xuid.ToString();//.AddXUIDWrapper();
        var users = await _haloInfiniteClient.Users([xuidStr]);

        if (users.Result is null)
            throw new Exception("Failed to resolve gamertag: " + HaloErrors.Describe(users.Error?.Message));
        // A blank gamertag is as good as missing: no account is stored without one (XboxUser.FromXbox)
        var user = users.Result.FirstOrDefault(u => u.xuid == xuidStr && !string.IsNullOrWhiteSpace(u.gamertag));
        if (user is null)
        {
            _logger.LogError("Gamertag {XUID} not found", xuid);
            throw new Exception("Failed to find user");
        }

        var newXboxUser = XboxUser.FromXbox(xuid, user.gamertag);

        _grifballContext.XboxUsers.Add(newXboxUser);
        await _grifballContext.SaveChangesAsync(ct);

        return newXboxUser;
    }
}
