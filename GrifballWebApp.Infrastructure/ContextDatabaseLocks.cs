using GrifballWebApp.Application.Database;
using GrifballWebApp.Application.Matchmaking;
using GrifballWebApp.Infrastructure.Matchmaking;
using Microsoft.EntityFrameworkCore;

namespace GrifballWebApp.Infrastructure;

/// <summary>The use cases' database locks (<see cref="IDatabaseLocks"/>), on <paramref name="context"/>'s connection and transaction.</summary>
/// <param name="context">The context whose connection holds the locks.</param>
/// <param name="time">The clock the queue lock's waits go by; the system's unless given.</param>
public sealed class ContextDatabaseLocks(GrifballContext context, TimeProvider? time = null) : IDatabaseLocks
{
    private readonly TimeProvider _time = time ?? TimeProvider.System;

    public Task LockSeasonRowAsync(int seasonID, CancellationToken ct = default)
    {
        if (context.Database.IsSqlite())
            return Task.CompletedTask;
        return context.Database.IsNpgsql()
            ? context.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM \"Event\".\"Seasons\" WHERE \"SeasonID\" = {seasonID} FOR UPDATE", ct)
            : context.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM [Event].[Seasons] WITH (UPDLOCK, HOLDLOCK) WHERE [SeasonID] = {seasonID}", ct);
    }

    public async Task<IAsyncDisposable> AcquireQueueLockAsync(TimeSpan? maxWait, CancellationToken ct = default)
    {
        try
        {
            return await context.Database.AcquireLockAsync(QueueService.LockName, _time, maxWait, ct);
        }
        catch (TimeoutException ex)
        {
            throw new QueueBusyException(QueueBusyException.Reply, ex);
        }
    }
}
