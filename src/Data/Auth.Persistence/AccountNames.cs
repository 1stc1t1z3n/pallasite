using System.Data.Common;
using Microsoft.EntityFrameworkCore;

namespace Pallasite.Auth.Persistence;

/// <summary>An account with that name exists (names are unique ignoring case)</summary>
public sealed class AccountNameTakenException : InvalidOperationException
{
    public AccountNameTakenException(string userName) : base($"Account with \"{userName}\" already exists")
    {
    }
}

/// <summary>
/// Account names are unique ignoring case, in the database: the index of the migration <c>UniqueAccountNames</c>
/// (<c>lower(Username)</c> on SQLite and PostgreSQL; on MySQL a plain unique index, as its collations compare ignoring
/// case). The lookups before a create only give the friendly answer early; when two creates race, the index decides.
/// </summary>
public static class AccountNames
{
    public const string INDEX = "IX_accounts_Username_IgnoreCase";
    private const string MIGRATION = "_UniqueAccountNames";

    /// <summary>
    /// The insert broke the name index. The three providers name the index in the message (PostgreSQL "violates unique
    /// constraint", MySQL "Duplicate entry ... for key", SQLite "UNIQUE constraint failed: index")
    /// </summary>
    public static bool Violates(DbUpdateException exception) =>
        exception?.InnerException is DbException db && db.Message.Contains(INDEX, StringComparison.Ordinal);

    /// <summary>Groups of accounts whose names differ only in case (what the index would refuse), in the database's own comparison</summary>
    public static async Task<IReadOnlyList<IReadOnlyList<(Guid Id, string Name)>>> FindDuplicatesAsync(
        AuthDbContext db, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(db);
#pragma warning disable CA1862 // string.Equals with a comparison does not translate to SQL
        var keys = await db.Accounts.IgnoreQueryFilters().AsNoTracking().GroupBy(a => a.Username.ToLower())
            .Where(g => g.Count() > 1).Select(g => g.Key).ToListAsync(cancellationToken);
        if (keys.Count == 0)
        {
            return [];
        }

        var rows = await db.Accounts.IgnoreQueryFilters().AsNoTracking().Where(a => keys.Contains(a.Username.ToLower()))
            .OrderBy(a => a.Username).ThenBy(a => a.CreatedAt).Select(a => new { a.Id, a.Username }).ToListAsync(cancellationToken);
#pragma warning restore CA1862
        return [.. rows.GroupBy(r => r.Username.ToLowerInvariant()).Select(g => (IReadOnlyList<(Guid, string)>)[.. g.Select(r => (r.Id, r.Username))])];
    }

    /// <summary>
    /// Before <c>MigrateAsync</c>: if this database still has to run <c>UniqueAccountNames</c> and has names that differ only in
    /// case, throws with the ids and changes nothing (no account is renamed or deleted: which one is whose is for the operator
    /// to say). A new database, or one already migrated, has nothing to check.
    /// </summary>
    public static async Task EnsureNoDuplicatesAsync(AuthDbContext db, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(db);
        // this context's own: the history table may be shared with another context's migrations (one SQLite file), and a new database has none of ours
        var applied = (await db.Database.GetAppliedMigrationsAsync(cancellationToken)).Intersect(db.Database.GetMigrations());
        var pending = await db.Database.GetPendingMigrationsAsync(cancellationToken);
        if (!applied.Any() || !pending.Any(x => x.EndsWith(MIGRATION, StringComparison.Ordinal)))
        {
            return;
        }

        var groups = await FindDuplicatesAsync(db, cancellationToken);
        if (groups.Count == 0)
        {
            return;
        }

        var lines = groups.Select(g => "  " + string.Join(", ", g.Select(a => $"{a.Id} (\"{a.Name}\")")));
        throw new InvalidOperationException(
            "These accounts have names that differ only in case, and account names are now unique ignoring case. Nothing was changed. " +
            "Rename or remove all but one of each group, then start again:" + Environment.NewLine + string.Join(Environment.NewLine, lines));
    }
}
