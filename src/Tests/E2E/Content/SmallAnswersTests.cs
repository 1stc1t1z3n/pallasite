using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Game.Types.Skills;
using Pallasite.API.Packets;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>What the client only shows when the server says it: the flash of a level, the yang picked up, the glow of a potion, the end of a target, the PvP key</summary>
public sealed class SmallAnswersTests(TestServer server) : IClassFixture<TestServer>
{
    [Fact]
    public async Task ALevel_FlashesForHim_AndForWhoSeesHimAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, watcher, player) = await PairAsync("nivel", "Nivel", ct);
        await using var _1 = bot;
        await using var _2 = watcher;
        var next = 0;

        await server.OnTheTickAsync(() =>
        {
            next = (int)player.GetPoint(EPoint.LEVEL) + 1;
            player.AddPoint(EPoint.EXPERIENCE, (int)(player.GetPoint(EPoint.NEEDED_EXPERIENCE) - player.GetPoint(EPoint.EXPERIENCE)));
        });

        foreach (var sees in new[] { bot, watcher })
        {
            await sees.WaitForAsync<CharacterPointChange>(p => p.Vid == player.Vid && p.Type == (byte)EPoint.LEVEL && p.Amount == 1 && p.Value == next,
                HeadlessClient.DefaultTimeout, ct);
        }
    }

    [Fact]
    public async Task ALevelGiven_FlashesForHimAloneAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, watcher, player) = await PairAsync("dado", "Dado", ct);
        await using var _1 = bot;
        await using var _2 = watcher;

        await server.OnTheTickAsync(() => player.AddPoint(EPoint.LEVEL, 1));

        await bot.WaitForAsync<CharacterPointChange>(p => p.Vid == player.Vid && p.Type == (byte)EPoint.LEVEL && p.Amount == 1, HeadlessClient.DefaultTimeout, ct);
        await watcher.SyncAsync(ct);
        watcher.PacketLog.Should().NotContain(e => e.Packet is CharacterPointChange);
    }

    [Fact]
    public async Task YangPickedUp_IsToldWithItsAmountAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, _) = await server.EnterGameAsync("moedas", "Moedas", ct);
        await using var _1 = bot;
        var player = (PlayerEntity)server.Player("Moedas");
        var had = await server.ReadAsync(() => player.GetPoint(EPoint.GOLD));
        await server.OnTheTickAsync(() => player.Map!.AddGroundItem(new ItemInstance { ItemId = 1 }, player.PositionX, player.PositionY, 750));
        var pile = await bot.WaitForAsync<GroundItemAdd>(g => g.ItemId == 1, HeadlessClient.DefaultTimeout, ct);

        await bot.SendAsync(new ItemPickup { Vid = pile.Vid }, ct);

        await bot.WaitForAsync<CharacterPointChange>(p => p.Vid == player.Vid && p.Type == (byte)EPoint.GOLD && p.Amount == 750 && p.Value == (int)had + 750,
            HeadlessClient.DefaultTimeout, ct);
    }

    [Theory]
    [InlineData(100, 0, new[] { ESpecialEffect.HP_RESTORED })]
    [InlineData(0, 100, new[] { ESpecialEffect.SP_RESTORED })]
    [InlineData(100, 100, new[] { ESpecialEffect.HP_RESTORED, ESpecialEffect.SP_RESTORED })]
    public async Task AQuickPotion_GlowsForHim_AndForWhoSeesHimAsync(int hp, int sp, ESpecialEffect[] effects)
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, watcher, player) = await PairAsync($"brilho{hp}{sp}", $"Brilho{hp}{sp}", ct);
        const uint item = TestServer.QuickPotion;
        var proto = server.Services.GetRequiredService<IItemManager>().GetItem(item)!;
        proto.Values[0] = hp;
        proto.Values[1] = sp;
        await using var _1 = bot;
        await using var _2 = watcher;
        await server.OnTheTickAsync(() => (player.Health, player.Mana) = (1, 1));
        await server.GiveItemAsync(player, item);
        var potion = await bot.WaitForAsync<SetItem>(i => i.ItemId == item, HeadlessClient.DefaultTimeout, ct);

        await bot.SendAsync(new ItemUse { Window = potion.Window, Position = potion.Position }, ct);

        await bot.WaitForAsync<SpecialEffect>(e => e.Vid == player.Vid && e.Effect == effects[^1], HeadlessClient.DefaultTimeout, ct);
        await watcher.WaitForAsync<SpecialEffect>(e => e.Vid == player.Vid && e.Effect == effects[^1], HeadlessClient.DefaultTimeout, ct);
        foreach (var sees in new[] { bot, watcher })
        {
            sees.PacketLog.Where(e => !e.Sent).Select(e => e.Packet).OfType<SpecialEffect>().Select(e => e.Effect).Should().Equal(effects);
        }

        proto.Values[0] = 100;
        proto.Values[1] = 0;
    }

    /// <summary>The look of a speed potion is the mark of its affect, which lasts</summary>
    [Theory]
    [InlineData(TestServer.RedPotion, 0ul)]
    [InlineData(TestServer.SpeedPotion, (ulong)EAffectFlags.MOVEMENT_SPEED_POTION)]
    public async Task ASlowPotion_AndASpeedOne_HaveNoGlowAsync(uint item, ulong mark)
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, watcher, player) = await PairAsync("lenta" + item, "Lenta" + item, ct);
        await using var _1 = bot;
        await using var _2 = watcher;
        await server.OnTheTickAsync(() => player.Health = 1);
        await server.GiveItemAsync(player, item);
        var potion = await bot.WaitForAsync<SetItem>(i => i.ItemId == item, HeadlessClient.DefaultTimeout, ct);

        await bot.SendAsync(new ItemUse { Window = potion.Window, Position = potion.Position }, ct);

        await TestServer.WaitUntilAsync(() => server.ReadAsync(() => player.GetItem(potion.Window, potion.Position) is null), "the potion was used up", ct);
        if (mark != 0) await watcher.WaitForAsync<CharacterUpdate>(u => u.Vid == player.Vid && ((ulong)u.Affects & mark) != 0, HeadlessClient.DefaultTimeout, ct);
        await watcher.SyncAsync(ct);
        foreach (var sees in new[] { bot, watcher }) sees.PacketLog.Should().NotContain(e => e.Packet is SpecialEffect);
    }

    [Fact]
    public async Task AHorseFed_GlowsAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, watcher, player) = await PairAsync("tratador", "Tratador", ct);
        await using var _1 = bot;
        await using var _2 = watcher;
        await server.OnTheTickAsync(() =>
        {
            player.GiveHorse(5);
            player.Player.HorseHealth = 3;
            player.Mana = 500;
            player.RollInclusive = (_, _) => 1;
            player.CallHorse(out _).Should().BeNull();
        });
        await server.GiveItemAsync(player, TestServer.HorseHay);
        uint horse = 0;
        await TestServer.WaitUntilAsync(() => server.ReadAsync(() =>
        {
            horse = player.CalledHorse?.Vid ?? 0;
            return player.CalledHorse?.NearbyEntities.OfType<PlayerEntity>().Count() == 2;
        }), "the horse came", ct);

        await bot.ChatAsync("/user_horse_feed", ct);

        foreach (var sees in new[] { bot, watcher })
        {
            await sees.WaitForAsync<SpecialEffect>(e => e.Vid == horse && e.Effect == ESpecialEffect.HP_RESTORED, HeadlessClient.DefaultTimeout, ct);
        }
    }

    [Fact]
    public async Task APotionThatHealsNothing_DoesNotGlowAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, _) = await server.EnterGameAsync("sembrilho", "SemBrilho", ct);
        await using var _1 = bot;
        var player = (PlayerEntity)server.Player("SemBrilho");
        await server.OnTheTickAsync(() => player.Health = player.GetPoint(EPoint.MAX_HP));
        await server.GiveItemAsync(player, TestServer.QuickPotion);
        var potion = await bot.WaitForAsync<SetItem>(i => i.ItemId == TestServer.QuickPotion, HeadlessClient.DefaultTimeout, ct);

        await bot.SendAsync(new ItemUse { Window = potion.Window, Position = potion.Position }, ct);
        await bot.SyncAsync(ct);

        bot.PacketLog.Should().NotContain(e => !e.Sent && e.Packet is SpecialEffect);
    }

    [Fact]
    public async Task ATargetLetGo_IsNoLongerTold_WhenItIsHurtAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, watcher, player) = await PairAsync("larga", "Larga", ct);
        await using var _1 = bot;
        await using var _2 = watcher;
        var other = (PlayerEntity)server.Player("LargaVe");
        await bot.SendAsync(new TargetChange { TargetVid = other.Vid }, ct);
        await bot.WaitForAsync<SetTarget>(t => t.TargetVid == other.Vid, HeadlessClient.DefaultTimeout, ct);

        await bot.SendAsync(new TargetChange { TargetVid = 0 }, ct);

        await bot.WaitForAsync<SetTarget>(t => t.TargetVid == 0, HeadlessClient.DefaultTimeout, ct);
        await server.OnTheTickAsync(() =>
        {
            player.Target.Should().BeNull();
            other.TargetedBy.Should().NotContain(player, "nothing of it is told to him any more");
        });
    }

    [Fact]
    public async Task APointThatNothingGives_ReadsZero_WithoutAWarningAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, _) = await server.EnterGameAsync("pontos", "Pontos", ct);
        await using var _1 = bot;
        var player = (PlayerEntity)server.Player("Pontos");

        await server.OnTheTickAsync(() =>
        {
            foreach (var point in new[] { EPoint.LEVEL_STEP, EPoint.ATTACK_BONUS_INSECT, EPoint.ATTACK_BONUS_DESERT, EPoint.ATTACK_BONUS_TREE, EPoint.DEFENCE_BONUS })
                player.GetPoint(point).Should().Be(0);
        });

        server.Logs.Where(line => line.Contains("is not implemented on player", StringComparison.Ordinal))
            .Should().OnlyContain(line => line.Contains("Point UNKNOWN", StringComparison.Ordinal), "only these five are asked for here");
    }

    [Fact]
    public async Task ThePvpKey_SendsItsCommandWithCapitals_AndTheModeChangesAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var modes = new TestServer { GameSettings = o => o.Pvp.Modes = true };
        await modes.InitializeAsync();
        var (bot, _) = await modes.EnterGameAsync("teclab", "TeclaB", ct);
        await using var _1 = bot;
        var player = (PlayerEntity)modes.Player("TeclaB");
        await modes.OnTheTickAsync(() =>
        {
            player.Player.Level = 50; // above the protection of the first levels
            player.RefreshPvpMode();
        });

        await bot.ChatAsync("/PKMode 2", ct);

        await bot.WaitForAsync<CharacterUpdate>(u => u.Vid == player.Vid && u.PvpMode == EPvpMode.FREE, HeadlessClient.DefaultTimeout, ct);
    }

    /// <summary>A player and another beside him who sees him</summary>
    private async Task<(HeadlessClient Bot, HeadlessClient Watcher, PlayerEntity Player)> PairAsync(string account, string name, CancellationToken ct)
    {
        var (bot, _) = await server.EnterGameAsync(account, name, ct);
        var (watcher, _) = await server.EnterGameAsync(account + "ve", name + "Ve", ct);
        var (player, other) = ((PlayerEntity)server.Player(name), (PlayerEntity)server.Player(name + "Ve"));
        await TestServer.WaitUntilAsync(() => server.ReadAsync(() => player.NearbyEntities.Contains(other)), "the two see each other", ct);
        return (bot, watcher, player);
    }
}
