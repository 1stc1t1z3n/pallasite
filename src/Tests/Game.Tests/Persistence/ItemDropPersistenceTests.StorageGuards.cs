using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Extensions;
using Pallasite.API.Game.World;
using Pallasite.API.Game.Types;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Storage;
using Pallasite.Game;
using Pallasite.Game.Persistence;
using Pallasite.Game.Persistence.Entities;
using Pallasite.Game.PlayerUtils;
using Pallasite.Game.World.Entities;
using Core.Persistence;
using Pallasite.Tests;
using Xunit;

#pragma warning disable xUnit1026 // the provider of a theory is read by InitializeAsync (TestDatabases.CurrentProvider)

namespace Game.Tests;

/// <summary>
/// S2-60, what keeps the storage right when two cores serve one account: the lock of the account in the shared cache,
/// the conditional units, the wrong tries counted with one update, and the movement log of the storage. "Another core"
/// is a second service provider over the same database and the same shared cache.
/// </summary>
public partial class ItemDropPersistenceTests
{
    private ServiceProvider? _coreB;
    private PlayerEntity? _characterB;

    private WriteBehindQueue QueueB => _coreB!.GetRequiredService<WriteBehindQueue>();

    /// <summary>A second character of the account, in another core (its own queue and caches, one database and one shared cache)</summary>
    private async Task<PlayerEntity> OtherCoreAsync()
    {
        await AddPlayerRowAsync(OTHER_PLAYER, "Other");
        _coreB = CreateServices(_provider, _connectionString);
        var connection = Substitute.For<IGameConnection>();
        connection.AccountId.Returns(STORAGE_ACCOUNT);
        connection.Server.Clock.Returns(_clock);
        _characterB = ActivatorUtilities.CreateInstance<PlayerEntity>(_coreB,
            new PlayerData { Id = OTHER_PLAYER, Name = "Other", Empire = EEmpire.CHUNJO }, connection);
        connection.Player.Returns(_characterB);
        _characterB.Map = _player.Map;
        return _characterB;
    }

    private async Task<int> TotalOfBothCoresAsync(uint vnum)
    {
        if (_coreB is not null) await QueueB.FlushAsync();
        return await TotalOfAsync(vnum);
    }

    private async Task ExpireTheLockAsync() => await _sharedCache.DelAsync(StorageWindow.HoldKey(STORAGE_ACCOUNT));

    private static int ClosesOf(IGameConnection connection) =>
        connection.ReceivedCalls().Count(c => c.GetMethodInfo().Name == "Close");

    private static string Told(PlayerEntity p, Text text) => text.Format(p.Language);

    private static async Task UntilAsync(Func<bool> condition, string what)
    {
        for (var i = 0; i < 200 && !condition(); i++) await Task.Delay(10, TestContext.Current.CancellationToken);
        condition().Should().BeTrue(what);
    }

    // ---- the lock of the account, across cores

    [Fact]
    public async Task TwoCores_OpenAtOnce_OnlyOneHoldsTheStorage()
    {
        StorageScene();
        var b = await OtherCoreAsync();

        _player.Storage.Open(_player, _keeper);
        b.Storage.Open(b, _keeper);

        SentTo<ChatOutcoming>(_player).Count(x => x.Message == "ShowMeSafeboxPassword").Should().Be(1);
        SentTo<ChatOutcoming>(b).Should().NotContain(x => x.Message == "ShowMeSafeboxPassword");
        SentTo<ChatOutcoming>(b).Should().Contain(x => x.Message == Told(b, Texts.Storage.OpenElsewhere));
        b.Storage.IsActive.Should().BeFalse();
    }

    [Fact]
    public async Task TheLock_IsReleasedOnClose_AndOnlyByItsOwner()
    {
        StorageScene();
        var b = await OtherCoreAsync();
        await OpenStorageAsync();
        (await _sharedCache.ExistsAsync(StorageWindow.HoldKey(STORAGE_ACCOUNT))).Should().Be(1);

        await ExpireTheLockAsync(); // the lock of A runs out, B takes it
        await OpenStorageAsync(b);
        b.Storage.IsOpen.Should().BeTrue();

        _player.Storage.Close(_player); // A lets go: that must not free B's lock
        (await _sharedCache.ExistsAsync(StorageWindow.HoldKey(STORAGE_ACCOUNT))).Should().Be(1);
        _player.Storage.Open(_player, _keeper);
        _player.Storage.IsActive.Should().BeFalse("B still holds it");

        b.Storage.Close(b);
        (await _sharedCache.ExistsAsync(StorageWindow.HoldKey(STORAGE_ACCOUNT))).Should().Be(0);
        await OpenStorageAsync();
        _player.Storage.IsOpen.Should().BeTrue();
    }

    [Fact]
    public async Task TheLock_IsRenewedWhileTheWindowIsOpen_AndALostLockClosesIt()
    {
        StorageScene();
        await OpenStorageAsync();

        for (var i = 0; i < 4; i++)
        {
            _time.Advance(StorageWindow.HoldRenewEvery);
            await Task.Delay(50, TestContext.Current.CancellationToken);
        }

        _player.Storage.IsOpen.Should().BeTrue("renewed, not closed");
        (await _sharedCache.ExistsAsync(StorageWindow.HoldKey(STORAGE_ACCOUNT))).Should().Be(1);

        await ExpireTheLockAsync();
        _time.Advance(StorageWindow.HoldRenewEvery);

        await UntilAsync(() => !_player.Storage.IsActive, "the window closes when its lock is gone");
        SentTo<ChatOutcoming>(_player).Should().Contain(x => x.Message == "CloseSafebox");
    }

    [Fact]
    public async Task Open_WhenSomebodyElseHoldsTheLock_IsRefused()
    {
        StorageScene();
        var shared = _player.SharedCache;
        shared.Should().NotBeNull();
        await _sharedCache.SetAsync(StorageWindow.HoldKey(STORAGE_ACCOUNT), "somebody else", TimeSpan.FromMinutes(1));

        _player.Storage.Open(_player, _keeper);

        _player.Storage.IsActive.Should().BeFalse();
    }

    // ---- conditional units: a stale write is refused whole

    [Fact]
    public async Task StaleCheckout_AfterTheLockExpired_IsRefused_AndTheTotalNeverChanges()
    {
        StorageScene();
        var item = await BagItemAsync(VNUM, 5);
        await OpenStorageAsync();
        await CheckinAsync(item, 3);
        _player.Storage.Close(_player);
        await OpenStorageAsync(); // A reads the storage
        await ExpireTheLockAsync();
        var b = await OtherCoreAsync();
        await OpenStorageAsync(b);
        b.Storage.IsOpen.Should().BeTrue();

        await CheckoutAsync(3, 0, b); // B takes it out first
        await CheckoutAsync(3, 0); // A, with its copy of the storage, takes it too

        SentTo<ChatOutcoming>(_player).Should().Contain(x => x.Message == Told(_player, Texts.Storage.Conflict));
        _player.Storage.IsActive.Should().BeFalse("it is opened again from the database");
        _player.Inventory.Items.Should().NotContain(x => x.Id == item.Id);
        (await StoredAsync()).Should().BeEmpty();
        (await BagRowsAsync(OTHER_PLAYER)).Should().ContainSingle(x => x.Id == item.Id);
        (await BagRowsAsync()).Should().BeEmpty();
        (await TotalOfBothCoresAsync(VNUM)).Should().Be(5, "the item exists once");
    }

    [Fact]
    public async Task StaleCheckout_OfAStackThatChangedMeanwhile_IsRefused()
    {
        StorageScene();
        var item = await BagItemAsync(STACKABLE_ITEM, 10);
        await OpenStorageAsync();
        await CheckinAsync(item, 3);
        await ExpireTheLockAsync();
        // another core split 4 off it
        await _db.StorageItems.Where(x => x.Id == item.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Count, (byte)6), TestContext.Current.CancellationToken);

        await CheckoutAsync(3, 0);

        SentTo<ChatOutcoming>(_player).Should().Contain(x => x.Message == Told(_player, Texts.Storage.Conflict));
        (await StoredAsync()).Should().ContainSingle().Which.Count.Should().Be(6);
        (await BagRowsAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task StaleCheckin_WhoseBagRowIsGone_IsRefused()
    {
        StorageScene();
        var item = await BagItemAsync(VNUM, 4);
        await OpenStorageAsync();
        await _db.Items.Where(x => x.Id == item.Id).ExecuteDeleteAsync(TestContext.Current.CancellationToken);

        await CheckinAsync(item, 5);

        SentTo<ChatOutcoming>(_player).Should().Contain(x => x.Message == Told(_player, Texts.Storage.Conflict));
        (await StoredAsync()).Should().BeEmpty("nothing was put in the storage");
        _player.Storage.IsActive.Should().BeFalse();
    }

    [Fact]
    public async Task StaleCheckin_IntoACellTakenMeanwhile_IsRefused()
    {
        StorageScene();
        var mine = await BagItemAsync(VNUM, 4);
        var theirs = await BagItemAsync(VNUM, 2);
        await OpenStorageAsync();
        await ExpireTheLockAsync();
        var b = await OtherCoreAsync();
        await OpenStorageAsync(b);
        // B's character brings an item of its own into cell 7
        var other = new ItemInstance { ItemId = VNUM, Count = 3 };
        (await b.Inventory.PlaceItemAsync(other)).Should().BeTrue();
        await QueueB.FlushAsync();
        await CheckinAsync(other, 7, b);

        await CheckinAsync(mine, 7); // A, whose copy of the grid has cell 7 free

        SentTo<ChatOutcoming>(_player).Should().Contain(x => x.Message == Told(_player, Texts.Storage.Conflict));
        (await StoredAsync()).Should().ContainSingle().Which.Id.Should().Be(other.Id);
        (await BagRowsAsync()).Should().Contain(x => x.Id == mine.Id).And.Contain(x => x.Id == theirs.Id);
        (await TotalOfBothCoresAsync(VNUM)).Should().Be(9);
    }

    [Fact]
    public async Task StaleSplit_OfAStackThatChanged_IsRefused_NothingIsCreated()
    {
        StorageScene();
        var item = await BagItemAsync(STACKABLE_ITEM, 10);
        await OpenStorageAsync();
        await CheckinAsync(item, 3);
        await ExpireTheLockAsync();
        await _db.StorageItems.Where(x => x.Id == item.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Count, (byte)7), TestContext.Current.CancellationToken);

        await MoveInStorageAsync(3, 9, 4);

        SentTo<ChatOutcoming>(_player).Should().Contain(x => x.Message == Told(_player, Texts.Storage.Conflict));
        (await StoredAsync()).Should().ContainSingle().Which.Count.Should().Be(7);
        (await TotalOfAsync(STACKABLE_ITEM)).Should().Be(7);
    }

    [Fact]
    public async Task StaleMerge_OntoAStackThatChanged_IsRefused()
    {
        StorageScene();
        var a = await BagItemAsync(STACKABLE_ITEM, 5);
        var b = await BagItemAsync(STACKABLE_ITEM, 3);
        await OpenStorageAsync();
        await CheckinAsync(a, 1);
        await CheckinAsync(b, 2);
        await ExpireTheLockAsync();
        await _db.StorageItems.Where(x => x.Id == a.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Count, (byte)50), TestContext.Current.CancellationToken);

        await MoveInStorageAsync(2, 1, 0); // all of b onto a

        SentTo<ChatOutcoming>(_player).Should().Contain(x => x.Message == Told(_player, Texts.Storage.Conflict));
        (await StoredAsync()).Select(x => (x.Id, x.Count)).Should().BeEquivalentTo([(a.Id, (byte)50), (b.Id, (byte)3)]);
    }

    [Theory]
    [InlineData(200)]
    [InlineData(201)]
    [InlineData(255)]
    public async Task AFullStack_HasNoRoom_AndNothingWraps(int stackCount)
    {
        StorageScene();
        var full = await BagItemAsync(STACKABLE_ITEM, 1);
        var part = await BagItemAsync(STACKABLE_ITEM, 9);
        await OpenStorageAsync();
        await CheckinAsync(full, 1);
        await CheckinAsync(part, 2);
        await Queue.FlushAsync();
        await _db.StorageItems.Where(x => x.Id == full.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Count, (byte)stackCount), TestContext.Current.CancellationToken);
        _player.Storage.Close(_player);
        await OpenStorageAsync();

        await MoveInStorageAsync(2, 1, 0);

        (await StoredAsync()).Select(x => (x.Id, x.Count)).Should()
            .BeEquivalentTo([(full.Id, (byte)stackCount), (part.Id, (byte)9)]);
    }

    // ---- the outcome of a commit is not known

    private async Task LoseTheCommitAsync()
    {
        // the connection is lost after the commit, and the character is selected elsewhere before the repetition:
        // the write may have landed, and its repetition is refused
        _commits.After = async () =>
        {
            await _db.Players.Where(x => x.Id == PLAYER_ID)
                .ExecuteUpdateAsync(s => s.SetProperty(p => p.SessionNumber, p => p.SessionNumber + 1));
            throw new IOException("connection lost");
        };
        await Task.CompletedTask;
    }

    [Fact]
    public async Task Checkin_WhoseOutcomeIsUnknown_ClosesTheWindow_AndLeavesTheBagAlone()
    {
        StorageScene();
        var item = await BagItemAsync(VNUM, 4);
        await OpenStorageAsync();
        await LoseTheCommitAsync();

        await CheckinAsync(item, 5);

        _player.Storage.IsActive.Should().BeFalse();
        SentTo<ChatOutcoming>(_player).Should().Contain(x => x.Message == Told(_player, Texts.Storage.Failed));
        _player.Inventory.Items.Should().Contain(item, "giving or taking it again could make it twice");
        ClosesOf(_connection).Should().Be(2, "the session ends: once for the character selected elsewhere (how the test makes the outcome unknown), once by the rule of an unknown outcome");
    }

    [Fact]
    public async Task Checkout_WhoseOutcomeIsUnknown_ClosesTheWindow_AndKeepsTheItemWhereItIs()
    {
        StorageScene();
        var item = await BagItemAsync(VNUM, 4);
        await OpenStorageAsync();
        await CheckinAsync(item, 5);
        await LoseTheCommitAsync();

        await CheckoutAsync(5, 0);

        _player.Storage.IsActive.Should().BeFalse();
        SentTo<ChatOutcoming>(_player).Should().Contain(x => x.Message == Told(_player, Texts.Storage.Failed));
        ClosesOf(_connection).Should().Be(2, "the session ends by the rule of an unknown outcome, besides the selection elsewhere");
    }

    [Fact]
    public async Task Move_WhoseOutcomeIsUnknown_ClosesTheWindow()
    {
        StorageScene();
        var item = await BagItemAsync(VNUM, 4);
        await OpenStorageAsync();
        await CheckinAsync(item, 5);
        await LoseTheCommitAsync();

        await MoveInStorageAsync(5, 8, 0);

        _player.Storage.IsActive.Should().BeFalse();
        SentTo<ChatOutcoming>(_player).Should().Contain(x => x.Message == Told(_player, Texts.Storage.Failed));
    }

    // ---- wrong tries, the empty line and the distance

    [Fact]
    public async Task WrongTries_FromTwoCoresAtOnce_AreAllCounted_AndTheFifthLocks()
    {
        StorageScene();
        await OtherCoreAsync();
        var until = _time.GetUtcNow().UtcDateTime + StorageWindow.LockTime;
        var calls = new List<Task<bool>>();
        for (var i = 0; i < 3; i++)
        {
            calls.Add(Queue.CountWrongStorageTryAsync(STORAGE_ACCOUNT, StorageWindow.MaxWrongTries, until, PLAYER_ID, null));
            calls.Add(QueueB.CountWrongStorageTryAsync(STORAGE_ACCOUNT, StorageWindow.MaxWrongTries, until, OTHER_PLAYER, null));
        }

        var locked = await Task.WhenAll(calls);

        locked.Count(x => x).Should().Be(1, "exactly the fifth try locks it");
        var row = await _db.AccountStorages.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken);
        (row.FailedTries, row.LockedUntil).Should().Be((1, (DateTime?)until), "the sixth try starts a new count");
    }

    [Fact]
    public async Task AnEmptyPasswordLine_IsACancel_NotAWrongTry()
    {
        StorageScene();
        _player.Storage.Open(_player, _keeper);

        await SayAsync(_player, "/safebox_password");

        _player.Storage.IsActive.Should().BeFalse();
        SentTo<SafeboxWrongPassword>(_player).Should().BeEmpty();
        SentTo<ChatOutcoming>(_player).Should().Contain(x => x.Message == "CloseSafebox");
        await Queue.FlushAsync();
        (await _db.AccountStorages.AsNoTracking().AnyAsync(TestContext.Current.CancellationToken)).Should().BeFalse();
        (await _sharedCache.ExistsAsync(StorageWindow.HoldKey(STORAGE_ACCOUNT))).Should().Be(0, "the lock was let go");
    }

    [Theory]
    [InlineData(1100, true)]
    [InlineData(1101, false)]
    public async Task TheKeeper_IsReachedAtTheDistanceTheClientClosesItsWindow_PlusAMargin(int distance, bool opens)
    {
        StorageScene();
        _keeper.PositionX.Returns(distance);

        _player.Storage.Open(_player, _keeper);

        _player.Storage.IsActive.Should().Be(opens);
        await Task.CompletedTask;
    }

    [Fact]
    public async Task AStorageAction_QueuesItsUnitOnce()
    {
        StorageScene();
        var item = await BagItemAsync(VNUM, 4);
        await OpenStorageAsync();
        var before = Queue.Committed;

        await CheckinAsync(item, 2);
        await Queue.FlushAsync();

        (Queue.Committed - before).Should().Be(3, "the expectation, the delete and the save: once each");
        Queue.DeadLettered.Should().Be(0);
        (await StoredAsync()).Should().ContainSingle();
    }

    // ---- the movement log of the storage

    private async Task<bool> LedgerAddsUpAsync()
    {
        await Queue.FlushAsync();
        var lines = await _db.ItemMovements.AsNoTracking().OrderBy(x => x.Id).ToArrayAsync(TestContext.Current.CancellationToken);
        var ct = TestContext.Current.CancellationToken;
        var storage = await _db.StorageItems.AsNoTracking().ToDictionaryAsync(x => x.Id, x => (int)x.Count, ct);
        var bag = await _db.Items.AsNoTracking().Where(x => x.PlayerId == PLAYER_ID)
            .ToDictionaryAsync(x => x.Id, x => (int)x.Count, ct);
        foreach (var id in lines.Select(x => x.ItemId).Distinct())
        {
            foreach (var (owner, held) in new[] { (WriteBehindQueue.StorageOwner, storage), (PLAYER_ID, bag) })
            {
                var net = lines.Where(x => x.ItemId == id).Sum(x =>
                    (x.ToPlayerId == owner ? x.Count : 0) - (x.FromPlayerId == owner ? x.Count : 0));
                if (net != held.GetValueOrDefault(id)) return false;
            }
        }

        return true;
    }

    [Fact]
    public async Task ASplitInTheStorage_IsInTheHistory_TheNewStackPointsToItsSource()
    {
        StorageScene();
        var item = await BagItemAsync(STACKABLE_ITEM, 10);
        await OpenStorageAsync();
        await CheckinAsync(item, 3);
        await ClearLogAsync();

        await MoveInStorageAsync(3, 9, 4);

        var stored = await StoredAsync();
        var created = stored.Single(x => x.Id != item.Id);
        var (lines, _) = await LogAsync();
        lines.Select(x => (x.Reason, x.ItemId, x.FromPlayerId, x.ToPlayerId, x.Count, x.RelatedItemId)).Should().BeEquivalentTo(new[] { 
            (R(MoveReason.StackSplit), item.Id, (uint?)WriteBehindQueue.StorageOwner, (uint?)null, 4, (Guid?)null),
            (R(MoveReason.StackSplit), created.Id, (uint?)null, (uint?)WriteBehindQueue.StorageOwner, 4, (Guid?)item.Id) });
        (await TotalOfAsync(STACKABLE_ITEM)).Should().Be(10);
    }

    [Fact]
    public async Task AMergeInTheStorage_IsInTheHistory_AndEverySumCanBeRebuilt()
    {
        StorageScene();
        var a = await BagItemAsync(STACKABLE_ITEM, 5);
        var b = await BagItemAsync(STACKABLE_ITEM, 3);
        await OpenStorageAsync();
        await CheckinAsync(a, 1);
        await CheckinAsync(b, 2);
        await ClearLogAsync();

        await MoveInStorageAsync(2, 1, 0);

        var (lines, _) = await LogAsync();
        lines.Select(x => (x.Reason, x.ItemId, x.FromPlayerId, x.ToPlayerId, x.Count, x.RelatedItemId)).Should().Equal(
            (R(MoveReason.StackMerged), a.Id, (uint?)null, (uint?)WriteBehindQueue.StorageOwner, 3, (Guid?)b.Id),
            (R(MoveReason.StackMerged), b.Id, (uint?)WriteBehindQueue.StorageOwner, (uint?)null, 3, (Guid?)null));
        (await StoredAsync()).Should().ContainSingle().Which.Count.Should().Be(8);
    }

    [Fact]
    public async Task TheLog_OfADepositASplitAMergeAndAWithdraw_AddsUpPerOwner()
    {
        StorageScene();
        var item = await BagItemAsync(STACKABLE_ITEM, 12);
        await OpenStorageAsync();
        await CheckinAsync(item, 1);
        await MoveInStorageAsync(1, 6, 5); // split 5 into cell 6
        await MoveInStorageAsync(6, 1, 0); // and back
        await MoveInStorageAsync(1, 11, 7); // another split
        await CheckoutAsync(11, 0);

        (await LedgerAddsUpAsync()).Should().BeTrue("in minus out is what each owner holds, for every item id");
        (await TotalOfAsync(STACKABLE_ITEM)).Should().Be(12);
    }

    [Fact]
    public async Task StaleCheckin_UnderATallItemAnotherCorePlacedMeanwhile_IsRefused()
    {
        StorageScene();
        var small = await BagItemAsync(VNUM, 2);
        await OpenStorageAsync();
        await ExpireTheLockAsync();
        var b = await OtherCoreAsync();
        await OpenStorageAsync(b);
        var sword = new ItemInstance { ItemId = BIG_SWORD, Count = 1 };
        (await b.Inventory.PlaceItemAsync(sword)).Should().BeTrue();
        await QueueB.FlushAsync();
        await CheckinAsync(sword, 2, b); // covers cells 2, 7 and 12; the top is not the cell A wants

        await CheckinAsync(small, 12);

        SentTo<ChatOutcoming>(_player).Should().Contain(x => x.Message == Told(_player, Texts.Storage.Conflict));
        (await StoredAsync()).Should().ContainSingle().Which.Id.Should().Be(sword.Id);
        (await BagRowsAsync()).Should().ContainSingle(x => x.Id == small.Id);
    }

    [Fact]
    public async Task TheStorage_IsNotOpened_WhileThePlayerHasAShopOpen()
    {
        await GetReadyToSellAsync();
        StorageScene();
        var item = await HoldAsync(_player, WEAPON_A);
        await ShopOfAsync(_player, (item, 500));

        _player.Storage.Open(_player, _keeper);

        _player.Storage.IsActive.Should().BeFalse();
        SentTo<ChatOutcoming>(_player).Should().Contain(x => x.Message == Told(_player, Texts.Storage.NotNow));
    }

    [Fact]
    public async Task AShop_IsNotOpened_WhileTheStorageIsOpen()
    {
        await GetReadyToSellAsync();
        StorageScene();
        var item = await HoldAsync(_player, WEAPON_A);
        await OpenStorageAsync();
        _player.Storage.IsOpen.Should().BeTrue();

        await OpenShopAsync(_player, "Loja", Entry(item, 500));

        _player.OwnShop.Should().BeNull();
        SentTo<ChatOutcoming>(_player).Should().Contain(x => x.Message == Told(_player, Texts.PrivateShops.CannotOpen));
    }

    [Fact]
    public async Task AShop_CannotBeVisited_WhileTheStorageIsOpen()
    {
        await GetReadyToSellAsync();
        StorageScene();
        var item = await HoldAsync(_player, WEAPON_A);
        var shop = await ShopOfAsync(_player, (item, 500));
        _other.Map = _player.Map;
        _other.Connection.AccountId.Returns(STORAGE_ACCOUNT);
        await OpenStorageAsync(_other);
        _other.Storage.IsOpen.Should().BeTrue();

        shop.Visit(_other);

        _other.Visiting.Should().BeNull();
        SentTo<ChatOutcoming>(_other).Should().Contain(x => x.Message == Told(_other, Texts.PrivateShops.StorageOpen));
    }

    /// <summary>
    /// The lock of the account ran out and two processes put an item in the same cell: the pre-check cannot see the other one,
    /// the unique index does. The loser gets the storage conflict, not a dead letter, and its bag is as it was.
    /// </summary>
    [Theory]
    [MemberData(nameof(TestDatabases.All), MemberType = typeof(TestDatabases))]
    public async Task ACellTakenTwice_IsRefusedByTheIndex_AsAConflict_NotADeadLetter(DatabaseProvider provider)
    {
        StorageScene();
        var item = await BagItemAsync(VNUM, 4);
        var other = new StorageItem
        {
            Id = Guid.NewGuid(), AccountId = STORAGE_ACCOUNT, Position = 5, ItemId = VNUM, Count = 1,
            CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow,
        };
        _db.StorageItems.Add(other);
        await _db.SaveChangesAsync(TestContext.Current.CancellationToken);
        var dead = Queue.DeadLettered;

        var act = async () =>
        {
            using var unit = Queue.BeginCommitUnit();
            // the check that would have caught it is the one a lost lock lets through: no free cells are asked for
            Queue.ExpectStorage(STORAGE_ACCOUNT, PLAYER_ID, [], [new StoredRow(item.Id, item.Position, item.Count)], [],
                _player.Session);
            Queue.DeleteItem(item.Id, PLAYER_ID, _player.Session);
            Queue.SaveStorageItem(STORAGE_ACCOUNT, item, 5, PLAYER_ID, _player.Session);
            await unit.CommitAsync();
        };

        (await act.Should().ThrowAsync<StorageConflictException>($"{provider} refuses the cell by its index")).Which.Market
            .Should().BeFalse("a cell of the player's own storage is not a market hold");
        Queue.DeadLettered.Should().Be(dead);
        ClosesOf(_connection).Should().Be(0, "the session goes on");
        (await StoredAsync()).Should().ContainSingle(x => x.Id == other.Id);
        (await BagRowsAsync()).Should().ContainSingle(x => x.Id == item.Id);
        _player.Inventory.Items.Should().Contain(item);
    }

    /// <summary>A repeated primary key of the storage is not the cell index: it stays the dead letter it was</summary>
    [Theory]
    [MemberData(nameof(TestDatabases.All), MemberType = typeof(TestDatabases))]
    public async Task ARepeatedStorageKey_IsNotACellConflict(DatabaseProvider provider)
    {
        StorageScene();
        var item = await BagItemAsync(VNUM, 4);
        var same = new StorageItem
        {
            Id = item.Id, AccountId = STORAGE_ACCOUNT, Position = 7, ItemId = VNUM, Count = 1, CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow,
        };
        _db.StorageItems.Add(same);
        await _db.SaveChangesAsync(TestContext.Current.CancellationToken);
        WriteBehindQueue.IsCellTakenTwice(new DbUpdateException("x", await KeyErrorAsync(same))).Should().BeFalse($"{provider}");
    }

    private async Task<Exception> KeyErrorAsync(StorageItem row)
    {
        _db.ChangeTracker.Clear();
        _db.StorageItems.Add(new StorageItem
        {
            Id = row.Id, AccountId = row.AccountId, Position = 9, ItemId = VNUM, Count = 1, CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow,
        });
        try
        {
            await _db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }
        catch (DbUpdateException e)
        {
            _db.ChangeTracker.Clear();
            return e;
        }

        throw new InvalidOperationException("the key was not refused");
    }
}
