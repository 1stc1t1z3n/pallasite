using AwesomeAssertions;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Skills;
using Pallasite.Game.Extensions;
using Pallasite.Game.World.Entities;
using Pallasite.Tests;

namespace Game.Tests;

/// <summary>The form of a polymorph ball: what comes from the monster, what stays his own, and what ends it (docs/design/polymorph.md)</summary>
public class PolymorphFormTests
{
    [Theory]
    [InlineData(1, 21)] // about 20 above at level 1
    [InlineData(35, 45)] // 35 + 20 x 35 / 69
    [InlineData(69, 69)]
    [InlineData(70, 70)] // none from 70
    [InlineData(95, 95)]
    public void TheLimit_FallsWithHisLevel(int level, int allowed) => new PolymorphOptions().MaxMonsterLevel(level).Should().Be(allowed);

    private static (TickWorld World, PlayerEntity Player, MonsterEntity Mob) Fighters()
    {
        var world = new TickWorld(mobs: 1, players: 1, dice: new Random(1), firstPlayerId: 1);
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
