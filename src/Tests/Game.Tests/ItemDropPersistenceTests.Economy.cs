using AwesomeAssertions;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Packets.Exchange;
using Xunit;

namespace Game.Tests;

/// <summary>
/// The economy meter (BAL-07): what a batch makes and destroys, counted when it is committed. The counters are process
/// wide, so each test looks at the change in the reasons its flow uses (a test of this class never runs beside another of it).
/// </summary>
public partial class ItemDropPersistenceTests
{
    private readonly record struct Snapshot(long YangIn, long YangOut, long ItemsIn, long ItemsOut)
    {
        public static Snapshot Of(MoveReason reason) => new(EconomyMeter.Total(true, true, reason),
            EconomyMeter.Total(true, false, reason), EconomyMeter.Total(false, true, reason), EconomyMeter.Total(false, false, reason));

        public static Snapshot operator -(Snapshot a, Snapshot b) =>
            new(a.YangIn - b.YangIn, a.YangOut - b.YangOut, a.ItemsIn - b.ItemsIn, a.ItemsOut - b.ItemsOut);
    }

    [Fact]
    public async Task Meter_ShopBuy_MakesTheItemAndDestroysTheYangAsync()
    {
        var (shop, _) = OpenShopAtNpc();
        _player.SetPoint(EPoint.GOLD, 100);
        await ClearLogAsync();
        var before = Snapshot.Of(MoveReason.ShopBought);

        await shop.BuyAsync(_player, 0, 1);
        await Queue.FlushAsync();

        (Snapshot.Of(MoveReason.ShopBought) - before).Should().Be(new Snapshot(0, 10, 1, 0));
    }

    [Fact]
    public async Task Meter_YangDroppedAndPickedUp_AreNeitherMadeNorDestroyedAsync()
    {
        _player.Map = NewMap();
        _player.SetPoint(EPoint.GOLD, 1_000);
        await ClearLogAsync();
        var before = (Snapshot.Of(MoveReason.YangDropped), Snapshot.Of(MoveReason.YangPickedUp));

        await _player.DropGoldAsync(300);
        await _player.PickupAsync(Ground(new ItemInstance { ItemId = 1 }, 300));
        await Queue.FlushAsync();

        (Snapshot.Of(MoveReason.YangDropped) - before.Item1).Should().Be(default(Snapshot));
        (Snapshot.Of(MoveReason.YangPickedUp) - before.Item2).Should().Be(default(Snapshot));
    }

    [Fact]
    public async Task Meter_ATradeOfYangAndItems_IsNeitherMadeNorDestroyedAsync()
    {
        await GetReadyToTradeAsync(gold: 1_000, otherGold: 200);
        var sword = await HoldAsync(_player, WEAPON_A);
        await StartTradeAsync();
        await OfferAsync(_player, sword, 0);
        await SendAsync(_player, ExchangeAction.GoldAdd, 300);
        await SendAsync(_other, ExchangeAction.GoldAdd, 50);
        await Queue.FlushAsync();
        var before = Snapshot.Of(MoveReason.Trade);

        await BothAcceptAsync();
        await Queue.FlushAsync();

        TradeIsOver();
        (Snapshot.Of(MoveReason.Trade) - before).Should().Be(default(Snapshot));
    }

    [Fact]
    public void Meter_CountsByReason_AndASignTellsMadeFromDestroyed()
    {
        var before = Snapshot.Of(MoveReason.Quest);

        EconomyMeter.Yang(MoveReason.Quest, 500);
        EconomyMeter.Yang(MoveReason.Quest, -200);
        EconomyMeter.Items(MoveReason.Quest, 3);
        EconomyMeter.Items(MoveReason.Quest, 0);

        (Snapshot.Of(MoveReason.Quest) - before).Should().Be(new Snapshot(500, 200, 3, 0));
    }

    [Fact]
    public void Meter_TheMoveOnlyReasonsAndTheTransfersAreKnownBeforeTheCount()
    {
        EconomyMeter.IsMoveOnly(MoveReason.PickedUp).Should().BeTrue();
        EconomyMeter.IsMoveOnly(MoveReason.YangDropped).Should().BeTrue();
        EconomyMeter.IsMoveOnly(MoveReason.StackSplit).Should().BeTrue();
        EconomyMeter.IsMoveOnly(MoveReason.StorageWithdraw).Should().BeTrue();
        EconomyMeter.IsMoveOnly(MoveReason.MobDrop).Should().BeFalse();
        EconomyMeter.IsTransfer(MoveReason.Trade).Should().BeTrue();
        EconomyMeter.IsTransfer(MoveReason.PrivateShop).Should().BeTrue();
        EconomyMeter.IsTransfer(MoveReason.ShopBought).Should().BeFalse();
    }

    [Fact]
    public async Task Meter_AnItemOneOnTheGround_IsYang_ForTheTimeItExpires()
    {
        var map = NewMap();
        _player.Map = map;
        var before = Snapshot.Of(MoveReason.GroundExpired);

        map.AddGroundItem(new ItemInstance { ItemId = 1, Count = 7 }, 0, 0, 7);
        Tick(map, TimeSpan.FromMinutes(5));
        await Queue.FlushAsync();

        (Snapshot.Of(MoveReason.GroundExpired) - before).Should().Be(new Snapshot(0, 7, 0, 0));
    }

    [Fact]
    public async Task Meter_ASplitAndAJoin_ChangeNothing()
    {
        var a = await StackOfAsync(20);
        await Queue.FlushAsync();
        var before = (Snapshot.Of(MoveReason.StackSplit), Snapshot.Of(MoveReason.StackMerged));

        (await _player.SplitStackAsync(a, 30, 4)).Should().BeTrue();
        var split = _player.Inventory.GetItem(30)!;
        await _player.JoinStacksAsync(split, a, 0);
        await Queue.FlushAsync();

        (Snapshot.Of(MoveReason.StackSplit) - before.Item1).Should().Be(default(Snapshot));
        (Snapshot.Of(MoveReason.StackMerged) - before.Item2).Should().Be(default(Snapshot));
    }
}
