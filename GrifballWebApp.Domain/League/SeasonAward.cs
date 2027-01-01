using GrifballWebApp.Domain.Players;
using GrifballWebApp.Domain.Shared;
#nullable disable

namespace GrifballWebApp.Domain.League;

/// <summary>
/// An award of a season (its MVP, a Best Runner, a single-game record) and one of its winners: a player, a team, or a
/// player of a team. An award with several winners (a Best Duo, a top 5) is a row per winner. Part of its
/// <see cref="Season"/>, which records them from the historical archive (<see cref="Season.RecordArchivedAwards"/>) and
/// gives them as staff do (<see cref="Season.GiveAward"/>: <see cref="GivenByStaff"/>, a draft until published). The import
/// never changes or removes those given by staff. Unique per (SeasonID, Name, WinnerName, IsDraft): a new result waits
/// beside the announced award.
/// </summary>
[AggregatePart(typeof(Season))]
public class SeasonAward : AuditableEntity
{
    /// <summary>The longest an award's name can be (its column's length): a longer one is cut.</summary>
    public const int NameMaxLength = 100;
    /// <summary>The longest a winner's name can be: a gamertag or a team's name.</summary>
    public const int WinnerNameMaxLength = 100;
    /// <summary>The longest an award's value can be (a record's "134", a ranked list's "#2").</summary>
    public const int ValueMaxLength = 50;

    /// <summary>For EF. An award is given through its season.</summary>
    private SeasonAward() { }

    /// <summary><paramref name="season"/>'s award <paramref name="name"/> for <paramref name="winnerName"/>; who that is and the
    /// rest come next (<see cref="WonBy"/>).</summary>
    internal static SeasonAward Given(Season season, string name, string winnerName) => new()
    {
        Season = season,
        SeasonID = season.SeasonID,
        Name = Cut(name, NameMaxLength),
        WinnerName = Cut(winnerName, WinnerNameMaxLength),
    };

    /// <summary>An award staff give (<see cref="Season.GiveAward"/>): a draft, shown to staff alone until it is published.</summary>
    internal static SeasonAward GivenByStaffOf(Season season, string name, string winnerName)
    {
        var award = Given(season, name, winnerName);
        award.GivenByStaff = true;
        award.IsDraft = true;
        return award;
    }

    // The key is internal: the database makes it
    public int SeasonAwardID { get; internal set; }
    public int SeasonID { get; private set; }
    /// <summary>The award's name, as its source gives it: "MVP", "Finals MVP", "Most Kills (one game)".</summary>
    public string Name { get; private set; }
    /// <summary>The winner as the source names them: the gamertag used, or the team's name for a team's award.</summary>
    public string WinnerName { get; private set; }
    /// <summary>The player who won it; null for a team's award.</summary>
    public int? UserID { get; private set; }
    /// <summary>The team that won it, or the winner's team when the source names it; null when it names none. One of the
    /// season's.</summary>
    public int? TeamID { get; private set; }
    /// <summary>What the award is worth when the source gives it: a record's value, a ranked list's place.</summary>
    public string Value { get; private set; }
    /// <summary>Where the award comes in the season's list of awards (from 1), as its source lists them: the page's order.</summary>
    public int Position { get; private set; }
    /// <summary>Staff gave it (<see cref="Season.GiveAward"/>); false: the historical archive's, which only the import changes.</summary>
    public bool GivenByStaff { get; private set; }
    /// <summary>Prepared, not published yet: only staff see it. An archive's award is never a draft.</summary>
    public bool IsDraft { get; private set; }
    /// <summary>The players' vote gave it (and staff haven't changed who won): counting a reopened vote replaces it.</summary>
    public bool FromVote { get; private set; }

    public Season Season { get; private set; }
    public User User { get; private set; }
    public Team Team { get; private set; }

    /// <summary>The award is called <paramref name="name"/> (compared as the unique index does).</summary>
    public bool IsNamed(string name) => string.Equals(Name, Cut(name, NameMaxLength), StringComparison.OrdinalIgnoreCase);

    /// <summary>The award is <paramref name="name"/>'s for <paramref name="winnerName"/>, compared as the unique index does
    /// (case-insensitive, as cut to the columns).</summary>
    public bool IsFor(string name, string winnerName)
        => string.Equals(Name, Cut(name, NameMaxLength), StringComparison.OrdinalIgnoreCase)
            && string.Equals(WinnerName, Cut(winnerName, WinnerNameMaxLength), StringComparison.OrdinalIgnoreCase);

    /// <summary>Who won it, what it is worth and where it is listed; only what changed is written.</summary>
    internal bool WonBy(int? userID, int? teamID, string value, int position)
    {
        value = string.IsNullOrWhiteSpace(value) ? null : Cut(value, ValueMaxLength);
        if (UserID == userID && TeamID == teamID && Value == value && Position == position)
            return false;
        UserID = userID;
        TeamID = teamID;
        Value = value;
        Position = position;
        return true;
    }

    /// <summary>Another name for the award (<see cref="Season.ChangeAward"/>).</summary>
    internal void Rename(string name) => Name = Cut(name, NameMaxLength);

    internal bool MoveTo(int position)
    {
        if (Position == position)
            return false;
        Position = position;
        return true;
    }

    /// <summary>Published, or taken back to a draft; true when that changed it.</summary>
    internal bool Publish(bool published)
    {
        if (IsDraft == !published)
            return false;
        IsDraft = !published;
        return true;
    }

    internal void CountedBy(bool vote) => FromVote = vote;

    /// <summary>The team the player's award names is gone (<see cref="Season.RemoveArchivedAwardsOf"/>).</summary>
    internal void ClearTeam() => TeamID = null;

    /// <summary>A merge's: the award is another user's now (<see cref="Season.MergeAwards"/>).</summary>
    internal void ReassignUser(int userID) => UserID = userID;

    internal static string Cut(string text, int length)
    {
        var trimmed = text.Trim();
        return trimmed.Length > length ? trimmed[..length].TrimEnd() : trimmed;
    }
}

/// <summary>A winner of a season's award, as the archive gives it (<see cref="Season.RecordArchivedAwards"/>): the award's
/// name, the winner's name as listed, the player (null for a team's award), the team (one of the season's, or null) and
/// the award's value.</summary>
public record SeasonAwardWinner(string Name, string WinnerName, int? UserID, Team Team, string Value = null);

/// <summary>What recording a season's awards changed (<see cref="Season.RecordArchivedAwards"/>).</summary>
public record AwardChanges(int Inserted, int Updated, int Removed);

/// <summary>Why a season refused to give, change or arrange its awards by staff (<see cref="Season.GiveAward"/>); the service words each.</summary>
public enum SeasonAwardResult
{
    Done,
    NameNeeded,
    WinnersNeeded,
    /// <summary>A winner is neither a player nor a team, or has no name.</summary>
    WinnerUnknown,
    /// <summary>A winner's team is not one of the season's.</summary>
    TeamOfAnotherSeason,
    /// <summary>The same winner is listed twice for one award.</summary>
    DuplicateWinner,
    /// <summary>The season already has an award by that name (given by staff or the archive's).</summary>
    NameTaken,
    NoSuchAward,
}
