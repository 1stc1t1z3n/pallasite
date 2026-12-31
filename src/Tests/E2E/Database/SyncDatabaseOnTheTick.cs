using System.Collections.Concurrent;
using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Pallasite.Game;

namespace E2E;

/// <summary>
/// Notes every synchronous database call that begins on the tick: DatabaseOffTheTick moves only the asynchronous ones, so this one would hold
/// the server. <see cref="TestServer"/> fails the test that made one.
/// </summary>
internal sealed class SyncDatabaseOnTheTick(SimulationThread tick, ConcurrentQueue<string> seen) : DbCommandInterceptor, IDbTransactionInterceptor
{
    private void Note(string what)
    {
        if (tick.IsCurrent) seen.Enqueue($"{what}\n{Environment.StackTrace}");
    }

    public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
    {
        Note(command.CommandText);
        return result;
    }

    public override InterceptionResult<int> NonQueryExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<int> result)
    {
        Note(command.CommandText);
        return result;
    }

    public override InterceptionResult<object> ScalarExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<object> result)
    {
        Note(command.CommandText);
        return result;
    }

    public InterceptionResult<DbTransaction> TransactionStarting(DbConnection connection, TransactionStartingEventData eventData,
        InterceptionResult<DbTransaction> result)
    {
        Note("begin transaction");
        return result;
    }

    public InterceptionResult TransactionCommitting(DbTransaction transaction, TransactionEventData eventData, InterceptionResult result)
    {
        Note("commit");
        return result;
    }
}
