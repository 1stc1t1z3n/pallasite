using System.Data.Common;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Pallasite.Game.Database;

/// <summary>
/// SQLite does its work on the thread that asks, its "async" calls too, and on a locked database it sleeps and tries again. A call that begins
/// on the tick (or on the thread in its place after the stop) would hold the whole server (rule 2), so it begins on a pool
/// thread here; the caller's await comes back to the tick by its own context, as with the other databases, whose drivers are asynchronous and are left alone. One place for every EF call on the game database;
/// a synchronous call is not covered (the build refuses one in an async method).
/// </summary>
internal sealed class DatabaseOffTheTick(SimulationThread tick) : DbCommandInterceptor, IDbTransactionInterceptor
{
    private bool Holds(object? called) => tick.IsTurn && called is SqliteCommand or SqliteConnection or SqliteTransaction;

    public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData,
        InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        if (result.HasResult || !Holds(command)) return result;
        return InterceptionResult<DbDataReader>.SuppressWithResult(
            await Task.Run(() => command.ExecuteReaderAsync(cancellationToken), cancellationToken));
    }

    public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData,
        InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        if (result.HasResult || !Holds(command)) return result;
        return InterceptionResult<int>.SuppressWithResult(await Task.Run(() => command.ExecuteNonQueryAsync(cancellationToken), cancellationToken));
    }

    public override async ValueTask<InterceptionResult<object>> ScalarExecutingAsync(DbCommand command, CommandEventData eventData,
        InterceptionResult<object> result, CancellationToken cancellationToken = default)
    {
        if (result.HasResult || !Holds(command)) return result;
        return InterceptionResult<object>.SuppressWithResult((await Task.Run(() => command.ExecuteScalarAsync(cancellationToken), cancellationToken))!);
    }

    // SQLite takes the write lock where a transaction begins, and waits for it there
    public async ValueTask<InterceptionResult<DbTransaction>> TransactionStartingAsync(DbConnection connection, TransactionStartingEventData eventData,
        InterceptionResult<DbTransaction> result, CancellationToken cancellationToken = default)
    {
        if (result.HasResult || !Holds(connection)) return result;
        return InterceptionResult<DbTransaction>.SuppressWithResult(await Task.Run(
            async () => await connection.BeginTransactionAsync(eventData.IsolationLevel, cancellationToken), cancellationToken));
    }

    public async ValueTask<InterceptionResult> TransactionCommittingAsync(DbTransaction transaction, TransactionEventData eventData,
        InterceptionResult result, CancellationToken cancellationToken = default)
    {
        if (result.IsSuppressed || !Holds(transaction)) return result;
        await Task.Run(() => transaction.CommitAsync(cancellationToken), cancellationToken);
        return InterceptionResult.Suppress();
    }
}
