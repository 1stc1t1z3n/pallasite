using AwesomeAssertions;
using NSubstitute;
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
}
