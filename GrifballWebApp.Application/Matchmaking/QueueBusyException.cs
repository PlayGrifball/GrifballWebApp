namespace GrifballWebApp.Application.Matchmaking;

/// <summary>
/// A staff action could not take the matchmaking queue's lock in time: the queue's tick holds it across its Halo downloads
/// (the queue's tick, or another staff change). Nothing was changed; the caller says to try again (Discord replies <see cref="Reply"/>, the site a 409).
/// </summary>
public sealed class QueueBusyException : Exception
{
    /// <summary>How long a staff action waits for the queue's lock before giving up.</summary>
    public static readonly TimeSpan StaffWait = TimeSpan.FromSeconds(5);

    /// <summary>What staff are told: on Discord and on the site.</summary>
    public const string Reply = "The queue is busy right now. Try again in a moment.";

    public QueueBusyException() : base(Reply)
    {
    }

    public QueueBusyException(string message) : base(message)
    {
    }

    public QueueBusyException(string message, Exception innerException) : base(message, innerException)
    {
    }
}
