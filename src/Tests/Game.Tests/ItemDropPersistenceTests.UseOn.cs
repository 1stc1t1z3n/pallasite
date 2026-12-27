using AwesomeAssertions;
using NSubstitute;
using Pallasite.API;
using Pallasite.Game;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Xunit;

namespace Game.Tests;

// Drags of one item onto another that cannot do anything: each says why and spends nothing
public partial class ItemDropPersistenceTests
{
    private async Task AssertRefusedAsync(ItemInstance used, ItemInstance target, Text answer)
    {
        _connection.ClearReceivedCalls();

        await UseOnAsync(used, target);

        Said(answer).Should().BeTrue();
        used.Count.Should().Be(1);
        _player.Inventory.Items.Should().Contain(used).And.Contain(target);
    }

    [Fact]
    public async Task AUseSubtypeNothingHandles_SaysSo_AndIsNotSpentAsync()
    {
        Spawned();
        var used = await GiveAsync(QUICK_POTION);
        var weapon = await GiveAsync(WEAPON_A);

        await AssertRefusedAsync(used, weapon, Texts.Items.NoEffectYet);
    }

    [Fact]
    public async Task AnItemDraggedOntoItself_SaysSoAsync()
    {
        Spawned();
        var used = await GiveAsync(ADD_BONUS);

        await AssertRefusedAsync(used, used, Texts.Items.ItemOnItself);
    }

    [Fact]
    public async Task AnItemDraggedOntoATradedItem_SaysItIsBusyAsync()
    {
        await GetReadyToTradeAsync();
        var used = await HoldAsync(_player, ADD_BONUS);
        var weapon = await HoldAsync(_player, WEAPON_A);
        await StartTradeAsync();
        await OfferAsync(_player, weapon, 0);

        await AssertRefusedAsync(used, weapon, Texts.Items.ItemInUse);
    }

    [Fact]
    public async Task AnItemDraggedWithAShopOpen_SaysToCloseItAsync()
    {
        await GetReadyToSellAsync();
        var sold = await HoldAsync(_player, WEAPON_A);
        var used = await HoldAsync(_player, ADD_BONUS);
        await ShopOfAsync(_player, (sold, 500));

        await AssertRefusedAsync(used, sold, Texts.Items.CloseShopFirst);
    }

    [Fact]
    public async Task ABusyItemDraggedOntoAFreeOne_SaysItIsBusyAsync()
    {
        await GetReadyToTradeAsync();
        var used = await HoldAsync(_player, ADD_BONUS);
        var weapon = await HoldAsync(_player, WEAPON_A);
        await StartTradeAsync();
        await OfferAsync(_player, used, 0);

        await AssertRefusedAsync(used, weapon, Texts.Items.ItemInUse);
    }

    [Theory]
    [InlineData(ADD_BONUS)]
    [InlineData(STONE)]
    public async Task AScrollOrAStoneOnAWornPiece_SaysToTakeItOffAsync(uint vnum)
    {
        Spawned();
        var used = await GiveAsync(vnum);
        var weapon = await GiveAsync(WEAPON_A);
        _player.RemoveItem(weapon);
        await _player.SetItemAsync(weapon, WindowType.INVENTORY, (ushort)(_player.Inventory.Size + (ushort)EquipmentSlot.WEAPON));
        _connection.ClearReceivedCalls();

        await UseOnAsync(used, weapon);

        Said(Texts.Items.TakeOffFirst).Should().BeTrue();
        used.Count.Should().Be(1);
        _player.Inventory.Items.Should().Contain(used);
    }

    [Fact]
    public async Task AnItemThatIsNeitherScrollNorStone_SaysItDoesNothingAsync()
    {
        Spawned();
        var used = await GiveAsync(WEAPON_B);
        var weapon = await GiveAsync(WEAPON_A);

        await AssertRefusedAsync(used, weapon, Texts.Items.NoEffectYet);
    }
}
