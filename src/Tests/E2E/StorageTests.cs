using Microsoft.Extensions.DependencyInjection;
using AwesomeAssertions;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Storage;
using Pallasite.Game;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>
/// S2-60: the storage of the account. A bot checks an item in, logs out, and another character of the same account
/// takes it out. The seed has no storekeeper: a dog plays it (the click event only answers the two characters
/// of this test).
/// </summary>
public sealed class StorageTests(TestServer server) : IClassFixture<TestServer>
{
    private static readonly TimeSpan Wait = HeadlessClient.DefaultTimeout;

    [Fact]
    public async Task ABotStoresAnItem_LogsOut_AndAnotherCharacterOfTheAccountTakesItOutAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        server.Services.GetRequiredService<GameEventManager>().RegisterNpcClickEvent("E2E storage", TestServer.WildDog, (p, vid) =>
        {
            if (p is PlayerEntity player && player.Map?.GetEntity(vid) is { } npc) player.Storage.Open(player, npc);
            return Task.CompletedTask;
        }, p => p.Name is "CofreA" or "CofreB");

        // first character: stores a sword
        var (first, _) = await server.EnterGameAsync("cofre", "CofreA", ct);
        var one = server.Player("CofreA");
        var sword = await server.GiveItemAsync(one, TestServer.Sword);
        var keeper = server.SpawnMonster(TestServer.WildDog, one.PositionX + 100, one.PositionY);
        await first.WaitForAsync<SpawnCharacter>(s => s.Vid == keeper.Vid, Wait, ct);
        await OpenAsync(first, keeper.Vid, ct);

        await first.SendAsync(new SafeboxCheckin
        {
            StoragePosition = 5, Window = WindowType.INVENTORY, Position = (ushort)sword.Position,
        }, ct);
        await first.WaitForAsync<SafeboxSetItem>(i => i.Position == 5 && i.ItemId == TestServer.Sword, Wait, ct);
        await first.SyncAsync(ct);
        await server.OnTheTickAsync(() => one.Inventory.Items.Should().NotContain(i => i.ItemId == TestServer.Sword));

        // logs out
        await first.DisposeAsync();
        await TestServer.WaitUntilAsync(() => Task.FromResult(server.World.GetPlayer("CofreA") is null),
            "CofreA left the world", ct);

        // second character: sees it, takes it out
        var (second, _) = await server.EnterGameAsync("cofre", "CofreB", ct);
        await using var _ = second;
        var two = server.Player("CofreB");
        await second.WaitForAsync<SpawnCharacter>(s => s.Vid == keeper.Vid, Wait, ct);
        await OpenAsync(second, keeper.Vid, ct);
        await second.WaitForAsync<SafeboxSetItem>(i => i.Position == 5 && i.ItemId == TestServer.Sword, Wait, ct);

        await second.SendAsync(new SafeboxCheckout { StoragePosition = 5, Window = WindowType.INVENTORY, Position = 3 }, ct);
        await second.WaitForAsync<SafeboxDelItem>(d => d.Position == 5, Wait, ct);
        await second.WaitForAsync<SetItem>(i => i.ItemId == TestServer.Sword, Wait, ct);
        await second.SyncAsync(ct);

        await server.OnTheTickAsync(() => two.Inventory.Items.Should().ContainSingle(i => i.ItemId == TestServer.Sword && i.Id == sword.Id));
        server.Logs.Should().NotContain(l => l.Contains("password", StringComparison.OrdinalIgnoreCase) && l.Contains("000000"));
    }

    private static async Task OpenAsync(HeadlessClient bot, uint keeperVid, CancellationToken ct)
    {
        await bot.SendAsync(new ClickNpc { Vid = keeperVid }, ct);
        await bot.WaitForAsync<ChatOutcoming>(m => m.Message == "ShowMeSafeboxPassword", Wait, ct);
        await bot.ChatAsync("/safebox_password 000000", ct);
        await bot.WaitForAsync<SafeboxSize>(s => s.WindowSize == 9, Wait, ct);
    }
}
