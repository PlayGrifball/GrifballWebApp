namespace GrifballWebApp.Domain.Players;

/// <summary>
/// When the gamertag refresh last got a gamertag from Halo for an Xbox account, whether or not it had changed. One row an
/// account, made by its first check and rewritten by each later one: bookkeeping of the job, kept apart from the account so a
/// check writes no history of it.
/// </summary>
public class XboxUserGamertagCheck
{
    /// <summary>For EF. A stamp begins with its first check: <see cref="First"/>.</summary>
    private XboxUserGamertagCheck() { }

    /// <summary>The account's first check, at <paramref name="at"/> (UTC).</summary>
    public static XboxUserGamertagCheck First(long xboxUserID, DateTime at)
        => new() { XboxUserID = xboxUserID, CheckedAt = at };

    public long XboxUserID { get; private set; }
    /// <summary>When Halo last gave the account's gamertag (UTC).</summary>
    public DateTime CheckedAt { get; private set; }

    public virtual XboxUser XboxUser { get; private set; } = null!;

    /// <summary>The account was checked again, at <paramref name="at"/> (UTC).</summary>
    public void Checked(DateTime at) => CheckedAt = at;
}
