using GrifballWebApp.Domain.Players;
using GrifballWebApp.Domain.Shared;
using System.Linq.Expressions;

namespace GrifballWebApp.Domain.League;

/// <summary>
/// Staff withdrew a player's signup for a season and chose that they can't sign up again this season: the row is that
/// choice, and it lasts for that season only (no league ban). While it is there the player's own signup for the season is
/// refused (<see cref="SeasonSignup.SignUp"/>); staff adding them back removes it (<see cref="Lift"/>), as does staff allowing
/// them to sign up again without adding a signup. A withdrawal that lets the player sign up again leaves no row.
/// <list type="bullet">
/// <item>one row a player a season (IX_SignupWithdrawals_UserID_SeasonID);</item>
/// <item>never for an imported season, whose signups only the import changes.</item>
/// </list>
/// Nothing outside it sets its fields: only its own methods, and EF (which uses the private setters).
/// </summary>
[AggregateRoot]
public class SignupWithdrawal : AuditableEntity
{
    /// <summary>For EF. A withdrawal begins through <see cref="Record"/>.</summary>
    private SignupWithdrawal() { }

    /// <summary>
    /// Staff withdrew <paramref name="userID"/>'s signup for <paramref name="season"/> at <paramref name="now"/>, and the player
    /// can't sign up again this season. Refused for an imported season (null: staff change none of its signups).
    /// </summary>
    public static SignupWithdrawal? Record(Season season, int userID, DateTime now, string? reason = null)
    {
        ArgumentNullException.ThrowIfNull(season);
        var kept = CleanReason(reason);
        if (kept?.Length > MaxReasonLength)
            throw new ArgumentException($"A reason is at most {MaxReasonLength} characters", nameof(reason));
        if (season.IsImported)
            return null;
        var withdrawal = new SignupWithdrawal { SeasonID = season.SeasonID, UserID = userID, Season = season, Timestamp = now, Reason = kept };
        withdrawal.Raise(new SignupWithdrawalRecorded(withdrawal));
        return withdrawal;
    }

    /// <summary>The most characters of a reason staff give (the player sees it).</summary>
    public const int MaxReasonLength = 300;

    /// <summary>A reason as it is kept: trimmed, none when blank.</summary>
    public static string? CleanReason(string? reason) => string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();

    /// <summary>A row as it was left, past the rules: for tests and the migration tests.</summary>
    internal static SignupWithdrawal Seed(int seasonID, int userID, DateTime? timestamp = null)
        => new() { SeasonID = seasonID, UserID = userID, Timestamp = timestamp ?? DateTime.UtcNow };

    // The key is internal: the database makes it, and tests may give one
    public int SignupWithdrawalID { get; internal set; }
    public int SeasonID { get; private set; }
    public int UserID { get; private set; }
    /// <summary>When staff withdrew the signup.</summary>
    public DateTime Timestamp { get; private set; }
    /// <summary>Why staff withdrew the signup, for the player and staff to see (nobody else): at most <see cref="MaxReasonLength"/> characters, none when staff gave none.</summary>
    public string? Reason { get; private set; }
    public Season Season { get; private set; } = null!;
    public User User { get; private set; } = null!;

    /// <summary>The withdrawal of <paramref name="userID"/> for <paramref name="seasonID"/>, for queries: whether they can't sign up again.</summary>
    public static Expression<Func<SignupWithdrawal, bool>> Of(int seasonID, int userID) => w => w.SeasonID == seasonID && w.UserID == userID;

    /// <summary>
    /// Staff withdrew the player's signup again, still choosing that they can't sign up again: the row has the new reason (none clears the old
    /// one) and time. Refused, with nothing changed, for a reason over <see cref="MaxReasonLength"/> characters.
    /// </summary>
    public void Renew(DateTime now, string? reason)
    {
        var kept = CleanReason(reason);
        if (kept?.Length > MaxReasonLength)
            throw new ArgumentException($"A reason is at most {MaxReasonLength} characters", nameof(reason));
        Timestamp = now;
        Reason = kept;
        Raise(new SignupWithdrawalRecorded(this));
    }

    /// <summary>The player can sign up again: the event that says so. The caller removes the row.</summary>
    public void Lift() => Raise(new SignupWithdrawalLifted(this));

    /// <summary>A merge of accounts moves the row to the account kept (the caller keeps one a season).</summary>
    public void MoveToUser(int userID) => UserID = userID;
}
