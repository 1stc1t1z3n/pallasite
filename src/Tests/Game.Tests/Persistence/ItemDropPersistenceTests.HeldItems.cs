using AwesomeAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Exchange;
using Pallasite.API.Packets.Sash;
using Pallasite.Game.PacketHandlers.Game;
using Pallasite.Game.World.Entities;
using Xunit;

namespace Game.Tests;

/// <summary>
/// An item that a window or a shop holds stays in its cell: every way out of the cell (move in the bag, move onto the
/// equipment, drop, destroy) refuses it. They all ask <see cref="PlayerEntity.CanUnequip"/>, which asks
/// <see cref="PlayerEntity.IsHeld"/>; the use, give, sell, trade, refine and quest paths ask <c>IsHeld</c> themselves.
/// </summary>
public partial class ItemDropPersistenceTests
{
    private async Task AssertItStaysAsync(ItemInstance item, ushort wornAt)
    {
        var cell = (ushort)item.Position;
        _player.IsHeld(item).Should().BeTrue();

        await MoveAsync(_player, item, (ushort)(cell + 9)); // another free cell of the bag
        await MoveAsync(_player, item, wornAt); // onto the equipment
        await _player.DropItemAsync(item, 0);
        await new ItemDropHandler(NullLogger<ItemDropHandler>.Instance).ExecuteAsync(
            new GamePacketContext<ItemDrop>(new ItemDrop { Window = WindowType.INVENTORY, Position = cell, Count = item.Count }, _connection),
            TestContext.Current.CancellationToken);
        await new ItemDestroyHandler().ExecuteAsync(new GamePacketContext<ItemDestroy>(
            new ItemDestroy { Window = WindowType.INVENTORY, Position = cell }, _connection), TestContext.Current.CancellationToken);

        _player.Inventory.GetItem(cell).Should().BeSameAs(item, "it did not move, drop or go away");
        item.Position.Should().Be(cell);
        _player.Inventory.EquipmentWindow.GetItem((EquipmentSlot)(wornAt - _player.Inventory.Size)).Should().BeNull("it was not worn");
        _player.Inventory.Items.Should().Contain(item);
    }

    [Fact]
    public async Task ShopItem_CannotBeMoved_WornOrDropped_WhileTheShopIsOpenAsync()
    {
        await GetReadyToSellAsync();
        var item = await HoldAsync(_player, WEAPON_A);
        var wornAt = (ushort)(_player.Inventory.Size + (ushort)EquipmentSlot.WEAPON);
        _player.IsSpaceAvailable(item, WindowType.INVENTORY, wornAt).Should().BeTrue("only the hold stops it");
        await ShopOfAsync(_player, (item, 100));

        await AssertItStaysAsync(item, wornAt);
    }

    [Fact]
    public async Task TradeItem_CannotBeMoved_WornOrDropped_WhileOnTheTableAsync()
    {
        await GetReadyToTradeAsync();
        var sword = await HoldAsync(_player, WEAPON_A);
        var wornAt = (ushort)(_player.Inventory.Size + (ushort)EquipmentSlot.WEAPON);
        await StartTradeAsync();
        await OfferAsync(_player, sword, 0);

        await AssertItStaysAsync(sword, wornAt);

        // and what completes is what was offered
        await SendAsync(_player, ExchangeAction.Accept);
        await SendAsync(_other, ExchangeAction.Accept);
        await Queue.FlushAsync();
        _other.Inventory.Items.Should().Contain(sword);
        _player.Inventory.Items.Should().NotContain(sword);
    }

    [Fact]
    public async Task SashItem_CannotBeMoved_WornOrDropped_WhileInTheWindowAsync()
    {
        OpenSashWindow(combination: true);
        var first = await GiveAsync(SASH_1, 1);
        var second = await GiveAsync(SASH_1, 1);
        await AddBothAsync(first, second);
        var wornAt = (ushort)(_player.Inventory.Size + (ushort)EquipmentSlot.COSTUME_SASH);

        await AssertItStaysAsync(second, wornAt);
    }
}
