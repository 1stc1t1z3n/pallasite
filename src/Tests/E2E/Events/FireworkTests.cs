using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Pallasite.API.Packets;
using Pallasite.Game.Extensions;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>Fireworks (docs/design/items/fireworks.md): the user and those who see him get it, one is used up, and the next waits</summary>
public sealed class FireworkTests
{
    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;

    [Fact]
    public async Task AFirework_IsSeenByThoseAround_AndTheNextOneWaitsAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        // a wait no slow run gets past
        await using var server = new TestServer { GameSettings = o => o.Special.FireworkWaitMs = 60_000 };
        await server.InitializeAsync();
        var (a, _) = await server.EnterGameAsync("fogo1", "Fogo1", ct);
        await using var _a = a;
        var (b, _) = await server.EnterGameAsync("fogo2", "Fogo2", ct);
        await using var _b = b;
        var (c, _) = await server.EnterGameAsync("fogo3", "Fogo3", ct);
        await using var _c = c;
        var (user, near, far) = ((PlayerEntity)server.Player("Fogo1"), (PlayerEntity)server.Player("Fogo2"), (PlayerEntity)server.Player("Fogo3"));
        await a.WaitForAsync<SpawnCharacter>(s => s.Vid == near.Vid, Timeout, ct);
        await a.WaitForAsync<SpawnCharacter>(s => s.Vid == far.Vid, Timeout, ct);
        await server.OnTheTickAsync(() => far.PositionX += 30_000);
        await a.WaitForAsync<RemoveCharacter>(r => r.Vid == far.Vid, Timeout, ct);
        var firework = await server.GiveItemAsync(user, TestServer.RedFirework, i => i.Count = 3);
        var use = new ItemUse { Window = firework.Window, Position = (ushort)firework.Position };

        await a.SendAsync(use, ct);

        foreach (var bot in new[] { a, b })
        {
            var fly = await bot.WaitForAsync<CreateFly>(_ => true, Timeout, ct);
            (fly.Kind, fly.StartVid, fly.EndVid).Should().Be(((byte)10, user.Vid, user.Vid));
        }

        await c.SyncAsync(ct);
        c.TryTake<CreateFly>(null, out _).Should().BeFalse("he does not see the one who lit it");
        firework.Count.Should().Be(2);

        await a.SendAsync(use, ct);
        await a.SyncAsync(ct);

        a.TryTake<CreateFly>(null, out _).Should().BeFalse("too soon");
        firework.Count.Should().Be(2);

        // the wait over: the next one goes
        await server.OnTheTickAsync(() => server.Services.GetRequiredService<IOptions<GameOptions>>().Value.Special.FireworkWaitMs = 0);
        await a.SendAsync(use, ct);
        await a.WaitForAsync<CreateFly>(_ => true, Timeout, ct);
        await b.WaitForAsync<CreateFly>(_ => true, Timeout, ct);
        firework.Count.Should().Be(1);

        // dead: kept, and nobody sees anything (his neighbour has lit none, so the wait is not what refuses him)
        var other = await server.GiveItemAsync(near, TestServer.RedFirework, i => i.Count = 2);
        await server.OnTheTickAsync(() => near.Die());
        await b.SendAsync(new ItemUse { Window = other.Window, Position = (ushort)other.Position }, ct);
        await b.SyncAsync(ct);

        b.TryTake<CreateFly>(null, out _).Should().BeFalse("he is dead");
        other.Count.Should().Be(2);
    }
}
