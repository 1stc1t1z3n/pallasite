using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NSubstitute;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Game.Types.Skills;
using Pallasite.Game;
using Pallasite.Game.PlayerUtils;
using Pallasite.Game.Skills;
using Pallasite.Game.World.Entities;
using Pallasite.Tests;

namespace Game.Tests;

/// <summary>
/// The client names the target of a flying skill the same way for every class: FlyTargeting, then the use of the skill, then Shoot with the skill's number. A naming is
/// dropped when it is not one the player could shoot, so every skill that is shot (not just the archer's) must have its name taken, or the shot hits nobody.
/// </summary>
public sealed class ThrownSkillNamingTests : IDisposable
{
    private const uint BOW = 2000, ARROW = 8000;

    private readonly Dictionary<ESkill, SkillData> _table = new();
    private readonly List<IDisposable> _toDispose = [];

    public void Dispose()
    {
        foreach (var d in _toDispose) d.Dispose();
    }

    /// <summary>The class and the branch that own each shot skill</summary>
    private static (EPlayerClassGendered Job, ESkillGroup Branch) Owner(ESkill skill) => skill switch
    {
        ESkill.REPETITIVE_SHOT or ESkill.ARROW_SHOWER or ESkill.FIRE_ARROW or ESkill.POISON_ARROW => (EPlayerClassGendered.NINJA_FEMALE, ESkillGroup.BRANCH_B),
        ESkill.POISONOUS_CLOUD => (EPlayerClassGendered.NINJA_FEMALE, ESkillGroup.BRANCH_A),
        ESkill.SWORD_STRIKE => (EPlayerClassGendered.WARRIOR_MALE, ESkillGroup.BRANCH_B),
        ESkill.DISPEL => (EPlayerClassGendered.SURA_MALE, ESkillGroup.BRANCH_A),
        ESkill.DARK_STRIKE or ESkill.SPIRIT_STRIKE or ESkill.DARK_ORB => (EPlayerClassGendered.SURA_MALE, ESkillGroup.BRANCH_B),
        ESkill.FLYING_TALISMAN => (EPlayerClassGendered.SHAMAN_FEMALE, ESkillGroup.BRANCH_A),
        ESkill.LIGHTNING_THROW or ESkill.LIGHTNING_CLAW => (EPlayerClassGendered.SHAMAN_FEMALE, ESkillGroup.BRANCH_B),
        _ => throw new ArgumentOutOfRangeException(nameof(skill), skill, "a shot skill of a class this test does not know: add it"),
    };

    public static TheoryData<ESkill> ShotSkills()
    {
        var data = new TheoryData<ESkill>();
        // the horse's skill is used from the saddle: it has its own path (the horse tests)
        foreach (var skill in Enum.GetValues<ESkill>())
        {
            if (PlayerSkills.IsShotSkill(skill) && skill != ESkill.HORSE_WILD_ATTACK_RANGE) data.Add(skill);
        }

        return data;
    }

    private TickWorld World(bool paced = false)
    {
        foreach (var skill in Enum.GetValues<ESkill>().Where(PlayerSkills.IsShotSkill))
        {
            _table[skill] = new SkillData
            {
                Id = skill, Number = (int)skill, Type = ESkillCategoryType.NINJA_SKILLS, MaxLevel = 1, Flags = ESkillFlags.ATTACK, PointOn = "HP", PointPoly = "-50",
                MaxHit = 3, TargetRange = skill == ESkill.DISPEL ? 0 : 2000, SkillType = ESkillType.RANGE,
            };
        }

        var world = new TickWorld(mobs: 1, players: 2, unpacedAttacks: !paced, items: new TickAllocationTests.Protos(
                Weapon(BOW, EWeaponType.BOW), Weapon(ARROW, EWeaponType.ARROW)),
            firstPlayerId: 1, configure: services =>
            {
                var manager = Substitute.For<ISkillManager, ILoadable>();
                manager.GetSkill(Arg.Any<ESkill>()).Returns(call => _table.GetValueOrDefault(call.Arg<ESkill>()));
                services.Replace(ServiceDescriptor.Singleton(manager));
            });
        _toDispose.Add(world);
        return world;
    }

    private static ItemData Weapon(uint vnum, EWeaponType type) => new()
    {
        Id = vnum, Size = 1, Type = (byte)EItemType.WEAPON, Subtype = (byte)type,
        WearFlags = (uint)(type == EWeaponType.ARROW ? EWearFlags.ARROW : EWearFlags.WEAPON), Values = [0, 0, 0, 10, 20, 0],
    };

    private static void Wear(PlayerEntity player, uint vnum, EquipmentSlot slot, byte count)
    {
        var bag = (Inventory)player.Inventory;
        var position = (ushort)(bag.Size + (long)slot);
        bag.SetEquipment(new ItemInstance { Id = Guid.NewGuid(), PlayerId = player.Player.Id, ItemId = vnum, Count = count, Window = WindowType.INVENTORY, Position = position }, position);
    }

    /// <summary>The player of the class that owns the skill, knowing it and nothing else, with the bow for the archer's</summary>
    private static PlayerEntity Caster(TickWorld world, ESkill skill)
    {
        var (job, branch) = Owner(skill);
        var player = world.Players[0];
        player.Player.PlayerClass = job;
        player.Random = FixedRandom.Highest;
        if (PlayerSkills.UsesArrow(skill))
        {
            Wear(player, BOW, EquipmentSlot.WEAPON, 1);
            Wear(player, ARROW, EquipmentSlot.ARROW, 200);
        }

        player.Health = int.MaxValue;
        player.Mana = 100000;
        player.SetPoint(EPoint.LEVEL, 30);
        player.Skills.SetSkillGroup(branch);
        player.Skills.SetLevel(skill, ESkillLevel.NORMAL17);
        return player;
    }

    private static MonsterEntity Mob(TickWorld world, PlayerEntity near, int dx = 600)
    {
        var mob = (MonsterEntity)world.AnyMonster;
        mob.Health = 1_000_000_000;
        mob.Stop();
        mob.PositionX = near.PositionX + dx;
        mob.PositionY = near.PositionY;
        return mob;
    }

    /// <summary>The client's order: the name, the use, the shot</summary>
    [Theory]
    [MemberData(nameof(ShotSkills))]
    public void EveryShotSkill_NamedUsedAndShot_HitsTheTarget(ESkill skill)
    {
        var world = World();
        var player = Caster(world, skill);
        var mob = Mob(world, player);
        var pvp = world.Get<PvpManager>();
        var before = mob.Health;

        player.FlyTarget(mob.Vid, mob.PositionX, mob.PositionY, add: false, pvp);
        player.NamedFlyTarget.Should().Be(mob.Vid, "the naming of a skill that is shot is taken whoever the class");
        player.Skills.UseActiveSkill(skill, mob).Should().BeTrue();
        player.Shoot((byte)skill, pvp);

        mob.Health.Should().BeLessThan(before, $"{skill} hits what the client named");
    }

    /// <summary>A class with no thrown skill still cannot name: a sword in the hand and no skill to throw</summary>
    [Fact]
    public void ANamingByAPlayerWhoKnowsNoThrownSkill_IsStillDropped()
    {
        var world = World();
        var player = world.Players[0];
        player.Player.PlayerClass = EPlayerClassGendered.SURA_MALE;
        player.Skills.SetSkillGroup(ESkillGroup.BRANCH_A);
        var mob = Mob(world, player);

        player.FlyTarget(mob.Vid, 0, 0, add: false, world.Get<PvpManager>());

        player.NamedFlyTarget.Should().Be(0);
    }

    /// <summary>The widest skill he knows is the bound: past it (and the margin) the name is dropped; a skill of no range reaches as far as the view</summary>
    [Fact]
    public void TheReachOfTheNaming_IsTheWidestThrownSkillHeKnows()
    {
        var world = World();
        var player = Caster(world, ESkill.DARK_STRIKE); // range 2000
        var mob = Mob(world, player, dx: 2049 + 600);
        var pvp = world.Get<PvpManager>();

        player.FlyTarget(mob.Vid, 0, 0, add: false, pvp);
        player.NamedFlyTarget.Should().Be(0, "past the range of the skill and the margin of the checks");
        mob.PositionX = player.PositionX + 2049;
        player.FlyTarget(mob.Vid, 0, 0, add: false, pvp);
        player.NamedFlyTarget.Should().Be(mob.Vid);

        var dispeller = Caster(world, ESkill.DISPEL); // range 0: the view
        dispeller.ClearFlyTargets();
        mob.PositionX = dispeller.PositionX + 9000;
        dispeller.FlyTarget(mob.Vid, 0, 0, add: false, pvp);
        dispeller.NamedFlyTarget.Should().Be(mob.Vid, "inside the view");
    }

    /// <summary>
    /// One naming for each cast, at the highest attack speed (170): the budget gives 9 for each honest blow, so a real client's casts are never dropped,
    /// and the shower of namings of a hacked one is
    /// </summary>
    [Theory]
    [InlineData(ESkill.DARK_STRIKE)]
    [InlineData(ESkill.LIGHTNING_THROW)]
    public void TheNamingBudget_HoldsForThrownCasts_AtTheHighestSpeed(ESkill skill)
    {
        var world = World(paced: true);
        var player = Caster(world, skill);
        player.AddAffect(9100, EApplyType.ATTACK_SPEED, 200, 0, 3600, 0); // as fast as it counts: 170
        player.AttackSpeed.Should().Be(170);
        var mob = Mob(world, player);
        var pvp = world.Get<PvpManager>();

        var named = 0;
        for (var cast = 0; cast < 200; cast++)
        {
            player.ClearFlyTargets();
            player.FlyTarget(mob.Vid, 0, 0, add: false, pvp);
            if (player.NamedFlyTarget == mob.Vid) named++;
            world.Tick(250); // the honest blow at 170 is about 235 ms: slower than that is never dropped
        }

        named.Should().Be(200, "an honest client at the highest speed loses no naming");

        var burst = 0;
        for (var i = 0; i < 100; i++)
        {
            player.ClearFlyTargets();
            player.FlyTarget(mob.Vid, 0, 0, add: false, pvp);
            if (player.NamedFlyTarget == mob.Vid) burst++;
        }

        burst.Should().BeLessThan(30, "a hundred namings with no time between them are cut to what the budget holds");
    }
}
