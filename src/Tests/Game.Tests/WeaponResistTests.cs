using AwesomeAssertions;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Packets;
using Pallasite.Game.PlayerUtils;
using Pallasite.Game;
using Pallasite.Game.World.Entities;
using Pallasite.Tests;

namespace Game.Tests;

/// <summary>
/// The victim's resistance to the weapon of a normal hit (sword, two-handed, dagger, bell, fan, bow): taken from the hit last, after the
/// defence, the damage floor and the distance of an arrow (a melee skill takes it before its own defence), with no cap; a monster holds no weapon and bare hands have no resistance.
/// </summary>
public class WeaponResistTests
{
    private const uint SWORD = 10, TWO = 11, DAGGER = 12, BELL = 13, FAN = 14, BOW = 15, ARROW = 16;

    private static TickWorld World()
    {
        var world = new TickWorld(mobs: 1, players: 2, unpacedAttacks: true, firstPlayerId: 1000, items: new TickAllocationTests.Protos(
            Weapon(SWORD, EWeaponType.SWORD), Weapon(TWO, EWeaponType.TWO_HANDED), Weapon(DAGGER, EWeaponType.DAGGER),
            Weapon(BELL, EWeaponType.BELL), Weapon(FAN, EWeaponType.FAN), Weapon(BOW, EWeaponType.BOW),
            Weapon(ARROW, EWeaponType.ARROW)));
        world.GiveRows(); // the items worn below are written for a character that has a row
        return world;
    }

    private static ItemData Weapon(uint vnum, EWeaponType type) => new()
    {
        Id = vnum, Size = 1, Type = (byte)EItemType.WEAPON, Subtype = (byte)type,
        WearFlags = (uint)(type == EWeaponType.ARROW ? EWearFlags.ARROW : EWearFlags.WEAPON),
        Values = [0, 0, 0, 400, 400, 0],
    };

    private static void Wear(PlayerEntity player, uint vnum, EquipmentSlot slot)
    {
        var bag = (Inventory)player.Inventory;
        var position = (ushort)(bag.Size + (long)slot);
        bag.SetEquipment(new ItemInstance
        {
            Id = Guid.NewGuid(), PlayerId = player.Player.Id, ItemId = vnum, Count = 50, Window = WindowType.INVENTORY, Position = position,
        }, position);
    }

    /// <summary>What one normal hit takes from the monster, wearing <paramref name="weapon"/> (0: bare hands), against its resistance</summary>
    private static int Hit(uint weapon, EPoint resist, int percent)
    {
        using var world = World();
        var player = world.Players[0];
        player.Random = FixedRandom.Highest;
        if (weapon != 0) Wear(player, weapon, EquipmentSlot.WEAPON);
        if (weapon == BOW) Wear(player, ARROW, EquipmentSlot.ARROW);
        var mob = (MonsterEntity)world.AnyMonster;
        mob.Stop();
        mob.Health = 1_000_000_000;
        mob.Proto.Resists[resist - EPoint.RESIST_SWORD] = (byte)percent;
        CombatTickTests.NextTo(mob, player);
        var before = mob.Health;

        if (weapon == BOW)
        {
            player.QueueForTheTick(new PlayerInbox.Item(new FlyTargeting { TargetVid = mob.Vid }, 0, 0)).Should().BeTrue();
            player.QueueForTheTick(new PlayerInbox.Item(new Shoot { Type = 0 }, 0, 0)).Should().BeTrue();
            world.Tick(0);
        }
        else player.Attack(mob);

        return (int)(before - mob.Health);
    }

    [Theory]
    [InlineData(SWORD, EPoint.RESIST_SWORD)]
    [InlineData(TWO, EPoint.RESIST_TWO_HANDED)]
    [InlineData(DAGGER, EPoint.RESIST_DAGGER)]
    [InlineData(BELL, EPoint.RESIST_BELL)]
    [InlineData(FAN, EPoint.RESIST_FAN)]
    [InlineData(BOW, EPoint.RESIST_BOW)]
    public void TheResistanceOfTheWeaponWorn_CutsTheHit_AndTheOthersDoNot(uint weapon, EPoint own)
    {
        var open = Hit(weapon, own, 0);
        open.Should().BeGreaterThan(50, "a strong weapon, so that the defence of the monster is small against it");

        Hit(weapon, own, 50).Should().BeLessThan(open).And.BeGreaterThan(0);
        foreach (var other in new[]
                     { EPoint.RESIST_SWORD, EPoint.RESIST_TWO_HANDED, EPoint.RESIST_DAGGER, EPoint.RESIST_BELL, EPoint.RESIST_FAN, EPoint.RESIST_BOW })
        {
            if (other != own) Hit(weapon, other, 90).Should().Be(open, $"{other} is not the type of the weapon");
        }
    }

    [Fact]
    public void BareHands_AreNotResisted()
    {
        var open = Hit(0, EPoint.RESIST_SWORD, 0);
        foreach (var point in new[]
                     { EPoint.RESIST_SWORD, EPoint.RESIST_TWO_HANDED, EPoint.RESIST_DAGGER, EPoint.RESIST_BELL, EPoint.RESIST_FAN, EPoint.RESIST_BOW })
        {
            Hit(0, point, 90).Should().Be(open);
        }
    }

    /// <summary>The resistance comes after the defence and the floor: it takes its percent of what is left, not of the attack before the defence</summary>
    [Theory]
    [InlineData(SWORD, EPoint.RESIST_SWORD, 50)]
    [InlineData(SWORD, EPoint.RESIST_SWORD, 20)]
    [InlineData(BOW, EPoint.RESIST_BOW, 50)]
    [InlineData(DAGGER, EPoint.RESIST_DAGGER, 80)]
    public void TheResistance_TakesItsPercentOfWhatTheDefenceLeft(uint weapon, EPoint own, int percent)
    {
        var open = Hit(weapon, own, 0);

        Hit(weapon, own, percent).Should().Be(open * (100 - percent) / 100);
    }

    /// <summary>A hundred takes all of what is left, and more than a hundred (no cap) is the same: never a heal</summary>
    [Theory]
    [InlineData(100)]
    [InlineData(127)]
    public void AHundredOrMore_TakesAll(int percent) =>
        Hit(SWORD, EPoint.RESIST_SWORD, percent).Should().Be(0);

    /// <summary>A monster has no weapon: nothing of the player's weapon resistances applies to what it hits with</summary>
    [Fact]
    public void AMonsterHolds_NoWeapon()
    {
        using var world = World();
        ((MonsterEntity)world.AnyMonster).WeaponResistPoint.Should().BeNull();
    }
}
