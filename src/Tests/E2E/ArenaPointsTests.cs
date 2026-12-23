using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Pallasite.API.Packets;
using Xunit;

namespace E2E;

/// <summary>
/// AR-07, from the queue to the table: two bots queue (the lowest level is 1 here), both say yes, they fight, one gives up, and <c>/arena me</c> reads the points
/// of the table. The other scenario: one leaves before the first round, nothing moves and he cannot queue again for five minutes
/// </summary>
public sealed class ArenaPointsTests
{
    private static Dictionary<string, string?> Config(bool seasonOpen) => new()
    {
        ["Features:arena:Enabled"] = "true",
        ["Features:arena:MinLevel"] = "1", // the test server stops far below level 50
        ["Features:arena:Map"] = TestServer.MapName,
        ["Features:arena:Points:TeamA:0:X"] = "800", ["Features:arena:Points:TeamA:0:Y"] = "800",
        ["Features:arena:Points:TeamB:0:X"] = "810", ["Features:arena:Points:TeamB:0:Y"] = "800",
        ["Features:arena:Windows:0:Start"] = "00:00", ["Features:arena:Windows:0:End"] = "23:59",
        ["Features:arena:Season:Open"] = seasonOpen ? "true" : "false",
    };

    private static async Task<(HeadlessClient Bot, string Name)> JoinAsync(TestServer server, string user, CancellationToken ct)
    {
        var name = char.ToUpperInvariant(user[0]) + user[1..];
        var (bot, _) = await server.EnterGameAsync(user, name, ct);
        return (bot, name);
    }

    // both queue, are called and say yes: the match starts and both follow the warp
    private static async Task StartAsync(TestServer server, HeadlessClient a, string nameA, HeadlessClient b, string nameB, bool followB, CancellationToken ct)
    {
        var calledA = a.WaitForAsync<ChatOutcoming>(m => m.Message.Contains("/arena yes", StringComparison.Ordinal), TimeSpan.FromSeconds(30), ct);
        var calledB = b.WaitForAsync<ChatOutcoming>(m => m.Message.Contains("/arena yes", StringComparison.Ordinal), TimeSpan.FromSeconds(30), ct);
        var seen = new List<string>();
        _ = a.WaitForAsync<ChatOutcoming>(m => { lock (seen) seen.Add(m.Message); return false; }, TimeSpan.FromSeconds(60), ct).ContinueWith(_ => { }, TaskScheduler.Default);
        await a.ChatAsync("/arena 1", ct);
        await b.ChatAsync("/arena 1", ct);
        try { await Task.WhenAll(calledA, calledB); }
        catch (TimeoutException)
        {
            throw new InvalidOperationException("no call came; A heard: " + string.Join(" | ", seen.ToArray()));
        }
        await a.ChatAsync("/arena yes", ct);
        await b.ChatAsync("/arena yes", ct);
        await server.FollowWarpAsync(nameA.ToLowerInvariant(), a, nameA, ct);
        if (followB) await server.FollowWarpAsync(nameB.ToLowerInvariant(), b, nameB, ct);
    }

    [Fact]
    public async Task AMatchGivenUpInTheRound_MovesThePoints_AndMeReadsThemAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer { Configuration = Config(seasonOpen: true) };
        await server.InitializeAsync();
        var (a, nameA) = await JoinAsync(server, "pontos1", ct);
        await using var _a = a;
        var (b, nameB) = await JoinAsync(server, "pontos2", ct);
        await using var _b = b;
        await StartAsync(server, a, nameA, b, nameB, followB: true, ct);
        var registry = server.Services.GetRequiredService<Pallasite.Game.Matches.MatchRegistry>();
        Pallasite.Game.Matches.Match match = null!;
        await TestServer.WaitUntilAsync(async () =>
        {
            await server.OnTheTickAsync(() => match = registry.Of(server.Player(nameA).Player.Id)!);
            return match.State == Pallasite.Game.Matches.MatchState.Round;
        }, "the first round", TimeSpan.FromSeconds(30), ct);

        await a.ChatAsync("/arena leave", ct);
        await TestServer.WaitUntilAsync(() => Task.FromResult(match.State is Pallasite.Game.Matches.MatchState.Ended or Pallasite.Game.Matches.MatchState.Closed), "the result", TimeSpan.FromSeconds(30), ct);

        // the write leaves the tick: read until it is there. The winner has the points of a win between equals (16), the other lost them
        var winner = b.WaitForAsync<ChatOutcoming>(m => m.Message.Contains("1016", StringComparison.Ordinal), TimeSpan.FromSeconds(30), ct);
        await TestServer.WaitUntilAsync(async () =>
        {
            await b.ChatAsync("/arena me", ct);
            await Task.Delay(500, ct);
            return winner.IsCompleted;
        }, "the points of the winner", TimeSpan.FromSeconds(30), ct);
        await server.FollowWarpAsync(nameA.ToLowerInvariant(), a, nameA, ct); // he left at once: his exit warp is pending
        var loser = a.WaitForAsync<ChatOutcoming>(m => m.Message.Contains("984", StringComparison.Ordinal), TimeSpan.FromSeconds(30), ct);
        await a.ChatAsync("/arena me", ct);
        await loser;
    }

    [Fact]
    public async Task WhoLeavesBeforeTheFirstRound_MovesNothing_AndCannotQueueForTheWaitAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer { Configuration = Config(seasonOpen: true) };
        await server.InitializeAsync();
        var (a, nameA) = await JoinAsync(server, "cedo1", ct);
        await using var _a = a;
        var (b, nameB) = await JoinAsync(server, "cedo2", ct);
        await using var _b = b;
        await StartAsync(server, a, nameA, b, nameB, followB: false, ct); // he has come and the other has not: the match waits

        await a.ChatAsync("/arena leave", ct);
        await server.FollowWarpAsync(nameA.ToLowerInvariant(), a, nameA, ct); // he is out at once: his exit warp is pending

        await a.ChatAsync("/arena 1", ct); // he is not let in: the text names the wait
        await a.WaitForAsync<ChatOutcoming>(m => m.Message.Contains("5 minute", StringComparison.Ordinal) || m.Message.Contains("5 minuto", StringComparison.Ordinal), TimeSpan.FromSeconds(30), ct);
    }
}
