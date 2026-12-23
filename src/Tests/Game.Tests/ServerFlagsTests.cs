using AwesomeAssertions;
using Core.Persistence;
using Game.Tests.Extensions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NSubstitute;
using Pallasite;
using Pallasite.Game;
using Pallasite.Game.Persistence;
using Pallasite.Game.Persistence.Extensions;
using Pallasite.Tests;

#pragma warning disable xUnit1026 // the provider of a theory is read by InitializeAsync (TestDatabases.CurrentProvider)

namespace Game.Tests;

/// <summary>
/// QM-09: the flags of the server through the write-behind queue (ADR-003) on a real database (SQLite here; MySQL and
/// PostgreSQL run where Docker is, as the other persistence tests)
/// </summary>
public class ServerFlagsTests(TestDatabases databases) : IAsyncLifetime
{
    private ServiceProvider _services = null!;
    private WriteBehindQueue _queue = null!;

    public async ValueTask InitializeAsync()
    {
        var provider = TestDatabases.CurrentProvider;
        var connectionString = await databases.CreateAsync(provider);
        _services = new ServiceCollection()
            .AddPallasiteTestLogger()
            .AddSingleton(Substitute.For<IHostEnvironment>())
            .AddSingleton<IConfiguration>(_ => new ConfigurationBuilder().Build())
            .AddGameDatabase()
            .Configure<DatabaseOptions>(HostingOptions.MODE_GAME, opts =>
            {
                opts.ConnectionString = connectionString;
                opts.Provider = provider;
            })
            .BuildServiceProvider();
        _queue = _services.GetRequiredService<WriteBehindQueue>();
        await using var scope = _services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<GameDbContext>().Database.MigrateAsync(TestContext.Current.CancellationToken);
    }

    public async ValueTask DisposeAsync()
    {
        if (_services is null) return; // skipped before the database was built (no Docker)
        _queue.Dispose();
        await _services.DisposeAsync();
    }

    private async Task<long> SavedAsync(string name)
    {
        await _queue.FlushAsync();
        await using var scope = _services.CreateAsyncScope();
        var all = await scope.ServiceProvider.GetRequiredService<IGameFlagRepository>().GetAllAsync(TestContext.Current.CancellationToken);
        return all.GetValueOrDefault(name);
    }

    [Theory]
    [MemberData(nameof(TestDatabases.All), MemberType = typeof(TestDatabases))]
    public async Task AHundredAdditionsFromAHundredPlayers_GiveAHundred_AndSurviveARestartAsync(DatabaseProvider provider)
    {
        var flags = new ServerFlags(_services.GetRequiredService<IServiceScopeFactory>(), _queue);
        await Task.WhenAll(Enumerable.Range(0, 100).Select(_ => Task.Run(() => _queue.AddFlag("sino_tocado_1", 1), TestContext.Current.CancellationToken)));

        (await SavedAsync("sino_tocado_1")).Should().Be(100);
        var restarted = new ServerFlags(_services.GetRequiredService<IServiceScopeFactory>());
        await restarted.LoadAsync(TestContext.Current.CancellationToken);
        restarted.Get("sino_tocado_1").Should().Be(100);
        restarted.Get("never_set").Should().Be(0);
        flags.Add("sino_tocado_1").Should().Be(1, "the memory of a core that did not read the database only counts what it added");
        (await SavedAsync("sino_tocado_1")).Should().Be(101);
    }

    [Theory]
    [MemberData(nameof(TestDatabases.All), MemberType = typeof(TestDatabases))]
    public async Task ASet_ReplacesWhatWasAddedBeforeIt_AndTheAdditionsAfterItCountAsync(DatabaseProvider provider)
    {
        _queue.AddFlag("e", 5);
        _queue.SetFlag("e", 40);
        _queue.AddFlag("e", 2);
        (await SavedAsync("e")).Should().Be(42);

        _queue.AddFlag("e", -50);
        (await SavedAsync("e")).Should().Be(-8);
        _queue.SetFlag("e", 0);
        (await SavedAsync("e")).Should().Be(0);
    }
}
