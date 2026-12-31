using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;
using Pallasite.Game.Persistence;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>The stacks of the bag over the network: a bot picks up potions, splits them and joins them again</summary>
public sealed class StackTests(TestServer server) : IClassFixture<TestServer>
{
    [Fact]
    public async Task PickingUp_FillsTheStack_AndTheBotSplitsAndJoinsItAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, character) = await server.EnterGameAsync("empilhador", "Empilhador", ct);
        await using var _ = bot;
        var player = server.Player("Empilhador");
        await server.GiveItemAsync(player, TestServer.StackPotion, i => i.Count = 50);
        var stack = await bot.WaitForAsync<SetItem>(i => i.ItemId == TestServer.StackPotion, HeadlessClient.DefaultTimeout, ct);

        // drops 30 of the 50, then picks the 30 up: it joins the stack of 20, no new slot
        await bot.SendAsync(new ItemDrop { Window = stack.Window, Position = stack.Position, Count = 30 }, ct);
        var ground = await bot.WaitForAsync<GroundItemAdd>(g => g.ItemId == TestServer.StackPotion, HeadlessClient.DefaultTimeout, ct);
        await bot.WaitForAsync<SetItem>(i => i.Position == stack.Position && i.Count == 20, HeadlessClient.DefaultTimeout, ct);
        await bot.SendAsync(new ItemPickup { Vid = ground.Vid }, ct);
        await bot.WaitForAsync<SetItem>(i => i.Position == stack.Position && i.Count == 50, HeadlessClient.DefaultTimeout, ct);
        await bot.WaitForAsync<GroundItemRemove>(g => g.Vid == ground.Vid, HeadlessClient.DefaultTimeout, ct);
        (await server.ReadAsync(() => Stacks(player))).Should().Equal(50);

        // 20 of them to a free slot: two stacks
        ushort free = 40;
        await bot.SendAsync(new ItemMove { FromWindow = WindowType.INVENTORY, FromPosition = stack.Position, ToWindow = WindowType.INVENTORY, ToPosition = free, Count = 20 }, ct);
        await bot.WaitForAsync<SetItem>(i => i.Position == free && i.Count == 20, HeadlessClient.DefaultTimeout, ct);
        await bot.WaitForAsync<SetItem>(i => i.Position == stack.Position && i.Count == 30, HeadlessClient.DefaultTimeout, ct);
        (await server.ReadAsync(() => Stacks(player))).Should().Equal(30, 20);

        // and back over the first: one stack, the slot of the second is gone
        await bot.SendAsync(new ItemMove { FromWindow = WindowType.INVENTORY, FromPosition = free, ToWindow = WindowType.INVENTORY, ToPosition = stack.Position, Count = 20 }, ct);
        await bot.WaitForAsync<SetItem>(i => i.Position == stack.Position && i.Count == 50, HeadlessClient.DefaultTimeout, ct);
        await bot.WaitForAsync<SetItem>(i => i.Position == free && i.ItemId == 0, HeadlessClient.DefaultTimeout, ct);
        (await server.ReadAsync(() => Stacks(player))).Should().Equal(50);

        await server.Services.GetRequiredService<WriteBehindQueue>().FlushAsync();
        using var scope = server.Services.CreateScope();
        var rows = await scope.ServiceProvider.GetRequiredService<GameDbContext>().Items.AsNoTracking()
            .Where(i => i.ItemId == TestServer.StackPotion && i.PlayerId == character.Id).ToListAsync(ct);
        rows.Select(r => (int)r.Count).Should().Equal(50);
    }

    private static int[] Stacks(IPlayerEntity player) =>
        [.. player.Inventory.Items.Where(i => i.ItemId == TestServer.StackPotion).OrderBy(i => i.Position).Select(i => (int)i.Count)];
}
