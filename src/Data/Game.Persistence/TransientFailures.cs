using Microsoft.EntityFrameworkCore;

namespace Pallasite.Game.Persistence;

/// <summary>
/// A deadlock, a lock wait that ran out and a busy database are ordinary answers of a database under load: the statement or the unit was rolled back and
/// nothing of it happened, so trying it again is harmless. The same three kinds on the three providers.
/// Careful with MySQL 1205 (lock wait timeout): it rolls back only the statement that waited, not the transaction. A unit of several statements is safe to
/// try again only after its transaction was rolled back (a deadlock, 1213, rolls the whole transaction back).
/// <para>
/// <see cref="TransactionAsync{T}"/> owns the transaction: begin, work, commit; on a transient failure it rolls back, forgets what the failed try began to
/// track, and runs all of it again. It is not EF's execution strategy (<c>EnableRetryOnFailure</c>): turned on for the whole context it refuses the
/// transactions that the code opens itself, and SQLite has none. Nothing outside the database may be done inside the work (it can run more than once).
/// A rule that the helper enforces in every run: an entity that was tracked before the try must not be changed, deleted or added by a
/// <c>SaveChanges</c> inside the work (a second try would not write it again and nobody would see it), so that throws <see cref="InvalidOperationException"/>
/// at once and nothing is committed. The work creates the entities it saves, or changes rows with <c>ExecuteUpdate</c>.
/// </para>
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

    /// <summary>
    /// Runs <paramref name="work"/> in a transaction of <paramref name="db"/> and commits it; when the database rolls it back for a transient reason
    /// (also at the commit: that outcome is certain, unlike a lost connection) the transaction is rolled back, the entities that the failed try added
    /// to the tracker are detached (nothing is saved twice), and the whole of it runs again, up to three more times.
    /// </summary>
    public static async Task<T> TransactionAsync<T>(DbContext db, Func<Task<T>> work, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(work);
        for (var attempt = 0;; attempt++)
        {
            var known = db.ChangeTracker.Entries().Select(x => x.Entity).ToHashSet(ReferenceEqualityComparer.Instance);
            await using var transaction = await db.Database.BeginTransactionAsync(token);
            void NothingKnownIsSaved(object? sender, SavingChangesEventArgs args)
            {
                db.ChangeTracker.DetectChanges();
                var touched = db.ChangeTracker.Entries().FirstOrDefault(x => known.Contains(x.Entity) && x.State is not (EntityState.Unchanged or EntityState.Detached));
                if (touched is not null)
                {
                    throw new InvalidOperationException($"A transaction run by {nameof(TransactionAsync)} saves a {touched.Metadata.ClrType.Name} that was tracked before it ({touched.State}): " +
                                                        "a second try would not write it again. Create the entities inside the work or use ExecuteUpdate.");
                }
            }

            db.SavingChanges += NothingKnownIsSaved;
            try
            {
                var result = await work();
                await transaction.CommitAsync(token);
                return result;
            }
            catch (Exception e) when (attempt < WaitsMilliseconds.Length && IsTransient(e))
            {
                try
                {
                    await transaction.RollbackAsync(CancellationToken.None);
                }
#pragma warning disable CA1031 // the rollback of a transaction that the database already ended may fail: the try is over either way
                catch (Exception)
#pragma warning restore CA1031
                {
                    // nothing left to roll back
                }

                foreach (var entry in db.ChangeTracker.Entries().Where(x => !known.Contains(x.Entity)).ToArray()) entry.State = EntityState.Detached;
#pragma warning disable CA5394
                await Task.Delay(WaitsMilliseconds[attempt] + Random.Shared.Next(0, 15), token);
#pragma warning restore CA5394
            }
            finally
            {
                db.SavingChanges -= NothingKnownIsSaved;
            }
        }
    }
}
