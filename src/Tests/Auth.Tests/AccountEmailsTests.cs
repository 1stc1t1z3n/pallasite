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
/// Account e-mails are unique ignoring case in the database (migration UniqueAccountEmails), on the three providers, like the names
/// (<see cref="AccountNamesTests"/>): two creates at once leave one account, addresses that differ only in case are one address, and
/// the migration stops before changing anything when a database already has two equal ones.
/// </summary>
public class AccountEmailsTests(TestDatabases databases)
{
    private const string MIGRATION = "_UniqueAccountEmails";
    private static readonly string[] Racers = ["first", "second"];

    public static TheoryData<DatabaseProvider> All => TestDatabases.All;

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

    private static AccountData Data(string name, string email) => new()
    {
        Id = Guid.NewGuid(), Username = name, Email = email, DeleteCode = "1234567", Status = 1, Password = "x",
        CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow,
    };

    private static Account Row(string name, string email) => new()
    {
        Id = Guid.NewGuid(), Username = name, Email = email, DeleteCode = "1234567", Status = 1, Password = "x",
        CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow,
    };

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
    public async Task TwoCreatesAtOnce_WithOneEmail_OneWins_AndTheOtherIsToldTheEmailIsTakenAsync(DatabaseProvider provider)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var services = Services(provider, await databases.CreateAsync(provider));
        await using (var setup = services.CreateAsyncScope())
        {
            await setup.ServiceProvider.GetRequiredService<AuthDbContext>().Database.MigrateAsync(ct);
        }

        using var gate = new Barrier(2);
        var attempts = Racers.Select(name => Task.Run(async () =>
        {
            await using var scope = services.CreateAsyncScope();
            var repository = scope.ServiceProvider.GetRequiredService<IAccountRepository>();
            gate.SignalAndWait(ct);
            try
            {
                await repository.CreateAsync(Data(name, "same@test.invalid"));
                return true;
            }
            catch (AccountEmailTakenException)
            {
                return false;
            }
        }, ct)).ToList();

        (await Task.WhenAll(attempts)).Count(won => won).Should().Be(1, "one wins and the other is told");
        await using var check = services.CreateAsyncScope();
        (await check.ServiceProvider.GetRequiredService<AuthDbContext>().Accounts.CountAsync(a => a.Email == "same@test.invalid", ct)).Should().Be(1);
    }

    [Theory]
    [MemberData(nameof(All))]
    public async Task EmailsThatDifferOnlyInCase_AreOneEmailAsync(DatabaseProvider provider)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var services = Services(provider, await databases.CreateAsync(provider));
        await using var scope = services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<AuthDbContext>().Database.MigrateAsync(ct);
        var accounts = scope.ServiceProvider.GetRequiredService<IAccountRepository>();

        await accounts.CreateAsync(Data("ann", "Ann@Test.invalid"));
        var same = () => accounts.CreateAsync(Data("ann2", "ann@test.INVALID"));

        await same.Should().ThrowAsync<AccountEmailTakenException>();
        (await accounts.CreateAsync(Data("ann3", "ann3@test.invalid"))).Username.Should().Be("ann3", "another address is fine");
    }

    [Theory]
    [MemberData(nameof(All))]
    public async Task TheMigration_StopsBeforeChangingAnything_WhenTwoEmailsDifferOnlyInCaseAsync(DatabaseProvider provider)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var services = Services(provider, await databases.CreateAsync(provider));
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AuthDbContext>();
        await MigrateBeforeAsync(db, ct);
        var (first, second, other) = (Row("one", "Same@Test.invalid"), Row("two", "sAME@test.invalid"), Row("three", "other@test.invalid"));
        db.Accounts.AddRange(first, second, other);
        await db.SaveChangesAsync(ct);
        var before = await db.Accounts.AsNoTracking().OrderBy(a => a.Username).Select(a => new { a.Id, a.Email }).ToListAsync(ct);

        var check = () => AccountNames.EnsureNoDuplicatesAsync(db, ct);
        var message = (await check.Should().ThrowAsync<InvalidOperationException>()).Which.Message;
        message.Should().Contain(first.Id.ToString()).And.Contain(second.Id.ToString()).And.Contain("Nothing was changed")
            .And.NotContain(other.Id.ToString()).And.NotContain("test.invalid", "an address does not go into a log");

        var migrate = () => db.Database.MigrateAsync(ct);
        await migrate.Should().ThrowAsync<Exception>("the index cannot be made with the two addresses");
        (await db.Database.GetAppliedMigrationsAsync(ct)).Should().NotContain(m => m.EndsWith(MIGRATION, StringComparison.Ordinal));
        (await db.Accounts.AsNoTracking().OrderBy(a => a.Username).Select(a => new { a.Id, a.Email }).ToListAsync(ct)).Should().BeEquivalentTo(before, "no account was changed or deleted");

        db.Accounts.Remove(await db.Accounts.SingleAsync(a => a.Id == second.Id, ct)); // the operator settles it
        await db.SaveChangesAsync(ct);
        await AccountNames.EnsureNoDuplicatesAsync(db, ct);
        await db.Database.MigrateAsync(ct);
        (await db.Database.GetPendingMigrationsAsync(ct)).Should().BeEmpty();
        db.Accounts.Add(Row("four", "SAME@test.invalid"));
        var refused = () => db.SaveChangesAsync(ct);
        (await refused.Should().ThrowAsync<DbUpdateException>()).Which.Should().Match<DbUpdateException>(e => AccountNames.Violates(e, AccountNames.EMAIL_INDEX));
    }

    [Theory]
    [MemberData(nameof(All))]
    public async Task TheMigration_RunsOnADatabaseWithNoDuplicateEmails_AndTheModelIsTheMigrationsAsync(DatabaseProvider provider)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var services = Services(provider, await databases.CreateAsync(provider));
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AuthDbContext>();
        await MigrateBeforeAsync(db, ct);
        db.Accounts.AddRange(Row("one", "one@test.invalid"), Row("two", "two@test.invalid"));
        await db.SaveChangesAsync(ct);

        await AccountNames.EnsureNoDuplicatesAsync(db, ct);
        await db.Database.MigrateAsync(ct);

        (await db.Accounts.CountAsync(ct)).Should().Be(3, "the seeded admin and the two");
        Assert.False(db.Database.HasPendingModelChanges(), "the model is the migrations'");
        await db.GetService<IMigrator>().MigrateAsync(PreviousOf(db), ct); // the way back drops the index and keeps the rows
        (await db.Accounts.CountAsync(ct)).Should().Be(3);
    }
}
