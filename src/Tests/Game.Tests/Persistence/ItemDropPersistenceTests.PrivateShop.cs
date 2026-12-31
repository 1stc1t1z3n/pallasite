using AwesomeAssertions;
using CsCheck;
using Core.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.Types.Monsters;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Exchange;
using Pallasite.Game;
using Pallasite.API.Packets.PrivateShop;
using Pallasite.API.Packets.Shop;
using Pallasite.Game.Extensions;
using Pallasite.Game.PacketHandlers.Game;
using Pallasite.Game.Persistence;
using Pallasite.Game.Shops;
using Pallasite.Game.World.Entities;
using Pallasite.Tests;
using Xunit;

#pragma warning disable xUnit1026 // the provider of a theory is read by InitializeAsync (TestDatabases.CurrentProvider)

namespace Game.Tests;

/// <summary>
/// The private shops (S2-62, docs/design/economy/private-shops.md) at the player entities, with the database of
/// <see cref="ItemDropPersistenceTests"/>: each rule of the shop, and the invariants of a sale (one unit with both
/// characters, nothing duplicated or lost, whatever the database or the sessions do).
/// </summary>
public partial class ItemDropPersistenceTests
{
    private const uint NO_SHOP = 27020;
    private readonly GameOptions _shopOptions = new() { PrivateShops = { SafeZoneOnly = false, MinLevel = 0, RequiredItem = 0, MinDistance = 0 } }; // where a shop may open: PrivateShopPlaceTests (E2E)

    private MyShopHandler Opens => new(Options.Create(_shopOptions));
    private static ShopCloseHandler Closes => new();
    private ClickNpcHandler Clicks => new(NullLogger<ClickNpcHandler>.Instance, new GameEventManager(), Options.Create(_shopOptions));

    private async Task GetReadyToSellAsync(uint gold = 0, uint otherGold = 0)
    {
        await GetReadyToTradeAsync(gold, otherGold);
        _itemManager.GetItem(NO_SHOP).Returns(new ItemData { Id = NO_SHOP, Size = 1, AntiFlags = (uint)EAntiFlags.MYSHOP });
        (_other.PositionX, _other.PositionY) = (200, 100);
    }

    private static MyShopItem Entry(ItemInstance item, uint price, byte position = 0) => new()
    {
        ItemId = item.ItemId, Count = item.Count, Window = WindowType.INVENTORY, Position = (ushort)item.Position,
        Price = price, DisplayPosition = position,
    };

    private Task OpenShopAsync(PlayerEntity owner, string sign, params MyShopItem[] items) =>
        Opens.ExecuteAsync(new GamePacketContext<MyShopBuild>(new MyShopBuild { Sign = sign, Items = items }, owner.Connection), TestContext.Current.CancellationToken);

    private async Task<PrivateShop> ShopOfAsync(PlayerEntity owner, params (ItemInstance Item, uint Price)[] items)
    {
        await OpenShopAsync(owner, "Loja", [.. items.Select((x, i) => Entry(x.Item, x.Price, (byte)i))]);
        owner.OwnShop.Should().NotBeNull();
        return owner.OwnShop!;
    }

    private Task VisitAsync(PlayerEntity visitor, PlayerEntity owner) =>
        Clicks.ExecuteAsync(new GamePacketContext<ClickNpc>(new ClickNpc { Vid = owner.Vid }, visitor.Connection), TestContext.Current.CancellationToken);

    private static Task BuyAsync(PlayerEntity buyer, byte position) =>
        new ShopBuyHandler().ExecuteAsync(new GamePacketContext<ShopBuy>(new ShopBuy { Position = position, Count = 1 }, buyer.Connection), TestContext.Current.CancellationToken);

    private static T[] Sent<T>(IGameConnection connection) =>
        [.. connection.ReceivedCalls().SelectMany(c => c.GetArguments()).OfType<T>()];

    // ---- opening

    [Fact]
    public async Task Open_TheItemsStayInTheBag_HeldAndTheSignGoesUpAsync()
    {
        await GetReadyToSellAsync();
        var item = await HoldAsync(_player, WEAPON_A);
        var position = item.Position;

        await OpenShopAsync(_player, "  Armas  ", Entry(item, 500));

        _player.OwnShop.Should().NotBeNull();
        var sign = Sent<ShopSign>(_connection).Should().ContainSingle().Subject;
        (sign.Vid, sign.Sign).Should().Be((_player.Vid, "Armas"));
        _player.Inventory.GetItem((ushort)position).Should().BeSameAs(item, "nothing left the bag");
        _player.IsHeld(item).Should().BeTrue();
        (await RowOfAsync(item)).Should().Be((PLAYER_ID, position));
    }

    [Theory]
    [InlineData("zero items")]
    [InlineData("41 items")]
    [InlineData("empty sign")]
    [InlineData("long sign")]
    [InlineData("text tag in the sign")]
    [InlineData("price zero")]
    [InlineData("price at the limit")]
    [InlineData("sum over the limit")]
    [InlineData("same cell twice")]
    [InlineData("same display position twice")]
    [InlineData("display position 40")]
    [InlineData("equipment window")]
    [InlineData("cell beyond the bag")]
    [InlineData("empty cell")]
    [InlineData("bound item")]
    [InlineData("no-shop item")]
    [InlineData("item in use")]
    [InlineData("offline days")]
    [InlineData("cheque price")]
    [InlineData("item required")]
    public async Task Open_Refused_NothingChangesAsync(string what)
    {
        await GetReadyToSellAsync(gold: 1_999_000_000);
        var item = await HoldAsync(_player, WEAPON_A);
        var other = await HoldAsync(_player, WEAPON_B);
        var bound = await HoldAsync(_player, BOUND);
        var noShop = await HoldAsync(_player, NO_SHOP);
        var busy = await HoldAsync(_player, VNUM);
        var sign = "Loja";
        var days = (byte)0;
        MyShopItem[] items = [Entry(item, 10), Entry(other, 10, 1)];
        switch (what)
        {
            case "zero items": items = []; break;
            case "41 items": items = [.. Enumerable.Range(0, 41).Select(i => Entry(item, 1, (byte)(i % 40)))]; break;
            case "empty sign": sign = "   "; break;
            case "long sign": sign = new string('a', 33); break;
            case "text tag in the sign": sign = "|cff0000|h|r"; break;
            case "price zero": items = [Entry(item, 0)]; break;
            case "price at the limit": items = [Entry(item, 2_000_000_000)]; break;
            case "sum over the limit": items = [Entry(item, 600_000_000), Entry(other, 600_000_000, 1)]; break;
            case "same cell twice": items = [Entry(item, 10), Entry(item, 10, 1)]; break;
            case "same display position twice": items = [Entry(item, 10), Entry(other, 10)]; break;
            case "display position 40": items = [Entry(item, 10, 40)]; break;
            case "equipment window": items = [new MyShopItem { ItemId = item.ItemId, Count = 1, Window = WindowType.EQUIPMENT, Position = (ushort)item.Position, Price = 5 }]; break;
            case "cell beyond the bag": items = [new MyShopItem { ItemId = item.ItemId, Count = 1, Window = WindowType.INVENTORY, Position = (ushort)(_player.Inventory.Size + 2), Price = 5 }]; break;
            case "empty cell": items = [new MyShopItem { ItemId = item.ItemId, Count = 1, Window = WindowType.INVENTORY, Position = 150, Price = 5 }]; break;
            case "bound item": items = [Entry(bound, 10)]; break;
            case "no-shop item": items = [Entry(noShop, 10)]; break;
            case "item in use": _player.Bag.Mark(busy); items = [Entry(busy, 10)]; break;
            case "offline days": days = 3; break;
            case "cheque price": items = [new MyShopItem { ItemId = item.ItemId, Count = 1, Window = WindowType.INVENTORY, Position = (ushort)item.Position, Price = 5, Cheque = 1 }]; break;
            case "item required": _shopOptions.PrivateShops.RequiredItem = 71_000; break;
        }

        await Opens.ExecuteAsync(new GamePacketContext<MyShopBuild>(new MyShopBuild { Sign = sign, Days = days, Items = items }, _connection), TestContext.Current.CancellationToken);

        _player.OwnShop.Should().BeNull();
        Sent<ShopSign>(_connection).Should().BeEmpty();
        ChatsOf(_connection).Should().NotBeEmpty("the owner is told why");
        _player.Inventory.GetItem((ushort)item.Position).Should().BeSameAs(item);
    }

    [Fact]
    public async Task Open_WhatThePacketSaysAboutTheItem_IsNeverUsedAsync()
    {
        await GetReadyToSellAsync();
        var item = await HoldAsync(_player, WEAPON_A, 1);
        var lie = Entry(item, 100);
        (lie.ItemId, lie.Count) = (WEAPON_B, 99);
        await OpenShopAsync(_player, "Loja", lie);
        _player.OwnShop.Should().NotBeNull();

        await VisitAsync(_other, _player);

        var open = Sent<ShopOpen>(_otherConnection).Should().ContainSingle().Subject;
        (open.Items[0].ItemId, open.Items[0].Count, open.Items[0].Price).Should().Be((WEAPON_A, (byte)1, 100u));
    }

    [Fact]
    public async Task Open_WhileOpen_ClosesIt_AndPricesNeverChangeUnderTheEyesOfAVisitorAsync()
    {
        await GetReadyToSellAsync();
        var item = await HoldAsync(_player, WEAPON_A);
        await ShopOfAsync(_player, (item, 100));
        await VisitAsync(_other, _player);

        await OpenShopAsync(_player, "Outra", Entry(item, 1)); // the window sends a new list: the open shop closes

        _player.OwnShop.Should().BeNull();
        Sent<ShopEnd>(_otherConnection).Should().ContainSingle();
        _other.Visiting.Should().BeNull();
        await BuyAsync(_other, 0);
        Sent<ShopOk>(_otherConnection).Should().BeEmpty();
        _player.Inventory.GetItem((ushort)item.Position).Should().BeSameAs(item);
    }

    [Fact]
    public async Task Open_AtMostSoOftenAMinute_ByTheSamePlayerAsync()
    {
        await GetReadyToSellAsync();
        var item = await HoldAsync(_player, WEAPON_A);
        for (var i = 0; i < _shopOptions.PrivateShops.OpensPerMinute; i++)
        {
            await OpenShopAsync(_player, "Loja", Entry(item, 5));
            _player.OwnShop.Should().NotBeNull();
            await Closes.ExecuteAsync(new GamePacketContext<ShopClose>(new ShopClose(), _connection), TestContext.Current.CancellationToken);
        }

        ChatsOf(_connection).Should().NotContain(Texts.PrivateShops.TooFast.Format(Language.Pt));
        await OpenShopAsync(_player, "Loja", Entry(item, 5));
        ChatsOf(_connection).Should().Contain(Texts.PrivateShops.TooFast.Format(Language.Pt));
        _player.OwnShop.Should().BeNull();
        _time.Advance(TimeSpan.FromMinutes(1.1));
        await OpenShopAsync(_player, "Loja", Entry(item, 5));
        _player.OwnShop.Should().NotBeNull();
    }

    /// <summary>Closing never counts against the pace of opening: a shop that used the last opening of the minute still closes</summary>
    [Fact]
    public async Task Close_IsNeverLimitedByThePaceOfOpening_NeitherByTheButtonNorByAnotherBuildAsync()
    {
        await GetReadyToSellAsync();
        var item = await HoldAsync(_player, WEAPON_A);
        for (var i = 0; i < _shopOptions.PrivateShops.OpensPerMinute; i++)
        {
            await OpenShopAsync(_player, "Loja", Entry(item, 5));
            if (i < _shopOptions.PrivateShops.OpensPerMinute - 1)
            {
                await Closes.ExecuteAsync(new GamePacketContext<ShopClose>(new ShopClose(), _connection), TestContext.Current.CancellationToken);
            }
        }

        _player.OwnShop.Should().NotBeNull("the last opening of the minute is open now");
        await Closes.ExecuteAsync(new GamePacketContext<ShopClose>(new ShopClose(), _connection), TestContext.Current.CancellationToken);
        _player.OwnShop.Should().BeNull("the pace is used up, and the button still closes");
        _player.IsHeld(item).Should().BeFalse();

        _time.Advance(TimeSpan.FromMinutes(1.1));
        await OpenShopAsync(_player, "Loja", Entry(item, 5));
        for (var i = 0; i < _shopOptions.PrivateShops.OpensPerMinute; i++)
        {
            await OpenShopAsync(_player, "Loja", Entry(item, 5)); // a build while open closes it, and is never refused as too fast
        }

        ChatsOf(_connection).Should().NotContain(Texts.PrivateShops.TooFast.Format(Language.Pt));
    }

    [Fact]
    public void TheClassicDefaults_AnyLevel_AndOneBundleFromTheStore()
    {
        var shops = new PrivateShopOptions();
        (shops.MinLevel, shops.RequiredItem, shops.SafeZoneOnly).Should().Be(((byte)0, 50200u, false));
    }

    [Fact]
    public async Task Open_WithTheRequiredItem_UsesUpOneOfItAsync()
    {
        await GetReadyToSellAsync();
        _shopOptions.PrivateShops.RequiredItem = VNUM;
        var bundle = await HoldAsync(_player, VNUM, 3);
        var item = await HoldAsync(_player, WEAPON_A);

        await OpenShopAsync(_player, "Loja", Entry(item, 5));

        _player.OwnShop.Should().NotBeNull();
        bundle.Count.Should().Be(2);
        _player.Inventory.Items.Should().Contain(bundle);
    }

    [Fact]
    public async Task Open_WithTheLastBundle_TakesItOutOfTheBagAsync()
    {
        await GetReadyToSellAsync();
        _shopOptions.PrivateShops.RequiredItem = VNUM;
        var bundle = await HoldAsync(_player, VNUM);
        var item = await HoldAsync(_player, WEAPON_A);

        await OpenShopAsync(_player, "Loja", Entry(item, 5));

        _player.OwnShop.Should().NotBeNull();
        _player.Inventory.Items.Should().NotContain(bundle);
        _player.Inventory.Items.Should().Contain(item);
    }

    [Fact]
    public async Task Open_WithTheKeptBundle_SpendsNothingAsync()
    {
        await GetReadyToSellAsync();
        _shopOptions.PrivateShops.RequiredItem = VNUM;
        _shopOptions.PrivateShops.KeptItem = WEAPON_B;
        var kept = await HoldAsync(_player, WEAPON_B);
        var bundle = await HoldAsync(_player, VNUM, 2);
        var item = await HoldAsync(_player, WEAPON_A);

        await OpenShopAsync(_player, "Loja", Entry(item, 5));

        _player.OwnShop.Should().NotBeNull();
        bundle.Count.Should().Be(2);
        _player.Inventory.Items.Should().Contain(kept);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Open_OnlyWithTheKeptBundle_RemembersThePricesAsync(bool silk)
    {
        await GetReadyToSellAsync();
        _shopOptions.PrivateShops.RequiredItem = VNUM;
        _shopOptions.PrivateShops.KeptItem = WEAPON_B;
        await HoldAsync(_player, silk ? WEAPON_B : VNUM);
        var item = await HoldAsync(_player, WEAPON_A);
        await OpenShopAsync(_player, "Loja", Entry(item, 0)); // refused: nothing to remember
        await Queue.FlushAsync();
        (await _db.PlayerShopPrices.AsNoTracking().CountAsync(TestContext.Current.CancellationToken)).Should().Be(0);

        await OpenShopAsync(_player, "Loja", Entry(item, 5));

        _player.OwnShop.Should().NotBeNull();
        await Queue.FlushAsync();
        (await _db.PlayerShopPrices.AsNoTracking().Where(x => x.PlayerId == _player.Player.Id).ToListAsync(TestContext.Current.CancellationToken))
            .Select(x => (x.ItemId, x.Price)).Should().Equal(silk ? [(WEAPON_A, 5u)] : Array.Empty<(uint, uint)>());
    }

    [Fact]
    public async Task Open_WithTheOnlyKeptBundleOnSale_RemembersNothingAsync()
    {
        await GetReadyToSellAsync();
        _shopOptions.PrivateShops.KeptItem = WEAPON_B;
        var kept = await HoldAsync(_player, WEAPON_B);

        await OpenShopAsync(_player, "Loja", Entry(kept, 5));

        _player.OwnShop.Should().NotBeNull();
        await Queue.FlushAsync();
        (await _db.PlayerShopPrices.AsNoTracking().CountAsync(TestContext.Current.CancellationToken)).Should().Be(0);
    }

    [Fact]
    public async Task Open_ThatIsRefused_SpendsNoBundleAsync()
    {
        await GetReadyToSellAsync();
        _shopOptions.PrivateShops.RequiredItem = VNUM;
        var bundle = await HoldAsync(_player, VNUM, 2);
        var item = await HoldAsync(_player, WEAPON_A);

        await OpenShopAsync(_player, "Loja", Entry(item, 0)); // a price of 0 is refused

        _player.OwnShop.Should().BeNull();
        bundle.Count.Should().Be(2);
    }

    [Fact]
    public async Task Open_WithoutTheBundle_OrWithOnlyTheOneOnSale_IsRefusedAsync()
    {
        await GetReadyToSellAsync();
        _shopOptions.PrivateShops.RequiredItem = VNUM;
        var bundle = await HoldAsync(_player, VNUM);

        await OpenShopAsync(_player, "Loja", Entry(bundle, 5)); // the only one cannot be both the licence and the goods

        _player.OwnShop.Should().BeNull();
        ChatsOf(_connection).Should().Contain(Texts.PrivateShops.NeedsItem.Format(Language.Pt));
        _player.Inventory.Items.Should().Contain(bundle);
    }

    // ---- the seller while it is open

    [Fact]
    public async Task OwnerWithAnOpenShop_CannotMoveTradeOrUseItems_AndTheSoldItemsAreHeldAsync()
    {
        await GetReadyToSellAsync();
        var item = await HoldAsync(_player, WEAPON_A);
        var potion = await HoldAsync(_player, QUICK_POTION);
        await ShopOfAsync(_player, (item, 5));
        var (x, y) = (_player.PositionX, _player.PositionY);

        CharacterMoveHandler.Apply(_connection, new CharacterMove { MovementType = CharacterMovementType.MOVE, PositionX = x + 300, PositionY = y }, NullLogger<CharacterMoveHandler>.Instance);
        await SendAsync(_other, ExchangeAction.Start, _player.Vid);

        (_player.PositionX, _player.PositionY).Should().Be((x, y));
        _player.Inventory.Items.Should().Contain(potion);
        _player.Trade.Should().BeNull();
        _other.Trade.Should().BeNull();
        _player.IsHeld(item).Should().BeTrue("held items are not moved, dropped, used, given or equipped");
        _player.WhyNot(Pallasite.Game.World.Entities.Activity.Trade).Should().NotBeNull();
    }

    // ---- looking

    [Fact]
    public async Task Visit_ShowsTheShop_OnlyInRange_AndNeverOwnShopAsync()
    {
        await GetReadyToSellAsync();
        var item = await HoldAsync(_player, WEAPON_A);
        await ShopOfAsync(_player, (item, 250));

        _other.PositionX = 5_000;
        await VisitAsync(_other, _player);
        Sent<ShopOpen>(_otherConnection).Should().BeEmpty();
        ChatsOf(_otherConnection).Should().Contain(Texts.PrivateShops.TooFar.Format(Language.Pt));

        _other.PositionX = 200;
        await VisitAsync(_other, _player);
        Sent<ShopOpen>(_otherConnection).Should().ContainSingle().Which.Items[0].Price.Should().Be(250);
        _other.Visiting.Should().BeSameAs(_player.OwnShop);

        await VisitAsync(_player, _player);
        _player.Visiting.Should().BeNull("nobody visits his own shop: the owner has his own view");
        _player.OwnShop!.Visitors.Should().NotContain(_player);
    }

    // ---- the owner's view of his own shop

    [Fact]
    public async Task OwnerClick_ShowsTheShopAsItIs_AndIsNoVisitorAsync()
    {
        await GetReadyToSellAsync();
        var item = await HoldAsync(_player, WEAPON_A);
        var spare = await HoldAsync(_player, WEAPON_B);
        var shop = await ShopOfAsync(_player, (item, 250), (spare, 40));

        await VisitAsync(_player, _player);

        var open = Sent<ShopOpen>(_connection).Should().ContainSingle().Subject;
        (open.Vid, open.Items[0].Price, open.Items[1].Price).Should().Be((_player.Vid, 250u, 40u));
        shop.Visitors.Should().BeEmpty("the owner is not a visitor: no distance, no count of visits");
        _player.Visiting.Should().BeNull();
        _player.OwnShop.Should().BeSameAs(shop);
    }

    [Fact]
    public async Task OwnerView_SeesEachSaleAtOnce_AndCannotBuyFromHisOwnShopAsync()
    {
        await GetReadyToSellAsync(gold: 100, otherGold: 1_000);
        var item = await HoldAsync(_player, WEAPON_A);
        var spare = await HoldAsync(_player, WEAPON_B);
        await ShopOfAsync(_player, (item, 300), (spare, 50));
        await VisitAsync(_player, _player);
        await VisitAsync(_other, _player);

        await BuyAsync(_player, 1); // the owner asks to buy from his own shop
        _player.Inventory.Items.Should().Contain(spare, "nothing was sold to him");
        (_player.Player.Gold, _player.OwnShop!.ItemsLeft).Should().Be((100u, 2));

        await BuyAsync(_other, 0);

        var update = Sent<ShopUpdateItem>(_connection).Should().ContainSingle("the owner is told like the visitors").Subject;
        (update.Position, update.Item.ItemId).Should().Be(((byte)0, 0u));
        Sent<ShopUpdateItem>(_otherConnection).Should().ContainSingle();
    }

    [Fact]
    public async Task OwnerView_ClosesTheShopWithShopCloseAsync()
    {
        await GetReadyToSellAsync();
        var item = await HoldAsync(_player, WEAPON_A);
        await ShopOfAsync(_player, (item, 250));
        await VisitAsync(_player, _player);
        await VisitAsync(_other, _player);

        await Closes.ExecuteAsync(new GamePacketContext<ShopClose>(new ShopClose(), _connection), TestContext.Current.CancellationToken);

        _player.OwnShop.Should().BeNull();
        _other.Visiting.Should().BeNull();
        Sent<ShopEnd>(_otherConnection).Should().ContainSingle();
        _player.IsHeld(item).Should().BeFalse();
    }

    [Fact]
    public async Task OwnerView_EndsWhenTheLastItemIsSoldAsync()
    {
        await GetReadyToSellAsync(otherGold: 1_000);
        var item = await HoldAsync(_player, WEAPON_A);
        await ShopOfAsync(_player, (item, 300));
        await VisitAsync(_player, _player);
        await VisitAsync(_other, _player);

        await BuyAsync(_other, 0);

        _player.OwnShop.Should().BeNull();
        Sent<ShopEnd>(_connection).Should().ContainSingle("his window ends with the shop");
    }

    [Fact]
    public async Task OwnerClick_CanBeRepeated_NoPaceLimitsItAsync()
    {
        await GetReadyToSellAsync();
        var item = await HoldAsync(_player, WEAPON_A);
        await ShopOfAsync(_player, (item, 250));

        for (var i = 0; i < _shopOptions.PrivateShops.VisitsPerMinute + 5; i++) await VisitAsync(_player, _player);

        Sent<ShopOpen>(_connection).Should().HaveCount(_shopOptions.PrivateShops.VisitsPerMinute + 5);
    }

    [Fact]
    public async Task Visit_AtMostSoOftenAMinute_ByTheSamePlayerAsync()
    {
        await GetReadyToSellAsync();
        var item = await HoldAsync(_player, WEAPON_A);
        await ShopOfAsync(_player, (item, 250));
        for (var i = 0; i < _shopOptions.PrivateShops.VisitsPerMinute + 5; i++) await VisitAsync(_other, _player);

        Sent<ShopOpen>(_otherConnection).Should().HaveCount(_shopOptions.PrivateShops.VisitsPerMinute);
    }

    // ---- buying

    [Fact]
    public async Task Buy_ItemAndYangChangeHands_OneUnit_OneOperation_AndTheDatabaseHasItAsync()
    {
        await GetReadyToSellAsync(gold: 100, otherGold: 1_000);
        var item = await HoldAsync(_player, WEAPON_A);
        var spare = await HoldAsync(_player, WEAPON_B);
        await ShopOfAsync(_player, (item, 300), (spare, 50));
        await ClearLogAsync();
        await VisitAsync(_other, _player);

        await BuyAsync(_other, 0);

        Sent<ShopOk>(_otherConnection).Should().ContainSingle();
        _other.Inventory.Items.Should().Contain(item);
        _player.Inventory.Items.Should().NotContain(item).And.Contain(spare);
        (_player.Player.Gold, _other.Player.Gold).Should().Be((400u, 700u));
        Sent<ShopUpdateItem>(_otherConnection).Should().ContainSingle().Which.Item.ItemId.Should().Be(0);
        Sent<ShopUpdatePrice>(_connection).Should().ContainSingle().Which.Gold.Should().Be(400);
        (await RowOfAsync(item)).Owner.Should().Be(SECOND_PLAYER);
        (await GoldOfAsync(PLAYER_ID), await GoldOfAsync(SECOND_PLAYER)).Should().Be((400u, 700u));
        var (items, yang) = await LogAsync();
        items.Select(x => (x.Reason, x.ItemId, x.FromPlayerId, x.ToPlayerId)).Should().Equal(
            (R(MoveReason.PrivateShop), item.Id, (uint?)PLAYER_ID, (uint?)SECOND_PLAYER));
        yang.Select(x => (x.Reason, x.PlayerId, x.Delta)).Should().BeEquivalentTo(
        [
            (R(MoveReason.PrivateShop), PLAYER_ID, 300L),
            (R(MoveReason.PrivateShop), SECOND_PLAYER, -300L),
        ]);
        items.Select(x => x.OperationId).Concat(yang.Select(x => x.OperationId)).Distinct().Should().ContainSingle()
            .Which.Should().NotBe(Guid.Empty);
        _player.OwnShop.Should().NotBeNull("an item is left");
    }

    [Fact]
    public async Task Buy_NotEnoughYang_InvalidSlot_SoldOut_NothingChangesAsync()
    {
        await GetReadyToSellAsync(otherGold: 10);
        var item = await HoldAsync(_player, WEAPON_A);
        var spare = await HoldAsync(_player, WEAPON_B);
        await ShopOfAsync(_player, (item, 300), (spare, 5));
        await VisitAsync(_other, _player);

        await BuyAsync(_other, 0);
        await BuyAsync(_other, 40);
        await BuyAsync(_other, 7);

        Sent<ShopNotEnoughMoney>(_otherConnection).Should().ContainSingle();
        Sent<ShopInvalidPos>(_otherConnection).Should().ContainSingle();
        Sent<ShopSoldOut>(_otherConnection).Should().ContainSingle();
        _player.Inventory.Items.Should().Contain(item);
        _other.Inventory.Items.Should().BeEmpty();
        (_player.Player.Gold, _other.Player.Gold).Should().Be((0u, 10u));
    }

    [Fact]
    public async Task Buy_FullBag_IsRefused_AndTheItemGoesBackToItsSlotAsync()
    {
        await GetReadyToSellAsync(otherGold: 1_000);
        var item = await HoldAsync(_player, WEAPON_A);
        var spare = await HoldAsync(_player, WEAPON_B);
        var position = item.Position;
        await ShopOfAsync(_player, (item, 300), (spare, 5));
        await VisitAsync(_other, _player);
        _itemManager.GetItem(FILLER).Returns(new ItemData { Id = FILLER, Size = 3 });
        while (await _other.Inventory.PlaceItemAsync(new ItemInstance { ItemId = FILLER, Count = 1 })) { }

        await BuyAsync(_other, 0);

        Sent<ShopNoSpaceLeft>(_otherConnection).Should().ContainSingle();
        _player.Inventory.GetItem((ushort)position).Should().BeSameAs(item);
        item.PlayerId.Should().Be(PLAYER_ID);
        (_player.Player.Gold, _other.Player.Gold).Should().Be((0u, 1_000u));
        (await RowOfAsync(item)).Should().Be((PLAYER_ID, position));
    }

    [Fact]
    public async Task Buy_SellerWouldReachTheYangLimit_IsRefusedAsync()
    {
        await GetReadyToSellAsync(gold: 1_999_999_000, otherGold: 1_000);
        var item = await HoldAsync(_player, WEAPON_A);
        var spare = await HoldAsync(_player, WEAPON_B);
        await ShopOfAsync(_player, (item, 30), (spare, 900)); // 1_999_999_930 in total: allowed when it opens
        _player.Player.Gold = 1_999_999_960; // the seller earned yang elsewhere meanwhile
        await VisitAsync(_other, _player);

        await BuyAsync(_other, 0);
        await BuyAsync(_other, 1);

        Sent<ShopOk>(_otherConnection).Should().ContainSingle("only the one that fits under the limit");
        (_player.Player.Gold < 2_000_000_000u).Should().BeTrue();
    }

    [Fact]
    public async Task Buy_FromFarAway_ClosesTheWindow_NothingMovesAsync()
    {
        await GetReadyToSellAsync(otherGold: 1_000);
        var item = await HoldAsync(_player, WEAPON_A);
        await ShopOfAsync(_player, (item, 300));
        await VisitAsync(_other, _player);
        _other.PositionX = 9_000;

        await BuyAsync(_other, 0);

        Sent<ShopOk>(_otherConnection).Should().BeEmpty();
        Sent<ShopEnd>(_otherConnection).Should().ContainSingle();
        _player.Inventory.Items.Should().Contain(item);
    }

    [Fact]
    public async Task Buy_TwoBuyersOfTheSameSlot_OneGetsItAsync()
    {
        await GetReadyToSellAsync(otherGold: 1_000);
        var third = await ThirdPlayerAsync(1_000);
        var item = await HoldAsync(_player, WEAPON_A);
        var spare = await HoldAsync(_player, WEAPON_B);
        await ShopOfAsync(_player, (item, 300), (spare, 5));
        await VisitAsync(_other, _player);
        await VisitAsync(third, _player);

        await Task.WhenAll(BuyAsync(_other, 0), BuyAsync(third, 0));

        var winners = new[] { _other, third }.Where(p => p.Inventory.Items.Contains(item)).ToArray();
        winners.Should().ContainSingle();
        Sent<ShopSoldOut>(winners[0] == _other ? third.Connection : _otherConnection).Should().ContainSingle();
        (_player.Player.Gold + _other.Player.Gold + third.Player.Gold).Should().Be(2_000u);
        (await RowOfAsync(item)).Owner.Should().Be(winners[0].Player.Id);
    }

    private async Task<PlayerEntity> ThirdPlayerAsync(uint gold)
    {
        await AddPlayerRowAsync(3, "Third");
        var connection = Substitute.For<IGameConnection>();
        connection.Server.Clock.Returns(_clock);
        var third = ActivatorUtilities.CreateInstance<PlayerEntity>(_services,
            new PlayerData { Id = 3, Name = "Third", Empire = EEmpire.CHUNJO, Gold = gold }, connection);
        connection.Player.Returns(third);
        third.Map = _player.Map;
        ((IMap)_player.Map!).GetEntity(third.Vid).Returns(third);
        (third.PositionX, third.PositionY) = (150, 100);
        await _db.Players.Where(x => x.Id == 3).ExecuteUpdateAsync(x => x.SetProperty(p => p.Gold, gold), TestContext.Current.CancellationToken);
        return third;
    }

    [Fact]
    public async Task Buy_TheLastItem_ClosesTheShop_AndTheSignComesDownAsync()
    {
        await GetReadyToSellAsync(otherGold: 1_000);
        var item = await HoldAsync(_player, WEAPON_A);
        await ShopOfAsync(_player, (item, 300));
        await VisitAsync(_other, _player);

        await BuyAsync(_other, 0);

        _player.OwnShop.Should().BeNull();
        Sent<ShopSign>(_connection).Last().Sign.Should().BeEmpty();
        Sent<ShopEnd>(_otherConnection).Should().ContainSingle();
        _player.CanStartTrade.Should().BeTrue(); // the shop is gone (WhyNot also waits for the write of the sale)
    }

    [Fact]
    public async Task Buy_OnTheWindowOfAnOpeningThatClosed_IsRefused_EvenIfTheShopOpenedAgainWithOtherPricesAsync()
    {
        await GetReadyToSellAsync(otherGold: 1_000);
        var item = await HoldAsync(_player, WEAPON_A);
        var cheap = await ShopOfAsync(_player, (item, 300));
        await VisitAsync(_other, _player);
        // the seller closes and opens again, the price now is much higher; the visitor's client has not closed its window
        await Closes.ExecuteAsync(new GamePacketContext<ShopClose>(new ShopClose(), _connection), TestContext.Current.CancellationToken);
        _time.Advance(TimeSpan.FromSeconds(1));
        var dear = await ShopOfAsync(_player, (item, 900));
        dear.Id.Should().NotBe(cheap.Id);

        await BuyAsync(_other, 0);

        Sent<ShopOk>(_otherConnection).Should().BeEmpty();
        ChatsOf(_otherConnection).Should().Contain(Texts.PrivateShops.Changed.Format(Language.Pt));
        _player.Inventory.Items.Should().Contain(item);
        (_player.Player.Gold, _other.Player.Gold).Should().Be((0u, 1_000u));

        // the new window shows the new price, and a buy on it works
        await VisitAsync(_other, _player);
        Sent<ShopOpen>(_otherConnection).Last().Items[0].Price.Should().Be(900);
        await BuyAsync(_other, 0);
        Sent<ShopOk>(_otherConnection).Should().ContainSingle();
        _other.Player.Gold.Should().Be(100u);
    }

    // ---- closing

    [Fact]
    public async Task Close_ByTheOwner_NothingMoves_VisitorsAreToldAndTheSignComesDownAsync()
    {
        await GetReadyToSellAsync();
        var item = await HoldAsync(_player, WEAPON_A);
        var position = item.Position;
        await Queue.FlushAsync();
        await ShopOfAsync(_player, (item, 300));
        await VisitAsync(_other, _player);

        await Closes.ExecuteAsync(new GamePacketContext<ShopClose>(new ShopClose(), _connection), TestContext.Current.CancellationToken);

        _player.OwnShop.Should().BeNull();
        Sent<ShopEnd>(_otherConnection).Should().ContainSingle();
        Sent<ShopSign>(_connection).Last().Sign.Should().BeEmpty();
        _player.IsHeld(item).Should().BeFalse();
        (await RowOfAsync(item)).Should().Be((PLAYER_ID, position));
    }

    [Fact]
    public async Task Close_ByAVisitor_OnlyClosesHisWindowAsync()
    {
        await GetReadyToSellAsync();
        var item = await HoldAsync(_player, WEAPON_A);
        await ShopOfAsync(_player, (item, 300));
        await VisitAsync(_other, _player);

        await Closes.ExecuteAsync(new GamePacketContext<ShopClose>(new ShopClose(), _otherConnection), TestContext.Current.CancellationToken);

        _player.OwnShop.Should().NotBeNull();
        _other.Visiting.Should().BeNull();
        Sent<ShopEnd>(_otherConnection).Should().ContainSingle();
    }

    [Fact]
    public async Task Close_WhenTheOwnerLeaves_NothingIsGivenBackBecauseNothingLeftAsync()
    {
        await GetReadyToSellAsync();
        var item = await HoldAsync(_player, WEAPON_A);
        var position = item.Position;
        await Queue.FlushAsync();
        await ShopOfAsync(_player, (item, 300));
        await VisitAsync(_other, _player);

        await _player.OnDespawnAsync();

        _player.OwnShop.Should().BeNull();
        Sent<ShopEnd>(_otherConnection).Should().ContainSingle();
        (await RowOfAsync(item)).Should().Be((PLAYER_ID, position));
        _player.Inventory.GetItem((ushort)position).Should().BeSameAs(item);
    }

    [Fact]
    public async Task Close_WhenTheOwnerDies_TheShopEndsAsync()
    {
        await GetReadyToSellAsync();
        var item = await HoldAsync(_player, WEAPON_A);
        await ShopOfAsync(_player, (item, 300));

        _player.Die();

        _player.OwnShop.Should().BeNull();
    }

    [Fact]
    public async Task OwnerLeaves_RightAfterASale_TheSaleIsInTheDatabaseAndTheSellerKeepsTheYangAsync()
    {
        await GetReadyToSellAsync(gold: 10, otherGold: 1_000);
        var item = await HoldAsync(_player, WEAPON_A);
        var spare = await HoldAsync(_player, WEAPON_B);
        await ShopOfAsync(_player, (item, 300), (spare, 5));
        await VisitAsync(_other, _player);
        await BuyAsync(_other, 0);

        await _player.OnDespawnAsync();
        await _other.OnDespawnAsync();

        (await RowOfAsync(item)).Owner.Should().Be(SECOND_PLAYER);
        (await GoldOfAsync(PLAYER_ID), await GoldOfAsync(SECOND_PLAYER)).Should().Be((310u, 700u));
    }

    // ---- the database

    [Theory]
    [MemberData(nameof(TestDatabases.All), MemberType = typeof(TestDatabases))]
    public async Task Buy_DatabaseRefusesTheUnit_NeitherHasTheSale_BothSessionsEnd(DatabaseProvider provider)
    {
        await GetReadyToSellAsync(gold: 100, otherGold: 1_000);
        var item = await HoldAsync(_player, WEAPON_A);
        var spare = await HoldAsync(_player, WEAPON_B);
        await Queue.FlushAsync();
        var position = item.Position;
        await ShopOfAsync(_player, (item, 300), (spare, 5));
        await VisitAsync(_other, _player);
        await FailOnAsync(FAIL_UPDATE);

        await BuyAsync(_other, 0);
        await Queue.FlushAsync();
        await StopFailingAsync();

        Queue.DeadLettered.Should().Be(1);
        await WaitUntilAsync(() => _connection.ReceivedCalls().Any(c => c.GetMethodInfo().Name == "Close") &&
                                   _otherConnection.ReceivedCalls().Any(c => c.GetMethodInfo().Name == "Close"));
        (await RowOfAsync(item)).Should().Be((PLAYER_ID, position));
        (await GoldOfAsync(PLAYER_ID), await GoldOfAsync(SECOND_PLAYER)).Should().Be((100u, 1_000u));
        await _player.OnDespawnAsync();
        await _other.OnDespawnAsync();
        (await RowOfAsync(item)).Should().Be((PLAYER_ID, position));
        (await GoldOfAsync(PLAYER_ID), await GoldOfAsync(SECOND_PLAYER)).Should().Be((100u, 1_000u));
    }

    [Fact]
    public async Task WhatCameIn_IsHeldUntilTheWriteIsDecidedAsync()
    {
        await GetReadyToSellAsync(otherGold: 1_000);
        var item = await HoldAsync(_player, WEAPON_A);
        var spare = await HoldAsync(_player, WEAPON_B);
        await ShopOfAsync(_player, (item, 300), (spare, 5));
        await VisitAsync(_other, _player);

        await BuyAsync(_other, 0);

        _other.IsHeld(item).Should().BeTrue("until the database says");
        await Queue.FlushAsync();
        await WaitUntilAsync(() => !_other.IsHeld(item) && _other.PendingTrades == 0);
    }

    // ---- nothing created or lost

    private abstract record ShopOp;
    private sealed record SOpen(byte Prices) : ShopOp;
    private sealed record SBuy(byte Slot) : ShopOp;
    private sealed record SClose : ShopOp;
    private sealed record SFar(bool Far) : ShopOp;
    private sealed record SFail : ShopOp;
    private sealed record SFlush : ShopOp;
    private sealed record SFill : ShopOp;

    private static readonly Gen<ShopOp> ShopOps = Gen.Frequency(
        (3, Gen.Byte[0, 255].Select(x => (ShopOp)new SOpen(x))),
        (8, Gen.Byte[0, 5].Select(x => (ShopOp)new SBuy(x))),
        (1, Gen.Const<ShopOp>(new SClose())),
        (1, Gen.Bool.Select(x => (ShopOp)new SFar(x))),
        (1, Gen.Const<ShopOp>(new SFail())),
        (2, Gen.Const<ShopOp>(new SFlush())),
        (1, Gen.Const<ShopOp>(new SFill())));

    // A failure prints the CsCheck seed and the smallest sequence; replay with CsCheck_Seed=...
    [Fact]
    public async Task Shops_RandomBuyers_ItemsAndYangAreConservedAsync()
    {
        await ShopOps.Array[1, 30].SampleAsync(RunShopsAsync,
            writeLine: TestContext.Current.TestOutputHelper!.WriteLine, iter: 40, threads: 1,
            print: ops => string.Join(" ", ops.Select(x => x.ToString())));
        _salesDone.Should().BeGreaterThan(0, "the sequences have to sell now and then");
    }

    private int _salesDone;

    private async Task RunShopsAsync(ShopOp[] ops)
    {
        const uint start = 1_000;
        await StopFailingAsync();
        await Queue.FlushAsync();
        Queue.ForgetDeadLetter(PLAYER_ID, long.MaxValue);
        Queue.ForgetDeadLetter(SECOND_PLAYER, long.MaxValue);
        if (!await _db.Players.AnyAsync(x => x.Id == SECOND_PLAYER, TestContext.Current.CancellationToken))
        {
            await AddPlayerRowAsync(SECOND_PLAYER, "Other");
        }

        await _db.Items.ExecuteDeleteAsync(TestContext.Current.CancellationToken);
        await _db.Players.Where(x => x.Id == PLAYER_ID || x.Id == SECOND_PLAYER)
            .ExecuteUpdateAsync(x => x.SetProperty(p => p.Gold, start), TestContext.Current.CancellationToken);
        TradeProtos();
        var connections = new[] { Substitute.For<IGameConnection>(), Substitute.For<IGameConnection>() };
        var players = new PlayerEntity[2];
        var map = Substitute.For<IMap>();
        for (var n = 0; n < 2; n++)
        {
            connections[n].Server.Clock.Returns(_clock);
            players[n] = ActivatorUtilities.CreateInstance<PlayerEntity>(_services,
                new PlayerData { Id = n == 0 ? PLAYER_ID : SECOND_PLAYER, Name = n == 0 ? "A" : "B", Empire = EEmpire.CHUNJO, Gold = start },
                connections[n]);
            connections[n].Player.Returns(players[n]);
            players[n].Map = map;
            map.GetEntity(players[n].Vid).Returns(players[n]);
            (players[n].PositionX, players[n].PositionY) = (100 + n * 100, 100);
        }

        var (seller, buyer) = (players[0], players[1]);
        var all = new List<ItemInstance>();
        foreach (var (vnum, count) in new (uint, byte)[] { (VNUM, 5), (WEAPON_A, 1), (WEAPON_B, 1), (VNUM, 9), (BOUND, 1), (THREE, 1) })
        {
            all.Add(await HoldAsync(seller, vnum, count));
        }

        all.Add(await HoldAsync(buyer, WEAPON_A));
        await Queue.FlushAsync();
        var failed = Queue.DeadLettered + Queue.StaleRefused;
        var filled = new List<ItemInstance>();
        try
        {
            foreach (var op in ops)
            {
                switch (op)
                {
                    case SOpen o:
                        _time.Advance(TimeSpan.FromMinutes(1.1)); // past the pace
                        // the items are the first ones of the bag, one price each, from the byte
                        await OpenShopAsync(seller, "Loja", [.. seller.Inventory.Items.Take(4)
                            .Select((x, i) => Entry(x, (uint)(1 + (o.Prices + i * 37) % 700), (byte)i))]);
                        if (seller.OwnShop is not null) await VisitAsync(buyer, seller);
                        break;
                    case SBuy o:
                        var before = all.Count(x => x.PlayerId == buyer.Player.Id);
                        await BuyAsync(buyer, o.Slot);
                        if (all.Count(x => x.PlayerId == buyer.Player.Id) > before) _salesDone++;
                        break;
                    case SClose:
                        await Closes.ExecuteAsync(new GamePacketContext<ShopClose>(new ShopClose(), connections[0]), TestContext.Current.CancellationToken);
                        break;
                    case SFar o:
                        buyer.PositionX = o.Far ? 9_000 : 200;
                        break;
                    case SFail: await FailOnAsync(FAIL_UPDATE); break;
                    case SFlush:
                        await StopFailingAsync();
                        await Queue.FlushAsync();
                        break;
                    case SFill:
                        var filler = new ItemInstance { ItemId = FILLER, Count = 1 };
                        try
                        {
                            if (await buyer.Inventory.PlaceItemAsync(filler)) filled.Add(filler);
                        }
                        catch (DeadLetterException)
                        {
                            // the database refused an earlier write: this session writes nothing more (what the test fills is not the shop's)
                        }

                        break;
                }

                // memory: every item in exactly one bag, the yang is the same
                var bags = players.SelectMany(x => x.Inventory.Items).Where(x => !filled.Contains(x)).ToArray();
                bags.Should().BeEquivalentTo(all, o => o.Using<ItemInstance>(c => c.Subject.Should().BeSameAs(c.Expectation)).WhenTypeIs<ItemInstance>());
                players.Sum(x => (long)x.Player.Gold).Should().Be(2 * start);
                all.Should().OnlyContain(x => players.Count(p => p.Inventory.Items.Contains(x)) == 1);
                all.Should().OnlyContain(x => players.Any(p => p.Player.Id == x.PlayerId && p.Inventory.Items.Contains(x)));
            }
        }
        finally
        {
            await StopFailingAsync();
        }

        await Queue.FlushAsync();
        var ids = all.Select(x => x.Id).ToHashSet();
        var rows = (await _db.Items.AsNoTracking().Select(x => new { x.Id, x.PlayerId }).ToListAsync(TestContext.Current.CancellationToken))
            .Where(x => ids.Contains(x.Id)).ToList();
        rows.Select(x => x.Id).Should().BeEquivalentTo(ids);
        rows.Should().OnlyContain(x => x.PlayerId == PLAYER_ID || x.PlayerId == SECOND_PLAYER);
        (await _db.Players.AsNoTracking().Where(x => x.Id == PLAYER_ID || x.Id == SECOND_PLAYER)
            .SumAsync(x => (long)x.Gold, TestContext.Current.CancellationToken)).Should().Be(2 * start);
        if (Queue.DeadLettered + Queue.StaleRefused == failed)
        {
            rows.Should().OnlyContain(r => all.Single(x => x.Id == r.Id).PlayerId == r.PlayerId);
            (await GoldOfAsync(PLAYER_ID)).Should().Be(seller.Player.Gold);
            (await GoldOfAsync(SECOND_PLAYER)).Should().Be(buyer.Player.Gold);
        }

        foreach (var player in players) player.Dispose();
    }
}
