using GrifballWebApp.Application.Database;
using GrifballWebApp.Domain.Players;
using Microsoft.EntityFrameworkCore;

namespace GrifballWebApp.Application.Queries;

/// <summary>
/// How an <see cref="XboxUser"/> and its past gamertags (<see cref="XboxGamertagHistory"/>) are read. They are recorded
/// and removed only through the account; the readers (the import's matching, profiles, leaderboards, search, claims) read
/// them untracked through <see cref="PastGamertags"/>. An account whose past gamertags weren't loaded finds none of them, so
/// every method of the account that changes them gets an account loaded through <see cref="WithPastGamertags"/>.
/// </summary>
public static class XboxUserQueries
{
    /// <summary>The account with its past gamertags: all its gamertag methods need (<see cref="XboxUser.Renamed"/>,
    /// <see cref="XboxUser.RecordPastGamertag"/>, <see cref="XboxUser.RemovePastGamertag"/>).</summary>
    public static IQueryable<XboxUser> WithPastGamertags(this IQueryable<XboxUser> xboxUsers) => xboxUsers.Include(x => x.PastGamertags);

    /// <summary>Every account's past gamertags, to read: <c>context.XboxUsers.PastGamertags()</c>.</summary>
    public static IQueryable<XboxGamertagHistory> PastGamertags(this IQueryable<XboxUser> xboxUsers) => xboxUsers.SelectMany(x => x.PastGamertags).AsNoTracking();

    /// <summary>
    /// The XUIDs of the accounts Halo no longer resolves (<see cref="XboxUserGamertagCheck.NoLongerResolves"/>): their stored
    /// gamertag is stale, and may by now be another account's. Such an account is no holder of its gamertag.
    /// </summary>
    public static IQueryable<long> NoLongerResolving(this IApplicationDbContext context)
        => context.XboxUserGamertagChecks.Where(c => c.NoLongerResolves).Select(c => c.XboxUserID);

    /// <summary>The accounts that hold their stored gamertag: not one Halo no longer resolves. For whatever ties, claims or creates by
    /// a gamertag: with none holding it, no account is its holder.</summary>
    public static IQueryable<XboxUser> HoldingTheirGamertag(this IQueryable<XboxUser> accounts, IApplicationDbContext context)
    {
        var stale = context.NoLongerResolving();
        return accounts.Where(x => !stale.Contains(x.XboxUserID));
    }

    /// <summary>
    /// <paramref name="accounts"/> without the ones Halo no longer resolves that another account holds the gamertag of: the one that
    /// holds it wins. A flagged account nobody else shares its gamertag with stays, so a lookup or a list can still show it. For
    /// callers that only display or look up, never tie, claim or create (those take <see cref="HoldingTheirGamertag"/>).
    /// </summary>
    public static IQueryable<XboxUser> UnlessAnotherHoldsTheGamertag(this IQueryable<XboxUser> accounts, IApplicationDbContext context)
    {
        var stale = context.NoLongerResolving();
        var all = context.XboxUsers;
        return accounts.Where(x => !stale.Contains(x.XboxUserID) || !all.Any(y => y.Gamertag == x.Gamertag && !stale.Contains(y.XboxUserID)));
    }
}
