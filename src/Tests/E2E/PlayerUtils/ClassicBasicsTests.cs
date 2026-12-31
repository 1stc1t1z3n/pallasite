using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Exchange;
using Pallasite.API.Packets.PrivateShop;
using Pallasite.API.Packets.Shop;
using Pallasite.Game.World;
using Pallasite.API.Packets.Market;
using Pallasite.API.Packets.Quest;
using Pallasite.API.Packets.Storage;
using Pallasite.Game;
using Pallasite.Game.Extensions;
using Pallasite.Game.Persistence;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>
/// The rules of the classic game that are not about combat: the fee of the storage, the bundle of a private shop, the potions of a
/// new character and the revive in the town by itself.
/// </summary>
public sealed class ClassicBasicsTests
{
    private static readonly TimeSpan Wait = HeadlessClient.DefaultTimeout;

    private static async Task<TestServer> StartAsync(Action<Pallasite.Game.Extensions.GameOptions>? rules = null)
    {
        var server = new TestServer
        {
            GameSettings = opts =>
            {
                opts.Storage.OpenFee = 500;
                rules?.Invoke(opts);
            },
        };
        await server.InitializeAsync();
        return server;
    }

    private static async Task<(HeadlessClient Bot, PlayerEntity Player, uint Keeper)> WithAKeeperAsync(TestServer server, string login,
        string name, CancellationToken ct)
    {
        server.Services.GetRequiredService<GameEventManager>().RegisterNpcClickEvent("E2E classic storage", TestServer.WildDog, (p, vid) =>
        {
            if (p is PlayerEntity player && player.Map?.GetEntity(vid) is { } npc) player.Storage.Open(player, npc);
            return Task.CompletedTask;
        }, p => p.Name == name);
        var (bot, _) = await server.EnterGameAsync(login, name, ct);
        var player = (PlayerEntity)server.Player(name);
        var keeper = server.SpawnMonster(TestServer.WildDog, player.PositionX + 100, player.PositionY);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == keeper.Vid, Wait, ct);
        return (bot, player, keeper.Vid);
    }

    private static async Task AskAsync(HeadlessClient bot, uint keeper, CancellationToken ct)
    {
        await bot.SendAsync(new ClickNpc { Vid = keeper }, ct);
        await bot.WaitForAsync<ChatOutcoming>(m => m.Message == "ShowMeSafeboxPassword", Wait, ct);
        await bot.ChatAsync("/safebox_password 000000", ct);
    }

    /// <summary>A player's entity has the number of his class, 0 for a male warrior: a click on him is not a click on a person of that number</summary>
    [Theory]
    [InlineData(EPlayerClassGendered.WARRIOR_MALE)]
    [InlineData(EPlayerClassGendered.NINJA_FEMALE)]
    public async Task AClickOnAPlayer_OpensNothingOfThePersonOfHisClassNumberAsync(EPlayerClassGendered job)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync();
        var opened = 0;
        server.Services.GetRequiredService<GameEventManager>().RegisterNpcClickEvent("E2E class number", (uint)job, (_, _) =>
        {
            Interlocked.Increment(ref opened);
            return Task.CompletedTask;
        });
        var (bot, _) = await server.EnterGameAsync("classe1", "Classe1", ct, job);
        await using var _b = bot;

        await bot.SendAsync(new ClickNpc { Vid = server.Player("Classe1").Vid }, ct); // on himself, as on any other
        await bot.SyncAsync(ct);

        Volatile.Read(ref opened).Should().Be(0);
    }

    [Fact]
    public async Task TheStorageCosts500YangTheFirstTimeOnly_AndNothingIsTakenFromWhoCannotPayAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync();
        var (bot, player, keeper) = await WithAKeeperAsync(server, "cofrecl", "CofreCl", ct);
        await using var _ = bot;
        await server.OnTheTickAsync(() => player.SetPoint(EPoint.GOLD, 499));

        await AskAsync(bot, keeper, ct);
        await bot.WaitForAsync<ChatOutcoming>(m => m.Message == Texts.Storage.NeedsFee.Format(player.Language, 500u), Wait, ct);
        await server.OnTheTickAsync(() => player.GetPoint(EPoint.GOLD).Should().Be(499u));
        bot.PacketLog.Count(e => !e.Sent && e.Packet is SafeboxSize).Should().Be(0, "the storage did not open");
        bot.PacketLog.Count(e => !e.Sent && e.Packet is CharacterPointChange { Type: (byte)EPoint.GOLD }).Should().Be(0, "a refused fee tells nothing");

        await server.OnTheTickAsync(() => player.SetPoint(EPoint.GOLD, 600));
        await AskAsync(bot, keeper, ct);
        await bot.WaitForAsync<SafeboxSize>(s => s.WindowSize == 9, Wait, ct);
        await bot.WaitForAsync<CharacterPointChange>(c => c.Type == (byte)EPoint.GOLD && c.Value == 100 && c.Amount == -500, Wait, ct); // the bag shows the new yang now
        await server.OnTheTickAsync(() => player.GetPoint(EPoint.GOLD).Should().Be(100u));

        await server.OnTheTickAsync(() => player.Storage.Close(player));
        await AskAsync(bot, keeper, ct);
        await bot.WaitForAsync<SafeboxSize>(s => bot.PacketLog.Count(e => !e.Sent && e.Packet is SafeboxSize) == 2, Wait, ct);
        await server.OnTheTickAsync(() => player.GetPoint(EPoint.GOLD).Should().Be(100u, "the second opening is free"));
        bot.PacketLog.Count(e => !e.Sent && e.Packet is CharacterPointChange { Type: (byte)EPoint.GOLD }).Should().Be(1, "nothing is told at the second opening");
    }

    [Fact]
    public async Task TheStorageOpensAgainOnlyTenSecondsAfterTheLastOpeningAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync(o =>
        {
            o.Storage.OpenFee = 0;
            o.Storage.ReopenSeconds = 10;
        });
        var (bot, player, keeper) = await WithAKeeperAsync(server, "cofrewt", "CofreWt", ct);
        await using var _ = bot;
        new StorageOptions().ReopenSeconds.Should().Be(10);

        await AskAsync(bot, keeper, ct);
        await bot.WaitForAsync<SafeboxSize>(s => s.WindowSize == 9, Wait, ct);
        await server.OnTheTickAsync(() => player.Storage.Close(player));

        await bot.SendAsync(new ClickNpc { Vid = keeper }, ct);
        await bot.WaitForAsync<ChatOutcoming>(m => m.Message.StartsWith("Espera ", StringComparison.Ordinal) || m.Message.StartsWith("Wait ", StringComparison.Ordinal), Wait, ct);
        await server.OnTheTickAsync(() => player.Storage.IsActive.Should().BeFalse("two openings need 10 seconds between them"));
    }

    [Fact]
    public async Task AnOpeningRefusedForTheFee_DoesNotStartTheTenSecondsAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync(o => o.Storage.ReopenSeconds = 10);
        var (bot, player, keeper) = await WithAKeeperAsync(server, "cofrefw", "CofreFw", ct);
        await using var _ = bot;
        await server.OnTheTickAsync(() => player.SetPoint(EPoint.GOLD, 10));

        await AskAsync(bot, keeper, ct); // cannot pay: refused for the fee
        await bot.WaitForAsync<ChatOutcoming>(m => m.Message == Texts.Storage.NeedsFee.Format(player.Language, 500u), Wait, ct);
        await server.OnTheTickAsync(() => player.SetPoint(EPoint.GOLD, 600));
        await server.WaitOnTheTickAsync(() => !player.Storage.IsActive, "the window closed", ct);
        await Task.Delay(300, ct); // the lock of the account is let go in the background

        await AskAsync(bot, keeper, ct); // at once again: no wait, because nothing was opened
        await bot.WaitForAsync<SafeboxSize>(s => s.WindowSize == 9, Wait, ct);
        await server.OnTheTickAsync(() => player.Storage.Close(player));

        await bot.SendAsync(new ClickNpc { Vid = keeper }, ct); // an opening that went through: the 10 seconds run
        await bot.WaitForAsync<ChatOutcoming>(m => m.Message == Texts.Storage.TooSoon.Format(player.Language, 10), Wait, ct);
    }

    [Fact]
    public async Task WhoEntersTheGame_IsNotSeenByTheMonstersForFiveSeconds_AndHisOwnHitEndsItAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync(o => o.Restart.EntryProtectSeconds = 600); // long: only his own hit may end it
        new RestartOptions().EntryProtectSeconds.Should().Be(5);
        var (bot, _) = await server.EnterGameAsync("entradaprot", "EntradaProt", ct);
        await using var _ = bot;
        var player = (PlayerEntity)server.Player("EntradaProt");

        await server.OnTheTickAsync(() => player.ReviveProtected.Should().BeTrue());
        var dog = server.SpawnMonster(TestServer.WildDog, player.PositionX + 100, player.PositionY);
        await bot.WaitForAsync<SpawnCharacter>(x => x.Vid == dog.Vid, Wait, ct);
        await TestServer.KillAsync(bot, player, dog, ct); // his own hit ends it
        await bot.SyncAsync(ct);
        await server.OnTheTickAsync(() => player.ReviveProtected.Should().BeFalse());
    }

    [Fact]
    public async Task ANewCharacterGetsItsPotionsOnce_AndALoginDoesNotGiveThemAgainAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync(o =>
        {
            o.NewCharacter.Enabled = true;
            o.NewCharacter.Items["Warrior"] = [new StartItem(TestServer.NewcomerPotion, 20)];
        });
        var (first, _) = await server.EnterGameAsync("potionscl", "PotionsCl", ct);
        await server.OnTheTickAsync(() => server.Player("PotionsCl").Inventory.Items.Where(i => i.ItemId == TestServer.NewcomerPotion).Select(i => (int)i.Count).Should().Equal(20));

        await first.DisposeAsync();
        await server.WaitOnTheTickAsync(() => server.World.GetPlayer("PotionsCl") is null, "left", ct);
        await server.Services.GetRequiredService<WriteBehindQueue>().FlushAsync();
        var (again, _) = await server.EnterGameAsync("potionscl", "PotionsCl", ct);
        await using var _ = again;

        await server.OnTheTickAsync(() => server.Player("PotionsCl").Inventory.Items.Where(i => i.ItemId == TestServer.NewcomerPotion).Select(i => (int)i.Count).Should().Equal(20));
    }

    [Fact]
    public async Task TheStartingPotions_AreBound_SurviveALogin_AndLeaveNoWayOutAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync(o =>
        {
            o.NewCharacter.Enabled = true;
            o.NewCharacter.Items["Warrior"] = [new StartItem(TestServer.NewcomerPotion, 20) { Bound = true }];
            o.PrivateShops.RequiredItem = 0;
        });
        var (first, _) = await server.EnterGameAsync("ligadocl", "LigadoCl", ct);
        await server.GiveItemAsync(server.Player("LigadoCl"), TestServer.NewcomerPotion);
        await first.DisposeAsync();
        await server.WaitOnTheTickAsync(() => server.World.GetPlayer("LigadoCl") is null, "left", ct);
        await server.Services.GetRequiredService<WriteBehindQueue>().FlushAsync();
        var (bot, _) = await server.EnterGameAsync("ligadocl", "LigadoCl", ct);
        await using var _ = bot;
        var player = (PlayerEntity)server.Player("LigadoCl");

        var potions = await server.ReadAsync(() => player.Inventory.Items.Where(i => i.ItemId == TestServer.NewcomerPotion).ToList());
        potions.Where(i => i.Bound).Select(i => (int)i.Count).Should().Equal(20); // the mark came back from the database
        var plain = potions.Single(i => !i.Bound);
        var bound = potions.Single(i => i.Bound);
        player.Bag.CanJoin(bound, plain).Should().BeFalse("a bound stack never joins one that is not");
        player.Bag.PlanJoins(new ItemInstance { ItemId = plain.ItemId, Count = 1 }).Select(j => j.Stack).Should().NotContain(bound);
        player.Bag.PlanJoins(new ItemInstance { ItemId = plain.ItemId, Count = 1, Bound = true }).Select(j => j.Stack).Should().OnlyContain(st => st.Bound);

        // dropped: refused, and it stays in the bag
        await bot.SendAsync(new ItemDrop { Window = bound.Window, Position = (ushort)bound.Position, Count = 1 }, ct);
        await bot.WaitForAsync<ChatOutcoming>(m => m.Message == Texts.Items.CannotDrop.Format(player.Language), Wait, ct);
        await server.OnTheTickAsync(() => player.Inventory.GetItem((ushort)bound.Position).Should().BeSameAs(bound));

        // put in a shop: refused
        await bot.SendAsync(new MyShopBuild
        {
            Sign = "Loja", Items = [new MyShopItem { ItemId = bound.ItemId, Count = 1, Window = bound.Window, Position = (ushort)bound.Position, Price = 5, DisplayPosition = 0 }]
        }, ct);
        await bot.WaitForAsync<ChatOutcoming>(m => m.Message == Texts.PrivateShops.ItemNotAllowed.Format(player.Language, Pallasite.Game.Shops.PrivateShop.ItemName(player.ItemManager, bound.ItemId)), Wait, ct);
        await server.OnTheTickAsync(() => player.OwnShop.Should().BeNull());
    }

    /// <summary>The box asked for the password and was closed without an answer: an NPC shop and a trade open all the same</summary>
    [Fact]
    public async Task APasswordAskedAndNotAnswered_DoesNotKeepAShopOrATradeFromStartingAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync(o => o.Storage.OpenFee = 0);
        var (bot, player, keeper) = await WithAKeeperAsync(server, "pergunta1", "Pergunta1", ct);
        await using var _ = bot;
        var (other, _) = await server.EnterGameAsync("pergunta2", "Pergunta2", ct);
        await using var __ = other;
        await bot.SendAsync(new ClickNpc { Vid = keeper }, ct);
        await bot.WaitForAsync<ChatOutcoming>(m => m.Message == "ShowMeSafeboxPassword", Wait, ct); // asked, never answered
        var shop = new Shop(server.Services.GetRequiredService<IItemManager>(),
            server.Services.GetRequiredService<Microsoft.Extensions.Logging.ILogger<ClassicBasicsTests>>());
        shop.AddItem(TestServer.Sword, 1, 100);

        await server.OnTheTickAsync(() => shop.Open(player, keeper));

        await bot.WaitForAsync<ShopOpen>(o => o.Vid == keeper, Wait, ct);
        await server.OnTheTickAsync(() => (player.Storage.IsActive, player.Shop is not null).Should().Be((false, true)));
        await server.OnTheTickAsync(() => shop.Close(player));

        await bot.SendAsync(new ClickNpc { Vid = keeper }, ct); // asked again, and again not answered
        await bot.SyncAsync(ct);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == server.Player("Pergunta2").Vid, Wait, ct);
        await bot.SendAsync(new ExchangeRequest { Action = ExchangeAction.Start, Arg1 = server.Player("Pergunta2").Vid }, ct);
        await other.WaitForAsync<ExchangeReply>(r => r.Event == ExchangeEvent.Start, Wait, ct);
    }

    /// <summary>Asking whether someone trades is not for ending what he is doing: his password box stays, and no trade begins</summary>
    [Fact]
    public async Task AnotherPlayersTradeRequest_LeavesThePasswordQuestionOpenAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync(o => o.Storage.OpenFee = 0);
        var (bot, player, keeper) = await WithAKeeperAsync(server, "perg1", "Perg1", ct);
        await using var _ = bot;
        var (other, _) = await server.EnterGameAsync("perg2", "Perg2", ct);
        await using var __ = other;
        await bot.SendAsync(new ClickNpc { Vid = keeper }, ct);
        await bot.WaitForAsync<ChatOutcoming>(m => m.Message == "ShowMeSafeboxPassword", Wait, ct);
        await other.WaitForAsync<SpawnCharacter>(s => s.Vid == player.Vid, Wait, ct);

        await other.SendAsync(new ExchangeRequest { Action = ExchangeAction.Start, Arg1 = player.Vid }, ct);

        await other.WaitForAsync<ChatOutcoming>(m => m.Message == Texts.Trade.OtherCannotTradeNow.Format(server.Player("Perg2").Language, "Perg1"), Wait, ct);
        await server.OnTheTickAsync(() => (player.Storage.IsActive, player.Trade is null).Should().Be((true, true)));
    }

    /// <summary>A dialog left at a question is no reason against opening a private shop; a [NEXT] still is, and a dialog is only ended by the one who starts</summary>
    [Fact]
    public async Task ADialogLeftAtAQuestion_DoesNotKeepAPrivateShopFromOpeningAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync(o => o.PrivateShops.RequiredItem = 0);
        server.Services.GetRequiredService<IQuestManager>().RegisterQuest(typeof(QuestDialogTests.DialogQuest));
        var (bot, _) = await server.EnterGameAsync("dialogoloja", "DialogoLoja", ct);
        await using var _ = bot;
        var player = (PlayerEntity)server.Player("DialogoLoja");
        var npc = server.SpawnMonster(TestServer.WildDog, player.PositionX + 100, player.PositionY);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == npc.Vid, Wait, ct);
        await server.GiveItemAsync(player, TestServer.Sword);
        var sword = await bot.WaitForAsync<SetItem>(i => i.ItemId == TestServer.Sword, Wait, ct);
        var build = new MyShopBuild
        {
            Sign = "Loja", Items = [new MyShopItem { ItemId = sword.ItemId, Count = 1, Window = sword.Window, Position = sword.Position, Price = 5, DisplayPosition = 0 }]
        };
        await bot.SendAsync(new ClickNpc { Vid = npc.Vid }, ct);
        await bot.WaitForAsync<QuestScript>(s => s.Source.Contains("Bom dia", StringComparison.Ordinal), Wait, ct); // a [NEXT]

        await bot.SendAsync(build, ct);
        await bot.WaitForAsync<ChatOutcoming>(m => m.Message == Texts.PrivateShops.CannotOpen.Format(player.Language), Wait, ct);
        await server.OnTheTickAsync(() => (player.OwnShop is null, player.CurrentQuest is not null).Should().Be((true, true)));

        await bot.SendAsync(new QuestAnswer { Answer = 254 }, ct);
        await bot.WaitForAsync<QuestScript>(s => s.Source.Contains("[QUESTION", StringComparison.Ordinal), Wait, ct); // a question
        await bot.SendAsync(build, ct);
        await bot.WaitForAsync<ShopSign>(s => s.Vid == player.Vid && s.Sign == "Loja", Wait, ct);
        await server.OnTheTickAsync(() => (player.OwnShop is not null, player.CurrentQuest is null).Should().Be((true, true)));
    }

    /// <summary>What is in use is named when a sale or a shop refuses it</summary>
    [Fact]
    public async Task AnItemInUse_IsNamedByTheNpcSale_AndByThePrivateShopAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync(o => o.PrivateShops.RequiredItem = 0);
        var (bot, player, keeper) = await WithAKeeperAsync(server, "emusocl", "EmUsoCl", ct);
        await using var _ = bot;
        var held = await server.GiveItemAsync(player, TestServer.Sword);
        await server.OnTheTickAsync(() => player.Bag.Mark(held));
        var name = Pallasite.Game.Shops.PrivateShop.ItemName(player.ItemManager, held.ItemId);
        await bot.SendAsync(new MyShopBuild
        {
            Sign = "Loja", Items = [new MyShopItem { ItemId = held.ItemId, Count = 1, Window = held.Window, Position = (ushort)held.Position, Price = 5, DisplayPosition = 0 }]
        }, ct);
        await bot.WaitForAsync<ChatOutcoming>(m => m.Message == Texts.PrivateShops.ItemHeld.Format(player.Language, name), Wait, ct);

        var shop = new Shop(server.Services.GetRequiredService<IItemManager>(),
            server.Services.GetRequiredService<Microsoft.Extensions.Logging.ILogger<ClassicBasicsTests>>());
        shop.AddItem(TestServer.Sword, 1, 100);
        await server.OnTheTickAsync(() => shop.Open(player, keeper));
        await bot.WaitForAsync<ShopOpen>(o => o.Vid == keeper, Wait, ct);
        await bot.SendAsync(new ShopSell { Position = (byte)held.Position, Count = 0 }, ct);

        await bot.WaitForAsync<ChatOutcoming>(m => m.Message == Texts.Shops.SellItemInUse.Format(player.Language, name), Wait, ct);
    }

    /// <summary>A bound item has no way out: trade, storage, a sale to an NPC and the market each refuse it and leave it in the bag</summary>
    [Fact]
    public async Task ABoundItem_IsRefusedByTrade_Storage_TheNpcSale_AndTheMarketAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync(o =>
        {
            o.Storage.OpenFee = 0;
            o.Market.Enabled = true;
            o.Market.MinLevel = 1;
            o.Market.HiddenSeconds = 0;
            o.Market.AttemptWaitMilliseconds = 0;
            o.Market.PurchaseWaitSeconds = 0;
        });
        var (bot, player, keeper) = await WithAKeeperAsync(server, "ligadoout", "LigadoOut", ct);
        await using var _ = bot;
        var (other, _) = await server.EnterGameAsync("ligadoout2", "LigadoOut2", ct);
        await using var __ = other;
        var bound = await server.GiveItemAsync(player, TestServer.Sword, i => i.Bound = true);
        await bot.WaitForAsync<SetItem>(i => i.ItemId == TestServer.Sword, Wait, ct);
        var cell = (ushort)bound.Position;

        // trade: the offer is refused
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == server.Player("LigadoOut2").Vid, Wait, ct);
        await bot.SendAsync(new ExchangeRequest { Action = ExchangeAction.Start, Arg1 = server.Player("LigadoOut2").Vid }, ct);
        await other.WaitForAsync<ExchangeReply>(r => r.Event == ExchangeEvent.Start, Wait, ct);
        await bot.SendAsync(new ExchangeRequest { Action = ExchangeAction.ItemAdd, Slot = 0, Window = bound.Window, Cell = cell }, ct);
        await bot.WaitForAsync<ChatOutcoming>(m => m.Message == Texts.Trade.ItemNotTradable.Format(player.Language), Wait, ct);
        await bot.SendAsync(new ExchangeRequest { Action = ExchangeAction.Cancel }, ct);

        // the market: refused
        await server.OnTheTickAsync(() => player.Player.Gold = 100_000);
        var plain = await server.GiveItemAsync(player, TestServer.Sword);
        var control = await bot.MarketActAsync(new MarketAct { Kind = (byte)MarketActKind.Sell, Cell = (ushort)plain.Position, Price = 100_000, Days = 1 }, ct);
        control.Code.Should().Be((ushort)MarketCode.Listed, "the same sword without the mark is listed: only the mark refuses");
        var listed = await bot.MarketActAsync(new MarketAct { Kind = (byte)MarketActKind.Sell, Cell = cell, Price = 100_000, Days = 1 }, ct);
        listed.Code.Should().Be((ushort)MarketCode.BadItem);

        // the storage: refused
        await AskAsync(bot, keeper, ct);
        await bot.WaitForAsync<SafeboxSize>(s => s.WindowSize == 9, Wait, ct);
        await bot.SendAsync(new SafeboxCheckin { StoragePosition = 5, Window = WindowType.INVENTORY, Position = cell }, ct);
        await bot.WaitForAsync<ChatOutcoming>(m => m.Message == Texts.Storage.CannotStore.Format(player.Language), Wait, ct);
        await server.OnTheTickAsync(() => player.Storage.Close(player));

        // a sale to an NPC: nothing is paid, nothing is taken
        var shop = new Shop(server.Services.GetRequiredService<IItemManager>(),
            server.Services.GetRequiredService<Microsoft.Extensions.Logging.ILogger<ClassicBasicsTests>>());
        shop.AddItem(TestServer.Sword, 1, 100);
        await server.OnTheTickAsync(() => shop.Open(player, keeper));
        await bot.WaitForAsync<ShopOpen>(o => o.Vid == keeper, Wait, ct);
        var plain2 = await server.GiveItemAsync(player, TestServer.Sword);
        await bot.SendAsync(new ShopSell { Position = (byte)plain2.Position, Count = 0 }, ct);
        await server.WaitOnTheTickAsync(() => player.Inventory.Items.All(i => i.Id != plain2.Id), "the plain sword was sold", ct);
        var gold = player.GetPoint(EPoint.GOLD);
        await bot.SendAsync(new ShopSell { Position = (byte)cell, Count = 0 }, ct);
        await bot.WaitForAsync<ChatOutcoming>(m => m.Message == Texts.Shops.CannotSell.Format(player.Language, Pallasite.Game.Shops.PrivateShop.ItemName(player.ItemManager, bound.ItemId)), Wait, ct);
        await bot.SyncAsync(ct);
        await Task.Delay(500, ct); // a sale is finished in the background

        await server.OnTheTickAsync(() =>
        {
            player.Inventory.GetItem(cell).Should().BeSameAs(bound, "no way out took it");
            player.GetPoint(EPoint.GOLD).Should().Be(gold);
        });
    }

    /// <summary>The whole start of the classic game in one session: potions, the storage fee, a shop with its bundle, a death left alone</summary>
    [Fact]
    public async Task TheClassicStart_PotionsStorageShopAndTheTownByItselfAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync(o =>
        {
            o.NewCharacter.Enabled = true;
            o.NewCharacter.Items["Warrior"] = [new StartItem(TestServer.NewcomerPotion, 20)];
            o.PrivateShops.RequiredItem = TestServer.AddBonus; // the bundle of the test's item table
            o.Restart.AutoTownSeconds = 2;
            o.Restart.TownSeconds = 1;
        });
        var (bot, player, keeper) = await WithAKeeperAsync(server, "classic1", "Classic1", ct);
        await using var _ = bot;

        // a new character: the potions, level 1, no yang
        await server.OnTheTickAsync(() => player.Inventory.Items.Where(i => i.ItemId == TestServer.NewcomerPotion).Select(i => (int)i.Count).Should().Equal(20));
        player.GetPoint(EPoint.LEVEL).Should().Be(1u);

        // the storage: no yang, no storage and nothing paid; with 600 it opens and 100 are left
        await AskAsync(bot, keeper, ct);
        await bot.WaitForAsync<ChatOutcoming>(m => m.Message == Texts.Storage.NeedsFee.Format(player.Language, 500u), Wait, ct);
        await server.OnTheTickAsync(() => player.SetPoint(EPoint.GOLD, 600));
        await AskAsync(bot, keeper, ct);
        await bot.WaitForAsync<SafeboxSize>(s => s.WindowSize == 9, Wait, ct);
        await server.OnTheTickAsync(() =>
        {
            player.GetPoint(EPoint.GOLD).Should().Be(100u);
            player.Storage.Close(player);
        });

        // the shop at level 1: it needs the bundle, and uses it up
        var sword = await server.GiveItemAsync(player, TestServer.Sword);
        var shop = new MyShopBuild
        {
            Sign = "Loja", Items = [new MyShopItem { ItemId = sword.ItemId, Count = 1, Window = WindowType.INVENTORY, Position = (ushort)sword.Position, Price = 300 }]
        };
        await bot.SendAsync(shop, ct);
        await bot.WaitForAsync<ChatOutcoming>(m => m.Message == Texts.PrivateShops.NeedsItem.Format(player.Language), Wait, ct);
        await server.GiveItemAsync(player, TestServer.AddBonus);
        await bot.WaitForAsync<SetItem>(i => i.ItemId == TestServer.AddBonus, Wait, ct);
        await bot.SendAsync(shop, ct);
        await bot.WaitForAsync<ShopSign>(s => s.Vid == player.Vid && s.Sign == "Loja", Wait, ct);
        await server.OnTheTickAsync(() => player.Inventory.Items.Should().NotContain(i => i.ItemId == TestServer.AddBonus));

        // a death left alone: in the town by himself
        await server.OnTheTickAsync(() => player.Die());
        await server.WaitOnTheTickAsync(() => !player.Dead, "up in town by himself", ct);
    }

    /// <summary>A storage that holds items and has no settings row (its password never changed nor failed) is in use: it opens with no charge and gets its row</summary>
    [Fact]
    public async Task AStorageThatHoldsItems_NeverPays_AndGetsItsPaidRowAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync();
        var (bot, player, keeper) = await WithAKeeperAsync(server, "oldbox", "OldBox", ct);
        await using var _ = bot;
        var account = player.Connection.AccountId!.Value;
        var sword = await server.GiveItemAsync(player, TestServer.Sword);
        var stored = new ItemInstance
        {
            Id = Guid.NewGuid(), ItemId = sword.ItemId, Count = 1, Window = WindowType.INVENTORY,
            Sockets = [.. sword.Sockets], Attributes = [.. sword.Attributes],
        };
        server.Services.GetRequiredService<WriteBehindQueue>().SaveStorageItem(account, stored, 5, player.Player.Id, player.Session);
        await server.Services.GetRequiredService<WriteBehindQueue>().FlushAsync();

        await AskAsync(bot, keeper, ct);
        await bot.WaitForAsync<SafeboxSize>(s => s.WindowSize == 9, Wait, ct);

        await server.OnTheTickAsync(() => player.GetPoint(EPoint.GOLD).Should().Be(0u, "nothing is charged"));
        await server.Services.GetRequiredService<WriteBehindQueue>().FlushAsync();
        using var scope = server.Services.CreateScope();
        (await scope.ServiceProvider.GetRequiredService<IStorageRepository>().GetSettingsAsync(account)).Paid.Should().BeTrue("the row says so");
    }
}
