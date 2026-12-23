using System.Data.Common;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Game.Tests.Extensions;

/// <summary>Refuses the next <see cref="Refusals"/> commits of a transaction as a busy database does (SQLite): a transient failure at the commit</summary>
internal sealed class CommitFailures : DbTransactionInterceptor
{
    public int Refusals;
    public int Refused;

    public override ValueTask<InterceptionResult> TransactionCommittingAsync(DbTransaction transaction, TransactionEventData eventData,
        InterceptionResult result, CancellationToken cancellationToken = default)
    {
        Check();
        return base.TransactionCommittingAsync(transaction, eventData, result, cancellationToken);
    }

    public override InterceptionResult TransactionCommitting(DbTransaction transaction, TransactionEventData eventData, InterceptionResult result)
    {
        Check();
        return base.TransactionCommitting(transaction, eventData, result);
    }

    private void Check()
    {
        if (Interlocked.Decrement(ref Refusals) < 0) return;
        Interlocked.Increment(ref Refused);
        throw new SqliteException("database is locked", 5);
    }
}
