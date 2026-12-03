using GrifballWebApp.Domain.Players;
using Microsoft.EntityFrameworkCore;
using System.Globalization;

namespace GrifballWebApp.Application.Identity;

internal static class XboxLoginQueries
{
    /// <summary>
    /// Whether an account other than <paramref name="userId"/> (and <paramref name="besides"/>, the holder being merged in) signs in
    /// with the Xbox account. An account is someone's by a login as much as by being their main: giving it to another user would
    /// take that sign-in from them, which only a sysadmin's own tie does.
    /// </summary>
    public static Task<bool> SignsInAnother(this IQueryable<UserLogin> logins, long xuid, int userId, int? besides, CancellationToken ct)
    {
        var key = xuid.ToString(CultureInfo.InvariantCulture);
        return logins.AnyAsync(l => l.LoginProvider == User.XboxLoginProvider && l.ProviderKey == key && l.UserId != userId && l.UserId != (besides ?? userId), ct);
    }
}
