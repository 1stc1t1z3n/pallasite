using AwesomeAssertions;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;
using Pallasite.API.Packets.QuickBar;
using Pallasite.Game.Packets.General;
using Pallasite.Game.Extensions;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

// a shortcut to an item of the bag goes where the item goes, and goes away with it
public sealed partial class QuickBarTests
{
    [Fact]
    public async Task AShortcut_FollowsItsItemToAnotherCellAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, player, item) = await HoldingAsync("seguir", TestServer.Sword, ct);
        await using var _ = bot;

        await MoveAsync(bot, item, WindowType.INVENTORY, 7, ct);

        await UntilAsync(async () => await PlaceAsync(player, 0) == 7, "the shortcut is on the new cell", ct);
        await bot.WaitForAsync<QuickBarAddOut>(q => q is { Position: 0, Slot.Position: 7 }, Timeout, ct);
    }

    [Theory]
    [InlineData("dropped", "largar", TestServer.Sword)]
    [InlineData("used up", "gastar", TestServer.NewcomerPotion)]
    [InlineData("put on", "vestir", TestServer.Sword)]
    [InlineData("destroyed", "destruir", TestServer.Sword)]
    public async Task AShortcut_GoesWhenItsItemLeavesTheBagAsync(string how, string name, uint what)
    {
        ArgumentNullException.ThrowIfNull(how);
        var ct = TestContext.Current.CancellationToken;
        var (bot, player, item) = await HoldingAsync(name, what, ct);
        await using var _ = bot;

        switch (how)
        {
            case "dropped": await bot.SendAsync(new ItemDrop { Window = item.Window, Position = (ushort)item.Position, Count = 1 }, ct); break;
            case "destroyed": await bot.SendAsync(new ItemDestroy { Window = item.Window, Position = (ushort)item.Position }, ct); break;
            case "used up":
                await server.OnTheTickAsync(() => player.Health = 1); // a potion that would heal nothing is not used up
                await bot.SendAsync(new ItemUse { Window = item.Window, Position = (ushort)item.Position }, ct); break;
            default:
                await MoveAsync(bot, item, WindowType.INVENTORY, (ushort)(player.Inventory.Size + (long)EquipmentSlot.WEAPON), ct);
                break;
        }

        await UntilAsync(async () => await PlaceAsync(player, 0) is null, "the shortcut is gone", ct);
        await bot.WaitForAsync<QuickBarRemoveOut>(q => q.Position == 0, Timeout, ct);
    }

    [Fact]
    public async Task AWeaponPutOnInPlaceOfTheWornOne_LeavesTheShortcutOnTheCell_WithTheOneTakenOffAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, player, first) = await HoldingAsync("trocar", TestServer.Sword, ct);
        await using var _ = bot;
        var cell = (ushort)first.Position;
        var worn = (ushort)(player.Inventory.Size + (long)EquipmentSlot.WEAPON);
        await MoveAsync(bot, first, WindowType.INVENTORY, worn, ct);
        await UntilAsync(async () => await PlaceAsync(player, 0) is null, "nothing was worn: the shortcut is gone", ct);
        var second = await server.GiveItemAsync(player, TestServer.Sword);
        second.Position.Should().Be(cell);
        await AddAsync(bot, 0, Item, (byte)cell, ct);
        await bot.SyncAsync(ct);

        await bot.SendAsync(new ItemUse { Window = second.Window, Position = cell }, ct);

        await UntilAsync(() => server.ReadAsync(() => ReferenceEquals(player.Inventory.GetItem(cell), first)), "the two were swapped", ct);
        await bot.SyncAsync(ct);
        (await PlaceAsync(player, 0)).Should().Be(cell);
    }

    [Fact]
    public async Task APotionPileUsedUpOrStackedAway_PassesItsShortcutToTheNextPile_APartStaysAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, player, first) = await HoldingAsync("pocoes", TestServer.NewcomerPotion, ct);
        await using var _ = bot;
        var second = await server.GiveItemAsync(player, TestServer.NewcomerPotion, x => x.Count = 5);
        var third = await server.GiveItemAsync(player, TestServer.NewcomerPotion, x => x.Count = 5);
        var (one, two, three) = ((ushort)first.Position, (ushort)second.Position, (ushort)third.Position);
        await AddAsync(bot, 1, Item, (byte)two, ct);

        // part of the second to an empty cell: its shortcut stays on the old pile
        await bot.SendAsync(new ItemMove { FromWindow = WindowType.INVENTORY, FromPosition = two, ToWindow = WindowType.INVENTORY, ToPosition = 20, Count = 2 }, ct);
        await UntilAsync(() => server.ReadAsync(() => player.Inventory.GetItem(20) is not null), "split", ct);
        await bot.SyncAsync(ct);
        (await PlaceAsync(player, 1)).Should().Be(two);

        await server.OnTheTickAsync(() => player.Health = 1); // a potion that would heal nothing is not used up
        // the first, one potion, used up: its shortcut goes to the next pile, which leaves its other place
        await bot.SendAsync(new ItemUse { Window = first.Window, Position = one }, ct);
        await UntilAsync(async () => await PlaceAsync(player, 0) == two, "on to the second", ct);
        (await PlaceAsync(player, 1)).Should().BeNull("a thing is on the bar once");

        // the second stacked away onto the third
        await bot.SendAsync(new ItemMove { FromWindow = WindowType.INVENTORY, FromPosition = two, ToWindow = WindowType.INVENTORY, ToPosition = three, Count = 3 }, ct);
        await UntilAsync(async () => await PlaceAsync(player, 0) == three, "on to the third", ct);
    }

    [Fact]
    public async Task AnItemMovedOntoACellWithAShortcut_TakesItsPlaceAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, player, item) = await HoldingAsync("tapar", TestServer.Sword, ct);
        await using var _ = bot;
        await AddAsync(bot, 1, Item, 12, ct); // on an empty cell

        await MoveAsync(bot, item, WindowType.INVENTORY, 12, ct);

        await UntilAsync(async () => await PlaceAsync(player, 0) == 12, "it followed", ct);
        (await PlaceAsync(player, 1)).Should().BeNull();
    }

    /// <summary>A bot with one item and a shortcut to it on the first place</summary>
    private async Task<(HeadlessClient Bot, IPlayerEntity Player, ItemInstance Item)> HoldingAsync(string name, uint what, CancellationToken ct)
    {
        var (bot, _) = await server.EnterGameAsync(name, name, ct);
        var player = server.Player(name);
        var item = await server.GiveItemAsync(player, what);
        await AddAsync(bot, 0, Item, (byte)item.Position, ct);
        await bot.WaitForAsync<QuickBarAddOut>(q => q.Position == 0, Timeout, ct);
        return (bot, player, item);
    }

    private static Task MoveAsync(HeadlessClient bot, ItemInstance item, WindowType window, ushort to, CancellationToken ct) =>
        bot.SendAsync(new ItemMove
        {
            FromWindow = item.Window, FromPosition = (ushort)item.Position, ToWindow = window, ToPosition = to, Count = item.Count
        }, ct);

    private async Task<uint?> PlaceAsync(IPlayerEntity player, int place) =>
        await server.ReadAsync(() => player.QuickSlotBar.Slots[place]?.Position);

    private static Task UntilAsync(Func<Task<bool>> done, string what, CancellationToken ct) => TestServer.WaitUntilAsync(done, what, ct);
}
