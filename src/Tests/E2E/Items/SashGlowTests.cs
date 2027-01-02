using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Sash;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>The glow of a sash, for the wearer and all in sight: when it is put on and when two are combined into a better one</summary>
public sealed class SashGlowTests
{
    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;

    [Fact]
    public async Task ASash_GlowsWhenPutOn_AndWhenCombinedAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("faixa", "Faixa", ct);
        await using var _1 = bot;
        var (watcher, _) = await server.EnterGameAsync("faixave", "FaixaVe", ct);
        await using var _2 = watcher;
        var player = (PlayerEntity)server.Player("Faixa");
        var worn = await server.GiveItemAsync(player, TestServer.Sash);

        await bot.SendAsync(new ItemUse { Window = worn.Window, Position = (ushort)worn.Position }, ct);

        foreach (var sees in new[] { bot, watcher })
            await sees.WaitForAsync<SpecialEffect>(e => e.Vid == player.Vid && e.Effect == ESpecialEffect.SASH_PUT_ON, Timeout, ct);

        var first = await server.GiveItemAsync(player, TestServer.Sash);
        var second = await server.GiveItemAsync(player, TestServer.Sash);
        var npc = server.SpawnMonster(TestServer.WildDog, player.PositionX + 100, player.PositionY);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == npc.Vid, Timeout, ct);
        await server.OnTheTickAsync(() =>
        {
            player.SetPoint(EPoint.GOLD, 1_000_000);
            player.RollInclusive = (min, _) => min; // a success
            player.SashWindow.Open(player, npc, combination: true);
        });
        foreach (var (item, slot) in new[] { (first, (byte)0), (second, (byte)1) })
        {
            await bot.SendAsync(new SashRequest { Action = SashAction.Add, Slot = slot, ItemWindow = item.Window, ItemCell = (ushort)item.Position }, ct);
        }

        await bot.SendAsync(new SashRequest { Action = SashAction.Refine }, ct);

        foreach (var sees in new[] { bot, watcher })
            await sees.WaitForAsync<SpecialEffect>(e => e.Vid == player.Vid && e.Effect == ESpecialEffect.SASH_COMBINED, Timeout, ct);

        // he comes back wearing it: nothing glows, for him nor for who sees him come
        static int PutOn(HeadlessClient client) =>
            client.PacketLog.Count(e => !e.Sent && e.Packet is SpecialEffect { Effect: ESpecialEffect.SASH_PUT_ON });
        var accountId = player.Player.AccountId;
        await bot.DisposeAsync();
        await TestServer.WaitUntilAsync(async () =>
            server.World.GetPlayer("Faixa") is null &&
            await server.Services.GetRequiredService<ICacheManager>().Shared.ExistsAsync($"account:token:{accountId}") == 0,
            "he left and was saved", ct);
        var (again, _) = await server.EnterGameAsync("faixa", "Faixa", ct);
        await using var _3 = again;
        var back = server.Player("Faixa");
        await watcher.WaitForAsync<SpawnCharacter>(s => s.Vid == back.Vid, Timeout, ct);
        await again.SyncAsync(ct);
        await watcher.SyncAsync(ct);

        (PutOn(again), PutOn(watcher)).Should().Be((0, 1));
    }
}
