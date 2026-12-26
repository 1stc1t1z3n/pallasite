using AwesomeAssertions;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Game.Types.Skills;
using Pallasite.API.Packets;
using Pallasite.Game;
using Pallasite.Game.PacketHandlers.Game;
using Pallasite.Game.PlayerUtils;
using Pallasite.Game.World;
using Pallasite.Game.World.Entities;
using Pallasite.Networking;
using Pallasite.Tests;

namespace Game.Tests;

/// <summary>
/// The bow as the original's fly target and shot: the target first (FlyTargeting), then the arrow (Shoot),
/// with an arrow spent from the worn stack and the original's arrow damage, which falls 5 % a metre past 5 m
/// </summary>
public class BowTests
{
    private const uint BOW = 2000, ARROW = 8000, SWORD = 10;

    [Fact]
    public void Shot_DealsDamage_AndSpendsAnArrow()
    {
        using var world = World();
        var (player, mob) = Archer(world, arrows: 10);
        var health = mob.Health;

        Shoot(world, player, mob);

        mob.Health.Should().BeLessThan(health);
        Arrows(player)!.Count.Should().Be(9);
    }

    /// <summary>A stunned archer shoots nothing and spends no arrow: the client sends no shot while the stun lasts</summary>
    [Fact]
    public void Shot_WhileStunned_DoesNothing()
    {
        using var world = World();
        var (player, mob) = Archer(world, arrows: 10);
        var health = mob.Health;
        player.StartStun(TimeSpan.FromSeconds(5));

        Shoot(world, player, mob);

        mob.Health.Should().Be(health);
        Arrows(player)!.Count.Should().Be(10);
    }

    /// <summary>A bow and arrows in the hands of a form that is not ranged: it does not shoot, and nothing is spent</summary>
    [Fact]
    public void Shot_InAMeleeForm_WithABowInHand_DoesNothing()
    {
        using var world = World();
        var (player, mob) = Archer(world, arrows: 10);
        mob.Proto.Type = EEntityType.MONSTER;
        mob.Proto.BattleType = Pallasite.API.Game.Types.Combat.EBattleType.MELEE;
        player.StaffForm(mob.EntityClass);
        var health = mob.Health;

        Shoot(world, player, mob);

        mob.Health.Should().Be(health);
        Arrows(player)!.Count.Should().Be(10);
    }

    /// <summary>The sword in the hand counts for the target's resistance to swords, but not in a form: the weapon is not his then</summary>
    [Fact]
    public void WeaponResistPoint_IsTheWornSwords_AndNoneInAForm()
    {
        using var world = World();
        var (player, mob) = Archer(world, arrows: 0, weapon: SWORD);
        mob.Proto.Type = EEntityType.MONSTER;

        player.WeaponResistPoint.Should().Be(EPoint.RESIST_SWORD);

        player.StaffForm(mob.EntityClass);
        player.WeaponResistPoint.Should().BeNull();
        player.EndForm();
        player.WeaponResistPoint.Should().Be(EPoint.RESIST_SWORD);
    }

    /// <summary>
    /// The honest blow in a form is the monster's attack motion at the form's attack speed (1.4 s at 130: 1077 ms), whatever is worn: the budget
    /// fills by that, not by a sword's combo
    /// </summary>
    [Fact]
    public void AFormsHonestBlow_IsTheMonstersMotion_NotTheWeaponsCombo()
    {
        using var world = World(paced: true, mobAttack: new Animation(1.4f, 0, 0, 0));
        var (player, mob) = Archer(world, arrows: 0, weapon: SWORD);
        mob.Proto.Type = EEntityType.MONSTER;
        mob.Proto.AttackSpeed = 130;
        var own = player.HonestBlowMs();

        player.StaffForm(mob.EntityClass);

        player.HonestBlowMs().Should().BeApproximately(1400 * 100 / 130.0, 1, "the motion at the form's speed");
        player.HonestBlowMs().Should().BeGreaterThan(own, "not the sword's");
    }

    [Fact]
    public void Shot_TheLastArrow_LeavesTheBody()
    {
        using var world = World();
        var (player, mob) = Archer(world, arrows: 1);

        Shoot(world, player, mob);

        Arrows(player).Should().BeNull();
        Shoot(world, player, mob); // nothing left to shoot
    }

    /// <summary>A stack with a write in flight stays as it is, as for every other use of an item</summary>
    [Fact]
    public void Shot_WithTheArrowsBeingWritten_DoesNothing()
    {
        using var world = World();
        var (player, mob) = Archer(world, arrows: 10);
        var health = mob.Health;
        var arrows = Arrows(player)!;

        player.Bag.Mark(arrows);
        Shoot(world, player, mob);
        mob.Health.Should().Be(health);
        arrows.Count.Should().Be(10);

        player.Bag.Unmark(arrows);
        Shoot(world, player, mob);
        mob.Health.Should().BeLessThan(health);
        arrows.Count.Should().Be(9);
    }

    [Theory]
    [InlineData(EPlayerClassGendered.WARRIOR_MALE, BOW, 10)] // only a ninja, as the original
    [InlineData(EPlayerClassGendered.NINJA_FEMALE, SWORD, 10)] // no bow
    [InlineData(EPlayerClassGendered.NINJA_FEMALE, BOW, 0)] // no arrows
    public void Shot_WithoutTheRightJobBowAndArrows_DoesNothing(EPlayerClassGendered job, uint weapon, byte arrows)
    {
        using var world = World();
        var (player, mob) = Archer(world, arrows, weapon, job);
        var health = mob.Health;

        Shoot(world, player, mob);

        mob.Health.Should().Be(health);
        if (arrows > 0) Arrows(player)!.Count.Should().Be(arrows);
    }

    [Fact]
    public void Shoot_WithoutATarget_OrASkillsShot_DoesNothing()
    {
        using var world = World();
        var (player, mob) = Archer(world, arrows: 10);
        var health = mob.Health;

        Queue(player, new Shoot { Type = 0 }); // no FlyTargeting before
        Queue(player, new FlyTargeting { TargetVid = mob.Vid });
        Queue(player, new Shoot { Type = (byte)ESkill.FIRE_ARROW }); // skill damage is not on the server yet
        Queue(player, new Shoot { Type = 0 }); // the skill's shot used the target up
        world.Tick(0);

        mob.Health.Should().Be(health);
        Arrows(player)!.Count.Should().Be(10);
    }

    /// <summary>The original's arrow damage: 100 % up to 5 m (and 4 m more), then 5 % less a metre; 0 from 25 m</summary>
    [Fact]
    public void ArrowDamage_FallsWithTheDistance_AsTheOriginal()
    {
        using var world = World();
        var (player, mob) = Archer(world, arrows: 10);
        var items = world.Get<IItemManager>();
        var bow = items.GetItem(BOW)!;
        var arrow = items.GetItem(ARROW)!;
        int At(int distance) => player.ArrowDamage(mob, bow, arrow, distance);

        var full = At(0);
        full.Should().BePositive();
        At(599).Should().Be(full, "gap 0");
        At(1500).Should().Be(full * 50 / 100, "gap 10");
        At(2499).Should().Be(full * 5 / 100, "gap 19");
        At(2500).Should().Be(0, "gap 20");
        PlayerEntity.BowReach(0).Should().Be(2499);
        PlayerEntity.BowReach(3).Should().Be(2799, "the bow distance bonus adds a metre each");
    }

    /// <summary>
    /// Past the reach the arrow is refused with nothing spent (the original spent it for no damage); past the reach
    /// by the margin (500) the target is not named at all, so nothing is shot and nothing counts
    /// </summary>
    [Theory]
    [InlineData(1500, true, false)]
    [InlineData(2999, false, false)]
    [InlineData(3000, false, false)]
    public void Shot_PastTheReach_IsRefused(int dx, bool lands, bool closes)
    {
        using var world = World();
        var (player, mob) = Archer(world, arrows: 100);
        player.Random = FixedRandom.Highest;
        mob.PositionX = player.PositionX + dx;
        var health = mob.Health;

        for (var i = 0; i < 10; i++) Shoot(world, player, mob, nextTo: false);

        (mob.Health < health).Should().Be(lands);
        Arrows(player)!.Count.Should().Be((byte)(lands ? 90 : 100));
        world.Connections[0].Closed.Should().Be(closes);
    }

    /// <summary>The pace is the budget of swings: the sixth arrow at once is refused, nothing spent; a second later one lands again</summary>
    [Fact]
    public void Shot_TooSoon_IsRefused()
    {
        using var world = World(paced: true);
        var (player, mob) = Archer(world, arrows: 10);
        var health = mob.Health;

        for (var i = 0; i < 5; i++) Shoot(world, player, mob);
        var afterOne = mob.Health;
        Shoot(world, player, mob);

        afterOne.Should().BeLessThan(health);
        mob.Health.Should().Be(afterOne);
        Arrows(player)!.Count.Should().Be(5);

        world.Tick(1000);
        Shoot(world, player, mob);
        mob.Health.Should().BeLessThan(afterOne);
    }

    /// <summary>The original: the branch that is not the archer's pays 5 SP an arrow, and without them shoots nothing</summary>
    [Theory]
    [InlineData(ESkillGroup.UNKNOWN, 0)]
    [InlineData(ESkillGroup.BRANCH_B, 0)]
    [InlineData(ESkillGroup.BRANCH_A, 5)]
    public void Shot_TheDaggerBranch_Pays5Sp(ESkillGroup group, int cost)
    {
        using var world = World();
        var (player, mob) = Archer(world, arrows: 10);
        player.Player.SkillGroup = group;
        player.Mana = 100;

        Shoot(world, player, mob);
        player.Mana.Should().Be(100 - cost);

        player.Mana = 4;
        var health = mob.Health;
        Shoot(world, player, mob);
        (mob.Health < health).Should().Be(cost == 0);
    }

    /// <summary>The arrow's flight is shown to the players around, not to the shooter (as the original)</summary>
    [Fact]
    public void FlyTargeting_IsShownToTheOthers()
    {
        using var world = World(players: 2);
        var (player, mob) = Archer(world, arrows: 10);
        var other = world.Players[1];
        other.PositionX = player.PositionX;
        other.PositionY = player.PositionY;
        world.Tick(1000); // they see each other
        int shooter = world.Connections[0].Sent, watcher = world.Connections[1].Sent;

        Queue(player, new FlyTargeting { TargetVid = mob.Vid });
        world.Tick(0);

        world.Connections[0].Sent.Should().Be(shooter);
        world.Connections[1].Sent.Should().BeGreaterThan(watcher);
    }

    /// <summary>
    /// Rule 5: an arrow allocates only its packets and the arrows' row: the DamageInfo (32 B) and the arrows' new count
    /// (SetItem, 344 B with its sockets and bonuses), which the connection queues and serializes later, and the
    /// write-behind's op (193 B: the copy of the row and the op's place in the queue, which grows with the op: #181
    /// added the skill row to it, 8 B more; the movement log its reason, another 8). The flight goes to no one here.
    /// </summary>
    [Fact]
    public void AShotAllocatesOnlyItsPackets()
    {
        const int SHOTS = 200;
        using var world = World();
        var (player, mob) = Archer(world, arrows: 250);
        mob.Health = long.MaxValue / 2;
        var pvp = world.Get<PvpManager>();
        var fly = new FlyTargeting { TargetVid = mob.Vid };
        var shoot = new Shoot();
        var connection = world.Connections[0];

        void Shot()
        {
            FlyTargetingHandler.Apply(connection, fly, pvp);
            ShootHandler.Apply(connection, shoot, pvp);
        }

        for (var i = 0; i < 10; i++) Shot(); // JIT, and the monster's damage map

        var arrows = Arrows(player)!;
        var sentBefore = 0;
        var allocated = AllocationProbe.Bytes(() =>
        {
            sentBefore = connection.Sent; // taken again if the count is repeated
            arrows.Count = 250;
            for (var i = 0; i < SHOTS; i++) Shot();
        });

        (connection.Sent - sentBefore).Should().Be(2 * SHOTS, "the shooter gets its DamageInfo and the arrows' count");
        arrows.Count.Should().Be(250 - SHOTS);
        // at most: the write-behind's queue grows in blocks, a few bytes a shot less on some runs
        allocated.Should().BeLessThanOrEqualTo(SHOTS * BYTES_PER_SHOT, $"{allocated / (double)SHOTS:F1} B per shot");
    }

    private const int BYTES_PER_SHOT = 32 + 344 + 201;

    private static TickWorld World(int players = 1, bool paced = false, Animation? mobAttack = null)
    {
        var world = new TickWorld(mobs: 1, players: players, unpacedAttacks: !paced, mobAttack: mobAttack, firstPlayerId: 1000, items: new TickAllocationTests.Protos(
            Weapon(BOW, EWeaponType.BOW, [0, 0, 0, 10, 20, 0]), Weapon(SWORD, EWeaponType.SWORD, [0, 0, 0, 10, 20, 0]),
            Weapon(ARROW, EWeaponType.ARROW, [0, 0, 0, 7, 0, 0])));
        world.GiveRows(); // the items worn below are written for a character that has a row
        return world;
    }

    private static ItemData Weapon(uint vnum, EWeaponType type, int[] values) => new()
    {
        Id = vnum, Size = 1, Type = (byte)EItemType.WEAPON, Subtype = (byte)type,
        WearFlags = (uint)(type == EWeaponType.ARROW ? EWearFlags.ARROW : EWearFlags.WEAPON), Values = values,
    };

    private static (PlayerEntity Player, MonsterEntity Mob) Archer(TickWorld world, byte arrows, uint weapon = BOW,
        EPlayerClassGendered job = EPlayerClassGendered.NINJA_FEMALE)
    {
        var player = world.Players[0];
        player.Player.PlayerClass = job;
        player.Random = FixedRandom.Highest; // no dodge, no critical
        Wear(player, weapon, EquipmentSlot.WEAPON, 1);
        if (arrows > 0) Wear(player, ARROW, EquipmentSlot.ARROW, arrows);
        player.Health = int.MaxValue; // after the points the items recalculate: the monster hits back
        var mob = (MonsterEntity)world.AnyMonster;
        mob.Health = 1_000_000_000;
        mob.Stop();
        CombatTickTests.NextTo(mob, player);
        return (player, mob);
    }

    private static void Wear(PlayerEntity player, uint vnum, EquipmentSlot slot, byte count)
    {
        var bag = (Inventory)player.Inventory;
        var position = (ushort)(bag.Size + (long)slot);
        bag.SetEquipment(new ItemInstance
        {
            Id = Guid.NewGuid(), PlayerId = player.Player.Id, ItemId = vnum, Count = count, Window = WindowType.INVENTORY, Position = position,
        }, position);
    }

    private static ItemInstance? Arrows(PlayerEntity player) =>
        player.Inventory.EquipmentWindow.GetItem(EquipmentSlot.ARROW);

    private static void Queue(PlayerEntity player, IPacketSerializable packet) =>
        player.QueueForTheTick(new PlayerInbox.Item(packet, 0, 0)).Should().BeTrue();

    // ---- the naming of the target is asked what a shot is asked ----

    private static int Shown(TickWorld world, PlayerEntity player, uint vid, bool add = false, List<object>? seen = null)
    {
        var count = seen?.Count ?? 0;
        player.FlyTarget(vid, 0, 0, add, world.Get<PvpManager>());
        return (seen?.Count ?? 0) - count;
    }

    private static (TickWorld World, PlayerEntity Player, MonsterEntity Mob, List<object> Seen) Watched(byte arrows = 10, uint weapon = BOW)
    {
        var world = World(players: 2, paced: true);
        var (player, mob) = Archer(world, arrows, weapon);
        var seen = new List<object>();
        world.Connections[1].Packets = seen;
        world.Players[1].PositionX = player.PositionX;
        world.Players[1].PositionY = player.PositionY;
        world.Tick(1000); // they see each other
        seen.Clear();
        return (world, player, mob, seen);
    }

    [Fact]
    public void TheNaming_OfAnArcherWithABowAndArrows_IsShown()
    {
        var (world, player, mob, seen) = Watched();
        using var _ = world;

        Shown(world, player, mob.Vid, seen: seen).Should().Be(1);
        player.NamedFlyTarget.Should().Be(mob.Vid);
    }

    [Theory]
    [InlineData(SWORD, 10)] // not a bow
    [InlineData(BOW, 0)] // no arrows
    public void TheNaming_WithNoBowOrNoArrows_IsDroppedAndNotShown(uint weapon, byte arrows)
    {
        var (world, player, mob, seen) = Watched(arrows, weapon);
        using var _ = world;

        Shown(world, player, mob.Vid, seen: seen).Should().Be(0);
        player.NamedFlyTarget.Should().Be(0);
        world.Connections[0].Closed.Should().BeFalse("a dropped naming never closes the connection by itself");
    }

    [Fact]
    public void TheNaming_OfATargetFarOffDeadOrNotOnTheMap_IsDropped()
    {
        var (world, player, mob, seen) = Watched();
        using var _ = world;

        Shown(world, player, 0xFFFFFF, seen: seen).Should().Be(0, "nobody of that number on the map");
        mob.PositionX = player.PositionX + BowReach(0) + 600;
        for (var i = 0; i < 3; i++) Shown(world, player, mob.Vid, seen: seen).Should().Be(0, "past the reach with the margin");
        CombatTickTests.NextTo(mob, player);
        mob.Die();
        Shown(world, player, mob.Vid, seen: seen).Should().Be(0, "dead");

        player.NamedFlyTarget.Should().Be(0);
        world.Connections[0].Closed.Should().BeFalse();
    }

    [Fact]
    public void TheNaming_NextToTheEdgeOfTheReach_IsShown()
    {
        var (world, player, mob, seen) = Watched();
        using var _ = world;
        mob.PositionX = player.PositionX + BowReach(0) + 100; // inside the margin

        Shown(world, player, mob.Vid, seen: seen).Should().Be(1);
    }

    private static int BowReach(int bonus) => PlayerEntity.BowReach(bonus);

    [Fact]
    public void TheNaming_WhileStunned_IsDropped()
    {
        var (world, player, mob, seen) = Watched();
        using var _ = world;
        player.AddAffect(PlayerEntity.StunAffect, EApplyType.NONE, 0, 0, 10, 0, evenIfZero: true);

        Shown(world, player, mob.Vid, seen: seen).Should().Be(0);
    }

    /// <summary>A real client names one main target and up to 8 extra ones for each shot: at the honest pace of a bow (one shot in 400 ms) none is ever dropped</summary>
    [Fact]
    public void TheNaming_OfARealClient_AtTheHonestPaceOfABow_IsNeverDropped()
    {
        var (world, player, mob, seen) = Watched();
        using var _ = world;

        var shown = 0;
        for (var shot = 0; shot < 150; shot++)
        {
            shown += Shown(world, player, mob.Vid, seen: seen);
            for (var extra = 0; extra < 8; extra++) shown += Shown(world, player, mob.Vid, add: true, seen: seen);
            world.Tick(400);
        }

        shown.Should().Be(150 * 9);
    }

    /// <summary>Past that, the namings are dropped and the budget fills over time</summary>
    [Fact]
    public void TheNaming_PastTheBudget_IsDropped_AndTheBudgetFillsOverTime()
    {
        var (world, player, mob, seen) = Watched();
        using var _ = world;

        var shown = 0;
        for (var i = 0; i < 100; i++) shown += Shown(world, player, mob.Vid, seen: seen);
        shown.Should().Be(20, "what the budget holds");
        world.Connections[0].Closed.Should().BeFalse();

        world.Tick(1000);
        var later = 0;
        for (var i = 0; i < 100; i++) later += Shown(world, player, mob.Vid, seen: seen);
        later.Should().BeInRange(15, 20, "a second at the honest rate of nine for each blow");
    }

    /// <summary>The names of a shot that is dropped allocate nothing (rule 5)</summary>
    [Fact]
    public void TheNaming_PastTheBudget_AllocatesNothing()
    {
        var (world, player, mob, _) = Watched();
        using var _ = world;
        var pvp = world.Get<PvpManager>();
        for (var i = 0; i < 100; i++) player.FlyTarget(mob.Vid, 0, 0, add: false, pvp);
        world.Connections[1].Packets = null;

        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 1000; i++) player.FlyTarget(mob.Vid, 0, 0, add: false, pvp);

        (GC.GetAllocatedBytesForCurrentThread() - before).Should().BeLessThan(1000);
    }

    /// <summary>The target, then the arrow, as the client sends them; the monster stopped next to the player first</summary>
    private static void Shoot(TickWorld world, PlayerEntity player, MonsterEntity mob, bool nextTo = true)
    {
        mob.Stop();
        if (nextTo) CombatTickTests.NextTo(mob, player);
        Queue(player, new FlyTargeting { TargetVid = mob.Vid });
        Queue(player, new Shoot { Type = 0 });
        world.Tick(0);
    }
}
