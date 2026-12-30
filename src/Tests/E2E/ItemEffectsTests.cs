using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Exchange;
using Pallasite.API.Packets.PrivateShop;
using Pallasite.API.Packets.Shop;
using Pallasite.Game;
using Pallasite.Game.Persistence;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>The consumables of the first weeks: food and shop potions that count in the numbers and last through a relogin, the scroll of the city, and what still does nothing says so</summary>
public sealed class ItemEffectsTests
{
    private static async Task<SetItem> GiveAsync(TestServer server, HeadlessClient bot, PlayerEntity player, uint item, CancellationToken ct)
    {
        await server.GiveItemAsync(player, item);
        return await bot.WaitForAsync<SetItem>(i => i.ItemId == item, HeadlessClient.DefaultTimeout, ct);
    }

    [Fact]
    public async Task AFood_RaisesStrengthAndTheShopPotionTheExperience_AndBothSurviveARelogin_WithTheTimeLeftAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (bot, character) = await server.EnterGameAsync("comida", "Comida", ct);
        Guid accountId;
        await using (bot)
        {
            var player = (PlayerEntity)server.Player("Comida");
            accountId = player.Player.AccountId;
            uint before = 0;
            await server.OnTheTickAsync(() => before = player.GetPoint(EPoint.ST));
            var food = await GiveAsync(server, bot, player, TestServer.StrengthFood, ct);
            await bot.SendAsync(new ItemUse { Window = food.Window, Position = food.Position }, ct);
            await bot.WaitForAsync<AffectAdd>(a => a.PointApplyOn == (byte)EPoint.ST && a.ApplyValue == 10, HeadlessClient.DefaultTimeout, ct);
            var potion = await GiveAsync(server, bot, player, TestServer.ExperiencePotion, ct);
            await bot.SendAsync(new ItemUse { Window = potion.Window, Position = potion.Position }, ct);
            await bot.WaitForAsync<AffectAdd>(a => a.Type == 510 && a.PointApplyOn == (byte)EPoint.MALL_EXP_BONUS, HeadlessClient.DefaultTimeout, ct);
            // the row goes out inside the write unit, the item leaves after the commit
            await server.WaitOnTheTickAsync(() => !player.Inventory.Items.Any(i => i.ItemId == TestServer.StrengthFood || i.ItemId == TestServer.ExperiencePotion), "both used up", ct);

            await server.OnTheTickAsync(() =>
            {
                player.GetPoint(EPoint.ST).Should().Be(before + 10, "the food counts in the strength");
                player.GetPoint(EPoint.MALL_EXP_BONUS).Should().Be(50);
                player.ScaleExperience(100).Should().Be(150, "50 % more experience from a kill");
            });
        }

        await TestServer.WaitUntilAsync(async () =>
        {
            using var scope = server.Services.CreateScope();
            var saved = await scope.ServiceProvider.GetRequiredService<IDbPlayerRepository>().GetAffectsAsync(character.Id);
            return server.World.GetPlayer("Comida") is null && saved.Length == 2;
        }, "the affects were saved at the logout", ct);
        await server.WaitForTheSessionToEndAsync("comida", ct);

        var (again, _) = await server.EnterGameAsync("comida", "Comida", ct);
        await using var _a = again;
        var food2 = await again.WaitForAsync<AffectAdd>(a => a.PointApplyOn == (byte)EPoint.ST, HeadlessClient.DefaultTimeout, ct);
        food2.Duration.Should().BeInRange(1, 600, "the time left");
        var back = (PlayerEntity)server.Player("Comida");
        await server.OnTheTickAsync(() =>
        {
            back.GetPoint(EPoint.MALL_EXP_BONUS).Should().Be(50);
            back.GetAffectBonus(EApplyType.STR).Should().Be(10);
        });
    }

    [Theory]
    [InlineData(TestServer.CastSpeedDrink)] // an apply no food counts
    [InlineData(TestServer.UselessItem)] // no rule at all
    public async Task WhatStillDoesNothing_SaysSo_AndIsNotUsedUpAsync(uint item)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("inutil" + item, "Inutil" + item, ct);
        await using var _b = bot;
        var player = (PlayerEntity)server.Player("Inutil" + item);
        var set = await GiveAsync(server, bot, player, item, ct);

        await bot.SendAsync(new ItemUse { Window = set.Window, Position = set.Position }, ct);

        await bot.WaitForAsync<ChatOutcoming>(c => c.Message.StartsWith("Este item não tem efeito aqui", StringComparison.Ordinal), HeadlessClient.DefaultTimeout, ct);
        var kept = false;
        await server.OnTheTickAsync(() => kept = player.Inventory.Items.Any(i => i.ItemId == item) && !player.HasAffect(300 + (uint)EApplyType.CAST_SPEED));
        kept.Should().BeTrue("not used up, and no affect");
    }

    [Theory]
    [InlineData(TestServer.HastePotion, EApplyType.CAST_SPEED, 20)]
    [InlineData(TestServer.GrilledSmelt, EApplyType.ATTACK_BONUS_MONSTER, 5)]
    [InlineData(TestServer.GrilledShiri, EApplyType.MAGIC_ATTACK_BONUS_PER, 3)]
    public async Task ABonusForATime_Counts_AndTheItemIsUsedUpAsync(uint item, EApplyType apply, int value)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("bonus" + item, "Bonus" + item, ct);
        await using var _b = bot;
        var player = (PlayerEntity)server.Player("Bonus" + item);
        var set = await GiveAsync(server, bot, player, item, ct);

        await bot.SendAsync(new ItemUse { Window = set.Window, Position = set.Position }, ct);

        await bot.WaitForAsync<AffectAdd>(a => a.ApplyValue == value, HeadlessClient.DefaultTimeout, ct);
        await server.WaitOnTheTickAsync(() => player.Inventory.Items.All(i => i.ItemId != item), "used up", ct);
        await server.OnTheTickAsync(() => player.GetAffectBonus(apply).Should().Be(value));
    }

    [Fact]
    public async Task TheGrilledPerch_EndsThePoisonAndNotTheFire_AndIsKeptWithoutPoisonAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("perca", "Perca", ct);
        await using var _b = bot;
        var player = (PlayerEntity)server.Player("Perca");
        var perch = await GiveAsync(server, bot, player, TestServer.AntidotePerch, ct);
        var use = new ItemUse { Window = perch.Window, Position = perch.Position };

        await bot.SendAsync(use, ct); // nothing to cure: kept
        await bot.SyncAsync(ct);
        await server.OnTheTickAsync(() =>
        {
            player.Inventory.Items.Should().Contain(i => i.ItemId == TestServer.AntidotePerch);
            player.StartDamageOverTime(EDamageType.POISON, player, 1, 60, TimeSpan.FromSeconds(1)).Should().BeTrue();
            player.StartDamageOverTime(EDamageType.FIRE, player, 1, 60, TimeSpan.FromSeconds(1)).Should().BeTrue();
        });

        await bot.SendAsync(use, ct);

        await server.WaitOnTheTickAsync(() => !player.IsPoisoned, "cured", ct);
        await server.OnTheTickAsync(() =>
        {
            player.IsBurning.Should().BeTrue("only the poison ends");
            player.Inventory.Items.Should().NotContain(i => i.ItemId == TestServer.AntidotePerch);
        });
    }

    [Fact]
    public async Task TheGrilledMirrorCarp_GivesLifeAtOnceAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("carpa", "Carpa", ct);
        await using var _b = bot;
        var player = (PlayerEntity)server.Player("Carpa");
        var carp = await GiveAsync(server, bot, player, TestServer.GrilledMirrorCarp, ct);
        await server.OnTheTickAsync(() => player.Health = 1);

        await bot.SendAsync(new ItemUse { Window = carp.Window, Position = carp.Position }, ct);

        await server.WaitOnTheTickAsync(() => player.Inventory.Items.All(i => i.ItemId != TestServer.GrilledMirrorCarp), "eaten", ct);
        await server.OnTheTickAsync(() => player.Health.Should().BeGreaterThan(1));
    }

    [Fact]
    public async Task TheStoneHandbook_OpensABrokenSocket_AndIsKeptWithNoBrokenStoneAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("manual", "Manual", ct);
        await using var _b = bot;
        var player = (PlayerEntity)server.Player("Manual");
        var sword = await server.GiveItemAsync(player, TestServer.Sword, i => i.Sockets = [1, 28960, 0]);
        var book = await GiveAsync(server, bot, player, TestServer.StoneHandbook, ct);
        var drag = new ItemUseToItem
        {
            SourceWindow = book.Window, SourcePosition = (ushort)book.Position, TargetWindow = WindowType.INVENTORY, TargetPosition = (ushort)sword.Position
        };

        await bot.SendAsync(drag, ct);

        // the book is the last to go: the socket opens inside the write unit, the book leaves after the commit
        await server.WaitOnTheTickAsync(() => player.Inventory.Items.All(i => i.ItemId != TestServer.StoneHandbook), "used up", ct);
        await server.OnTheTickAsync(() => sword.Sockets[1].Should().Be(1));
        await GiveAsync(server, bot, player, TestServer.StoneHandbook, ct);
        await bot.SendAsync(drag, ct);
        await bot.WaitForAsync<ChatOutcoming>(c => c.Message.StartsWith("Não há nenhuma pedra partida", StringComparison.Ordinal), HeadlessClient.DefaultTimeout, ct);
    }

    [Fact]
    public async Task TheSmeltAndTheShiri_RunTogether_AndASecondSmeltReplacesTheFirstAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("peixes", "Peixes", ct);
        await using var _b = bot;
        var player = (PlayerEntity)server.Player("Peixes");
        foreach (var item in new[] { TestServer.GrilledSmelt, TestServer.GrilledShiri, TestServer.GrilledSmelt })
        {
            var fish = await GiveAsync(server, bot, player, item, ct);
            await bot.SendAsync(new ItemUse { Window = fish.Window, Position = fish.Position }, ct);
            await server.WaitOnTheTickAsync(() => player.Inventory.Items.All(i => i.ItemId != item), "eaten", ct);
        }

        await server.OnTheTickAsync(() =>
        {
            player.GetAffectBonus(EApplyType.ATTACK_BONUS_MONSTER).Should().Be(5, "one smelt at a time");
            player.GetAffectBonus(EApplyType.MAGIC_ATTACK_BONUS_PER).Should().Be(3);
        });
    }

    [Fact]
    public async Task TheStoneHandbook_LeavesAPieceThatIsWornOrInATrade_AndDoesNothingWithAShopOpenAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("guarda", "Guarda", ct);
        await using var _b = bot;
        var (friend, _) = await server.EnterGameAsync("amigo", "Amigo", ct);
        await using var _f = friend;
        var player = (PlayerEntity)server.Player("Guarda");
        var other = server.Player("Amigo");
        var sword = await server.GiveItemAsync(player, TestServer.Sword, i => i.Sockets = [28960, 0, 0]);
        var book = await GiveAsync(server, bot, player, TestServer.StoneHandbook, ct);
        var spare = await server.GiveItemAsync(player, TestServer.AddBonus);

        Task DragAsync() => bot.SendAsync(new ItemUseToItem
        {
            SourceWindow = book.Window, SourcePosition = (ushort)book.Position, TargetWindow = WindowType.INVENTORY, TargetPosition = (ushort)sword.Position
        }, ct);

        async Task UntouchedAsync(string where)
        {
            await DragAsync();
            await bot.SyncAsync(ct);
            await server.OnTheTickAsync(() =>
            {
                sword.Sockets[0].Should().Be(28960, where);
                player.Inventory.Items.Should().Contain(i => i.ItemId == TestServer.StoneHandbook, where);
            });
        }

        // in a trade
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == other.Vid, HeadlessClient.DefaultTimeout, ct);
        await bot.SendAsync(new ExchangeRequest { Action = ExchangeAction.Start, Arg1 = other.Vid }, ct);
        await bot.WaitForAsync<ExchangeReply>(r => r.Event == ExchangeEvent.Start, HeadlessClient.DefaultTimeout, ct);
        await bot.SendAsync(new ExchangeRequest { Action = ExchangeAction.ItemAdd, Slot = 0, Window = WindowType.INVENTORY, Cell = (ushort)sword.Position }, ct);
        await bot.WaitForAsync<ExchangeReply>(r => r.Event == ExchangeEvent.ItemAdd, HeadlessClient.DefaultTimeout, ct);
        await UntouchedAsync("in a trade");
        await bot.SendAsync(new ExchangeRequest { Action = ExchangeAction.Cancel }, ct);
        await bot.WaitForAsync<ExchangeReply>(r => r.Event == ExchangeEvent.End, HeadlessClient.DefaultTimeout, ct);

        // with a shop open (of another item)
        await bot.SendAsync(new MyShopBuild
        {
            Sign = "Bonus", Items = [new MyShopItem { ItemId = spare.ItemId, Count = 1, Window = spare.Window, Position = (ushort)spare.Position, Price = 5 }]
        }, ct);
        await bot.WaitForAsync<ShopSign>(s => s.Sign == "Bonus", HeadlessClient.DefaultTimeout, ct);
        await UntouchedAsync("with a shop open");
        await bot.SendAsync(new ShopClose(), ct);
        await bot.SyncAsync(ct);

        // worn
        await bot.SendAsync(new ItemUse { Window = WindowType.INVENTORY, Position = (ushort)sword.Position }, ct);
        await server.WaitOnTheTickAsync(() => sword.Position >= player.Inventory.Size, "worn", ct);
        await UntouchedAsync("worn");
    }

    [Fact]
    public async Task TheScrollOfTheCity_TakesHimToTheTown_AndIsRefusedTooSoonWithoutBeingUsedUpAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer { GameSettings = o => o.Portals.WarpSeconds = 3 };
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("cidade", "Cidade", ct);
        await using var _b = bot;
        var player = (PlayerEntity)server.Player("Cidade");
        var scroll = await GiveAsync(server, bot, player, TestServer.TownScroll, ct);

        // just in: the wait after the last warp holds him, and the scroll stays
        await bot.SendAsync(new ItemUse { Window = scroll.Window, Position = scroll.Position }, ct);
        await bot.WaitForAsync<ChatOutcoming>(c => c.Message.StartsWith("Acabaste de chegar. Espera ", StringComparison.Ordinal), HeadlessClient.DefaultTimeout, ct);
        var kept = false;
        await server.OnTheTickAsync(() => kept = player.Inventory.Items.Any(i => i.ItemId == TestServer.TownScroll));
        kept.Should().BeTrue("refused: not used up");

        // after the wait: the town of the map, the scroll used up
        await TestServer.WaitUntilAsync(async () =>
        {
            var free = false;
            await server.OnTheTickAsync(() => free = player.WhyNotTravel(afterFight: true) is null);
            return free;
        }, "the wait is over", ct);
        await bot.SendAsync(new ItemUse { Window = scroll.Window, Position = scroll.Position }, ct);
        await server.FollowWarpAsync("cidade", bot, "Cidade", ct);

        var arrived = (PlayerEntity)server.Player("Cidade");
        var at = (0, 0);
        var left = true;
        await server.OnTheTickAsync(() =>
        {
            at = (arrived.PositionX, arrived.PositionY);
            left = arrived.Inventory.Items.Any(i => i.ItemId == TestServer.TownScroll);
        });
        at.Should().Be((TestServer.TownX, TestServer.TownY), "the town of the map");
        left.Should().BeFalse("used up by the journey");
    }
}
