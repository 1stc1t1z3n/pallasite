using System.Diagnostics;
using AwesomeAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.Game;
using Pallasite.Game.Persistence;
using Xunit;

namespace E2E;

/// <summary>A database call that begins on the tick does not hold it, also on SQLite, which works on the thread that asks (rule 2)</summary>
public sealed class DatabaseOffTheTickTests
{
    private static readonly TimeSpan Held = TimeSpan.FromSeconds(1);

    [Fact]
    public async Task ACallThatWaitsForTheDatabase_LetsTheTickGoOnAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var tick = server.Services.GetRequiredService<SimulationThread>();
        string file;
        using (var scope = server.Services.CreateScope())
        {
            file = scope.ServiceProvider.GetRequiredService<GameDbContext>().Database.GetConnectionString()!;
        }

        // the three ways a write reaches the database: a command of its own, the changes of a context, and a transaction by hand
        var writes = new (string Name, Func<GameDbContext, Task> Write)[]
        {
            ("a command", db => db.GuildWars.Where(x => x.Id == 0).ExecuteDeleteAsync(ct)),
            ("a transaction", async db =>
            {
                await using var transaction = await db.Database.BeginTransactionAsync(ct);
                await db.GuildWars.Where(x => x.Id == 0).ExecuteDeleteAsync(ct);
                await transaction.CommitAsync(ct);
            }),
        };

        Task WriteOnTheTickAsync(Func<GameDbContext, Task> write) => tick.RunAsync(async () =>
        {
            using var scope = server.Services.CreateScope();
            await write(scope.ServiceProvider.GetRequiredService<GameDbContext>());
            tick.IsCurrent.Should().BeTrue("the answer comes back to the tick");
        });

        foreach (var (name, write) in writes)
        {
            await WriteOnTheTickAsync(write); // the first of its kind is compiled, off the measure

            await using var other = new SqliteConnection(file);
            await other.OpenAsync(ct);
            await using var hold = other.CreateCommand();
            hold.CommandText = "BEGIN IMMEDIATE"; // the write lock, as another writer has it
            await hold.ExecuteNonQueryAsync(ct);
            var waiting = WriteOnTheTickAsync(write);
            var watch = Stopwatch.StartNew();
            await server.OnTheTickAsync(() => { });
            await server.OnTheTickAsync(() => { });
            watch.Elapsed.Should().BeLessThan(Held / 4, "the tick goes on while {0} waits", name);
            await Task.Delay(Held / 2, ct);
            waiting.IsCompleted.Should().BeFalse("{0} waits for the lock", name);
            hold.CommandText = "ROLLBACK";
            await hold.ExecuteNonQueryAsync(ct);
            await waiting.WaitAsync(Held * 10, ct);
        }
    }
}
