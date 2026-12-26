using AwesomeAssertions;
using Microsoft.Extensions.FileProviders;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Game.Types.Skills;
using Pallasite.API.Packets;
using Pallasite.Game;
using Pallasite.Game.PacketHandlers.Game;
using Pallasite.Game.PlayerUtils;
using Pallasite.Game.World.Entities;
using Pallasite.Tests;

namespace Game.Tests;

/// <summary>
/// The pace of a player's normal hits is the budget of swings (<see cref="HitBudgetTests"/>); here, what that makes of the hits that come with no move to open a swing,
/// of the abuse score that closes the connection, and of the saddle. The motions are made up for these tests (<see cref="SyntheticMotions"/>).
/// </summary>
public class AttackSpeedTests(AttackSpeedTests.SyntheticMotions motions) : IClassFixture<AttackSpeedTests.SyntheticMotions>
{
    private const uint SWORD = 10, DAGGER = 1000, BOW = 2000, TWO_HANDED = 3000, BELL = 5000, FAN = 7000,
        ARROW = 8000, SPEAR = 8500;

    /// <summary>
    /// A burst: the hits of a line that stalled arrive at once, all on one target. Each opens a swing of its own and pays, so a full budget of five lands
    /// and the rest are dropped; one such burst every 10 s, for 5 minutes, never closes the connection (the counter loses more in those 10 s than a burst adds)
    /// </summary>
    [Fact]
    public void LagBursts_Every10Seconds_NeverClose()
    {
        using var world = World();
        var (player, mob) = Fighters(world, EPlayerClassGendered.WARRIOR_MALE, SWORD);
        player.AttackSpeed = 170;

        for (var burst = 0; burst < 30; burst++) Burst(world, player, mob, 10_000);

        world.Connections[0].Closed.Should().BeFalse();
    }

    /// <summary>Of ten hits at once on one target, five land (the budget: each opens a swing of its own) and five are dropped (each tries a swing and finds none)</summary>
    [Fact]
    public void TenHitsAtOnce_FiveLand()
    {
        using var world = World();
        var (player, mob) = Fighters(world, EPlayerClassGendered.WARRIOR_MALE, SWORD);
        player.Random = FixedRandom.Lowest; // the same damage on every hit
        var one = mob.Health;
        Lands(world, player, mob, 0).Should().BeTrue();
        one -= mob.Health;
        player.FillHitBudget();
        player.HitBudgetDryInLastMinute.Should().Be(0);
        var health = mob.Health;
        var attack = new Attack { Vid = mob.Vid };
        for (var i = 0; i < 10; i++) player.QueueForTheTick(new PlayerInbox.Item(attack, 0, 0)).Should().BeTrue();

        world.Tick(0);

        (health - mob.Health).Should().Be(5 * one);
        player.HitBudgetDryInLastMinute.Should().Be(5, "each of the five tried a swing and found none");
    }

    /// <summary>
    /// Hits dropped for want of a swing count on the movement's abuse counter: Game:Battle:FastAttacksToKick (50)
    /// of them close the connection
    /// </summary>
    [Fact]
    public void FiftyHitsWithNoSwingLeft_CloseTheConnection()
    {
        using var world = World();
        var (player, mob) = Fighters(world, EPlayerClassGendered.WARRIOR_MALE, SWORD);
        for (var i = 0; i < 5; i++) Lands(world, player, mob, 0).Should().BeTrue($"hit {i}: the budget's five");

        for (var i = 0; i < 49; i++) Lands(world, player, mob, 0).Should().BeFalse();
        world.Connections[0].Closed.Should().BeFalse("49 of 50");

        Lands(world, player, mob, 0);
        world.Connections[0].Closed.Should().BeTrue();
    }

    /// <summary>
    /// Game:Battle:FastAttacksToKick = 0, as the original's European locales: the hits are still refused, but never
    /// close the connection (only a warning in the log)
    /// </summary>
    [Fact]
    public void KickOff_HitsWithNoSwingLeftAreDroppedButNeverClose()
    {
        using var world = World(settings: new Dictionary<string, string?> { ["Game:Battle:FastAttacksToKick"] = "0" });
        var (player, mob) = Fighters(world, EPlayerClassGendered.WARRIOR_MALE, SWORD);
        for (var i = 0; i < 5; i++) Lands(world, player, mob, 0).Should().BeTrue();

        for (var i = 0; i < 200; i++) Lands(world, player, mob, 0).Should().BeFalse();

        world.Connections[0].Closed.Should().BeFalse();
    }

    /// <summary>A skill's hits (one packet per splash victim) are not checked against the normal hit's pace</summary>
    [Fact]
    public void SkillHits_NotPaced()
    {
        using var world = World();
        var (player, mob) = Fighters(world, EPlayerClassGendered.WARRIOR_MALE, SWORD);
        var skill = new Attack { Vid = mob.Vid, SkillMotion = ESkill.THREE_WAY_CUT };

        for (var i = 0; i < 60; i++)
        {
            player.QueueForTheTick(new PlayerInbox.Item(skill, 0, 0)).Should().BeTrue();
            world.Tick(0);
        }

        world.Connections[0].Closed.Should().BeFalse();
    }

    /// <summary>Rule 5: dropping a hit with no swing left allocates nothing</summary>
    [Fact]
    public void HitsWithNoSwingLeft_AllocateNothing()
    {
        using var world = World(settings: new Dictionary<string, string?> { ["Game:Battle:FastAttacksToKick"] = "100000" }); // far: a count may be taken more than once
        var (player, mob) = Fighters(world, EPlayerClassGendered.WARRIOR_MALE, SWORD);
        var handlers = world.Get<TickPacketHandlers>();
        var attack = new Attack { Vid = mob.Vid };
        var pending = world.Get<SimulationThread>().Pending;
        Lands(world, player, mob, 0).Should().BeTrue();
        Still(mob, player);

        long Round() => AllocationProbe.Bytes(() =>
        {
                for (var i = 0; i < 4; i++) player.QueueForTheTick(new PlayerInbox.Item(attack, 0, 0));
                while (pending.TryDequeue(out _))
                {
                }

                player.DrainInbox(handlers);
        });

        Round(); // JIT
        Round().Should().Be(0, "the budget runs dry too: nothing is allocated");
        world.Connections[0].Closed.Should().BeFalse();
    }

    private TickWorld World(int mobs = 1, IReadOnlyDictionary<string, string?>? settings = null) =>
        World(mobs, motions.Files, settings);

    /// <summary>A world with <paramref name="data"/> as the game data, the combo speeds loaded from it</summary>
    private static TickWorld World(int mobs, IFileProvider? data, IReadOnlyDictionary<string, string?>? settings = null)
    {
        var world = new TickWorld(mobs: mobs, players: 1, settings: settings, data: data, items: Items(), firstPlayerId: 1000);
        world.GiveRows();
#pragma warning disable VSTHRD002 // a test's setup, before any tick: no context to deadlock on
        world.Get<ComboSpeeds>().LoadAsync(TestContext.Current.CancellationToken).GetAwaiter().GetResult();
#pragma warning restore VSTHRD002
        return world;
    }

    private static TickAllocationTests.Protos Items() => new(
        Weapon(SWORD, EWeaponType.SWORD), Weapon(DAGGER, EWeaponType.DAGGER), Weapon(BOW, EWeaponType.BOW),
        Weapon(TWO_HANDED, EWeaponType.TWO_HANDED), Weapon(BELL, EWeaponType.BELL), Weapon(FAN, EWeaponType.FAN),
        Weapon(ARROW, EWeaponType.ARROW), Weapon(SPEAR, EWeaponType.MOUNT_SPEAR));

    private static ItemData Weapon(uint vnum, EWeaponType type) => new()
    {
        Id = vnum, Size = 1, Type = (byte)EItemType.WEAPON, Subtype = (byte)type,
        WearFlags = (uint)EWearFlags.WEAPON, Values = [0, 0, 0, 10, 20, 0],
    };

    private static ItemInstance Wear(PlayerEntity player, uint vnum)
    {
        var bag = (Inventory)player.Inventory;
        var position = (ushort)(bag.Size + (long)EquipmentSlot.WEAPON);
        var item = new ItemInstance
        {
            Id = Guid.NewGuid(), PlayerId = player.Player.Id, ItemId = vnum, Count = 1, Window = WindowType.INVENTORY, Position = position,
        };
        bag.SetEquipment(item, position);
        player.Inventory.EquipmentWindow.Weapon.Should().BeSameAs(item);
        player.Health = int.MaxValue; // after the points the item recalculates: the monster hits back
        return item;
    }

    private static (PlayerEntity Player, MonsterEntity Mob) Fighters(TickWorld world, EPlayerClassGendered race,
        uint weapon)
    {
        var player = world.Players[0];
        player.Player.PlayerClass = race;
        Wear(player, weapon);
        var mob = world.Monsters[0];
        NextTo(mob, player);
        return (player, mob);
    }

    private static void NextTo(MonsterEntity mob, PlayerEntity player)
    {
        mob.Health = 1_000_000_000;
        Still(mob, player);
    }

    /// <summary>The monster stopped next to the player: hit, it walks on its own between the ticks</summary>
    private static void Still(MonsterEntity mob, PlayerEntity player)
    {
        mob.Stop();
        CombatTickTests.NextTo(mob, player);
    }

    /// <summary>
    /// <paramref name="gapMs"/> of lag, then 10 hits at once in the same tick: the first lands
    /// </summary>
    private static void Burst(TickWorld world, PlayerEntity player, MonsterEntity mob, double gapMs)
    {
        Still(mob, player);
        var health = mob.Health;
        var attack = new Attack { Vid = mob.Vid };
        for (var i = 0; i < 10; i++) player.QueueForTheTick(new PlayerInbox.Item(attack, 0, 0)).Should().BeTrue();
        world.Tick(gapMs);
        mob.Health.Should().BeLessThan(health, "the first of the burst");
    }

    /// <summary>
    /// The hit comes <paramref name="gapMs"/> after the last one, on the monster put back next to the player; true
    /// if it did damage
    /// </summary>
    private static bool Lands(TickWorld world, PlayerEntity player, MonsterEntity mob, double gapMs)
    {
        Still(mob, player);
        var health = mob.Health;
        player.QueueForTheTick(new PlayerInbox.Item(new Attack { Vid = mob.Vid }, 0, 0)).Should().BeTrue();
        world.Tick(gapMs);
        return mob.Health < health;
    }

    /// <summary>
    /// Combo motions made up for these tests (not the game's), in a temporary folder: warrior sword 0.7 (699), 0 and
    /// none; warrior bow 0.9; ninja (female) dagger 0.5 and 0.45, sword 0.8; shaman (female) bell 0.55; pc2 warrior
    /// sword only its combo_04, 0.3
    /// </summary>
    public sealed class SyntheticMotions : IDisposable
    {
        private readonly string _root = Directory.CreateTempSubdirectory("qc-motions-").FullName;

        public SyntheticMotions()
        {
            Motion("pc/warrior/onehand_sword/combo_01.msa", "0.700000");
            Motion("pc/warrior/onehand_sword/combo_02.msa", "0.000000");
            Motion("pc/warrior/onehand_sword/combo_03.msa", null);
            Motion("pc/warrior/bow/attack.msa", "0.9");
            Motion("pc/warrior/horse_onehand_sword/combo_01.msa", "0.4"); // in the saddle: 399
            Motion("pc/assassin/dualhand_sword/combo_01.msa", "0.5");
            Motion("pc/assassin/dualhand_sword/combo_02.msa", "0.45");
            Motion("pc/assassin/onehand_sword/combo_01.msa", "0.8");
            Motion("pc/shaman/bell/combo_01.msa", "0.55");
            Motion("pc2/warrior/onehand_sword/combo_04.msa", "0.3");
            Files = new PhysicalFileProvider(_root);
        }

        public PhysicalFileProvider Files { get; }

        private void Motion(string path, string? directInputTime)
        {
            var file = Path.Combine(_root, path);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            var combo = directInputTime is null
                ? ""
                : "Group ComboInputData\n{\n    PreInputTime 0.1\n    DirectInputTime " + directInputTime + "\n}\n";
            File.WriteAllText(file, "ScriptType MotionData\nMotionDuration 1.0\n" + combo);
        }

        public void Dispose()
        {
            Files.Dispose();
            Directory.Delete(_root, recursive: true);
        }
    }

    /// <summary>The fight in the saddle (horse piece 5): level 10 cannot hit, level 11 can, at the pace of the riding motion</summary>
    [Fact]
    public void InTheSaddle_Level10CannotHit_Level11Hits()
    {
        using var world = World();
        var (player, mob) = Fighters(world, EPlayerClassGendered.WARRIOR_MALE, SWORD);
        player.GiveHorse(10);
        player.GetOnHorse(anywhere: true).Should().BeNull();
        Lands(world, player, mob, 1000).Should().BeFalse("a beginner's horse");

        player.GetOffHorse();
        player.GiveHorse(11);
        world.Tick(3000); // the two seconds between getting on and off
        player.GetOnHorse(anywhere: true).Should().BeNull();
        Lands(world, player, mob, 1000).Should().BeTrue("a war horse");
    }

    /// <summary>The honest blow in the saddle is the riding motions' (the first three blows), with the attack speed alone: no bonus for the saddle; with no riding motion, the foot one</summary>
    [Theory]
    [InlineData(SWORD, 400)] // the made-up riding motion: 0.4, at speed 100
    [InlineData(BOW, 899)] // the bow has none: its foot motion, 0.9
    public void InTheSaddle_TheHonestBlowIsTheRidingMotions(uint weapon, int expected)
    {
        using var world = World();
        var (player, _) = Fighters(world, EPlayerClassGendered.WARRIOR_MALE, weapon);
        player.AttackSpeed = 100;
        player.GiveHorse(15);
        player.GetOnHorse(anywhere: true).Should().BeNull();

        player.HonestBlowMs().Should().BeApproximately(expected, 1);
    }

    /// <summary>The reach is checked in the saddle as on foot</summary>
    [Fact]
    public void InTheSaddle_TheReachIsChecked()
    {
        using var world = World();
        var (player, mob) = Fighters(world, EPlayerClassGendered.WARRIOR_MALE, SWORD);
        player.AttackSpeed = 100;
        player.GiveHorse(15);
        player.GetOnHorse(anywhere: true).Should().BeNull();

        Lands(world, player, mob, 0).Should().BeTrue();
        player.AcceptAttackTarget(mob).Should().BeTrue();
        mob.Stop();
        mob.PositionX += 400;
        player.AcceptAttackTarget(mob).Should().BeFalse("out of reach, as on foot");
    }

    /// <summary>The attack in the saddle is the table of AttackGradeTests with the horse's STR where it is above his own; the VIT is the defence, not the life</summary>
    [Fact]
    public void InTheSaddle_TheAttackIsTheTable_AndTheVitIsTheDefence()
    {
        using var world = World();
        var player = world.Players[0];
        player.Player.PlayerClass = EPlayerClassGendered.WARRIOR_MALE;
        player.GiveHorse(30);
        var maxHp = player.GetPoint(Pallasite.API.Game.Types.Entities.EPoint.MAX_HP);

        player.GetOnHorse(anywhere: true).Should().BeNull();

        var str = Math.Max(player.Player.St, 63u);
        player.GetPoint(Pallasite.API.Game.Types.Entities.EPoint.ST).Should().Be(str);
        player.GetPoint(Pallasite.API.Game.Types.Entities.EPoint.ATTACK_GRADE).Should().Be(
            PlayerEntity.AttackGrade(player.Player.Level, str, str, 0, mounted: true, 30));
        player.GetPoint(Pallasite.API.Game.Types.Entities.EPoint.MAX_HP).Should().Be(maxHp);
        var mounted = player.GetPoint(Pallasite.API.Game.Types.Entities.EPoint.DEFENCE);

        player.GetOffHorse();
        player.GetPoint(Pallasite.API.Game.Types.Entities.EPoint.DEFENCE).Should().BeLessThan(mounted);
    }

    /// <summary>The horse's strength is a floor for the body (the larger of his own and the horse's), and what he wears and eats comes on top of either</summary>
    [Theory]
    [InlineData(0, 50u)] // on foot: 40 + 10
    [InlineData(1, 50u)] // a horse of 26: below his own 40, so 40 + 10
    [InlineData(30, 73u)] // a horse of 63: above, so 63 + 10
    public void InTheSaddle_TheBonusOfStrengthComesOnTopOfTheLarger(byte horse, uint expected)
    {
        using var world = World();
        var player = world.Players[0];
        player.Player.St = 40;
        player.AddAffect(1, EApplyType.STR, 10, 0, -1, 0, isPassive: true);
        if (horse > 0)
        {
            player.GiveHorse(horse);
            player.GetOnHorse(anywhere: true).Should().BeNull();
        }

        player.GetPoint(Pallasite.API.Game.Types.Entities.EPoint.ST).Should().Be(expected);
    }
}
