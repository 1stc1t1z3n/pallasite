using AwesomeAssertions;
using Pallasite.API.Packets;
using Pallasite.Game;
using Pallasite.Game.Extensions;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>S2-36: who is sent the AttackBroadcast (0xDC), a packet the original client has no struct for</summary>
public sealed class AttackBroadcastModeTests
{
    private static async Task<(bool Asked, bool Other)> HitAsync(AttackBroadcastMode mode)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer { GameSettings = o => o.Battle.AttackBroadcast = mode };
        await server.InitializeAsync();
        var (attacker, _) = await server.EnterGameAsync("atacante", "Atacante", ct);
        await using var _a = attacker;
        var (asked, _) = await server.EnterGameAsync("curioso", "Curioso", ct);
        await using var _b = asked;
        var (plain, _) = await server.EnterGameAsync("simples", "Simples", ct);
        await using var _c = plain;
        await asked.AnnounceNewerClientAsync(ct);

        var player = server.Player("Atacante");
        var dog = server.SpawnMonster(TestServer.WildDog, player.PositionX + 100, player.PositionY);
        await attacker.WaitForAsync<SpawnCharacter>(s => s.Vid == dog.Vid, HeadlessClient.DefaultTimeout, ct);
        await attacker.AttackAsync(dog.Vid, ct);
        await asked.SyncAsync(ct);
        await plain.SyncAsync(ct);
        return (asked.PacketLog.Any(e => !e.Sent && e.Packet is AttackBroadcast), plain.PacketLog.Any(e => !e.Sent && e.Packet is AttackBroadcast));
    }

    [Fact]
    public async Task All_BothBotsReadItAsync() => (await HitAsync(AttackBroadcastMode.All)).Should().Be((true, true));

    [Fact]
    public async Task NewerClients_OnlyTheBotThatAskedReadsItAsync() => (await HitAsync(AttackBroadcastMode.NewerClients)).Should().Be((true, false));

    [Fact]
    public async Task Off_NeitherReadsItAsync() => (await HitAsync(AttackBroadcastMode.Off)).Should().Be((false, false));
}
