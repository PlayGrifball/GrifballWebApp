using GrifballWebApp.Application.Database;
using GrifballWebApp.Domain.Players;
using GrifballWebApp.Domain.Shared;
using Microsoft.EntityFrameworkCore;

namespace GrifballWebApp.Application.XboxAccounts;

/// <summary>An Xbox account's stored image: its bytes and type, and when it was last checked (for the response's validators).</summary>
public sealed record XboxImageContent(byte[] Content, string ContentType, DateTime CheckedAt);

/// <summary>Reads the images the image jobs keep for Xbox accounts (gamer pictures and Halo emblems), so pages show them from the site.</summary>
public class XboxImageService
{
    private readonly IApplicationDbContext _context;

    public XboxImageService(IApplicationDbContext context)
    {
        _context = context;
    }

    /// <summary>The Xbox account a site user is tied to; null for a user with none (or no such user).</summary>
    public virtual async Task<long?> GetXboxUserIdOfAsync(int userID, CancellationToken ct = default)
        => await _context.Users.AsNoTracking().Where(u => u.Id == userID).Select(u => u.XboxUserID).FirstOrDefaultAsync(ct);

    /// <summary>
    /// Which stored image stands for the account: the one its user chose (the emblem when it has no user, or they chose
    /// nothing), else the other when that one is not stored; null when neither is.
    /// </summary>
    public virtual async Task<XboxUserImageKind?> GetShownKindAsync(long xboxUserID, ProfilePictureChoice? choice = null, CancellationToken ct = default)
    {
        choice ??= await _context.Users.AsNoTracking().Where(u => u.XboxUserID == xboxUserID).Select(u => (ProfilePictureChoice?)u.ProfilePicture).FirstOrDefaultAsync(ct);
        var kinds = choice == ProfilePictureChoice.GamerPicture
            ? new[] { XboxUserImageKind.GamerPicture, XboxUserImageKind.HaloEmblem }
            : [XboxUserImageKind.HaloEmblem, XboxUserImageKind.GamerPicture];
        var stored = await _context.XboxUserImages.AsNoTracking()
            .Where(i => i.XboxUserID == xboxUserID && i.Status == XboxUserImageStatus.Found && i.Content != null)
            .Select(i => i.Kind).ToListAsync(ct);
        return kinds.Cast<XboxUserImageKind?>().FirstOrDefault(k => stored.Contains(k!.Value));
    }

    /// <summary>The Xbox account a site user is tied to and the image they chose to show; null for a user with no account (or no such user).</summary>
    public virtual async Task<(long XboxUserID, ProfilePictureChoice Choice)?> GetAccountAndChoiceOfAsync(int userID, CancellationToken ct = default)
    {
        var user = await _context.Users.AsNoTracking().Where(u => u.Id == userID && u.XboxUserID != null)
            .Select(u => new { XboxUserID = u.XboxUserID!.Value, u.ProfilePicture }).FirstOrDefaultAsync(ct);
        return user is null ? null : (user.XboxUserID, user.ProfilePicture);
    }

    /// <summary>The site user an Xbox account is tied to and the image they chose; null when no user is tied to it.</summary>
    public virtual async Task<(int UserID, ProfilePictureChoice Choice)?> GetUserAndChoiceOfXboxAsync(long xboxUserID, CancellationToken ct = default)
    {
        var user = await _context.Users.AsNoTracking().Where(u => u.XboxUserID == xboxUserID)
            .Select(u => new { u.Id, u.ProfilePicture }).FirstOrDefaultAsync(ct);
        return user is null ? null : (user.Id, user.ProfilePicture);
    }

    /// <summary>When the user's Spartan headshot was rendered (its version); null when there is none. Reads no bytes.</summary>
    public virtual async Task<DateTime?> GetSpartanHeadshotVersionAsync(int userID, CancellationToken ct = default)
        => await _context.UserSpartanFiles.AsNoTracking()
            .Where(f => f.UserId == userID && f.Name == SpartanHeadshotName)
            .Select(f => (DateTime?)f.Render.RenderedAt)
            .FirstOrDefaultAsync(ct);

    /// <summary>The user's rendered Spartan headshot (the neutral stance); null when there is none.</summary>
    public virtual Task<XboxImageContent?> GetSpartanHeadshotAsync(int userID, CancellationToken ct = default)
        => GetSpartanFileAsync(userID, SpartanHeadshotName, ct);

    public const string SpartanHeadshotName = "neutral-head";
    private const string SpartanBodyName = "neutral-body";
    private const string SpartanStanceBodyName = "stance-body";

    /// <summary>The files of a rendered Spartan that can stand for a user who chose it, the one chosen first, then what shows
    /// when it isn't rendered; none for a choice that is no Spartan.</summary>
    private static string[] SpartanFilesFor(ProfilePictureChoice choice) => choice switch
    {
        ProfilePictureChoice.Spartan => [SpartanHeadshotName],
        ProfilePictureChoice.NeutralBody => [SpartanBodyName, SpartanHeadshotName],
        ProfilePictureChoice.StanceBody => [SpartanStanceBodyName, SpartanBodyName, SpartanHeadshotName],
        _ => [],
    };

    /// <summary>The image a user who chose their Spartan shows: which file of the render, and when it was rendered (its
    /// version); null when none that would do is rendered, or the choice is no Spartan. Reads no bytes.</summary>
    public virtual async Task<(string Name, DateTime RenderedAt)?> GetSpartanPictureAsync(int userID, ProfilePictureChoice choice, CancellationToken ct = default)
    {
        var wanted = SpartanFilesFor(choice);
        if (wanted.Length == 0)
            return null;
        var rendered = await _context.UserSpartanFiles.AsNoTracking()
            .Where(f => f.UserId == userID && wanted.Contains(f.Name) && f.Render.RenderedAt != null)
            .Select(f => new { f.Name, RenderedAt = f.Render.RenderedAt!.Value })
            .ToListAsync(ct);
        var shown = rendered.OrderBy(f => Array.IndexOf(wanted, f.Name)).FirstOrDefault();
        return shown is null ? null : (shown.Name, shown.RenderedAt);
    }

    /// <summary>A file of the user's rendered Spartan; null when there is none.</summary>
    public virtual async Task<XboxImageContent?> GetSpartanFileAsync(int userID, string name, CancellationToken ct = default)
    {
        var file = await _context.UserSpartanFiles.AsNoTracking()
            .Where(f => f.UserId == userID && f.Name == name)
            .Select(f => new { f.Content, f.ContentType, RenderedAt = f.Render.RenderedAt })
            .FirstOrDefaultAsync(ct);
        return file is null ? null : new XboxImageContent(file.Content, file.ContentType, file.RenderedAt ?? DateTime.UnixEpoch);
    }

    /// <summary>The picture a site user chose; null when there is no such user.</summary>
    public virtual async Task<ProfilePictureChoice?> GetChoiceOfAsync(int userID, CancellationToken ct = default)
        => await _context.Users.AsNoTracking().Where(u => u.Id == userID).Select(u => (ProfilePictureChoice?)u.ProfilePicture).FirstOrDefaultAsync(ct);

    /// <summary>When the account's stored image of that kind was last checked (its version); null when none is stored. Reads no bytes.</summary>
    public virtual async Task<DateTime?> GetCheckedAtAsync(long xboxUserID, XboxUserImageKind kind, CancellationToken ct = default)
        => await _context.XboxUserImages.AsNoTracking()
            .Where(i => i.XboxUserID == xboxUserID && i.Kind == kind && i.Status == XboxUserImageStatus.Found && i.Content != null)
            .Select(i => (DateTime?)i.CheckedAt)
            .FirstOrDefaultAsync(ct);

    /// <summary>The account's stored image of that kind; null when none is stored (not fetched yet, or Xbox has none).</summary>
    public virtual async Task<XboxImageContent?> GetAsync(long xboxUserID, XboxUserImageKind kind, CancellationToken ct = default)
    {
        var image = await _context.XboxUserImages.AsNoTracking()
            .Where(i => i.XboxUserID == xboxUserID && i.Kind == kind && i.Status == XboxUserImageStatus.Found && i.Content != null)
            .Select(i => new { i.Content, i.ContentType, i.CheckedAt })
            .FirstOrDefaultAsync(ct);
        return image is null ? null : new XboxImageContent(image.Content!, image.ContentType ?? "application/octet-stream", image.CheckedAt);
    }
}
