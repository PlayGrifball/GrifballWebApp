using GrifballWebApp.Domain.Shared;
#nullable disable
using System.Linq.Expressions;

namespace GrifballWebApp.Domain.League;

/// <summary>
/// A season of a league: the root of its timeslots (<see cref="SeasonAvailability"/>), its titles
/// (<see cref="PlayerChampionships"/>) and its awards (<see cref="Awards"/>). It begins one of two ways: an organizer's (<see cref="Organized"/>), which the
/// event organizer edits (<see cref="Edit"/>, <see cref="Schedule"/>), or the historical archive's (<see cref="Imported"/>,
/// <see cref="HistoricalSourceID"/> set), which only the import changes (<see cref="UpdateArchived"/>,
/// <see cref="ScheduleArchived"/>): an imported season is refused for an organizer's edits. Nothing outside it sets its
/// fields: only its own methods, and EF (which uses the private setters).
/// </summary>
[AggregateRoot]
public partial class Season : AuditableEntity
{
    /// <summary>The tier of a season's title when the season has no division: the app's seasons are one open tier.</summary>
    public const string DefaultChampionTier = "Open";

    /// <summary>For EF. A season begins through <see cref="Organized"/> or <see cref="Imported"/>.</summary>
    private Season() { }

    /// <summary>
    /// A season an organizer makes in the event organizer: not public and not scheduled yet (<see cref="Schedule"/> and
    /// <see cref="AnnounceAt"/> set its dates).
    /// </summary>
    public static Season Organized(string seasonName, int leagueID, int? gameVersionID, string division = null, SeasonFormat format = SeasonFormat.LeagueSeason) => Created(new()
    {
        SeasonName = seasonName,
        LeagueID = leagueID,
        GameVersionID = gameVersionID,
        Division = NormalizedDivision(division),
        Format = format,
    });

    /// <summary>
    /// A season of the historical archive, found again by <paramref name="historicalSourceID"/> (its workbook and sheet):
    /// the import dates it (<see cref="ScheduleArchived"/>) and keeps it as the archive says (<see cref="UpdateArchived"/>).
    /// </summary>
    public static Season Imported(string historicalSourceID, string seasonName, int leagueID, int? gameVersionID, string division, string historicalSourceUrl, SeasonFormat format)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(historicalSourceID);
        return Created(new()
        {
            HistoricalSourceID = historicalSourceID,
            SeasonName = seasonName,
            LeagueID = leagueID,
            GameVersionID = gameVersionID,
            Division = division,
            HistoricalSourceUrl = historicalSourceUrl,
            Format = format,
        });
    }

    /// <summary>
    /// A season of any kind, for tests and the seeder, which seed seasons of their own (with a key, a league entity not
    /// saved yet, or an imported season's source) and then change them through its methods.
    /// </summary>
    internal static Season Seed(string seasonName = null, int seasonID = 0, int leagueID = Shared.League.DefaultLeagueID, int? gameVersionID = null,
        string division = null, SeasonFormat format = SeasonFormat.LeagueSeason, string historicalSourceID = null, string historicalSourceUrl = null,
        bool captainsLocked = false, Shared.League league = null) => new()
    {
        SeasonID = seasonID,
        SeasonName = seasonName,
        LeagueID = league is { LeagueID: not 0 } ? league.LeagueID : leagueID,
        League = league,
        GameVersionID = gameVersionID,
        Division = division,
        Format = format,
        HistoricalSourceID = historicalSourceID,
        HistoricalSourceUrl = historicalSourceUrl,
        CaptainsLocked = captainsLocked,
    };

    // The key is internal: the database makes it, and tests may give one
    public int SeasonID { get; internal set; }
    public string SeasonName { get; private set; }
    /// <summary>Captains can't be changed while locked (the draft), <see cref="LockCaptains"/>.</summary>
    public bool CaptainsLocked { get; private set; }
    /// <summary>How the season's players are drafted (<see cref="ChooseDraftType"/>).</summary>
    public DraftType DraftType { get; private set; } = DraftType.Snake;

    // The season's dates change only through Schedule, ScheduleArchived and AnnounceAt below, which keep them in an order
    // that can happen (CK_Event_Seasons_DatesInOrder), and through EF (the private setters). Which phase of its life a season
    // is in is worked out from them here only: PhaseAt and the bools for a loaded season, the expressions for queries.

    /// <summary>
    /// The date and time when the season is/was made public (posted to the Discord events channel). Null: not public
    /// yet, as a season is when it is created, until a commissioner sets it (<see cref="AnnounceAt"/>).
    /// </summary>
    public DateTime? PublicAt { get; private set; }
    /// <summary>When signups open: they are open from then until <see cref="SignupsClose"/>, not including it.</summary>
    public DateTime SignupsOpen { get; private set; }
    /// <summary>When signups close, no earlier than they open. It may be after the draft or the season's start: late
    /// signups stay open into the season.</summary>
    public DateTime SignupsClose { get; private set; }
    /// <summary>When the draft starts, no later than the season.</summary>
    public DateTime DraftStart { get; private set; }
    /// <summary>When the season starts: it runs from then until <see cref="SeasonEnd"/>, not including it.</summary>
    public DateTime SeasonStart { get; private set; }
    /// <summary>When the season ends, no earlier than it starts.</summary>
    public DateTime SeasonEnd { get; private set; }
    public int? GameVersionID { get; private set; }
    /// <summary>The league the season is in; the app's own seasons are in <see cref="Shared.League.DefaultLeagueID"/>.</summary>
    public int LeagueID { get; private set; } = Shared.League.DefaultLeagueID;
    /// <summary>The season's division (Pro, Legacy, ...), the tier its champions win; null: one open tier. Archive
    /// seasons of different divisions are separate seasons (often named "... (Pro)"), so a stat row has no division of
    /// its own.</summary>
    public string Division { get; private set; }
    /// <summary>The archive's key for a season imported from the historical archive: the workbook and sheet of its stats,
    /// "{sourceWorkbook}/{sourceSheet}" (e.g. "2018-sml18-fantasy-rey/Total Stats"), what a re-run of the import finds it
    /// by, even after its name is corrected in the archive. Unique where set; null for the app's own seasons, so set is
    /// what makes a season an imported one (teams, rosters, player stats and championships from its spreadsheets, see
    /// <see cref="HistoricalSourceUrl"/>). Otherwise it is a season like any other: what it lacks (signups, a schedule,
    /// matches) is simply not there. Its dates span the year its name gives, ending no later than the import.</summary>
    public string HistoricalSourceID { get; private set; }
    /// <summary>The source workbook's link (Google Sheets) from the archive catalog, kept for provenance even when the
    /// sheet is gone. Null for the app's own seasons (CK_Event_Seasons_SourceUrlOnlyImported).</summary>
    public string HistoricalSourceUrl { get; private set; }
    /// <summary>Every spreadsheet that feeds an imported season (its stats, schedule, bracket, champions), the primary one
    /// first: what the season's page links to. Null until an import sets it, and for the app's own seasons; <see cref="HistoricalSourceUrl"/> stays the primary.</summary>
    public IReadOnlyList<SeasonSourceLink> HistoricalSourceLinks { get; private set; }
    /// <summary>What kind of competition the season is (<see cref="SeasonFormat"/>): which sections its page has, and whether it
    /// crowns a champion. Seasons from before formats existed are league seasons (the column's default).</summary>
    public SeasonFormat Format { get; private set; } = SeasonFormat.LeagueSeason;
    public GameVersion GameVersion { get; private set; }
    public Shared.League League { get; private set; }
    // Read-only collections: a team, a signup and a match are added to the season by their own code (setting the season
    // on them) or by its methods below; its timeslots and titles by its methods alone (EF uses the fields)
    public IReadOnlyCollection<Team> Teams => _teams;
    private readonly HashSet<Team> _teams = [];
    public IReadOnlyCollection<SeasonMatch> SeasonMatches => _seasonMatches;
    private readonly HashSet<SeasonMatch> _seasonMatches = [];
    public IReadOnlyCollection<SeasonSignup> SeasonSignups => _seasonSignups;
    private readonly HashSet<SeasonSignup> _seasonSignups = [];
    /// <summary>The weekly timeslots the season's matches can be played in (<see cref="SetAvailability"/>).</summary>
    public IReadOnlyCollection<SeasonAvailability> SeasonAvailability => _seasonAvailability;
    private readonly HashSet<SeasonAvailability> _seasonAvailability = [];
    /// <summary>The season's titles: a row per player on a tier's championship roster (<see cref="RecordChampions"/>,
    /// <see cref="RecordArchivedChampions"/>). Read them through SeasonQueries.Championships unless the season is loaded with them.</summary>
    public IReadOnlyCollection<PlayerChampionship> PlayerChampionships => _playerChampionships;
    private readonly HashSet<PlayerChampionship> _playerChampionships = [];
    /// <summary>The season's awards: a row per winner of each award (<see cref="RecordArchivedAwards"/>). Read them through
    /// SeasonQueries.Awards unless the season is loaded with them.</summary>
    public IReadOnlyCollection<SeasonAward> Awards => _awards;
    private readonly HashSet<SeasonAward> _awards = [];

    /// <summary>
    /// The seasons imported from the historical archive (<see cref="HistoricalSourceID"/> set), for queries: the one rule,
    /// which <see cref="IsImported"/> runs for a loaded season. (Named apart from the <see cref="Imported"/> factory.)
    /// </summary>
    public static readonly Expression<Func<Season, bool>> ImportedFromArchive = s => s.HistoricalSourceID != null;

    private static readonly Func<Season, bool> IsImportedRule = ImportedFromArchive.Compile();

    /// <summary>Imported from the historical archive (<see cref="ImportedFromArchive"/>): only the import changes it.</summary>
    public bool IsImported => IsImportedRule(this);

    /// <summary>How long before the season starts a game of it can be played: a day, for one played early.</summary>
    public static readonly TimeSpan BeforeStart = TimeSpan.FromDays(1);

    /// <summary>The earliest a game of the season can be played (<see cref="BeforeStart"/>), and so a player join a team after its draft.</summary>
    public DateTime EarliestGame => SeasonStart - BeforeStart;

    /// <summary>The tier the season's champions win (<see cref="RecordChampions"/>): its division, <see cref="DefaultChampionTier"/> without one.</summary>
    public string ChampionTier => string.IsNullOrWhiteSpace(Division) ? DefaultChampionTier : Division;

    /// <summary>
    /// The event organizer's edit of the season's name, league, game, division and format (its dates are
    /// <see cref="Schedule"/>'s): refused, nothing changed, for a season imported from the historical archive
    /// (<see cref="SeasonEditResult.Imported"/>: its spreadsheets say what it is). A blank division is none.
    /// </summary>
    public SeasonEditResult Edit(string seasonName, int leagueID, int? gameVersionID, string division, SeasonFormat format)
    {
        if (IsImported)
            return SeasonEditResult.Imported;
        SeasonName = seasonName;
        LeagueID = leagueID;
        GameVersionID = gameVersionID;
        Division = NormalizedDivision(division);
        Format = format;
        Raise(new SeasonEdited(this));
        return SeasonEditResult.Edited;
    }

    private static string NormalizedDivision(string division) => string.IsNullOrWhiteSpace(division) ? null : division.Trim();

    /// <summary>The import's update of a season it made: as the archive gives it now. Only an imported season (throws otherwise).</summary>
    public void UpdateArchived(string seasonName, int leagueID, int? gameVersionID, string division, string historicalSourceUrl, SeasonFormat format)
    {
        RequireImported();
        SeasonName = seasonName;
        LeagueID = leagueID;
        GameVersionID = gameVersionID;
        Division = division;
        HistoricalSourceUrl = historicalSourceUrl;
        Format = format;
        Raise(new SeasonEdited(this));
    }

    /// <summary>
    /// The import adopts a season it made under another key (a titles-only season of the champions record, or another tab
    /// of the same workbook) as the season of <paramref name="historicalSourceID"/>. Only an imported season (throws otherwise).
    /// </summary>
    public void AdoptArchiveSource(string historicalSourceID)
    {
        RequireImported();
        ArgumentException.ThrowIfNullOrWhiteSpace(historicalSourceID);
        HistoricalSourceID = historicalSourceID;
        Raise(new SeasonEdited(this));
    }

    /// <summary>A season that began (<see cref="Organized"/>, <see cref="Imported"/>), with the event that says so.</summary>
    private static Season Created(Season season)
    {
        season.Raise(new SeasonCreated(season));
        return season;
    }

    /// <summary>How many titles went: the event that says so when any did.</summary>
    private int TitlesRemoved(int removed)
    {
        if (removed > 0)
            Raise(new SeasonChampionsChanged(this));
        return removed;
    }

    /// <summary>The import's record of every spreadsheet that feeds the season, the primary first; a link twice (by exact URL) is
    /// kept once. Only an imported season (throws otherwise).</summary>
    private const int MaxSourceLinks = 10;
    private const int MaxSourceLabel = 150;

    private static string Label(SeasonSourceLink link)
    {
        var label = (string.IsNullOrWhiteSpace(link.Label) ? link.Url : link.Label).Trim();
        return label[..Math.Min(label.Length, MaxSourceLabel)];
    }

    public void SetArchiveSources(IEnumerable<SeasonSourceLink> links)
    {
        RequireImported();
        var kept = links.Where(l => !string.IsNullOrWhiteSpace(l.Url))
            .DistinctBy(l => l.Url.Trim(), StringComparer.Ordinal)
            .Take(MaxSourceLinks)
            .Select(l => new SeasonSourceLink(l.Url.Trim(), Label(l)))
            .ToList();
        HistoricalSourceLinks = kept.Count == 0 ? null : kept;
    }

    private void RequireImported()
    {
        if (!IsImported)
            throw new InvalidOperationException($"Season {SeasonID} ({SeasonName}) is not an imported season");
    }

    private void RequireOrganized()
    {
        if (IsImported)
            throw new InvalidOperationException($"Season {SeasonID} ({SeasonName}) was imported from the historical archive: only the import changes it");
    }

    /// <summary>
    /// The organizer chooses how the season is drafted, until its draft starts: refused, nothing changed, once the captains are
    /// locked or a player is picked (<paramref name="hasPicks"/>), and for an imported season. The type it has is no change.
    /// </summary>
    public SeasonDraftTypeResult ChooseDraftType(DraftType type, bool hasPicks)
    {
        if (type == DraftType)
            return SeasonDraftTypeResult.Chosen;
        if (IsImported)
            return SeasonDraftTypeResult.Imported;
        if (CaptainsLocked || hasPicks)
            return SeasonDraftTypeResult.DraftStarted;
        DraftType = type;
        Raise(new SeasonEdited(this));
        return SeasonDraftTypeResult.Chosen;
    }

    /// <summary>
    /// When the draft was found over as someone signed up, if it ever was; null otherwise (every season that had no late signup to a finished draft
    /// reads by <see cref="DraftOverAt"/>'s other conditions alone). Signups made from then on (by when their row was made, which a change leaves alone: the
    /// signup's own time moves when the player changes it) don't count towards it: they can't reopen it.
    /// </summary>
    public DateTime? DraftEndedAt { get; private set; }

    /// <summary>
    /// The draft is over as someone signs up at <paramref name="now"/> (<see cref="DraftOverAt"/>): remembered, the first time only, so this signup
    /// and later ones leave it over. Staff unlocking the captains still reopens it to fix a pick; only those signed up before count then.
    /// </summary>
    public void RememberDraftEnded(DateTime now) => DraftEndedAt ??= now;

    /// <summary>Locks the season's captains (the draft is on) or unlocks them.</summary>
    public void LockCaptains(bool locked)
    {
        CaptainsLocked = locked;
        Raise(new CaptainsLockChanged(this));
    }

    /// <summary>
    /// The organizer's edit of the season's timeslots: they become <paramref name="options"/>. A timeslot not among them
    /// goes, one not yet the season's is added (an option may be new, not saved yet), and one it has stays as it is.
    /// Refused, nothing changed, for a season imported from the historical archive (<see cref="SeasonEditResult.Imported"/>).
    /// </summary>
    public SeasonEditResult SetAvailability(IReadOnlyCollection<AvailabilityOption> options)
    {
        if (IsImported)
            return SeasonEditResult.Imported;
        _seasonAvailability.RemoveWhere(a => !options.Any(a.IsFor));
        foreach (var option in options.Where(o => !_seasonAvailability.Any(a => a.IsFor(o))).ToList())
            _seasonAvailability.Add(global::GrifballWebApp.Domain.League.SeasonAvailability.Of(this, option));
        Raise(new SeasonTimeslotsChanged(this));
        return SeasonEditResult.Edited;
    }

    /// <summary>The organizer copies another season's timeslots to this one (the timeslots it had and the other hasn't go).
    /// Refused for an imported season (throws).</summary>
    public void CopyAvailabilityFrom(Season other)
    {
        RequireOrganized();
        var options = other._seasonAvailability.Select(a => a.AvailabilityOptionID).ToHashSet();
        _seasonAvailability.RemoveWhere(a => !options.Contains(a.AvailabilityOptionID));
        foreach (var option in options.Where(o => !_seasonAvailability.Any(a => a.AvailabilityOptionID == o)).ToList())
            _seasonAvailability.Add(global::GrifballWebApp.Domain.League.SeasonAvailability.Of(this, option));
        Raise(new SeasonTimeslotsChanged(this));
    }

    /// <summary>The organizer copies another season's signups to this one, in place of its own. Refused for an imported season (throws).</summary>
    public void CopySignupsFrom(Season other)
    {
        RequireOrganized();
        _seasonSignups.Clear();
        foreach (var signup in other._seasonSignups.Select(s => s.Copy()).ToList())
            _seasonSignups.Add(signup);
        Raise(new SeasonCopiedFrom(this));
    }

    /// <summary>
    /// The organizer copies another season's teams and rosters to this one, in place of its own. A captain can't be copied
    /// until the copies are saved: each copied team's captain (their user) is returned, for the caller to set then
    /// (<see cref="Team.SetCaptain"/>). Refused for an imported season (throws).
    /// </summary>
    public IReadOnlyList<(Team Team, int CaptainUserID)> CopyTeamsFrom(Season other)
    {
        RequireOrganized();
        _teams.Clear();
        var captains = new List<(Team, int)>();
        foreach (var team in other._teams.ToList())
        {
            var copy = team.Copy(out var captainUserID);
            if (captainUserID is int captain)
                captains.Add((copy, captain));
            _teams.Add(copy);
        }
        Raise(new SeasonCopiedFrom(this));
        return captains;
    }

    // Its titles: the season's titles must be loaded (SeasonQueries.WithChampionships) for these to find the ones it has

    /// <summary>
    /// Records the champions of a season of the app's, decided by its playoff bracket: <paramref name="team"/> (one of the
    /// season's) wins its <see cref="ChampionTier"/>, a title for each of <paramref name="roster"/> (its captain flagged),
    /// and the tier's titles of anyone else (a champion a corrected result replaced) go. A team that holds the title already keeps it
    /// as it is, whoever has joined or left since (<see cref="CorrectTitleOf"/> corrects one player's). A null team takes the tier's
    /// titles away. Idempotent. An imported season keeps its record's titles: null, nothing changed (its bracket is rebuilt from
    /// game order and decides nothing).
    /// </summary>
    public ChampionshipChanges RecordChampions(Team team, IReadOnlyCollection<ChampionMember> roster)
    {
        if (IsImported)
            return null;
        // Champions still: who won the title doesn't change with the team's roster since
        return IsChampion(team) ? new ChampionshipChanges(0, 0, 0) : SetChampions(ChampionTier, team, roster, GameVersionID);
    }

    /// <summary>Whether <paramref name="team"/> holds the season's title (<see cref="ChampionTier"/>) already, alone.</summary>
    public bool IsChampion(Team team)
    {
        var titles = TitlesOfTier();
        return team is not null && titles.Count > 0 && titles.TrueForAll(c => c.TeamID == team.TeamID);
    }

    /// <summary>
    /// A roster corrected with an earlier date changes whether one player was on the champions' team at its final: their title
    /// is given, or goes, and no one else's (a player who left after the final, or was merged, keeps theirs).
    /// <paramref name="onTheTeamThen"/>: the player as they were on the team at the final; null: they weren't. Nothing for a season with no
    /// champion; an imported season keeps its record's titles: null. The title always has a captain: when the correction leaves it with none, the
    /// team's (<paramref name="captainUserID"/>) is flagged, if they hold it.
    /// </summary>
    public ChampionshipChanges CorrectTitleOf(int userID, ChampionMember onTheTeamThen, int? captainUserID = null)
    {
        if (IsImported)
            return null;
        var titles = TitlesOfTier();
        // No champion, or the titles of two teams (a corrected result replaces them all at once, not this)
        if (titles.Count == 0 || !titles.TrueForAll(c => c.TeamID == titles[0].TeamID))
            return new ChampionshipChanges(0, 0, 0);
        var held = titles.Find(c => c.UserID == userID);
        if (onTheTeamThen is null)
        {
            if (held is null)
                return new ChampionshipChanges(0, 0, 0);
            _playerChampionships.Remove(held);
            titles.Remove(held);
            KeepACaptain(titles, captainUserID);
            Raise(new SeasonChampionsChanged(this));
            return new ChampionshipChanges(0, 0, 1);
        }
        if (held is not null)
            return new ChampionshipChanges(0, 0, 0);
        var title = PlayerChampionship.Won(this, titles[0].Tier, userID);
        _playerChampionships.Add(title);
        title.HeldBy(titles[0].TeamID, GameVersionID, false, onTheTeamThen.Gamertag);
        titles.Add(title);
        KeepACaptain(titles, captainUserID);
        Raise(new SeasonChampionsChanged(this));
        return new ChampionshipChanges(1, 0, 0);
    }

    /// <summary>The title has a captain: the team's, if they hold it, when none of its holders is flagged.</summary>
    private void KeepACaptain(List<PlayerChampionship> titles, int? captainUserID)
    {
        if (titles.Exists(c => c.IsCaptain) || titles.Find(c => c.UserID == captainUserID) is not { } captain)
            return;
        captain.HeldBy(captain.TeamID, GameVersionID, true, captain.GamertagUsed);
    }

    private List<PlayerChampionship> TitlesOfTier()
        => _playerChampionships.Where(c => string.Equals(c.Tier, ChampionTier.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();

    /// <summary>
    /// Records a title of the archive's champions record: <paramref name="team"/> (one of the season's) won
    /// <paramref name="tier"/> on <paramref name="gameVersionID"/>, with <paramref name="roster"/>, as
    /// <see cref="RecordChampions"/> does. Only an imported season (throws otherwise).
    /// </summary>
    public ChampionshipChanges RecordArchivedChampions(string tier, Team team, IReadOnlyCollection<ChampionMember> roster, int? gameVersionID)
    {
        RequireImported();
        ArgumentNullException.ThrowIfNull(team);
        return SetChampions(tier, team, roster, gameVersionID);
    }

    /// <summary>The titles of any tier, for tests, which seed titles of seasons of either kind.</summary>
    internal ChampionshipChanges SeedChampions(string tier, Team team, IReadOnlyCollection<ChampionMember> roster, int? gameVersionID)
        => SetChampions(tier, team, roster, gameVersionID);

    private ChampionshipChanges SetChampions(string tier, Team team, IReadOnlyCollection<ChampionMember> roster, int? gameVersionID)
    {
        if (team is not null && team.SeasonID != SeasonID)
            throw new ArgumentException($"Team {team.TeamID} is not a team of season {SeasonID}", nameof(team));
        tier = tier.Trim();
        var existing = _playerChampionships.Where(c => string.Equals(c.Tier, tier, StringComparison.OrdinalIgnoreCase)).ToList();
        // The tier as its titles already spell it (tiers compare case-insensitively)
        tier = existing.FirstOrDefault()?.Tier ?? tier;

        int inserted = 0, updated = 0;
        var kept = new HashSet<int>();
        if (team is not null)
        {
            foreach (var member in roster)
            {
                if (!kept.Add(member.UserID))
                    continue;
                var title = existing.FirstOrDefault(c => c.UserID == member.UserID);
                if (title is null)
                {
                    title = PlayerChampionship.Won(this, tier, member.UserID);
                    _playerChampionships.Add(title);
                    inserted++;
                }
                else
                {
                    updated++;
                }
                title.HeldBy(team.TeamID, gameVersionID, member.IsCaptain, member.Gamertag);
            }
        }

        var stale = existing.Where(c => !kept.Contains(c.UserID)).ToList();
        foreach (var title in stale)
            _playerChampionships.Remove(title);
        if (inserted + updated + stale.Count > 0)
            Raise(new SeasonChampionsChanged(this));
        return new ChampionshipChanges(inserted, updated, stale.Count);
    }

    /// <summary>The titles of tiers the champions record no longer gives this imported season go; returns how many.
    /// Only an imported season (throws otherwise).</summary>
    public int RemoveArchivedTitlesExcept(IReadOnlySet<string> tiers)
    {
        RequireImported();
        return TitlesRemoved(_playerChampionships.RemoveWhere(c => !tiers.Contains(c.Tier)));
    }

    /// <summary>The titles of the imported season's teams the import removes go. Only an imported season (throws otherwise).</summary>
    public int RemoveArchivedTitlesOf(IReadOnlyCollection<int> teamIDs)
    {
        RequireImported();
        return TitlesRemoved(_playerChampionships.RemoveWhere(c => teamIDs.Contains(c.TeamID)));
    }

    /// <summary>
    /// A user merge: the season's titles of <paramref name="fromUserID"/> become <paramref name="toUserID"/>'s, except a
    /// title the target already holds for the same tier (one person listed twice on a roster under two gamertags): the
    /// target keeps its own, the captaincy too if the source had it, and the source's goes. Returns how many moved.
    /// </summary>
    public int MergeTitles(int fromUserID, int toUserID)
    {
        var moved = 0;
        var titles = _playerChampionships.Where(c => c.UserID == fromUserID).ToList();
        foreach (var title in titles)
        {
            var held = _playerChampionships.FirstOrDefault(h => h.UserID == toUserID && string.Equals(h.Tier, title.Tier, StringComparison.OrdinalIgnoreCase));
            if (held is not null)
            {
                held.KeepCaptaincyOf(title);
                _playerChampionships.Remove(title);
            }
            else
            {
                title.ReassignUser(toUserID);
                moved++;
            }
        }
        if (titles.Count > 0)
            Raise(new SeasonChampionsChanged(this));
        return moved;
    }

    // Its awards: the season's awards must be loaded (SeasonQueries.WithAwards) for these to find the ones it has

    /// <summary>
    /// Records the season's awards as the historical archive gives them, in its order: an award per name and winner (a
    /// winner listed twice for one award counts once), what each is worth, who won it (a player, a team, or a player of a
    /// team) and its place in the list. The awards it no longer gives go; only what changed is written. Refused (thrown)
    /// for a season of the app's, an award without a name or a winner, a winner who is neither a player nor a team, and a
    /// team of another season. The awards staff gave by hand (<see cref="GiveAward"/>) are left as they are: never changed or
    /// removed, and an archive's winner of the same award as one of theirs is left out.
    /// </summary>
    public AwardChanges RecordArchivedAwards(IReadOnlyList<SeasonAwardWinner> winners)
    {
        RequireImported();
        foreach (var winner in winners)
            RequireArchivedWinner(winner);

        int inserted = 0, updated = 0, position = 0;
        var kept = new HashSet<SeasonAward>(ReferenceEqualityComparer.Instance);
        foreach (var winner in winners)
        {
            var award = _awards.FirstOrDefault(a => a.IsFor(winner.Name, winner.WinnerName));
            // One staff gave by hand is staff's: the import neither changes nor lists it again
            if (award is { GivenByStaff: true })
                continue;
            if (award is not null && kept.Contains(award))
                continue;
            position++;
            var teamID = winner.Team?.TeamID;
            if (award is null)
            {
                award = SeasonAward.Given(this, winner.Name, winner.WinnerName);
                _awards.Add(award);
                award.WonBy(winner.UserID, teamID, winner.Value, position);
                inserted++;
            }
            else if (award.WonBy(winner.UserID, teamID, winner.Value, position))
            {
                updated++;
            }
            kept.Add(award);
        }
        var removed = _awards.RemoveWhere(a => !a.GivenByStaff && !kept.Contains(a));
        if (inserted + updated + removed > 0)
            Raise(new SeasonAwardsChanged(this));
        return new AwardChanges(inserted, updated, removed);
    }

    private void RequireArchivedWinner(SeasonAwardWinner winner)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(winner.Name, nameof(winner));
        ArgumentException.ThrowIfNullOrWhiteSpace(winner.WinnerName, nameof(winner));
        if (winner.UserID is null && winner.Team is null)
            throw new ArgumentException($"The award {winner.Name} of {winner.WinnerName} has neither a player nor a team", nameof(winner));
        if (winner.Team is not null && winner.Team.SeasonID != SeasonID)
            throw new ArgumentException($"Team {winner.Team.TeamID} is not a team of season {SeasonID}", nameof(winner));
    }

    /// <summary>The import removes the imported season's teams <paramref name="teamIDs"/>: a team's own award goes with it (as a
    /// title does), and a player's award that names it keeps its player, without the team (as a stat row does). Returns how
    /// many went. Only an imported season (throws otherwise). An award staff gave keeps its player the same way; one that is only a
    /// team's can't outlive it.</summary>
    public int RemoveArchivedAwardsOf(IReadOnlyCollection<int> teamIDs)
    {
        RequireImported();
        foreach (var award in _awards.Where(a => a.UserID is not null && a.TeamID is int teamID && teamIDs.Contains(teamID)))
            award.ClearTeam();
        var removed = _awards.RemoveWhere(a => a.TeamID is int teamID && teamIDs.Contains(teamID));
        Raise(new SeasonAwardsChanged(this));
        return removed;
    }

    /// <summary>A user merge: the season's awards of <paramref name="fromUserID"/> become <paramref name="toUserID"/>'s.
    /// Returns how many moved.</summary>
    public int MergeAwards(int fromUserID, int toUserID)
    {
        var awards = _awards.Where(a => a.UserID == fromUserID).ToList();
        foreach (var award in awards)
            award.ReassignUser(toUserID);
        if (awards.Count > 0)
            Raise(new SeasonAwardsChanged(this, [fromUserID, toUserID]));
        return awards.Count;
    }

    // What staff give by hand: a name, its winners (a player, a team, or a player of a team), an optional value each, in the
    // order staff set. Prepared as drafts, which staff alone see, and published when staff say so.

    /// <summary>Staff give the season an award <paramref name="name"/> for <paramref name="winners"/> (each with the name to list
    /// them by, a player, a team or both, and a value): last in the list, a draft until <see cref="PublishAwards"/>. Refused, nothing
    /// changed, for a name the season has already (the archive's too), no name or winner, a winner that is neither a player nor
    /// a team or listed twice, and a team of another season.</summary>
    public SeasonAwardResult GiveAward(string name, IReadOnlyList<SeasonAwardWinner> winners)
    {
        if (CheckAward(name, winners) is var refused and not SeasonAwardResult.Done)
            return refused;
        // An award the players vote on is given by the count, until voting is over
        if (_awards.Any(a => a.IsNamed(name)) || (AwardVotingClosedAt is null && _ballots.Any(b => b.IsNamed(name))))
            return SeasonAwardResult.NameTaken;

        GiveAwardAsDraft(name, winners);
        return SeasonAwardResult.Done;
    }

    /// <summary>A draft of an award, last in the list (checked by the caller).</summary>
    private void GiveAwardAsDraft(string name, IReadOnlyList<SeasonAwardWinner> winners, bool fromVote = false)
    {
        var blocks = HandBlocks();
        var rows = winners.Select(w => NewRow(name, w, isDraft: true)).ToList();
        foreach (var row in rows)
            row.CountedBy(fromVote);
        blocks.Add(rows);
        Renumber(blocks);
        Raise(new SeasonAwardsChanged(this));
    }

    /// <summary>Staff change the award <paramref name="currentName"/> they gave: its name and its winners as listed (a winner kept
    /// keeps its row, one left out goes, a new one is added), in their order; it stays as published as it was. Refused, nothing
    /// changed, as <see cref="GiveAward"/> is, for another name the season has already, and for an award staff didn't give.</summary>
    public SeasonAwardResult ChangeAward(string currentName, string name, IReadOnlyList<SeasonAwardWinner> winners)
    {
        var blocks = HandBlocks();
        var block = Block(blocks, currentName);
        if (block is null)
            return SeasonAwardResult.NoSuchAward;
        if (CheckAward(name, winners) is var refused and not SeasonAwardResult.Done)
            return refused;
        if (NameTakenFor(block, name))
            return SeasonAwardResult.NameTaken;

        var published = !block[0].IsDraft;
        var renamed = !block[0].IsNamed(name);
        var users = PublishedUsersOf(block).ToList();
        var left = block.ToList();
        var rows = new List<SeasonAward>();
        var edited = false;
        foreach (var winner in winners)
        {
            var row = left.Find(r => r.IsFor(r.Name, winner.WinnerName));
            if (row is null)
            {
                row = NewRow(name, winner, isDraft: !published);
            }
            else
            {
                left.Remove(row);
                row.Rename(name);
                edited |= row.WonBy(winner.UserID, winner.Team?.TeamID, winner.Value, row.Position);
            }
            rows.Add(row);
        }
        // An award staff changed (its name, its winners or their values) is theirs: a reopened vote leaves it off
        if (renamed || edited || !SameRows(block, rows))
            rows.ForEach(r => r.CountedBy(false));
        foreach (var gone in left)
            _awards.Remove(gone);
        blocks[blocks.IndexOf(block)] = rows;
        if (renamed)
            users.AddRange(RenameOnBallot(currentName, name));
        Renumber(blocks);
        // Always said: what changed is written (an unchanged row writes nothing), and a page showing it reads it again
        Raise(new SeasonAwardsChanged(this, [.. users.Concat(PublishedUsersOf(rows)).Distinct()]));
        return SeasonAwardResult.Done;
    }

    /// <summary>
    /// An award on the ballot keeps its entry under its new name, so a reopened vote still leaves it off (<see cref="IsLeftOff"/>). The announced
    /// award a new result waits beside is the same award, and takes the name too, so publishing still replaces it. Returns the players of those.
    /// </summary>
    private List<int> RenameOnBallot(string currentName, string name)
    {
        var ballot = _ballots.FirstOrDefault(b => b.IsNamed(currentName));
        if (ballot is null)
            return [];
        var announced = _awards.Where(a => a.GivenByStaff && a.IsNamed(currentName)).ToList();
        foreach (var row in announced)
        {
            row.Rename(name);
            row.CountedBy(false);
        }
        ballot.Rename(name);
        return PublishedUsersOf(announced);
    }

    /// <summary>The award of <paramref name="block"/> can't be called <paramref name="name"/>: another award is, or one on the ballot while voting isn't closed.
    /// The announced award and the new result waiting to replace it share a name, and don't clash.</summary>
    private bool NameTakenFor(List<SeasonAward> block, string name)
    {
        var keepsName = block[0].IsNamed(name);
        var takenByAnother = _awards.Any(a => a.IsNamed(name) && !block.Contains(a) && !(keepsName && a.IsDraft != block[0].IsDraft));
        // Renamed, an award of the ballot takes its entry with it: never onto another entry's name
        var ontoAnotherEntry = !keepsName && _ballots.Any(b => b.IsNamed(block[0].Name)) && _ballots.Any(b => b.IsNamed(name));
        return takenByAnother || ontoAnotherEntry || (AwardVotingClosedAt is null && _ballots.Any(b => b.IsNamed(name) && !IsLeftOff(b)));
    }

    /// <summary>The same winners as before: every row kept, none added.</summary>
    private static bool SameRows(List<SeasonAward> before, List<SeasonAward> after) => before.Count == after.Count && after.TrueForAll(before.Contains);

    /// <summary>Staff take the award <paramref name="name"/> they gave away, with all its winners; the others close up.</summary>
    public SeasonAwardResult RemoveAward(string name)
    {
        var blocks = HandBlocks();
        var block = Block(blocks, name);
        if (block is null)
            return SeasonAwardResult.NoSuchAward;
        foreach (var row in block)
            _awards.Remove(row);
        blocks.Remove(block);
        Renumber(blocks);
        Raise(new SeasonAwardsChanged(this, PublishedUsersOf(block)));
        return SeasonAwardResult.Done;
    }

    /// <summary>Staff set the order of the awards they gave: those named first, in that order, the rest after them as they were.
    /// An award staff didn't give is refused (nothing changes). Raises nothing when the order is the same.</summary>
    public SeasonAwardResult ArrangeAwards(IReadOnlyList<string> names)
    {
        var blocks = HandBlocks();
        var ordered = new List<List<SeasonAward>>();
        foreach (var name in names)
        {
            var named = blocks.Where(b => b[0].IsNamed(name)).ToList();
            if (named.Count == 0)
                return SeasonAwardResult.NoSuchAward;
            ordered.AddRange(named.Where(b => !ordered.Contains(b)));
        }
        ordered.AddRange(blocks.Where(b => !ordered.Contains(b)));
        if (Renumber(ordered))
            Raise(new SeasonAwardsChanged(this, PublishedUsersOf(ordered.SelectMany(b => b))));
        return SeasonAwardResult.Done;
    }

    /// <summary>
    /// Staff publish the drafts among the awards they gave: those named, or all of them when none are (<paramref name="names"/> null
    /// or empty). They show on the season's page and on their players' profiles from now on; a new result of a reopened vote takes the place
    /// of the one announced. Returns the names it published, none for awards already published (an unknown name is skipped), or null,
    /// nothing changed, while the season is not over at <paramref name="now"/> (<see cref="IsOverAt"/>).
    /// </summary>
    public IReadOnlyList<string> PublishAwards(DateTime now, IReadOnlyCollection<string> names = null)
    {
        if (!IsOverAt(now))
            return null;
        var blocks = HandBlocks();
        var drafts = blocks.Where(b => b[0].IsDraft && Named(b, names)).ToList();
        if (drafts.Count == 0)
            return [];
        var users = UsersOf(drafts.SelectMany(b => b));
        foreach (var draft in drafts)
        {
            var replaced = blocks.Find(b => !b[0].IsDraft && b[0].IsNamed(draft[0].Name));
            if (replaced is not null)
            {
                users.AddRange(UsersOf(replaced));
                foreach (var row in replaced)
                    _awards.Remove(row);
                // It takes the announced award's place in the list
                blocks.Remove(draft);
                blocks[blocks.IndexOf(replaced)] = draft;
            }
            foreach (var row in draft)
                row.Publish(true);
        }
        Renumber(blocks);
        var published = drafts.Select(b => b[0].Name).ToList();
        Raise(new SeasonAwardsPublished(this, published, [.. users.Distinct()]));
        return published;
    }

    /// <summary>Staff take published awards of those they gave back to drafts, those named (all when none are): staff alone see them
    /// again. One a new result waits to replace goes, leaving the new one. Returns the names it took back.</summary>
    public IReadOnlyList<string> WithdrawAwards(IReadOnlyCollection<string> names = null)
    {
        var blocks = HandBlocks();
        var shown = blocks.Where(b => !b[0].IsDraft && Named(b, names)).ToList();
        var users = UsersOf(shown.SelectMany(b => b));
        foreach (var block in shown)
        {
            if (blocks.Exists(b => b[0].IsDraft && b[0].IsNamed(block[0].Name)))
            {
                foreach (var row in block)
                    _awards.Remove(row);
            }
            else
            {
                foreach (var row in block)
                    row.Publish(false);
            }
        }
        if (shown.Count > 0)
            Raise(new SeasonAwardsChanged(this, users));
        return [.. shown.Select(b => b[0].Name)];
    }

    private static bool Named(List<SeasonAward> block, IReadOnlyCollection<string> names)
        => names is null or { Count: 0 } || names.Any(block[0].IsNamed);

    private static List<int> UsersOf(IEnumerable<SeasonAward> rows) => [.. rows.Where(r => r.UserID is not null).Select(r => r.UserID!.Value).Distinct()];

    /// <summary>The players of the published rows: only a published award is on a profile, so only theirs are told to the live topics (a draft is staff's, and the topics of players are public).</summary>
    private static List<int> PublishedUsersOf(IEnumerable<SeasonAward> rows) => UsersOf(rows.Where(r => !r.IsDraft));

    /// <summary>The awards staff gave, an award each (its winners in their order), in the order they are listed.</summary>
    private List<List<SeasonAward>> HandBlocks()
        => [.. _awards.Where(a => a.GivenByStaff)
            // A reopened vote's new result waits as a draft beside the announced award of the same name
            .GroupBy(a => (Name: a.Name.ToUpperInvariant(), a.IsDraft))
            .Select(g => g.OrderBy(a => a.Position).ThenBy(a => a.SeasonAwardID).ToList())
            .OrderBy(b => b[0].Position).ThenBy(b => b[0].SeasonAwardID)];

    /// <summary>The award of that name: its waiting new result when it has one.</summary>
    private static List<SeasonAward> Block(List<List<SeasonAward>> blocks, string name)
        => blocks.Find(b => b[0].IsDraft && b[0].IsNamed(name)) ?? blocks.Find(b => b[0].IsNamed(name));

    private SeasonAward NewRow(string name, SeasonAwardWinner winner, bool isDraft)
    {
        var row = SeasonAward.GivenByStaffOf(this, name, winner.WinnerName);
        row.Publish(!isDraft);
        _awards.Add(row);
        row.WonBy(winner.UserID, winner.Team?.TeamID, winner.Value, 0);
        return row;
    }

    /// <summary>Lists the awards' rows from 1 in the order given; true when a row's place changed.</summary>
    private static bool Renumber(IEnumerable<IReadOnlyList<SeasonAward>> blocks)
    {
        var changed = false;
        var position = 0;
        foreach (var row in blocks.SelectMany(b => b))
            changed |= row.MoveTo(++position);
        return changed;
    }

    private SeasonAwardResult CheckAward(string name, IReadOnlyList<SeasonAwardWinner> winners)
    {
        if (string.IsNullOrWhiteSpace(name))
            return SeasonAwardResult.NameNeeded;
        if (winners is null || winners.Count == 0)
            return SeasonAwardResult.WinnersNeeded;
        foreach (var winner in winners)
        {
            if (string.IsNullOrWhiteSpace(winner.WinnerName) || (winner.UserID is null && winner.Team is null))
                return SeasonAwardResult.WinnerUnknown;
            if (winner.Team is not null && winner.Team.SeasonID != SeasonID)
                return SeasonAwardResult.TeamOfAnotherSeason;
        }
        return winners.Select(w => SeasonAward.Cut(w.WinnerName, SeasonAward.WinnerNameMaxLength)).Distinct(StringComparer.OrdinalIgnoreCase).Count() == winners.Count
            ? SeasonAwardResult.Done
            : SeasonAwardResult.DuplicateWinner;
    }

    /// <summary>
    /// Sets the season's dates, as a commissioner schedules or reschedules it; refused, the dates left as they were, when
    /// the season was imported from the historical archive (<see cref="SeasonScheduleResult.Imported"/>: its spreadsheets
    /// date it, <see cref="ScheduleArchived"/>) or when their order can't happen (<see cref="SeasonScheduleResult"/>):
    /// signups that close before they open or after the draft starts, a draft after the season starts, a season that ends before it starts. Equal
    /// dates are fine: a window that ends as it begins is never open.
    /// </summary>
    public SeasonScheduleResult Schedule(DateTime signupsOpen, DateTime signupsClose, DateTime draftStart, DateTime seasonStart, DateTime seasonEnd)
        => IsImported ? SeasonScheduleResult.Imported
        // Signups close by the draft's start (staff add late players). A rule of saving the dates: seasons saved before it keep theirs
        : signupsClose >= signupsOpen && signupsClose > draftStart ? SeasonScheduleResult.SignupsCloseAfterDraftStart
        : ScheduleInOrder(signupsOpen, signupsClose, draftStart, seasonStart, seasonEnd);

    /// <summary>
    /// A test's or seeder's dates for any season, an imported one too, as <see cref="Schedule"/> keeps them in order;
    /// the app dates an imported season through <see cref="ScheduleArchived"/> only.
    /// </summary>
    internal SeasonScheduleResult ScheduleSeeded(DateTime signupsOpen, DateTime signupsClose, DateTime draftStart, DateTime seasonStart, DateTime seasonEnd)
        => ScheduleInOrder(signupsOpen, signupsClose, draftStart, seasonStart, seasonEnd);

    /// <summary>The dates set when their order can happen (what <see cref="Schedule"/> and <see cref="ScheduleArchived"/> share).</summary>
    private SeasonScheduleResult ScheduleInOrder(DateTime signupsOpen, DateTime signupsClose, DateTime draftStart, DateTime seasonStart, DateTime seasonEnd)
    {
        if (signupsClose < signupsOpen)
            return SeasonScheduleResult.SignupsCloseBeforeTheyOpen;
        if (seasonStart < draftStart)
            return SeasonScheduleResult.DraftAfterSeasonStart;
        if (seasonEnd < seasonStart)
            return SeasonScheduleResult.EndsBeforeItStarts;
        SignupsOpen = signupsOpen;
        SignupsClose = signupsClose;
        DraftStart = draftStart;
        SeasonStart = seasonStart;
        SeasonEnd = seasonEnd;
        Raise(new SeasonScheduled(this));
        return SeasonScheduleResult.Scheduled;
    }

    /// <summary>
    /// The dates of a season imported from the historical archive (<see cref="HistoricalSourceID"/> set): it ran from
    /// <paramref name="start"/> to <paramref name="end"/>, and had no signups or draft in the app, so those are at its start
    /// (signups that close as they open: never open). Public since it began. Undated (<paramref name="dated"/> false: only
    /// the year is known, spanned whole), a re-run keeps the end an earlier run gave when it is within the year, as the row
    /// is unchanged. A season of the archive has been played, so it began and ended by <paramref name="now"/> at the latest
    /// (a date past it is the sheet's mistake). The import works its dates out in order, so any other is its mistake: that
    /// throws.
    /// </summary>
    public void ScheduleArchived(DateTime start, DateTime end, bool dated, DateTime now)
    {
        RequireImported();
        if (end < start)
            throw new InvalidOperationException($"Season {SeasonName}: {SeasonScheduleResult.EndsBeforeItStarts} ({start:o} to {end:o})");
        if (!dated && SeasonEnd > start && SeasonEnd <= end)
            end = SeasonEnd;
        if (start > now)
            start = now;
        if (end > now)
            end = now;
        // In order, as checked above: a kept end is after the start, and capping both at now keeps their order
        var result = ScheduleInOrder(start, start, start, start, end);
        System.Diagnostics.Debug.Assert(result is SeasonScheduleResult.Scheduled);
        PublicAt = start;
    }

    /// <summary>
    /// Makes the season public at <paramref name="publicAt"/> (posted to the events channel then); null: not public. Refused,
    /// with nothing changed, for a season still to start at <paramref name="now"/> that wouldn't then be public by the time
    /// its signups open (<see cref="IsPublicBySignups"/>): players can't sign up for a season they can't see (#435). Schedule
    /// the season first: the rule reads its signups date.
    /// </summary>
    public SeasonAnnounceResult Announce(DateTime? publicAt, DateTime now)
    {
        var was = PublicAt;
        PublicAt = publicAt;
        if (SeasonStart > now && !IsPublicBySignups(now))
        {
            PublicAt = was;
            return SeasonAnnounceResult.NotPublicBySignups;
        }
        Raise(new SeasonAnnounced(this));
        return SeasonAnnounceResult.Announced;
    }

    /// <summary>The public date set as given, no rule checked: test data and seeding (<see cref="Announce"/> is the app's).</summary>
    internal void AnnounceAt(DateTime? publicAt) => PublicAt = publicAt;

    /// <summary>
    /// Where the season is in its life at <paramref name="now"/>: the latest of its dates that has passed decides. Each
    /// phase runs from its date up to the next one, not including it, so a season has ended at its <see cref="SeasonEnd"/>
    /// exactly. In a season saved before signups had to close by the draft's start, late signups can be open while the draft is or the
    /// season runs: the phase is then the later one (the draft has started: drafting), and <see cref="SignupsAreOpenAt"/> says
    /// whether one can sign up.
    /// </summary>
    public SeasonPhase PhaseAt(DateTime now) =>
        SeasonEnd <= now ? SeasonPhase.Ended
        : SeasonStart <= now ? SeasonPhase.Running
        : DraftStart <= now || SignupsClose <= now ? SeasonPhase.Drafting
        : SignupsOpen <= now ? SeasonPhase.SignupsOpen
        : SeasonPhase.Upcoming;

    /// <summary>One can sign up at <paramref name="now"/>, late signups included (<see cref="SignupsOpenAt"/> for queries).</summary>
    public bool SignupsAreOpenAt(DateTime now) => SignupsOpen <= now && now < SignupsClose;

    /// <summary>Started and not ended at <paramref name="now"/> (<see cref="RunningAt"/> for queries).</summary>
    public bool IsRunningAt(DateTime now) => PhaseAt(now) is SeasonPhase.Running;

    /// <summary>Over at <paramref name="now"/> (<see cref="EndedAt"/> for queries).</summary>
    public bool HasEndedAt(DateTime now) => PhaseAt(now) is SeasonPhase.Ended;

    /// <summary>
    /// The whole season is over at <paramref name="now"/>: its final is decided (it has champions) or its end date has passed. Awards come after
    /// it: voting opens, and an award is published, only then. The season's titles must be loaded (SeasonQueries.WithChampionships).
    /// </summary>
    public bool IsOverAt(DateTime now) => HasEndedAt(now) || _playerChampionships.Count > 0;

    /// <summary>The seasons over at <paramref name="now"/> (<see cref="IsOverAt"/> for queries).</summary>
    public static Expression<Func<Season, bool>> OverAt(DateTime now) => s => s.SeasonEnd <= now || s.PlayerChampionships.Any();

    /// <summary>Anyone may see it at <paramref name="now"/> (<see cref="PublicAsOf"/> for queries).</summary>
    public bool IsPublicAsOf(DateTime now) => SeasonStart <= now || PublicAt <= now;

    /// <summary>
    /// Public by the time its signups open: announced (<see cref="PublicAt"/>) no later than <see cref="SignupsOpen"/>, or already
    /// at <paramref name="now"/> (announced late, but announced). Players can't sign up for a season they can't see (one not
    /// announced yet is staff's alone, #435), so a season still to start must be (<see cref="NotPublicBySignups"/> finds those that aren't).
    /// </summary>
    public bool IsPublicBySignups(DateTime now) => PublicAt is DateTime publicAt && (publicAt <= SignupsOpen || publicAt <= now);

    // The same rules for queries, which the database runs: alike to the methods above, boundaries included (SeasonPhaseTests)

    /// <summary>Signups are open at <paramref name="now"/> (<see cref="SignupsAreOpenAt"/>).</summary>
    public static Expression<Func<Season, bool>> SignupsOpenAt(DateTime now) => s => s.SignupsOpen <= now && now < s.SignupsClose;

    /// <summary>Signups haven't closed by <paramref name="now"/>: open, or still to open.</summary>
    public static Expression<Func<Season, bool>> SignupsNotClosedAt(DateTime now) => s => now < s.SignupsClose;

    /// <summary>The season hasn't started by <paramref name="now"/>: still to come, draft and all.</summary>
    public static Expression<Func<Season, bool>> NotStartedAt(DateTime now) => s => now < s.SeasonStart;

    /// <summary>The season has started by <paramref name="now"/>: running or ended.</summary>
    public static Expression<Func<Season, bool>> StartedAt(DateTime now) => s => s.SeasonStart <= now;

    /// <summary>The season is running at <paramref name="now"/> (<see cref="IsRunningAt"/>): started, not ended.</summary>
    public static Expression<Func<Season, bool>> RunningAt(DateTime now) => s => s.SeasonStart <= now && now < s.SeasonEnd;

    /// <summary>The season is over at <paramref name="now"/> (<see cref="HasEndedAt"/>).</summary>
    public static Expression<Func<Season, bool>> EndedAt(DateTime now) => s => s.SeasonEnd <= now;

    /// <summary>The season hasn't ended by <paramref name="now"/>: running, or still to come.</summary>
    public static Expression<Func<Season, bool>> NotEndedAt(DateTime now) => s => now < s.SeasonEnd;

    /// <summary>
    /// The seasons whose matches have come to the playoffs, for queries: there is a bracket, and no regular match is left to
    /// play or one of the bracket's has a game or a result (a BYE is no match). A running one of them is in its playoffs.
    /// </summary>
    public static readonly Expression<Func<Season, bool>> ReachedPlayoffs = s =>
        s.SeasonMatches.Any(m => m.BracketMatch != null && m.HomeTeamResult != SeasonMatchResult.Bye && m.AwayTeamResult != SeasonMatchResult.Bye)
        && (!s.SeasonMatches.Any(m => m.BracketMatch == null && m.HomeTeamResult == null && m.AwayTeamResult == null)
            || s.SeasonMatches.Any(m => m.BracketMatch != null && (m.SeriesGames.Count > 0 || m.HomeTeamResult != null || m.AwayTeamResult != null)
                && m.HomeTeamResult != SeasonMatchResult.Bye && m.AwayTeamResult != SeasonMatchResult.Bye));

    /// <summary>
    /// The seasons whose playoffs are being played, or were, for queries: a match of the bracket has a game or a result (a BYE is
    /// no match), whatever the season's dates say (a game may be played up to <see cref="BeforeStart"/> before its start).
    /// </summary>
    public static readonly Expression<Func<Season, bool>> PlayoffsPlayed = s =>
        s.SeasonMatches.Any(m => m.BracketMatch != null && (m.SeriesGames.Count > 0 || m.HomeTeamResult != null || m.AwayTeamResult != null)
            && m.HomeTeamResult != SeasonMatchResult.Bye && m.AwayTeamResult != SeasonMatchResult.Bye);

    /// <summary>
    /// The seasons whose draft is over at <paramref name="now"/>, for queries: a game of it is reported, or its captains are locked, the draft has
    /// begun and everyone who signed up is on a team (not those who signed up after the draft was found over, <see cref="DraftEndedAt"/>). The season's start alone doesn't end it: a draft still running keeps its board. Over, the
    /// draft board changes no team (a roster change staff made, a trade or someone leaving keeps it over: <c>RosterRules</c>). Staff change rosters
    /// (and players are traded) once the draft is over or the season has started (<see cref="StartedAt"/>): between the start and the first
    /// change both can work, and one always does.
    /// </summary>
    public static Expression<Func<Season, bool>> DraftOverAt(DateTime now) => s => s.SeasonMatches.Any(m => m.SeriesGames.Count > 0)
        || (s.DraftStart <= now && s.CaptainsLocked && s.Teams.Any()
            && !s.SeasonSignups.Any(u => (s.DraftEndedAt == null || u.CreatedAt < s.DraftEndedAt) && !s.Teams.Any(t => t.TeamPlayers.Any(p => p.UserID == u.UserID))));

    /// <summary>Announced by <paramref name="now"/>: its <see cref="PublicAt"/> has passed.</summary>
    public static Expression<Func<Season, bool>> AnnouncedAt(DateTime now) => s => s.PublicAt != null && s.PublicAt <= now;

    /// <summary>
    /// The seasons anyone may see at <paramref name="now"/> (<see cref="IsPublicAsOf"/>): started, or announced, whose pages
    /// the quick search links to. (The Discord events post only announced ones not yet over: a narrower question.)
    /// </summary>
    public static Expression<Func<Season, bool>> PublicAsOf(DateTime now) => s => s.SeasonStart <= now || (s.PublicAt != null && s.PublicAt <= now);

    /// <summary>
    /// Seasons still to start at <paramref name="now"/> that won't be public by the time their signups open
    /// (<see cref="IsPublicBySignups"/> not met): the commissioner dashboard lists them to fix.
    /// </summary>
    public static Expression<Func<Season, bool>> NotPublicBySignups(DateTime now)
        => s => now < s.SeasonStart && (s.PublicAt == null || (s.PublicAt > s.SignupsOpen && s.PublicAt > now));
}

/// <summary>Where a season is in its life at a time (<see cref="Season.PhaseAt"/>), worked out from its dates.</summary>
public enum SeasonPhase
{
    /// <summary>Signups haven't opened, nor has the draft started. It may be public already (<see cref="Season.PublicAt"/>): announced, signups to come.</summary>
    Upcoming,
    /// <summary>Signups are open, and the draft hasn't started.</summary>
    SignupsOpen,
    /// <summary>Signups have closed or the draft has started, and the season hasn't.</summary>
    Drafting,
    /// <summary>Started, not ended.</summary>
    Running,
    /// <summary>Over.</summary>
    Ended,
}

/// <summary>What <see cref="Season.Edit"/> or <see cref="Season.SetAvailability"/> did: edited the season, or refused an imported one.</summary>
public enum SeasonEditResult
{
    Edited,
    /// <summary>The season was imported from the historical archive: its spreadsheets say what it is, not the editor.</summary>
    Imported,
}

/// <summary>What <see cref="Season.ChooseDraftType"/> did.</summary>
public enum SeasonDraftTypeResult
{
    Chosen,
    /// <summary>The captains are locked, or a player is picked: the season is drafted the way it began.</summary>
    DraftStarted,
    Imported,
}

/// <summary>What <see cref="Season.Schedule"/> did: scheduled the season, or which order of dates it refused.</summary>
/// <summary>What <see cref="Season.Announce"/> did.</summary>
public enum SeasonAnnounceResult
{
    Announced = 1,
    /// <summary>A season still to start wouldn't be public by the time its signups open (<see cref="Season.IsPublicBySignups"/>).</summary>
    NotPublicBySignups = 2,
}

public enum SeasonScheduleResult
{
    Scheduled,
    SignupsCloseBeforeTheyOpen,
    SignupsCloseAfterDraftStart,
    DraftAfterSeasonStart,
    EndsBeforeItStarts,
    /// <summary>The season was imported from the historical archive: its spreadsheets date it, not the editor.</summary>
    Imported,
}
