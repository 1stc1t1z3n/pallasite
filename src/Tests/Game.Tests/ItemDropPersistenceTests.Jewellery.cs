using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Exchange;
using Pallasite.Game;
using Pallasite.Game.Extensions;
using Pallasite.Game.Jewellery;
using Pallasite.Game.PacketHandlers.Game;
using Pallasite.Game.PlayerUtils;
using Xunit;

namespace Game.Tests;

// Refined ore in jewellery (docs/design/items/ore-in-jewellery.md): the use of the diamond and the ore, the bonus, the clock
public partial class ItemDropPersistenceTests
{
    private const int Hour = 3600;
    private const uint MINING_GUIDE = 50600, NO_SUCH_ITEM = 99999;

    private static JewelleryOres Ores(string table = "81002 81004-81005 81006")
    {
        var ores = new JewelleryOres(NullLogger<JewelleryOres>.Instance, Substitute.For<IFileProvider>());
        ores.Set(table);
        return ores;
    }

    private Task UseOnPieceAsync(ItemInstance used, ItemInstance piece, JewelleryOres? ores = null)
    {
        var (sourceWindow, sourcePosition) = _player.ToClientItemPosition(used.Window, used.Position);
        var (targetWindow, targetPosition) = _player.ToClientItemPosition(piece.Window, piece.Position);
        return new ItemUseToItemHandler(_itemManager, _services.GetRequiredService<ItemAttributeTables>(), ores: ores ?? Ores()).ExecuteAsync(new GamePacketContext<ItemUseToItem>(
            new ItemUseToItem { SourceWindow = sourceWindow, SourcePosition = sourcePosition, TargetWindow = targetWindow, TargetPosition = targetPosition }, _connection));
    }

    private async Task<ItemInstance> PieceAsync(uint vnum = BRACELET, int filled = 0, int open = 0, int left = 0)
    {
        var piece = new ItemInstance { ItemId = vnum, Count = 1, Sockets = [filled, open, left] };
        (await _player.Inventory.PlaceItemAsync(piece)).Should().BeTrue();
        return piece;
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(50, true)]
    [InlineData(51, false)]
    public async Task ADiamond_OpensAPlaceHalfTheTime_AndIsLostEitherWayAsync(int roll, bool opens)
    {
        Spawned();
        var piece = await PieceAsync();
        var diamond = await GiveAsync(DIAMOND);
        _player.RollInclusive = (_, _) => roll;

        await UseOnPieceAsync(diamond, piece);

        piece.Sockets.Should().Equal(0, opens ? 1 : 0, 0);
        _player.Inventory.Items.Should().Contain(piece).And.NotContain(diamond);
        Sockets(await RowAsync(piece)).Should().Equal(piece.Sockets);
        Said(opens ? Texts.Jewellery.PlaceOpened : Texts.Jewellery.PlaceFailed).Should().BeTrue();
    }

    [Theory]
    [InlineData(0, 90, true, 24)]
    [InlineData(0, 91, false, 0)]
    [InlineData(1, 80, true, 12)]
    [InlineData(1, 81, false, 5)]
    [InlineData(2, 70, true, 6)]
    [InlineData(2, 71, false, 5)]
    public async Task AnOre_GoesInByItsPlace_AFailureLosesOnlyTheOre_AndANewOneStartsTheClockAsync(int filled, int roll, bool goes, int hours)
    {
        Spawned();
        var piece = await PieceAsync(filled: filled, open: 3, left: filled == 0 ? 0 : 5 * Hour);
        var ore = await GiveAsync(COPPER_ORE);
        _player.RollInclusive = (_, _) => roll;

        await UseOnPieceAsync(ore, piece);

        piece.Sockets.Should().Equal(filled + (goes ? 1 : 0), 3, hours * Hour);
        _player.Inventory.Items.Should().Contain(piece).And.NotContain(ore);
        Said(goes ? Texts.Jewellery.OreIn : Texts.Jewellery.OreFailed).Should().BeTrue();
    }

    public enum Refused { NotJewellery, Timed, Worn, AllOpen, Full, NoOpenPlace, WrongOre, NoTable }

    [Theory]
    [InlineData(Refused.NotJewellery)]
    [InlineData(Refused.Timed)]
    [InlineData(Refused.Worn)]
    [InlineData(Refused.AllOpen)]
    [InlineData(Refused.Full)]
    [InlineData(Refused.NoOpenPlace)]
    [InlineData(Refused.WrongOre)]
    [InlineData(Refused.NoTable)]
    public async Task ARefusedUse_KeepsTheItemAndThePieceAsync(Refused what)
    {
        Spawned();
        var piece = await PieceAsync(what switch { Refused.NotJewellery => WEAPON_A, Refused.Timed => TIMED_BRACELET, _ => BRACELET },
            filled: what == Refused.Full ? 3 : 0, open: what is Refused.NoOpenPlace ? 0 : 3, left: what == Refused.Full ? Hour : 0);
        var used = await GiveAsync(what switch { Refused.AllOpen or Refused.Timed => DIAMOND, Refused.WrongOre => JADE_ORE, _ => COPPER_ORE });
        if (what == Refused.Worn) await UseAsync(piece);
        int[] before = [.. piece.Sockets];
        _player.RollInclusive = (min, _) => min;

        await UseOnPieceAsync(used, piece, what == Refused.NoTable ? Ores("") : null);

        piece.Sockets.Should().Equal(before);
        _player.Inventory.Items.Should().Contain(used);
        Said(what switch
        {
            Refused.NotJewellery or Refused.Timed => Texts.Jewellery.NotJewellery,
            Refused.Worn => Texts.Jewellery.TakeOffFirst,
            Refused.AllOpen => Texts.Jewellery.AllPlacesOpen,
            Refused.Full => Texts.Jewellery.Full,
            Refused.NoOpenPlace => Texts.Jewellery.NoOpenPlace,
            _ => Texts.Jewellery.WrongOre,
        }).Should().BeTrue();
    }

    [Fact]
    public async Task AFullPiece_WornFor42Hours_LosesItsOresOneByOne_AndKeepsThePlacesAsync()
    {
        var map = Spawned();
        var piece = await PieceAsync(filled: 3, open: 3, left: 6 * Hour);
        await UseAsync(piece);
        _player.GetBonus(EApplyType.MAX_HP).Should().Be(180 + 72);
        _player.GetBonus(EApplyType.SKILL).Should().Be(0, "a skill apply is no bonus");
        Tick(map, TimeSpan.FromSeconds(1));

        Tick(map, TimeSpan.FromHours(6) - TimeSpan.FromSeconds(2));
        piece.Sockets[0].Should().Be(3);
        Tick(map, TimeSpan.FromSeconds(1));
        piece.Sockets.Should().Equal(2, 3, 12 * Hour);
        _player.GetBonus(EApplyType.MAX_HP).Should().Be(180 + 36);
        Sockets(await RowAsync(piece)).Should().Equal(2, 3, 12 * Hour);
        Said(Texts.Jewellery.OreSpent, "Bracelet").Should().BeTrue();

        Tick(map, TimeSpan.FromHours(12));
        piece.Sockets.Should().Equal(1, 3, 24 * Hour);
        _player.GetBonus(EApplyType.MAX_HP).Should().Be(180 + 18);

        Tick(map, TimeSpan.FromHours(24));
        piece.Sockets.Should().Equal(0, 3, 0);
        _player.GetBonus(EApplyType.MAX_HP).Should().Be(180);
    }

    [Fact]
    public async Task TheClock_RunsOnlyWhileWorn_AndATakeOffAndAPutOnLoseNothingAsync()
    {
        var map = Spawned();
        var piece = await PieceAsync(filled: 1, open: 1, left: 1000);
        Tick(map, TimeSpan.FromSeconds(100));
        piece.Sockets[2].Should().Be(1000, "in the bag it stands still");

        await UseAsync(piece); // on
        Tick(map, TimeSpan.FromSeconds(100));
        piece.Sockets[2].Should().Be(900);
        _time.Advance(TimeSpan.FromSeconds(10.5));
        await UseAsync(piece); // off: the started second is taken whole
        piece.Sockets[2].Should().Be(889);
        Sockets(await RowAsync(piece)).Should().Equal(1, 1, 889);

        Tick(map, TimeSpan.FromHours(1));
        await UseAsync(piece);
        piece.Sockets[2].Should().Be(889);
    }

    /// <summary>A piece with a time limit keeps its end in the first socket: it must not read as three ores</summary>
    [Fact]
    public async Task ATimedPiece_GetsNoOreBonus_AndNoOreClockAsync()
    {
        var map = Spawned();
        var end = (int)UnixNow + 100 * Hour;
        var piece = await PieceAsync(TIMED_BRACELET, filled: end);
        await UseAsync(piece);
        Tick(map, TimeSpan.FromHours(7));

        _player.GetBonus(EApplyType.MAX_HP).Should().Be(180);
        piece.Sockets.Should().Equal(end, 0, 0);
    }

    /// <summary>A bound diamond or ore must not end in a piece that can change hands (nothing lets a bound material into an upgrade's result either way)</summary>
    [Theory]
    [InlineData(DIAMOND, false, true)]
    [InlineData(COPPER_ORE, false, true)]
    [InlineData(COPPER_ORE, true, false)] // on a bound piece it stays with its owner
    public async Task ABoundDiamondOrOre_IsNotUsedOnAPieceThatIsFreeToTradeAsync(uint vnum, bool boundPiece, bool refused)
    {
        Spawned();
        var piece = await PieceAsync(open: 1);
        piece.Bound = boundPiece;
        var used = await GiveAsync(vnum);
        used.Bound = true;
        _player.RollInclusive = (min, _) => min;

        await UseOnPieceAsync(used, piece);

        _player.Inventory.Items.Contains(used).Should().Be(refused);
        Said(Texts.Jewellery.Bound).Should().Be(refused);
        if (refused) piece.Sockets.Should().Equal(0, 1, 0);
    }

    [Theory]
    [InlineData(2, 1, 100)] // more places filled than open
    [InlineData(4, 4, 100)]
    [InlineData(0, 4, 0)]
    [InlineData(-1, 1, 0)]
    [InlineData(1, 1, 24 * Hour + 1)] // above the time of one ore
    [InlineData(3, 3, 6 * Hour + 1)]
    [InlineData(1, 1, 0)]
    [InlineData(0, 1, 500)]
    public async Task SocketsTheServerDidNotWrite_ReadAsNoneAsync(int filled, int open, int left)
    {
        var map = Spawned();
        var piece = await PieceAsync(filled: filled, open: open, left: left);
        var ore = await GiveAsync(COPPER_ORE);
        _player.RollInclusive = (min, _) => min;

        await UseOnPieceAsync(ore, piece);
        Said(Texts.Jewellery.NoOpenPlace).Should().BeTrue("no place reads as open");
        _player.Inventory.Items.Should().Contain(ore);
        await UseAsync(piece);
        Tick(map, TimeSpan.FromSeconds(10));

        _player.GetBonus(EApplyType.MAX_HP).Should().Be(180);
        piece.Sockets.Should().Equal(filled, open, left);
    }

    /// <summary>The time left is in the row when a piece is dragged off, and when another takes its place</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task APieceDraggedOffOrSwapped_HasItsTimeWrittenAsync(bool swapped)
    {
        var map = Spawned();
        var piece = await PieceAsync(filled: 1, open: 1, left: 1000);
        var other = await PieceAsync(BRACELET_UP);
        await UseAsync(piece);
        var worn = piece.Position;
        Tick(map, TimeSpan.Zero);
        _time.Advance(TimeSpan.FromSeconds(100));

        if (swapped)
        {
            await UseAsync(other);
        }
        else
        {
            var (window, position) = _player.ToClientItemPosition(WindowType.INVENTORY, worn);
            await new ItemMoveHandler(NullLogger<ItemMoveHandler>.Instance).ExecuteAsync(new GamePacketContext<ItemMove>(
                new ItemMove { FromWindow = window, FromPosition = position, ToWindow = WindowType.INVENTORY, ToPosition = 20 }, _connection), TestContext.Current.CancellationToken);
        }

        piece.Position.Should().NotBe(worn);
        Sockets(await RowAsync(piece)).Should().Equal(1, 1, 900);
    }

    [Theory]
    [InlineData(MINING_GUIDE, "81002 81004-81005", null)]
    [InlineData(0, "81002 81004", null)]
    [InlineData(MINING_GUIDE, "81001 81004", "81001")] // a diamond is no ore
    [InlineData(MINING_GUIDE, "81002 19", "19")] // a weapon is no piece
    [InlineData(MINING_GUIDE, "81002 81006", "81006")] // nor is a piece with a time limit
    [InlineData(MINING_GUIDE, "81002 90000-90009", "90000-90009")] // nothing there
    [InlineData(NO_SUCH_ITEM, "81002 81004", "MiningGuideId")]
    [InlineData(50301, "81002 81004", "MiningGuideId")] // a Leadership book's number
    [InlineData(50312, "81002 81004", "MiningGuideId")] // a language book's number
    [InlineData(81002, "81002 81004", "MiningGuideId")] // an ore's number
    public void TheLoadSaysWhatIsWrong(uint guide, string table, string? said)
    {
        var problems = Ores(table).Problems(_itemManager, new SkillsOptions { MiningGuideId = guide });
        if (said is null) problems.Should().BeEmpty();
        else problems.Should().ContainSingle().Which.Should().Contain(said);
    }

    [Fact]
    public async Task AtLogout_TheTimeWornIsSavedAsync()
    {
        var map = Spawned();
        var piece = await PieceAsync(filled: 2, open: 2, left: 1000);
        await UseAsync(piece);
        _time.Advance(TimeSpan.FromSeconds(300));

        await _player.OnDespawnAsync();

        Sockets(await RowAsync(piece)).Should().Equal(2, 2, 700);
    }

    [Fact]
    public async Task ATradedPiece_GoesWithItsOresAndTheirTimeAsync()
    {
        await GetReadyToTradeAsync();
        var piece = await HoldAsync(_player, BRACELET);
        (piece.Sockets[0], piece.Sockets[1], piece.Sockets[2]) = (2, 3, 1234);
        await Queue.FlushAsync();
        await StartTradeAsync();
        await OfferAsync(_player, piece, 0);
        await BothAcceptAsync();

        _other.Inventory.Items.Should().ContainSingle(x => x.Id == piece.Id).Which.Sockets.Should().Equal(2, 3, 1234);
    }

    /// <summary>A success and a failure that only lowers keep the three values; a destroyed piece takes them with it (the upgrade's own tests)</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnUpgrade_OrALowering_KeepsTheOresAsync(bool lowered)
    {
        Spawned();
        var piece = await PieceAsync(lowered ? BRACELET_UP : BRACELET, filled: 2, open: 3, left: 500);

        await _player.RefineAsync([], piece, lowered ? BRACELET : BRACELET_UP, destroy: false, gold: 0, failed: lowered);

        piece.ItemId.Should().Be(lowered ? BRACELET : BRACELET_UP);
        piece.Sockets.Should().Equal(2, 3, 500);
    }

    [Theory]
    [InlineData(5, 1, 6)]
    [InlineData(5, 2, 7)]
    [InlineData(5, 3, 8)]
    [InlineData(180, 1, 198)]
    [InlineData(180, 2, 216)]
    [InlineData(180, 3, 252)]
    [InlineData(19, 1, 20)] // 1.9 cut down to 1
    [InlineData(-10, 3, -10)] // a penalty is not made worse
    [InlineData(50, 0, 50)]
    public void TheBonus_Table(int value, int filled, int expected) => (value + JewelleryRules.Extra(value, filled)).Should().Be(expected);

    [Theory]
    [InlineData(3, 6 * Hour, 1, 3, 6 * Hour - 1)]
    [InlineData(3, 6 * Hour, 6 * Hour, 2, 12 * Hour)]
    [InlineData(3, 6 * Hour, 18 * Hour, 1, 24 * Hour)]
    [InlineData(3, 6 * Hour, 42 * Hour - 1, 1, 1)]
    [InlineData(3, 6 * Hour, 42 * Hour, 0, 0)]
    [InlineData(1, 10, 1000, 0, 0)]
    [InlineData(0, 0, 100, 0, 0)]
    public void TheClock_Table(int filled, int left, int seconds, int filledAfter, int leftAfter) =>
        JewelleryRules.Run(filled, left, seconds).Should().Be((filledAfter, leftAfter));

    [Theory]
    [InlineData("81002", false)]
    [InlineData("copper 81004", false)]
    [InlineData("81002 81005-81004", false)]
    [InlineData("81002 81004-x", false)]
    [InlineData("# nothing\n\n81002 81004-81005 81006 # copper\n", true)]
    public void TheTableOfOres_IsReadOrRefused(string text, bool read) => JewelleryOres.TryParse(text, out _, out _).Should().Be(read);
}
