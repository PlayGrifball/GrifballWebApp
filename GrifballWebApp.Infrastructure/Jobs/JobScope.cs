namespace GrifballWebApp.Infrastructure.Jobs;

/// <summary>
/// Whether the scope is a background job's run (<see cref="JobUser.Apply"/> marks every one, started by someone or scheduled),
/// rather than a request or a Discord interaction. The staff audit log keeps what staff do by hand, not every change a job they
/// started makes.
/// </summary>
public sealed class JobScope
{
    /// <summary>The scope runs a job.</summary>
    public bool InJob { get; private set; }

    /// <summary>Marks the scope as a job's run.</summary>
    public void Enter() => InJob = true;
}
