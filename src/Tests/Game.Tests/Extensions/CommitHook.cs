using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Game.Tests.Extensions;

/// <summary>Runs something once before a commit (to hold the write), or after it (as a connection that fails right after it)</summary>
internal sealed class CommitHook : DbTransactionInterceptor
{
    public Func<Task>? After;
    public Func<Task>? Before;

    public override async ValueTask<InterceptionResult> TransactionCommittingAsync(DbTransaction transaction, TransactionEventData eventData,
        InterceptionResult result, CancellationToken cancellationToken = default)
    {
        var before = Interlocked.Exchange(ref Before, null);
        if (before is not null) await before();
        return result;
    }

    public override async Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData eventData,
        CancellationToken cancellationToken = default)
    {
        var after = Interlocked.Exchange(ref After, null);
        if (after is not null) await after();
    }
}
