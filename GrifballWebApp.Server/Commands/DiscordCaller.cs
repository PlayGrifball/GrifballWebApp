using DiscordInterface.Generated;
using GrifballWebApp.Application.Identity;
using GrifballWebApp.Application.Seasons;
using GrifballWebApp.Application.Tools;
using GrifballWebApp.Infrastructure;
using GrifballWebApp.Infrastructure.Discord;
using Microsoft.EntityFrameworkCore;
using NetCord;
using NetCord.Rest;

namespace GrifballWebApp.Server.Commands;

/// <summary>The app user who ran a command: the one linked to their Discord account, with their Xbox account (its XUID and
/// gamertag) and site roles.</summary>
public sealed record CallerUser(int UserID, long XboxUserID, string Gamertag, IReadOnlyList<string> Roles)
{
    /// <summary>Whether the user has one of <paramref name="roles"/>; with none given, anyone does.</summary>
    public bool IsInAnyRole(IReadOnlyCollection<string> roles) => SiteRoles.IsInAnyRole(Roles, roles);

    /// <summary>Who the agents' tools run as for this caller: their account and roles.</summary>
    public ToolCaller AsToolCaller() => new(UserID, Roles);
}

/// <summary>
/// Who may run a command that isn't open to everyone. The bot has no rules of its own: the caller is the app user linked
/// to their Discord account, held to the site's roles (the controllers' <c>[Authorize(Roles = ...)]</c>) and then to the
/// shared service's rules. A Discord user with no account or gamertag gets the Verify Gamertag button, the queue's flow.
/// Commands open to everyone on the site (<c>[AllowAnonymous]</c>) don't come here: they need no account.
/// </summary>
public class DiscordCaller
{
    public const string NoGamertag = "Your gamertag must be verified first: use the button below, or /verify.";

    /// <summary>The Verify Gamertag button, offered with <see cref="NoGamertag"/>.</summary>
    private static readonly ActionRowProperties[] SetGamertagButton = [new ActionRowProperties([new ButtonProperties(DiscordButtonContants.SetGamertag, "Verify Gamertag", ButtonStyle.Primary)])];

    /// <summary>The roles the site's controllers name.</summary>
    public static class Roles
    {
        public const string Player = SiteRoles.Player;
        public const string Commissioner = SiteRoles.Commissioner;
        public const string Sysadmin = SiteRoles.Sysadmin;

        public static readonly string[] Anyone = [];
        public static readonly IReadOnlyList<string> Staff = SiteRoles.Staff;
        public static readonly string[] CommissionerOnly = [Commissioner];
        public static readonly string[] SysadminOnly = [Sysadmin];
        public static readonly string[] PlayerOrSysadmin = [Player, Sysadmin];
    }

    private readonly GrifballContext _context;

    public DiscordCaller(GrifballContext context)
    {
        _context = context;
    }

    /// <summary>The user linked to this Discord account, with their gamertag and roles; null when none is, or they have no gamertag.</summary>
    public async Task<CallerUser?> Find(ulong discordUserId, CancellationToken ct = default)
        => await Linked(discordUserId, ct) is { XboxUserID: { } xuid, Gamertag: { } gamertag } user ? new CallerUser(user.Id, xuid, gamertag, user.RoleNames) : null;

    /// <summary>
    /// Who the agents' tools run as for this Discord user (the bot's chat): their linked site account with its roles, gamertag or
    /// not, or <see cref="ToolCaller.Anonymous"/> when none is linked. Counts as signed in (<see cref="ToolCaller.SignedIn"/>, a
    /// chat model that is only for one) whenever the account is real, gamertag or not: it exists only through an admin setting it or a
    /// site sign-in with Discord, either of which signs them in on the site too. Only a dummy user (a historical import's
    /// placeholder) doesn't count. The same account a paid reply would be charged to either way, so this only widens who sees
    /// the model, never who may spend.
    /// </summary>
    public async Task<ToolCaller> AsToolCaller(ulong discordUserId, CancellationToken ct = default)
        => await Linked(discordUserId, ct) is { } user
            ? new ToolCaller(user.Id, user.RoleNames) { SignedIn = !user.IsDummyUser }
            : ToolCaller.Anonymous;

    /// <summary>
    /// Which seasons this Discord user sees in a reply only they read (<see cref="SeasonVisibility.For(IReadOnlyCollection{string})"/>):
    /// their linked account's roles; the public's with none linked.
    /// </summary>
    public async Task<SeasonViewer> Viewer(ulong discordUserId, CancellationToken ct = default)
        => SeasonVisibility.For((IReadOnlyCollection<string>?)(await Linked(discordUserId, ct))?.RoleNames ?? []);

    /// <summary>The site account linked to a Discord user: its ID, Xbox account (if it has one), whether it's a dummy user (a
    /// historical import placeholder, never really signed in), and roles.</summary>
    private sealed record LinkedUser(int Id, long? XboxUserID, string? Gamertag, bool IsDummyUser, List<string> RoleNames);

    /// <summary>
    /// The site account linked to this Discord user, if any (<see cref="Find"/> and <see cref="AsToolCaller"/> both read it): the
    /// one that holds it as its Discord id, else one that signs in with it (a second Discord account on one site account, which
    /// the link refuses to store but the login keeps).
    /// </summary>
    private Task<LinkedUser?> Linked(ulong discordUserId, CancellationToken ct)
    {
        var id = (long)discordUserId;
        var key = discordUserId.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return _context.Users
            .AsNoTracking()
            .Where(x => x.DiscordUserID == id
                || _context.UserLogins.Any(l => l.UserId == x.Id && l.LoginProvider == DiscordAccountLinkService.DiscordProvider && l.ProviderKey == key))
            .OrderByDescending(x => x.DiscordUserID == id)
            .ThenBy(x => x.IsDummyUser)
            .Select(x => new LinkedUser(x.Id, x.XboxUserID, x.XboxUser != null ? x.XboxUser.Gamertag : null, x.IsDummyUser, x.UserRoles.Select(r => r.Role.Name!).ToList()))
            .FirstOrDefaultAsync(ct);
    }

    /// <summary>
    /// The caller, when they have an account with a gamertag and one of <paramref name="roles"/> (none: any account will do).
    /// Otherwise null, and they were told why in the reply. Call it after deferring: the lookup must not hold up Discord's
    /// 3 seconds, so the reply is deferred ephemerally first (only the caller sees why).
    /// </summary>
    public async Task<CallerUser?> Require(IDiscordInteractionContext context, IReadOnlyCollection<string> roles)
    {
        var user = await Find(context.Interaction.User.Id);
        if (user is null)
        {
            await context.Interaction.ModifyResponseAsync(x => x.WithContent(NoGamertag)
                .WithComponents(SetGamertagButton));
            return null;
        }

        if (!user.IsInAnyRole(roles))
        {
            await context.Reply(MissingRole(roles));
            return null;
        }

        return user;
    }

    /// <summary>
    /// <see cref="Require"/> for a command whose first response is a modal, so nothing was deferred: a refusal is a new
    /// ephemeral reply.
    /// </summary>
    public async Task<CallerUser?> RequireBeforeResponding(IDiscordInteractionContext context, IReadOnlyCollection<string> roles)
    {
        var user = await Find(context.Interaction.User.Id);
        if (user is not null && user.IsInAnyRole(roles))
            return user;
        await context.Interaction.SendResponseAsync(InteractionCallback.Message(new()
        {
            Content = user is null ? NoGamertag : MissingRole(roles),
            Flags = MessageFlags.Ephemeral,
            Components = user is null ? SetGamertagButton : null,
        }));
        return null;
    }

    /// <summary>The reply to a caller without the role: the site would answer 403.</summary>
    public static string MissingRole(IReadOnlyCollection<string> roles) => SiteRoles.MissingRole(roles);
}
