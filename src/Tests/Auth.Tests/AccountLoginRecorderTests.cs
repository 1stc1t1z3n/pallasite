#pragma warning disable xUnit1051 // short calls on a local database
using AwesomeAssertions;
using Auth.Tests.Extensions;
using Core.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Pallasite;
using Pallasite.Auth;
using Pallasite.API;
using Pallasite.Auth.Persistence;
using Pallasite.Auth.Persistence.Entities;
using Pallasite.Auth.Persistence.Extensions;
using Xunit;

namespace Auth.Tests;

/// <summary>The logins the owner sees: recorded after the answer, purged by time, never lost at shutdown</summary>
public sealed class AccountLoginRecorderTests : IAsyncLifetime
{
    private static readonly DateTimeOffset Start = new(2030, 1, 1, 12, 0, 0, TimeSpan.Zero);
    private readonly string _file = $"{Guid.NewGuid()}.testdb";
    private readonly Clock _clock = new(Start);
    private ServiceProvider _services = null!;
    private static readonly Guid AccountId = Account.SeedAccountId;

    public async ValueTask InitializeAsync()
    {
        _services = new ServiceCollection()
            .AddPallasiteTestLogger()
            .AddSingleton<IConfiguration>(_ => new ConfigurationBuilder().Build())
            .AddSingleton<TimeProvider>(_clock)
            .AddSingleton(Substitute.For<ICacheManager>())
            .AddAuthDatabase()
            .Configure<DatabaseOptions>(HostingOptions.MODE_AUTH, o =>
            {
                o.ConnectionString = $"Data Source={_file};";
                o.Provider = DatabaseProvider.SQLITE;
            })
            .BuildServiceProvider();
        await using var scope = _services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<AuthDbContext>().Database.MigrateAsync();
    }

    public async ValueTask DisposeAsync()
    {
        await _services.DisposeAsync();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        File.Delete(_file);
    }

    private AccountLoginRecorder Recorder() =>
        new(_services.GetRequiredService<IServiceScopeFactory>(), NullLogger<AccountLoginRecorder>.Instance, _clock);

    private async Task<List<AccountLogin>> RowsAsync()
    {
        await using var scope = _services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AuthDbContext>().AccountLogins.AsNoTracking().OrderBy(x => x.At).ToListAsync();
    }

    [Fact]
    public async Task Record_ReturnsAtOnce_AndTheRowIsWrittenByTheWorker_AlsoWhenItIsStoppedAsync()
    {
        using var recorder = Recorder();
        recorder.Record(AccountId, false); // nobody is writing yet: the call does not wait for the database
        (await RowsAsync()).Should().BeEmpty();

        await recorder.StartAsync(CancellationToken.None);
        recorder.Record(AccountId, true);
        await recorder.StopAsync(CancellationToken.None); // what is waiting is written before the end

        var rows = await RowsAsync();
        rows.Should().HaveCount(2);
        rows.Select(r => r.Succeeded).Should().BeEquivalentTo([false, true]);
        rows.Should().OnlyContain(r => r.At == Start.UtcDateTime);
    }

    [Fact]
    public async Task Stopping_WithATokenThatIsAlreadyCancelled_StillWritesWhatWaitsAsync()
    {
        using var recorder = Recorder();
        await recorder.StartAsync(CancellationToken.None);
        for (var i = 0; i < 300; i++) recorder.Record(AccountId, i % 2 == 0);
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();
        await recorder.StopAsync(cancelled.Token);

        List<AccountLogin> rows = [];
        for (var i = 0; i < 100 && rows.Count < 300; i++)
        {
            rows = await RowsAsync();
            if (rows.Count < 300) await Task.Delay(50);
        }

        rows.Should().HaveCount(300);
    }

    private sealed class Lines : ILogger<AccountLoginRecorder>
    {
        public List<string> Messages { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Messages.Add(formatter(state, exception));
    }

    [Fact]
    public async Task Stopping_WithTheDatabaseDown_EndsAtTheFirstFailedBatch_AndSaysHowManyWereDroppedAsync()
    {
        await using (var scope = _services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<AuthDbContext>().Database.ExecuteSqlRawAsync("DROP TABLE account_logins"); // every write fails at once
        var log = new Lines();
        using var recorder = new AccountLoginRecorder(_services.GetRequiredService<IServiceScopeFactory>(), log, _clock);
        for (var i = 0; i < 1000; i++) recorder.Record(AccountId, true); // five batches
        await recorder.StartAsync(CancellationToken.None);
        await recorder.StopAsync(CancellationToken.None);
        await recorder.StopAsync(CancellationToken.None);

        log.Messages.Count(m => m.Contains("were not recorded", StringComparison.Ordinal)).Should().BeLessThanOrEqualTo(2, "one failed batch per attempt, not one per batch of the queue");
        log.Messages.Should().Contain(m => m.Contains("dropped", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Stopping_WithTheDatabaseHangingAndAFullQueue_EndsWithinTheStopLimitAsync()
    {
        // a database that never answers (a real driver waits on the network; SQLite's own waits are not asynchronous)
        await using var hanging = new ServiceCollection().AddScoped<AuthDbContext>(_ => new HangingAuthDb()).BuildServiceProvider();
        using var recorder = new AccountLoginRecorder(hanging.GetRequiredService<IServiceScopeFactory>(), NullLogger<AccountLoginRecorder>.Instance, _clock)
            { StopLimit = TimeSpan.FromMilliseconds(500) };
        for (var i = 0; i < 1000; i++) recorder.Record(AccountId, true);
        await recorder.StartAsync(CancellationToken.None);
        await Task.Delay(100);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        await recorder.StopAsync(CancellationToken.None);
        await recorder.StopAsync(CancellationToken.None);
        clock.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(3));
    }

    [Fact]
    public async Task Purge_DeletesByTime_NotOnlyWhenSomebodyLogsInAsync()
    {
        await using (var scope = _services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AuthDbContext>();
            db.AccountLogins.AddRange(
                new AccountLogin { Id = Guid.NewGuid(), AccountId = AccountId, At = Start.UtcDateTime.AddDays(-AccountLogin.KeepDays - 1), Succeeded = true },
                new AccountLogin { Id = Guid.NewGuid(), AccountId = AccountId, At = Start.UtcDateTime.AddDays(-AccountLogin.KeepDays + 1), Succeeded = true });
            await db.SaveChangesAsync();
        }

        using var recorder = Recorder();
        (await recorder.PurgeAsync(CancellationToken.None)).Should().Be(1);
        (await RowsAsync()).Should().ContainSingle();
    }

    private sealed class HangingAuthDb() : AuthDbContext(NullLoggerFactory.Instance)
    {
        protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
        {
            base.OnConfiguring(optionsBuilder);
            optionsBuilder.UseSqlite("Data Source=:memory:");
        }

        public override async Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            await Task.Delay(Timeout.Infinite, CancellationToken.None);
            return 0;
        }
    }

    private sealed class Clock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
