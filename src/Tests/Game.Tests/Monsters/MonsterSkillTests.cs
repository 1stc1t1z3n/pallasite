using AwesomeAssertions;
using Microsoft.Extensions.FileProviders;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Skills;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Packets;
using Pallasite.Game;
using Pallasite.Game.Extensions;
using Pallasite.Game.Skills;
using Pallasite.Game.World.Entities;
using Pallasite.Tests;

namespace Game.Tests;

/// <summary>
/// The skills of the monsters (docs/design/monsters/monster-skills.md), with a made-up boss: skill number 900 (above 255, which a byte cannot hold) at level 27, a crush of
/// 300 around the boss, -5 × k × atk, every 4 s. The numbers are invented; the rules are the ones of the real rows.
/// </summary>
public class MonsterSkillTests
{
    private const string Table =
        "900\tCrush\t1\t1\t1\t0\tNONE\t-5*k*atk\t0\t0\t0\t4\t-5*k*atk\t0\tATTACK,SPLASH,USE_MELEE_DAMAGE\t\tNONE\t0\t0\t\t0\t0\tMELEE\t0\t1\t0\t300\n";

    private static readonly MonsterSkillsOptions Options = new();

    private static MonsterSkillRow Always() => new() { ChancePercent = 100 };

#pragma warning disable CA2000 // the provider lives as long as the world; the test deletes the folder
    private static async Task<(TickWorld World, MonsterEntity Boss, MonsterSkillCaster Caster, DirectoryInfo Root)> SetUpAsync(
        MonsterSkillRow? row = null, int players = 2)
    {
        var root = Directory.CreateTempSubdirectory("qc-monster-skills-");
        await File.WriteAllTextAsync(Path.Combine(root.FullName, "skilltable.txt"), Table, TestContext.Current.CancellationToken);
        var files = new PhysicalFileProvider(root.FullName);
        var world = new TickWorld(mobs: 1, players: players, data: files);
        await ((SkillManager)world.Get<ISkillManager>()).LoadAsync(TestContext.Current.CancellationToken);
        var boss = (MonsterEntity)world.AnyMonster;
        boss.Random = FixedRandom.Lowest; // every first use at its shortest, every roll a hit
        boss.Stop();
        boss.Proto.BattleType = EBattleType.SPECIAL; // the kind without a normal hit
        var skill = world.Get<ISkillManager>().GetMonsterSkill(900)!;
        var caster = new MonsterSkillCaster(boss, skill, 27, row ?? Always(), Options, motionHit: null);
        boss.Skills = caster;
        foreach (var player in world.Players)
        {
            player.Health = int.MaxValue;
            CombatTickTests.NextTo(boss, player);
        }

        world.Tick(0); // the nearby lists
        foreach (var c in world.Connections) c.Packets = [];
        return (world, boss, caster, root);
    }

    private static void Advance(TickWorld world, MonsterSkillCaster caster, double seconds, double step = 0.1)
    {
        for (var t = 0.0; t < seconds - 1e-9; t += step)
        {
            var ctx = world.NextContext(step * 1000);
            caster.Tick(ctx);
            caster.TryStart(ctx);
        }
    }

    [Fact]
    public async Task TheTable_KeepsTheSkillOfTheMonsters_OutsideTheByteOfThePlayersAsync()
    {
        var (world, _, _, root) = await SetUpAsync();
        using var _1 = world;
        var skills = world.Get<ISkillManager>();

        var skill = skills.GetMonsterSkill(900);

        skill.Should().NotBeNull();
        (skill!.Number, skill.Id, skill.SplashRange, skill.MaxLevel).Should().Be((900, ESkill.UNKNOWN, 300u, (short)1));
        skills.GetSkill(ESkill.UNKNOWN).Should().BeNull("the row is not one of the players' skills");
        skills.GetMonsterSkill(32).Should().BeNull();
        root.Delete(true);
    }

    /// <summary>The power at level 27 is 0.66: 66 % of the 100 of a class skill's maximum level 1</summary>
    [Fact]
    public async Task Damage_IsFiveTimesThePowerTimesTheAttack_LessTheDefence_ForEveryoneInTheRadiusAsync()
    {
        var (world, boss, caster, root) = await SetUpAsync(players: 3);
        using var _1 = world;
        MonsterSkillCaster.Power(world.Get<ISkillManager>().GetMonsterSkill(900)!, 27).Should().Be(0.66);
        var victims = world.Players;
        var atk = boss.MeleeSkillBase(victims[0], false); // the boss's roll is fixed: the same every time
        var defence = (int)victims[0].GetPoint(EPoint.DEFENCE_GRADE);
        var expected = (int)(5 * 0.66 * atk) - defence;
        expected.Should().BePositive("a hit the test can see");

        Advance(world, caster, 3.0); // the first use at 2 s, the blow 0.6 s later

        foreach (var victim in victims) (int.MaxValue - victim.Health).Should().Be(Math.Max(expected, 3), "the same blow on each, no limit of victims");
        root.Delete(true);
    }

    [Fact]
    public async Task TheCast_IsAnnouncedWithTheSlot_BeforeTheDamageAsync()
    {
        var (world, _, caster, root) = await SetUpAsync(new MonsterSkillRow { ChancePercent = 100, Slot = 0 });
        using var _1 = world;

        Advance(world, caster, 0.25);

        var packet = world.Connections[0].Packets!.OfType<CharacterMoveOut>().Should().ContainSingle(p => p.MovementType == CharacterMovementType.MOB_SKILL).Which;
        packet.Argument.Should().Be(0);
        caster.Casting.Should().BeTrue();
        world.Players[0].Health.Should().Be(int.MaxValue, "the blow comes after the warning");
        root.Delete(true);
    }

    [Fact]
    public async Task WhoLeftTheRadiusByTheBlow_IsNotHit_AndWhoEntersIsAsync()
    {
        var (world, boss, caster, root) = await SetUpAsync(players: 3);
        using var _1 = world;
        var (left, stays, comes) = (world.Players[0], world.Players[1], world.Players[2]);
        comes.PositionX = boss.PositionX + 2000; // out of the radius at the cast

        Advance(world, caster, 0.25); // cast
        left.PositionX = boss.PositionX + 2000; // gone before the blow
        comes.PositionX = boss.PositionX; // arrives before the blow
        Advance(world, caster, 0.7);

        left.Health.Should().Be(int.MaxValue);
        stays.Health.Should().BeLessThan(int.MaxValue);
        comes.Health.Should().BeLessThan(int.MaxValue);
        root.Delete(true);
    }

    [Fact]
    public async Task ANewMonster_HasItsSkillReady_AndAHitFindsOnlyWhoIsAtItsPointAsync()
    {
        var row = new MonsterSkillRow
        {
            ChancePercent = 100,
            Hits = [new() { DelaySeconds = 0.5, Distance = 400, Radius = 150 }, new() { DelaySeconds = 1.5, Distance = 0, Radius = 150 }],
        };
        var (world, boss, caster, root) = await SetUpAsync(row, players: 3);
        using var _1 = world;
        var (ahead, near, aside) = (world.Players[0], world.Players[1], world.Players[2]);
        (ahead.PositionX, ahead.PositionY) = (boss.PositionX + 400, boss.PositionY);
        (near.PositionX, near.PositionY) = (boss.PositionX - 100, boss.PositionY);
        (aside.PositionX, aside.PositionY) = (boss.PositionX, boss.PositionY + 400);
        world.Tick(0);
        boss.Target = ahead;

        Advance(world, caster, 0.1);
        caster.Casting.Should().BeTrue("ready at its first attack");
        boss.Target = aside; // the points were fixed at the start: turning changes nothing
        Advance(world, caster, 0.7);
        ahead.Health.Should().BeLessThan(int.MaxValue);
        (near.Health, aside.Health).Should().Be((int.MaxValue, int.MaxValue));
        Advance(world, caster, 1.0);

        near.Health.Should().BeLessThan(int.MaxValue, "the second hit is around the monster");
        aside.Health.Should().Be(int.MaxValue);
        root.Delete(true);
    }

    [Fact]
    public async Task AStunAtTheMomentOfAHit_LosesThatHitOnlyAsync()
    {
        var row = new MonsterSkillRow
        {
            ChancePercent = 100,
            Hits = [new() { DelaySeconds = 0.5, Radius = 300 }, new() { DelaySeconds = 2, Radius = 300 }],
        };
        var (world, boss, caster, root) = await SetUpAsync(row, players: 1);
        using var _1 = world;
        var player = world.Players[0];

        Advance(world, caster, 0.1);
        boss.StartStun(TimeSpan.FromSeconds(1));
        Advance(world, caster, 1.0);
        player.Health.Should().Be(int.MaxValue);
        boss.Wake(); // a use asked by hand does not wake it, as one from its own update would
        for (var i = 0; i < 3; i++) world.ServerTick(500); // the stun ends, the second hit is due

        player.Health.Should().BeLessThan(int.MaxValue);
        root.Delete(true);
    }

    [Theory]
    [InlineData(1, 0, 1)] // both ready, the first wins its draw
    [InlineData(100, 1, 0)] // the first misses, the second wins
    public async Task TwoSkills_AreTriedInTheirOrder_EachWithItsOwnCooldownAsync(int firstDraw, int slot, int then)
    {
        var (world, boss, caster, root) = await SetUpAsync(new MonsterSkillRow(), players: 1);
        using var _1 = world;
        caster.Add(world.Get<ISkillManager>().GetMonsterSkill(900)!, 27, new MonsterSkillRow { Slot = 1, CooldownSeconds = 30 }, null);
        var draws = new Queue<int>([firstDraw, 1]);
        boss.Random = new FixedRandom((min, max) => max == 101 && draws.Count > 0 ? draws.Dequeue() : min);
        int Argument() => world.Connections[0].Packets!.OfType<CharacterMoveOut>().Last(p => p.MovementType == CharacterMovementType.MOB_SKILL).Argument;

        Advance(world, caster, 0.1);
        Argument().Should().Be(slot);
        Advance(world, caster, 1.0); // its hit is over; the other one is still ready

        Argument().Should().Be(then, "the one not used is ready, the other waits its cooldown");
        (caster.CooldownOf(0), caster.CooldownOf(1)).Should().Be((TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(30)));
        root.Delete(true);
    }

    [Theory]
    [InlineData(10, true)]
    [InlineData(11, false)]
    public void ARow_HasAtMostTenHits(int hits, bool valid)
    {
        var row = new MonsterSkillRow { Hits = [.. Enumerable.Range(0, hits).Select(_ => new MonsterSkillHit { Radius = 100 })] };

        new MonsterSkillsOptions { Monsters = { [1] = row } }.IsValid.Should().Be(valid);
        MonsterSkillsOptions.Error.Should().Contain("at most 10 Hits");
    }

    [Fact]
    public void TheClassicRows_AreValid_AndAnOperatorsRowTakesTheirPlace()
    {
        var options = new MonsterSkillsOptions();
        options.Enabled.Should().BeTrue();
        options.RowFor(1093)!.Should().Match<MonsterSkillRow>(r => r.IsValid && r.Hits.Count == 3 && r.Second!.Slot == 1 && r.ChancePercent == 50);
        for (var id = 1u; id < 10_000; id++) (options.RowFor(id)?.IsValid ?? true).Should().BeTrue($"the row of {id}");
        options.Monsters[1093] = new MonsterSkillRow { ChancePercent = 0 };

        options.RowFor(1093).Should().BeSameAs(options.Monsters[1093]);
        options.RowFor(101).Should().BeNull();
    }

    [Fact]
    public async Task EveryCooldown_ItCastsAgain_NotSoonerAsync()
    {
        var (world, boss, caster, root) = await SetUpAsync(players: 1);
        using var _1 = world;
        var player = world.Players[0];
        int Casts() => world.Connections[0].Packets!.OfType<CharacterMoveOut>().Count(p => p.MovementType == CharacterMovementType.MOB_SKILL);

        Advance(world, caster, 0.25);
        Casts().Should().Be(1);
        Advance(world, caster, 3.7); // 3.9 s after the first cast began
        Casts().Should().Be(1);
        Advance(world, caster, 0.4); // 4.2 s after
        Casts().Should().Be(2);
        caster.CooldownOf(0).Should().Be(TimeSpan.FromSeconds(4), "from the table's formula");
        player.Health.Should().BeLessThan(int.MaxValue);
        root.Delete(true);
    }

    [Fact]
    public async Task ABossInTheMiddleOfASkill_CallsNoHelperAsync()
    {
        var (world, boss, caster, root) = await SetUpAsync(players: 1);
        using var _1 = world;
        boss.Proto.SummonId = 43;
        boss.SettleSpecial();
        var player = world.Players[0];
        Advance(world, caster, 0.25);
        caster.Casting.Should().BeTrue();

        world.Tick(2000, ctx => boss.TryCallHelper(ctx, player));
        var during = world.Monsters.Count;
        Advance(world, caster, 3);
        caster.Casting.Should().BeFalse();
        world.Tick(2000, ctx => boss.TryCallHelper(ctx, player));
        world.Tick();

        (during, world.Monsters.Count).Should().Be((1, 2));
        root.Delete(true);
    }

    [Fact]
    public async Task AStunnedOrDeadBoss_DoesNotLandTheBlowAsync()
    {
        var (world, boss, caster, root) = await SetUpAsync(players: 1);
        using var _1 = world;
        Advance(world, caster, 0.25);
        caster.Casting.Should().BeTrue();

        boss.StartStun(TimeSpan.FromSeconds(5));
        Advance(world, caster, 1);

        caster.Casting.Should().BeFalse();
        world.Players[0].Health.Should().Be(int.MaxValue);
        root.Delete(true);
    }

    /// <summary>
    /// Everybody leaves during the warning: the monster stays awake until the blow, which hits nobody. Asleep with it, the blow would fall on whoever
    /// came next, with no warning
    /// </summary>
    [Fact]
    public async Task EverybodyLeavesDuringTheWarning_TheBlowIsOverOnTime_AndDoesNotWaitForTheNextOneAsync()
    {
        var (world, boss, caster, root) = await SetUpAsync(players: 1);
        using var _1 = world;
        var player = world.Players[0];
        boss.Target = player;
        for (var i = 0; i < 500 && !caster.Casting; i++) world.Tick(10);
        caster.Casting.Should().BeTrue();

        var game = player.Map!.World;
        game.DespawnEntity(player);
        world.Tick(10);
        boss.Target.Should().BeNull();
        (caster.Casting, boss.Asleep).Should().Be((true, false), "the blow is still to come");
        for (var i = 0; i < 60; i++) world.Tick(10);
        (caster.Casting, boss.Asleep).Should().Be((false, true), "the warning is 0.6 s");

        var health = player.Health;
        game.SpawnEntity(player);
        for (var i = 0; i < 50; i++) world.Tick(10);
        player.Health.Should().Be(health);
        root.Delete(true);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(2, true)]
    public async Task TheStun_OfTheMainTarget_IsOurSettingAndOffByDefaultAsync(double seconds, bool stunned)
    {
        var (world, _, caster, root) = await SetUpAsync(new MonsterSkillRow { ChancePercent = 100, StunSeconds = seconds }, players: 2);
        using var _1 = world;

        Advance(world, caster, 3.0);

        world.Players[0].IsStunned.Should().Be(stunned, "the first victim is the main one");
        world.Players[1].IsStunned.Should().BeFalse("only the main target");
        root.Delete(true);
    }

    [Fact]
    public async Task ASkillHit_CountsAsAHit_ForTheRecoveryOfTheBossAsync()
    {
        var root = Directory.CreateTempSubdirectory("qc-monster-skills-");
        await File.WriteAllTextAsync(Path.Combine(root.FullName, "skilltable.txt"), Table, TestContext.Current.CancellationToken);
        using var files = new PhysicalFileProvider(root.FullName);
        using var world = new TickWorld(mobs: 1, players: 2, data: files, settings: new Dictionary<string, string?> { ["Game:Battle:MonsterRegen"] = "true" });
        await ((SkillManager)world.Get<ISkillManager>()).LoadAsync(TestContext.Current.CancellationToken);
        var boss = (MonsterEntity)world.AnyMonster;
        boss.Random = FixedRandom.Lowest;
        boss.Proto.BattleType = EBattleType.SPECIAL;
        boss.Stop();
        var caster = new MonsterSkillCaster(boss, world.Get<ISkillManager>().GetMonsterSkill(900)!, 27, Always(), Options, null);
        boss.Skills = caster;
        var (a, b) = (world.Players[0], world.Players[1]);
        (a.Player.Id, b.Player.Id) = (1, 2);
        a.Health = b.Health = int.MaxValue;
        CombatTickTests.NextTo(boss, a); // the boss spawns anywhere around the middle: both stand in the radius of the crush
        CombatTickTests.NextTo(boss, b);
        world.Tick(0);
        boss.Damage(a, Pallasite.API.Game.Types.Combat.EDamageType.NORMAL, 500);
        boss.RegenTick(world.NextContext(0));
        for (var i = 0; i < 9; i++) boss.RegenTick(world.NextContext(1000)); // 9 s quiet: one more second and it recovers

        Advance(world, caster, 3.0); // the boss casts and hits (its skill is a hit of its own)
        var health = boss.Health;
        for (var i = 0; i < 9; i++) boss.RegenTick(world.NextContext(1000));

        boss.Health.Should().Be(health, "the skill's hit restarted the count of the quiet time");
        root.Delete(true);
    }

    [Fact]
    public void TheOptionsAndTheirRows_AreCheckedAtTheStart()
    {
        new MonsterSkillsOptions().IsValid.Should().BeTrue();
        new MonsterSkillsOptions { Monsters = { [1] = new MonsterSkillRow() } }.IsValid.Should().BeTrue();
        new MonsterSkillsOptions { FallbackCooldownSeconds = 0.5 }.IsValid.Should().BeFalse();
        new MonsterSkillsOptions { FallbackCooldownSeconds = 601 }.IsValid.Should().BeFalse();
        new MonsterSkillsOptions { FallbackCooldownSeconds = double.NaN }.IsValid.Should().BeFalse();
        new MonsterSkillsOptions { FallbackWarningSeconds = 0.05 }.IsValid.Should().BeFalse();
        new MonsterSkillsOptions { FallbackWarningSeconds = double.PositiveInfinity }.IsValid.Should().BeFalse();
        foreach (var row in new[]
                 {
                     new MonsterSkillRow { Slot = 5 }, new MonsterSkillRow { Slot = -1 }, new MonsterSkillRow { ChancePercent = 101 },
                     new MonsterSkillRow { ChancePercent = -1 }, new MonsterSkillRow { WarningSeconds = 11 },
                     new MonsterSkillRow { WarningSeconds = double.NaN }, new MonsterSkillRow { StunSeconds = 11 },
                     new MonsterSkillRow { CooldownSeconds = 601 }, new MonsterSkillRow { DamagePercent = -1 },
                     new MonsterSkillRow { Hits = [new() { Radius = 0 }] }, new MonsterSkillRow { Hits = [new() { Radius = 100, DelaySeconds = 11 }] },
                     new MonsterSkillRow { Second = new() { Second = new() } }
                 })
        {
            new MonsterSkillsOptions { Monsters = { [1] = row } }.IsValid.Should().BeFalse();
        }
    }

    private static MonsterSkillCaster CasterOf(string cooldownPoly, MonsterSkillRow? row = null, TimeSpan? motionHit = null)
    {
        using var world = new TickWorld(mobs: 1, players: 0);
        var skill = new SkillData { Id = ESkill.UNKNOWN, Number = 900, Name = "Crush", MaxLevel = 1, PointPoly = "-5*k*atk", CooldownPoly = cooldownPoly, SplashRange = 300 };
        return new MonsterSkillCaster((MonsterEntity)world.AnyMonster, skill, 27, row ?? Always(), Options, motionHit);
    }

    [Theory]
    [InlineData("0.2", 1)]
    [InlineData("100000", 600)]
    [InlineData("7", 7)]
    [InlineData("0-3", 4)] // not above 0: the fallback
    [InlineData("1/0", 4)] // infinity: the fallback, not an exception
    [InlineData("", 4)]
    public void TheCooldownOfTheData_StaysBetweenOneSecondAndTenMinutes(string poly, double seconds) =>
        CasterOf(poly).CooldownOf(0).Should().Be(TimeSpan.FromSeconds(seconds));

    [Theory]
    [InlineData(3600, 10)]
    [InlineData(0.0001, 0.1)]
    [InlineData(0.9, 0.9)]
    public void TheWarningOfAMotionFile_StaysBetweenAHundredthAndTenSeconds(double seconds, double expected) =>
        CasterOf("4", motionHit: TimeSpan.FromSeconds(seconds)).HitAfter(0, 0).Should().Be(TimeSpan.FromSeconds(expected));

    [Fact]
    public void TheWarningOfARow_ThatIsNotANumber_TakesTheFallback() =>
        CasterOf("4", new MonsterSkillRow { WarningSeconds = double.NaN }).HitAfter(0, 0).Should().Be(TimeSpan.FromSeconds(0.6));

    [Theory]
    [InlineData("NaN")]
    [InlineData("Infinity")]
    [InlineData("-1")]
    public void ABlowTimeThatIsNotAFiniteTime_IsNoBlowTime(string value) =>
        MotionEvents.FirstBlowSeconds(["Group Event00", "MotionEventType 4", $"StartingTime {value}"]).Should().BeNull();

    [Fact]
    public async Task TheMainVictim_IsTheTargetOfTheBoss_IfItIsInTheRadiusAsync()
    {
        var (world, boss, caster, root) = await SetUpAsync(new MonsterSkillRow { ChancePercent = 100, StunSeconds = 3 });
        using var _1 = world;
        var (a, b) = (world.Players[0], world.Players[1]);
        boss.Target = b; // the second of the list nearby
        Advance(world, caster, 3.0);

        b.IsStunned.Should().BeTrue();
        a.IsStunned.Should().BeFalse();
        root.Delete(true);
    }

    [Fact]
    public async Task TheMainVictim_WithoutATargetInTheRadius_IsTheNearestOneAsync()
    {
        var (world, boss, caster, root) = await SetUpAsync(new MonsterSkillRow { ChancePercent = 100, StunSeconds = 3 });
        using var _1 = world;
        var (a, b) = (world.Players[0], world.Players[1]);
        boss.Target = null;
        a.PositionX = boss.PositionX + 200; // the first of the list is the farther
        b.PositionX = boss.PositionX + 50;
        world.Tick(0);
        Advance(world, caster, 3.0);

        b.IsStunned.Should().BeTrue();
        a.IsStunned.Should().BeFalse();
        root.Delete(true);
    }

    [Fact]
    public async Task TheBlow_PushesEachVictimAwayFromTheBoss_OnlyWithAPushInTheRowAsync()
    {
        var (world, boss, caster, root) = await SetUpAsync(new MonsterSkillRow { ChancePercent = 100, PushUnits = 200 });
        using var _1 = world;
        var (a, b) = (world.Players[0], world.Players[1]);
        (a.PositionX, a.PositionY) = (boss.PositionX + 100, boss.PositionY);
        (b.PositionX, b.PositionY) = (boss.PositionX, boss.PositionY - 100);
        world.Tick(0);

        Advance(world, caster, 3.0);

        (a.PositionX, a.PositionY).Should().Be((boss.PositionX + 300, boss.PositionY));
        (b.PositionX, b.PositionY).Should().Be((boss.PositionX, boss.PositionY - 300));
        root.Delete(true);
    }

    [Fact]
    public async Task ARowWithoutAPush_LeavesTheVictimsWhereTheyAreAsync()
    {
        var (world, boss, caster, root) = await SetUpAsync(Always());
        using var _1 = world;
        var a = world.Players[0];
        (a.PositionX, a.PositionY) = (boss.PositionX + 100, boss.PositionY);
        world.Tick(0);

        Advance(world, caster, 3.0);

        a.PositionX.Should().Be(boss.PositionX + 100);
        root.Delete(true);
    }
}

/// <summary>The blow's time from a motion file (docs/design/monsters/monster-skills.md): the first event of type 4, not the last value of the file</summary>
public class MotionEventsTests
{
    // made-up numbers: an effect, the blow (not the last event), and a later effect that the generic reader of the file would take
    private const string Motion = """
        ScriptType        MotionData
        MotionDuration    1.667
        Group MotionEventData
        {
            EventCount 3
            Group Event00
            {
                MotionEventType    1
                StartingTime       0.100
            }
            Group Event01
            {
                MotionEventType    4
                StartingTime       0.864
            }
            Group Event02
            {
                MotionEventType    1
                StartingTime       1.500
            }
        }
        """;

    [Fact]
    public void TheFirstBlow_IsTheFirstEventOfTypeFour_NotTheLastStartingTime() =>
        MotionEvents.FirstBlowSeconds(Motion.Split('\n')).Should().Be(0.864);

    [Fact]
    public void AMotionWithoutABlow_HasNone() =>
        MotionEvents.FirstBlowSeconds(Motion.Replace("MotionEventType    4", "MotionEventType    1").Split('\n')).Should().BeNull();

    [Theory]
    [InlineData("SPECIAL", 0)]
    [InlineData("special1", 1)]
    [InlineData("SPECIAL2", 2)]
    [InlineData("SPECIAL_ATTACK1", 0)]
    [InlineData("SPECIAL_ATTACK2", 1)]
    [InlineData("RUN", -1)]
    public void TheSlotOfAMotion(string name, int slot) => MotionEvents.SlotOf(name).Should().Be(slot);
}
