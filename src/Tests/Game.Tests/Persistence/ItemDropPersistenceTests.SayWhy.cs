using AwesomeAssertions;
using NSubstitute;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Sash;
using Pallasite.Game;
using Pallasite.Game.PacketHandlers.Game;
using Pallasite.Game.World;
using Pallasite.Game.World.Entities;
using Xunit;

namespace Game.Tests;

/// <summary>An action that does nothing says why, once a second at most (docs/design/client/why-not-now.md, "What is said")</summary>
public partial class ItemDropPersistenceTests
{
    private const uint PIECE = 19_700; // what a case wants to wear

    private ushort WornAt(EquipmentSlot slot) => (ushort)(_player.Inventory.Size + (ushort)slot);

    /// <summary>A trade that only stands there: with whom and what does not matter here</summary>
    private static Pallasite.Game.PlayerUtils.Trade SomeTrade() =>
        (Pallasite.Game.PlayerUtils.Trade)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(Pallasite.Game.PlayerUtils.Trade));

    private int Heard(Text text) => Said().Count(x => x.Is(text));

    private async Task WearAsync(uint vnum, EquipmentSlot slot)
    {
        var item = new ItemInstance { ItemId = vnum, Count = 1 };
        await _player.SetItemAsync(item, WindowType.INVENTORY, WornAt(slot));
        _player.Inventory.EquipmentWindow.GetItem(slot).Should().BeSameAs(item);
    }

    private void PieceIs(uint antiFlags = 0, params ItemLimitData[] limits) => _itemManager.GetItem(PIECE).Returns(new ItemData
    {
        Id = PIECE, Size = 1, Type = (byte)EItemType.WEAPON, WearFlags = (uint)EWearFlags.WEAPON, AntiFlags = antiFlags, Limits = [.. limits], Values = [0, 0, 0, 1, 2, 0],
    });

    [Theory]
    [InlineData("class", false)]
    [InlineData("class", true)]
    [InlineData("sex", false)]
    [InlineData("sex", true)]
    [InlineData("level", false)]
    [InlineData("level", true)]
    [InlineData("stats", false)]
    [InlineData("stats", true)]
    [InlineData("costume", false)]
    [InlineData("costume", true)]
    public async Task APieceHeMayNotWear_SaysWhatHeLacks_DraggedOrUsedAsync(string lacks, bool used)
    {
        if (lacks == "class") PieceIs((uint)_player.AntiFlagClass);
        else if (lacks == "sex") PieceIs((uint)_player.AntiFlagGender);
        else if (lacks == "level") PieceIs(0, new ItemLimitData { Type = (byte)ELimitType.LEVEL, Value = 90 });
        else if (lacks == "stats") PieceIs(0, new ItemLimitData { Type = (byte)ELimitType.STR, Value = 90 });
        else PieceIs();
        if (lacks == "costume")
        {
            await WearAsync(WEAPON_A, EquipmentSlot.WEAPON);
            await WearAsync(SWORD_COSTUME, EquipmentSlot.COSTUME_WEAPON);
        }

        var piece = await HoldAsync(_player, PIECE);
        var cell = piece.Position;

        if (used) await UseAsync(piece);
        else await MoveAsync(_player, piece, WornAt(EquipmentSlot.WEAPON));

        Said().Should().ContainSingle().Which.Is(lacks switch
        {
            "class" => Texts.Items.OtherClass,
            "sex" => Texts.Items.OtherSex,
            "level" => Texts.Items.LevelTooLow,
            "stats" => Texts.Items.StatsTooLow,
            _ => Texts.Items.WeaponCostumeFirst,
        }).Should().BeTrue();
        piece.Position.Should().Be(cell);
    }

    [Fact]
    public async Task APlaceThatIsTaken_IsTold_OnTheBodyAndInTheBagAsync()
    {
        PieceIs();
        await WearAsync(WEAPON_A, EquipmentSlot.WEAPON);
        var (piece, other) = (await HoldAsync(_player, PIECE), await HoldAsync(_player, WEAPON_A));

        await MoveAsync(_player, piece, WornAt(EquipmentSlot.WEAPON));
        await MoveAsync(_player, piece, (ushort)other.Position);

        Heard(Texts.Items.PlaceTaken).Should().Be(1);
        Heard(Texts.Items.NoRoomThere).Should().Be(1);
    }

    /// <summary>A place that is for another kind of item, and an item let go where it was: nothing to say</summary>
    [Fact]
    public async Task APlaceOfAnotherKind_AndItsOwnPlace_AreSilentAsync()
    {
        PieceIs();
        var piece = await HoldAsync(_player, PIECE);

        await MoveAsync(_player, piece, WornAt(EquipmentSlot.HEAD));
        await MoveAsync(_player, piece, (ushort)piece.Position);

        Said().Should().BeEmpty();
    }

    [Fact]
    public async Task AKeyHeldDown_ReadsEachTextOnceASecondAsync()
    {
        PieceIs(0, new ItemLimitData { Type = (byte)ELimitType.LEVEL, Value = 90 });
        var (piece, other) = (await HoldAsync(_player, PIECE), await HoldAsync(_player, WEAPON_A));

        for (var i = 0; i < 20; i++)
        {
            await MoveAsync(_player, piece, WornAt(EquipmentSlot.WEAPON));
            await MoveAsync(_player, piece, (ushort)other.Position);
        }

        (Heard(Texts.Items.LevelTooLow), Heard(Texts.Items.NoRoomThere)).Should().Be((1, 1));
        _time.Advance(TimeSpan.FromSeconds(1));
        await MoveAsync(_player, piece, WornAt(EquipmentSlot.WEAPON));
        Heard(Texts.Items.LevelTooLow).Should().Be(2);
    }

    [Theory]
    [InlineData("move")]
    [InlineData("drop")]
    [InlineData("destroy")]
    public async Task TheWeaponUnderAWeaponCostume_SaysThatTheCostumeComesFirstAsync(string how)
    {
        await WearAsync(WEAPON_A, EquipmentSlot.WEAPON);
        await WearAsync(SWORD_COSTUME, EquipmentSlot.COSTUME_WEAPON);
        var weapon = _player.Inventory.EquipmentWindow.Weapon!;
        _player.Map = Substitute.For<IMap>();

        if (how == "move") await MoveAsync(_player, weapon, 0);
        else if (how == "drop") await _player.DropItemAsync(weapon, 1);
        else
        {
            await new ItemDestroyHandler().ExecuteAsync(new GamePacketContext<ItemDestroy>(
                new ItemDestroy { Window = WindowType.INVENTORY, Position = (ushort)weapon.Position }, _connection), TestContext.Current.CancellationToken);
        }

        Said().Should().ContainSingle().Which.Is(Texts.Items.WeaponCostumeFirst).Should().BeTrue();
        _player.Inventory.EquipmentWindow.Weapon.Should().BeSameAs(weapon);
    }

    /// <summary>Used while something has it: the item itself, or the worn one that would come off</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnItemThatIsBusy_SaysSo_WhenUsedAsync(bool worn)
    {
        PieceIs();
        await WearAsync(WEAPON_A, EquipmentSlot.WEAPON);
        var piece = await HoldAsync(_player, PIECE);
        _player.Bag.Mark(worn ? _player.Inventory.EquipmentWindow.Weapon! : piece);

        await UseAsync(piece);

        Said().Should().ContainSingle().Which.Is(Texts.Items.ItemInUse).Should().BeTrue();
    }

    [Fact]
    public async Task AnItemWhoseTimeEnded_SaysSo_WhenUsedAsync()
    {
        var costume = await HoldAsync(_player, TIMED_COSTUME);
        costume.Sockets[0] = 1; // long ago
        var proto = _itemManager.GetItem(TIMED_COSTUME)!;
        proto.TranslatedName = "Trapo";
        _itemManager.GetItem(TIMED_COSTUME).Returns(proto);
        _player.IsExpired(costume).Should().BeTrue();

        await UseAsync(costume);

        Said().Should().ContainSingle().Which.Should().Be("Trapo chegou ao fim.");
    }

    /// <summary>The text of a box that cannot be opened now</summary>
    [Fact]
    public async Task ABoxAskedWhileAWriteWaits_SaysThatTheRequestIsNotDoneAsync()
    {
        var box = await BoxAsync();
        _player.RewardPending = true;

        (await _player.OpenBoxAsync(box, Group(Pallasite.Game.Drops.BoxRule.Special, new Pallasite.Game.Drops.BoxEntry(Pallasite.Game.Drops.BoxKind.Item, PRIZE, 1, 1))))
            .Should().Be(PlayerEntity.BoxResult.Unavailable);

        _player.WhyNoBox.Should().BeSameAs(Texts.Refusal.Pending);
        _player.RewardPending = false;
    }

    [Theory]
    [InlineData("yang")]
    [InlineData("trade")]
    [InlineData("free")]
    public async Task AShopOfAPlayer_ClickedWhileBusy_SaysWhyAsync(string state)
    {
        await GetReadyToSellAsync();
        await ShopOfAsync(_other, (await HoldAsync(_other), 100));
        _connection.ClearReceivedCalls();
        if (state == "yang") _player.BeginYang();
        else if (state == "trade") _player.Trade = SomeTrade();

        await VisitAsync(_player, _other);

        if (state == "free") Said().Should().BeEmpty();
        else Said().Should().ContainSingle().Which.Is(state == "yang" ? Texts.Refusal.Pending : Texts.Refusal.Trade).Should().BeTrue();
        (_player.Visiting is not null).Should().Be(state == "free");
        _player.Trade = null;
        if (state == "yang") _player.EndYang();
    }

    /// <summary>Busy or not, a click on somebody he does not see tells nothing</summary>
    [Fact]
    public async Task AShopOfAHiddenPlayer_ClickedWhileBusy_TellsNothingAsync()
    {
        await GetReadyToSellAsync();
        await ShopOfAsync(_other, (await HoldAsync(_other), 100));
        _connection.ClearReceivedCalls();
        _other.AddAffect(9_001, EApplyType.NONE, 0, (uint)Pallasite.API.Game.Types.Skills.EAffectFlags.EUNHYUNG, 3600, 0, evenIfZero: true);
        _other.Hidden.Should().BeTrue();
        _player.BeginYang();

        await VisitAsync(_player, _other);

        Said().Should().BeEmpty();
        _player.EndYang();
    }

    [Theory]
    [InlineData("before")]
    [InlineData("while it is read")]
    [InlineData("far")]
    public async Task TheStorage_ClosedAfterThePassword_SaysWhyAsync(string when)
    {
        StorageScene();
        await OpenStorageAsync(password: "111111"); // wrong once: the next good password has a count to clear, a write that can wait
        _time.Advance(TimeSpan.FromSeconds(11));
        _connection.ClearReceivedCalls();
        _player.Storage.Open(_player, _keeper);
        var hold = when == "while it is read" ? HoldWrites("UPDATE", "AccountStorages") : null;
        if (when == "before") _player.BeginYang();
        else if (when == "far") _keeper.PositionX.Returns(50_000);

        var said = SayAsync(_player, "/safebox_password 000000");
        if (hold is not null)
        {
            await ReachedAsync(hold);
            _player.BeginYang();
            hold.Gate.Set();
        }

        await said;

        _player.Storage.IsActive.Should().BeFalse();
        Said().Where(x => x.Is(when == "far" ? Texts.Refusal.TooFar : Texts.Refusal.Pending)).Should().ContainSingle();
        if (when != "far") _player.EndYang();
    }

    [Fact]
    public async Task TheStorage_WithNoRoomInThePlace_SaysSoAsync()
    {
        StorageScene();
        await OpenStorageAsync();
        var (first, second) = (await BagItemAsync(BIG_SWORD), await BagItemAsync(BIG_SWORD));
        await CheckinAsync(first, 0);

        await CheckinAsync(second, 5); // the cell below the top of the first
        Heard(Texts.Items.NoRoomThere).Should().Be(1);
        _time.Advance(TimeSpan.FromSeconds(1));
        await CheckoutAsync(0, (ushort)second.Position);
        Heard(Texts.Items.NoRoomThere).Should().Be(2);
        _time.Advance(TimeSpan.FromSeconds(1));
        await MoveInStorageAsync(0, (byte)(5 * _player.Storage.Rows - 1), 1); // it would pass the bottom
        Heard(Texts.Items.NoRoomThere).Should().Be(3);

        (await StoredAsync()).Should().ContainSingle().Which.Position.Should().Be(0);
    }

    [Theory]
    [InlineData("buy")]
    [InlineData("sell")]
    [InlineData("open")]
    [InlineData("open in a trade")]
    public async Task TheShopOfAnNpc_SaysWhyItDoesNothingAsync(string what)
    {
        var item = await GiveStackAsync(1);
        var (shop, npc) = OpenShopAtNpc();
        _player.SetPoint(EPoint.GOLD, 1000);
        if (what == "open in a trade") _player.Trade = SomeTrade();
        else npc.PositionX.Returns(50_000);

        if (what == "buy") await shop.BuyAsync(_player, 0, 1);
        else if (what == "sell") await shop.SellAsync(_player, (byte)item.Position);
        else shop.Open(_player, 77);

        Said().Should().ContainSingle().Which.Is(what == "open in a trade" ? Texts.Refusal.Trade : Texts.Refusal.TooFar).Should().BeTrue();
        _player.GetPoint(EPoint.GOLD).Should().Be(1000);
        _player.Trade = null;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheSashWindow_SaysWhyItRefusesAsync(bool dialog)
    {
        OpenSashWindow(combination: true);
        var sash = await GiveAsync(SASH_1, 1);
        if (dialog) _player.CurrentQuest = Substitute.For<IQuest>();
        else _sashNpc.PositionX.Returns(50_000);

        await SashAsync(SashAction.Add, sash);
        await SashAsync(SashAction.Refine);

        Said().Should().ContainSingle().Which.Is(dialog ? Texts.Refusal.Window : Texts.Refusal.TooFar).Should().BeTrue();
        _player.CurrentQuest = null;
    }

    [Fact]
    public async Task AKeyOfADungeon_MovedInTheBag_SaysThatItStaysAsync()
    {
        var key = await HoldAsync(_player, WEAPON_A);
        key.IsKey = true;

        await MoveAsync(_player, key, (ushort)(key.Position + 1));

        Said().Should().ContainSingle().Which.Is(Texts.Dungeons.KeyStays).Should().BeTrue();
        key.IsKey = false;
    }
}
