using System.Data.Common;
using Core.Persistence;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using Pallasite.Tests;
using Testcontainers.MySql;
using Testcontainers.PostgreSql;
using Xunit;
using Xunit.v3;

[assembly: AssemblyFixture(typeof(TestDatabases))]

namespace Pallasite.Tests;

/// <summary>
/// The three database providers for tests that must behave the same on all of them (types, precision, transactions).
/// One MySQL and one PostgreSQL container per test assembly, started on first use, on 127.0.0.1 only
/// (<see cref="LoopbackContainers"/>); each <see cref="CreateAsync"/> is a new empty database. Without Docker, the
/// MySQL and PostgreSQL cases are skipped with the reason, not failed. CI sets <c>PALLASITE_REQUIRE_DOCKER=1</c>: there
/// a missing Docker fails them, so a green run always means the real databases ran. <c>PALLASITE_DB_PROVIDER</c>
/// (<c>mysql</c> or <c>postgresql</c>) limits a run to that one server, for the job of that provider.
/// </summary>
public sealed class TestDatabases : IAsyncDisposable
{
    // the images of MigrateTests (official Docker Hub images)
    private const string MYSQL_IMAGE = "mysql:9.7.2";
    private const string POSTGRES_IMAGE = "postgres:18.4-alpine3.24";

    public static TheoryData<DatabaseProvider> All =>
        [DatabaseProvider.SQLITE, DatabaseProvider.MYSQL, DatabaseProvider.POSTGRESQL];

    /// <summary>
    /// The <see cref="DatabaseProvider"/> argument of the running theory, SQLite for a fact: lets a class that builds
    /// its database before the test (InitializeAsync) run a few of its tests on every provider
    /// </summary>
    public static DatabaseProvider CurrentProvider =>
        (TestContext.Current.Test as IXunitTest)?.TestMethodArguments.OfType<DatabaseProvider>()
        .Select(x => (DatabaseProvider?)x).FirstOrDefault() ?? DatabaseProvider.SQLITE;

    private readonly SemaphoreSlim _lock = new(1, 1);
    private MySqlContainer? _mysql;
    private PostgreSqlContainer? _postgres;

    /// <summary>The connection string of a new, empty database (the migrations create it)</summary>
    public async Task<string> CreateAsync(DatabaseProvider provider)
    {
        if (provider == DatabaseProvider.SQLITE)
        {
            return $"Data Source={Guid.NewGuid():N}.testdb;";
        }

        var only = Environment.GetEnvironmentVariable("PALLASITE_DB_PROVIDER");
        if (!string.IsNullOrEmpty(only) && !string.Equals(only, provider.ToString(), StringComparison.OrdinalIgnoreCase))
        {
            Assert.Skip($"This run is for {only} only");
        }

        string server;
        await _lock.WaitAsync(TestContext.Current.CancellationToken);
        try
        {
            server = provider switch
            {
                // root and the postgres superuser: each test creates its own database
                DatabaseProvider.MYSQL => (_mysql ??= await StartAsync(() => new MySqlBuilder(MYSQL_IMAGE)
                    .WithUsername("root").WithPassword("metin2")
                    // a run creates about 150 databases here and as many on PostgreSQL: their files are in memory, as
                    // the disk of a CI machine stalled for seconds on them, long enough for a new connection to fail
                    .WithTmpfsMount("/var/lib/mysql")
                    .WithCommand(LoopbackContainers.MysqlNoNativeAio, "--skip-log-bin", "--connect-timeout=60")
                    .OnLoopbackOnly().Build())).GetConnectionString(),
                DatabaseProvider.POSTGRESQL => (_postgres ??= await StartAsync(() => new PostgreSqlBuilder(POSTGRES_IMAGE)
                    .WithUsername("postgres").WithPassword("metin2")
                    .WithTmpfsMount("/var/lib/postgresql")
                    // each test has its own database, so its own pool of connections that stay open for minutes
                    .WithCommand("-c", "max_connections=500").OnLoopbackOnly().Build())).GetConnectionString(),
                _ => throw new ArgumentOutOfRangeException(nameof(provider), provider, null),
            };
        }
        finally
        {
            _lock.Release();
        }

        var builder = new DbConnectionStringBuilder { ConnectionString = server };
        builder["Database"] = $"t{Guid.NewGuid():N}";
        // a busy server is waited for (the drivers give up after 15 s)
        builder[provider == DatabaseProvider.MYSQL ? "Connection Timeout" : "Timeout"] = 60;
        return builder.ConnectionString;
    }

    /// <param name="build">The builder's Build(): without a Docker endpoint it is Build() that throws (Validate)</param>
    private static async Task<T> StartAsync<T>(Func<T> build) where T : class, IContainer
    {
        T? container = null;
        try
        {
            container = build();
            await container.StartWithLogAsync(TestContext.Current.CancellationToken);
            return container;
        }
        catch (DockerUnavailableException e)
        {
            if (container is not null) await container.DisposeAsync();
            if (Environment.GetEnvironmentVariable("PALLASITE_REQUIRE_DOCKER") == "1") throw;
            Assert.Skip($"Docker is not available, so this provider is not tested here: {e.Message}");
            throw; // unreachable: Assert.Skip throws
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_mysql is not null) await _mysql.DisposeAsync();
        if (_postgres is not null) await _postgres.DisposeAsync();
        _lock.Dispose();
    }
}
