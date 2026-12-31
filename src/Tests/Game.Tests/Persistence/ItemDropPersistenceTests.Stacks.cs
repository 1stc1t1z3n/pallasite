using AwesomeAssertions;
using CsCheck;
using Game.Tests.Extensions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Packets;
using Pallasite.API.PluginTypes;
using Pallasite.Game.PacketHandlers.Game;
using Pallasite.Game.Persistence;
using Pallasite.Game.PlayerUtils;
using Pallasite.Game.World.Entities;
using Xunit;

namespace Game.Tests;

/// <summary>
/// The stacks of the bag: what a new item does with the stacks of its kind, and joining and splitting by moving. Each
/// join or split is one write unit: the database has all of it or none, the log adds up.
/// </summary>
public partial class ItemDropPersistenceTests
{
    private const uint STACK = 27040, STACK_B = 27041;

    private void StackProtos()
    {
        foreach (var vnum in new[] { STACK, STACK_B })
        {
            _itemManager.GetItem(vnum).Returns(new ItemData { Id = vnum, Size = 1, Flags = 1 << 2 }); // stackable
        }
    }

    /// <summary>A stack placed as it is (no joining), in the first free slot</summary>
    private async Task<ItemInstance> StackOfAsync(byte count, uint vnum = STACK)
    {
        StackProtos();
        var item = new ItemInstance { ItemId = vnum, Count = count };
        (await _player.Inventory.PlaceItemAsync(item)).Should().BeTrue();
        return item;
    }

    private static int[] CountsOf(PlayerEntity player, uint vnum = STACK) =>
        [.. player.Inventory.Items.Where(i => i.ItemId == vnum).OrderBy(i => i.Position).Select(i => (int)i.Count)];

    private async Task<int[]> DbCountsAsync(uint vnum = STACK)
    {
        await Queue.FlushAsync();
        return [.. (await _db.Items.AsNoTracking().Where(i => i.ItemId == vnum).OrderBy(i => i.Position).ToArrayAsync())
            .Select(i => (int)i.Count)];
    }

    private static Task MoveStackAsync(PlayerEntity player, ItemInstance item, ushort to, byte count) =>
        new ItemMoveHandler(NullLogger<ItemMoveHandler>.Instance).ExecuteAsync(new GamePacketContext<ItemMove>(
            new ItemMove
            {
                FromWindow = WindowType.INVENTORY, FromPosition = (ushort)item.Position,
                ToWindow = WindowType.INVENTORY, ToPosition = to, Count = count,
            }, player.Connection), TestContext.Current.CancellationToken);

    // ---- a new item and the stacks of its kind

    [Theory]
    [InlineData(new[] { 100 }, 50, new[] { 150 }, 50)]
    [InlineData(new[] { 190 }, 30, new[] { 200, 20 }, 30)]
    [InlineData(new[] { 200 }, 5, new[] { 200, 5 }, 5)]
    [InlineData(new int[0], 10, new[] { 10 }, 10)]
    [InlineData(new[] { 150, 199 }, 60, new[] { 200, 200, 9 }, 60)]
    [InlineData(new[] { 1, 200, 50 }, 100, new[] { 101, 200, 50 }, 100)]
    [InlineData(new[] { 200, 200 }, 200, new[] { 200, 200, 200 }, 200)]
    public async Task NewItem_FillsTheStacksOfItsKindFirst_ThenASlot(int[] before, int count, int[] after, int stored)
    {
        ArgumentNullException.ThrowIfNull(before);
        foreach (var c in before) await StackOfAsync((byte)c);
        var item = new ItemInstance { ItemId = STACK, Count = (byte)count };
        using var move = MoveScope.Begin(MoveReason.PickedUp);

        var result = await _player.StoreAsync(item, allOrNothing: true);

        result.Stored.Should().Be((byte)stored);
        CountsOf(_player).Should().Equal(after);
        (await DbCountsAsync()).Should().Equal(after, "the database has what the bag has");
    }

    [Fact]
    public async Task NewItem_ThatIsNotStackable_OrHasASocketOrABonus_TakesItsOwnSlot()
    {
        var plain = await GiveStackAsync(1); // VNUM: the proto is not stackable
        await StackOfAsync(10);
        var socketed = new ItemInstance { ItemId = STACK, Count = 5 };
        socketed.Sockets[0] = 28030;
        var bonus = new ItemInstance { ItemId = STACK, Count = 5, Attributes = [new ItemAttribute(1, 3), .. new ItemAttribute[6]] };
        using var move = MoveScope.Begin(MoveReason.PickedUp);

        (await _player.StoreAsync(new ItemInstance { ItemId = VNUM, Count = 1 }, true)).Placed.Should().BeTrue();
        (await _player.StoreAsync(socketed, true)).Placed.Should().BeTrue();
        (await _player.StoreAsync(bonus, true)).Placed.Should().BeTrue();

        CountsOf(_player).Should().Equal(10, 5, 5);
        CountsOf(_player, VNUM).Should().Equal(1, 1);
        plain.Count.Should().Be(1);
    }

    [Fact]
    public async Task NewItem_NeverJoinsAStackThatIsHeld()
    {
        var held = await StackOfAsync(10);
        var free = await StackOfAsync(10);
        _player.Bag.Mark(held); // a write in flight, a trade or a shop hold it the same way (IsHeld)
        using var move = MoveScope.Begin(MoveReason.PickedUp);

        await _player.StoreAsync(new ItemInstance { ItemId = STACK, Count = 5 }, true);

        (held.Count, free.Count).Should().Be(((byte)10, (byte)15));
    }

    [Fact]
    public async Task NewItem_WithNoRoomForTheRest_AllOrNothingStoresNothing_ElseWhatFits()
    {
        // every slot of the bag holds a full stack but the first, which has room for 10
        var first = await StackOfAsync(190);
        for (var i = 1; i < _player.Inventory.Size; i++) await StackOfAsync(200);
        using var move = MoveScope.Begin(MoveReason.PickedUp);

        var all = new ItemInstance { ItemId = STACK, Count = 30 };
        (await _player.StoreAsync(all, allOrNothing: true)).Stored.Should().Be(0);
        (first.Count, all.Count).Should().Be(((byte)190, (byte)30), "nothing changed");

        var some = new ItemInstance { ItemId = STACK, Count = 30 };
        var result = await _player.StoreAsync(some, allOrNothing: false);
        (result.Stored, result.Placed, first.Count, some.Count).Should().Be(((byte)10, false, (byte)200, (byte)20));
        (await DbCountsAsync()).Sum().Should().Be(190 + 10 + 200 * ((int)_player.Inventory.Size - 1));
    }

    [Fact]
    public async Task Pickup_JoinsTheStack_AndWhatDoesNotFitStaysOnTheGround()
    {
        var first = await StackOfAsync(190);
        for (var i = 1; i < _player.Inventory.Size; i++) await StackOfAsync(200);
        _player.Map = NewMap();
        var item = new ItemInstance { ItemId = STACK, Count = 30 };
        var ground = Ground(item, 0);

        await _player.PickupAsync(ground);

        first.Count.Should().Be(200);
        item.Count.Should().Be(20, "the rest stays on the ground");
        ground.TryClaim().Should().BeTrue("the claim was released: it can be picked up again");
    }

    [Fact]
    public async Task Pickup_FullyJoined_HasNoRowOfItsOwn_AndTheLogSaysPickedUp()
    {
        var stack = await StackOfAsync(50);
        _player.Map = NewMap();
        await ClearLogAsync();
        var item = new ItemInstance { ItemId = STACK, Count = 20 };

        await _player.PickupAsync(Ground(item, 0));

        (await DbCountsAsync()).Should().Equal(70);
        var (lines, _) = await LogAsync();
        var line = lines.Should().ContainSingle().Subject;
        (line.Reason, line.ItemId, line.FromPlayerId, line.ToPlayerId, line.Count)
            .Should().Be((R(MoveReason.PickedUp), stack.Id, (uint?)null, (uint?)PLAYER_ID, 20));
    }

    // ---- moving a stack over another, or a part of it to a free slot

    [Theory]
    [InlineData(30, 50, 0, 0, 80)] // the whole stack joins, its slot is free
    [InlineData(30, 190, 0, 20, 200)] // up to the maximum, the rest stays
    [InlineData(30, 200, 0, 30, 200)] // a full target: nothing moves
    [InlineData(30, 50, 10, 20, 60)] // only the count asked for
    [InlineData(100, 100, 0, 0, 200)]
    [InlineData(10, 50, 30, 0, 60)] // more than it has: all of it
    public async Task MovingAStackOverAnother_JoinsThemUpToTheMaximum(int source, int target, int count, int sourceAfter, int targetAfter)
    {
        var a = await StackOfAsync((byte)source);
        var b = await StackOfAsync((byte)target);

        await MoveStackAsync(_player, a, (ushort)b.Position, (byte)count);

        int[] expected = sourceAfter == 0 ? [targetAfter] : [sourceAfter, targetAfter];
        CountsOf(_player).Should().Equal(expected);
        (await DbCountsAsync()).Should().Equal(expected);
        if (sourceAfter == 0) _player.Inventory.GetItem((ushort)a.Position).Should().BeNull("its slot is free");
    }

    [Fact]
    public async Task MovingAStackOverAnotherKind_DoesNotJoinThem()
    {
        var a = await StackOfAsync(10);
        var b = await StackOfAsync(10, STACK_B);

        await MoveStackAsync(_player, a, (ushort)b.Position, 10);

        CountsOf(_player).Should().Equal(10);
        CountsOf(_player, STACK_B).Should().Equal(10);
    }

    [Theory]
    [InlineData(20, 8, 12, 8)]
    [InlineData(200, 1, 199, 1)]
    [InlineData(2, 1, 1, 1)]
    public async Task MovingPartOfAStackToAFreeSlot_SplitsIt(int stack, int count, int kept, int split)
    {
        var a = await StackOfAsync((byte)stack);

        await MoveStackAsync(_player, a, 30, (byte)count);

        _player.Inventory.GetItem(30)!.Count.Should().Be((byte)split);
        a.Count.Should().Be((byte)kept);
        (await DbCountsAsync()).Should().Equal(kept, split);
    }

    [Fact]
    public async Task MovingTheWholeCount_IsAPlainMove_AndAnOtherItemInTheWayIsNotJoined()
    {
        var a = await StackOfAsync(20);
        await MoveStackAsync(_player, a, 30, 20);
        (a.Position, a.Count).Should().Be((30u, (byte)20));

        var c = await GiveStackAsync(1); // not stackable: moving over it does nothing
        await MoveStackAsync(_player, a, (ushort)c.Position, 20);
        (a.Position, c.Count).Should().Be((30u, (byte)1));
    }

    [Fact]
    public async Task AHeldStack_IsNotJoinedNorSplit()
    {
        var a = await StackOfAsync(20);
        var b = await StackOfAsync(20);
        _player.Bag.Mark(b);
        await MoveStackAsync(_player, a, (ushort)b.Position, 0);
        _player.Bag.Unmark(b);
        _player.Bag.Mark(a);
        await MoveStackAsync(_player, a, 30, 5);
        _player.Bag.Unmark(a);

        CountsOf(_player).Should().Equal(20, 20);
    }

    // ---- the log

    [Fact]
    public async Task Join_IsLoggedAsMerged_TheTargetPointsToWhatItAbsorbed()
    {
        var a = await StackOfAsync(30);
        var b = await StackOfAsync(50);
        await ClearLogAsync();

        await MoveStackAsync(_player, a, (ushort)b.Position, 0);

        var (lines, _) = await LogAsync();
        lines.Select(x => (x.Reason, x.ItemId, x.FromPlayerId, x.ToPlayerId, x.Count, x.RelatedItemId)).Should().BeEquivalentTo(
        [
            (R(MoveReason.StackMerged), a.Id, (uint?)PLAYER_ID, (uint?)null, 30, (Guid?)null),
            (R(MoveReason.StackMerged), b.Id, (uint?)null, (uint?)PLAYER_ID, 30, (Guid?)a.Id),
        ]);
        lines.Sum(x => x.ToPlayerId is null ? -x.Count : x.Count).Should().Be(0, "nothing was created or lost");
    }

    [Fact]
    public async Task Split_IsLogged_TheNewStackPointsToTheOneItCameFrom()
    {
        var a = await StackOfAsync(20);
        await ClearLogAsync();

        await MoveStackAsync(_player, a, 30, 8);

        var part = _player.Inventory.GetItem(30)!;
        var (lines, _) = await LogAsync();
        lines.Select(x => (x.Reason, x.ItemId, x.FromPlayerId, x.ToPlayerId, x.Count, x.RelatedItemId)).Should().BeEquivalentTo(
        [
            (R(MoveReason.StackSplit), a.Id, (uint?)PLAYER_ID, (uint?)null, 8, (Guid?)null),
            (R(MoveReason.StackSplit), part.Id, (uint?)null, (uint?)PLAYER_ID, 8, (Guid?)a.Id),
        ]);
    }

    // ---- a database that refuses

    [Theory]
    [InlineData("UPDATE Items")]
    [InlineData("DELETE Items")]
    public async Task Join_RefusedByTheDatabase_PutsEveryCountBack(string failure)
    {
        var a = await StackOfAsync(30);
        var b = await StackOfAsync(50);
        await Queue.FlushAsync();
        ArgumentNullException.ThrowIfNull(failure);
        await FailOnAsync(failure);

        var join = () => _player.JoinStacksAsync(a, b, 0);

        await join.Should().ThrowAsync<DeadLetterException>();
        (a.Count, b.Count).Should().Be(((byte)30, (byte)50));
        _player.IsHeld(a).Should().BeFalse();
        _player.IsHeld(b).Should().BeFalse();
        await StopFailingAsync();
        (await DbCountsAsync()).Should().Equal(30, 50);
    }

    [Fact]
    public async Task Split_RefusedByTheDatabase_PutsTheCountBack_AndTheNewStackIsNotInTheBag()
    {
        var a = await StackOfAsync(20);
        await Queue.FlushAsync();
        await FailOnAsync("INSERT Items");

        var split = () => _player.SplitStackAsync(a, 30, 8);

        await split.Should().ThrowAsync<DeadLetterException>();
        a.Count.Should().Be(20);
        _player.Inventory.GetItem(30).Should().BeNull();
        await StopFailingAsync();
        (await DbCountsAsync()).Should().Equal(20);
    }

    [Fact]
    public async Task NewItem_RefusedByTheDatabase_LeavesTheStacksAndTheItemAsTheyWere()
    {
        var a = await StackOfAsync(190);
        await Queue.FlushAsync();
        await FailOnAsync("UPDATE Items");
        var item = new ItemInstance { ItemId = STACK, Count = 30 };
        using var move = MoveScope.Begin(MoveReason.PickedUp);

        var store = () => _player.StoreAsync(item, allOrNothing: true);

        await store.Should().ThrowAsync<DeadLetterException>();
        (a.Count, item.Count).Should().Be(((byte)190, (byte)30));
        _player.Inventory.Items.Should().ContainSingle().Which.Should().BeSameAs(a);
        await StopFailingAsync();
        (await DbCountsAsync()).Should().Equal(190);
    }

    // ---- the review of the stacks (security): a stack above the maximum, the slot held first, one rule when the write fails

    [Theory]
    [InlineData(201, 30, 0, 0)]   // a target above the maximum has no room: it must not wrap to a big one
    [InlineData(255, 30, 0, 0)]
    [InlineData(255, 255, 0, 0)]
    [InlineData(200, 10, 0, 0)]   // exactly full
    [InlineData(100, 201, 100, 101)] // a source above the maximum fills what the target has room for
    [InlineData(100, 255, 100, 155)]
    [InlineData(199, 255, 1, 254)]
    public async Task Join_WithStacksAboveTheMaximum_NeverWrapsTheRoom(int target, int source, int moved, int left)
    {
        var from = await StackOfAsync((byte)source);
        var to = await StackOfAsync((byte)target);

        var joined = await _player.JoinStacksAsync(from, to, 0);

        joined.Should().Be(moved > 0);
        (to.Count, from.Count).Should().Be(((byte)(target + moved), (byte)(moved > 0 ? left : source)));
        (await DbCountsAsync()).Should().BeEquivalentTo(moved > 0 ? new[] { target + moved, left } : new[] { source, target });
    }

    [Theory]
    [InlineData(201)]
    [InlineData(255)]
    public async Task NewItem_NextToAStackAboveTheMaximum_GoesToAFreeSlot(int existing)
    {
        var big = await StackOfAsync((byte)existing);
        var item = new ItemInstance { ItemId = STACK, Count = 10 };
        using var move = MoveScope.Begin(MoveReason.PickedUp);

        var stored = await _player.StoreAsync(item, allOrNothing: true);

        (stored.Stored, stored.Placed, big.Count).Should().Be(((byte)10, true, (byte)existing));
    }

    /// <summary>The hold the cache step of an item row: the write of the stack waits there until released</summary>
    private TaskCompletionSource HoldItemCacheSets()
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
#pragma warning disable VSTHRD003 // the task of this test, to hold the cache step
        _serverCache.HoldSet = key => key.StartsWith("item:", StringComparison.Ordinal) ? release.Task : Task.CompletedTask;
#pragma warning restore VSTHRD003
        return release;
    }

    [Fact]
    public async Task Split_TheSlotIsTakenBeforeTheRows_AnotherPacketCannotTakeItDuringTheAwait()
    {
        var a = await StackOfAsync(20);
        await Queue.FlushAsync();
        var release = HoldItemCacheSets();
        using var limit = new CancellationTokenSource(WaitLimit);

        var split = _player.SplitStackAsync(a, 30, 8);
        while (_player.Inventory.GetItem(30) is null) await Task.Delay(5, limit.Token);
        var other = new ItemInstance { ItemId = STACK_B, Count = 3 };
        var taken = await _player.Inventory.PlaceItemAsync(other, 30); // another packet wants the same slot: the cache hold is not for it
        release.SetResult();
        (await split).Should().BeTrue();

        taken.Should().BeFalse("the slot was held from the start");
        (await DbCountsAsync()).Should().Equal(12, 8);
        CountsOf(_player).Should().Equal(12, 8);
    }

    [Fact]
    public async Task Join_FailingInMemoryBeforeTheCommit_WritesNothing()
    {
        var a = await StackOfAsync(30);
        var b = await StackOfAsync(50);
        await Queue.FlushAsync();
        _serverCache.FailDel = key => key.StartsWith("item:", StringComparison.Ordinal); // the source's cache entry, after its row

        try
        {
            await _player.JoinStacksAsync(a, b, 0);
        }
        catch (Exception)
        {
            // whatever the cache does after the commit does not undo it; what matters is below
        }

        _serverCache.FailDel = null;
        (await DbCountsAsync()).Sum().Should().Be(80, "the database never has more or less than the bag had");
        CountsOf(_player).Sum().Should().Be(80);
    }

    [Fact]
    public async Task ACommitUnit_LeftWithoutACommit_WritesNone_AndAWriteUnitStillQueuesAtDispose()
    {
        await StackOfAsync(1); // makes the player's rows exist
        await Queue.FlushAsync();
        var dropped = new ItemInstance { ItemId = STACK, Count = 7, Id = Guid.NewGuid(), PlayerId = PLAYER_ID, Position = 40 };
        var queued = new ItemInstance { ItemId = STACK, Count = 8, Id = Guid.NewGuid(), PlayerId = PLAYER_ID, Position = 41 };
        using var move = MoveScope.Begin(MoveReason.PickedUp);

        using (Queue.BeginCommitUnit()) Queue.SaveItem(dropped, null);
        using (Queue.BeginUnit()) Queue.SaveItem(queued, null);
        await Queue.FlushAsync();

        (await _db.Items.AsNoTracking().AnyAsync(i => i.Id == dropped.Id, TestContext.Current.CancellationToken)).Should().BeFalse();
        (await _db.Items.AsNoTracking().AnyAsync(i => i.Id == queued.Id, TestContext.Current.CancellationToken)).Should().BeTrue();
    }

    [Fact]
    public async Task Pickup_FullyJoined_TheLineNamesTheItemItCameFrom()
    {
        var stack = await StackOfAsync(50);
        _player.Map = NewMap();
        await ClearLogAsync();
        var item = new ItemInstance { ItemId = STACK, Count = 20 };

        await _player.PickupAsync(Ground(item, 0));

        var (lines, _) = await LogAsync();
        var line = lines.Should().ContainSingle().Subject;
        (line.ItemId, line.RelatedItemId).Should().Be((stack.Id, (Guid?)item.Id));
        item.Id.Should().NotBe(Guid.Empty);
    }

    [Fact]
    public async Task ShopBuy_ThatDoesNotFit_ChargesNothing_AndTheStackKeepsItsCount()
    {
        StackProtos();
        var (shop, _) = OpenShopAtNpc();
        shop.AddItem(STACK, 30, 100);
        _player.SetPoint(EPoint.GOLD, 1000);
        for (var i = 1; i < _player.Inventory.Size; i++) await StackOfAsync(200);
        var last = await StackOfAsync(190);

        await shop.BuyAsync(_player, 1, 1);

        _player.GetPoint(EPoint.GOLD).Should().Be(1000u);
        last.Count.Should().Be(190);
        (await DbCountsAsync()).Should().NotContain(200 + 20);
    }

    [Fact]
    public async Task ShopBuy_TheFreeSlotIsHeldFromTheStart_AnotherPacketCannotTakeItWhileTheRowsAreSaved()
    {
        StackProtos();
        var (shop, _) = OpenShopAtNpc();
        shop.AddItem(STACK, 30, 100);
        _player.SetPoint(EPoint.GOLD, 1000);
        for (var i = 2; i < _player.Inventory.Size; i++) await StackOfAsync(200);
        var last = await StackOfAsync(190); // one slot is free, and 10 of room in `last`
        await Queue.FlushAsync();
        var release = HoldItemCacheSets();
        using var limit = new CancellationTokenSource(WaitLimit);

        var buy = shop.BuyAsync(_player, 1, 1);
        while (_player.Inventory.Items.Count < _player.Inventory.Size) await Task.Delay(5, limit.Token); // the slot is taken
        var other = new ItemInstance { ItemId = STACK_B, Count = 3 };
        var taken = await _player.Inventory.PlaceItemAsync(other);
        release.SetResult();
        await buy;

        taken.Should().BeFalse();
        _player.GetPoint(EPoint.GOLD).Should().Be(900u, "bought whole, charged once");
        (last.Count, _player.Inventory.Items.Sum(i => i.ItemId == STACK ? (long)i.Count : 0)).Should().Be(((byte)200, 200L * (_player.Inventory.Size - 2) + 200 + 20));
    }

    [Fact]
    public async Task Store_WhenOnlyTheCacheStepOfThePlacementThrows_MemoryEqualsTheDatabase()
    {
        var a = await StackOfAsync(190);
        await Queue.FlushAsync();
        _serverCache.FailDel = key => key.StartsWith("item:", StringComparison.Ordinal);
        var item = new ItemInstance { ItemId = STACK, Count = 30 };
        using var move = MoveScope.Begin(MoveReason.PickedUp);

        var store = () => _player.StoreAsync(item, allOrNothing: true);

        await store.Should().ThrowAsync<InvalidOperationException>();
        _serverCache.FailDel = null;
        (a.Count, item.Count).Should().Be(((byte)190, (byte)30));
        _player.Inventory.Items.Should().ContainSingle().Which.Should().BeSameAs(a, "the item is not in the bag with no row behind it");
        (await DbCountsAsync()).Should().Equal(190);
    }

    [Fact]
    public async Task Split_WhenOnlyTheCacheStepOfThePlacementThrows_TheUnitsExistOnce_AndMemoryEqualsTheDatabase()
    {
        var a = await StackOfAsync(20);
        await Queue.FlushAsync();
        _serverCache.FailDel = key => key.StartsWith("item:", StringComparison.Ordinal);

        var split = () => _player.SplitStackAsync(a, 30, 8);

        await split.Should().ThrowAsync<InvalidOperationException>();
        _serverCache.FailDel = null;
        a.Count.Should().Be(20);
        _player.Inventory.GetItem(30).Should().BeNull();
        CountsOf(_player).Should().Equal(20);
        (await DbCountsAsync()).Should().Equal(20);
    }

    // ---- property: the total of an item never changes by moving

    private abstract record StackOp;
    private sealed record SMove(int Item, int To, byte Count) : StackOp;
    private sealed record SStore(byte Count) : StackOp;

    private static Gen<StackOp> StackOps => Gen.Frequency<StackOp>(
        (6, Gen.Select(Gen.Int[0, 5], Gen.Int[0, 12], Gen.Byte[0, 120], (i, t, c) => (StackOp)new SMove(i, t, c))),
        (2, Gen.Byte[1, 200].Select(c => (StackOp)new SStore(c))));

    [Fact]
    public Task RandomMoves_NeverChangeTheTotalOfAnItem_AndTheDatabaseIsTheMemory() =>
        StackOps.Array[1, 25].SampleAsync(RunStackOpsAsync, writeLine: TestContext.Current.TestOutputHelper!.WriteLine,
            iter: 60, threads: 1, print: ops => string.Join(" ", ops.Select(x => x.ToString())));

    private async Task RunStackOpsAsync(StackOp[] ops)
    {
        await StopFailingAsync();
        await Queue.FlushAsync();
        Queue.ForgetDeadLetter(PLAYER_ID, long.MaxValue);
        await _db.Items.ExecuteDeleteAsync(TestContext.Current.CancellationToken);
        StackProtos();
        var connection = Substitute.For<IGameConnection>();
        connection.Server.Clock.Returns(_clock);
        using var player = ActivatorUtilities.CreateInstance<PlayerEntity>(_services,
            new PlayerData { Id = PLAYER_ID, Name = "Dropper", Empire = EEmpire.CHUNJO }, connection);
        connection.Player.Returns(player);
        var expected = 0;
        await _db.ItemMovements.ExecuteDeleteAsync(TestContext.Current.CancellationToken);
        foreach (var c in new byte[] { 120, 80, 200, 5 })
        {
            using (MoveScope.Begin(MoveReason.PickedUp))
            {
                (await player.Inventory.PlaceItemAsync(new ItemInstance { ItemId = STACK, Count = c })).Should().BeTrue();
            }

            expected += c;
        }

        foreach (var op in ops)
        {
            switch (op)
            {
                case SMove m:
                    var item = player.Inventory.Items.OrderBy(i => i.Position).ElementAtOrDefault(m.Item % Math.Max(1, player.Inventory.Items.Count));
                    if (item is not null) await MoveStackAsync(player, item, (ushort)m.To, m.Count);
                    break;
                case SStore s:
                    using (MoveScope.Begin(MoveReason.PickedUp))
                    {
                        expected += (await player.StoreAsync(new ItemInstance { ItemId = STACK, Count = s.Count }, allOrNothing: false)).Stored;
                    }

                    break;
            }
        }

        await Queue.FlushAsync();
        var inBag = player.Inventory.Items.ToList();
        inBag.Sum(i => i.Count).Should().Be(expected, "moving never changes the total");
        inBag.Should().OnlyContain(i => i.Count >= 1 && i.Count <= Inventory.MaxStack);
        inBag.Select(i => i.Position).Should().OnlyHaveUniqueItems();
        var rows = await _db.Items.AsNoTracking().ToArrayAsync(TestContext.Current.CancellationToken);
        rows.Select(r => (r.Id, r.Count, r.Position)).Should()
            .BeEquivalentTo(inBag.Select(x => (x.Id, x.Count, (uint)x.Position)), "the database is the memory");

        // the log rebuilds the sums: by item id, what came in less what went out is what the row holds (0: no row)
        var log = await _db.ItemMovements.AsNoTracking().ToArrayAsync(TestContext.Current.CancellationToken);
        log.Should().OnlyContain(l => l.Reason != (short)MoveReason.Unspecified);
        var byId = log.GroupBy(l => l.ItemId).ToDictionary(g => g.Key,
            g => g.Sum(l => l.ToPlayerId is null ? -l.Count : l.Count));
        foreach (var row in rows) byId.GetValueOrDefault(row.Id).Should().Be(row.Count, "the log of {0} adds up to its row", row.Id);
        byId.Where(kv => rows.All(r => r.Id != kv.Key)).Should().OnlyContain(kv => kv.Value == 0, "a stack that is gone nets to nothing");
        log.Sum(l => l.ToPlayerId is null ? -l.Count : l.Count).Should().Be(expected);
    }
}
