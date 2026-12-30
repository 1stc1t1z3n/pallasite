using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Pallasite.Auth.Persistence.Entities;

namespace Pallasite.Auth.Persistence;

public abstract class AuthDbContext : DbContext
{
    private readonly ILoggerFactory _loggerFactory;
    public DbSet<Account> Accounts { get; set; } = null!;
    public DbSet<AccountStatus> AccountStatus { get; set; } = null!;
    public DbSet<AccountSanction> AccountSanctions { get; set; } = null!;
    public DbSet<AccountCode> AccountCodes { get; set; } = null!;
    public DbSet<EmailOutboxEntry> EmailOutbox { get; set; } = null!;
    public DbSet<AccountEvent> AccountEvents { get; set; } = null!;
    public DbSet<AccountLogin> AccountLogins { get; set; } = null!;
    public DbSet<PasswordResetRequest> PasswordResetRequests { get; set; } = null!;

    protected AuthDbContext(ILoggerFactory loggerFactory)
    {
        _loggerFactory = loggerFactory;
    }

    /// <summary>
    /// The salt of the unusable password the lock writes: it tells a password the server took away from one the owner set.
    /// The hashed secret is random and kept nowhere, so a known salt gives nothing away
    /// </summary>
    public const string LockedSalt = "$2a$11$PallasiteSeedIsLocked.";

    /// <summary>
    /// Whether the seeded account admin has no password of anybody's: the public one of the seed, checked like a login,
    /// or the unusable one the lock put over it. Also true without the row or before this database has accounts (the
    /// migrations are about to seed it)
    /// </summary>
    public async Task<bool> HasNobodysPasswordAsync(CancellationToken token = default)
    {
        if (!(await Database.GetAppliedMigrationsAsync(token)).Intersect(Database.GetMigrations()).Any())
        {
            return true;
        }

        var hash = await SeedAccountPasswordAsync(token);
        return IsNobodys(hash);
    }

    /// <summary>
    /// Outside Development, replaces the public password of the seeded account admin (the migrations create it in
    /// every environment) by the hash of a random secret nobody knows, so nobody can log in with admin/admin.
    /// Only while the password is still the seed's: one the owner set is kept and nothing is written. Development is left
    /// alone (dotnet run, Aspire and the E2E tests log in with it).
    /// Returns whether the account is left without anybody's password (locked now or before).
    /// </summary>
    public async Task<bool> LockSeedAccountOutsideDevelopmentAsync(IHostEnvironment hostEnvironment,
        CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(hostEnvironment);
        if (hostEnvironment.IsDevelopment())
        {
            return false;
        }

        var logger = _loggerFactory.CreateLogger<AuthDbContext>();
        var hash = await SeedAccountPasswordAsync(token);
        if (!IsNobodys(hash))
        {
            logger.LogInformation("Left the seeded account admin as it is: its password is not the seeded one");
            return false;
        }

        if (string.IsNullOrEmpty(hash) || hash.StartsWith(LockedSalt, StringComparison.Ordinal))
        {
            logger.LogInformation("The seeded account admin has no usable password: nothing to lock");
            return true;
        }

        var unusable = BCrypt.Net.BCrypt.HashPassword(Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)), LockedSalt);
        await Accounts
            .Where(x => x.Id == Account.SeedAccountId && x.Password == hash) // not over a password set since the read
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Password, unusable), token);
        logger.LogWarning("Locked the seeded account admin: its password is public and the environment is not Development");
        return true;
    }

    private Task<string?> SeedAccountPasswordAsync(CancellationToken token) =>
        Accounts.IgnoreQueryFilters().AsNoTracking().Where(x => x.Id == Account.SeedAccountId)
            .Select(x => (string?)x.Password).SingleOrDefaultAsync(token);

    private static bool IsNobodys(string? hash)
    {
        if (string.IsNullOrEmpty(hash) || hash.StartsWith(LockedSalt, StringComparison.Ordinal))
        {
            return true;
        }

        try
        {
            return BCrypt.Net.BCrypt.Verify("admin", hash);
        }
        catch (BCrypt.Net.SaltParseException)
        {
            return false; // not a hash of ours: somebody wrote it
        }
    }

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        ArgumentNullException.ThrowIfNull(optionsBuilder);
        optionsBuilder.UseLoggerFactory(_loggerFactory);
        // the dependents (codes, logins, sanctions) are not filtered: they are deleted or anonymised with the account
        optionsBuilder.ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.CoreEventId.PossibleIncorrectRequiredNavigationWithQueryFilterInteractionWarning));
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        Account.Configure(modelBuilder.Entity<Account>(), Database);
        // an erased account (S2-64) does not exist for any route, query or login: only the erasure itself looks at the tombstone
        modelBuilder.Entity<Account>().HasQueryFilter(a => a.DeletedAt == null);
        Entities.AccountStatus.Configure(modelBuilder.Entity<AccountStatus>(), Database);
        AccountSanction.Configure(modelBuilder.Entity<AccountSanction>(), Database);
        AccountCode.Configure(modelBuilder.Entity<AccountCode>(), Database);
        EmailOutboxEntry.Configure(modelBuilder.Entity<EmailOutboxEntry>(), Database);
        AccountEvent.Configure(modelBuilder.Entity<AccountEvent>(), Database);
        AccountLogin.Configure(modelBuilder.Entity<AccountLogin>(), Database);
        PasswordResetRequest.Configure(modelBuilder.Entity<PasswordResetRequest>(), Database);
    }
}