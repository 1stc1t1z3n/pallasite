using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Storage;
using Pallasite.Game;
using Pallasite.Game.PacketHandlers.Game;
using Pallasite.Game.Persistence;
using Pallasite.Game.Persistence.Entities;
using Pallasite.Game.PlayerUtils;
using Pallasite.Game.World.Entities;
using Xunit;

#pragma warning disable xUnit1026 // the provider of a theory is read by InitializeAsync (TestDatabases.CurrentProvider)

namespace Game.Tests;

/// <summary>
/// S2-60, the storage (safebox) of the account, with the database of <see cref="ItemDropPersistenceTests"/>: one test
/// per rule. The item is in the bag or in the storage, never in both and never in none: every test that moves one
/// checks the rows of both tables.
/// </summary>
public partial class ItemDropPersistenceTests
{
    private static readonly Guid STORAGE_ACCOUNT = new("5a1e0000-0000-0000-0000-000000000001");
    private const uint STACKABLE_ITEM = 27030, BIG_SWORD = 27031, NO_SAFEBOX_ITEM = 27032;

    private static readonly StorageHandlers StorageHandler = new();
    private IEntity _keeper = null!;

    private void StorageProtos()
    {
        _itemManager.GetItem(STACKABLE_ITEM).Returns(new ItemData { Id = STACKABLE_ITEM, Size = 1, Flags = 1 << 2 });
        _itemManager.GetItem(BIG_SWORD).Returns(new ItemData { Id = BIG_SWORD, Size = 3 });
        _itemManager.GetItem(NO_SAFEBOX_ITEM).Returns(new ItemData { Id = NO_SAFEBOX_ITEM, Size = 1, AntiFlags = 1 << 17 });
    }

    /// <summary>The storekeeper (100 away) and the player in its map; the player's account is <see cref="STORAGE_ACCOUNT"/></summary>
    private void StorageScene()
    {
        StorageProtos();
        _connection.AccountId.Returns(STORAGE_ACCOUNT);
        _keeper = Substitute.For<IEntity>();
        _keeper.PositionX.Returns(100);
        _player.Map = Substitute.For<IMap>();
        _keeper.Map.Returns(_player.Map);
    }

    private static Task<bool> SayAsync(PlayerEntity player, string line) => player.Storage.HandleLineAsync(player, line);

    /// <summary>Opens the storage with the password (the default one when none is given)</summary>
    private async Task OpenStorageAsync(PlayerEntity? who = null, string password = "000000")
    {
        who ??= _player;
        who.Storage.Open(who, _keeper);
        await SayAsync(who, "/safebox_password " + password);
    }

    private static T[] SentTo<T>(PlayerEntity player) =>
        [.. player.Connection.ReceivedCalls().SelectMany(c => c.GetArguments()).OfType<T>()];

    private Task CheckinAsync(ItemInstance item, byte slot, PlayerEntity? who = null)
    {
        who ??= _player;
        return StorageHandler.ExecuteAsync(new GamePacketContext<SafeboxCheckin>(new SafeboxCheckin
        {
            StoragePosition = slot, Window = WindowType.INVENTORY, Position = (ushort)item.Position,
        }, who.Connection), TestContext.Current.CancellationToken);
    }

    private Task CheckoutAsync(byte slot, ushort to, PlayerEntity? who = null)
    {
        who ??= _player;
        return StorageHandler.ExecuteAsync(new GamePacketContext<SafeboxCheckout>(new SafeboxCheckout
        {
            StoragePosition = slot, Window = WindowType.INVENTORY, Position = to,
        }, who.Connection), TestContext.Current.CancellationToken);
    }

    private Task MoveInStorageAsync(byte from, byte to, byte count) =>
        StorageHandler.ExecuteAsync(new GamePacketContext<SafeboxItemMove>(new SafeboxItemMove
        {
            FromWindow = WindowType.INVENTORY, FromPosition = from, ToWindow = WindowType.INVENTORY, ToPosition = to,
            Count = count,
        }, _player.Connection), TestContext.Current.CancellationToken);

    private async Task<StorageItem[]> StoredAsync()
    {
        await Queue.FlushAsync();
        return await _db.StorageItems.AsNoTracking().Where(x => x.AccountId == STORAGE_ACCOUNT).OrderBy(x => x.Position)
            .ToArrayAsync(TestContext.Current.CancellationToken);
    }

    private async Task<Item[]> BagRowsAsync(uint playerId = PLAYER_ID)
    {
        await Queue.FlushAsync();
        return await _db.Items.AsNoTracking().Where(x => x.PlayerId == playerId)
            .ToArrayAsync(TestContext.Current.CancellationToken);
    }

    /// <summary>What the database holds of a vnum, bag and storage: the number that must never change</summary>
    private async Task<int> TotalOfAsync(uint vnum)
    {
        await Queue.FlushAsync();
        var ct = TestContext.Current.CancellationToken;
        var bag = await _db.Items.AsNoTracking().Where(x => x.ItemId == vnum).SumAsync(x => (int)x.Count, ct);
        var stored = await _db.StorageItems.AsNoTracking().Where(x => x.ItemId == vnum).SumAsync(x => (int)x.Count, ct);
        return bag + stored;
    }

    private async Task<ItemInstance> BagItemAsync(uint vnum = VNUM, byte count = 1)
    {
        var item = new ItemInstance { ItemId = vnum, Count = count };
        (await _player.Inventory.PlaceItemAsync(item)).Should().BeTrue();
        await Queue.FlushAsync();
        return item;
    }

    private PlayerEntity SecondCharacter()
    {
        var other = OtherPlayer(OTHER_PLAYER, "Other", null!);
        other.Connection.AccountId.Returns(STORAGE_ACCOUNT);
        other.Connection.Player.Returns(other);
        other.Map = _player.Map;
        return other;
    }

    // ---- opening and the password

    [Fact]
    public void Open_AsksTheClientForThePassword_AndNothingElse()
    {
        StorageScene();

        _player.Storage.Open(_player, _keeper);

        SentTo<ChatOutcoming>(_player).Should().ContainSingle(x =>
            x.MessageType == ChatMessageType.COMMAND && x.Message == "ShowMeSafeboxPassword");
        SentTo<SafeboxSize>(_player).Should().BeEmpty("the window opens after the password");
        _player.Storage.IsOpen.Should().BeFalse();
    }

    [Fact]
    public async Task DefaultPassword_OpensTheWindow_OnePageIsNineRows()
    {
        StorageScene();

        await OpenStorageAsync();

        _player.Storage.IsOpen.Should().BeTrue();
        SentTo<SafeboxSize>(_player).Should().ContainSingle().Which.WindowSize.Should().Be(9, "one page is 9 rows (5 x 9 cells)");
        SentTo<SafeboxMoneyChange>(_player).Should().ContainSingle().Which.Money.Should().Be(0);
        SentTo<SafeboxWrongPassword>(_player).Should().BeEmpty();
    }

    [Fact]
    public async Task WrongPassword_OnlyTheWrongPasswordPacketAndTheWindowStaysClosed()
    {
        StorageScene();

        await OpenStorageAsync(password: "111111");

        SentTo<SafeboxWrongPassword>(_player).Should().ContainSingle();
        SentTo<SafeboxSize>(_player).Should().BeEmpty();
        SentTo<SafeboxSetItem>(_player).Should().BeEmpty();
        _player.Storage.IsActive.Should().BeFalse();
    }

    [Fact]
    public async Task FiveWrongPasswords_LockTheStorage_EvenForTheRightOne_AndTheLockSurvivesALogin()
    {
        StorageScene();
        for (var i = 0; i < StorageWindow.MaxWrongTries; i++) await OpenStorageAsync(password: "111111");

        await OpenStorageAsync(); // the right one, locked now

        _player.Storage.IsOpen.Should().BeFalse();
        await Queue.FlushAsync();
        var row = await _db.AccountStorages.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken);
        row.LockedUntil.Should().NotBeNull().And.BeAfter(_time.GetUtcNow().UtcDateTime); // the fake clock of the tests

        // a new login reads the same row: still locked
        using var again = ActivatorUtilities.CreateInstance<PlayerEntity>(_services,
            new PlayerData { Id = PLAYER_ID, Name = "Dropper", Empire = EEmpire.CHUNJO }, _connection);
        again.Map = _player.Map;
        await OpenStorageAsync(again);
        again.Storage.IsOpen.Should().BeFalse();
    }

    [Fact]
    public async Task WrongTries_AreCountedInTheDatabase_AndResetByTheRightPassword()
    {
        StorageScene();
        await OpenStorageAsync(password: "111111");
        await OpenStorageAsync(password: "222222");
        await Queue.FlushAsync();
        (await _db.AccountStorages.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken)).FailedTries.Should().Be(2);

        await OpenStorageAsync();

        _player.Storage.IsOpen.Should().BeTrue();
        await Queue.FlushAsync();
        (await _db.AccountStorages.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken)).FailedTries.Should().Be(0);
    }

    [Fact]
    public async Task ChangePassword_StoresAHash_NeverTheClearText_AndTheOldOneStopsWorking()
    {
        StorageScene();
        await OpenStorageAsync();

        await SayAsync(_player, "/safebox_change_password 000000 abc123");

        await Queue.FlushAsync();
        var row = await _db.AccountStorages.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken);
        row.PasswordHash.Should().NotBeNull().And.NotContain("abc123").And.StartWith("p1$");
        _player.Storage.Close(_player);

        await OpenStorageAsync(password: "000000");
        _player.Storage.IsOpen.Should().BeFalse("the default password is gone");
        await OpenStorageAsync(password: "abc123");
        _player.Storage.IsOpen.Should().BeTrue();
    }

    [Theory]
    [InlineData("abcdefg")] // longer than the dialog takes
    [InlineData("a\u00e7b")] // not printable ASCII
    public async Task ChangePassword_ToAnInvalidOne_IsRefused(string password)
    {
        StorageScene();
        await OpenStorageAsync();

        await SayAsync(_player, "/safebox_change_password 000000 " + password);

        await Queue.FlushAsync();
        (await _db.AccountStorages.CountAsync(TestContext.Current.CancellationToken)).Should().Be(0);
        _player.Storage.IsOpen.Should().BeTrue();
    }

    [Fact]
    public async Task ChangePassword_WithAWrongOldOne_CountsAsAWrongTry_AndClosesTheWindow()
    {
        StorageScene();
        await OpenStorageAsync();

        await SayAsync(_player, "/safebox_change_password 999999 abc123");

        _player.Storage.IsActive.Should().BeFalse();
        await Queue.FlushAsync();
        (await _db.AccountStorages.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken)).FailedTries.Should().Be(1);
    }

    [Fact]
    public async Task PasswordLines_NeverReachTheCommandParser()
    {
        StorageScene();
        var commands = Substitute.For<ICommandManager>();
        var handler = new ChatIncomingHandler(commands, Substitute.For<IChatManager>(),
            NullLogger<ChatIncomingHandler>.Instance, _itemManager);
        _player.Storage.Open(_player, _keeper);

        await handler.ExecuteAsync(new GamePacketContext<ChatIncoming>(
            new ChatIncoming { MessageType = ChatMessageType.NORMAL, Message = "/safebox_password -000000" },
            _connection), TestContext.Current.CancellationToken);

        await commands.DidNotReceiveWithAnyArgs().HandleAsync(default!, default!);
        SentTo<SafeboxWrongPassword>(_player).Should().ContainSingle("the line was handled as the password");
    }

    // ---- who may open it

    [Fact]
    public async Task OnlyOneCharacterOfTheAccount_HasItOpen()
    {
        StorageScene();
        await AddPlayerRowAsync(OTHER_PLAYER, "Other");
        using var other = SecondCharacter();
        await OpenStorageAsync();

        await OpenStorageAsync(other);

        other.Storage.IsActive.Should().BeFalse();
        SentTo<ChatOutcoming>(other).Should().Contain(x => x.MessageType == ChatMessageType.INFO);
        _player.Storage.IsOpen.Should().BeTrue();

        _player.Storage.Close(_player);
        await OpenStorageAsync(other);
        other.Storage.IsOpen.Should().BeTrue("the first one let go of it");
    }

    [Fact]
    public async Task TooFarFromTheKeeper_NoOpen_AndNoAction()
    {
        StorageScene();
        _keeper.PositionX.Returns(5000);

        _player.Storage.Open(_player, _keeper);

        _player.Storage.IsActive.Should().BeFalse();

        _keeper.PositionX.Returns(100);
        var item = await BagItemAsync();
        await OpenStorageAsync();
        _keeper.PositionX.Returns(StorageWindow.MAX_DISTANCE + 100); // the player walked away: checked on each action

        await CheckinAsync(item, 0);

        (await StoredAsync()).Should().BeEmpty();
        _player.Inventory.Items.Should().Contain(item);
    }

    [Fact]
    public void NotInAShop_AndNoTradeWhileItIsOpen()
    {
        StorageScene();
        _player.Shop = Substitute.For<IShop>();

        _player.Storage.Open(_player, _keeper);

        _player.Storage.IsActive.Should().BeFalse();
        _player.Shop = null;
        _player.Storage.Open(_player, _keeper);
        _player.CanStartTrade.Should().BeFalse("the storage is asking for the password");
    }

    // ---- bag to storage and back

    [Fact]
    public async Task Checkin_MovesTheItem_OneRowInTheStorageNoneInTheBag_AndTheLogShowsItLeaveTheBagAndReachTheStorage()
    {
        StorageScene();
        var item = await BagItemAsync(VNUM, 7);
        await OpenStorageAsync();
        await ClearLogAsync();

        await CheckinAsync(item, 12);

        var stored = (await StoredAsync()).Should().ContainSingle().Which;
        (stored.Id, stored.Position, stored.Count, stored.ItemId).Should().Be((item.Id, 12u, (byte)7, VNUM));
        (await BagRowsAsync()).Should().NotContain(x => x.Id == item.Id);
        _player.Inventory.Items.Should().NotContain(item);
        SentTo<SafeboxSetItem>(_player).Should().ContainSingle(x => x.Position == 12 && x.ItemId == VNUM && x.Count == 7);
        var (lines, _) = await LogAsync();
        lines.Select(x => (x.Reason, x.ItemId, x.FromPlayerId, x.ToPlayerId, x.Count)).Should().Equal(
            (R(MoveReason.StorageDeposit), item.Id, (uint?)PLAYER_ID, (uint?)null, 7),
            (R(MoveReason.StorageDeposit), item.Id, (uint?)null, (uint?)WriteBehindQueue.StorageOwner, 7));
    }

    [Fact]
    public async Task Checkout_MovesItBack_SameIdAndBonuses_AndTheLogShowsItLeaveTheStorageAndReachTheBag()
    {
        StorageScene();
        var item = new ItemInstance { ItemId = WEAPON_A, Count = 1 };
        item.Sockets[1] = 28030;
        item.Attributes[0] = new ItemAttribute(9, 12);
        (await _player.Inventory.PlaceItemAsync(item)).Should().BeTrue();
        await OpenStorageAsync();
        await CheckinAsync(item, 3);
        await ClearLogAsync();

        await CheckoutAsync(3, 20);

        (await StoredAsync()).Should().BeEmpty();
        var row = (await BagRowsAsync()).Should().ContainSingle(x => x.Id == item.Id).Which;
        (row.Position, row.Socket1, row.AttrType0, row.AttrValue0).Should().Be((20u, 28030, (byte)9, (short)12));
        _player.Inventory.GetItem(20)!.Id.Should().Be(item.Id);
        SentTo<SafeboxDelItem>(_player).Should().ContainSingle(x => x.Position == 3);
        var (lines, _) = await LogAsync();
        lines.Select(x => (x.Reason, x.ItemId, x.FromPlayerId, x.ToPlayerId)).Should().Equal(
            (R(MoveReason.StorageWithdraw), item.Id, (uint?)WriteBehindQueue.StorageOwner, (uint?)null),
            (R(MoveReason.StorageWithdraw), item.Id, (uint?)null, (uint?)PLAYER_ID));
    }

    [Fact]
    public async Task Checkin_ToATakenSlot_OrOutOfTheSize_IsRefused()
    {
        StorageScene();
        var a = await BagItemAsync();
        var b = await BagItemAsync();
        var sword = await BagItemAsync(BIG_SWORD);
        await OpenStorageAsync();
        await CheckinAsync(a, 0);

        await CheckinAsync(b, 0); // taken
        await CheckinAsync(b, 45); // a page the account does not have
        await CheckinAsync(sword, 40); // 3 rows from row 8: leaves the page

        (await StoredAsync()).Should().ContainSingle(x => x.Id == a.Id);
        _player.Inventory.Items.Should().Contain([b, sword]);
    }

    [Fact]
    public async Task Checkin_ATallItemTakesItsRows_AnotherCannotUseThem()
    {
        StorageScene();
        var sword = await BagItemAsync(BIG_SWORD);
        var small = await BagItemAsync();
        await OpenStorageAsync();
        await CheckinAsync(sword, 2);

        await CheckinAsync(small, 12); // 2 + 2 x 5: the third row of the sword

        (await StoredAsync()).Should().ContainSingle(x => x.Id == sword.Id);
        await CheckinAsync(small, 17); // the cell next to it is free
        (await StoredAsync()).Should().HaveCount(2);
    }

    [Fact]
    public async Task Checkin_AnItemTheStorageForbids_IsRefused_WithTheText()
    {
        StorageScene();
        var item = await BagItemAsync(NO_SAFEBOX_ITEM);
        await OpenStorageAsync();

        await CheckinAsync(item, 0);

        (await StoredAsync()).Should().BeEmpty();
        _player.Inventory.Items.Should().Contain(item);
        SentTo<ChatOutcoming>(_player).Should().Contain(x => x.Message == Texts.StorageCannotStore.Format(Language.Pt)
            || x.Message == Texts.StorageCannotStore.Format(Language.En));
    }

    [Fact]
    public async Task Checkin_OfTheEquipment_OrWithAWrongWindow_IsRefused()
    {
        StorageScene();
        var item = await BagItemAsync();
        await OpenStorageAsync();

        await StorageHandler.ExecuteAsync(new GamePacketContext<SafeboxCheckin>(new SafeboxCheckin
        {
            StoragePosition = 0, Window = WindowType.EQUIPMENT, Position = (ushort)item.Position,
        }, _player.Connection), TestContext.Current.CancellationToken);
        await StorageHandler.ExecuteAsync(new GamePacketContext<SafeboxCheckin>(new SafeboxCheckin
        {
            StoragePosition = 0, Window = WindowType.INVENTORY, Position = (ushort)_player.Inventory.Size,
        }, _player.Connection), TestContext.Current.CancellationToken);

        (await StoredAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task Checkout_OfAnEmptySlot_ToATakenCell_OrToTheEquipment_IsRefused()
    {
        StorageScene();
        var item = await BagItemAsync();
        var other = await BagItemAsync();
        await OpenStorageAsync();
        await CheckinAsync(item, 0);

        await CheckoutAsync(5, 30); // empty slot
        await CheckoutAsync(0, (ushort)other.Position); // taken cell
        await CheckoutAsync(0, (ushort)_player.Inventory.Size); // the equipment

        (await StoredAsync()).Should().ContainSingle(x => x.Id == item.Id);
        (await BagRowsAsync()).Should().NotContain(x => x.Id == item.Id);
    }

    [Fact]
    public async Task NoAction_WithTheWindowClosed()
    {
        StorageScene();
        var item = await BagItemAsync();

        await CheckinAsync(item, 0); // never opened

        (await StoredAsync()).Should().BeEmpty();
        _player.Inventory.Items.Should().Contain(item);
    }

    // ---- the database says no

    [Fact]
    public async Task Checkin_TheDatabaseRefuses_NothingMoves()
    {
        StorageScene();
        var item = await BagItemAsync(VNUM, 3);
        await OpenStorageAsync();
        await FailOnAsync("INSERT StorageItems");

        await CheckinAsync(item, 4);

        await StopFailingAsync();
        (await StoredAsync()).Should().BeEmpty();
        (await BagRowsAsync()).Should().ContainSingle(x => x.Id == item.Id).Which.Count.Should().Be(3);
        _player.Inventory.Items.Should().Contain(item, "memory has what the database has");
        SentTo<SafeboxSetItem>(_player).Should().BeEmpty();
    }

    [Fact]
    public async Task Checkout_TheDatabaseRefuses_TheItemStaysInTheStorage()
    {
        StorageScene();
        var item = await BagItemAsync(VNUM, 3);
        await OpenStorageAsync();
        await CheckinAsync(item, 4);
        await FailOnAsync("INSERT Items");

        await CheckoutAsync(4, 10);

        await StopFailingAsync();
        (await StoredAsync()).Should().ContainSingle(x => x.Id == item.Id);
        (await BagRowsAsync()).Should().BeEmpty();
        _player.Inventory.Items.Should().NotContain(x => x.Id == item.Id);
    }

    // ---- one thing at a time

    [Fact]
    public async Task WhileACheckinWaitsForTheDatabase_NothingElseMovesTheItem_NorTheStorage()
    {
        StorageScene();
        var item = await BagItemAsync();
        var second = await BagItemAsync();
        await OpenStorageAsync();
        var hold = HoldWrites("DELETE", "Items");

        var first = CheckinAsync(item, 0);
        await ReachedAsync(hold);
        await CheckinAsync(second, 1); // one action at a time
        _player.IsHeld(item).Should().BeTrue("the bag cannot drop, sell or move it meanwhile");
        hold.Gate.Set();
        await first;

        (await StoredAsync()).Should().ContainSingle(x => x.Id == item.Id);
        (await BagRowsAsync()).Should().ContainSingle(x => x.Id == second.Id);
    }

    [Fact]
    public async Task TheWindowClosesWhileTheWriteWaits_TheItemIsStillInExactlyOnePlace()
    {
        StorageScene();
        var item = await BagItemAsync(VNUM, 4);
        await OpenStorageAsync();
        var hold = HoldWrites("DELETE", "Items");

        var first = CheckinAsync(item, 0);
        await ReachedAsync(hold);
        _player.Storage.Close(_player); // a warp, a death or a logout
        hold.Gate.Set();
        await first;

        (await TotalOfAsync(VNUM)).Should().Be(4);
        (await StoredAsync()).Should().ContainSingle(x => x.Id == item.Id);
        _player.Inventory.Items.Should().NotContain(item);
    }

    // ---- closing

    [Fact]
    public async Task Close_ByTheClientsLine_AnswersWithTheCloseCommand_AndLetsGoOfTheAccount()
    {
        StorageScene();
        await OpenStorageAsync();

        await SayAsync(_player, "/safebox_close");

        _player.Storage.IsActive.Should().BeFalse();
        SentTo<ChatOutcoming>(_player).Should().Contain(x =>
            x.MessageType == ChatMessageType.COMMAND && x.Message == "CloseSafebox");
    }

    [Fact]
    public async Task Die_ClosesIt()
    {
        StorageScene();
        await OpenStorageAsync();

        _player.Die();

        _player.Storage.IsActive.Should().BeFalse();
    }

    [Fact]
    public async Task Despawn_ClosesIt()
    {
        StorageScene();
        await OpenStorageAsync();

#pragma warning disable VSTHRD103, CA1849
        _player.OnDespawn();
#pragma warning restore VSTHRD103, CA1849

        _player.Storage.IsActive.Should().BeFalse();
    }

    // ---- inside the storage

    [Fact]
    public async Task Move_ToAnEmptyCell_ChangesTheRowOnly()
    {
        StorageScene();
        var item = await BagItemAsync();
        await OpenStorageAsync();
        await CheckinAsync(item, 0);
        await ClearLogAsync();

        await MoveInStorageAsync(0, 9, 1);

        (await StoredAsync()).Should().ContainSingle().Which.Position.Should().Be(9);
        (await LogAsync()).Items.Should().BeEmpty("the item did not change hands");
        SentTo<SafeboxDelItem>(_player).Should().ContainSingle(x => x.Position == 0);
        SentTo<SafeboxSetItem>(_player).Should().Contain(x => x.Position == 9);
    }

    [Fact]
    public async Task Move_ToACellOfAnotherItem_IsRefused()
    {
        StorageScene();
        var a = await BagItemAsync(VNUM, 1);
        var b = await BagItemAsync(WEAPON_A, 1);
        await OpenStorageAsync();
        await CheckinAsync(a, 0);
        await CheckinAsync(b, 1);

        await MoveInStorageAsync(0, 1, 1);

        (await StoredAsync()).Select(x => (x.Id, x.Position)).Should().Equal((a.Id, 0u), (b.Id, 1u));
    }

    [Fact]
    public async Task Move_OfAStackOntoTheSameItem_MergesUpToTheStackLimit_AndKeepsTheTotal()
    {
        StorageScene();
        var a = await BagItemAsync(STACKABLE_ITEM, 150);
        var b = await BagItemAsync(STACKABLE_ITEM, 100);
        await OpenStorageAsync();
        await CheckinAsync(a, 0);
        await CheckinAsync(b, 1);

        await MoveInStorageAsync(1, 0, 100);

        var rows = await StoredAsync();
        rows.Select(x => (x.Position, x.Count)).Should().Equal((0u, (byte)StorageWindow.MaxStack), (1u, (byte)50));
        (await TotalOfAsync(STACKABLE_ITEM)).Should().Be(250);
    }

    [Fact]
    public async Task Move_OfPartOfAStack_ToAnEmptyCell_SplitsIt_AndTheTotalStays()
    {
        StorageScene();
        var a = await BagItemAsync(STACKABLE_ITEM, 10);
        await OpenStorageAsync();
        await CheckinAsync(a, 0);

        await MoveInStorageAsync(0, 5, 4);

        var rows = await StoredAsync();
        rows.Select(x => (x.Position, x.Count)).Should().Equal((0u, (byte)6), (5u, (byte)4));
        rows.Select(x => x.Id).Distinct().Should().HaveCount(2);
        (await TotalOfAsync(STACKABLE_ITEM)).Should().Be(10);
    }

    [Fact]
    public async Task Move_WithACountAboveTheStack_OrToACellTheAccountDoesNotHave_IsRefused()
    {
        StorageScene();
        var a = await BagItemAsync(STACKABLE_ITEM, 10);
        await OpenStorageAsync();
        await CheckinAsync(a, 0);

        await MoveInStorageAsync(0, 5, 11);
        await MoveInStorageAsync(0, 50, 1);

        (await StoredAsync()).Select(x => (x.Position, x.Count)).Should().Equal((0u, (byte)10));
    }

    // ---- another character of the account

    [Fact]
    public async Task AnotherCharacterOfTheAccount_TakesTheItemOut()
    {
        StorageScene();
        await AddPlayerRowAsync(OTHER_PLAYER, "Other");
        var item = await BagItemAsync(VNUM, 9);
        await OpenStorageAsync();
        await CheckinAsync(item, 7);
#pragma warning disable VSTHRD103, CA1849 // the sync one is what closes the window
        _player.OnDespawn(); // logs out
#pragma warning restore VSTHRD103, CA1849

        using var other = SecondCharacter();
        await OpenStorageAsync(other);
        SentTo<SafeboxSetItem>(other).Should().ContainSingle(x => x.Position == 7 && x.ItemId == VNUM && x.Count == 9);
        await CheckoutAsync(7, 0, other);

        (await StoredAsync()).Should().BeEmpty();
        var row = (await BagRowsAsync(OTHER_PLAYER)).Should().ContainSingle().Which;
        (row.Id, row.Count).Should().Be((item.Id, (byte)9));
        (await TotalOfAsync(VNUM)).Should().Be(9);
    }

    [Fact]
    public async Task TheStorage_IsReadFromTheDatabase_ItemsWithBonusesComeBackWhole()
    {
        StorageScene();
        var item = new ItemInstance { ItemId = WEAPON_A, Count = 1 };
        item.Sockets[2] = 123;
        item.Attributes[6] = new ItemAttribute(3, -4);
        (await _player.Inventory.PlaceItemAsync(item)).Should().BeTrue();
        await OpenStorageAsync();
        await CheckinAsync(item, 44);
        _player.Storage.Close(_player);
        _connection.ClearReceivedCalls();

        await OpenStorageAsync();

        var shown = SentTo<SafeboxSetItem>(_player).Should().ContainSingle().Which;
        (shown.Position, shown.Sockets[2], shown.Bonuses[6].BonusId, shown.Bonuses[6].Value)
            .Should().Be(((ushort)44, 123, (byte)3, (short)-4));
    }

    // ---- never lost, never doubled

    /// <summary>
    /// Random check-ins, check-outs and moves, then a window closed in the middle of one and one write the database
    /// refuses: after each step the bag and the storage together hold exactly what went in.
    /// </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
#pragma warning disable CA5394, VSTHRD003 // a seeded random on purpose; the held write is awaited below
    public async Task Property_BagPlusStorage_IsAlwaysWhatWentIn(int seed)
    {
        StorageScene();
        var random = new Random(seed);
        var vnums = new[] { VNUM, WEAPON_A, STACKABLE_ITEM };
        var total = new Dictionary<uint, int> { [VNUM] = 0, [WEAPON_A] = 0, [STACKABLE_ITEM] = 0 };
        for (var i = 0; i < 12; i++)
        {
            var vnum = vnums[random.Next(vnums.Length)];
            var count = (byte)(vnum == STACKABLE_ITEM ? random.Next(1, 120) : 1);
            await BagItemAsync(vnum, count);
            total[vnum] += count;
        }

        await OpenStorageAsync();
        for (var step = 0; step < 40; step++)
        {
            switch (random.Next(3))
            {
                case 0 when _player.Inventory.Items.Count > 0:
                    var item = _player.Inventory.Items.ElementAt(random.Next(_player.Inventory.Items.Count));
                    await CheckinAsync(item, (byte)random.Next(0, 50));
                    break;
                case 1:
                    await CheckoutAsync((byte)random.Next(0, 50), (ushort)random.Next(0, 80));
                    break;
                default:
                    await MoveInStorageAsync((byte)random.Next(0, 50), (byte)random.Next(0, 50), (byte)random.Next(0, 30));
                    break;
            }

            foreach (var (vnum, sum) in total) (await TotalOfAsync(vnum)).Should().Be(sum, $"vnum {vnum} after step {step}");
        }

        // the window closes with a write in the air
        var inBag = _player.Inventory.Items.FirstOrDefault();
        if (inBag is not null)
        {
            var hold = HoldWrites("DELETE", "Items");
            var pending = CheckinAsync(inBag, 49);
            await Task.WhenAny(pending, hold.Started.Task);
            _player.Storage.Close(_player);
            hold.Gate.Set();
            await pending;
            foreach (var (vnum, sum) in total) (await TotalOfAsync(vnum)).Should().Be(sum, $"vnum {vnum} after the close");
        }

        // the database refuses the next one
        await OpenStorageAsync();
        if (_player.Inventory.Items.FirstOrDefault() is { } last)
        {
            await FailOnAsync("INSERT StorageItems");
            await CheckinAsync(last, 48);
            await StopFailingAsync();
            foreach (var (vnum, sum) in total) (await TotalOfAsync(vnum)).Should().Be(sum, $"vnum {vnum} after the refusal");
        }
    }

#pragma warning restore CA5394, VSTHRD003

    [Fact]
    public void TheStorageReasons_HaveTheirNumbers_NeverReused()
    {
        ((short)MoveReason.StorageDeposit).Should().Be(19);
        ((short)MoveReason.StorageWithdraw).Should().Be(20);
    }

    // ---- the password helper

    [Theory]
    [InlineData("1", true)]
    [InlineData("abc123", true)]
    [InlineData("", false)]
    [InlineData("1234567", false)]
    [InlineData("a b", false)]
    [InlineData("a\tb", false)]
    public void Password_IsOneToSixPrintableCharactersWithoutSpaces(string password, bool valid) =>
        StoragePassword.IsValid(password).Should().Be(valid);

    [Fact]
    public void Password_HashIsSalted_AndVerifiesOnlyTheRightOne()
    {
        var one = StoragePassword.Hash("abc123");
        var two = StoragePassword.Hash("abc123");

        one.Should().NotBe(two);
        StoragePassword.Verify(one, "abc123").Should().BeTrue();
        StoragePassword.Verify(one, "abc124").Should().BeFalse();
        StoragePassword.Verify(null, "000000").Should().BeTrue("a new storage has the default one");
        StoragePassword.Verify(null, "abc123").Should().BeFalse();
        StoragePassword.Verify("garbage", "000000").Should().BeFalse();
    }
}
