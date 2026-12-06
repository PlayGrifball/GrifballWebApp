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

    /// <summary>The account's first check came to a server error for it alone, at <paramref name="at"/> (UTC).</summary>
    public static XboxUserGamertagCheck FirstBroken(long xboxUserID, DateTime at)
        => new() { XboxUserID = xboxUserID, CheckedAt = at, NoLongerResolves = true, HaloErrors = true, HaloErrorsSince = at };

    public long XboxUserID { get; private set; }
    /// <summary>When Halo last answered for the account, or last returned a server error for it (UTC).</summary>
    public DateTime CheckedAt { get; private set; }
    /// <summary>Halo's last answer gave no gamertag ("Unknown" or blank), or was a server error for the account alone
    /// (<see cref="HaloErrors"/>); a later answer with a gamertag clears it.</summary>
    public bool NoLongerResolves { get; private set; }
    /// <summary>Halo returns a server error for this account asked about alone: no answer at all, which is not "Unknown". Such an
    /// account is also <see cref="NoLongerResolves"/>, is left out of the regular refresh batches, and any answer clears it.</summary>
    public bool HaloErrors { get; private set; }
    /// <summary>When Halo first returned the error in its current row of them (UTC); null while <see cref="HaloErrors"/> is false.</summary>
    public DateTime? HaloErrorsSince { get; private set; }

    public virtual XboxUser XboxUser { get; private set; } = null!;

    /// <summary>Halo answered again, at <paramref name="at"/> (UTC): with a gamertag (<paramref name="resolved"/>) or without. Either
    /// way it answered, so the account no longer has <see cref="HaloErrors"/>.</summary>
    public void Checked(DateTime at, bool resolved)
    {
        CheckedAt = at;
        NoLongerResolves = !resolved;
        HaloErrors = false;
        HaloErrorsSince = null;
    }

    /// <summary>Halo returned a server error for the account alone, at <paramref name="at"/> (UTC): it is unresolved, and when the
    /// row of errors began is kept.</summary>
    public void Broke(DateTime at)
    {
        CheckedAt = at;
        NoLongerResolves = true;
        HaloErrors = true;
        HaloErrorsSince ??= at;
    }
}
