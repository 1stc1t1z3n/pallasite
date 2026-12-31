using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Packets;
using Pallasite.Game;
using Pallasite.Game.Extensions;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>What the items of the two special places do (docs/design/items/special-slots.md): worn through the client's own packet, the effect of their kind counts</summary>
public sealed class SpecialEffectsTests
{
    /// <summary>A ring of 50 % and a medal of 20 %, two kinds, both worn: the experience of a kill is x1.5 and then x1.2 on that (x1.8), not x1.7</summary>
    [Fact]
    public async Task AWornExperienceRing_AndMedal_AreEachOnTheResultOfTheLastAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer
        {
            GameSettings = o => o.Special.Kinds =
            [
                new SpecialKind { Name = "ring", Items = [TestServer.ExperienceRing], Effect = "Experience", Percent = 50 },
                new SpecialKind { Name = "medal", Items = [TestServer.ExperienceMedal], Effect = "Experience", Percent = 20 },
            ],
        };
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("anelista", "Anelista", ct);
        await using var _b = bot;
        var player = (PlayerEntity)server.Player("Anelista");
        int plain = 0;
        await server.OnTheTickAsync(() => plain = player.ScaleExperience(1000));

        foreach (var item in new[] { TestServer.ExperienceRing, TestServer.ExperienceMedal })
        {
            await server.GiveItemAsync(player, item);
            var bag = await bot.WaitForAsync<SetItem>(i => i.ItemId == item, HeadlessClient.DefaultTimeout, ct);
            await bot.SendAsync(new ItemUse { Window = bag.Window, Position = bag.Position }, ct);
            await bot.WaitForAsync<SetItem>(i => i.ItemId == item && i.Position != bag.Position, HeadlessClient.DefaultTimeout, ct);
            if (item == TestServer.ExperienceRing) await server.OnTheTickAsync(() => player.ScaleExperience(1000).Should().Be(plain * 3 / 2, "the ring: 50 % more"));
        }

        await server.OnTheTickAsync(() => player.ScaleExperience(1000).Should().Be(plain * 18 / 10, "then the medal on that: x1.5 x1.2"));
    }

    /// <summary>With no settings at all the ring, the gloves and the book of the public wikis count as soon as they are worn</summary>
    [Fact]
    public async Task WithNoSettings_TheClassicRingGlovesAndBook_Count_AsSoonAsTheyAreWornAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("classico", "Classico", ct);
        await using var _b = bot;
        var player = (PlayerEntity)server.Player("Classico");
        int plain = 0;
        await server.OnTheTickAsync(() => plain = player.ScaleExperience(1000));

        await WearAsync(server, bot, player, TestServer.ClassicExperienceRing, ct);
        await WearAsync(server, bot, player, TestServer.ThiefGloves, ct);
        await server.OnTheTickAsync(() =>
        {
            player.ScaleExperience(1000).Should().Be(plain * 3 / 2, "the ring: 50 % more");
            ((IHasSpecialGains)player).SpecialGains.DropChance.Should().BeTrue("the gloves");
            player.Inventory.EquipmentWindow.Unique1!.ItemId.Should().Be(TestServer.ClassicExperienceRing);
            player.Inventory.EquipmentWindow.Unique2!.ItemId.Should().Be(TestServer.ThiefGloves);
        });

        // the book takes the place of the gloves
        await WearAsync(server, bot, player, TestServer.LeaderBook, ct);
        await server.OnTheTickAsync(() => (((IHasSpecialGains)player).SpecialGains.LeaderBook, ((IHasSpecialGains)player).SpecialGains.DropChance).Should().Be((30, false)));
    }

    /// <summary>The ring multiplies after the timed bonuses are cut to their limit (100 %): 80 % and 70 % count as 100 %, and the ring takes x2 to x3</summary>
    [Fact]
    public async Task TheClassicRing_WithTheTimedBonusesAtTheLimit_MultipliesWhatIsLeftOfThemAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("teto", "Teto", ct);
        await using var _b = bot;
        var player = (PlayerEntity)server.Player("Teto");
        int plain = 0;
        await server.OnTheTickAsync(() =>
        {
            plain = player.ScaleExperience(1000);
            player.AddAffect(901, EApplyType.MALL_EXP_BONUS, 80, 0, 600, 0);
            player.AddAffect(902, EApplyType.MALL_EXP_BONUS, 70, 0, 600, 0);
            player.ScaleExperience(1000).Should().Be(plain * 2, "150 % of timed bonuses, cut to 100 %");
        });

        await WearAsync(server, bot, player, TestServer.ClassicExperienceRing, ct);

        await server.OnTheTickAsync(() => player.ScaleExperience(1000).Should().Be(plain * 3));
    }

    /// <summary>
    /// Under the Fugitive's Cape the others are told a neutral rank, and one in the hostile mode may not hit a wearer who is negative; taken off,
    /// the real rank shows at once
    /// </summary>
    [Fact]
    public async Task TheFugitivesCape_ShowsANeutralRank_UntilItComesOffAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer { GameSettings = o => o.Pvp.Modes = true };
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("fugido", "Fugido", ct);
        await using var _b = bot;
        var (other, _) = await server.EnterGameAsync("guarda", "Guarda", ct);
        await using var _o = other;
        var (player, hunter) = ((PlayerEntity)server.Player("Fugido"), (PlayerEntity)server.Player("Guarda"));
        await other.WaitForAsync<SpawnCharacter>(s => s.Vid == player.Vid, TestServer.ConditionTimeout, ct);
        await server.OnTheTickAsync(() =>
        {
            (player.Player.Level, hunter.Player.Level) = (30, 30);
            player.RefreshPvpMode();
            hunter.RefreshPvpMode();
            player.AddAlignment(-5000);
        });
        await other.ChatAsync("/pkmode 1", ct);
        await other.WaitForAsync<CharacterUpdate>(u => u.Vid == hunter.Vid && u.PvpMode == EPvpMode.HOSTILE, TestServer.ConditionTimeout, ct);
        var pvp = server.Services.GetRequiredService<PvpManager>();
        await server.OnTheTickAsync(() => pvp.CanAttack(hunter, player).Should().BeTrue("a negative rank may be hunted"));
        await other.SyncAsync(ct);
        while (other.TryTake<CharacterUpdate>(_ => true, out _))
        {
        }

        await WearAsync(server, bot, player, TestServer.FugitiveCape, ct);

        await other.WaitForAsync<CharacterUpdate>(u => u.Vid == player.Vid && u.RankPoints == 0, TestServer.ConditionTimeout, ct);
        await server.OnTheTickAsync(() =>
        {
            pvp.CanAttack(hunter, player).Should().BeFalse("he shows as neutral");
            player.Alignment.Should().Be(-5000, "the real rank stays");
        });

        var worn = await server.ReadAsync(() => player.Inventory.EquipmentWindow.Unique1!.Position);
        await bot.SendAsync(new ItemUse { Window = WindowType.INVENTORY, Position = (ushort)worn }, ct);

        await other.WaitForAsync<CharacterUpdate>(u => u.Vid == player.Vid && u.RankPoints == -500, TestServer.ConditionTimeout, ct);
        await server.OnTheTickAsync(() => pvp.CanAttack(hunter, player).Should().BeTrue());
    }

    /// <summary>The cape whose time runs out while it is worn is gone, and the real rank shows at once</summary>
    [Fact]
    public async Task ACapeThatRunsOut_ShowsTheRealRankAtOnceAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("gasta", "Gasta", ct);
        await using var _b = bot;
        var player = (PlayerEntity)server.Player("Gasta");
        await server.OnTheTickAsync(() => player.AddAlignment(-5000));
        await server.GiveItemAsync(player, TestServer.FugitiveCape, i => (i.Sockets[1], i.Sockets[2]) = (58, 1)); // two seconds left
        var bag = await bot.WaitForAsync<SetItem>(i => i.ItemId == TestServer.FugitiveCape, TestServer.ConditionTimeout, ct);
        await bot.SendAsync(new ItemUse { Window = bag.Window, Position = bag.Position }, ct);
        await bot.WaitForAsync<CharacterUpdate>(u => u.Vid == player.Vid && u.RankPoints == 0, TestServer.ConditionTimeout, ct);
        while (bot.TryTake<CharacterUpdate>(u => u.RankPoints != 0, out _))
        {
        } // the one of before the cape

        await bot.WaitForAsync<CharacterUpdate>(u => u.Vid == player.Vid && u.RankPoints == -500, TestServer.ConditionTimeout, ct);

        await server.OnTheTickAsync(() => player.Inventory.EquipmentWindow.Unique1.Should().BeNull("it is gone"));
    }

    private static async Task WearAsync(TestServer server, HeadlessClient bot, PlayerEntity player, uint item, CancellationToken ct)
    {
        await server.GiveItemAsync(player, item);
        var bag = await bot.WaitForAsync<SetItem>(i => i.ItemId == item, HeadlessClient.DefaultTimeout, ct);
        await bot.SendAsync(new ItemUse { Window = bag.Window, Position = bag.Position }, ct);
        await bot.WaitForAsync<SetItem>(i => i.ItemId == item && i.Position != bag.Position, HeadlessClient.DefaultTimeout, ct);
    }
}
