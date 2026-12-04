using Microsoft.EntityFrameworkCore.Diagnostics;
using System.Data.Common;

namespace GrifballWebApp.Application.Test.TestDoubles;

/// <summary>Fails each rollback while <paramref name="fails"/> says to, as a connection that is gone does: a test's way to
/// check that a service still reports the failure that made it roll back.</summary>
internal sealed class FailingRollbacks(Func<bool> fails) : DbTransactionInterceptor
{
    public const string Message = "The connection is gone";

    public override ValueTask<InterceptionResult> TransactionRollingBackAsync(DbTransaction transaction, TransactionEventData eventData,
        InterceptionResult result, CancellationToken cancellationToken = default)
        => fails() ? throw new IOException(Message) : base.TransactionRollingBackAsync(transaction, eventData, result, cancellationToken);
}

/// <summary>Fails each query while <paramref name="fails"/> says to, as a connection that is gone does.</summary>
internal sealed class FailingQueries(Func<bool> fails) : DbCommandInterceptor
{
    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData,
        InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        => fails() ? throw new IOException(FailingRollbacks.Message) : base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
}
