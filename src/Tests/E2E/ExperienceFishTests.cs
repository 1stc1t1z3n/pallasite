using AwesomeAssertions;
using Pallasite.API;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Packets;
using Pallasite.Game;
using Pallasite.Game.PlayerUtils;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>The grilled fish that give experience (docs/design/experience-fish.md)</summary>
public sealed class ExperienceFishTests
{
    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;

    private static Task UseAsync(HeadlessClient bot, Pallasite.API.Core.Models.ItemInstance item, CancellationToken ct) =>
        bot.SendAsync(new ItemUse { Window = item.Window, Position = (ushort)item.Position }, ct);

    private static async Task<int> GainAsync(TestServer server, PlayerEntity player)
    {
        var gain = 0;
        await server.OnTheTickAsync(() => gain = player.ScaleExperience(100));
        return gain;
    }

    [Fact]
    public async Task TheGoldfish_AddsBesideTheShopPotion_OneFishAtATime_AndStaysOverDeathAndLogoutAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("peixe", "Peixe", ct);
        var player = (PlayerEntity)server.Player("Peixe");
        var fish = await server.GiveItemAsync(player, TestServer.GrilledGoldfish, i => i.Count = 2);
        var small = await server.GiveItemAsync(player, TestServer.GrilledSweetfish);
        var potion = await server.GiveItemAsync(player, TestServer.ExperiencePotion);
        var plain = await GainAsync(server, player);

        var on = bot.WaitForAsync<AffectAdd>(a => a.ApplyValue == 50, Timeout, ct);
        await UseAsync(bot, fish, ct);
        (await on).Duration.Should().Be(1800);
        (await GainAsync(server, player)).Should().Be(plain * 3 / 2);
        fish.Count.Should().Be(1);

        foreach (var other in new[] { fish, small })
        {
            var already = bot.WaitForAsync<ChatOutcoming>(m => m.Message == Texts.Items.EffectAlreadyActive.Format(Language.Pt), Timeout, ct);
            await UseAsync(bot, other, ct);
            await already;
            other.Count.Should().Be(1);
        }

        var both = bot.WaitForAsync<AffectAdd>(a => a.ApplyValue == 50, Timeout, ct);
        await UseAsync(bot, potion, ct);
        await both;
        (await GainAsync(server, player)).Should().Be(plain * 2, "the potion has a slot of its own, and the two add up");

        await server.OnTheTickAsync(() => player.Damage(player, EDamageType.NORMAL, int.MaxValue));
        (await GainAsync(server, player)).Should().Be(plain * 2, "death takes neither");

        await bot.DisposeAsync();
        await TestServer.WaitUntilAsync(() => Task.FromResult(server.World.GetPlayer("Peixe") is null), "saved and gone", ct);
        var (again, _) = await server.EnterGameAsync("peixe", "Peixe", ct);
        await using var __ = again;
        (await GainAsync(server, (PlayerEntity)server.Player("Peixe"))).Should().Be(plain * 2);
    }

    /// <summary>Timed bonuses give +100 % together at most, one that alone gives more keeps its own; the true sum is kept</summary>
    [Fact]
    public async Task TimedBonuses_GiveAHundredTogetherAtMost_AndTheEndOfOneLeavesTheRestAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("teto", "Teto", ct);
        await using var __ = bot;
        var player = (PlayerEntity)server.Player("Teto");
        var fish = await server.GiveItemAsync(player, TestServer.GrilledGoldfish);
        var plain = await GainAsync(server, player);
        var on = bot.WaitForAsync<AffectAdd>(a => a.ApplyValue == 50, Timeout, ct);
        await UseAsync(bot, fish, ct);
        await on;

        await server.OnTheTickAsync(() =>
        {
            void Ring(int value)
            {
                player.RemoveAffect(ItemEffects.MallAffect, EApplyType.MALL_EXP_BONUS);
                if (value > 0) player.AddAffect(ItemEffects.MallAffect, EApplyType.MALL_EXP_BONUS, value, 0, 1800, 0);
            }

            Ring(80);
            player.ScaleExperience(100).Should().Be(plain * 2, "50 and 80 are cut to 100");
            player.GetAffectBonus(EApplyType.MALL_EXP_BONUS).Should().Be(130, "the true sum is kept");
            Ring(0);
            player.ScaleExperience(100).Should().Be(plain * 3 / 2, "the 80 ended, the 50 is whole");
            Ring(100);
            player.ScaleExperience(100).Should().Be(plain * 2, "100 and 50");
            Ring(150);
            player.ScaleExperience(100).Should().Be(plain * 5 / 2, "one above the limit keeps its own, and the fish adds nothing");
        });
    }
}
