using GrifballWebApp.Domain.LateLeague;
using GrifballWebApp.Domain.League;
using GrifballWebApp.Domain.Shared;
using System.Linq.Expressions;
using Microsoft.AspNetCore.Identity;

namespace GrifballWebApp.Domain.Players;

/// <summary>
/// A person's account, or a dummy user standing in for a player who never signed up (the import's placeholders). Identity's
/// own fields (user name, email, password, lockout) are Identity's and stay as it defines them; the app's own fields change
/// only through the methods below. The root of the game versions the user played (<see cref="UserExperience"/>). Its moves:
/// <list type="bullet">
/// <item>made by <see cref="Register"/> (a person) or <see cref="ImportPlaceholder"/> (a dummy user for a gamertag);</item>
/// <item>tied to an Xbox account and untied (<see cref="TieToXbox(XboxUser)"/>, <see cref="UntieXbox"/>), and a dummy user
/// made a real one or back (<see cref="BecomeRealUser"/>, <see cref="BecomeDummy"/>): the placeholder's lifecycle;</item>
/// <item>linked to a Discord account (<see cref="LinkDiscord(long)"/>), a region chosen (<see cref="ChooseRegion"/>), a
/// display name given (<see cref="Rename"/>);</item>
/// <item>a Late League result recorded (<see cref="RecordLateLeagueWin"/>, <see cref="RecordLateLeagueLoss"/>), and a low
/// priority given or lifted (<see cref="SetLowPriority"/>);</item>
/// <item>a merge taking the source's accounts, record and experiences (<see cref="TakeXboxFrom"/>,
/// <see cref="TakeDiscordFrom"/>, <see cref="TakeLateLeagueRecordFrom"/>, <see cref="TakeExperiencesFrom"/>).</item>
/// </list>
/// A region is set with who chose it (CK_Auth_Users_KnownRegionSource, CK_Auth_Users_RegionHasSource); the Late League
/// record is never negative, has one streak at a time, and no streak longer than its wins or losses
/// (CK_Auth_Users_LateLeagueRecord).
/// </summary>
[AggregateRoot]
public class User : IdentityUser<int>, IAuditStamp, IHasDomainEvents
{
    public const int DisplayNameMaxLength = 30;
    /// <summary>A new player's Late League MMR.</summary>
    public const int StartingMMR = 1000;
    /// <summary>The most MMR one staff adjustment moves, up or down (<see cref="AdjustMmr"/>).</summary>
    public const int MaxMmrAdjustment = 500;
    /// <summary>The most Late League games a low priority lasts (<see cref="SetLowPriority"/>).</summary>
    public const int MaxLowPriorityGames = 50;

    /// <summary>For EF. A user begins through <see cref="Register"/> or <see cref="ImportPlaceholder"/>.</summary>
    private User() => SecurityStamp = Guid.NewGuid().ToString();

    /// <summary>
    /// A person's account: signed up on the site (with a password or an external login), or made by a sysadmin or the bot.
    /// Not a dummy user, and tied to nothing; Identity's <c>UserManager</c> saves it.
    /// </summary>
    public static User Register(string userName, string? email = null, string? displayName = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userName);
        var user = new User { UserName = userName, Email = email };
        user.Rename(displayName);
        return user;
    }

    /// <summary>
    /// The dummy user the import stands in for a gamertag (<see cref="ImportPlaceholderPrefix"/>): shown by the gamertag (cut
    /// to what a display name holds), and tied to the Xbox account that holds it now when one is known and no user holds
    /// it. Saved straight to the context, not by Identity, so its normalized name is set here. It has the login of that
    /// Xbox account, for its person to sign in and take it over (<see cref="BecomeRealUser"/>), unless
    /// <paramref name="signInTaken"/>: someone signs in with the account already.
    /// </summary>
    public static User ImportPlaceholder(string userName, string gamertag, long? xboxUserID, bool signInTaken = false)
    {
        if (PlaceholderGamertagOf(userName) is null)
            throw new ArgumentException($"An import placeholder's user name begins {ImportPlaceholderPrefix}", nameof(userName));
        ArgumentException.ThrowIfNullOrWhiteSpace(gamertag);
        var user = new User
        {
            UserName = userName,
            NormalizedUserName = userName.ToUpperInvariant(),
            DisplayName = gamertag.Length > DisplayNameMaxLength ? gamertag[..DisplayNameMaxLength] : gamertag,
            IsDummyUser = true,
            XboxUserID = xboxUserID,
        };
        if (!signInTaken)
            user.SignInWithMains();
        user.Changed();
        return user;
    }

    /// <summary>
    /// A user in any state, past the rules: for tests, which seed users as the app leaves them (and old rows for the
    /// migration tests). Identity's fields too, so a test makes one in one expression.
    /// </summary>
    internal static User Seed(string? userName = null, string? displayName = null, bool isDummyUser = false, XboxUser? xboxUser = null,
        long? xboxUserID = null, DiscordUser? discordUser = null, long? discordUserID = null, int? regionID = null, RegionSource? regionSource = null,
        int mmr = StartingMMR, int wins = 0, int losses = 0, int winStreak = 0, int lossStreak = 0, int id = 0, string? normalizedUserName = null,
        string? email = null, string? passwordHash = null)
        => new User()
        {
            Id = id,
            UserName = userName,
            NormalizedUserName = normalizedUserName,
            Email = email,
            PasswordHash = passwordHash,
            DisplayName = displayName,
            IsDummyUser = isDummyUser,
            XboxUser = xboxUser,
            XboxUserID = xboxUserID ?? xboxUser?.XboxUserID,
            DiscordUser = discordUser,
            DiscordUserID = discordUserID ?? discordUser?.DiscordUserID,
            RegionID = regionID,
            RegionSource = regionSource,
            MMR = mmr,
            Wins = wins,
            Losses = losses,
            WinStreak = winStreak,
            LossStreak = lossStreak,
        }.AsSeeded();

    /// <summary>A seeded user as the app would leave it: with the logins of its main accounts.</summary>
    private User AsSeeded()
    {
        SignInWithMains();
        return this;
    }

    /// <summary>A Late League record as a test needs it, past the rules: what is not given stays.</summary>
    internal void SeedLateLeagueRecord(int? mmr = null, int? wins = null, int? losses = null, int? winStreak = null, int? lossStreak = null)
    {
        MMR = mmr ?? MMR;
        Wins = wins ?? Wins;
        Losses = losses ?? Losses;
        WinStreak = winStreak ?? WinStreak;
        LossStreak = lossStreak ?? LossStreak;
    }

    /// <summary>A game version the user played, for tests (the app has no move that adds one yet).</summary>
    internal void SeedExperience(int gameVersionID) => _personExperiences.Add(new UserExperience(gameVersionID));

    // Nothing outside the user sets its own fields, foreign keys or navigations: only its methods below, and EF (which uses
    // the private setters). Identity's fields (inherited) are Identity's.
    public int? RegionID { get; private set; }
    public Region? Region { get; private set; }
    /// <summary>Who set <see cref="RegionID"/>, set whenever it is: the import never overwrites a region the user or a
    /// sysadmin chose.</summary>
    public RegionSource? RegionSource { get; private set; }
    public string? DisplayName { get; private set; }
    public bool IsDummyUser { get; private set; }
    /// <summary>Which Xbox image shows for the user: their Spartan headshot unless they chose another (<see cref="ChooseProfilePicture"/>).</summary>
    public ProfilePictureChoice ProfilePicture { get; private set; } = ProfilePictureChoice.Spartan;
    /// <summary>The colors and font the user chose for the site (<see cref="ChooseTheme"/>), as JSON the Application validates; null until they chose.</summary>
    public string? Theme { get; private set; }
    public const int ThemeMaxLength = 500;

    /// <summary>The prefix of an import placeholder's user name: a dummy user the historical import stands in for a
    /// gamertag with ("historical:Name"), until it is claimed or tied to the Xbox account that holds the gamertag now.
    /// Identity's allowed user name characters have no colon or space, so no account made by signing up can ever collide
    /// with one.</summary>
    public const string ImportPlaceholderPrefix = "historical:";

    // Declared before the expression that reads it, so the nullable analysis knows it is set there
    private static readonly string UpperImportPlaceholderPrefix = ImportPlaceholderPrefix.ToUpperInvariant();

    /// <summary><see cref="IsImportPlaceholder"/> as an expression a query can translate: case-insensitive on the prefix
    /// as it is, on every database (whose own LIKE differs). #301.</summary>
    // A query expression: EF translates ToUpper().StartsWith(string) on every provider, but not the StringComparison overloads
#pragma warning disable CA1862
    public static readonly Expression<Func<User, bool>> IsImportPlaceholderExpression = u =>
        u.IsDummyUser && u.XboxUserID == null && u.UserName != null && u.UserName.ToUpper().StartsWith(UpperImportPlaceholderPrefix);

    /// <summary>
    /// An Xbox placeholder as it was made (GamertagMatching.EnsureXboxPlaceholdersAsync) and left alone since (still shown by the
    /// gamertag it was made with, though its account has been renamed): a dummy user
    /// named with <see cref="ImportPlaceholderPrefix"/> (any case), holding an Xbox account, shown by that account's gamertag,
    /// with no Discord link, email, password, region or lockout, and never edited (<see cref="ModifiedByID"/> unset). Anything
    /// more (an archive or merge link, a sign-in, a sysadmin's rename or edit) makes it someone's. For queries.
    /// </summary>
    public static readonly Expression<Func<User, bool>> IsUntouchedXboxPlaceholderExpression = u =>
        u.IsDummyUser && u.XboxUserID != null && u.UserName != null && u.UserName.ToUpper().StartsWith(UpperImportPlaceholderPrefix)
        && u.DiscordUserID == null && u.Email == null && u.PasswordHash == null && u.RegionID == null && u.LockoutEnd == null
        && u.ModifiedByID == null && (u.DisplayName == null || u.DisplayName == u.XboxUser!.Gamertag
            || u.XboxUser!.PastGamertags.Any(h => h.Gamertag == u.DisplayName));
#pragma warning restore CA1862

    /// <summary>An import placeholder not yet tied to an Xbox account: the one definition, for a loaded user. Inside a
    /// query lambda use <see cref="IsImportPlaceholderExpression"/>, so it translates to SQL. Not a column. #301.</summary>
    public bool IsImportPlaceholder => IsDummyUser && XboxUserID is null && PlaceholderGamertagOf(UserName) is not null;

    /// <summary>A placeholder of the import, which its person takes over by signing in. A dummy user a sysadmin marked is not one:
    /// it is an account of its own. Not a column.</summary>
    public bool IsPlaceholderToTakeOver => IsDummyUser && PlaceholderGamertagOf(UserName) is not null;

    /// <summary>The gamertag an import placeholder's user name is for: "historical:Name" is "Name", and so is
    /// "historical:Name:123" (an Xbox account's own placeholder, named after its XUID too when the plain name is taken: the
    /// one suffix the app adds). An archive name keeps its own colons ("historical:Dr:Who" is "Dr:Who"). Null for anyone
    /// else, whose user name is their login name, never shown. Case-insensitive on the prefix. #301.</summary>
    public static string? PlaceholderGamertagOf(string? userName)
    {
        if (userName is null || !userName.StartsWith(ImportPlaceholderPrefix, StringComparison.OrdinalIgnoreCase))
            return null;
        var name = userName[ImportPlaceholderPrefix.Length..];
        var suffix = name.LastIndexOf(':');
        return suffix > 0 && suffix < name.Length - 1 && name[(suffix + 1)..].All(char.IsAsciiDigit) ? name[..suffix] : name;
    }

    public long? XboxUserID { get; private set; }
    public XboxUser? XboxUser { get; private set; }
    public long? DiscordUserID { get; private set; }
    public DiscordUser? DiscordUser { get; private set; }
    // Read-only: other aggregates (a team, a season's signups) and Identity add these rows, never through the user (EF uses
    // the fields)
    public IReadOnlyCollection<TeamPlayer> TeamPlayers => _teamPlayers;
    private readonly HashSet<TeamPlayer> _teamPlayers = [];
    /// <summary>The game versions the user played: part of the user, changed only through its methods.</summary>
    public IReadOnlyCollection<UserExperience> PersonExperiences => _personExperiences;
    private readonly HashSet<UserExperience> _personExperiences = [];
    public IReadOnlyCollection<SeasonSignup> SeasonSignups => _seasonSignups;
    private readonly HashSet<SeasonSignup> _seasonSignups = [];
    public IReadOnlyCollection<UserRole> UserRoles => _userRoles;
    private readonly HashSet<UserRole> _userRoles = [];
    public IReadOnlyCollection<UserLogin> UserLogins => _userLogins;
    private readonly HashSet<UserLogin> _userLogins = [];
    public IReadOnlyCollection<UserClaim> UserClaims => _userClaims;
    private readonly HashSet<UserClaim> _userClaims = [];

    // Late League:
    public QueuedPlayer? QueuedPlayer { get; private set; }
    /// <summary>Read-only: a matched player is made by its match (<see cref="MatchedMatch"/>).</summary>
    public IReadOnlyCollection<MatchedPlayer> MatchedPlayers => _matchedPlayers;
    private readonly HashSet<MatchedPlayer> _matchedPlayers = [];
    public int MMR { get; private set; } = StartingMMR;
    public int WinStreak { get; private set; }
    public int LossStreak { get; private set; }
    public int Wins { get; private set; }
    public int Losses { get; private set; }
    /// <summary>Late League games left to play on low priority (<see cref="SetLowPriority"/>); 0 when not on it.</summary>
    public int LowPriorityGames { get; private set; }

    // The audit columns: the audit interceptor's alone, through IAuditStamp
    public int? CreatedByID { get; private set; }
    public int? ModifiedByID { get; private set; }
    public DateTime CreatedAt { get; private set; }
    public DateTime ModifiedAt { get; private set; }
    int? IAuditStamp.CreatedByID { get => CreatedByID; set => CreatedByID = value; }
    int? IAuditStamp.ModifiedByID { get => ModifiedByID; set => ModifiedByID = value; }
    DateTime IAuditStamp.CreatedAt { get => CreatedAt; set => CreatedAt = value; }
    DateTime IAuditStamp.ModifiedAt { get => ModifiedAt; set => ModifiedAt = value; }

    // Its domain events (IHasDomainEvents), kept here: its base class is Identity's, not RaisesDomainEvents
    private readonly List<IDomainEvent> _raised = [];
    IReadOnlyList<IDomainEvent> IHasDomainEvents.DomainEvents => _raised;
    void IHasDomainEvents.ClearDomainEvents() => _raised.Clear();

    /// <summary>Something the site shows of the user changed (<see cref="UserChanged"/>).</summary>
    private void Changed() => _raised.Add(new UserChanged(this));

    /// <summary>
    /// Tied to the Xbox account: the user plays as it, and its gamertag is the name the app shows
    /// (<see cref="XboxTie.Tied"/>); the same account again changes nothing (<see cref="XboxTie.AlreadyTied"/>). Refused,
    /// changing nothing, while the user is tied to another account (<see cref="XboxTie.TiedToOther"/>), or else another
    /// user holds this one (<see cref="XboxTie.HeldByOther"/>): untie that first (<see cref="UntieXbox"/>).
    /// </summary>
    public XboxTie TieToXbox(XboxUser xboxUser)
    {
        ArgumentNullException.ThrowIfNull(xboxUser);
        if (XboxUserID is null && xboxUser.User is { } holder && holder != this && holder.XboxUserID == xboxUser.XboxUserID)
            return XboxTie.HeldByOther;
        var tie = TieToXbox(xboxUser.XboxUserID);
        if (tie is not XboxTie.TiedToOther)
            XboxUser = xboxUser;
        return tie;
    }

    /// <summary>
    /// Tied to the Xbox account by its XUID alone (the import, whose caller has checked that no user holds it): as
    /// <see cref="TieToXbox(XboxUser)"/>, refused while the user is tied to another one.
    /// </summary>
    public XboxTie TieToXbox(long xboxUserID)
    {
        if (XboxUserID == xboxUserID)
            return XboxTie.AlreadyTied;
        if (XboxUserID is not null)
            return XboxTie.TiedToOther;
        XboxUserID = xboxUserID;
        SignInWithMain(XboxLoginProvider);
        Changed();
        return XboxTie.Tied;
    }

    /// <summary>No longer tied to an Xbox account: a sysadmin's change, another user taking it, or the user choosing another of
    /// their logins as the main one. Untied already, nothing changes. Its login stays: it still signs them in (a sysadmin who means
    /// the account isn't theirs removes it).</summary>
    public void UntieXbox()
    {
        XboxUserID = null;
        XboxUser = null;
        Changed();
    }

    /// <summary>The login provider of an Xbox account, whose key is its XUID.</summary>
    public const string XboxLoginProvider = "Xbox";
    /// <summary>The login provider of a Discord account, whose key is its user ID.</summary>
    public const string DiscordLoginProvider = "Discord";

    /// <summary>
    /// The rule of a user's accounts: <see cref="XboxUserID"/> and <see cref="DiscordUserID"/> only say which of the user's logins
    /// (<see cref="UserLogins"/>) is their main Xbox and Discord account, the one the site plays, shows and matches them by. The
    /// logins are what they sign in with, and there may be several of a provider. So a main account is always one of their
    /// logins: these are the logins the mains need. A dummy user (a placeholder) has them too, so that its person can sign
    /// in, which makes it theirs; only one whose account someone else signs in with already goes without that login.
    /// <para>The user keeps the rule: whatever gives them a main account gives them its login. Their logins must be loaded for
    /// that, so that one they have already isn't added twice, and an account somebody else signs in with is taken from them first
    /// (<see cref="TakeLogin"/>), never silently. A save that would break the rule is refused (Infrastructure's MainAccountLogins),
    /// never repaired.</para>
    /// </summary>
    public IReadOnlyList<(string Provider, string Key)> MainAccountLogins()
    {
        var logins = new List<(string, string)>(2);
        if (XboxUserID is long xuid)
            logins.Add((XboxLoginProvider, xuid.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        if (DiscordUserID is long discordUserID)
            logins.Add((DiscordLoginProvider, discordUserID.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        return logins;
    }

    /// <summary>Whether the login is one a main account needs (<see cref="MainAccountLogins"/>): it can't be let go while it is.</summary>
    public bool IsMainAccountLogin(string loginProvider, string providerKey) => MainAccountLogins().Contains((loginProvider, providerKey));

    /// <summary>The main accounts the user can't sign in with: the rule broken, among the logins loaded. Empty when it holds.</summary>
    public IReadOnlyList<(string Provider, string Key)> MainAccountsWithoutALogin()
        => MainAccountLogins().Where(m => !HasLogin(m.Provider, m.Key)).ToList();

    private bool HasLogin(string loginProvider, string providerKey)
        => _userLogins.Any(l => l.LoginProvider == loginProvider && l.ProviderKey == providerKey);

    /// <summary>The user can sign in with the account from now on, beside any other: nothing changes when they do already. Only for an
    /// account nobody signs in with; one somebody does is taken from them (<see cref="TakeLogin"/>).</summary>
    public void AddLogin(string loginProvider, string providerKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(loginProvider);
        ArgumentException.ThrowIfNullOrWhiteSpace(providerKey);
        if (!HasLogin(loginProvider, providerKey))
            _userLogins.Add(new UserLogin { LoginProvider = loginProvider, ProviderKey = providerKey, ProviderDisplayName = loginProvider, User = this });
    }

    /// <summary>
    /// Another user's login becomes this user's: a merge, or a sysadmin giving the account to them. Never from under one of the other
    /// user's main accounts: that main is cleared or changed first.
    /// </summary>
    public void TakeLogin(UserLogin login, User from)
    {
        ArgumentNullException.ThrowIfNull(login);
        ArgumentNullException.ThrowIfNull(from);
        if (from != this && from.IsMainAccountLogin(login.LoginProvider, login.ProviderKey))
            throw new InvalidOperationException($"{login.LoginProvider} {login.ProviderKey} is a main account of user {from.Id}: change or clear the main before taking its login.");
        from._userLogins.Remove(login);
        login.User = this;
        _userLogins.Add(login);
    }

    /// <summary>
    /// A placeholder's sign-in goes to the real account that proved it, though the placeholder keeps the account as its main
    /// (its records couldn't be merged). Refused (thrown) unless this is a placeholder and <paramref name="real"/> isn't.
    /// </summary>
    public void GiveSignInTo(UserLogin login, User real)
    {
        ArgumentNullException.ThrowIfNull(login);
        ArgumentNullException.ThrowIfNull(real);
        if (!IsDummyUser || real.IsDummyUser)
            throw new InvalidOperationException($"Only a placeholder's sign-in is given, to a real account (user {Id} to {real.Id})");
        _userLogins.Remove(login);
        login.User = real;
        real._userLogins.Add(login);
    }

    /// <summary>The login of each main account, added where the user has none loaded.</summary>
    private void SignInWithMains()
    {
        foreach (var (provider, key) in MainAccountLogins())
            AddLogin(provider, key);
    }

    /// <summary>A dummy user made a real one (a sysadmin's call, or its person signing in): no longer a placeholder, and its main
    /// accounts sign it in. Real already, its logins are as they were.</summary>
    public void BecomeRealUser()
    {
        var wasDummy = IsDummyUser;
        IsDummyUser = false;
        if (wasDummy)
            SignInWithMains();
        Changed();
    }

    /// <summary>
    /// The placeholder's person signed in to it: a real user from now on (<see cref="BecomeRealUser"/>), signing in under
    /// <paramref name="userName"/> instead of the placeholder's name. Refused (thrown) for a real user.
    /// </summary>
    public void TakeOver(string userName, string normalizedUserName)
    {
        if (!IsDummyUser)
            throw new InvalidOperationException($"User {Id} is no placeholder to take over");
        ArgumentException.ThrowIfNullOrWhiteSpace(userName);
        UserName = userName;
        NormalizedUserName = normalizedUserName;
        BecomeRealUser();
    }

    /// <summary>Marked a dummy user (a sysadmin's call): an account nobody plays as, which a real one may take over.</summary>
    public void BecomeDummy()
    {
        IsDummyUser = true;
        Changed();
    }

    /// <summary>The name the app shows when it has no gamertag or Discord name for the user (null for none). At most
    /// <see cref="DisplayNameMaxLength"/> characters.</summary>
    public void Rename(string? displayName)
    {
        if (displayName?.Length > DisplayNameMaxLength)
            throw new ArgumentException($"A display name is at most {DisplayNameMaxLength} characters", nameof(displayName));
        DisplayName = displayName;
        Changed();
    }

    /// <summary>
    /// Linked to the Discord account (the bot's and the site's Discord sign-in): <see cref="DiscordLinking.Linked"/>, or
    /// <see cref="DiscordLinking.AlreadyLinked"/> for the same one. Refused while the user is linked to another
    /// (<see cref="DiscordLinking.LinkedToOther"/>): nothing changes.
    /// </summary>
    public DiscordLinking LinkDiscord(long discordUserID)
    {
        if (DiscordUserID == discordUserID)
            return DiscordLinking.AlreadyLinked;
        if (DiscordUserID is not null)
            return DiscordLinking.LinkedToOther;
        DiscordUserID = discordUserID;
        SignInWithMain(DiscordLoginProvider);
        Changed();
        return DiscordLinking.Linked;
    }

    /// <summary>The same as <see cref="LinkDiscord(long)"/>, given the Discord account itself.</summary>
    public DiscordLinking LinkDiscord(DiscordUser discordUser)
    {
        ArgumentNullException.ThrowIfNull(discordUser);
        var linking = LinkDiscord(discordUser.DiscordUserID);
        if (linking is not DiscordLinking.LinkedToOther)
            DiscordUser = discordUser;
        return linking;
    }

    /// <summary>No longer linked to a Discord account. Unlinked already, nothing changes.</summary>
    public void UnlinkDiscord()
    {
        DiscordUserID = null;
        DiscordUser = null;
        Changed();
    }

    /// <summary>
    /// The user's region, chosen <paramref name="by"/> the user or a sysadmin (null clears it, and the import may fill it
    /// again), or filled in by the import: the import fills a region only where no one chose one, never clears one, and
    /// never overwrites the user's or a sysadmin's (<see cref="RegionChoice.KeptChosen"/>).
    /// </summary>
    public RegionChoice ChooseRegion(int? regionID, RegionSource by)
    {
        if (!Enum.IsDefined(by))
            throw new ArgumentOutOfRangeException(nameof(by), by, "Not a source of a region");
        if (by is global::GrifballWebApp.Domain.Shared.RegionSource.Import)
        {
            if (RegionID is not null && RegionSource is not global::GrifballWebApp.Domain.Shared.RegionSource.Import)
                return RegionChoice.KeptChosen;
            if (regionID is null)
                return RegionChoice.Unchanged;
        }
        var source = regionID is null ? (RegionSource?)null : by;
        if (RegionID == regionID && RegionSource == source)
            return RegionChoice.Unchanged;
        RegionID = regionID;
        RegionSource = source;
        Changed();
        return RegionChoice.Set;
    }

    /// <summary>The theme (colors and font) the user chose, or null to go back to the site's own. Returns false when it was that already.</summary>
    public bool ChooseTheme(string? theme)
    {
        if (theme is { Length: > ThemeMaxLength })
            throw new ArgumentOutOfRangeException(nameof(theme), "The theme is too long");
        if (Theme == theme)
            return false;
        Theme = theme;
        return true;
    }

    /// <summary>The Xbox image that stands for the user on the site. Returns false when it was that already.</summary>
    public bool ChooseProfilePicture(ProfilePictureChoice choice)
    {
        if (!Enum.IsDefined(choice))
            throw new ArgumentOutOfRangeException(nameof(choice), choice, "Not a profile picture");
        if (ProfilePicture == choice)
            return false;
        ProfilePicture = choice;
        Changed();
        return true;
    }

    /// <summary>
    /// A Late League win: a win more, the win streak one longer (any loss streak ended), and the MMR up by the rules' gain
    /// and streak bonus. Returns the MMR gained.
    /// </summary>
    public int RecordLateLeagueWin(LateLeagueRules rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        Wins++;
        WinStreak++;
        LossStreak = 0;
        var bonus = WinStreak >= rules.WinThreshold ? Math.Min(rules.MaxBonus, (WinStreak - rules.WinThreshold + 1) * rules.BonusPerWin) : 0;
        var gained = rules.Gain + bonus;
        MMR += gained;
        ServeLowPriorityGame();
        _raised.Add(new LateLeagueGameRecorded(this, Won: true, MmrBefore: MMR - gained));
        return gained;
    }

    /// <summary>
    /// A Late League loss: a loss more, the loss streak one longer (any win streak ended), and the MMR down by the rules'
    /// loss and streak penalty, never below 0. Returns the MMR lost.
    /// </summary>
    public int RecordLateLeagueLoss(LateLeagueRules rules)
    {
        var lost = Lose(rules);
        ServeLowPriorityGame();
        _raised.Add(new LateLeagueGameRecorded(this, Won: false, MmrBefore: MMR + lost));
        return lost;
    }

    /// <summary>A loss's record and MMR (<see cref="RecordLateLeagueLoss"/>), for a game played or forfeited. Returns the MMR lost.</summary>
    private int Lose(LateLeagueRules rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        Losses++;
        LossStreak++;
        WinStreak = 0;
        var penalty = LossStreak >= rules.LossThreshold ? Math.Min(rules.MaxPenalty, (LossStreak - rules.LossThreshold + 1) * rules.PenaltyPerLoss) : 0;
        var lost = Math.Min(MMR, rules.Loss + penalty);
        MMR -= lost;
        return lost;
    }

    /// <summary>
    /// Staff putting the player on Late League low priority for <paramref name="games"/> games, or taking them off it (0).
    /// While on it, the queue matches them only after every player who isn't (<see cref="QueuedPlayer.MatchUp"/>), and each
    /// Late League game they play, won or lost, is one served. Going on it from none forfeits a game: a loss, recorded as
    /// one played (MMR, streak). Changing how many are left forfeits nothing more. A forfeit that moved the MMR comes back with
    /// its record (<see cref="LowPriorityChange.MmrChange"/>), which the caller adds.
    /// </summary>
    public LowPriorityChange SetLowPriority(int games, LateLeagueRules rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentOutOfRangeException.ThrowIfNegative(games);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(games, MaxLowPriorityGames);
        if (games == LowPriorityGames)
            return new(LowPriorityResult.Unchanged, 0);

        var wasOn = LowPriorityGames > 0;
        LowPriorityGames = games;
        var before = MMR;
        var forfeited = !wasOn ? Lose(rules) : 0;
        var record = MMR != before ? MmrChange.Record(Id, MmrChangeReason.LowPriorityForfeit, before, MMR) : null;
        Changed();
        var result = games == 0 ? LowPriorityResult.Lifted : wasOn ? LowPriorityResult.Changed : LowPriorityResult.Given;
        var kind = result switch
        {
            LowPriorityResult.Lifted => LowPriorityChangeKind.Lifted,
            LowPriorityResult.Changed => LowPriorityChangeKind.Changed,
            _ => LowPriorityChangeKind.Given,
        };
        _raised.Add(new LowPriorityChanged(this, games, forfeited, kind));
        return new(result, forfeited, record);
    }

    /// <summary>
    /// Staff moving the player's Late League MMR by <paramref name="change"/> (not 0, at most <see cref="MaxMmrAdjustment"/> either
    /// way), never below 0, for a <paramref name="reason"/>. Their wins, losses and streaks are not touched. Returns the record of
    /// it, which the caller adds (<see cref="MmrAdjustment"/>).
    /// </summary>
    public MmrAdjustment AdjustMmr(int change, string reason, int byUserID, DateTime at)
    {
        ArgumentOutOfRangeException.ThrowIfZero(change);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(Math.Abs(change), MaxMmrAdjustment, nameof(change));
        var before = MMR;
        var after = Math.Max(0, before + change);
        var adjustment = MmrAdjustment.Record(Id, change, before, after, reason, byUserID, at);
        MMR = after;
        _raised.Add(new MmrAdjusted(this, adjustment));
        return adjustment;
    }

    /// <summary>A Late League game played while on low priority: one fewer left to serve.</summary>
    private void ServeLowPriorityGame()
    {
        if (LowPriorityGames == 0)
            return;
        LowPriorityGames--;
        _raised.Add(new LowPriorityChanged(this, LowPriorityGames, 0, LowPriorityChangeKind.Served));
    }

    /// <summary>A merge: the source's Xbox account becomes this user's, in place of any it had, and the source is untied.
    /// Nothing changes when the source has none. The account it had stays one it signs in with. The new one's
    /// <paramref name="login"/>, when somebody has one, moves here with it; with none, one is added.</summary>
    public void TakeXboxFrom(User from, UserLogin? login = null)
    {
        ArgumentNullException.ThrowIfNull(from);
        if (from == this || from.XboxUserID is not long xboxUserID)
            return;
        // The keys alone, as EF fixes the navigations up from them (either user's may be loaded)
        from.XboxUserID = null;
        XboxUserID = xboxUserID;
        TakeTheMainsLogin(login, from, XboxLoginProvider);
        Changed();
        from.Changed();
    }

    /// <summary>A merge: the source's Discord account becomes this user's, in place of any it had, and the source is
    /// unlinked. Nothing changes when the source has none. Its <paramref name="login"/> moves here as <see cref="TakeXboxFrom"/>'s does.</summary>
    public void TakeDiscordFrom(User from, UserLogin? login = null)
    {
        ArgumentNullException.ThrowIfNull(from);
        if (from == this || from.DiscordUserID is not long discordUserID)
            return;
        from.DiscordUserID = null;
        DiscordUserID = discordUserID;
        TakeTheMainsLogin(login, from, DiscordLoginProvider);
        Changed();
        from.Changed();
    }

    /// <summary>The login of a main account just taken: the one there is moves here, from the source or whoever else had it beside
    /// their own main; else the user gets one. A placeholder never takes a sign-in off a third user: it stays theirs.</summary>
    private void TakeTheMainsLogin(UserLogin? login, User from, string provider)
    {
        // The source's own, among its logins loaded, when the caller names none: moved, never made a second time
        var key = MainAccountLogins().FirstOrDefault(m => m.Provider == provider).Key;
        login ??= from._userLogins.FirstOrDefault(l => l.LoginProvider == provider && l.ProviderKey == key);
        if (IsDummyUser && login is not null && login.UserId != from.Id)
            return;
        if (login is not null && IsMainAccountLogin(login.LoginProvider, login.ProviderKey))
            TakeLogin(login, from);
        SignInWithMain(provider);
    }

    /// <summary>The login of the provider's main account, added where the user has none loaded. Only that one: a placeholder may
    /// go without the login of another main, which someone else signs in with.</summary>
    private void SignInWithMain(string provider)
    {
        foreach (var (_, key) in MainAccountLogins().Where(m => m.Provider == provider))
            AddLogin(provider, key);
    }

    /// <summary>
    /// A merge: the source's Late League games join this user's record. The MMR is the two weighted by games played, and the
    /// streak the source's when this user has played none; the source is left with no games and no streak. A low priority
    /// either owes is kept, the longer of the two (one person), and the source's lifted. An MMR the weighing moved comes back
    /// with its record, which the caller adds; null when it didn't.
    /// </summary>
    public MmrChange? TakeLateLeagueRecordFrom(User from)
    {
        ArgumentNullException.ThrowIfNull(from);
        var games = Wins + Losses;
        var theirs = from.Wins + from.Losses;
        if (from == this)
            return null;
        // One person: the longer penalty they still owe
        if (from.LowPriorityGames > 0)
        {
            var kept = Math.Max(LowPriorityGames, from.LowPriorityGames);
            if (kept != LowPriorityGames)
                _raised.Add(new LowPriorityChanged(this, kept, 0, LowPriorityChangeKind.Merged));
            LowPriorityGames = kept;
            from.LowPriorityGames = 0;
            Changed();
            from.Changed();
        }
        if (theirs == 0)
            return null;
        var before = MMR;
        MMR = (int)Math.Round(((double)MMR * games + (double)from.MMR * theirs) / (games + theirs));
        if (games == 0)
        {
            WinStreak = from.WinStreak;
            LossStreak = from.LossStreak;
        }
        Wins += from.Wins;
        Losses += from.Losses;
        from.Wins = 0;
        from.Losses = 0;
        from.WinStreak = 0;
        from.LossStreak = 0;
        Changed();
        from.Changed();
        return MMR != before ? MmrChange.Record(Id, MmrChangeReason.Merge, before, MMR) : null;
    }

    /// <summary>
    /// A merge: the game versions the source played are this user's. An experience is keyed (user, version), so the source's
    /// rows are removed (EF deletes the orphans) and this user gains the versions it lacked. Both users' experiences are loaded.
    /// </summary>
    public void TakeExperiencesFrom(User from)
    {
        ArgumentNullException.ThrowIfNull(from);
        if (from == this)
            return;
        foreach (var experience in from._personExperiences.ToList())
        {
            from._personExperiences.Remove(experience);
            if (_personExperiences.All(e => e.GameVersionID != experience.GameVersionID))
                _personExperiences.Add(new UserExperience(experience.GameVersionID));
        }
    }

    /// <summary>
    /// The name the app shows for a user: their Xbox gamertag, else their Discord name, else their display name. Never their
    /// user name, which is their login name and private. For queries; <see cref="ShownName"/> for a loaded user.
    /// </summary>
    public static readonly Expression<Func<User, UserShownName>> Named = u => new UserShownName
    {
        UserID = u.Id,
        Name = u.XboxUser != null ? u.XboxUser.Gamertag : u.DiscordUser != null ? u.DiscordUser.DiscordUsername : u.DisplayName,
    };

    private static readonly Func<User, UserShownName> NamedOf = Named.Compile();

    /// <summary>The name the app shows for this user (<see cref="Named"/>): needs its Xbox and Discord accounts loaded.</summary>
    public string? ShownName() => NamedOf(this).Name;
}

/// <summary>A user and the name the app shows for them (<see cref="User.Named"/>); null for a user with none of the three.</summary>
public sealed class UserShownName
{
    public int UserID { get; init; }
    public string? Name { get; init; }
}

/// <summary>What <see cref="User.TieToXbox(XboxUser)"/> did.</summary>
public enum XboxTie
{
    Tied,
    /// <summary>Tied to that Xbox account already: nothing changed.</summary>
    AlreadyTied,
    /// <summary>Tied to another Xbox account: refused, nothing changed.</summary>
    TiedToOther,
    /// <summary>Another user holds the Xbox account: refused, nothing changed.</summary>
    HeldByOther,
}

/// <summary>What <see cref="User.LinkDiscord(long)"/> did.</summary>
public enum DiscordLinking
{
    Linked,
    /// <summary>Linked to that Discord account already: nothing changed.</summary>
    AlreadyLinked,
    /// <summary>Linked to another Discord account: refused, nothing changed.</summary>
    LinkedToOther,
}

/// <summary>What <see cref="User.ChooseRegion"/> did.</summary>
public enum RegionChoice
{
    Set,
    /// <summary>The region (and who chose it) was that already, or the import had none to fill in.</summary>
    Unchanged,
    /// <summary>The import's region, refused: the user or a sysadmin chose the one the user has.</summary>
    KeptChosen,
}

/// <summary>What <see cref="User.SetLowPriority"/> did, and the MMR the forfeit it began with took.</summary>
/// <param name="Result">Given, changed, lifted, or unchanged.</param>
/// <param name="MmrForfeited">The MMR the forfeit took; 0 for none.</param>
/// <param name="MmrChange">The record of the MMR the forfeit took, for the caller to add; null when it took none.</param>
public sealed record LowPriorityChange(LowPriorityResult Result, int MmrForfeited, MmrChange? MmrChange = null);

/// <summary>What <see cref="User.SetLowPriority"/> did.</summary>
public enum LowPriorityResult
{
    /// <summary>On low priority from none: a game forfeited.</summary>
    Given,
    /// <summary>On it already: the games left changed, nothing forfeited.</summary>
    Changed,
    /// <summary>Taken off it.</summary>
    Lifted,
    /// <summary>It was that already.</summary>
    Unchanged,
}

/// <summary>
/// The Late League's MMR rules (the bot's options): a win gains <see cref="Gain"/> and a loss loses <see cref="Loss"/>, and
/// from a streak's threshold each game more adds its bonus or penalty, up to the cap.
/// </summary>
public sealed record LateLeagueRules(int KFactor, int WinThreshold, int BonusPerWin, int MaxBonus, int LossThreshold, int PenaltyPerLoss, int MaxPenalty)
{
    /// <summary>A win's MMR before any streak bonus: three quarters of the K-factor.</summary>
    public int Gain => (int)Math.Round(KFactor * 0.75);
    /// <summary>A loss's MMR before any streak penalty: five eighths of the K-factor.</summary>
    public int Loss => (int)Math.Round(KFactor * 0.625);
}
