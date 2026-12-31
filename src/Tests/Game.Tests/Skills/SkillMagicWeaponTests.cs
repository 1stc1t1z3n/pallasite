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
using Pallasite.Game.PlayerUtils;
using Pallasite.Game.Skills;
using Pallasite.Game.World.Entities;
using Pallasite.Tests;

namespace Game.Tests;

/// <summary>
/// The weapon's magic value (<c>mwep</c>) in the formulas of heals and buffs, not only in damage. Invented skills and weapons:
/// the heal and the buff are worked out as <c>mwep * 2 + 10</c>
/// </summary>
public sealed class SkillMagicWeaponTests : IDisposable
{
    private const uint STAFF = 3000;
    private readonly List<IDisposable> _toDispose = [];

    public void Dispose()
    {
        foreach (var d in _toDispose) d.Dispose();
    }

    private (TickWorld World, PlayerEntity Player) Caster(Random dice)
    {
        var skills = new Dictionary<ESkill, SkillData>
        {
            [ESkill.CURE] = new()
            {
                Id = ESkill.CURE, Number = (int)ESkill.CURE, Type = ESkillCategoryType.SHAMAN_SKILLS, MaxLevel = 1, Flags = ESkillFlags.SELF_ONLY,
                PointOn = "HP", PointPoly = "mwep * 2 + 10", CooldownPoly = "0"
            },
            [ESkill.SWIFTNESS] = new()
            {
                Id = ESkill.SWIFTNESS, Number = (int)ESkill.SWIFTNESS, Type = ESkillCategoryType.SHAMAN_SKILLS, MaxLevel = 1, Flags = ESkillFlags.SELF_ONLY,
                PointOn = "MOV_SPEED", PointOnType = EApplyType.MOV_SPEED, PointPoly = "mwep * 2 + 10", DurationPoly = "60", CooldownPoly = "0"
            },
        };
        var staff = new ItemData
        {
            Id = STAFF, Size = 1, Type = (byte)EItemType.WEAPON, Subtype = (byte)EWeaponType.BELL, WearFlags = (uint)EWearFlags.WEAPON,
            Values = [0, 10, 20, 0, 0, 3] // the magic value 10 to 20, plus 3 of the refine
        };
        var world = new TickWorld(mobs: 0, players: 1, unpacedAttacks: true, items: new TickAllocationTests.Protos(staff), firstPlayerId: 1, dice: dice,
            configure: services =>
            {
                var manager = Substitute.For<ISkillManager, ILoadable>();
                manager.GetSkill(Arg.Any<ESkill>()).Returns(call => skills.GetValueOrDefault(call.Arg<ESkill>()));
                services.Replace(ServiceDescriptor.Singleton(manager));
            });
        _toDispose.Add(world);
        var player = world.Players[0];
        player.Player.PlayerClass = EPlayerClassGendered.SHAMAN_MALE;
        player.AddAffect(300, EApplyType.MAX_HP, 100_000, 0, 0, 0);
        player.SetPoint(EPoint.LEVEL, 30);
        player.Skills.SetSkillGroup(ESkillGroup.BRANCH_B);
        foreach (var skill in skills.Keys) player.Skills.SetLevel(skill, ESkillLevel.NORMAL17);
        return (world, player);
    }

    private static void WearStaff(PlayerEntity player)
    {
        var bag = (Inventory)player.Inventory;
        var position = (ushort)(bag.Size + (long)EquipmentSlot.WEAPON);
        bag.SetEquipment(new ItemInstance { Id = Guid.NewGuid(), PlayerId = player.Player.Id, ItemId = STAFF, Count = 1, Window = WindowType.INVENTORY, Position = position }, position);
    }

    private static long Healed(PlayerEntity player)
    {
        player.Health = 1000;
        player.Skills.UseActiveSkill(ESkill.CURE).Should().BeTrue();
        return player.Health - 1000;
    }

    private static int SpeedGiven(PlayerEntity player)
    {
        player.RemoveAffects((uint)ESkill.SWIFTNESS);
        var before = player.GetBonus(EApplyType.MOV_SPEED);
        player.Skills.UseActiveSkill(ESkill.SWIFTNESS).Should().BeTrue();
        return player.GetBonus(EApplyType.MOV_SPEED) - before;
    }

    [Fact]
    public void AHeal_GrowsWithTheWeaponsMagic_AndWithOnePutOnInBetween()
    {
        var (world, player) = Caster(FixedRandom.Highest);
        _ = world;

        Healed(player).Should().Be(10, "no weapon: mwep is 0");
        WearStaff(player);
        Healed(player).Should().Be(2 * (20 + 3) + 10, "the magic value of the staff (the top of its range, plus the refine bonus)");
    }

    [Fact]
    public void ABuff_GrowsWithTheWeaponsMagic_AndWithOnePutOnInBetween()
    {
        var (world, player) = Caster(FixedRandom.Highest);
        _ = world;

        SpeedGiven(player).Should().Be(10, "no weapon: mwep is 0");
        WearStaff(player);
        SpeedGiven(player).Should().Be(2 * (20 + 3) + 10);
    }

    [Fact]
    public void TheMagicValue_IsARollBetweenItsTwoValues()
    {
        var (world, player) = Caster(FixedRandom.Lowest);
        _ = world;
        WearStaff(player);

        Healed(player).Should().Be(2 * (10 + 3) + 10, "the bottom of the range");
    }
}
