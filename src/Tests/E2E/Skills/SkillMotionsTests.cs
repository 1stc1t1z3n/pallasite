using AwesomeAssertions;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Game.Types.Skills;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>
/// A realm's skill_motions.csv (invented here): the hits of a cast count while its motion lasts and not after, and a shot takes only the
/// extra targets its formula gives
/// </summary>
public sealed class SkillMotionsTests
{
    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;

    [Fact]
    public async Task TheHitsOfACast_LandInTheWindow_AndNotAfter_AndOneTargetTooManyDoesNotAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        // skill 47 announces itself with motion 17 and its last hit comes at 2500 ms: its window is 3000 ms; one extra target at most
        await using var server = new TestServer
        {
            SkillMotions = "skill,grade,motion,last_hit_ms\n47,0,17,2500\n",
            GameSettings = o =>
            {
                o.Skills.ExtraTargets = new Dictionary<byte, string> { [47] = "1" };
                o.Skills.HitsPerTarget[47] = 12; // each arrow of the shower hits the one aimed at
                o.Battle.HitBudgetSwings = 0; // the shots come faster than a bow shoots: the pace is not what is tested
            }
        };
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("flechas", "Flechas", ct, EPlayerClassGendered.NINJA_FEMALE);
        await using var _ = bot;
        var player = (PlayerEntity)server.Player("Flechas");
        await WearAsync(server, bot, player, TestServer.Bow, 1, ct);
        await WearAsync(server, bot, player, TestServer.Arrows, 50, ct);
        await server.OnTheTickAsync(() =>
        {
            player.SetPoint(EPoint.LEVEL, 30);
            player.Skills.SetSkillGroup(ESkillGroup.BRANCH_B);
            player.Skills.SetLevel(ESkill.ARROW_SHOWER, ESkillLevel.NORMAL17);
        });
        var dogs = new List<MonsterEntity>();
        for (var i = 0; i < 3; i++) dogs.Add(server.SpawnMonster(TestServer.WildDog, player.PositionX + 300 + i * 60, player.PositionY));
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == dogs[2].Vid, Timeout, ct);
        var full = dogs.Select(d => d.Health).ToArray();

        await bot.SendAsync(new PlayerUseSkill { SkillId = (int)ESkill.ARROW_SHOWER, TargetVid = (int)dogs[0].Vid }, ct);
        await ShootAsync(bot, dogs, ct);
        dogs[0].Health.Should().BeLessThan(full[0], "the main target is hit in time");
        dogs[1].Health.Should().BeLessThan(full[1], "the one extra target the formula gives");
        dogs[2].Health.Should().Be(full[2], "the second extra target is one too many");

        // a moment after the use: inside the 3000 ms window
        var before = dogs[0].Health;
        await ShootAsync(bot, dogs, ct);
        dogs[0].Health.Should().BeLessThan(before, "a second shot of the same cast is in time");

        await Task.Delay(3100, ct); // more than 3 s after the use: past the window
        var mark = bot.PacketLog.Count;
        await ShootAsync(bot, dogs, ct);
        // asked of the damage packets: a hurt monster's life comes back by itself
        bot.PacketLog.Skip(mark).Select(p => p.Packet).OfType<DamageInfo>().Should().NotContain(d => d.Vid == dogs[0].Vid, "a hit after the window does not land");
    }

    /// <summary>The double shot: every arrow of the level lands on the target named once, each its share of the table's one hit</summary>
    [Fact]
    public async Task TheDoubleShotAtMaster_AllFiveArrowsLandOnAStillMonsterAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer
        {
            SkillMotions = "skill,grade,motion,last_hit_ms\n46,0,16,2000\n",
            GameSettings = o => o.Battle.HitBudgetSwings = 0
        };
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("flechas5", "Flechas5", ct, EPlayerClassGendered.NINJA_FEMALE);
        await using var _ = bot;
        var player = (PlayerEntity)server.Player("Flechas5");
        await WearAsync(server, bot, player, TestServer.Bow, 1, ct);
        await WearAsync(server, bot, player, TestServer.Arrows, 50, ct);
        await server.OnTheTickAsync(() =>
        {
            player.SetPoint(EPoint.LEVEL, 30);
            player.Skills.SetSkillGroup(ESkillGroup.BRANCH_B);
            player.Skills.SetLevel(ESkill.REPETITIVE_SHOT, ESkillLevel.MASTER_M1);
        });
        var dog = server.SpawnMonster(TestServer.WildDog, player.PositionX + 300, player.PositionY);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == dog.Vid, Timeout, ct);
        var full = dog.Health;

        await bot.SendAsync(new PlayerUseSkill { SkillId = (int)ESkill.REPETITIVE_SHOT, TargetVid = (int)dog.Vid }, ct);
        await bot.SendAsync(new FlyTargeting { TargetVid = dog.Vid, X = dog.PositionX, Y = dog.PositionY }, ct);
        for (var i = 0; i < 17; i++) await bot.SendAsync(new Shoot { Type = (byte)ESkill.REPETITIVE_SHOT }, ct);
        await bot.SyncAsync(ct);

        var spent = 50 - player.Inventory.EquipmentWindow.GetItem(EquipmentSlot.ARROW)!.Count;
        spent.Should().Be(5, "master 1 is a power of 50 %: 2 + floor(6 * 0.5) arrows");
        (full - dog.Health).Should().Be(60, "the table's one hit (60) shared by the arrows, exactly");
    }

    /// <summary>The double shot: every arrow of the level lands on the target named once, each its share of the table's one hit</summary>
    [Fact]
    public async Task TheDoubleShot_EveryArrowOfTheLevelLandsAndSharesTheTablesOneHitAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer
        {
            SkillMotions = "skill,grade,motion,last_hit_ms\n46,0,16,2000\n",
            GameSettings = o => o.Battle.HitBudgetSwings = 0
        };
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("flechas", "Flechas", ct, EPlayerClassGendered.NINJA_FEMALE);
        await using var _ = bot;
        var player = (PlayerEntity)server.Player("Flechas");
        await WearAsync(server, bot, player, TestServer.Bow, 1, ct);
        await WearAsync(server, bot, player, TestServer.Arrows, 50, ct);
        await server.OnTheTickAsync(() =>
        {
            player.SetPoint(EPoint.LEVEL, 30);
            player.Skills.SetSkillGroup(ESkillGroup.BRANCH_B);
            player.Skills.SetLevel(ESkill.REPETITIVE_SHOT, ESkillLevel.NORMAL17);
        });
        var dog = server.SpawnMonster(TestServer.WildDog, player.PositionX + 300, player.PositionY);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == dog.Vid, Timeout, ct);
        var full = dog.Health;

        await bot.SendAsync(new PlayerUseSkill { SkillId = (int)ESkill.REPETITIVE_SHOT, TargetVid = (int)dog.Vid }, ct);
        await bot.SendAsync(new FlyTargeting { TargetVid = dog.Vid, X = dog.PositionX, Y = dog.PositionY }, ct);
        for (var i = 0; i < 17; i++) await bot.SendAsync(new Shoot { Type = (byte)ESkill.REPETITIVE_SHOT }, ct);
        await bot.SyncAsync(ct);

        var spent = 50 - player.Inventory.EquipmentWindow.GetItem(EquipmentSlot.ARROW)!.Count;
        spent.Should().Be(4, "skill level 17 is a power of 36 %: 2 + floor(6 * 0.36) arrows, the count of the client too; " +  "the table's one hit is not the count, and the shots past the volley are not spent");
        (full - dog.Health).Should().Be(60, "the table's one hit (60) shared by the arrows, exactly");
    }

    private static async Task ShootAsync(HeadlessClient bot, List<MonsterEntity> dogs, CancellationToken ct)
    {
        await bot.SendAsync(new FlyTargeting { TargetVid = dogs[0].Vid, X = dogs[0].PositionX, Y = dogs[0].PositionY }, ct);
        await bot.SendAsync(new AddFlyTargeting { TargetVid = dogs[1].Vid, X = dogs[1].PositionX, Y = dogs[1].PositionY }, ct);
        await bot.SendAsync(new AddFlyTargeting { TargetVid = dogs[2].Vid, X = dogs[2].PositionX, Y = dogs[2].PositionY }, ct);
        await bot.SendAsync(new Shoot { Type = (byte)ESkill.ARROW_SHOWER }, ct);
        await bot.SyncAsync(ct);
    }

    private static async Task WearAsync(TestServer server, HeadlessClient bot, IPlayerEntity player, uint vnum, byte count, CancellationToken ct)
    {
        await server.GiveItemAsync(player, vnum, i => i.Count = count);
        var slot = await bot.WaitForAsync<SetItem>(i => i.ItemId == vnum, Timeout, ct);
        await bot.SendAsync(new ItemUse { Window = slot.Window, Position = slot.Position }, ct);
        await bot.WaitForAsync<SetItem>(i => i.ItemId == vnum && i.Position != slot.Position, Timeout, ct);
    }
}
