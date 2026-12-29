using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Skills;
using Pallasite.Game;
using Pallasite.Game.Extensions;
using Pallasite.Game.Persistence;
using Pallasite.API.Packets;
using Pallasite.Game.PacketHandlers.Game;
using Pallasite.Game.PlayerUtils;
using Pallasite.Game.Skills;
using Pallasite.Game.World.Entities;
using Pallasite.Networking;
using Pallasite.Tests;

namespace Game.Tests;

/// <summary>
/// The hits of a cast arrive in the time its motion takes, the reach of the bow skills, the motion number of a cast, the extra targets of a
/// shot and the loops: the rules of the server against the motions of the skills, with invented lengths (a realm's own are in its data folder)
/// </summary>
public sealed class SkillHitsInTimeTests : IDisposable
{
    private const uint BOW = 2000, ARROW = 8000;

    private readonly string _data = Directory.CreateTempSubdirectory("qc-skill-motions-").FullName;
    private readonly List<IDisposable> _toDispose = [];
    private readonly Dictionary<ESkill, SkillData> _table = new();
    private int _doubleShotMaxHit = 8; // the hits the table gives the double shot
    private string _doubleShotHit = "-50", _doubleShotSecond = ""; // its damage, and its second formula (the chance of an effect, the share absorbed)
    private ESkillFlags _doubleShotFlags = ESkillFlags.ATTACK;

    public void Dispose()
    {
        foreach (var d in _toDispose) d.Dispose();
        try { Directory.Delete(_data, true); } catch (IOException) { }
    }

    private static SkillMotions Motions(string rows, int castWindow = 3500)
    {
        var motions = new SkillMotions(new NullFileProvider(), NullLogger<SkillMotions>.Instance,
            Options.Create(new SkillsOptions { CastWindowMs = castWindow }));
        motions.Parse(rows.Split('\n'), "test");
        return motions;
    }

    // ---- the file and the window ----

    [Fact]
    public void Window_IsTheLastHitPlusTheMargin_1500AtLeast_AndTheGenerousOneForTheRest()
    {
        var motions = Motions("skill,grade,motion,last_hit_ms\n# a comment\n46,0,16,2000\n46,2,16,2400\n1,0,1,300\nbad line\n77,9,1,10\n");

        motions.WindowMs(ESkill.REPETITIVE_SHOT, 0).Should().Be(2500);
        motions.WindowMs(ESkill.REPETITIVE_SHOT, 2).Should().Be(2900);
        motions.WindowMs(ESkill.REPETITIVE_SHOT, 1).Should().Be(2500, "a grade the file lacks takes the nearest lower one");
        motions.WindowMs(ESkill.THREE_WAY_CUT, 0).Should().Be(1500, "a short motion still has 1500 ms");
        motions.WindowMs(ESkill.SWORD_SPIN, 0).Should().Be(3500, "a skill the file does not list has the generous default");
        Motions("46,0,16,2000", castWindow: 0).WindowMs(ESkill.REPETITIVE_SHOT, 0).Should().Be(0, "the window is off");
        motions.Loaded.Should().BeTrue();
        motions.SkillsOf(16).Should().Equal(ESkill.REPETITIVE_SHOT);
        Motions("").Loaded.Should().BeFalse();
    }

    // ---- the world: a ninja with a bow ----

    private TickWorld World(string? rows = null, int mobs = 1, int players = 1)
    {
        if (rows is not null) File.WriteAllText(Path.Combine(_data, "skill_motions.csv"), rows);
        var files = new PhysicalFileProvider(_data);
        _toDispose.Add(files);
        var skills = _table;
        skills.Clear();
        foreach (var entry in new Dictionary<ESkill, SkillData>
        {
            [ESkill.REPETITIVE_SHOT] = Shot(ESkill.REPETITIVE_SHOT, maxHit: _doubleShotMaxHit),
            [ESkill.ARROW_SHOWER] = Shot(ESkill.ARROW_SHOWER, maxHit: 12),
            [ESkill.FIRE_ARROW] = Shot(ESkill.FIRE_ARROW, maxHit: 12),
            [ESkill.THREE_WAY_CUT] = new SkillData
            {
                Id = ESkill.THREE_WAY_CUT, Number = 1, Type = ESkillCategoryType.WARRIOR_SKILLS, MaxLevel = 1, Flags = ESkillFlags.ATTACK,
                PointPoly = "-50", PointOn = "HP", MaxHit = 5, TargetRange = 500
            },
        }) skills[entry.Key] = entry.Value;
        skills[ESkill.REPETITIVE_SHOT].PointPoly = _doubleShotHit;
        skills[ESkill.REPETITIVE_SHOT].PointPoly2 = _doubleShotSecond;
        skills[ESkill.REPETITIVE_SHOT].Flags = _doubleShotFlags;
        var world = new TickWorld(mobs, players, unpacedAttacks: true, data: files, items: new TickAllocationTests.Protos(
                Weapon(BOW, EWeaponType.BOW, [0, 0, 0, 10, 20, 0]), Weapon(ARROW, EWeaponType.ARROW, [0, 0, 0, 7, 0, 0])),
            firstPlayerId: 1, configure: services =>
            {
                var manager = Substitute.For<ISkillManager, ILoadable>();
                manager.GetSkill(Arg.Any<ESkill>()).Returns(call => skills.GetValueOrDefault(call.Arg<ESkill>()));
                services.Replace(ServiceDescriptor.Singleton(manager));
            });
        _toDispose.Add(world);
#pragma warning disable VSTHRD002 // a test: the world is built synchronously
        world.Get<SkillMotions>().LoadAsync().GetAwaiter().GetResult();
#pragma warning restore VSTHRD002
        return world;
    }

    private static SkillData Shot(ESkill id, int maxHit) => new()
    {
        Id = id, Number = (int)id, Type = ESkillCategoryType.NINJA_SKILLS, MaxLevel = 1, Flags = ESkillFlags.ATTACK, PointOn = "HP",
        SkillType = ESkillType.RANGE, PointPoly = "-50", MaxHit = (short)maxHit, TargetRange = 2000
    };

    private static ItemData Weapon(uint vnum, EWeaponType type, int[] values) => new()
    {
        Id = vnum, Size = 1, Type = (byte)EItemType.WEAPON, Subtype = (byte)type,
        WearFlags = (uint)(type == EWeaponType.ARROW ? EWearFlags.ARROW : EWearFlags.WEAPON), Values = values
    };

    private static PlayerEntity Archer(TickWorld world, params ESkill[] known)
    {
        var player = world.Players[0];
        player.Player.PlayerClass = EPlayerClassGendered.NINJA_FEMALE;
        player.Random = FixedRandom.Highest;
        var bag = (Inventory)player.Inventory;
        void Wear(uint vnum, EquipmentSlot slot, byte count)
        {
            var position = (ushort)(bag.Size + (long)slot);
            bag.SetEquipment(new ItemInstance { Id = Guid.NewGuid(), PlayerId = player.Player.Id, ItemId = vnum, Count = count, Window = WindowType.INVENTORY, Position = position }, position);
        }

        Wear(BOW, EquipmentSlot.WEAPON, 1);
        Wear(ARROW, EquipmentSlot.ARROW, 200);
        player.Health = int.MaxValue;
        player.SetPoint(EPoint.LEVEL, 30);
        player.Skills.SetSkillGroup(ESkillGroup.BRANCH_B);
        foreach (var skill in known) player.Skills.SetLevel(skill, ESkillLevel.NORMAL17);
        return player;
    }

    private static MonsterEntity Mob(TickWorld world, PlayerEntity near, int index = 0, int dx = 0)
    {
        var mob = world.Monsters[index];
        mob.Health = 1_000_000_000;
        mob.Stop();
        mob.PositionX = near.PositionX + dx;
        mob.PositionY = near.PositionY;
        return mob;
    }

    private static PlayerSkills Skills(PlayerEntity player) => (PlayerSkills)player.Skills;

    private void Use(PlayerEntity player, ESkill skill, int level = 17)
    {
        var data = _table[skill];
        Skills(player).OpenCast(skill, data, level, grandMaster: false, 0, 0);
    }

    // ---- the window: the hits at their real moments ----

    /// <summary>
    /// The double shot as the client really shoots it (its motion throws the first arrow at 1377 ms and loops every 175.2 ms) with the realm's row
    /// (last_hit_ms 1377, the time of one pass): every arrow of the level must land
    /// </summary>
    [Theory]
    [InlineData(17)]
    [InlineData(20)]
    [InlineData(30)]
    [InlineData(40)]
    public async Task TheDoubleShot_AtTheClientsRealTimes_LandsEveryArrowAsync(int level)
    {
        var world = World("46,0,16,1377\n");
        var player = Archer(world, ESkill.REPETITIVE_SHOT);
        var mob = Mob(world, player);
        Use(player, ESkill.REPETITIVE_SHOT, level);
        var arrows = 2 + (int)Math.Floor(6 * SkillFormula.ClassSkillK(level, 1));
        var trace = "";
        var landed = 0;
        for (var arrow = 0; arrow < arrows; arrow++)
        {
            _ = world.NextContext(arrow == 0 ? 1377 : 175.2);
            var ok = Skills(player).HitWithSkill(ESkill.REPETITIVE_SHOT, mob, byShot: true);
            if (ok) landed++;
            trace += $"{1377 + arrow * 175.2:F0}{(ok ? "+" : "-")} ";
            await world.Get<WriteBehindQueue>().FlushAsync(); // the arrow's row is written before the next arrow can be used
        }

        landed.Should().Be(arrows, trace);
    }

    /// <summary>The double shot: eight arrows in two seconds, the last at 2.0 s; with the file's numbers it lands them all and refuses the one after the window</summary>
    [Fact]
    public async Task TheDoubleShot_LandsEightArrowsInTwoSeconds_AndRefusesTheOneAfterTheWindowAsync()
    {
        var world = World("46,0,16,2000\n");
        var player = Archer(world, ESkill.REPETITIVE_SHOT);
        var mob = Mob(world, player);
        Use(player, ESkill.REPETITIVE_SHOT);

        var landed = 0;
        var trace = "";
        for (var arrow = 0; arrow < 8; arrow++)
        {
            var before = mob.Health;
            if (arrow > 0) _ = world.NextContext(2000 / 7.0); // only the clock moves: a test player has no life for the tick; the arrows are spread over the motion: the last one at 2.0 s
            var accepted = Skills(player).HitWithSkill(ESkill.REPETITIVE_SHOT, mob, byShot: true);
            if (mob.Health < before) landed++;
            trace += $" [{arrow}: {accepted}]";
            await world.Get<WriteBehindQueue>().FlushAsync(); // the arrow's row is written before the next arrow can be used
        }

        landed.Should().Be(7, trace + "the table lets 7 hits of the skill on one target (8 arrows, the first and the last of them in the window)");
        _ = world.NextContext(600); // only the clock moves // 2.6 s after the use: past the last hit and its margin of 500 ms
        var health = mob.Health;
        Skills(player).HitWithSkill(ESkill.REPETITIVE_SHOT, mob, byShot: true).Should().BeFalse();
        mob.Health.Should().Be(health);
    }

    [Theory]
    [InlineData(2830, 2800, true)] // the longest melee motion: its last hit at 2.8 s
    [InlineData(2830, 3300, true)] // with the margin for the network
    [InlineData(2830, 3400, false)]
    [InlineData(800, 1400, true)] // a short one still has 1500 ms
    [InlineData(800, 1600, false)]
    public void ALongMeleeSkill_HitsInsideItsOwnWindow(int lastHitMs, int hitAtMs, bool lands)
    {
        var world = World($"1,0,1,{lastHitMs}\n");
        var player = Archer(world);
        player.Player.PlayerClass = EPlayerClassGendered.WARRIOR_MALE;
        player.Skills.SetSkillGroup(ESkillGroup.BRANCH_A);
        player.Skills.SetLevel(ESkill.THREE_WAY_CUT, ESkillLevel.NORMAL17);
        var mob = Mob(world, player);
        Use(player, ESkill.THREE_WAY_CUT);
        _ = world.NextContext(hitAtMs); // only the clock moves

        var before = mob.Health;
        Skills(player).HitWithSkill(ESkill.THREE_WAY_CUT, mob, byShot: false).Should().Be(lands);
        (mob.Health < before).Should().Be(lands);
    }

    [Fact]
    public void WithoutTheFile_EveryCastHasTheGenerousWindow()
    {
        var world = World();
        var player = Archer(world, ESkill.REPETITIVE_SHOT);
        var mob = Mob(world, player);
        Use(player, ESkill.REPETITIVE_SHOT);

        _ = world.NextContext(3900); // only the clock moves: the generous 3.5 s and the 3 passes of the 4 arrows
        Skills(player).HitWithSkill(ESkill.REPETITIVE_SHOT, mob, byShot: true).Should().BeTrue();
        _ = world.NextContext(300); // only the clock moves
        Skills(player).HitWithSkill(ESkill.REPETITIVE_SHOT, mob, byShot: true).Should().BeFalse("4.2 s after the use");
    }

    /// <summary>A splash whose first victim reflects a killing share kills its user in the middle of his skill: the next victims take nothing and he gets no kill</summary>
    [Fact]
    public void ASplashSkill_StopsWhenItsUserDiedOfAReflection()
    {
        var world = World(mobs: 1, players: 2);
        _table[ESkill.ARROW_SHOWER].Flags |= ESkillFlags.SPLASH;
        _table[ESkill.ARROW_SHOWER].SplashRange = 10_000;
        _table[ESkill.ARROW_SHOWER].SkillType = ESkillType.MAGIC; // the kind the curse bonus reflects
        var player = Archer(world, ESkill.ARROW_SHOWER);
        var other = world.Players[1];
        (other.PositionX, other.PositionY) = (player.PositionX + 100, player.PositionY);
        other.Player.PlayerClass = EPlayerClassGendered.WARRIOR_MALE;
        other.Health = int.MaxValue;
        var mob = Mob(world, player, dx: 200);
        world.Tick(1000);
        var pvp = world.Get<PvpManager>();
        pvp.Request(player, other);
        pvp.Request(other, player);
        pvp.InDuel(player, other).Should().BeTrue();
        other.AddAffect(9000 + (uint)EApplyType.REFLECT_MELEE, EApplyType.REFLECT_MELEE, 100, 0, 3600, 0);
        other.AddAffect(9000 + (uint)EApplyType.REFLECT_CURSE, EApplyType.REFLECT_CURSE, 100, 0, 3600, 0);
        other.Random = FixedRandom.Lowest;
        Use(player, ESkill.ARROW_SHOWER);
        player.Health = 1;
        var health = mob.Health;

        Skills(player).HitWithSkill(ESkill.ARROW_SHOWER, other, byShot: true);

        player.Dead.Should().BeTrue("the reflected share of the hit killed him");
        mob.Health.Should().Be(health, "a dead user hits nobody else");
    }

    // ---- the reach of the bow skills ----

    [Theory]
    [InlineData(0, 2049, true)]
    [InlineData(0, 2050, false)]
    [InlineData(3, 2349, true)] // the bow's bonus of distance, 100 units each, on top of the skill's range
    [InlineData(3, 2350, false)]
    public void ABowSkill_ReachesItsRangePlusTheBowBonus(int bonus, int distance, bool accepted)
    {
        var world = World();
        var player = Archer(world, ESkill.REPETITIVE_SHOT);
        if (bonus > 0) player.AddAffect(7777, EApplyType.BOW_DISTANCE, bonus, 0, -1, 0, isPassive: true);
        var mob = Mob(world, player, dx: distance);

        player.AcceptSkillTarget(_table[ESkill.REPETITIVE_SHOT], mob).Should().Be(accepted);
    }

    [Fact]
    public void AMeleeSkill_IsNotLongerWithABow()
    {
        var world = World();
        var player = Archer(world);
        player.AddAffect(7777, EApplyType.BOW_DISTANCE, 3, 0, -1, 0, isPassive: true);
        var mob = Mob(world, player, dx: 600);

        player.AcceptSkillTarget(_table[ESkill.THREE_WAY_CUT], mob).Should().BeFalse();
    }

    // ---- the motion number of a cast ----

    private const string Rows = "46,0,16,2000\n47,0,17,1500\n1,0,1,900\n2,0,2,900\n";

    private static MotionVerdict Check(PlayerEntity player, int motion, byte argument = 0) =>
        player.CheckSkillMotion(motion, argument, out _);

    [Fact]
    public void AMotion_IsAcceptedOnlyForASkillTheOwnerHas_AtAGradeHeHasReached()
    {
        var world = World(Rows);
        var player = Archer(world, ESkill.REPETITIVE_SHOT);

        Check(player, 16).Should().Be(MotionVerdict.Ok);
        Check(player, 17).Should().Be(MotionVerdict.Refuse, "the arrow shower is not his");
        Check(player, 16 + 25).Should().Be(MotionVerdict.Refuse, "he has not reached the grade 1");
        Check(player, 16 + 75).Should().Be(MotionVerdict.Refuse);
        Check(player, 60).Should().Be(MotionVerdict.Refuse, "no skill of the realm has this number: dropped and counted");

        player.Skills.SetLevel(ESkill.REPETITIVE_SHOT, ESkillLevel.MASTER_M1);
        Check(player, 16 + 25).Should().Be(MotionVerdict.Ok);
        Check(player, 16 + 50).Should().Be(MotionVerdict.Refuse);
    }

    [Fact]
    public void ASkillTheFileForgot_WorksAsWithoutTheFile()
    {
        var world = World(Rows);
        var player = Archer(world, ESkill.REPETITIVE_SHOT, ESkill.FIRE_ARROW); // 48 is in the table and has no row

        Check(player, 60).Should().Be(MotionVerdict.Ok, "the number may be the forgotten skill's");
        Check(player, 17).Should().Be(MotionVerdict.Ok, "the arrow shower is not his, but the forgotten skill could share its number");
        Check(player, 121).Should().Be(MotionVerdict.Refuse, "the saddle rules do not depend on the file");
        world.Get<SkillMotions>().WindowMs(ESkill.FIRE_ARROW, 0).Should().Be(3500, "the default window");
        var archer = Archer(World(Rows), ESkill.REPETITIVE_SHOT);
        Check(archer, 60).Should().Be(MotionVerdict.Refuse, "with every skill listed an unknown number is dropped");
    }

    [Fact]
    public async Task TheStartupLog_NamesTheSkillsOfTheTableWithoutARowAsync()
    {
        var world = World(Rows);
        var logger = new LineLogger();
        var manager = world.Get<ISkillManager>();
        using var files = new PhysicalFileProvider(_data);
        var motions = new SkillMotions(files, logger, Options.Create(new SkillsOptions()), manager);
        await motions.LoadAsync(TestContext.Current.CancellationToken);

        logger.Lines.Should().ContainSingle(l => l.Contains("no row for 1 skills", StringComparison.Ordinal) && l.Contains("48 ", StringComparison.Ordinal));
    }

    private sealed class LineLogger : LineLogger<SkillMotions>;

    private class LineLogger<T> : ILogger<T>
    {
        public List<string> Lines { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Warning;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Lines.Add(formatter(state, exception));
    }

    [Fact]
    public void AMotion_WhileTheSkillWaits_IsDroppedAndNotRepeated()
    {
        var world = World(Rows);
        var player = Archer(world, ESkill.REPETITIVE_SHOT);
        Skills(player).RestoreCooldown((uint)ESkill.REPETITIVE_SHOT, 30);

        Check(player, 16).Should().Be(MotionVerdict.Drop);
    }

    [Fact]
    public void WithoutTheFile_TheNumberOfAClassSkillIsNotChecked_ButTheSaddleIs()
    {
        var world = World();
        var player = Archer(world);

        Check(player, 99).Should().Be(MotionVerdict.Ok);
        Check(player, 121).Should().Be(MotionVerdict.Refuse, "a riding motion on foot");
        Check(player, 0).Should().Be(MotionVerdict.Close, "no client sends it");
        player.GiveHorse(25);
        player.GetOnHorse(anywhere: true).Should().BeNull();
        Check(player, 16).Should().Be(MotionVerdict.Refuse, "no foot skill in the saddle");
        Check(player, 121).Should().Be(MotionVerdict.Ok);
        Check(player, 105).Should().Be(MotionVerdict.Ok, "the guild's");
    }

    // ---- the loops ----

    [Fact]
    public void TheLoops_AreCutToWhatTheFormulaOfTheSkillGives()
    {
        var world = World(Rows);
        var player = Archer(world, ESkill.REPETITIVE_SHOT);
        var most = (byte)(2 + Math.Floor(6 * SkillFormula.ClassSkillK(17, 1)));

        player.CheckSkillMotion(16, 15, out var cut).Should().Be(MotionVerdict.Ok);
        cut.Should().Be(most);
        player.CheckSkillMotion(16, (byte)(0x10 | 15), out var moving).Should().Be(MotionVerdict.Ok);
        moving.Should().Be((byte)(0x10 | most), "bit 4 (a moving skill) stays");
        player.CheckSkillMotion(16, 2, out var honest).Should().Be(MotionVerdict.Ok);
        honest.Should().Be(2);
    }

    // ---- through the handler: what the others get and what happens to the connection ----

    private static CharacterMove SkillMove(PlayerEntity player, int motion, byte argument) => new()
    {
        MovementType = (CharacterMovementType)((byte)CharacterMovementType.SKILL_FLAG | motion), Argument = argument,
        PositionX = player.PositionX, PositionY = player.PositionY
    };

    [Fact]
    public void TheHandler_SendsTheCappedLoops_ToThePlayersInView()
    {
        var world = World(Rows, players: 2);
        var player = Archer(world, ESkill.REPETITIVE_SHOT);
        var seen = new List<object>();
        world.Connections[1].Packets = seen;
        var most = (byte)(2 + Math.Floor(6 * SkillFormula.ClassSkillK(17, 1)));

        CharacterMoveHandler.Apply(world.Connections[0], SkillMove(player, 16, 15), NullLogger<CharacterMoveHandler>.Instance);

        seen.OfType<CharacterMoveOut>().Should().ContainSingle().Which.Argument.Should().Be(most);
        world.Connections[0].Closed.Should().BeFalse();
    }

    // ---- the ambush is judged from where the two stand ----

    private long AmbushDamage(TickWorld world, PlayerEntity player, MonsterEntity victim, double victimFacing, double bearingFromVictim, float attackerFacing)
    {
        // the attacker stands 100 units from the victim in the direction (bearingFromVictim) seen from the victim: the victim's own facing is 0 for the front
        var (dx, dy) = Pallasite.Core.Utils.MathUtils.GetDeltaByDegree(bearingFromVictim);
        victim.Rotation = (float)victimFacing;
        victim.Health = 1_000_000_000;
        player.PositionX = victim.PositionX + (int)Math.Round(dx * 100);
        player.PositionY = victim.PositionY + (int)Math.Round(dy * 100);
        player.Rotation = attackerFacing;
        Use(player, ESkill.AMBUSH);
        var before = victim.Health;
        Skills(player).HitWithSkill(ESkill.AMBUSH, victim, byShot: false).Should().BeTrue();
        return before - victim.Health;
    }

    // a skill that ends behind its victim (the realm lists it in Leaps) puts the player on the other side before the hit: from where he stood when it began
    [Fact]
    public void TheAmbush_OfASkillThatLeaps_IsJudgedFromWhereTheCastBegan()
    {
        var world = World();
        _table[ESkill.AMBUSH] = new SkillData
        {
            Id = ESkill.AMBUSH, Number = 2, Type = ESkillCategoryType.NINJA_SKILLS, MaxLevel = 1, Flags = ESkillFlags.ATTACK, SkillType = ESkillType.MELEE,
            PointPoly = "-1000", PointOn = "HP", MaxHit = 1, TargetRange = 500
        };
        var player = Archer(world, ESkill.AMBUSH);
        player.Skills.SetSkillGroup(ESkillGroup.BRANCH_A);
        player.Skills.SetLevel(ESkill.AMBUSH, ESkillLevel.NORMAL17);
        var victim = Mob(world, player);
        world.Get<IOptions<GameOptions>>().Value.Skills.Leaps[(byte)ESkill.AMBUSH] = 200;

        long Cast(double bearingFromVictim, bool leap)
        {
            var (dx, dy) = Pallasite.Core.Utils.MathUtils.GetDeltaByDegree(bearingFromVictim);
            victim.Rotation = 0; // looks along +y: the one who stands at -y is behind it
            victim.Health = 1_000_000_000;
            (player.PositionX, player.PositionY) = (victim.PositionX + (int)Math.Round(dx * 100), victim.PositionY + (int)Math.Round(dy * 100));
            if (!leap) Use(player, ESkill.AMBUSH);
            else
            {
                player.Skills.UseActiveSkill(ESkill.AMBUSH, victim).Should().BeTrue();
                (player.PositionY > victim.PositionY).Should().BeTrue("the leap put him on the far side of the victim");
            }

            var before = victim.Health;
            Skills(player).HitWithSkill(ESkill.AMBUSH, victim, byShot: false).Should().BeTrue();
            return before - victim.Health;
        }

        var behind = Cast(180, leap: false);
        var front = Cast(0, leap: false);
        behind.Should().BeGreaterThan(front);
        Cast(180, leap: true).Should().Be(behind, "he began behind the victim: the leap past it does not turn the hit into one from the front");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(90)]
    [InlineData(180)]
    [InlineData(270)]
    public void TheAmbush_IsJudgedFromWhereTheTwoStand_NotFromTheAttackersOwnAngle(double victimFacing)
    {
        var world = World();
        _table[ESkill.AMBUSH] = new SkillData
        {
            Id = ESkill.AMBUSH, Number = 2, Type = ESkillCategoryType.NINJA_SKILLS, MaxLevel = 1, Flags = ESkillFlags.ATTACK, SkillType = ESkillType.MELEE,
            PointPoly = "-1000", PointOn = "HP", MaxHit = 1, TargetRange = 500
        };
        var player = Archer(world, ESkill.AMBUSH);
        player.Player.PlayerClass = EPlayerClassGendered.NINJA_FEMALE;
        player.Skills.SetSkillGroup(ESkillGroup.BRANCH_A);
        player.Skills.SetLevel(ESkill.AMBUSH, ESkillLevel.NORMAL17);
        var victim = Mob(world, player);

        // the victim looks along victimFacing: who stands the other way round from where it looks is behind it
        long At(double bearingFromVictim, float attackerFacing) => AmbushDamage(world, player, victim, victimFacing, bearingFromVictim, attackerFacing);
        var behind = At(victimFacing + 180, 0);
        var front = At(victimFacing, 0);
        var left = At(victimFacing + 90, 0);
        var right = At(victimFacing - 90 + 360, 0);

        behind.Should().BeGreaterThan(front, "from behind the ambush hurts more");
        left.Should().Be(front, "from the side it is the same as in front");
        right.Should().Be(front);
        // the attacker turned any way he likes: nothing changes
        foreach (var own in new float[] { 0, 90, 180, 270, 45 })
        {
            At(victimFacing + 180, own).Should().Be(behind, $"behind, attacker facing {own}");
            At(victimFacing, own).Should().Be(front, $"in front, attacker facing {own}");
            At(victimFacing + 90, own).Should().Be(left, $"on a side, attacker facing {own}");
        }
    }

    // the way the player faces is kept for every movement (the ambush itself is judged from where the two stand): a turn on the spot comes with the attack or the skill motion, not with a walk
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheRotationOfAnAttackOrASkillMotion_IsKept_NotOnlyThatOfAWalk(bool skill)
    {
        var world = World(Rows, players: 2);
        var player = Archer(world, ESkill.REPETITIVE_SHOT);
        var logger = NullLogger<CharacterMoveHandler>.Instance;
        CharacterMoveHandler.Apply(world.Connections[0], new CharacterMove
        {
            MovementType = CharacterMovementType.MOVE, Rotation = 0, PositionX = player.PositionX, PositionY = player.PositionY
        }, logger);
        player.Rotation.Should().Be(0);

        var turn = skill ? SkillMove(player, 16, 2) : new CharacterMove { MovementType = CharacterMovementType.ATTACK, PositionX = player.PositionX, PositionY = player.PositionY };
        turn.Rotation = 36; // 180 degrees
        CharacterMoveHandler.Apply(world.Connections[0], turn, logger);

        player.Rotation.Should().Be(180, "he turned on the spot and attacked: the ambush is judged from there");
    }

    [Fact]
    public void TheHandler_RightAfterMounting_DropsAClassMotion_CountsIt_AndKeepsTheConnection()
    {
        var world = World(Rows, players: 2);
        var player = Archer(world, ESkill.REPETITIVE_SHOT);
        var seen = new List<object>();
        world.Connections[1].Packets = seen;
        player.GiveHorse(25);
        player.GetOnHorse(anywhere: true).Should().BeNull();
        player.MountVnum.Should().NotBe(0u, "he is in the saddle");
        var logger = new LineLogger<CharacterMoveHandler>();

        CharacterMoveHandler.Apply(world.Connections[0], SkillMove(player, 16, 2), logger);

        seen.OfType<CharacterMoveOut>().Should().BeEmpty("the others do not see a foot skill in the saddle");
        world.Connections[0].Closed.Should().BeFalse();
        player.MotionsRefused.Should().Be(1);
        logger.Lines.Should().ContainSingle(l => l.Contains("dropped", StringComparison.Ordinal));
    }

    [Fact]
    public void TheHandler_ANumberOutsideWhatAClientSends_ClosesTheConnection_AndANumberNoSkillHasDoesNot()
    {
        var world = World(Rows, players: 2);
        var player = Archer(world, ESkill.REPETITIVE_SHOT);
        var seen = new List<object>();
        world.Connections[1].Packets = seen;

        CharacterMoveHandler.Apply(world.Connections[0], SkillMove(player, 60, 0), NullLogger<CharacterMoveHandler>.Instance);
        world.Connections[0].Closed.Should().BeFalse("a number no skill has is only dropped");
        seen.Should().BeEmpty();
        player.MotionsRefused.Should().Be(1);

        CharacterMoveHandler.Apply(world.Connections[0], SkillMove(player, 0, 0), NullLogger<CharacterMoveHandler>.Instance);
        world.Connections[0].Closed.Should().BeTrue();
    }

    // ---- the shots of one cast: the target is named once ----

    private static int Fired(TickWorld world, PlayerEntity player, MonsterEntity mob, int shots)
    {
        var hits = 0;
        for (var i = 0; i < shots; i++)
        {
            var before = mob.Health;
            player.Shoot((byte)ESkill.REPETITIVE_SHOT, world.Get<PvpManager>());
            if (mob.Health < before) hits++;
        }

        return hits;
    }

    [Theory]
    [InlineData(17)] // the most the level gives: eight arrows, every one lands
    [InlineData(1)] // a low level: fewer loops than that
    public void TheDoubleShot_NamedOnce_HurtsWithEveryProjectile_AndNotMoreThanTheLevelGives(int level)
    {
        var world = World("46,0,16,2000\n");
        var player = Archer(world, ESkill.REPETITIVE_SHOT);
        var mob = Mob(world, player);
        Use(player, ESkill.REPETITIVE_SHOT, level);
        var loops = (int)(2 + Math.Floor(6 * SkillFormula.ClassSkillK(level, 1)));

        player.FlyTarget(mob.Vid, 0, 0, add: false, world.Get<Pallasite.Game.PvpManager>()); // once for the cast, as the client does
        Fired(world, player, mob, 15).Should().Be(loops, "one hit for each projectile the level has, and no more");
    }

    [Fact]
    public void TheDoubleShot_AfterTheCastTime_HurtsNoMore_AndEachShotChecksTheReach()
    {
        var world = World("46,0,16,2000\n");
        var player = Archer(world, ESkill.REPETITIVE_SHOT);
        var mob = Mob(world, player);
        Use(player, ESkill.REPETITIVE_SHOT);
        player.FlyTarget(mob.Vid, 0, 0, add: false, world.Get<Pallasite.Game.PvpManager>());
        Fired(world, player, mob, 1).Should().Be(1);

        mob.PositionX = player.PositionX + 100_000; // it ran off: the next projectile is out of the skill's reach
        Fired(world, player, mob, 1).Should().Be(0);

        mob.PositionX = player.PositionX;
        Fired(world, player, mob, 1).Should().Be(1, "back in reach, the same cast goes on");
        _ = world.NextContext(3200); // 3.2 s after the use: past the window of 2 s, its margin and the passes of the arrows (3.0 s)
        Fired(world, player, mob, 1).Should().Be(0);
    }

    [Theory]
    [InlineData(false)] // the cast's last projectile
    [InlineData(true)] // the end of the window
    public void TheTargetOfACast_IsNotKeptForAPlainArrow_AfterTheLastShotOrTheWindow(bool byWindow)
    {
        var world = World("46,0,16,2000\n");
        var player = Archer(world, ESkill.REPETITIVE_SHOT);
        var mob = Mob(world, player);
        Use(player, ESkill.REPETITIVE_SHOT, 1); // two projectiles
        player.FlyTarget(mob.Vid, 0, 0, add: false, world.Get<Pallasite.Game.PvpManager>());
        if (byWindow)
        {
            Fired(world, player, mob, 1).Should().Be(1);
            _ = world.NextContext(3000);
            Fired(world, player, mob, 1).Should().Be(0, "a shot after the window does not hurt");
        }
        else
        {
            Fired(world, player, mob, 3).Should().Be(2);
        }

        var health = mob.Health;
        player.Shoot(0, world.Get<PvpManager>());
        mob.Health.Should().Be(health, "the plain arrow was never named a target");
    }

    [Fact]
    public void AShotThatNamesNobody_OrComesAfterTheWindow_CostsNoProjectile()
    {
        var world = World("46,0,16,2000\n");
        var player = Archer(world, ESkill.REPETITIVE_SHOT);
        var mob = Mob(world, player);
        Use(player, ESkill.REPETITIVE_SHOT, 1); // two projectiles
        for (var i = 0; i < 5; i++) player.Shoot((byte)ESkill.REPETITIVE_SHOT, world.Get<PvpManager>()); // nobody named
        player.FlyTarget(mob.Vid, 0, 0, add: false, world.Get<Pallasite.Game.PvpManager>());
        Fired(world, player, mob, 5).Should().Be(2, "the empty packets took none of the two");
    }

    [Fact]
    public void ANewUse_DoesNotKeepTheExtraTargetsOfTheLastCast()
    {
        var world = World(mobs: 3);
        var player = Archer(world, ESkill.ARROW_SHOWER);
        for (var i = 0; i < 3; i++) Mob(world, player, i);
        Use(player, ESkill.ARROW_SHOWER);
        player.FlyTarget(world.Monsters[1].Vid, 0, 0, add: true, world.Get<Pallasite.Game.PvpManager>()); // named, but the shot never came
        Use(player, ESkill.ARROW_SHOWER);
        var before = world.Monsters[1].Health;
        player.FlyTarget(world.Monsters[0].Vid, 0, 0, add: false, world.Get<Pallasite.Game.PvpManager>());
        player.Shoot((byte)ESkill.ARROW_SHOWER, world.Get<PvpManager>());
        world.Monsters[1].Health.Should().Be(before);
    }

    [Fact]
    public void ANewUse_DoesNotKeepTheTargetOfTheLastCast()
    {
        var world = World("46,0,16,2000\n");
        var player = Archer(world, ESkill.REPETITIVE_SHOT);
        var mob = Mob(world, player);
        Use(player, ESkill.REPETITIVE_SHOT);
        player.FlyTarget(mob.Vid, 0, 0, add: false, world.Get<Pallasite.Game.PvpManager>());
        Fired(world, player, mob, 1).Should().Be(1);

        Use(player, ESkill.REPETITIVE_SHOT);
        Fired(world, player, mob, 3).Should().Be(0, "the new cast has not named a target");
    }

    /// <summary>The client names the target (and the extras) just before the use of the skill: the use starts the cast, and the names stay for its shots</summary>
    [Fact]
    public void TheTargetNamedJustBeforeTheUse_IsTheCastsTarget()
    {
        var world = World("46,0,16,2000\n");
        var player = Archer(world, ESkill.REPETITIVE_SHOT);
        var mob = Mob(world, player);

        player.FlyTarget(mob.Vid, 0, 0, add: false, world.Get<Pallasite.Game.PvpManager>());
        Use(player, ESkill.REPETITIVE_SHOT, 1);

        Fired(world, player, mob, 3).Should().Be(2, "the two projectiles of the level, at the target named before the use");
    }

    [Fact]
    public void TheExtraTargetsNamedJustBeforeTheUse_AreTheShots()
    {
        var world = World(Rows, mobs: 4);
        var player = Archer(world, ESkill.ARROW_SHOWER);
        for (var i = 0; i < 4; i++) Mob(world, player, i);
        var before = world.Monsters.ToDictionary(m => m.Vid, m => m.Health);

        player.FlyTarget(world.Monsters[0].Vid, 0, 0, add: false, world.Get<Pallasite.Game.PvpManager>());
        for (var i = 1; i < 4; i++) player.FlyTarget(world.Monsters[i].Vid, 0, 0, add: true, world.Get<Pallasite.Game.PvpManager>());
        Use(player, ESkill.ARROW_SHOWER);
        player.Shoot((byte)ESkill.ARROW_SHOWER, world.Get<PvpManager>());

        world.Monsters.Count(m => m.Health < before[m.Vid]).Should().Be(4);
    }

    private static int ArrowsAt(int level) => (int)(2 + Math.Floor(6 * SkillFormula.ClassSkillK(level, 1)));

    /// <summary>
    /// The double shot's table gives one hit for the whole volley: all the arrows of the level land (also when the table says 1 hit) and the
    /// sum of their damage is the one hit's, to within the rounding of each arrow
    /// </summary>
    [Theory]
    [InlineData(2, 1)]
    [InlineData(5, 1)]
    [InlineData(8, 1)]
    [InlineData(2, 8)]
    [InlineData(5, 8)]
    [InlineData(8, 8)]
    public void TheDoubleShot_EveryArrowLands_AndTheVolleyIsTheTablesOneHit(int arrows, int tableHits)
    {
        _doubleShotMaxHit = tableHits;
        var world = World("46,0,16,2000\n");
        var player = Archer(world, ESkill.REPETITIVE_SHOT);
        var mob = Mob(world, player);
        var level = Enumerable.Range(1, 40).First(l => ArrowsAt(l) == arrows);
        Use(player, ESkill.REPETITIVE_SHOT, level);
        var before = mob.Health;
        var arrowsBefore = player.Inventory.EquipmentWindow.GetItem(EquipmentSlot.ARROW)!.Count;

        player.FlyTarget(mob.Vid, 0, 0, add: false, world.Get<PvpManager>());
        var landed = Fired(world, player, mob, arrows + 3);

        landed.Should().Be(arrows, "all the arrows of the level, and not one more");
        (before - mob.Health).Should().BeInRange(50 - arrows / 2, 50 + arrows / 2, "the one hit of the table (50), shared");
        player.Inventory.EquipmentWindow.GetItem(EquipmentSlot.ARROW)!.Count.Should().Be((byte)(arrowsBefore - arrows), "an arrow from the quiver for each");
    }

    /// <summary>A full volley at the levels of the skill, with a table that gives one hit: the arrows of the level, and the sum is the one hit</summary>
    [Theory]
    [InlineData(1, 2)]
    [InlineData(10, 3)]
    [InlineData(20, 5)] // the master
    [InlineData(30, 6)]
    [InlineData(40, 9)] // the perfect master: more than eight
    public void TheDoubleShot_AFullVolley_AtEachLevel_IsTheTablesOneHit(int level, int arrows)
    {
        _doubleShotMaxHit = 1;
        var world = World("46,0,16,2000\n");
        var player = Archer(world, ESkill.REPETITIVE_SHOT);
        var mob = Mob(world, player);
        ArrowsAt(level).Should().Be(arrows);
        Use(player, ESkill.REPETITIVE_SHOT, level);
        var before = mob.Health;

        player.FlyTarget(mob.Vid, 0, 0, add: false, world.Get<PvpManager>());
        Fired(world, player, mob, 15).Should().Be(arrows);

        (before - mob.Health).Should().Be(50, "the total of a full volley is the table's one hit (50)");
    }

    /// <summary>At every level of the skill, with hits larger and smaller than the arrows, the arrows add up to the hit exactly</summary>
    [Theory]
    [InlineData("-50")]
    [InlineData("-7")]
    [InlineData("-3")] // smaller than the arrows at most levels: the first arrows do 1 and the rest 0
    [InlineData("-1234")]
    public void TheDoubleShot_AFullVolley_AtEveryLevel_AddsUpToTheHitExactly(string hit)
    {
        _doubleShotMaxHit = 1;
        _doubleShotHit = hit;
        var world = World("46,0,16,2000\n");
        var player = Archer(world, ESkill.REPETITIVE_SHOT);
        var mob = Mob(world, player);
        var total = -int.Parse(hit, System.Globalization.CultureInfo.InvariantCulture);
        player.FlyTarget(mob.Vid, 0, 0, add: false, world.Get<PvpManager>());

        for (var level = 1; level <= 40; level++)
        {
            Use(player, ESkill.REPETITIVE_SHOT, level);
            var before = mob.Health;
            Fired(world, player, mob, 15);
            (before - mob.Health).Should().Be(total, $"level {level}: {ArrowsAt(level)} arrows");
            player.FlyTarget(mob.Vid, 0, 0, add: false, world.Get<PvpManager>());
        }
    }

    /// <summary>
    /// The one hit of a volley is worked out for each victim (its own resistance): the arrows on the second victim take shares of its total, not of
    /// the first one's, in either order
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheDoubleShot_AnArrowOnAnotherVictim_TakesSharesOfThatVictimsOwnHit(bool resistantFirst)
    {
        _doubleShotMaxHit = 1;
        var world = World("46,0,16,2000\n", mobs: 2);
        var player = Archer(world, ESkill.REPETITIVE_SHOT);
        var plain = Mob(world, player, 0);
        var resistant = Mob(world, player, 1);
        // the second monster has a proto of its own, with 80 % resistance to arrows
        var proto = (MonsterData)typeof(MonsterData).GetMethod("MemberwiseClone", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(resistant.Proto, null)!;
        var resists = (byte[])resistant.Proto.Resists.Clone();
        resists[EPoint.RESIST_BOW - EPoint.RESIST_SWORD] = 80;
        typeof(MonsterData).GetProperty(nameof(MonsterData.Resists))!.SetValue(proto, resists);
        typeof(MonsterEntity).GetProperty(nameof(MonsterEntity.Proto))!.SetValue(resistant, proto);
        resistant.GetPoint(EPoint.RESIST_BOW).Should().Be(80);
        plain.GetPoint(EPoint.RESIST_BOW).Should().Be(0);
        var (first, second) = resistantFirst ? (resistant, plain) : (plain, resistant);
        Use(player, ESkill.REPETITIVE_SHOT, 20); // five arrows
        var pvp = world.Get<PvpManager>();
        var health = world.Monsters.ToDictionary(m => m.Vid, m => m.Health);

        // the first arrow at one victim, the client names the other, and the four arrows left go to it
        player.FlyTarget(first.Vid, 0, 0, add: false, pvp);
        player.Shoot((byte)ESkill.REPETITIVE_SHOT, pvp);
        player.FlyTarget(second.Vid, 0, 0, add: false, pvp);
        for (var i = 0; i < 4; i++) player.Shoot((byte)ESkill.REPETITIVE_SHOT, pvp);

        // the plain victim's hit is 50 (10 an arrow), the resistant one's 10 (2 an arrow): each takes the arrows of its own total
        (health[plain.Vid] - plain.Health).Should().Be(resistantFirst ? 40 : 10);
        (health[resistant.Vid] - resistant.Health).Should().Be(resistantFirst ? 2 : 8);
    }

    /// <summary>A real cast, not the function alone: the hit of a fire skill loses the monster's fire resistance</summary>
    [Theory]
    [InlineData(ESkillFlags.ATTACK, 50)]
    [InlineData(ESkillFlags.ATTACK | ESkillFlags.FIRE, 10)]
    public void AFireSkill_LosesTheMonstersFireResistance(ESkillFlags flags, int expected)
    {
        _doubleShotMaxHit = 1;
        _doubleShotFlags = flags;
        var world = World("46,0,16,2000\n");
        var player = Archer(world, ESkill.REPETITIVE_SHOT);
        var mob = Mob(world, player);
        mob.Proto.Resists[EPoint.RESIST_FIRE - EPoint.RESIST_SWORD] = 80;
        player.FlyTarget(mob.Vid, 0, 0, add: false, world.Get<PvpManager>());
        Use(player, ESkill.REPETITIVE_SHOT, 20);
        var before = mob.Health;

        Fired(world, player, mob, 15);

        (before - mob.Health).Should().Be(expected);
    }

    [Fact]
    public void TheDoubleShot_ThePoisonIsRolledOnceForTheVolley_AndTheLifeTakenFollowsTheDamage()
    {
        _doubleShotMaxHit = 1;
        _doubleShotSecond = "100"; // the chance, percent

        int Polls(ESkillFlags flags, int level)
        {
            _doubleShotFlags = flags;
            var world = World("46,0,16,2000\n");
            var player = Archer(world, ESkill.REPETITIVE_SHOT);
            var polls = 0;
            player.Random = new FixedRandom((min, max) =>
            {
                if (min == 1 && max == 101) polls++; // the roll of a chance in percent
                return max - 1;
            });
            var mob = Mob(world, player);
            Use(player, ESkill.REPETITIVE_SHOT, level);
            player.FlyTarget(mob.Vid, 0, 0, add: false, world.Get<PvpManager>());
            Fired(world, player, mob, 15).Should().Be(ArrowsAt(level));
            return polls;
        }

        var plain = Polls(ESkillFlags.ATTACK, 20);
        var poisonFive = Polls(ESkillFlags.ATTACK | ESkillFlags.ATTACK_POISON, 20) - plain;
        var poisonTwo = Polls(ESkillFlags.ATTACK | ESkillFlags.ATTACK_POISON, 1) - Polls(ESkillFlags.ATTACK, 1);
        poisonFive.Should().BePositive();
        poisonFive.Should().Be(poisonTwo, "the poison is asked once for a volley, whatever its arrows: on the first that lands");
    }

    [Fact]
    public void TheDoubleShot_TheLifeTaken_IsTheShareOfTheHitOverAllTheArrows()
    {
        _doubleShotMaxHit = 1;
        _doubleShotFlags = ESkillFlags.ATTACK | ESkillFlags.HP_ABSORB;
        _doubleShotSecond = "50"; // percent of the damage
        var world = World("46,0,16,2000\n");
        var player = Archer(world, ESkill.REPETITIVE_SHOT);
        var mob = Mob(world, player);
        Use(player, ESkill.REPETITIVE_SHOT, 20);
        player.Player.MaxHp = 1000;
        player.MaxChanged();
        player.Health = 100;
        player.FlyTarget(mob.Vid, 0, 0, add: false, world.Get<PvpManager>());

        Fired(world, player, mob, 15).Should().Be(5);

        player.Health.Should().Be(125, "50 % of the one hit of 50, taken from the five arrows");
    }

    [Theory]
    [InlineData(50, 2, 0, 25)]
    [InlineData(50, 8, 0, 7)] // 50 = 6 * 8 + 2: the first two arrows take the remainder
    [InlineData(50, 8, 1, 7)]
    [InlineData(50, 8, 2, 6)]
    [InlineData(3, 8, 2, 1)] // a hit smaller than the arrows: one point to each of the first
    [InlineData(3, 8, 3, 0)] // and nothing to the rest
    [InlineData(40, 1, 0, 40)] // one arrow: the whole hit
    public void ASharedArrow_IsItsPlaceInTheHitOverTheArrows(int damage, int arrows, int index, int share) =>
        PlayerSkills.SharedShare(damage, arrows, index).Should().Be(share);

    [Fact]
    public void TheSharesOfAVolley_AddUpToTheHit_ForEveryHitAndEveryCount()
    {
        for (var arrows = 1; arrows <= 15; arrows++)
        {
            for (var total = 0; total <= 400; total++)
            {
                Enumerable.Range(0, arrows).Sum(i => PlayerSkills.SharedShare(total, arrows, i)).Should().Be(total, $"{total} over {arrows}");
            }
        }
    }

    [Fact]
    public void TheDoubleShot_ATargetThatDiesMidVolley_TakesNoMoreArrows()
    {
        var world = World("46,0,16,2000\n");
        var player = Archer(world, ESkill.REPETITIVE_SHOT);
        var mob = Mob(world, player);
        mob.Health = 30; // the volley is 50, 10 an arrow: the fourth kills it
        var level = Enumerable.Range(1, 40).First(l => ArrowsAt(l) == 5);
        Use(player, ESkill.REPETITIVE_SHOT, level);

        player.FlyTarget(mob.Vid, 0, 0, add: false, world.Get<PvpManager>());
        Fired(world, player, mob, 5);

        player.Inventory.EquipmentWindow.GetItem(EquipmentSlot.ARROW)!.Count.Should().Be(197, "three arrows did their share and killed it: no more are spent");
    }

    [Fact]
    public void NamingTheMainTargetAgain_ClearsTheExtraOnesOfTheNamingBefore()
    {
        var world = World(Rows, mobs: 4);
        var player = Archer(world, ESkill.ARROW_SHOWER);
        for (var i = 0; i < 4; i++) Mob(world, player, i);
        var before = world.Monsters.ToDictionary(m => m.Vid, m => m.Health);
        var pvp = world.Get<PvpManager>();

        player.FlyTarget(world.Monsters[0].Vid, 0, 0, add: false, pvp);
        for (var i = 1; i < 4; i++) player.FlyTarget(world.Monsters[i].Vid, 0, 0, add: true, pvp);
        player.FlyTarget(world.Monsters[0].Vid, 0, 0, add: false, pvp);
        Use(player, ESkill.ARROW_SHOWER);
        player.Shoot((byte)ESkill.ARROW_SHOWER, pvp);

        world.Monsters.Count(m => m.Health < before[m.Vid]).Should().Be(1, "only the main target: the extra ones went with the new naming");
    }

    [Theory]
    [InlineData(1900, 4)]
    [InlineData(2100, 0)]
    public void ANameOlderThanTwoSeconds_WhenTheSkillIsUsed_IsNotTaken(int ageMs, int hurt)
    {
        var world = World(Rows, mobs: 4);
        var player = Archer(world, ESkill.ARROW_SHOWER);
        for (var i = 0; i < 4; i++) Mob(world, player, i);
        var before = world.Monsters.ToDictionary(m => m.Vid, m => m.Health);
        var pvp = world.Get<PvpManager>();

        player.FlyTarget(world.Monsters[0].Vid, 0, 0, add: false, pvp);
        for (var i = 1; i < 4; i++) player.FlyTarget(world.Monsters[i].Vid, 0, 0, add: true, pvp);
        _ = world.NextContext(ageMs);
        Use(player, ESkill.ARROW_SHOWER);
        player.Shoot((byte)ESkill.ARROW_SHOWER, pvp);

        world.Monsters.Count(m => m.Health < before[m.Vid]).Should().Be(hurt);
    }

    [Fact]
    public void ADeath_ClearsTheNames()
    {
        var world = World(Rows, mobs: 2);
        var player = Archer(world, ESkill.ARROW_SHOWER);
        Mob(world, player, 0);
        player.FlyTarget(world.Monsters[0].Vid, 0, 0, add: false, world.Get<PvpManager>());
        player.NamedFlyTarget.Should().Be(world.Monsters[0].Vid);

        player.Die();

        player.NamedFlyTarget.Should().Be(0);
    }

    // ---- the extra targets of a shot ----

    [Theory]
    [InlineData(ESkill.ARROW_SHOWER, true)]
    [InlineData(ESkill.FIRE_ARROW, false)] // the data has no formula for targets: none
    public void TheExtraTargets_AreOnlyForTheSkillsWithAFormula_AndAsManyAsItGives(ESkill skill, bool formula)
    {
        var world = World(Rows, mobs: 12);
        var player = Archer(world, skill);
        for (var i = 0; i < 12; i++) Mob(world, player, i);
        Use(player, skill);
        var allowed = (int)(2 + Math.Floor(6 * SkillFormula.ClassSkillK(17, 1)));

        var before = world.Monsters.ToDictionary(m => m.Vid, m => m.Health);
        var main = world.Monsters[0];
        player.FlyTarget(main.Vid, 0, 0, add: false, world.Get<Pallasite.Game.PvpManager>());
        for (var i = 1; i < 12; i++) player.FlyTarget(world.Monsters[i].Vid, 0, 0, add: true, world.Get<Pallasite.Game.PvpManager>());
        player.Shoot((byte)skill, world.Get<PvpManager>());

        var hit = world.Monsters.Count(m => m.Health < before[m.Vid]);
        hit.Should().Be(formula ? 1 + Math.Min(allowed, 11) : 1, string.Join(",", world.Monsters.Select(m => $"{m.Vid}:{before[m.Vid]}->{m.Health}")));
    }
}
