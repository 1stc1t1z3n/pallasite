using System.Diagnostics;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.Auth;
using Pallasite.Auth.Persistence;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

public sealed class LoginQueueTests(TestServer server) : IClassFixture<TestServer>
{
    /// <summary>
    /// Each password check took a thread of the pool, and so does what the game reads from its players: with many logins at
    /// once, a player in the game waited seconds for the server to hear him
    /// </summary>
    [Fact]
    public async Task WithManyPasswordsToCheck_ThePlayersPacketsStillGoThroughAsync()
    {
        const int logins = 120;
        var ct = TestContext.Current.CancellationToken;
        var (player, _) = await server.EnterGameAsync("jogador", "Jogador", ct);
        await using var _ = player;

        // accounts whose password takes a long while to check (a high cost), to make the queue last
        var slow = BCrypt.Net.BCrypt.HashPassword("errada-nao", 13);
        for (var i = 0; i < logins; i++) await server.CreateAccountAsync("lento" + i);
        using (var scope = server.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<AuthDbContext>().Accounts.Where(a => a.Username.StartsWith("lento"))
                .ExecuteUpdateAsync(x => x.SetProperty(a => a.Password, slow), ct);
        }

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var flood = Enumerable.Range(0, logins).Select(i => LoginAsync("lento" + i, stop.Token)).ToList();
        await Task.Delay(1000, ct); // they are all at the server, and most wait

        var worst = TimeSpan.Zero;
        for (var i = 0; i < 5; i++)
        {
            var watch = Stopwatch.StartNew();
            await player.SyncAsync(ct);
            if (watch.Elapsed > worst) worst = watch.Elapsed;
        }

        flood.Should().Contain(x => !x.IsCompleted, "the checks were still running while the player was measured");
        TestContext.Current.TestOutputHelper?.WriteLine($"worst answer: {worst.TotalMilliseconds:0} ms");
        worst.Should().BeLessThan(TimeSpan.FromSeconds(1));
        await stop.CancelAsync();
        await Task.WhenAll(flood);
        // the checks that already run would go on into the other classes, each on a core of theirs
        var checks = server.Services.GetRequiredService<PasswordChecks>();
        await TestServer.WaitUntilAsync(() => Task.FromResult(checks.Snapshot() is { Waiting: 0, Running.Count: 0 }),
            "the password checks of the flood to end", TimeSpan.FromMinutes(2), ct);

        // what a login with no answer would say (TestServer.EnterGameAsync)
        server.WhereTheLoginStood("jogador").Should().Contain("0 wait, 0 run").And.Contain(" CheckBegun").And.Contain("Thread pool:");
    }

    /// <summary>A login whose end does not matter: it is left when the test is done, and the server skips it</summary>
    private async Task LoginAsync(string username, CancellationToken cancellationToken)
    {
        try
        {
            await using var bot = await HeadlessClient.ConnectAsync(server.Auth, server.Game, username, "errada-nao",
                timeout: TimeSpan.FromMinutes(1), cancellationToken: cancellationToken);
        }
        catch (Exception e) when (e is OperationCanceledException or TimeoutException or IOException or InvalidOperationException)
        {
            // refused (FULL on a small machine) or left
        }
    }
}
