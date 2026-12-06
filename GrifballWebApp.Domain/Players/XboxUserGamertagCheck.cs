namespace GrifballWebApp.Domain.Players;

/// <summary>
/// When the gamertag refresh last got an answer from Halo for an Xbox account, and whether Halo could still say whose it is: it
/// answers "Unknown" (or nothing) for an account it cannot resolve. One row an account, made by its first check and rewritten by
/// each later one: bookkeeping of the job, kept apart from the account so a check writes no history of it.
/// </summary>
public class XboxUserGamertagCheck
{
    /// <summary>For EF. A stamp begins with its first check: <see cref="First"/>.</summary>
    private XboxUserGamertagCheck() { }

    /// <summary>The account's first check, at <paramref name="at"/> (UTC); <paramref name="resolved"/> when Halo gave a gamertag.</summary>
    public static XboxUserGamertagCheck First(long xboxUserID, DateTime at, bool resolved = true)
        => new() { XboxUserID = xboxUserID, CheckedAt = at, NoLongerResolves = !resolved };

    public long XboxUserID { get; private set; }
    /// <summary>When Halo last answered for the account (UTC).</summary>
    public DateTime CheckedAt { get; private set; }
    /// <summary>Halo's last answer gave no gamertag ("Unknown" or blank); a later answer with one clears it.</summary>
    public bool NoLongerResolves { get; private set; }

    public virtual XboxUser XboxUser { get; private set; } = null!;

    /// <summary>Halo answered again, at <paramref name="at"/> (UTC): with a gamertag (<paramref name="resolved"/>) or without.</summary>
    public void Checked(DateTime at, bool resolved)
    {
        CheckedAt = at;
        NoLongerResolves = !resolved;
    }
}
