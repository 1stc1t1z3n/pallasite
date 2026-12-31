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
using Pallasite.Game.Dungeons;
using Pallasite.API.Game.World;
using Pallasite.Game.Extensions;
using Pallasite.Game.PacketHandlers.Game;
using Pallasite.Game.World.Entities;
using Pallasite.Tests;
using Xunit;

namespace Game.Tests;

// The belt and its own bag (docs/design/items/belts.md): every refusal, the stacks, the death and the database
public partial class ItemDropPersistenceTests
{
    private const uint BELT_SMALL = 18001, BELT = 18009, BELT_50 = 18040, BELT_TIMED = 18041, BELT_POTION = 27020;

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

    [Fact]
    public async Task ABeltThatEnded_GivesEverythingBack_AndTakesNothing()
    {
        BeltsOn();
        var map = Spawned();
        await UseAsync(await GiveAsync(BELT_TIMED));
        ushort[] cells = [242, 243, 246, 247, 244, 248]; // the six a belt of grade 4 opens
        foreach (var cell in cells) await MoveAsync(_player, await GiveAsync(BELT_POTION), cell);
        cells.Select(InCell).Should().NotContainNulls();

        Tick(map, TimeSpan.FromSeconds(1)); // its clock starts
        Tick(map, TimeSpan.FromSeconds(61));
        await ExpiryAsync();
        Tick(map, TimeSpan.Zero);
        Worn(EquipmentSlot.BELT).Should().BeNull();

        for (var i = 0; i < cells.Length; i++)
        {
            var potion = InCell(cells[i])!;
            await MoveAsync(_player, potion, (ushort)i);
            _player.Inventory.GetItem((ushort)i).Should().BeSameAs(potion);
            InCell(cells[i]).Should().BeNull();
            (await RowAsync(potion)).Position.Should().Be((uint)i);
        }

        var stack = _player.Inventory.GetItem(0)!;
        stack.Count = 10;
        await MoveAsync(_player, stack, CELL);
        (await _player.SplitStackAsync(stack, CELL, 4)).Should().BeFalse();
        (await _player.Inventory.PlaceItemAsync(new ItemInstance { ItemId = BELT_POTION, Count = 1 }, CELL)).Should().BeFalse();
        InCell(CELL).Should().BeNull();
        stack.Count.Should().Be(10);
        _player.Inventory.GetItem(0).Should().BeSameAs(stack);
    }

    [Theory]
    [InlineData(BELT_POTION, CELL, false, false)] // no belt worn
    [InlineData(BELT_POTION, CLOSED_CELL, true, false)]
    [InlineData(WEAPON_A, CELL, true, false)] // not a potion
    [InlineData(BELT_POTION, CELL_2, true, false)] // taken
    [InlineData(BELT_POTION, CELL, true, true)]
    public async Task TheCellItself_IsAskedAtTheWrite_WhateverTheCallerDid(uint vnum, ushort cell, bool worn, bool goesIn)
    {
        BeltsOn();
        Spawned();
        if (worn)
        {
            await UseAsync(await GiveAsync(BELT));
            await MoveAsync(_player, await GiveAsync(BELT_POTION), CELL_2);
        }

        var before = InCell(cell);
        var placed = await GiveAsync(vnum);
        var set = await GiveAsync(vnum);

        // the inventory, asked directly
        _player.Inventory.RemoveItem(placed);
        (await _player.Inventory.PlaceItemAsync(placed, cell)).Should().Be(goesIn);
        if (goesIn) await MoveAsync(_player, placed, 20); // the cell is empty again

        // the player, as a handler that skipped IsSpaceAvailable would
        var from = (ushort)set.Position;
        _player.RemoveItem(set);
        await _player.SetItemAsync(set, WindowType.INVENTORY, cell);

        InCell(cell).Should().BeSameAs(goesIn ? set : before);
        if (!goesIn) _player.Inventory.GetItem(from).Should().BeSameAs(set, "refused, it is where it was");
    }

    [Theory]
    [InlineData("trade")]
    [InlineData("shop")]
    [InlineData("private shop")]
    [InlineData("storage")]
    [InlineData("market")]
    [InlineData("refine")]
    [InlineData("give")] // the refusal is before every branch: quest, dungeon, smiths, mining, fishing, blacksmith
    public async Task WhatIsInTheBelt_LeavesOnlyThroughTheBag(string way)
    {
        BeltsOn();
        var vnum = VNUM;
        Func<ItemInstance, Task> offer;
        Func<ItemInstance, Task<bool>> accepted;
        switch (way)
        {
            case "trade":
                await GetReadyToTradeAsync();
                await StartTradeAsync();
                offer = x => OfferAsync(_player, x, 0);
                accepted = x => Task.FromResult(_player.IsHeld(x));
                break;
            case "shop":
                var (shop, _) = OpenShopAtNpc();
                offer = x => shop.SellAsync(_player, (byte)x.Position);
                accepted = x => Task.FromResult(!_player.Inventory.Items.Contains(x) && InCell(CELL) != x);
                break;
            case "private shop":
                await GetReadyToSellAsync();
                offer = x => OpenShopAsync(_player, "Loja", Entry(x, 100));
                accepted = _ => Task.FromResult(_player.OwnShop is not null);
                break;
            case "storage":
                StorageScene();
                await OpenStorageAsync();
                offer = x => CheckinAsync(x, 0);
                accepted = async _ => (await StoredAsync()).Length == 1;
                break;
            case "market":
                await MarketSceneAsync();
                vnum = MARKET_OK;
                offer = x => SellAsync(x, 1_000);
                accepted = async _ => (await ListingsAsync()).Length == 1;
                break;
            case "refine":
                RefineSetup();
                await GiveCountAsync(MAT_A, 3);
                await GiveCountAsync(MAT_B, 1);
                vnum = REFINE_0;
                offer = x =>
                {
                    _player.Refinement.OpenAtNpc(_player, _smith, x);
                    return Task.CompletedTask;
                };
                accepted = _ => Task.FromResult(RefineOffers().Length == 1);
                break;
            default:
                var map = Substitute.For<IMap>();
                _player.Map = map;
                var npc = Substitute.For<IEntity>();
                npc.Vid.Returns(7001u);
                npc.Type.Returns(EEntityType.NPC);
                npc.Map.Returns(map);
                npc.PositionX.Returns(_player.PositionX);
                npc.PositionY.Returns(_player.PositionY);
                map.GetEntity(7001u).Returns(npc);
                var dungeons = Substitute.For<IDungeonGuards>(); // the first branch after the refusal
                var handler = new ItemGiveHandler(NullLogger<ItemGiveHandler>.Instance, new GameEventManager(), dungeons: dungeons);
                offer = x => handler.ExecuteAsync(new GamePacketContext<ItemGive>(
                    new ItemGive { TargetVid = 7001, Window = WindowType.INVENTORY, Position = (ushort)x.Position, Count = x.Count }, _connection),
                    TestContext.Current.CancellationToken);
                accepted = _ => Task.FromResult(dungeons.ReceivedCalls().Any());
                break;
        }

        // put there by hand: what is tried is the way out, whatever the belt would have taken in
        var item = await GiveAsync(vnum);
        _player.Inventory.RemoveItem(item);
        _player.Inventory.SetEquipment(item, CELL);
        item.Position = CELL;

        await offer(item);
        (await accepted(item)).Should().BeFalse("it is in the belt");
        InCell(CELL).Should().BeSameAs(item);

        await MoveAsync(_player, item, 30);
        await Queue.FlushAsync();
        await offer(item);
        (await accepted(item)).Should().BeTrue("the same from the bag");
    }

    [Theory]
    [MemberData(nameof(TestDatabases.All), MemberType = typeof(TestDatabases))]
    public async Task TurnedOff_WhatWasInTheBeltStaysInTheDatabase_AndIsBackWhenOn(DatabaseProvider provider)
    {
        _ = provider;
        var (belt, potion) = await BeltWithAPotionAsync();
        await Queue.FlushAsync();
        var belts = _services.GetRequiredService<IOptions<GameOptions>>().Value.Belts;

        belts.Enabled = false;
        using (var off = ActivatorUtilities.CreateInstance<PlayerEntity>(_services,
                   new PlayerData { Id = PLAYER_ID, Name = "Dropper", Empire = EEmpire.CHUNJO }, Substitute.For<IGameConnection>()))
        {
            await off.LoadAsync();
            off.Inventory.EquipmentWindow.GetItem(EquipmentSlot.BELT).Should().BeNull();
            off.Inventory.EquipmentWindow.GetItem(CELL).Should().BeNull();
            off.Inventory.Items.Should().BeEmpty();
            (await off.Inventory.PlaceItemAsync(new ItemInstance { ItemId = VNUM, Count = 1 })).Should().BeTrue();
            await Queue.FlushAsync();
        }

        var rows = await _db.Items.AsNoTracking().Where(x => x.Id == belt.Id || x.Id == potion.Id).OrderBy(x => x.Position)
            .Select(x => x.Position).ToArrayAsync(TestContext.Current.CancellationToken);
        rows.Should().Equal(180u + 26, CELL);

        belts.Enabled = true;
        using var again = ActivatorUtilities.CreateInstance<PlayerEntity>(_services,
            new PlayerData { Id = PLAYER_ID, Name = "Dropper", Empire = EEmpire.CHUNJO }, Substitute.For<IGameConnection>());
        await again.LoadAsync();
        again.Inventory.EquipmentWindow.GetItem(EquipmentSlot.BELT)!.Id.Should().Be(belt.Id);
        again.Inventory.EquipmentWindow.GetItem(CELL)!.Id.Should().Be(potion.Id);
    }
}
