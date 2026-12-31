using AwesomeAssertions;
using Core.Persistence;
using Game.Tests.Extensions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NSubstitute;
using Pallasite;
using Pallasite.Game;
using Pallasite.Game.Persistence;
using Pallasite.Game.Persistence.Entities;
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
    private readonly WriteFailures _writeFailures = new();
    private WriteBehindQueue _queue = null!;

    [Fact]
    public async Task ATableThatCannotBeRead_StopsTheStart_WithAClearWordAsync()
    {
        var broken = Substitute.For<IGameFlagRepository>();
        broken.GetAllAsync(Arg.Any<CancellationToken>()).Returns<Dictionary<string, long>>(_ => throw new InvalidOperationException("no such table: GameFlags"));
        await using var services = new ServiceCollection().AddSingleton(broken).BuildServiceProvider();

        var load = async () => await new ServerFlags(services.GetRequiredService<IServiceScopeFactory>()).LoadAsync(TestContext.Current.CancellationToken);

        (await load.Should().ThrowAsync<FatalLoadException>()).Which.Message.Should().Contain("server flags could not be read");
    }

    [Fact]
    public async Task AnAdditionOfAnotherChannel_CommittedWhileThisOneReads_CountsOnceAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var store = new Pallasite.Caching.InMemory.InMemoryRedisStore();
        var cache = Substitute.For<Pallasite.API.ICacheManager>();
        cache.Shared.Returns(store);
        var channel = Pallasite.Game.Channels.ChannelInfo.From(new ConfigurationBuilder().Build(), [new() { Id = 1, Name = "CH1" }, new() { Id = 2, Name = "CH2" }]);
        async Task OtherAddsAsync() => await store.PublishAsync(ServerFlags.FlagChanged.Channel, new ServerFlags.FlagChanged { Owner = Guid.NewGuid(), Name = "bell", Number = 1 });
        var saved = Substitute.For<IGameFlagRepository>();
        saved.GetAllAsync(Arg.Any<CancellationToken>()).Returns(async _ =>
        {
            await OtherAddsAsync(); // committed, so the read has it, and told
            return new Dictionary<string, long> { ["bell"] = 1 };
        });
        await using var services = new ServiceCollection().AddSingleton(saved).BuildServiceProvider();
        var tick = new SimulationThread();
        var flags = new ServerFlags(services.GetRequiredService<IServiceScopeFactory>(), cache: cache, channel: channel, simulation: tick);

        await flags.LoadAsync(ct);
        while (tick.Posted.TryDequeue(out var work)) work();
        flags.Get("bell").Should().Be(1);

        await OtherAddsAsync();
        while (tick.Posted.TryDequeue(out var work)) work();
        flags.Get("bell").Should().Be(2, "from here on it hears");
    }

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
            .AddSingleton<IInterceptor>(_writeFailures)
            .BuildServiceProvider();
        _queue = _services.GetRequiredService<WriteBehindQueue>();
        await using var scope = _services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<GameDbContext>().Database.MigrateAsync(TestContext.Current.CancellationToken);
        _queue.RetryBaseDelay = TimeSpan.FromMilliseconds(1);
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

    [Theory]
    [MemberData(nameof(TestDatabases.All), MemberType = typeof(TestDatabases))]
    public async Task AValueStopsAtTheBound_InMemoryAndInTheDatabase_BothWaysAsync(DatabaseProvider provider)
    {
        const long max = GameFlag.MaxValue;
        var flags = new ServerFlags(_services.GetRequiredService<IServiceScopeFactory>(), _queue);
        flags.Set("big", max - 1);
        flags.Add("big", max).Should().Be(max);
        flags.Add("big", max).Should().Be(max);
        (await SavedAsync("big")).Should().Be(max);
        flags.Add("big", -1).Should().Be(max - 1);
        (await SavedAsync("big")).Should().Be(max - 1);

        _queue.AddFlag("low", -max);
        _queue.AddFlag("low", -max);
        (await SavedAsync("low")).Should().Be(-max);
        _queue.AddFlag("low", 1);
        (await SavedAsync("low")).Should().Be(1 - max);
        _queue.AddFlag("fresh", max); // no row yet, and added twice in the batch: the sum stops too
        _queue.AddFlag("fresh", max);
        (await SavedAsync("fresh")).Should().Be(max);

        var outside = () => flags.Set("big", max + 1);
        outside.Should().Throw<ArgumentOutOfRangeException>();
        var wrong = () => _queue.AddFlag("x", long.MinValue);
        wrong.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Theory]
    [InlineData("Bell")]
    [InlineData("sino tocado")]
    [InlineData("")]
    [InlineData("sino.tocado")]
    [InlineData("sino_tocado_ç")]
    public void ANameThatIsNotLowerCaseLettersDigitsUnderscoreAndDash_IsRefusedWhereItIsMade(string name)
    {
        var add = () => _queue.AddFlag(name, 1);
        add.Should().Throw<ArgumentException>();
        var set = () => new ServerFlags(_services.GetRequiredService<IServiceScopeFactory>()).Set(name, 1);
        set.Should().Throw<ArgumentException>();
        GameFlag.IsValidName("sino_tocado-1").Should().BeTrue();
        GameFlag.IsValidName(new string('a', 65)).Should().BeFalse();
    }

    [Theory]
    [MemberData(nameof(TestDatabases.All), MemberType = typeof(TestDatabases))]
    public async Task ABatchThatFailsBeforeItsCommit_IsWrittenAgain_AndTheSumIsExactAsync(DatabaseProvider provider)
    {
        _queue.AddFlag("again", 3);
        await SavedAsync("again");
        var refused = 0;
        var update = WriteFailures.Matches("UPDATE", "GameFlags");
        _writeFailures.When(command => update(command) && Interlocked.Increment(ref refused) <= 2); // the first two tries fail, the third runs
        for (var i = 0; i < 4; i++) _queue.AddFlag("again", 1);
        (await SavedAsync("again")).Should().Be(7);
        _writeFailures.Stop();
        refused.Should().BeGreaterThan(0);
    }

    [Theory]
    [MemberData(nameof(TestDatabases.All), MemberType = typeof(TestDatabases))]
    public async Task WritersThatAddToANameWithNoRowYet_MeetOnTheKey_AndTheSumIsExactAsync(DatabaseProvider provider)
    {
        var queues = Enumerable.Range(0, 6).Select(_ => new WriteBehindQueue(_services.GetRequiredService<IServiceScopeFactory>(),
            _services.GetRequiredService<Microsoft.Extensions.Logging.ILogger<WriteBehindQueue>>()) { RetryBaseDelay = TimeSpan.FromMilliseconds(1) }).ToList();
        try
        {
            await Task.WhenAll(queues.Select(q => Task.Run(() =>
            {
                for (var i = 0; i < 5; i++) q.AddFlag("meet", 1);
                return q.FlushAsync();
            }, TestContext.Current.CancellationToken)));
            (await SavedAsync("meet")).Should().Be(30);
        }
        finally
        {
            foreach (var q in queues) q.Dispose();
        }
    }
}
