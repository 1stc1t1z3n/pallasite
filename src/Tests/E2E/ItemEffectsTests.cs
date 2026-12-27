using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Packets;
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

            await server.OnTheTickAsync(() =>
            {
                player.GetPoint(EPoint.ST).Should().Be(before + 10, "the food counts in the strength");
                player.GetPoint(EPoint.MALL_EXP_BONUS).Should().Be(50);
                player.ScaleExperience(100).Should().Be(150, "50 % more experience from a kill");
                player.Inventory.Items.Should().NotContain(i => i.ItemId == TestServer.StrengthFood || i.ItemId == TestServer.ExperiencePotion, "both used up");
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
    [InlineData(TestServer.CastSpeedDrink)] // an apply nobody counts yet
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

        await bot.WaitForAsync<ChatOutcoming>(c => c.Message.StartsWith("Este item ainda não faz nada", StringComparison.Ordinal), HeadlessClient.DefaultTimeout, ct);
        var kept = false;
        await server.OnTheTickAsync(() => kept = player.Inventory.Items.Any(i => i.ItemId == item) && !player.HasAffect(300 + (uint)EApplyType.CAST_SPEED));
        kept.Should().BeTrue("not used up, and no affect");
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
