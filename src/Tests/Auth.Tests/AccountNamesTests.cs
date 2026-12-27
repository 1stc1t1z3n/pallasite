using Auth.Tests.Extensions;
using AwesomeAssertions;
using Core.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Pallasite;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.Auth.Persistence;
using Pallasite.Auth.Persistence.Entities;
using Pallasite.Auth.Persistence.Extensions;
using Pallasite.Tests;
using Xunit;

#pragma warning disable CA1862, CA2025 // ToLower translates and Equals with a comparison does not; the barrier outlives the tasks that are awaited below
namespace Auth.Tests;

/// <summary>
/// Account names are unique ignoring case in the database (migration UniqueAccountNames), on the three providers: two creates at once
/// leave one account, names that differ only in case are one name, and the migration stops before changing anything when a database
/// already has two equal names.
/// </summary>
public class AccountNamesTests(TestDatabases databases)
{
    private const string MIGRATION = "_UniqueAccountNames";

    private static ServiceProvider Services(DatabaseProvider provider, string connectionString) => new ServiceCollection()
        .AddPallasiteTestLogger()
        .AddSingleton<IConfiguration>(_ => new ConfigurationBuilder().Build())
        .AddAuthDatabase()
        .Configure<DatabaseOptions>(HostingOptions.MODE_AUTH, opts =>
        {
            opts.ConnectionString = connectionString;
            opts.Provider = provider;
        })
        .BuildServiceProvider();

    private static AccountData Data(string name) => new()
    {
        Id = Guid.NewGuid(), Username = name, Email = $"{Guid.NewGuid():N}@test.invalid", DeleteCode = "1234567", Status = 1, Password = "x",
        CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow,
    };

    private static Account Row(string name) => new()
    {
        Id = Guid.NewGuid(), Username = name, Email = $"{Guid.NewGuid():N}@test.invalid", DeleteCode = "1234567", Status = 1, Password = "x",
        CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow,
    };

    [Theory]
    [MemberData(nameof(All))]
    public async Task TwoCreatesAtOnce_OneWins_AndTheOtherIsToldTheNameIsTakenAsync(DatabaseProvider provider)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var services = Services(provider, await databases.CreateAsync(provider));
        await using (var setup = services.CreateAsyncScope())
        {
            await setup.ServiceProvider.GetRequiredService<AuthDbContext>().Database.MigrateAsync(ct);
        }

        // the repository straight, so both go past the look-up that the manager makes: the index is the judge
        using var gate = new Barrier(2);
        var attempts = Enumerable.Range(0, 2).Select(_ => Task.Run(async () =>
        {
            await using var scope = services.CreateAsyncScope();
            var repository = scope.ServiceProvider.GetRequiredService<IAccountRepository>();
            gate.SignalAndWait(ct);
            try
            {
                await repository.CreateAsync(Data("racer"));
                return true;
            }
            catch (AccountNameTakenException)
            {
                return false;
            }
        }, ct)).ToList();

        (await Task.WhenAll(attempts)).Count(won => won).Should().Be(1, "one wins and the other is told");
        await using var check = services.CreateAsyncScope();
        (await check.ServiceProvider.GetRequiredService<AuthDbContext>().Accounts.CountAsync(a => a.Username == "racer", ct)).Should().Be(1);
    }

    [Theory]
    [MemberData(nameof(All))]
    public async Task NamesThatDifferOnlyInCase_AreOneName_ThroughTheManagerAsync(DatabaseProvider provider)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var services = Services(provider, await databases.CreateAsync(provider));
        await using var scope = services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<AuthDbContext>().Database.MigrateAsync(ct);
        var accounts = scope.ServiceProvider.GetRequiredService<IAccountManager>();

        await accounts.CreateAsync("Bob", "secret", "bob@test.invalid", "1234567");
        var same = () => accounts.CreateAsync("bOB", "secret", "bob2@test.invalid", "1234567");
        var upper = () => accounts.CreateAsync("BOB", "secret", "bob3@test.invalid", "1234567");

        await same.Should().ThrowAsync<AccountNameTakenException>();
        await upper.Should().ThrowAsync<AccountNameTakenException>();
        (await accounts.CreateAsync("Bobby", "secret", "bobby@test.invalid", "1234567")).Username.Should().Be("Bobby", "a different name is fine");
        (await scope.ServiceProvider.GetRequiredService<AuthDbContext>().Accounts.CountAsync(a => a.Username.ToLower().Contains("bob"), ct)).Should().Be(2);
    }

    [Theory]
    [MemberData(nameof(All))]
    public async Task TheMigration_StopsBeforeChangingAnything_WhenTwoNamesDifferOnlyInCaseAsync(DatabaseProvider provider)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var services = Services(provider, await databases.CreateAsync(provider));
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AuthDbContext>();
        await MigrateBeforeAsync(db, ct);
        var (first, second, other) = (Row("Dupe"), Row("dUPE"), Row("Fine"));
        db.Accounts.AddRange(first, second, other);
        await db.SaveChangesAsync(ct);
        var before = await db.Accounts.AsNoTracking().OrderBy(a => a.Username).Select(a => new { a.Id, a.Username }).ToListAsync(ct);

        var check = () => AccountNames.EnsureNoDuplicatesAsync(db, ct);
        var message = (await check.Should().ThrowAsync<InvalidOperationException>()).Which.Message;
        message.Should().Contain(first.Id.ToString()).And.Contain(second.Id.ToString()).And.Contain("Nothing was changed").And.NotContain(other.Id.ToString());

        var migrate = () => db.Database.MigrateAsync(ct);
        await migrate.Should().ThrowAsync<Exception>("the index cannot be made with the two names");
        (await db.Database.GetAppliedMigrationsAsync(ct)).Should().NotContain(m => m.EndsWith(MIGRATION, StringComparison.Ordinal));
        (await db.Accounts.AsNoTracking().OrderBy(a => a.Username).Select(a => new { a.Id, a.Username }).ToListAsync(ct)).Should().BeEquivalentTo(before, "no account was renamed or deleted");

        db.Accounts.Remove(await db.Accounts.SingleAsync(a => a.Id == second.Id, ct)); // the operator settles it
        await db.SaveChangesAsync(ct);
        await AccountNames.EnsureNoDuplicatesAsync(db, ct);
        await db.Database.MigrateAsync(ct);
        (await db.Database.GetPendingMigrationsAsync(ct)).Should().BeEmpty();
        db.Accounts.Add(Row("DUPE"));
        var refused = () => db.SaveChangesAsync(ct);
        (await refused.Should().ThrowAsync<DbUpdateException>()).Which.Should().Match<DbUpdateException>(e => AccountNames.Violates(e, AccountNames.INDEX));
    }

    [Theory]
    [MemberData(nameof(All))]
    public async Task TheMigration_RunsOnADatabaseWithNoDuplicates_AndTheCheckSaysNothingAsync(DatabaseProvider provider)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var services = Services(provider, await databases.CreateAsync(provider));
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AuthDbContext>();
        await AccountNames.EnsureNoDuplicatesAsync(db, ct); // a new database: nothing to check
        await MigrateBeforeAsync(db, ct);
        db.Accounts.AddRange(Row("One"), Row("Two"));
        await db.SaveChangesAsync(ct);

        await AccountNames.EnsureNoDuplicatesAsync(db, ct);
        await db.Database.MigrateAsync(ct);

        (await db.Accounts.CountAsync(ct)).Should().Be(3, "the seeded admin and the two");
        Assert.False(db.Database.HasPendingModelChanges(), "the model is the migrations'");
        await db.GetService<IMigrator>().MigrateAsync(PreviousOf(db), ct); // the way back drops the index and keeps the rows
        (await db.Accounts.CountAsync(ct)).Should().Be(3);
    }

    public static TheoryData<DatabaseProvider> All => TestDatabases.All;

    private static string PreviousOf(AuthDbContext db)
    {
        var all = db.Database.GetMigrations().ToList();
        return all[all.FindIndex(m => m.EndsWith(MIGRATION, StringComparison.Ordinal)) - 1];
    }

    /// <summary>The schema as it was before this migration (what a database that is being updated has)</summary>
    private static async Task MigrateBeforeAsync(AuthDbContext db, CancellationToken ct) =>
        await db.GetService<IMigrator>().MigrateAsync(PreviousOf(db), ct);

    [Theory]
    [MemberData(nameof(All))]
    public async Task TheDuplicateCheck_ListsWhatTheDatabaseWouldRefuse_WhateverItsCollationAsync(DatabaseProvider provider)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var services = Services(provider, await databases.CreateAsync(provider));
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AuthDbContext>();
        await MigrateBeforeAsync(db, ct);
        // MySQL's collation ignores accents too, so there "Joao" and "João" are one name; SQLite and PostgreSQL see two
        db.Accounts.AddRange(Row("Joao"), Row("João"), Row("JOAO"));
        await db.SaveChangesAsync(ct);

        var groups = await AccountNames.FindDuplicatesAsync(db, ct);

        groups.Should().OnlyContain(g => g.Count >= 2);
        var surplus = groups.SelectMany(g => g.Skip(1).Select(a => a.Id)).ToList();
        var migrate = () => db.Database.MigrateAsync(ct);
        if (groups.Count > 0)
        {
            await migrate.Should().ThrowAsync<Exception>("the check found names the index refuses");
            await db.Accounts.Where(a => surplus.Contains(a.Id)).ExecuteDeleteAsync(ct);
        }

        await migrate.Should().NotThrowAsync("with one of each group left, the index is made: the check lists what the database refuses, no more and no less");
    }
}
