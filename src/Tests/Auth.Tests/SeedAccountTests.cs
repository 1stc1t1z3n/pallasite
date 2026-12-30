using System.Net;
using Auth.Tests.Extensions;
using Core.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Pallasite;
using Pallasite.API;
using Pallasite.Auth.PacketHandlers;
using Pallasite.Auth.Packets;
using Pallasite.Auth.Persistence;
using Pallasite.Auth.Persistence.Entities;
using Pallasite.Auth.Persistence.Extensions;
using Pallasite.Caching;
using Pallasite.Caching.InMemory;
using Pallasite.Tests;
using Pallasite.Auth;
using Xunit;

namespace Auth.Tests;

/// <summary>
/// S1-30: the account admin/admin seeded by the migrations cannot log in outside Development. On the three providers
/// (S1-43): the lock is an ExecuteUpdate on the seeded row.
/// </summary>
public class SeedAccountTests(TestDatabases databases)
{
    public static TheoryData<DatabaseProvider, string, bool> Cases
    {
        get
        {
            var cases = new TheoryData<DatabaseProvider, string, bool>();
            foreach (var provider in TestDatabases.All)
            {
                cases.Add(provider, "Production", true);
                cases.Add(provider, "Staging", true);
                cases.Add(provider, "Development", false);
            }

            return cases;
        }
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task LockSeedAccountOutsideDevelopment_AdminAdminLoginAsync(DatabaseProvider provider,
        string environment, bool locks)
    {
        var connectionString = await databases.CreateAsync(provider);
        var ct = TestContext.Current.CancellationToken;
        var hostEnvironment = Substitute.For<IHostEnvironment>();
        hostEnvironment.EnvironmentName.Returns(environment);
        using var log = new PacketLogRedactionTests.ListLoggerProvider();
        await using var services = Services(provider, connectionString, log);
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AuthDbContext>();
        Assert.True(await db.HasNobodysPasswordAsync(ct), "no accounts yet: the migrations are about to seed it");
        await db.Database.MigrateAsync(ct);
        Assert.True(await LoginAsync(scope.ServiceProvider), "the migrations seed admin/admin");
        Assert.True(await db.HasNobodysPasswordAsync(ct));

        log.Messages.Clear(); // the migrations log the seed INSERT
        Assert.Equal(locks, await db.LockSeedAccountOutsideDevelopmentAsync(hostEnvironment, ct));
        var first = await PasswordAsync(db, ct);
        Assert.Equal(locks, await db.LockSeedAccountOutsideDevelopmentAsync(hostEnvironment, ct)); // the next start
        Assert.Equal(first, await PasswordAsync(db, ct));

        Assert.Equal(!locks, await LoginAsync(scope.ServiceProvider));
        Assert.True(await db.HasNobodysPasswordAsync(ct), "locked or seeded, it is nobody's");
        Assert.Equal(locks, first.StartsWith(AuthDbContext.LockedSalt, StringComparison.Ordinal));
        Assert.Equal(locks ? 1 : 0, log.Messages.Count(m => m.Contains("UPDATE", StringComparison.Ordinal)));
        Assert.DoesNotContain(log.Messages, m => m.Contains("$2", StringComparison.Ordinal)); // no bcrypt hash
    }

    [Theory]
    [MemberData(nameof(TestDatabases.All), MemberType = typeof(TestDatabases))]
    public async Task LockSeedAccount_WithTheOwnersPassword_KeepsItOverTwoStartsAsync(DatabaseProvider provider)
    {
        var connectionString = await databases.CreateAsync(provider);
        var ct = TestContext.Current.CancellationToken;
        var hostEnvironment = Substitute.For<IHostEnvironment>();
        hostEnvironment.EnvironmentName.Returns("Production");
        using var log = new PacketLogRedactionTests.ListLoggerProvider();
        await using var services = Services(provider, connectionString, log);
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AuthDbContext>();
        await db.Database.MigrateAsync(ct);
        var own = BCrypt.Net.BCrypt.HashPassword("of-the-owner", 4);
        await db.Accounts.Where(x => x.Id == Account.SeedAccountId)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Password, own).SetProperty(x => x.Username, "owner")
                .SetProperty(x => x.Email, "owner@example.com"), ct);
        log.Messages.Clear();

        for (var start = 0; start < 2; start++)
        {
            Assert.False(await db.LockSeedAccountOutsideDevelopmentAsync(hostEnvironment, ct));
            Assert.False(await db.HasNobodysPasswordAsync(ct));
        }

        Assert.Equal(own, await PasswordAsync(db, ct));
        Assert.DoesNotContain(log.Messages, m => m.Contains("UPDATE", StringComparison.Ordinal));
        Assert.DoesNotContain(log.Messages, m => m.Contains("$2", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("")]
    [InlineData("typed-in-as-it-is")]
    [InlineData("$2a$11$cut-short")]
    public async Task LockSeedAccount_WithAValueThatIsNoHash_CountsAsNobodysAsync(string stored)
    {
        var connectionString = await databases.CreateAsync(DatabaseProvider.SQLITE);
        var ct = TestContext.Current.CancellationToken;
        var hostEnvironment = Substitute.For<IHostEnvironment>();
        hostEnvironment.EnvironmentName.Returns("Production");
        using var log = new PacketLogRedactionTests.ListLoggerProvider();
        await using var services = Services(DatabaseProvider.SQLITE, connectionString, log);
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AuthDbContext>();
        await db.Database.MigrateAsync(ct);
        await db.Accounts.Where(x => x.Id == Account.SeedAccountId)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Password, stored), ct);

        Assert.True(await db.HasNobodysPasswordAsync(ct));
        Assert.True(await db.LockSeedAccountOutsideDevelopmentAsync(hostEnvironment, ct));
        Assert.Equal(stored, await PasswordAsync(db, ct)); // nobody can log in with it: nothing to write
    }

    private static Task<string> PasswordAsync(AuthDbContext db, CancellationToken ct) =>
        db.Accounts.AsNoTracking().Where(x => x.Id == Account.SeedAccountId).Select(x => x.Password).SingleAsync(ct);

    private static ServiceProvider Services(DatabaseProvider provider, string connectionString, ILoggerProvider log) =>
        new ServiceCollection()
            .AddPallasiteTestLogger()
            .AddLogging(b => b.AddProvider(log))
            .AddSingleton<IConfiguration>(_ => new ConfigurationBuilder().Build())
            .AddAuthDatabase()
            .Configure<DatabaseOptions>(HostingOptions.MODE_AUTH, opts =>
            {
                opts.ConnectionString = connectionString;
                opts.Provider = provider;
            })
            .BuildServiceProvider();

    /// <summary>Real LoginRequestHandler and AccountRepository on the test database, admin/admin</summary>
    private static async Task<bool> LoginAsync(IServiceProvider services)
    {
        var connection = Substitute.For<IAuthConnection>();
        connection.RemoteIpAddress.Returns(IPAddress.Loopback);
        var cache = Substitute.For<ICacheManager>();
        cache.Shared.Returns(new InMemoryRedisStore()); // the account key is taken in one step
        cache.Server.Returns(new InMemoryRedisStore());
        using var checks = new PasswordChecks(LoginRequestHandlerTests.Hosting());
        var handler = new LoginRequestHandler(services.GetRequiredService<IAccountRepository>(),
            NullLogger<LoginRequestHandler>.Instance, cache,
            LoginRequestHandlerTests.Hosting(), Substitute.For<ISanctionService>(),
            checks);

        await handler.ExecuteAsync(
            new AuthPacketContext<LoginRequest>(new LoginRequest { Username = "admin", Password = "admin" },
                connection), TestContext.Current.CancellationToken);

        var success = connection.ReceivedCalls().Any(c => c.GetArguments().SingleOrDefault() is LoginSuccess);
        if (!success)
        {
            connection.Received(1).Send(Arg.Is<LoginFailed>(p => p.Status == "WRONGPWD"));
        }

        return success;
    }
}
