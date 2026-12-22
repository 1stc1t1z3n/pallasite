using AwesomeAssertions;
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
}
