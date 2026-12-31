using AwesomeAssertions;
using Game.Tests.Extensions;
using Microsoft.EntityFrameworkCore;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Packets.Exchange;
using Pallasite.Game.Persistence;
using Xunit;

namespace Game.Tests;

// While a yang unit of the market is in flight (one round trip) the player's other actions that move yang are refused at once
public partial class ItemDropPersistenceTests
{
    [Fact]
    public async Task AnNpcShop_RefusesToSell_WhileAYangUnitIsInFlight_AndWorksAfter()
    {
        var (shop, _) = OpenShopAtNpc();
        _player.SetPoint(EPoint.GOLD, 1000);
        _player.BeginYang();

        await shop.BuyAsync(_player, 0, 1);

        _player.GetPoint(EPoint.GOLD).Should().Be(1000);
        _player.Inventory.Items.Should().BeEmpty();

        _player.EndYang();
        await shop.BuyAsync(_player, 0, 1);
        _player.GetPoint(EPoint.GOLD).Should().Be(990);
    }

    [Fact]
    public async Task ATrade_IsNotStarted_AndIsCancelledWhenItIsDone_WhileAYangUnitIsInFlight()
    {
        await GetReadyToTradeAsync(gold: 100);
        var sword = await HoldAsync(_player, WEAPON_A);
        _player.BeginYang();
        await SendAsync(_player, ExchangeAction.Start, _other.Vid);
        _player.Trade.Should().BeNull("a trade does not start while yang is in flight");
        _player.EndYang();

        await StartTradeAsync();
        await OfferAsync(_player, sword, 0);
        await SendAsync(_player, ExchangeAction.Accept);
        _other.BeginYang(); // the other side starts a market unit before it accepts
        await SendAsync(_other, ExchangeAction.Accept);

        sword.PlayerId.Should().Be(PLAYER_ID, "nothing moved");
        (await GoldOfAsync(PLAYER_ID)).Should().Be(100);
        _other.EndYang();
    }

    [Fact]
    public async Task TheSave_DoesNotWaitForEver_ForAYangUnitThatNeverAnswers()
    {
        await MarketSceneAsync();
        _player.YangWaitSeconds = 1;
        _player.BeginYang(); // the database never answers

        var save = async () => await _player.SavePlayerCommittedAsync();

        await save.Should().ThrowAsync<DeadLetterException>();
        _player.AddPoint(EPoint.GOLD, 100);
        _player.SavePlayerSnapshot();
        _player.EndYang();
        (await GoldInDatabaseAsync()).Should().NotBe(_player.Player.Gold, "the outcome is unknown: nothing of the player is written again");
    }

    [Fact]
    public async Task ASaveAtTheExitOfACopy_WaitsForThePurchaseInFlight_AndWritesTheStateAfterIt()
    {
        // the copy closes while the purchase waits for the database: the exit save (SavePlayerCommittedAsync, the same call as a warp) must not
        // write the row of before the purchase, and must not be written before the unit
        await MarketSceneAsync();
        using var buyer = await BuyerAsync(5_000_000);
        var listing = await ListedAsync(1_000_000);
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        _writeFailures.When(c =>
        {
            if (!WriteFailures.Matches("DELETE", "MarketListings")(c)) return false;
            entered.Set();
            release.Wait(TimeSpan.FromSeconds(20));
            return false;
        });

#pragma warning disable CA2025 // both tasks are awaited before the buyer is disposed
        var buy = _market.BuyAsync(buyer, listing.Number, 1_000_000);
        await Task.Run(() => entered.Wait(TimeSpan.FromSeconds(20)), TestContext.Current.CancellationToken);
        var exit = buyer.SavePlayerCommittedAsync();
        await Task.Delay(300, TestContext.Current.CancellationToken);
        exit.IsCompleted.Should().BeFalse("the exit save waits for the unit");
        release.Set();
        await buy;
        await exit;
#pragma warning restore CA2025

        _writeFailures.Stop();
        await Queue.FlushAsync();
        (await _db.Players.AsNoTracking().Where(x => x.Id == OTHER_PLAYER).Select(x => (long)x.Gold).SingleAsync(TestContext.Current.CancellationToken))
            .Should().Be(4_000_000);
        (await _db.Items.AsNoTracking().CountAsync(x => x.Id == listing.ItemId && x.PlayerId == OTHER_PLAYER, TestContext.Current.CancellationToken))
            .Should().Be(1);
    }

    [Fact]
    public async Task YangPickedUpFromTheGround_DuringThePurchase_SurvivesTheSnapshotAtItsEnd()
    {
        await MarketSceneAsync();
        using var buyer = await BuyerAsync(5_000_000);
        var listing = await ListedAsync(1_000_000);
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        _writeFailures.When(c =>
        {
            if (!WriteFailures.Matches("DELETE", "MarketListings")(c)) return false;
            entered.Set();
            release.Wait(TimeSpan.FromSeconds(20));
            return false;
        });

#pragma warning disable CA2025 // the task is awaited before the buyer is disposed
        var buy = _market.BuyAsync(buyer, listing.Number, 1_000_000);
        await Task.Run(() => entered.Wait(TimeSpan.FromSeconds(20)), TestContext.Current.CancellationToken);
        buyer.AddPoint(EPoint.GOLD, 777); // yang from the ground meanwhile: its snapshot waits
        release.Set();
        await buy;
#pragma warning restore CA2025

        _writeFailures.Stop();
        await Queue.FlushAsync();
        buyer.Player.Gold.Should().Be(4_000_777);
        (await _db.Players.AsNoTracking().Where(x => x.Id == OTHER_PLAYER).Select(x => (long)x.Gold).SingleAsync(TestContext.Current.CancellationToken))
            .Should().Be(4_000_777);
    }
}
