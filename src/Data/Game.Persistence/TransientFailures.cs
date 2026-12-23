namespace Pallasite.Game.Persistence;

/// <summary>
/// A deadlock, a lock wait that ran out and a busy database are ordinary answers of a database under load: the statement or the unit was rolled back and
/// nothing of it happened, so trying it again is harmless. The same three kinds on the three providers.
/// Careful with MySQL 1205 (lock wait timeout): it rolls back only the statement that waited, not the transaction. A unit of several statements is safe to
/// try again only after its transaction was rolled back (a deadlock, 1213, rolls the whole transaction back).
/// </summary>
public static class TransientFailures
{
    /// <summary>Waits between the attempts (the first try has none)</summary>
    private static readonly int[] WaitsMilliseconds = [15, 60, 150];

    public static bool IsTransient(Exception? e)
    {
        for (; e is not null; e = e.InnerException)
        {
            var transient = e switch
            {
                MySqlConnector.MySqlException m => m.Number is 1213 or 1205, // deadlock, lock wait timeout
                Npgsql.PostgresException p => p.SqlState is "40P01" or "40001", // deadlock, serialization failure
                Microsoft.Data.Sqlite.SqliteException s => s.SqliteErrorCode is 5 or 6, // busy, locked
                _ => false,
            };
            if (transient) return true;
        }

        return false;
    }

    /// <summary>
    /// Runs <paramref name="work"/>, and again (up to three more times, after a short wait) when it fails for a transient reason. Only for work that
    /// is one statement or one transaction that was rolled back: nothing outside the database may be done inside <paramref name="work"/>.
    /// </summary>
    public static async Task<T> RetryAsync<T>(Func<Task<T>> work, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(work);
        for (var attempt = 0;; attempt++)
        {
            try
            {
                return await work();
            }
            catch (Exception e) when (attempt < WaitsMilliseconds.Length && IsTransient(e))
            {
#pragma warning disable CA5394 // a pause that differs between two callers, not a secret
                await Task.Delay(WaitsMilliseconds[attempt] + Random.Shared.Next(0, 15), token);
#pragma warning restore CA5394
            }
        }
    }

    public static Task RetryAsync(Func<Task> work, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(work);
        return RetryAsync(async () =>
        {
            await work();
            return true;
        }, token);
    }
}
