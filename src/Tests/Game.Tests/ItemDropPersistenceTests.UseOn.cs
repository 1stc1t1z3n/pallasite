using AwesomeAssertions;
using NSubstitute;
using Pallasite.API;
using Pallasite.Game;
using Pallasite.API.Core.Models;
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
}
