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

/// <summary>An account with that e-mail exists (e-mails are unique ignoring case)</summary>
public sealed class AccountEmailTakenException : InvalidOperationException
{
    public AccountEmailTakenException() : base("An account with that e-mail already exists")
    {
    }
}

/// <summary>
/// Account names and e-mails are unique ignoring case, in the database: the indexes of the migrations <c>UniqueAccountNames</c> and
/// <c>UniqueAccountEmails</c> (<c>lower(...)</c> on SQLite and PostgreSQL; on MySQL a plain unique index, as its collations compare
/// ignoring case). The lookups before a create only give the friendly answer early; when two creates race, the index decides.
/// </summary>
public static class AccountNames
{
    public const string INDEX = "IX_accounts_Username_IgnoreCase";
    public const string EMAIL_INDEX = "IX_accounts_Email_IgnoreCase";
    private const string MIGRATION = "_UniqueAccountNames";
    private const string EMAIL_MIGRATION = "_UniqueAccountEmails";

    /// <summary>
    /// The insert broke <paramref name="index"/>. The three providers name the index in the message (PostgreSQL "violates unique
    /// constraint", MySQL "Duplicate entry ... for key", SQLite "UNIQUE constraint failed: index")
    /// </summary>
    public static bool Violates(DbUpdateException exception, string index = INDEX) =>
        exception?.InnerException is DbException db && db.Message.Contains(index, StringComparison.Ordinal);

    /// <summary>
    /// Groups of accounts whose names differ only in case, as the database compares them: the groups are the database's own (the
    /// key it grouped by, and the rows it finds for that key), so what it would refuse is what is listed, whatever its collation
    /// </summary>
    public static async Task<IReadOnlyList<IReadOnlyList<(Guid Id, string Name)>>> FindDuplicatesAsync(
        AuthDbContext db, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(db);
#pragma warning disable CA1862 // string.Equals with a comparison does not translate to SQL
        var keys = await db.Accounts.IgnoreQueryFilters().AsNoTracking().GroupBy(a => a.Username.ToLower())
            .Where(g => g.Count() > 1).Select(g => g.Key).ToListAsync(cancellationToken);
        var groups = new List<IReadOnlyList<(Guid, string)>>();
        foreach (var key in keys)
        {
            var rows = await db.Accounts.IgnoreQueryFilters().AsNoTracking().Where(a => a.Username.ToLower() == key)
                .OrderBy(a => a.CreatedAt).ThenBy(a => a.Id).Select(a => new { a.Id, a.Username }).ToListAsync(cancellationToken);
            groups.Add([.. rows.Select(r => (r.Id, r.Username))]);
        }
#pragma warning restore CA1862
        return groups;
    }

    /// <summary>The same for e-mails: only the ids (an address is personal data and does not go into a log)</summary>
    public static async Task<IReadOnlyList<IReadOnlyList<Guid>>> FindEmailDuplicatesAsync(
        AuthDbContext db, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(db);
#pragma warning disable CA1862 // string.Equals with a comparison does not translate to SQL
        var keys = await db.Accounts.IgnoreQueryFilters().AsNoTracking().GroupBy(a => a.Email.ToLower())
            .Where(g => g.Count() > 1).Select(g => g.Key).ToListAsync(cancellationToken);
        var groups = new List<IReadOnlyList<Guid>>();
        foreach (var key in keys)
        {
            groups.Add(await db.Accounts.IgnoreQueryFilters().AsNoTracking().Where(a => a.Email.ToLower() == key)
                .OrderBy(a => a.CreatedAt).ThenBy(a => a.Id).Select(a => a.Id).ToListAsync(cancellationToken));
        }
#pragma warning restore CA1862
        return groups;
    }

    /// <summary>
    /// Before <c>MigrateAsync</c>: if this database still has to run <c>UniqueAccountNames</c> or <c>UniqueAccountEmails</c> and has
    /// names, or e-mails, that differ only in case, throws with the ids and changes nothing (no account is renamed or deleted: which
    /// one is whose is for the operator to say). A new database, or one already migrated, has nothing to check.
    /// </summary>
    public static async Task EnsureNoDuplicatesAsync(AuthDbContext db, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(db);
        // this context's own: the history table may be shared with another context's migrations (one SQLite file), and a new database has none of ours
        var applied = (await db.Database.GetAppliedMigrationsAsync(cancellationToken)).Intersect(db.Database.GetMigrations());
        var pending = (await db.Database.GetPendingMigrationsAsync(cancellationToken)).ToList();
        if (!applied.Any())
        {
            return;
        }

        var lines = new List<string>();
        if (pending.Any(x => x.EndsWith(MIGRATION, StringComparison.Ordinal)))
        {
            lines.AddRange((await FindDuplicatesAsync(db, cancellationToken)).Select(g => "  names: " + string.Join(", ", g.Select(a => $"{a.Id} (\"{a.Name}\")"))));
        }

        if (pending.Any(x => x.EndsWith(EMAIL_MIGRATION, StringComparison.Ordinal)))
        {
            lines.AddRange((await FindEmailDuplicatesAsync(db, cancellationToken)).Select(g => "  e-mails: " + string.Join(", ", g)));
        }

        if (lines.Count == 0)
        {
            return;
        }

        throw new InvalidOperationException(
            "These accounts have names, or e-mails, that differ only in case, and both are now unique ignoring case. Nothing was changed. " +
            "Rename, change or remove all but one of each group, then start again:" + Environment.NewLine + string.Join(Environment.NewLine, lines));
    }
}
