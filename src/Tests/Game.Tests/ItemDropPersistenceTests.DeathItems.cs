#pragma warning disable VSTHRD003 // the flows of these tests are started by them
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.Types.Monsters;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Game.World;
using Core.Persistence;
using Pallasite.Game;
using Pallasite.Game.World;
using Pallasite.Game.World.Entities;
using Pallasite.Tests;
using Xunit;

namespace Game.Tests;

/// <summary>The items lost at death with a negative rank (CG-04), with a real queue: the database first, then the ground, and never twice</summary>
public partial class ItemDropPersistenceTests
{
    private const uint QUEST_ITEM = 50901, NO_PK_DROP = 50902, NO_DROP = 50903, NO_GIVE = 50904;

    /// <summary>A character of level 60 and of the worst rank, on a real map; every roll is won and takes as many as it may</summary>
    private Map Outlaw()
    {
        foreach (var (id, flags) in new[] { (NO_PK_DROP, EAntiFlags.PK_DROP), (NO_DROP, EAntiFlags.DROP), (NO_GIVE, EAntiFlags.GIVE) })
        {
            _itemManager.GetItem(id).Returns(new ItemData { Id = id, Name = "Kept", Size = 1, AntiFlags = (uint)flags });
        }

        _itemManager.GetItem(QUEST_ITEM).Returns(new ItemData { Id = QUEST_ITEM, Name = "Letter", Size = 1, Type = (byte)EItemType.QUEST });
        _itemManager.GetItem(VNUM).Returns(new ItemData { Id = VNUM, Name = "Pebble", Size = 1 });
        var map = NewMap();
        _player.Map = map;
        (_player.PositionX, _player.PositionY) = (500, 500);
        map.SpawnEntity(_player);
        Tick(map, TimeSpan.Zero);
        _player.Player.Level = 60;
        _player.Player.Alignment = -200_000;
        _player.RollInclusive = (min, max) => max == 10_000 ? 1 : min < 0 ? 0 : max;
        return map;
    }

    private void DieByAMonster()
    {
        _player.Damage(Substitute.For<IEntity>(), EDamageType.NORMAL, 1_000_000);
        _player.Dead.Should().BeTrue();
    }

    private async Task<GroundItem[]> FallenAsync(Map map)
    {
        await WithinAsync(_player.DeathItemsInFlight, "the write of the lost items");
        Tick(map, TimeSpan.Zero);
        return GroundItems(map);
    }

    private async Task<ItemInstance> WearWeaponAsync()
    {
        var worn = await HoldAsync(_player, WEAPON_A);
        _player.Inventory.RemoveItem(worn);
        await _player.SetItemAsync(worn, WindowType.INVENTORY, (ushort)(_player.Inventory.Size + (ushort)EquipmentSlot.WEAPON));
        _player.Inventory.EquipmentWindow.GetItem(EquipmentSlot.WEAPON).Should().BeSameAs(worn);
        return worn;
    }

    private async Task<Guid[]> LoginAgainAsync()
    {
        await Queue.FlushAsync();
        using var again = ActivatorUtilities.CreateInstance<PlayerEntity>(_services,
            new PlayerData { Id = PLAYER_ID, Name = "Dropper", Empire = EEmpire.CHUNJO }, Substitute.For<IGameConnection>());
        await again.LoadAsync();
        return [.. again.Inventory.Items.Select(x => x.Id).Concat(Enum.GetValues<EquipmentSlot>().Select(s => again.Inventory.EquipmentWindow.GetItem(s)?.Id ?? Guid.Empty)).Where(x => x != Guid.Empty).Distinct()];
    }

    [Theory]
    [MemberData(nameof(TestDatabases.All), MemberType = typeof(TestDatabases))]
    public async Task DeathItems_BagAndWorn_LeaveInOneOperation_ThenLieOnTheGround_AnyonesAndNamed(DatabaseProvider provider)
    {
        _ = provider;
        var map = Outlaw();
        var stack = await GiveStackAsync(7);
        var other = await HoldAsync(_player, VNUM);
        var worn = await WearWeaponAsync();
        await ClearLogAsync();

        DieByAMonster();

        _player.Inventory.Items.Should().BeEmpty("they leave in the step of the death");
        _player.Inventory.EquipmentWindow.GetItem(EquipmentSlot.WEAPON).Should().BeNull();
        var fallen = await FallenAsync(map);
        fallen.Select(g => g.Item.Id).Should().BeEquivalentTo([stack.Id, other.Id, worn.Id]);
        fallen.Should().OnlyContain(g => g.OwnerName == null);
        fallen.Single(g => g.Item.Id == stack.Id).Item.Count.Should().Be(7, "a stack falls whole");
        (await _db.Items.AsNoTracking().CountAsync(x => x.PlayerId == PLAYER_ID, TestContext.Current.CancellationToken)).Should().Be(0);
        var log = (await LogAsync()).Items;
        log.Should().HaveCount(3).And.OnlyContain(x => x.Reason == (short)MoveReason.DroppedAtDeath);
        ChatsOf(_connection).Should().Contain(m => m.Contains("Pebble x7", StringComparison.Ordinal));
    }

    [Fact]
    public async Task DeathItems_NothingLiesOnTheGround_BeforeTheDatabaseHasTheDeletes()
    {
        var map = Outlaw();
        await GiveStackAsync(1);
        await Queue.FlushAsync();
        var release = new TaskCompletionSource();
        var reached = new TaskCompletionSource();
        _commits.After = () =>
        {
            reached.TrySetResult();
            return release.Task;
        };

        DieByAMonster();
        await WithinAsync(reached.Task, "the commit");
        Tick(map, TimeSpan.Zero);
        GroundItems(map).Should().BeEmpty();
        release.SetResult();

        (await FallenAsync(map)).Should().ContainSingle();
    }

    [Fact]
    public async Task DeathItems_TheDatabaseRefuses_NothingOnTheGround_TheSessionEnds_AndTheLoginHasAll()
    {
        var map = Outlaw();
        var stack = await GiveStackAsync(3);
        var worn = await WearWeaponAsync();
        await Queue.FlushAsync();
        await FailOnAsync(FAIL_DELETE);

        DieByAMonster();

        (await FallenAsync(map)).Should().BeEmpty();
        _connection.Received().Close(Arg.Any<bool>());
        await StopFailingAsync();
        await _player.OnDespawnAsync();
        (await LoginAgainAsync()).Should().BeEquivalentTo([stack.Id, worn.Id]);
    }

    /// <summary>The commit lands and its answer is lost: nobody knows here, so the item is not put on the ground, where it could be there twice</summary>
    [Fact]
    public async Task DeathItems_TheOutcomeIsUnknown_NothingOnTheGround_AndTheSessionEnds()
    {
        var map = Outlaw();
        await GiveStackAsync(3);
        await Queue.FlushAsync();
        LoseTheNextCommit();

        DieByAMonster();

        (await FallenAsync(map)).Should().BeEmpty();
        _player.Inventory.Items.Should().BeEmpty("nothing is given back either");
        ClosesOf(_connection).Should().BeGreaterThan(1, "one is of the character selected elsewhere (how the test makes the outcome unknown), the rest are the loss ending the session");
        (await RowsAsync()).Should().BeEmpty("the commit had landed: the next login has what the database has");
    }

    /// <summary>The logout save right after the death neither brings a lost item back nor keeps it off the ground</summary>
    [Fact]
    public async Task DeathItems_TheConnectionIsLostAtTheDeath_FallOnce_AndDoNotComeBack()
    {
        var map = Outlaw();
        var stack = await GiveStackAsync(3);
        var ring = await HoldAsync(_player, RING_A); // the logout writes the time left of a worn one
        _player.Inventory.RemoveItem(ring);
        await _player.SetItemAsync(ring, WindowType.INVENTORY, (ushort)(_player.Inventory.Size + (ushort)EquipmentSlot.UNIQUE1));
        await Queue.FlushAsync();

        DieByAMonster();
        await _player.OnDespawnAsync();

        (await FallenAsync(map)).Select(g => g.Item.Id).Should().BeEquivalentTo([stack.Id, ring.Id]);
        (await LoginAgainAsync()).Should().BeEmpty();
    }

    /// <summary>The blow came from a flow with a unit of its own, which is then dropped: the loss is written all the same</summary>
    [Fact]
    public async Task DeathItems_InsideTheUnitOfAnotherFlow_AreWrittenByTheirOwn()
    {
        var map = Outlaw();
        await GiveStackAsync(1);
        await Queue.FlushAsync();

        using (_player.BeginCommitUnit()) DieByAMonster(); // left without a commit

        (await FallenAsync(map)).Should().ContainSingle();
        (await RowsAsync()).Should().BeEmpty();
    }

    [Theory]
    [InlineData(QUEST_ITEM)]
    [InlineData(NO_PK_DROP)]
    [InlineData(NO_DROP)]
    [InlineData(NO_GIVE)]
    [InlineData(VNUM)] // bound, below
    public async Task DeathItems_WhatMayNotFall_StaysInTheBag(uint vnum)
    {
        var map = Outlaw();
        var kept = new ItemInstance { ItemId = vnum, Count = 1, Bound = vnum == VNUM };
        (await _player.Inventory.PlaceItemAsync(kept)).Should().BeTrue();
        var lost = await HoldAsync(_player, FILLER);

        DieByAMonster();

        (await FallenAsync(map)).Should().ContainSingle().Which.Item.Id.Should().Be(lost.Id);
        _player.Inventory.Items.Should().ContainSingle().Which.Should().BeSameAs(kept);
    }

    /// <summary>The death closes the trade first, so what lay in it falls as the rest does; an item with a write not answered stays</summary>
    [Fact]
    public async Task DeathItems_WhatLayInATradeFalls_AndWhatAWriteHoldsStays()
    {
        await GetReadyToTradeAsync();
        var offered = await HoldAsync(_player, VNUM);
        var busy = await HoldAsync(_player, VNUM);
        var free = await HoldAsync(_player, VNUM);
        var map = Outlaw();
        _other.Map = map;
        (_other.PositionX, _other.PositionY) = (600, 500);
        map.SpawnEntity(_other);
        Tick(map, TimeSpan.Zero);
        await StartTradeAsync();
        await OfferAsync(_player, offered, 0);
        _player.Trade.Should().NotBeNull();
        _player.Bag.Mark(busy);

        DieByAMonster();

        _player.Trade.Should().BeNull();
        (await FallenAsync(map)).Select(g => g.Item.Id).Should().BeEquivalentTo([offered.Id, free.Id]);
        _player.Inventory.Items.Should().ContainSingle().Which.Should().BeSameAs(busy);
    }

    [Fact]
    public async Task DeathItems_WithHisOwnShopOpen_KeepsOnlyWhatIsForSale()
    {
        await GetReadyToSellAsync();
        var sold = await HoldAsync(_player, VNUM);
        var other = await HoldAsync(_player, VNUM);
        await ShopOfAsync(_player, (sold, 10));
        var map = Outlaw();
        _player.OwnShop.Should().NotBeNull();

        DieByAMonster();

        _player.OwnShop.Should().BeNull();
        (await FallenAsync(map)).Should().ContainSingle().Which.Item.Id.Should().Be(other.Id);
        _player.Inventory.Items.Should().ContainSingle().Which.Should().BeSameAs(sold);
    }

    /// <summary>He dies again before the first loss is written: each item falls once</summary>
    [Fact]
    public async Task DeathItems_AnotherDeathAtOnce_FindsNothingMore()
    {
        var map = Outlaw();
        await GiveStackAsync(1);
        DieByAMonster();
        var first = _player.DeathItemsInFlight;
        _player.Revive(false); // not Respawn: it waits some seconds after the death
        _player.Dead.Should().BeFalse();
        DieByAMonster();

        await WithinAsync(first, "the first write");
        (await FallenAsync(map)).Should().ContainSingle();
    }

    /// <summary>A second death with something to lose while the first write waits: whoever waits for the losses waits for both</summary>
    [Fact]
    public async Task DeathItems_TwoDeathsWithALoss_BothAreWaitedFor()
    {
        var map = Outlaw();
        await GiveStackAsync(1);
        await HoldAsync(_player, FILLER);
        _player.RollInclusive = (min, max) => max == 10_000 ? 1 : min; // one item a death
        await Queue.FlushAsync();
        var release = new TaskCompletionSource();
        _commits.After = () => release.Task;
        DieByAMonster();
        var first = _player.DeathItemsInFlight;
        _player.Revive(false); // not Respawn: it waits some seconds after the death
        _player.Dead.Should().BeFalse();
        DieByAMonster();
        _player.Inventory.Items.Should().BeEmpty();
        release.SetResult();

        (await FallenAsync(map)).Should().HaveCount(2);
        first.IsCompleted.Should().BeTrue();
    }
}
