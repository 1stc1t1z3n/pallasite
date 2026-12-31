#pragma warning disable VSTHRD003 // the flows of these tests are started by them
using AwesomeAssertions;
using NSubstitute;
using Microsoft.EntityFrameworkCore;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;
using Pallasite.Game.Persistence;
using Pallasite.Game.World.Entities;
using Xunit;

namespace Game.Tests;

/// <summary>Sorting the bag (S2-67) with a real queue: one unit, the log, the packets, the refused write, the interval</summary>
public partial class ItemDropPersistenceTests
{
    private int SetItemPackets() => _connection.ReceivedCalls().Count(c => c.GetArguments().Any(a => a is SetItem));

    private void Ready() => _player.Map = Substitute.For<IMap>();

    private async Task<ItemInstance> StackAtAsync(byte count, long position, uint vnum = STACK)
    {
        StackProtos();
        var item = new ItemInstance { ItemId = vnum, Count = count, Position = (uint)position };
        (await _player.Inventory.PlaceItemAsync(item, (ushort)position)).Should().BeTrue();
        return item;
    }

    [Fact]
    public async Task SortBag_JoinsAndOrders_InOneUnit_WithOneOperation_AndNothingInTheEconomy()
    {
        Ready();
        await StackAtAsync(150, 40);
        await StackAtAsync(100, 3);
        await StackAtAsync(5, 10, STACK_B);
        await StackAtAsync(60, 20);
        await Queue.FlushAsync();
        await ClearLogAsync();
        _connection.ClearReceivedCalls();

        var result = await _player.SortBagAsync();

        result.Done.Should().BeTrue();
        CountsOf(_player).Should().Equal(200, 110);
        CountsOf(_player, STACK_B).Should().Equal(5);
        (await DbCountsAsync()).Should().Equal(200, 110);
        var (lines, _) = await LogAsync();
        lines.Should().OnlyContain(l => l.Reason == R(MoveReason.BagSorted));
        lines.Select(l => l.OperationId).Distinct().Should().ContainSingle();
        lines.Sum(l => l.ToPlayerId is null ? -l.Count : l.Count).Should().Be(0, "the units only change hands inside the bag");
        result.Packets.Should().BeLessThanOrEqualTo(180);
        SetItemPackets().Should().Be(result.Packets);
    }

    [Fact]
    public async Task SortBag_Twice_InTheInterval_IsRefused_AndASortedBagChangesNothing()
    {
        Ready();
        await StackAtAsync(10, 7);
        await StackAtAsync(10, 3, STACK_B);
        var first = await _player.SortBagAsync();
        _connection.ClearReceivedCalls();

        var second = await _player.SortBagAsync();

        first.Done.Should().BeTrue();
        second.Done.Should().BeFalse("one sort in 5 seconds");
        _time.Advance(TimeSpan.FromSeconds(6));
        var third = await _player.SortBagAsync();
        (third.Done, third.Packets).Should().Be((true, 0), "nothing to change, nothing sent");
    }

    [Fact]
    public async Task SortBag_WithAnItemHeld_IsRefused()
    {
        var a = await StackAtAsync(10, 7);
        _player.Bag.Mark(a);

        var result = await _player.SortBagAsync();

        result.Done.Should().BeFalse();
        a.Position.Should().Be(7);
        _player.Bag.Unmark(a);
    }

    [Fact]
    public async Task SortBag_RefusedByTheDatabase_PutsEveryCellAndCountBack()
    {
        Ready();
        var a = await StackAtAsync(150, 40);
        var b = await StackAtAsync(100, 3);
        var c = await StackAtAsync(5, 10, STACK_B);
        await Queue.FlushAsync();
        await FailOnAsync("UPDATE Items");

        var sort = () => _player.SortBagAsync();

        await sort.Should().ThrowAsync<DeadLetterException>();
        (a.Position, a.Count, b.Position, b.Count, c.Position).Should().Be((40u, (byte)150, 3u, (byte)100, 10u));
        _player.Inventory.GetItem(40).Should().BeSameAs(a);
        _player.Inventory.GetItem(3).Should().BeSameAs(b);
        _player.IsHeld(a).Should().BeFalse();
        await StopFailingAsync();
        (await DbCountsAsync()).Should().Equal(100, 150);
    }

    private async Task<ItemInstance> PlaceAtAsync(uint vnum, byte count, ushort position)
    {
        var item = new ItemInstance { ItemId = vnum, Count = count };
        (await _player.Inventory.PlaceItemAsync(item, position)).Should().BeTrue();
        return item;
    }

    /// <summary>
    /// The tick goes on while the sort is written: a pickup, a drop, a sale and a use of the real flows are tried, and the database
    /// then refuses the unit. Nothing came in, nothing went out, every item is in the cell it had, and the bag, the ground
    /// and the database say the same.
    /// </summary>
    [Fact]
    public async Task SortBag_RefusedWhileTheOtherFlowsTryTheBag_PutsBackOnlyTheSort_AndNothingExistsTwiceOrIsLost()
    {
        Ready();
        var map = NewMap();
        _player.Map = map;
        _itemManager.GetItem(SELLABLE).Returns(new ItemData { Id = SELLABLE, Size = 1, SellPrice = 1000 });
        var sword = await PlaceAtAsync(WEAPON_A, 1, 30); // equipment goes first: it moves
        var potion = await PlaceAtAsync(QUICK_POTION, 3, 17);
        var sellable = await PlaceAtAsync(SELLABLE, 1, 8);
        var stays = await PlaceAtAsync(WEAPON_B, 1, 0); // does not move: it is held all the same
        await Queue.FlushAsync();
        var before = new[] { sword, potion, sellable, stays }.ToDictionary(i => i, i => (i.Position, i.Count));
        var ground = new ItemInstance { ItemId = VNUM, Count = 1 };
        map.AddGroundItem(ground, 0, 0, 1);
        Tick(map, TimeSpan.Zero);
        var onGround = GroundItems(map).Single();
        var gold = _player.GetPoint(EPoint.GOLD);
        var hold = HoldWrites("UPDATE", "Items", fail: true);

        var sort = _player.SortBagAsync();
        await ReachedAsync(hold);
        sword.Position.Should().NotBe(30, "the sort is applied in memory while it is written");

        await _player.PickupAsync(onGround);                       // the bag takes nothing meanwhile
        await _player.DropItemAsync(stays, 0);                      // nothing is dropped: not even what did not move
        var (shop, _) = OpenShopAtNpc();
        await shop.SellAsync(_player, (byte)sellable.Position);     // nor sold
        await UseAsync(potion);                                     // nor used
        var taken = await _player.Inventory.PlaceItemAsync(new ItemInstance { ItemId = VNUM, Count = 1 }); // a purchase, a reward, a trade
        taken.Should().BeFalse("the bag is full while the sort is written");
        _player.GetPoint(EPoint.GOLD).Should().Be(gold);

        hold.Gate.Set();
#pragma warning disable VSTHRD003 // the task of this test, started above
        var refused = () => sort;
        await refused.Should().ThrowAsync<DeadLetterException>();
        await StopFailingAsync();

        Tick(map, TimeSpan.Zero);
        before.Should().AllSatisfy(kv => (kv.Key.Position, kv.Key.Count).Should().Be(kv.Value));
        _player.Inventory.Items.Should().BeEquivalentTo(before.Keys, o => o.Using<ItemInstance>(c => c.Subject.Should().BeSameAs(c.Expectation)).WhenTypeIs<ItemInstance>());
        _player.Inventory.Items.Should().HaveCount(4);
        foreach (var item in before.Keys) _player.Inventory.GetItem((ushort)item.Position).Should().BeSameAs(item);
        _player.Bag.Sealed.Should().BeFalse();
        _player.Bag.ItemList.Should().OnlyContain(i => !_player.IsHeld(i));
        GroundItems(map).Should().ContainSingle().Which.Should().BeSameAs(onGround, "the pickup was refused: the pile is still there");
        await Queue.FlushAsync();
        var rows = await _db.Items.AsNoTracking().Where(i => i.PlayerId == PLAYER_ID).OrderBy(i => i.Position).ToArrayAsync(TestContext.Current.CancellationToken);
        rows.Select(r => (r.ItemId, r.Position, r.Count)).Should().Equal(
            before.Keys.OrderBy(i => i.Position).Select(i => (i.ItemId, i.Position, (byte)i.Count)));
    }

    // The flows that take an item out of its cell, or reserve a cell for one that is coming in, before their write ends: the
    // sort must not start while any of them is in flight (it would give the cell away, or plan a cell that is reserved). Each is
    // listed in docs/design/economy/trades.md. A refused write then leaves the item where it was.
    private async Task<(ItemInstance Piece, ItemInstance Other)> BagForInFlightAsync()
    {
        Ready();
        var piece = await PlaceAtAsync(WEAPON_A, 1, 30);
        var other = await PlaceAtAsync(STACK_B, 5, 2);
        await Queue.FlushAsync();
        return (piece, other);
    }

    private async Task AssertRefusedWhileAsync(Task flow, Hold hold)
    {
        await ReachedAsync(hold);
        var result = await _player.SortBagAsync();
        result.Done.Should().BeFalse("something is in flight in the bag");
        hold.Gate.Set();
        await flow;
    }

    [Fact]
    public async Task SortBag_WhilePuttingOnAPiece_IsRefused_AndARefusedWriteLeavesThePieceInItsCell()
    {
        var (piece, _) = await BagForInFlightAsync();
        var hold = HoldWrites("UPDATE", "Items", fail: true);
        var equip = UseAsync(piece);

        var refused = () => AssertRefusedWhileAsync(equip, hold);

        await refused.Should().ThrowAsync<DeadLetterException>();
        (piece.Window, piece.Position).Should().Be((WindowType.INVENTORY, 30u));
        _player.Inventory.GetItem(30).Should().BeSameAs(piece, "its cell was not given away");
        _player.Inventory.EquipmentWindow.Weapon.Should().BeNull();
    }

    [Fact]
    public async Task SortBag_WhileMovingAPiece_IsRefused_AndARefusedWriteLeavesThePieceInItsCell()
    {
        var (piece, _) = await BagForInFlightAsync();
        var hold = HoldWrites("UPDATE", "Items", fail: true);
        var move = MoveAsync(_player, piece, 12);

        var refused = () => AssertRefusedWhileAsync(move, hold);

        await refused.Should().ThrowAsync<DeadLetterException>();
        _player.Inventory.GetItem(30).Should().BeSameAs(piece);
        _player.Inventory.GetItem(12).Should().BeNull();
    }

    [Fact]
    public async Task SortBag_WhileAnItemComesIn_IsRefused_ThenSortsWithItIncluded()
    {
        await BagForInFlightAsync();
        var coming = new ItemInstance { ItemId = VNUM, Count = 1 };
        var hold = HoldWrites("INSERT", "Items");
        var place = _player.Inventory.PlaceItemAsync(coming);

        await AssertRefusedWhileAsync(place, hold);

        (await place).Should().BeTrue();
        _time.Advance(TimeSpan.FromSeconds(6));
        var result = await _player.SortBagAsync();
        result.Done.Should().BeTrue();
        _player.Inventory.Items.Should().HaveCount(3).And.Contain(coming);
        foreach (var item in _player.Inventory.Items) _player.Inventory.GetItem((ushort)item.Position).Should().BeSameAs(item);
    }

    [Fact]
    public async Task SortBag_WhileTakingAPieceOff_IsRefused()
    {
        var (piece, _) = await BagForInFlightAsync();
        await UseAsync(piece); // worn
        await Queue.FlushAsync();
        var hold = HoldWrites("UPDATE", "Items");
        var takeOff = UseAsync(piece);

        await AssertRefusedWhileAsync(takeOff, hold);

        _player.Inventory.EquipmentWindow.Weapon.Should().BeNull();
        _player.Inventory.GetItem((ushort)piece.Position).Should().BeSameAs(piece);
    }

    [Fact]
    public async Task RemoveItem_WithAStalePosition_DoesNotEmptyTheCellOfAnother()
    {
        var (piece, other) = await BagForInFlightAsync();
        var stale = new ItemInstance { ItemId = STACK_B, Count = 1, Position = other.Position, PlayerId = piece.PlayerId };

        _player.Inventory.RemoveItem(stale);

        _player.Inventory.GetItem((ushort)other.Position).Should().BeSameAs(other);
    }
}
