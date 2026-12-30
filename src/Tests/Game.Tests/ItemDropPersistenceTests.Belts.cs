using AwesomeAssertions;
using Core.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Packets;
using Pallasite.Game;
using Pallasite.Game.Extensions;
using Pallasite.Game.PacketHandlers.Game;
using Pallasite.Game.World.Entities;
using Pallasite.Tests;
using Xunit;

namespace Game.Tests;

// The belt and its own bag (docs/design/belts.md): every refusal, the stacks, the death and the database
public partial class ItemDropPersistenceTests
{
    private const uint BELT_SMALL = 18001, BELT = 18009, BELT_50 = 18040, BELT_POTION = 27020;

    // the six cells of grade 4 are the first two of three rows of the 4 x 4 grid and one more column: 0 1 4 5 2 6
    private const ushort CELL = 242, CELL_2 = 243, CLOSED_CELL = 245;

    private ItemInstance? Worn(EquipmentSlot slot) => _player.Inventory.EquipmentWindow.GetItem(slot);

    private ItemInstance? InCell(ushort cell) => _player.Inventory.EquipmentWindow.GetItem(cell);

    /// <summary>A player made with belts on: his bag of the belt exists from the start, as on a server that has them on</summary>
    private void BeltsOn()
    {
        _services.GetRequiredService<IOptions<GameOptions>>().Value.Belts.Enabled = true;
        _player = ActivatorUtilities.CreateInstance<PlayerEntity>(_services,
            new PlayerData { Id = PLAYER_ID, Name = "Dropper", Empire = EEmpire.CHUNJO }, _connection);
        _connection.Player.Returns(_player);
    }

    private async Task<(ItemInstance Belt, ItemInstance Potion)> BeltWithAPotionAsync()
    {
        BeltsOn();
        Spawned();
        var belt = await GiveAsync(BELT);
        await UseAsync(belt);
        var potion = await GiveAsync(BELT_POTION);
        await MoveAsync(_player, potion, CELL);
        InCell(CELL).Should().BeSameAs(potion);
        return (belt, potion);
    }

    [Theory]
    [MemberData(nameof(TestDatabases.All), MemberType = typeof(TestDatabases))]
    public async Task ABelt_IsWorn_ItsBonusCounts_AndTheDatabaseKeepsItAndItsBag(DatabaseProvider provider)
    {
        _ = provider;
        var (belt, potion) = await BeltWithAPotionAsync();

        Worn(EquipmentSlot.BELT).Should().BeSameAs(belt);
        _player.GetBonus(EApplyType.MAX_HP).Should().Be(50);
        _player.Inventory.Items.Should().BeEmpty("neither the belt nor the potion is in the bag");
        _player.ToClientItemPosition(belt.Window, belt.Position).Position.Should().Be(180 + 26);
        (await RowAsync(potion)).Position.Should().Be(CELL);

        await Queue.FlushAsync();
        using var again = ActivatorUtilities.CreateInstance<PlayerEntity>(_services,
            new PlayerData { Id = PLAYER_ID, Name = "Dropper", Empire = EEmpire.CHUNJO }, Substitute.For<IGameConnection>());
        await again.LoadAsync();

        again.Inventory.EquipmentWindow.GetItem(EquipmentSlot.BELT)!.Id.Should().Be(belt.Id);
        again.Inventory.EquipmentWindow.GetItem(CELL)!.Id.Should().Be(potion.Id);
        again.Inventory.Items.Should().BeEmpty();
        again.GetBonus(EApplyType.MAX_HP).Should().Be(50);
    }

    [Fact]
    public async Task ABeltAboveTheLevel_IsNotWorn()
    {
        BeltsOn();
        Spawned();
        var belt = await GiveAsync(BELT_50);

        await UseAsync(belt);

        Worn(EquipmentSlot.BELT).Should().BeNull();
        _player.Inventory.Items.Should().Contain(belt);
    }

    [Fact]
    public async Task WithBeltsOff_NoCellTakesAnything()
    {
        BeltsOn();
        Spawned();
        await UseAsync(await GiveAsync(BELT));
        _services.GetRequiredService<IOptions<GameOptions>>().Value.Belts.Enabled = false;
        var potion = await GiveAsync(BELT_POTION);

        await MoveAsync(_player, potion, CELL);

        InCell(CELL).Should().BeNull();
        _player.Inventory.Items.Should().Contain(potion);
    }

    /// <summary>The loader of the item table marks a belt only with belts on; off, the row is as it was</summary>
    [Fact]
    public void TheLoader_MarksABelt_OnlyWithBeltsOn()
    {
        ItemManager.WearFlagsOf((byte)EItemType.BELT, 0, belts: true).Should().Be((uint)EWearFlags.BELT);
        ItemManager.WearFlagsOf((byte)EItemType.BELT, 64, belts: false).Should().Be(64);
        ItemManager.WearFlagsOf((byte)EItemType.ARMOR, 1, belts: true).Should().Be(1);
    }

    [Fact]
    public void TheCellsByGrade_AreTheWikis_UnlessSet()
    {
        Enumerable.Range(0, 9).Select(new BeltOptions().CellsOf).Should().Equal(0, 1, 2, 4, 6, 9, 12, 16, 16);
        new BeltOptions { Cells = [0, 8] }.CellsOf(4).Should().Be(8);
    }

    [Fact]
    public async Task WithoutABelt_InAClosedCell_OrOnAnother_NothingGoesIn()
    {
        BeltsOn();
        Spawned();
        var potion = await GiveAsync(BELT_POTION);
        await MoveAsync(_player, potion, CELL);
        InCell(CELL).Should().BeNull("no belt is worn");

        await UseAsync(await GiveAsync(BELT));
        await MoveAsync(_player, potion, CLOSED_CELL);
        InCell(CLOSED_CELL).Should().BeNull("the cell is closed for this grade");

        await MoveAsync(_player, potion, CELL);
        var other = await GiveAsync(QUICK_POTION);
        await MoveAsync(_player, other, CELL);
        InCell(CELL).Should().BeSameAs(potion, "the cell is taken");
        _player.Inventory.Items.Should().Contain(other);
    }

    [Theory]
    [InlineData(WEAPON_A)]
    [InlineData(STONE)]
    [InlineData(ADD_BONUS)] // used, but not on the one who drinks
    public async Task OnlyPotionsAndTheLike_GoIn(uint vnum)
    {
        BeltsOn();
        Spawned();
        await UseAsync(await GiveAsync(BELT));
        var item = await GiveAsync(vnum);

        await MoveAsync(_player, item, CELL);

        InCell(CELL).Should().BeNull();
        _player.Inventory.Items.Should().Contain(item);
    }

    [Fact]
    public async Task APotionIsUsedFromItsCell_AlsoNotTakenOff()
    {
        var (belt, potion) = await BeltWithAPotionAsync();
        _player.Player.Health = 1;

        await UseAsync(potion);

        InCell(CELL).Should().BeNull("the only one of the pile was used");
        await Queue.FlushAsync();
        (await _db.Items.AsNoTracking().AnyAsync(x => x.Id == potion.Id, TestContext.Current.CancellationToken)).Should().BeFalse();
        Worn(EquipmentSlot.BELT).Should().BeSameAs(belt);
    }

    [Theory]
    [InlineData("use")]
    [InlineData("move")]
    [InlineData("drop")]
    [InlineData("destroy")]
    public async Task ABeltThatHoldsSomething_StaysOn(string way)
    {
        var (belt, potion) = await BeltWithAPotionAsync();
        var (window, position) = _player.ToClientItemPosition(belt.Window, belt.Position);

        switch (way)
        {
            case "use": await UseAsync(belt); break;
            case "move": await MoveAsync(_player, belt, 0); break;
            case "drop": await _player.DropItemAsync(belt, 1); break;
            default:
                await new ItemDestroyHandler().ExecuteAsync(new GamePacketContext<ItemDestroy>(
                    new ItemDestroy { Window = window, Position = position }, _player.Connection), TestContext.Current.CancellationToken);
                break;
        }

        Worn(EquipmentSlot.BELT).Should().BeSameAs(belt);
        InCell(CELL).Should().BeSameAs(potion);

        // emptied, it comes off
        await MoveAsync(_player, potion, 7);
        _player.Inventory.GetItem(7).Should().BeSameAs(potion);
        await UseAsync(belt);
        Worn(EquipmentSlot.BELT).Should().BeNull();
        _player.GetBonus(EApplyType.MAX_HP).Should().Be(0);
    }

    [Fact]
    public async Task ABeltOfFewerCells_DoesNotReplaceOneWhoseCellsAreInUse()
    {
        var (belt, potion) = await BeltWithAPotionAsync();
        await MoveAsync(_player, potion, CELL_2); // open with six cells, not with one
        var small = await GiveAsync(BELT_SMALL);

        await UseAsync(small);
        Worn(EquipmentSlot.BELT).Should().BeSameAs(belt);
        Said(Texts.Items.EmptyBeltFirst).Should().BeTrue();

        await MoveAsync(_player, potion, CELL); // the one cell the small belt keeps
        await UseAsync(small);
        Worn(EquipmentSlot.BELT).Should().BeSameAs(small);
        InCell(CELL).Should().BeSameAs(potion);
    }

    [Fact]
    public async Task ADeath_DoesNotTakeABeltThatHoldsSomething()
    {
        BeltsOn();
        var map = Outlaw();
        var belt = await GiveAsync(BELT);
        await UseAsync(belt);
        var potion = await GiveAsync(BELT_POTION);
        await MoveAsync(_player, potion, CELL);

        DieByAMonster();
        await FallenAsync(map);

        Worn(EquipmentSlot.BELT).Should().BeSameAs(belt);
        InCell(CELL).Should().BeSameAs(potion);
    }

    [Fact]
    public async Task APickUp_NeverLandsInTheBelt()
    {
        BeltsOn();
        Spawned();
        await UseAsync(await GiveAsync(BELT));
        for (var i = 0; i < _player.Inventory.Size; i++) (await _player.Inventory.PlaceItemAsync(new ItemInstance { ItemId = VNUM, Count = 1 })).Should().BeTrue();

        (await _player.Inventory.PlaceItemAsync(new ItemInstance { ItemId = BELT_POTION, Count = 1 })).Should().BeFalse();

        InCell(CELL).Should().BeNull();
    }

    [Fact]
    public async Task Stacks_SplitIntoTheBelt_AndJoinThere()
    {
        BeltsOn();
        Spawned();
        await UseAsync(await GiveAsync(BELT));
        var stack = await GiveAsync(BELT_POTION);
        stack.Count = 10;

        (await _player.SplitStackAsync(stack, CLOSED_CELL, 4)).Should().BeFalse();
        (await _player.SplitStackAsync(stack, CELL, 4)).Should().BeTrue();
        var part = InCell(CELL)!;
        (part.Count, stack.Count).Should().Be(((byte)4, (byte)6));

        (await _player.JoinStacksAsync(stack, part, 0)).Should().BeTrue();
        InCell(CELL)!.Count.Should().Be(10);
        _player.Inventory.Items.Should().BeEmpty();

        (await _player.SplitStackAsync(part, 3, 2)).Should().BeTrue("and out again");
        (await _player.JoinStacksAsync(part, _player.Inventory.GetItem(3)!, 0)).Should().BeTrue();
        InCell(CELL).Should().BeNull();
        await Queue.FlushAsync();
        (await _db.Items.AsNoTracking().Where(x => x.ItemId == BELT_POTION).Select(x => x.Count).ToArrayAsync(TestContext.Current.CancellationToken)).Should().Equal((byte)10);
    }
}
