using Auth.Tests.Extensions;
using AwesomeAssertions;
using Core.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Pallasite;
using Pallasite.Auth.Persistence;
using Pallasite.Auth.Persistence.Extensions;
using Xunit;
using Pallasite.Tests;

namespace Auth.Tests;

/// <param name="databases">MySQL and PostgreSQL databases on the containers of the test process</param>
public class MigrateTests(TestDatabases databases)
{
    [Fact]
    public async Task MysqlAsync()
    {
        await ExecuteMigrateAsync(DatabaseProvider.MYSQL, await databases.CreateAsync(DatabaseProvider.MYSQL));
        Assert.True(true);
    }

    [Fact]
    public async Task PostgresqlAsync()
    {
        await ExecuteMigrateAsync(DatabaseProvider.POSTGRESQL, await databases.CreateAsync(DatabaseProvider.POSTGRESQL));
        Assert.True(true);
    }

    [Fact]
    public async Task SqliteAsync()
    {
        var fileName = $"{Guid.NewGuid()}.testdb";
        await ExecuteMigrateAsync(DatabaseProvider.SQLITE, $"Data Source={fileName};");
        Assert.True(true);
    }

    private static async Task ExecuteMigrateAsync(DatabaseProvider provider, string connectionString)
    {
        var services = new ServiceCollection()
            .AddPallasiteTestLogger()
            .AddSingleton<IConfiguration>(_ => new ConfigurationBuilder().Build())
            .AddAuthDatabase()
            .Configure<DatabaseOptions>(HostingOptions.MODE_AUTH, opts =>
            {
                opts.ConnectionString = connectionString;
                opts.Provider = provider;
            })
            .BuildServiceProvider();
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AuthDbContext>();
        await db.Database.MigrateAsync(TestContext.Current.CancellationToken);
        Assert.False(db.Database.HasPendingModelChanges(), $"the {provider} migrations do not match the model");

        // The rollback plan of AddAccountSanctions: down to the first migration (the tables go, the accounts stay), and up again
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync(db.Database.GetMigrations().First());
        (await db.Accounts.IgnoreQueryFilters().CountAsync(TestContext.Current.CancellationToken)).Should().BeGreaterThan(0); // the old schema has no DeletedAt column for the filter
        var gone = () => db.AccountSanctions.CountAsync(TestContext.Current.CancellationToken);
        await gone.Should().ThrowAsync<Exception>();
        await db.Database.MigrateAsync(TestContext.Current.CancellationToken);
        (await db.AccountSanctions.CountAsync(TestContext.Current.CancellationToken)).Should().Be(0);
    }
}