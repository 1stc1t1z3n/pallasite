using System.Collections.Immutable;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.World;
using Pallasite.Game.Drops;
using Pallasite.Game.Persistence;
using Pallasite.Game.World.Entities;
using Xunit;

namespace Game.Tests;

/// <summary>Opening a box (S2-68) with a real queue: one unit for the box that goes and what comes, the log, the refusals</summary>
public partial class ItemDropPersistenceTests
{
    private const uint BOX = 27050, PRIZE = 27051, BIG_PRIZE = 27052, KEY = 27053;

    private void BoxProtos()
    {
        _itemManager.GetItem(BOX).Returns(new ItemData { Id = BOX, Size = 1, Flags = 1 << 2 });
        _itemManager.GetItem(PRIZE).Returns(new ItemData { Id = PRIZE, Size = 1, Flags = 1 << 2, TranslatedName = "Prize" });
        _itemManager.GetItem(BIG_PRIZE).Returns(new ItemData { Id = BIG_PRIZE, Size = 3, TranslatedName = "Big" });
    }

    private static BoxGroup Group(BoxRule rule, params BoxEntry[] entries) => new(BOX, rule, [.. entries]);

    private async Task<ItemInstance> BoxAsync(byte count = 1)
    {
        BoxProtos();
        var box = new ItemInstance { ItemId = BOX, Count = count };
        (await _player.Inventory.PlaceItemAsync(box)).Should().BeTrue();
        await Queue.FlushAsync();
        return box;
    }

    [Fact]
    public async Task Box_GivesItemYangAndExperience_InOneUnit_AndTheLogSaysAllOfItInOneOperation()
    {
        _player.Map = Substitute.For<IMap>();
        _services.GetRequiredService<IExperienceManager>().GetNeededExperience(Arg.Any<byte>()).Returns(1_000_000u);
        var box = await BoxAsync();
        var gold = _player.Player.Gold;
        var experience = _player.Player.Experience;
        await ClearLogAsync();
        var group = Group(BoxRule.Pct, new BoxEntry(BoxKind.Item, PRIZE, 7, 100), new BoxEntry(BoxKind.Yang, 0, 500, 100), new BoxEntry(BoxKind.Experience, 0, 300, 100));

        var result = await _player.OpenBoxAsync(box, group);

        result.Should().Be(PlayerEntity.BoxResult.Opened);
        _player.Inventory.Items.Should().ContainSingle().Which.Should().Match<ItemInstance>(i => i.ItemId == PRIZE && i.Count == 7);
        (_player.Player.Gold, _player.Player.Experience).Should().Be((gold + 500, experience + 300));
        await Queue.FlushAsync();
        (await _db.Items.AsNoTracking().Where(i => i.PlayerId == PLAYER_ID).Select(i => new { i.ItemId, i.Count }).ToArrayAsync(TestContext.Current.CancellationToken))
            .Should().ContainSingle().Which.Should().Be(new { ItemId = PRIZE, Count = (byte)7 });
        (await DbGoldAsync()).Should().Be(gold + 500);
        var (lines, yang) = await LogAsync();
        lines.Should().OnlyContain(l => l.Reason == R(MoveReason.BoxOpened));
        lines.Select(l => (l.FromPlayerId, l.ToPlayerId, l.Count)).Should().BeEquivalentTo(
            [((uint?)PLAYER_ID, (uint?)null, 1), ((uint?)null, (uint?)PLAYER_ID, 7)]);
        lines.Select(l => l.OperationId).Distinct().Should().ContainSingle();
        yang.Should().OnlyContain(y => y.Reason == R(MoveReason.BoxOpened));
    }

    [Fact]
    public async Task Box_OfAStack_UsesOneOfIt()
    {
        var box = await BoxAsync(3);

        await _player.OpenBoxAsync(box, Group(BoxRule.Special, new BoxEntry(BoxKind.Item, PRIZE, 1, 1)));

        box.Count.Should().Be(2);
        CountsOf(_player, BOX).Should().Equal(2);
        (await DbCountsAsync(BOX)).Should().Equal(2);
        (await DbCountsAsync(PRIZE)).Should().Equal(1);
    }

    [Fact]
    public async Task Box_RefusedByTheDatabase_KeepsTheBox_AndGivesNothing()
    {
        _player.Map = Substitute.For<IMap>();
        var box = await BoxAsync(2);
        var gold = _player.Player.Gold;
        var dbGold = await DbGoldAsync();
        await FailOnAsync("INSERT Items");
        var group = Group(BoxRule.Pct, new BoxEntry(BoxKind.Item, PRIZE, 7, 100), new BoxEntry(BoxKind.Yang, 0, 500, 100));

        var open = () => _player.OpenBoxAsync(box, group);

        await open.Should().ThrowAsync<DeadLetterException>();
        box.Count.Should().Be(2);
        _player.Inventory.Items.Should().ContainSingle().Which.Should().BeSameAs(box);
        _player.Player.Gold.Should().Be(gold);
        _player.IsHeld(box).Should().BeFalse();
        _player.RewardPending.Should().BeFalse();
        await StopFailingAsync();
        (await DbCountsAsync(BOX)).Should().Equal(2);
        (await DbCountsAsync(PRIZE)).Should().BeEmpty();
        (await DbGoldAsync()).Should().Be(dbGold);
    }

    [Fact]
    public async Task Box_WithNoRoomForTheBiggestResult_IsRefusedBeforeTheRoll_EveryTime()
    {
        var box = await BoxAsync();
        // every cell but the one of the box taken: the biggest prize (3 cells) cannot fit, and a small one could
        var filler = new ItemInstance { ItemId = VNUM, Count = 1 };
        while (_player.Bag.TryPlaceFirstFree(filler)) filler = new ItemInstance { ItemId = VNUM, Count = 1 };
        var group = Group(BoxRule.Special, new BoxEntry(BoxKind.Item, PRIZE, 1, 99), new BoxEntry(BoxKind.Item, BIG_PRIZE, 1, 1));
        var before = _player.Inventory.Items.Count;

        for (var i = 0; i < 100; i++)
        {
            (await _player.OpenBoxAsync(box, group)).Should().Be(PlayerEntity.BoxResult.NoSpace);
        }

        box.Count.Should().Be(1);
        _player.Inventory.Items.Should().HaveCount(before);
        (await DbCountsAsync(BOX)).Should().Equal(1);
    }

    [Fact]
    public async Task Box_ThatCouldTakeYangOverTheLimit_IsRefused()
    {
        var box = await BoxAsync();
        _player.Player.Gold = 1_999_999_900;

        var result = await _player.OpenBoxAsync(box, Group(BoxRule.Special, new BoxEntry(BoxKind.Yang, 0, 500, 1), new BoxEntry(BoxKind.Item, PRIZE, 1, 99)));

        result.Should().Be(PlayerEntity.BoxResult.TooMuchYang);
        box.Count.Should().Be(1);
        _player.Player.Gold.Should().Be(1_999_999_900u);
    }

    private async Task<ItemInstance> KeyAsync(byte count)
    {
        _itemManager.GetItem(KEY).Returns(new ItemData { Id = KEY, Size = 1, Flags = 1 << 2 });
        var key = new ItemInstance { ItemId = KEY, Count = count };
        (await _player.Inventory.PlaceItemAsync(key)).Should().BeTrue();
        await Queue.FlushAsync();
        return key;
    }

    [Fact]
    public async Task Chest_AskedAgainWhileBeingWritten_IsRefused_AndOneOfEachGoes()
    {
        var (box, key) = (await BoxAsync(2), await KeyAsync(2));
        var group = Group(BoxRule.Special, new BoxEntry(BoxKind.Item, PRIZE, 1, 1));

        var first = _player.OpenBoxAsync(box, group, key);
        var again = await _player.OpenBoxAsync(box, group, key);

        again.Should().Be(PlayerEntity.BoxResult.Unavailable);
        (await first).Should().Be(PlayerEntity.BoxResult.Opened);
        (await DbCountsAsync(BOX)).Should().Equal(1);
        (await DbCountsAsync(KEY)).Should().Equal(1);
        (await DbCountsAsync(PRIZE)).Should().Equal(1);
    }

    [Fact]
    public async Task Chest_RefusedByTheDatabase_KeepsTheChestAndTheKey()
    {
        _player.Map = Substitute.For<IMap>();
        var (box, key) = (await BoxAsync(2), await KeyAsync(2));
        await FailOnAsync("INSERT Items");

        var open = () => _player.OpenBoxAsync(box, Group(BoxRule.Special, new BoxEntry(BoxKind.Item, PRIZE, 1, 1)), key);

        await open.Should().ThrowAsync<DeadLetterException>();
        (box.Count, key.Count).Should().Be(((byte)2, (byte)2));
        _player.IsHeld(key).Should().BeFalse();
        await StopFailingAsync();
        (await DbCountsAsync(BOX)).Should().Equal(2);
        (await DbCountsAsync(KEY)).Should().Equal(2);
    }

    [Fact]
    public async Task Chest_AndKey_AreNotStoredWhileTheWriteWaits()
    {
        StorageScene();
        var (box, key) = (await BoxAsync(2), await KeyAsync(2));
        await OpenStorageAsync();
        var hold = HoldWrites("INSERT", "Items"); // the prize

        var open = _player.OpenBoxAsync(box, Group(BoxRule.Special, new BoxEntry(BoxKind.Item, PRIZE, 1, 1)), key);
        await ReachedAsync(hold);
        await CheckinAsync(box, 0);
        await CheckinAsync(key, 5);
        hold.Gate.Set();

        (await open).Should().Be(PlayerEntity.BoxResult.Opened);
        await Queue.FlushAsync();
        (await StoredAsync()).Should().BeEmpty();
        (await DbCountsAsync(BOX)).Should().Equal(1);
        (await DbCountsAsync(KEY)).Should().Equal(1);
        (await DbCountsAsync(PRIZE)).Should().Equal(1);
    }

    [Fact]
    public async Task Box_HeldOrNotInTheBag_IsNotOpened()
    {
        var box = await BoxAsync();
        _player.Bag.Mark(box);

        var held = await _player.OpenBoxAsync(box, Group(BoxRule.Special, new BoxEntry(BoxKind.Item, PRIZE, 1, 1)));
        _player.Bag.Unmark(box);

        held.Should().Be(PlayerEntity.BoxResult.Unavailable);
        _player.Inventory.Items.Should().ContainSingle();
    }

    [Fact]
    public async Task Box_WhoseRollWouldFit_ButNotTheWorstCase_ConsumesNothing_WritesNothing()
    {
        var box = await BoxAsync();
        // one free cell besides the box's: a small prize fits, the big one (3 cells) does not
        var filler = new ItemInstance { ItemId = VNUM, Count = 1 };
        while (_player.Bag.TryPlaceFirstFree(filler)) filler = new ItemInstance { ItemId = VNUM, Count = 1 };
        _player.Bag.RemoveItem(_player.Inventory.Items.Last(i => i.ItemId == VNUM)); // one cell free
        _player.Bag.HasFreeSlotFor(new ItemInstance { ItemId = PRIZE, Count = 1 }).Should().BeTrue();
        var group = Group(BoxRule.Special, new BoxEntry(BoxKind.Item, PRIZE, 1, 999), new BoxEntry(BoxKind.Item, BIG_PRIZE, 1, 1));
        var gold = _player.Player.Gold;
        var items = _player.Inventory.Items.Count;
        await Queue.FlushAsync();
        var rows = await _db.Items.AsNoTracking().CountAsync(TestContext.Current.CancellationToken);

        for (var i = 0; i < 50; i++) (await _player.OpenBoxAsync(box, group)).Should().Be(PlayerEntity.BoxResult.NoSpace);

        box.Count.Should().Be(1);
        (_player.Inventory.Items.Count, _player.Player.Gold).Should().Be((items, gold));
        _player.IsHeld(box).Should().BeFalse();
        _player.RewardPending.Should().BeFalse();
        await Queue.FlushAsync();
        (await _db.Items.AsNoTracking().CountAsync(TestContext.Current.CancellationToken)).Should().Be(rows, "nothing was written");
        (await DbCountsAsync(BOX)).Should().Equal(1);
    }

    [Theory]
    [InlineData(false)] // yang spent while the box is written
    [InlineData(true)] // yang gained while the box is written
    public async Task Box_RefusedAfterTheYangOfThePlayerChanged_TakesBackOnlyItsOwnYangAsync(bool gains)
    {
        _player.Map = NewMap();
        _player.SetPoint(Pallasite.API.Game.Types.Entities.EPoint.GOLD, 1_000);
        var box = await BoxAsync();
        await Queue.FlushAsync();
        var hold = HoldWrites("INSERT", "Items", fail: true);
        var group = Group(BoxRule.Pct, new BoxEntry(BoxKind.Item, PRIZE, 1, 100), new BoxEntry(BoxKind.Yang, 0, 500, 100));

        // in the game every continuation of a player runs on the tick, one at a time; here they would run on the pool and the two takings back
        // would race on the same number: they are run one at a time, as the tick does
        var tick = new SerialContext();
        var before = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(tick);
        Task open, other;
        try
        {
            open = _player.OpenBoxAsync(box, group);
            await ReachedAsync(hold);
            _player.Player.Gold.Should().Be(1_500u, "the yang of the box is in memory while it is written");
            // its own write waits behind the box's, and is refused with it: each takes back only what it did
            other = gains ? _player.PickupAsync(Ground(new ItemInstance { ItemId = 1 }, 300)) : _player.DropGoldAsync(200);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(before);
        }

        await Task.Delay(100, TestContext.Current.CancellationToken);
        hold.Gate.Set();
#pragma warning disable VSTHRD003 // the tasks of this test, started above
        await ((Func<Task>)(() => open)).Should().ThrowAsync<DeadLetterException>();
        await ((Func<Task>)(() => other)).Should().ThrowAsync<DeadLetterException>();
#pragma warning restore VSTHRD003
        await StopFailingAsync();

        await Queue.FlushAsync();
        _player.Player.Gold.Should().Be(1_000u, "both were refused: nothing of either is left, nothing is given back twice or lost");
        (await DbGoldAsync()).Should().Be(_player.Player.Gold, "memory is what the database has: the property that matters");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Box_WhoseOnlyPrizeIsTheBoxItself_NeverJoinsItsOwnStack_AcceptedOrRefusedAsync(bool refused)
    {
        _player.Map = Substitute.For<IMap>();
        var box = await BoxAsync(2);
        var group = Group(BoxRule.Special, new BoxEntry(BoxKind.Item, BOX, 1, 1));
        if (refused) await FailOnAsync("INSERT Items");

        var open = () => _player.OpenBoxAsync(box, group);

        if (refused)
        {
            await open.Should().ThrowAsync<DeadLetterException>();
            box.Count.Should().Be(2, "what a refusal puts back is the count from before, not one with the prize in it");
            _player.Inventory.Items.Should().ContainSingle().Which.Should().BeSameAs(box);
            await StopFailingAsync();
        }
        else
        {
            (await open()).Should().Be(PlayerEntity.BoxResult.Opened);
            box.Count.Should().Be(1, "one was used up; the prize took a cell of its own");
            _player.Inventory.Items.Where(i => i.ItemId == BOX).Select(i => (int)i.Count).Should().BeEquivalentTo([1, 1]);
        }

        _player.IsHeld(box).Should().BeFalse();
        _player.RewardPending.Should().BeFalse();
    }

    [Fact]
    public async Task Box_WhoseOnlyRoomIsItsOwnStack_IsRefusedBeforeTheRoll_AndCanBeTriedAgainAsync()
    {
        _player.Map = Substitute.For<IMap>();
        var box = await BoxAsync(2);
        var filler = 0;
        _itemManager.GetItem(27053u).Returns(new ItemData { Id = 27053, Size = 1 }); // a plain piece that does not stack
        while (await _player.Inventory.PlaceItemAsync(new ItemInstance { ItemId = 27053, Count = 1 })) filler++;
        filler.Should().BeGreaterThan(0);
        var group = Group(BoxRule.Special, new BoxEntry(BoxKind.Item, BOX, 1, 1));
        var items = _player.Inventory.Items.Count;

        for (var i = 0; i < 20; i++) (await _player.OpenBoxAsync(box, group)).Should().Be(PlayerEntity.BoxResult.NoSpace);

        box.Count.Should().Be(2);
        _player.Inventory.Items.Count.Should().Be(items);
        _player.IsHeld(box).Should().BeFalse();
        _player.RewardPending.Should().BeFalse();
    }
}
