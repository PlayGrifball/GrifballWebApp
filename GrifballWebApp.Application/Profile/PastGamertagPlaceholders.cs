using GrifballWebApp.Application.Database;
using GrifballWebApp.Application.Historical;
using GrifballWebApp.Application.Queries;
using GrifballWebApp.Domain.Archive;
using GrifballWebApp.Domain.Players;
using Microsoft.EntityFrameworkCore;

namespace GrifballWebApp.Application.Profile;

internal static class PastGamertagPlaceholders
{
    /// <summary>
    /// Placeholders (historical:&lt;gamertag&gt;) of gamertags the user's Xbox account is known to have had are merged
    /// when the seasons of their rows fit the account's history (it hadn't let go of the gamertag yet) and no other
    /// account's history claims the gamertag for that time. Any other placeholder only shares a name with the account
    /// (someone else may have used it years ago): a sysadmin decides, through a pending claim. Runs once the user owns the
    /// XUID, whether it was free or a placeholder of the import held it. All in the caller's transaction: one merge that
    /// can't be made undoes them all. Returns an error for the user, or null. A claim a sysadmin rejected is made again only when
    /// <paramref name="evenIfRejected"/>: the person asked for the account anew, not a sign-in that found it theirs once more.
    /// </summary>
    public static async Task<string?> Reconcile(IApplicationDbContext context, GamertagMatching matching, IUserMergeService merges,
        int userID, XboxUser xboxUser, MergeTrigger trigger, CancellationToken ct, bool evenIfRejected = true)
    {
        var pastGamertags = await context.XboxUsers.PastGamertags().Where(h => h.XboxUserID == xboxUser.XboxUserID).ToListAsync(ct);
        foreach (var past in pastGamertags)
        {
            var placeholder = await matching.PlaceholderAsync(past.Gamertag, untiedOnly: true, ct);
            if (placeholder is null || placeholder.Id == userID)
                continue;
            if (!await matching.FitsTheHistoryAsync(placeholder.Id, past, ct))
            {
                await matching.ClaimAsync(GamertagClaimKind.SetGamertag, xboxUser.XboxUserID, past.Gamertag, placeholder.Id, null, null, evenIfRejected, ct);
                continue;
            }
            try
            {
                await merges.Merge(userID, placeholder.Id, MergeOptions.For(trigger, $"past gamertag {past.Gamertag}", userID), ct);
            }
            catch (MergeConflictException e)
            {
                return "That gamertag's placeholder account could not be merged into yours: " + e.Message + " Contact a commissioner.";
            }
            catch (MergeDeniedToAccessTokenException e)
            {
                return e.Message;
            }
        }

        var namesake = await matching.PlaceholderAsync(xboxUser.Gamertag, untiedOnly: true, ct);
        if (namesake is not null && namesake.Id != userID)
            await matching.ClaimAsync(GamertagClaimKind.SetGamertag, xboxUser.XboxUserID, xboxUser.Gamertag, namesake.Id, null, null, evenIfRejected, ct);
        return null;
    }
}
