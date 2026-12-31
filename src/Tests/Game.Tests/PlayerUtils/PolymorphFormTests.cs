using AwesomeAssertions;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.Types.Monsters;
using Pallasite.API.Packets;
using Pallasite.Game.Services;
using Pallasite.API.Game.Types.Skills;
using Pallasite.Game.Extensions;
using Pallasite.Game.World.Entities;
using Pallasite.Tests;

namespace Game.Tests;

/// <summary>The form of a polymorph ball: what comes from the monster, what stays his own, and what ends it (docs/design/characters/polymorph.md)</summary>
public class PolymorphFormTests
{
    [Theory]
    [InlineData(1, 21)] // about 20 above at level 1
    [InlineData(35, 45)] // 35 + 20 x 35 / 69
    [InlineData(69, 69)]
    [InlineData(70, 70)] // none from 70
    [InlineData(95, 95)]
    public void TheLimit_FallsWithHisLevel(int level, int allowed) => new PolymorphOptions().MaxMonsterLevel(level).Should().Be(allowed);

    private static (TickWorld World, PlayerEntity Player, MonsterEntity Mob) Fighters(int players = 1)
    {
        var world = new TickWorld(mobs: 1, players: players, dice: new Random(1), firstPlayerId: 1);
        var (player, mob) = (world.Players[0], world.Monsters[0]);
        mob.Proto.Type = EEntityType.MONSTER;
        mob.Proto.Level = 5;
        mob.Proto.MoveSpeed = 160;
        mob.Proto.AttackSpeed = 130;
        mob.Proto.DamageRange[0] = 40;
        mob.Proto.DamageRange[1] = 60;
        world.Tick(10);
        return (world, player, mob);
    }

    [Fact]
    public void TheMonsterGivesTheSpeedsAndTheHit_HeKeepsHisOwnAttackWithThePercentOnTop()
    {
        var (world, player, mob) = Fighters();
        using var _w = world;
        var (move, attack, level) = (player.MovementSpeed, player.AttackSpeed, player.GetPoint(EPoint.LEVEL));

        player.StaffForm(mob.EntityClass).Should().BeNull();

        player.PolymorphVnum.Should().Be(mob.EntityClass);
        (player.MovementSpeed, player.AttackSpeed).Should().Be(((byte)160, (byte)130), "the monster's speeds");
        (player.GetMinDamage(), player.GetMaxDamage(), player.GetBonusDamage()).Should().Be((40, 60, 0), "the monster's damage range; the weapon does not count");
        player.GetPoint(EPoint.ATTACK_BONUS).Should().Be(10, "the base percent of a form with no skill");
        player.GetPoint(EPoint.LEVEL).Should().Be(level, "everything else is his own");

        player.EndForm();
        (player.PolymorphVnum, player.MovementSpeed, player.AttackSpeed, player.GetPoint(EPoint.ATTACK_BONUS)).Should().Be((0u, move, attack, 0u));
    }

    [Fact]
    public void TheSkill_MakesTheFormLongerAndStronger()
    {
        var (world, player, mob) = Fighters();
        using var _w = world;
        var (seconds, _) = (player.FormSeconds, 0);
        seconds.Should().Be(180, "no skill: a short form");

        typeof(Pallasite.Game.Skills.PlayerSkills).GetMethod("AssignDefaultPassiveSkills", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(player.Skills, null);
        player.Skills.SetLevel(ESkill.POLYMORPH, ESkillLevel.NORMAL05);
        player.FormSeconds.Should().Be(180 + 5 * 15);
        player.StaffForm(mob.EntityClass);
        player.GetPoint(EPoint.ATTACK_BONUS).Should().Be(10 + 5);
    }

    [Fact]
    public void ADeath_EndsTheForm()
    {
        var (world, player, mob) = Fighters();
        using var _w = world;
        player.StaffForm(mob.EntityClass);
        player.IsPolymorphed.Should().BeTrue();

        player.Damage(mob, EDamageType.NORMAL, int.MaxValue / 2);

        player.Dead.Should().BeTrue();
        (player.IsPolymorphed, player.PolymorphVnum).Should().Be((false, 0u));
    }

    [Theory]
    [InlineData(EMonsterLevel.PAWN, true)]
    [InlineData(EMonsterLevel.S_KNIGHT, true)]
    [InlineData(EMonsterLevel.BOSS, false)]
    [InlineData(EMonsterLevel.KING, false)]
    public void ABossOrAKing_IsNoForm_WhateverItsLevel(EMonsterLevel rank, bool allowed)
    {
        var (world, player, mob) = Fighters();
        using var _w = world;
        mob.Proto.Rank = (byte)rank;

        player.WhyNotPolymorph(mob.Proto).Should().Be(allowed ? null : Pallasite.Game.Texts.Polymorph.NoBoss);
    }

    [Fact]
    public void ARowWithNoSpeed_TakesTheNormalSpeed_SoNobodyIsFrozen()
    {
        var (world, player, mob) = Fighters();
        using var _w = world;
        var (move, attack) = (player.MovementSpeed, player.AttackSpeed);
        mob.Proto.MoveSpeed = 0;
        mob.Proto.AttackSpeed = 0;

        player.StaffForm(mob.EntityClass);

        (player.MovementSpeed, player.AttackSpeed).Should().Be((move, attack));
    }

    [Fact]
    public void OnAHorse_NoForm()
    {
        var (world, player, mob) = Fighters();
        using var _w = world;
        typeof(PlayerEntity).GetProperty("MountVnum")!.SetValue(player, 20101u);

        player.WhyNotPolymorph(mob.Proto).Should().Be(Pallasite.Game.Texts.Polymorph.NotHere);
    }

    [Fact]
    public void InAForm_NoCallingTheHorse()
    {
        var (world, player, mob) = Fighters();
        using var _w = world;
        player.StaffForm(mob.EntityClass);

        player.CallHorse(out _).Should().Be(Pallasite.Game.Texts.Polymorph.NotNow);
    }

    [Fact]
    public void InAForm_TheHorseCanBeGiven_ButNotRidden()
    {
        var (world, player, mob) = Fighters();
        using var _w = world;
        player.StaffForm(mob.EntityClass);

        player.GiveHorse(25);

        player.Player.HorseLevel.Should().Be(25, "getting the first horse is allowed in a form");
        player.GetOnHorse().Should().Be(Pallasite.Game.Texts.Polymorph.NotNow, "riding is not");
    }

    [Fact]
    public void InAForm_NoMounting()
    {
        var (world, player, mob) = Fighters();
        using var _w = world;
        player.StaffForm(mob.EntityClass);

        player.GetOnHorse().Should().Be(Pallasite.Game.Texts.Polymorph.NotNow);
    }

    [Fact]
    public async Task InAForm_NoPrivateShop_NoRefining_NoSashWindow()
    {
        var (world, player, mob) = Fighters();
        using var _w = world;
        var connection = world.Connections[0];
        player.StaffForm(mob.EntityClass);
        ((FakeConnection)player.Connection).Packets = [];
        var told = () => ((FakeConnection)player.Connection).Packets!.OfType<ChatOutcoming>().Count(c => c.Message == Pallasite.Game.Texts.Polymorph.NotNow.Format(Pallasite.API.Language.Pt) || c.Message == Pallasite.Game.Texts.Polymorph.NotNow.Format(Pallasite.API.Language.En));
        var before = told();

        await new Pallasite.Game.PacketHandlers.Game.MyShopHandler(Microsoft.Extensions.Options.Options.Create(new GameOptions()))
            .ExecuteAsync(new Pallasite.API.GamePacketContext<Pallasite.API.Packets.PrivateShop.MyShopBuild>(new(), connection), TestContext.Current.CancellationToken);
        await new Pallasite.Game.PacketHandlers.Game.RefineRequestHandler()
            .ExecuteAsync(new Pallasite.API.GamePacketContext<Pallasite.API.Packets.Refine.RefineRequest>(new(), connection), TestContext.Current.CancellationToken);
        await new Pallasite.Game.PacketHandlers.Game.SashRequestHandler()
            .ExecuteAsync(new Pallasite.API.GamePacketContext<Pallasite.API.Packets.Sash.SashRequest>(new() { Action = Pallasite.API.Packets.Sash.SashAction.Add }, connection), TestContext.Current.CancellationToken);

        (told() - before).Should().Be(3, "one word for each");
        player.OwnShop.Should().BeNull();
    }

    [Fact]
    public void InAForm_TheGearStaysOn_NothingNewGoesOnAndNothingIsDead()
    {
        var (world, player, mob) = Fighters();
        using var _w = world;
        var bag = (Pallasite.Game.PlayerUtils.Inventory)player.Inventory;
        var position = (ushort)(bag.Size + (long)Pallasite.API.Game.Types.Items.EquipmentSlot.WEAPON);
        var sword = new ItemInstance { Id = Guid.NewGuid(), ItemId = 1, Count = 1, Window = Pallasite.API.Game.Types.Items.WindowType.INVENTORY, Position = position };
        player.CanUnequip(sword).Should().BeTrue("on his own look it comes off");

        player.StaffForm(mob.EntityClass);

        player.CanUnequip(sword).Should().BeFalse("taking off");
        player.IsSpaceAvailable(new ItemInstance { Id = Guid.NewGuid(), ItemId = 1, Count = 1 }, Pallasite.API.Game.Types.Items.WindowType.INVENTORY, (ushort)(bag.Size + 5)).Should().BeFalse("moving into an equipment place");
        player.Damage(mob, EDamageType.NORMAL, int.MaxValue / 2);
        player.WhyNotPolymorph(mob.Proto).Should().Be(Pallasite.Game.Texts.Polymorph.NotHere, "dead: no ball");
    }

    [Fact]
    public void TheMovementCheck_UsesTheFormsRun_AndAStepUnderWayKeepsTheOldSpeedAtEachChange()
    {
        var (world, player, mob) = Fighters();
        using var _w = world;
        var own = player.FootSpeed;

        player.StaffForm(mob.EntityClass);
        var form = player.FootSpeed;

        form.Should().NotBe(own, "the monster's speed 160 against his own 100");
        player.FormStepSpeed.Should().Be(own, "the step under way at the start was his own");
        player.EndForm();
        player.FormStepSpeed.Should().Be(form, "and at the end it was the form's");
    }

    [Fact]
    public void TheHonestBlow_FitsTheFormsAttackSpeed_AFasterMonsterIsNeverRefusedForAHitItsMotionAllows()
    {
        var (world, player, mob) = Fighters();
        using var _w = world;
        var own = player.HonestBlowMs();

        player.StaffForm(mob.EntityClass); // attack speed 130 in the table

        player.HonestBlowMs().Should().BeLessThan(own, "the form's own faster pace fills the budget faster");
    }

    private static (TickWorld World, PlayerEntity Player, MonsterEntity Mob) Shooter(EBattleType battle, int away)
    {
        var (world, player, mob) = Fighters(players: 2);
        mob.Proto.BattleType = battle;
        mob.Proto.AttackRange = 1500;
        player.Random = FixedRandom.Highest; // no dodge, no critical
        player.StaffForm(mob.EntityClass);
        mob.Health = 1_000_000_000;
        mob.Stop();
        mob.PositionX = player.PositionX + away;
        mob.PositionY = player.PositionY;
        return (world, player, mob);
    }

    private static long Shoot(TickWorld world, PlayerEntity player, MonsterEntity mob)
    {
        var before = mob.Health;
        player.FlyTarget(mob.Vid, 0, 0, add: false, world.Get<Pallasite.Game.PvpManager>());
        player.Shoot(0, world.Get<Pallasite.Game.PvpManager>());
        return before - mob.Health;
    }

    [Fact]
    public void ARangedForm_Shoots_WithNoBowAndNoArrows_FromTheMonstersRange_AtTheFormsPace()
    {
        var (world, player, mob) = Shooter(EBattleType.RANGE, away: 1_200);
        using var _w = world;

        Shoot(world, player, mob).Should().BePositive("the plain hit with the form's bonus");
        for (var i = 0; i < 4; i++) Shoot(world, player, mob).Should().BePositive($"shot {i + 2}: the budget's five");
        Shoot(world, player, mob).Should().Be(0, "the sixth at once has no swing left");
    }

    [Fact]
    public void AHitAndAShotByTurns_ArePaidFromTheSameBudget()
    {
        var (world, player, mob) = Shooter(EBattleType.RANGE, away: 200);
        using var _w = world;

        for (var i = 0; i < 5; i++)
        {
            if (i % 2 == 0)
            {
                var before = mob.Health;
                Pallasite.Game.PacketHandlers.Game.AttackHandler.Apply(world.Connections[0], new Pallasite.API.Packets.Attack { Vid = mob.Vid }, Microsoft.Extensions.Logging.Abstractions.NullLogger<Pallasite.Game.PacketHandlers.Game.AttackHandler>.Instance, world.Get<Pallasite.Game.PvpManager>());
                (before - mob.Health).Should().BePositive($"hit {i}");
            }
            else
            {
                Shoot(world, player, mob).Should().BePositive($"shot {i}");
            }
        }

        Shoot(world, player, mob).Should().Be(0, "the sixth, by hit or by shot, has no swing left");
    }

    [Fact]
    public void ARangedForm_DoesNotShootAPlayerWhoIsNotInADuel()
    {
        var (world, player, mob) = Shooter(EBattleType.RANGE, away: 1_000);
        using var _w = world;
        var other = world.Players[1];
        other.PositionX = player.PositionX + 1_000;
        other.PositionY = player.PositionY;
        var before = other.Health;

        player.FlyTarget(other.Vid, 0, 0, add: false, world.Get<Pallasite.Game.PvpManager>());
        player.Shoot(0, world.Get<Pallasite.Game.PvpManager>());

        other.Health.Should().Be(before);
    }

    [Fact]
    public void ARangedForm_ShootsAtExactlyTheRange_AndNotOneStepPast()
    {
        var (world, player, mob) = Shooter(EBattleType.RANGE, away: 1_500);
        using var _w = world;
        Shoot(world, player, mob).Should().BePositive("exactly at the range");

        var (world2, player2, mob2) = Shooter(EBattleType.RANGE, away: 1_501);
        using var _w2 = world2;
        Shoot(world2, player2, mob2).Should().Be(0, "one step past it");
    }

    [Fact]
    public void AFormsShot_AtATargetForgottenWithTheSkillWindow_DoesNothing()
    {
        var (world, player, mob) = Shooter(EBattleType.RANGE, away: 1_000);
        using var _w = world;
        var before = mob.Health;

        player.Shoot(0, world.Get<Pallasite.Game.PvpManager>()); // no FlyTargeting since: nothing is named

        mob.Health.Should().Be(before);
    }

    [Fact]
    public void InAForm_TheWeaponInHandIsNoResistanceOfTheTarget()
    {
        var (world, player, mob) = Fighters();
        using var _w = world;
        player.StaffForm(mob.EntityClass);

        player.WeaponResistPoint.Should().BeNull();
    }

    [Fact]
    public void AFormThatIsNotRanged_DoesNotShoot_EvenAsANinja()
    {
        var (world, player, mob) = Shooter(EBattleType.MELEE, away: 1_200);
        using var _w = world;
        player.Player.PlayerClass = Pallasite.API.Game.Types.Players.EPlayerClassGendered.NINJA_FEMALE;

        Shoot(world, player, mob).Should().Be(0);
    }

    [Fact]
    public void TheBallOfAMonster_HoldsThatMonster_AnyOtherItemDoesNot()
    {
        var mob = new MonsterData { Id = 101, PolymorphItemId = 70104 };
        var ball = new ItemInstance { Id = Guid.NewGuid(), ItemId = 70104, Count = 1 };
        var other = new ItemInstance { Id = Guid.NewGuid(), ItemId = 70105, Count = 1 };

        DropProvider.MarkBall(ball, new ItemData { Id = 70104, Type = (byte)EItemType.POLYMORPH }, mob);
        DropProvider.MarkBall(other, new ItemData { Id = 70105, Type = (byte)EItemType.POLYMORPH }, mob);

        (ball.Sockets[0], other.Sockets[0]).Should().Be((101, 0));
    }

    [Fact]
    public void AtLogin_TheFormIsReadButNotPutOnNorSent_UntilTheGamePhase()
    {
        var (world, player, mob) = Fighters();
        using var _w = world;
        ((FakeConnection)player.Connection).Packets = [];
        var sent = () => ((FakeConnection)player.Connection).Packets!.Count;
        typeof(PlayerEntity).GetField("_loadedAffects", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .SetValue(player, new[] { new Pallasite.Game.Persistence.AffectData(PlayerEntity.PolymorphAffect, 0, (int)mob.EntityClass, 0, 100, 0) });
        var before = sent();

        (player.PolymorphVnum, sent()).Should().Be((0u, before), "loaded, not yet in the game: no form and not a packet");

        player.RestoreAffects();

        player.PolymorphVnum.Should().Be(mob.EntityClass);
    }

    [Fact]
    public void WhoMayBecomeWhat()
    {
        var (world, player, mob) = Fighters();
        using var _w = world;

        player.WhyNotPolymorph(null).Should().Be(Pallasite.Game.Texts.Polymorph.NoMonster, "a ball with no monster");
        player.WhyNotPolymorph(mob.Proto).Should().BeNull();
        mob.Proto.Level = 60;
        player.WhyNotPolymorph(mob.Proto).Should().Be(Pallasite.Game.Texts.Polymorph.TooStrong);
        mob.Proto.Level = 5;
        mob.Proto.Type = EEntityType.NPC;
        player.WhyNotPolymorph(mob.Proto).Should().Be(Pallasite.Game.Texts.Polymorph.NoMonster, "an NPC is no body for a player");
        mob.Proto.Type = EEntityType.MONSTER;

        player.StaffForm(mob.EntityClass);
        player.WhyNotPolymorph(mob.Proto).Should().Be(Pallasite.Game.Texts.Polymorph.AlreadyIn);
    }
}
