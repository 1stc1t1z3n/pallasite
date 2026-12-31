using AwesomeAssertions;
using Pallasite.Game.Persistence.Entities;
using Pallasite.Game.Marriages;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Game.Types.Skills;
using Pallasite.API.Game.Types.Items;
using Pallasite.API;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Entities;
using Pallasite.Core.Utils;
using Pallasite.Game.World.AI;
using Pallasite.Game.World.Entities;
using Pallasite.Tests;

namespace Game.Tests;

/// <summary>
/// An aggressive monster attacks the living player who gets inside the mob_proto's aggressive sight (2000 here), coming
/// by foot as much as appearing. Nothing is a target at the edge of the view (10 000), farther than a chase lasts.
/// </summary>
public class AggressiveMonsterTests
{
    private const int FAR = 100_000;
    private const int SIGHT = 2000; // TickWorld's mob_proto

    private static void Run(TickWorld world, int ms)
    {
        for (var i = 0; i < ms; i += 10) world.Tick(10);
    }

    private static (TickWorld World, MonsterEntity Mob, PlayerEntity Player) Setup(int players = 1,
        bool aggressive = true, int mobs = 1, Func<Coordinates, EMapAttributes>? ground = null)
    {
        var world = new TickWorld(mobs: mobs, players: players, spreadMobs: true, dice: new Random(1), ground: ground);
        var mob = world.Monsters[0];
        foreach (var other in world.Monsters)
        {
            ((SimpleBehaviour)other.Behaviour!).IsAggressive = aggressive;
        }
        foreach (var p in world.Players)
        {
            p.Health = int.MaxValue;
            p.Move(mob.PositionX + FAR, mob.PositionY);
        }

        Run(world, 20);
        mob.Target = null;
        Run(world, 1000);
        return (world, mob, world.Players[0]);
    }

    /// <summary>
    /// Walked past at full speed 50 units inside the edge of its sight (888 units of the way in it), with the view worked
    /// out every 100 units of a walk: the asleep monster notices him
    /// </summary>
    [Fact]
    public void WalkedPastInsideTheEdgeOfItsSight_ItNotices()
    {
        var (world, mob, player) = Setup();
        using var _w = world;
        mob.Asleep.Should().BeTrue();
        var y = mob.PositionY + SIGHT - 50;
        player.Move(mob.PositionX - 5000, y);
        Run(world, 20);
        mob.Target.Should().BeNull("out of its sight");

        player.Goto(mob.PositionX + 5000, y, world.Now);
        for (var i = 0; i < 3000 && mob.Target is null && player.State == EEntityState.MOVING; i++) world.Tick(10);

        mob.Target.Should().Be(player);
    }

    /// <summary>The bug: it walks from the edge of the view to the monster, and the monster never noticed</summary>
    [Fact]
    public void APlayerWalksUpToIt_ItIsAttacked()
    {
        var (world, mob, player) = Setup();
        using var _w = world;
        mob.Asleep.Should().BeTrue();

        // 5 units a tick (500 a second) from the edge of the view
        for (var x = mob.PositionX + 10_050; x > mob.PositionX + 100 && player.Health == int.MaxValue; x -= 5)
        {
            player.Move(x, mob.PositionY);
            world.Tick(10);
            if (x > mob.PositionX + SIGHT) mob.Target.Should().BeNull("out of its sight");
        }

        Run(world, 3000);
        mob.Target.Should().Be(player);
        player.Health.Should().BeLessThan(int.MaxValue, "it hit");
    }

    [Fact]
    public void ThePlayerStopsJustOutOfSight_ItIsLeftAlone_AndOneStepMoreIsSeen()
    {
        var (world, mob, player) = Setup();
        using var _w = world;

        player.Move(mob.PositionX + SIGHT + 10, mob.PositionY);
        Run(world, 3000);
        mob.Target.Should().BeNull();
        mob.Asleep.Should().BeTrue();

        player.Move(mob.PositionX + SIGHT - 10, mob.PositionY);
        world.Tick(10);
        mob.Target.Should().Be(player);
    }

    [Theory]
    [InlineData(10, 10, 0u, false)] // his level
    [InlineData(11, 10, 0u, true)] // above his
    [InlineData(10, 10, Entity.ImmuneTerror, true)]
    public void WithFearOn_ItStartsOnHimOnlyWhenAboveHisLevelOrImmune(byte monsterLevel, int playerLevel, uint immune, bool attacks)
    {
        var (world, mob, player) = Setup();
        using var _w = world;
        mob.Proto.Level = monsterLevel;
        mob.Proto.ImmuneFlag = immune;
        player.SetPoint(EPoint.LEVEL, (uint)playerLevel);
        Fear(player);

        player.Move(mob.PositionX + 300, mob.PositionY);
        Run(world, 3000);

        (mob.Target == player).Should().Be(attacks);
    }

    [Fact]
    public void FearEndsBesideAnIdleMonster_ItStartsOnHimAsHeStands()
    {
        var (world, mob, player) = Setup();
        using var _w = world;
        mob.Proto.Level = 1;
        Fear(player);
        player.Move(mob.PositionX + 300, mob.PositionY);
        Run(world, 3000);
        mob.Target.Should().BeNull();

        player.RemoveAffects((uint)ESkill.FEAR);
        Run(world, 1000);

        mob.Target.Should().Be(player);
    }

    [Fact]
    public void FearComesOnDuringAChase_TheMonsterGoesOn()
    {
        var (world, mob, player) = Setup();
        using var _w = world;
        mob.Proto.Level = 1;
        player.Move(mob.PositionX + 800, mob.PositionY);
        Run(world, 20);
        mob.Target.Should().Be(player);

        Fear(player);
        Run(world, 3000);

        mob.Target.Should().Be(player);
    }

    private static void Fear(PlayerEntity player)
    {
        player.AddAffect((uint)ESkill.FEAR, EApplyType.NONE, 0, (uint)EAffectFlags.TERROR, 600, 0, evenIfZero: true);
        player.Health = int.MaxValue; // the affect worked the points out again
    }

    [Fact]
    public void LoversGuardAndBerserk_OnOnePlainHit_BothCount()
    {
        var (world, mob, player) = Setup(aggressive: false);
        using var _w = world;
        player.Player.PlayerClass = EPlayerClassGendered.WARRIOR_MALE;
        player.SetPoint(EPoint.LEVEL, 30u); // no skill group below level 5
        player.Skills.SetSkillGroup(ESkillGroup.BRANCH_A);
        player.Skills.SetLevel(ESkill.BERSERKER_FURY, ESkillLevel.PERFECT_MASTER_P);
        player.AddAffect((uint)ESkill.BERSERKER_FURY, EApplyType.NONE, 0, 0, 600, 0, evenIfZero: true);
        player.Marriage = new MarriageView(1, 2, "Par", MarriageState.Married, DateTime.UtcNow, 0);
        player.Lovers = new LoverBonus(0, 0, 0, Guard: 15, 0, 0);
        player.Health = int.MaxValue;

        player.Damage(mob, EDamageType.NORMAL, 1000);

        (int.MaxValue - player.Health).Should().Be(1113, "15 % off by the lovers' guard, then 31 % more by Berserk");
    }

    [Fact]
    public void ANonAggressiveMonster_LeavesThemAlone()
    {
        var (world, mob, player) = Setup(aggressive: false);
        using var _w = world;
        player.Move(mob.PositionX + 300, mob.PositionY);
        Run(world, 3000);
        mob.Target.Should().BeNull();
        player.Health.Should().Be(int.MaxValue);
    }

    /// <summary>It was the monster that walked, in its random step, to the player who stands still</summary>
    [Fact]
    public void TheMonsterWalksUpToAStillPlayer_ItAttacks()
    {
        var (world, mob, player) = Setup();
        using var _w = world;
        player.Move(mob.PositionX + 3000, mob.PositionY);
        Run(world, 100);
        mob.Target.Should().BeNull("3000 is out of its sight");

        mob.Goto(mob.PositionX + 1500, mob.PositionY, world.Now);
        Run(world, 3000);

        mob.Target.Should().Be(player);
    }

    [Fact]
    public void ADeadPlayerIsNotATarget_AndRespawningInPlaceIsSeen()
    {
        var (world, mob, player) = Setup();
        using var _w = world;
        player.Die();
        player.Move(mob.PositionX + 500, mob.PositionY);
        Run(world, 3000);
        mob.Target.Should().BeNull();
        Run(world, 7000); // to the end of the wait after the death (Game:Restart, 10 s in place)
        mob.Target.Should().BeNull();
        double dx = mob.PositionX - player.PositionX, dy = mob.PositionY - player.PositionY;
        Math.Sqrt(dx * dx + dy * dy).Should().BeLessThan(SIGHT, "it has not walked out of sight in the wait");

        player.Respawn(false);
        player.Dead.Should().BeFalse("the wait is over");
        world.Tick(10);
        mob.Target.Should().BeNull("up on the spot: protected for 5 s (Game:Restart:ProtectSeconds)");
        for (var i = 0; i < 5100; i += 10) world.ServerTick(10); // with the timed events: the affect's end
        player.ReviveProtected.Should().BeFalse();
        mob.Target.Should().Be(player, "alive and 500 away: in the sight");
    }

    [Fact]
    public void RespawnedInPlace_HisOwnHitEndsTheProtection_AStepDoesNot()
    {
        var (world, mob, player) = Setup();
        using var _w = world;
        player.Die();
        player.Move(mob.PositionX + 500, mob.PositionY);
        Run(world, 10_000);
        player.Respawn(false);
        player.ReviveProtected.Should().BeTrue();

        player.Move(mob.PositionX + 400, mob.PositionY);
        Run(world, 100);
        mob.Target.Should().BeNull("a step does not end it");

        mob.Damage(player, EDamageType.NORMAL, 1);
        player.ReviveProtected.Should().BeFalse("his own hit");
        Run(world, 20);
        mob.Target.Should().Be(player);
    }

    [Fact]
    public void RespawnedInPlace_ThenDead_IsNotProtectedAnyMore()
    {
        var (world, _, player) = Setup();
        using var _w = world;
        player.Die();
        Run(world, 10_000);
        player.Respawn(false);
        player.ReviveProtected.Should().BeTrue();

        player.Die();
        player.ReviveProtected.Should().BeFalse("his death ends it");
        Run(world, 10_000);
        player.Respawn(true);
        player.ReviveProtected.Should().BeFalse("in town: none");
    }

    [Fact]
    public void RespawnedInTown_OrWithTheProtectionOff_IsNotProtected()
    {
        var (world, _, player) = Setup();
        using var _w = world;
        player.Die();
        Run(world, 10_000);
        player.Respawn(true);
        player.ReviveProtected.Should().BeFalse("in town");

        using var off = new TickWorld(mobs: 0, players: 1,
            settings: new Dictionary<string, string?> { ["Game:Restart:ProtectSeconds"] = "0" });
        var other = off.Players[0];
        other.Die();
        Run(off, 10_000);
        other.Respawn(false);
        other.Dead.Should().BeFalse();
        other.ReviveProtected.Should().BeFalse("0 turns it off");
    }

    [Fact]
    public void WithSeveralPlayers_ItTakesALivingOneInSight_AndKeepsItsTarget()
    {
        var (world, mob, first) = Setup(players: 3);
        using var _w = world;
        var (dead, second) = (world.Players[1], world.Players[2]);
        dead.Die();
        dead.Move(mob.PositionX + 100, mob.PositionY);
        second.Move(mob.PositionX + 1500, mob.PositionY);
        Run(world, 20);
        mob.Target.Should().Be(second);

        first.Move(mob.PositionX + 200, mob.PositionY); // nearer, but it already has one
        Run(world, 20);
        mob.Target.Should().Be(second);
    }

    /// <summary>
    /// It saw the first player (no hit from him yet) and the second hits it: the hit threw (no damage of its target to
    /// compare with), which skipped its group and the change of target. The one who hurt it takes it once the 3 s
    /// after it saw the first are over
    /// </summary>
    [Fact]
    public void ItSawOne_AndAnotherHitsIt_TheHitterIsTheTarget()
    {
        var (world, mob, seen) = Setup(players: 2);
        using var _w = world;
        var hitter = world.Players[1];
        seen.Move(mob.PositionX + 500, mob.PositionY);
        hitter.Move(mob.PositionX + 600, mob.PositionY);
        Run(world, 20);
        mob.Target.Should().Be(seen);

        var hit = () => mob.Damage(hitter, EDamageType.NORMAL, 100);

        hit.Should().NotThrow();
        mob.Target.Should().Be(seen, "held for 3 s after it saw him");
        Run(world, 3100);
        hit(); // over the highest of this fight once the hold is over
        mob.Target.Should().Be(hitter);
    }

    /// <summary>
    /// A target given without a hit, as a metin stone gives the monsters it calls (StoneBehaviour) its attacker: another
    /// player's hit takes it
    /// </summary>
    [Fact]
    public void GivenATargetWithoutAHit_AnotherPlayersHitTakesIt()
    {
        var (world, mob, given) = Setup(players: 2, aggressive: false);
        using var _w = world;
        var hitter = world.Players[1];
        given.Move(mob.PositionX + 500, mob.PositionY);
        hitter.Move(mob.PositionX + 600, mob.PositionY);
        Run(world, 20);
        mob.Target = given;

        var hit = () => mob.Damage(hitter, EDamageType.NORMAL, 100);

        hit.Should().NotThrow();
        mob.Target.Should().Be(given, "held for 3 s after it was given");
        Run(world, 3100);
        hit(); // over the highest of this fight once the hold is over
        mob.Target.Should().Be(hitter);
    }

    /// <summary>
    /// The target's line of 0 goes with it: a monster that forgets the player it only saw (a command) sees him again,
    /// and is not left awake by a line that nobody fills
    /// </summary>
    [Fact]
    public void ATargetOnlySeen_Forgotten_IsSeenAgain()
    {
        var (world, mob, player) = Setup();
        using var _w = world;
        player.Move(mob.PositionX + 500, mob.PositionY);
        Run(world, 20);
        mob.Target.Should().Be(player);

        mob.Target = null;
        player.Move(mob.PositionX + FAR, mob.PositionY);
        Run(world, 3000);
        mob.Asleep.Should().BeTrue("nobody it remembers");
        player.Move(mob.PositionX + 500, mob.PositionY);
        Run(world, 20);
        mob.Target.Should().Be(player);
    }

    /// <summary>A sight of 0 in the data: the monster never attacks first, and fights back when it is hit (as the classic)</summary>
    [Fact]
    public void WithASightOfZero_ItNeverAttacksFirst_ButFightsBack()
    {
        var (world, mob, player) = Setup();
        using var _w = world;
        mob.Proto.AggressiveSight = 0;
        player.Move(mob.PositionX + 100, mob.PositionY);

        Run(world, 3000);
        mob.Target.Should().BeNull("it does not see anybody");

        mob.Damage(player, EDamageType.NORMAL, 1);
        world.Tick(10);
        mob.Target.Should().Be(player);
    }

    /// <summary>
    /// A target given up (more than 4000 away) with the sight wider than that: not taken again on every tick, and a
    /// player who stays outside 3999 is never a target
    /// </summary>
    [Fact]
    public void AfterGivingUp_ItDoesNotAlternate()
    {
        var (world, mob, player) = Setup();
        using var _w = world;
        mob.Proto.AggressiveSight = 9000;
        var (x, y) = (mob.PositionX, mob.PositionY);
        player.Move(x + 1500, y);
        world.Tick(10);
        mob.Target.Should().Be(player);

        player.Move(x + 4500, y);
        var changes = 0;
        for (var i = 0; i < 300; i++)
        {
            world.Tick(10);
            if (mob.Target is not null) changes++;
        }

        changes.Should().Be(0);
    }

    /// <summary>
    /// The player keeps out of its reach, in its sight: every time it gets near he is somewhere else, on the other side,
    /// so it zigzags around where it started
    /// </summary>
    private static (TickWorld World, MonsterEntity Mob, PlayerEntity Player, int X, int Y) Unreachable(bool hit)
    {
        var (world, mob, player) = Setup();
        var (x, y) = (mob.PositionX, mob.PositionY);
        player.Move(x + 700, y);
        if (hit) mob.Damage(player, EDamageType.NORMAL, 1);
        world.Tick(10);
        mob.Target.Should().Be(player);
        return (world, mob, player, x, y);
    }

    /// <summary>
    /// The player walks away 1000 ahead of the monster, in its sight and out of its reach, until it lets go (at most 40 s);
    /// then he stands where he is. The time it took.
    /// </summary>
    private static int Led(TickWorld world, MonsterEntity mob, PlayerEntity player, int y)
    {
        var px = player.PositionX;
        var i = 0;
        for (; i < 40_000 && (i == 0 || mob.Target is not null); i += 10)
        {
            px = Math.Max(px, mob.PositionX + 1000);
            player.Move(px, y);
            world.Tick(10);
        }

        return i;
    }

    /// <summary>The poison of the target is damage dealt to it: every tick counts as a hit, so the chase is not given up</summary>
    [Fact]
    public void APoisonedMonster_IsNotGivenUpOn_WhileTheTargetsPoisonRuns()
    {
        var (world, mob, player, _, y) = Unreachable(true);
        using var _w = world;
        mob.Health = 1_000_000;
        mob.StartDamageOverTime(EDamageType.POISON, player, 10, 100, TimeSpan.FromSeconds(1)).Should().BeTrue();

        Led(world, mob, player, y).Should().Be(40_000, "no 15 s without a hit: the poison hits every second, where it stands");
        mob.Target.Should().Be(player);
    }

    /// <summary>Ticks until it has no target, at most <paramref name="ms"/>; the time it took</summary>
    private static int Dodge(TickWorld world, MonsterEntity mob, PlayerEntity player, int ms)
    {
        var i = 0;
        for (; i < ms && (i == 0 || mob.Target is not null); i += 10)
        {
            world.Tick(10);
            if (Math.Abs(mob.PositionX - player.PositionX) < 300)
            {
                var side = player.PositionX > mob.PositionX ? -1 : 1;
                player.Move(mob.PositionX + side * 700, mob.PositionY);
            }
        }

        return i;
    }

    /// <summary>
    /// 15 s without a hit and more than 50 m from where it was last hit: it gives up and walks back there, and the
    /// player, who never left its sight, is not taken again on the way (that restarted the two rules, and the player
    /// took the monster where he wanted)
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GivesUpAfterFifteenSeconds_GoesHome_ThenAttacksWhoIsInSight(bool hitFirst)
    {
        var (world, mob, player, x, y) = Unreachable(hitFirst);
        using var _w = world;
        var lost = Led(world, mob, player, y);
        lost.Should().BeInRange(15_000, 15_600, "15 s without a hit, and 50 m from where it was hit");
        mob.Target.Should().BeNull();
        mob.State.Should().Be(EEntityState.MOVING, "home is not where it is");
        player.Move(x + 1000, y); // still, in the sight of the monster and of its home
        for (var i = 0; i < 2500 && mob.Target is null; i++)
        {
            world.Tick(10);
            if (mob.Target is null && mob.PositionX != x) mob.State.Should().Be(EEntityState.MOVING, "it is walking home");
        }

        mob.Target.Should().Be(player, "at home with the player in sight");
        (mob.PositionX, mob.PositionY).Should().Be((x, y), "and it got home before");
    }

    /// <summary>The player left in the middle of the way, out of the sight of the spawn: nobody to take at home</summary>
    [Fact]
    public void HomeWithNobodyInSight_ItStaysThere()
    {
        var (world, mob, player, x, y) = Unreachable(false);
        using var _w = world;
        Led(world, mob, player, y).Should().BeLessThan(40_000);
        mob.Target.Should().BeNull();

        player.Move(x + 3000, y);
        Run(world, 25_000);

        (mob.PositionX, mob.PositionY).Should().Be((x, y));
        mob.Target.Should().BeNull();
    }

    [Fact]
    public void AHitOnTheWayHome_TurnsItAround()
    {
        var (world, mob, player, x, y) = Unreachable(false);
        using var _w = world;
        Led(world, mob, player, y).Should().BeLessThan(40_000);
        mob.Target.Should().BeNull();
        mob.State.Should().Be(EEntityState.MOVING);

        mob.Damage(player, EDamageType.NORMAL, 1);
        world.Tick(10);

        mob.Target.Should().Be(player);
    }

    /// <summary>
    /// A player who walks away at the monster's own pace, always at reach: 15 s later, 7500 from where it started, it
    /// gives up (before: it never gave up, having never been hit)
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AWalkingPlayerTakesItNowhereForever(bool hitFirst)
    {
        var (world, mob, player) = Setup();
        using var _w = world;
        var (x, y) = (mob.PositionX, mob.PositionY);
        player.Move(x + 1000, y);
        if (hitFirst) mob.Damage(player, EDamageType.NORMAL, 1);
        world.Tick(10);
        mob.Target.Should().Be(player);

        var px = x + 1000;
        for (var i = 0; i < 1500 + 100; i++)
        {
            px = Math.Max(px, mob.PositionX + 1000); // 1000 ahead of it, out of reach, in the sight
            player.Move(px, y);
            world.Tick(10);
        }

        mob.Target.Should().BeNull("15 s without a hit and out of reach");
        var from = mob.PositionX;
        player.Move(x - 3000, y); // and he stops following
        Run(world, 25_000);
        mob.PositionX.Should().BeLessThan(from, "it goes back");
        Math.Abs(mob.PositionX - x).Should().BeLessThan(10);
    }

    /// <summary>
    /// Classic: out of reach is no reason for a monster that can move. A player who keeps dodging near its place for a
    /// minute is still its target: it is neither 50 m from where it was hit nor was its target 40 m away
    /// </summary>
    [Fact]
    public void ADodgingPlayerNearItsPlace_NeverMakesAMovingMonsterGiveUp()
    {
        var (world, mob, player, _, _) = Unreachable(true);
        using var _w = world;
        Dodge(world, mob, player, 60_000).Should().Be(60_000);
        mob.Target.Should().Be(player);
    }

    /// <summary>One that cannot move gives up after 15 s with the target out of its reach, and stays where it stands</summary>
    [Fact]
    public void ThatCannotMove_GivesUpAfterFifteenSecondsOutOfReach_AndStays()
    {
        var wall = int.MaxValue;
        var (world, mob, player) = Setup(aggressive: false, ground: at => at.X >= (uint)wall ? EMapAttributes.BLOCK : EMapAttributes.NONE);
        using var _w = world;
        mob.Proto.MoveSpeed = 0;
        var (x, y) = (mob.PositionX, mob.PositionY);
        player.Move(x + 700, y);
        wall = x + 300; // after he stands there: a way to him that it cannot take
        mob.Damage(player, EDamageType.NORMAL, 1);
        world.Tick(10);
        mob.Target.Should().Be(player);
        Run(world, 14_000);
        mob.Target.Should().Be(player, "not yet 15 s");
        Run(world, 2_000);
        mob.Target.Should().BeNull();
        (mob.PositionX, mob.PositionY).Should().Be((x, y));
    }

    /// <summary>
    /// The last hit is where it stood when hit, not where it was born: led away, hit once, led on for 15 s it walks back to
    /// that place
    /// </summary>
    [Fact]
    public void ItWalksBackToWhereItWasLastHit_NotToWhereItWasBorn()
    {
        var (world, mob, player) = Setup();
        using var _w = world;
        var (x, y) = (mob.PositionX, mob.PositionY);
        player.Move(x + 1000, y);
        world.Tick(10);
        var px = x + 1000;
        for (var i = 0; i < 800; i++) // 8 s, 8000 units on
        {
            px = Math.Max(px, mob.PositionX + 1000);
            player.Move(px, y);
            world.Tick(10);
        }

        mob.Target.Should().Be(player, "15 s have not passed");
        var hitX = mob.PositionX;
        hitX.Should().BeGreaterThan(x + 2000);
        mob.Damage(player, EDamageType.NORMAL, 1);
        Led(world, mob, player, y).Should().BeInRange(15_000, 15_600);
        var gone = mob.TargetPositionX;
        gone.Should().BeInRange(hitX - 50, hitX + 50, "back to where it was hit, not to its birth place at " + x);
    }

    /// <summary>
    /// Given up after 15 s, the monster takes the next one who hit it; one 40 m away or more is forgotten as well, and it walks back all the same
    /// </summary>
    [Fact]
    public void GivenUp_WithTheNextAttackerTooFar_ItStillWalksBack()
    {
        var (world, mob, player) = Setup(players: 2, aggressive: false);
        using var _w = world;
        var other = world.Players[1];
        var (x, y) = (mob.PositionX, mob.PositionY);
        player.Move(x + 700, y);
        other.Move(x + 700, y);
        mob.Damage(player, EDamageType.NORMAL, 100);
        mob.Damage(other, EDamageType.NORMAL, 1);
        world.Tick(10);
        mob.Target.Should().Be(player);
        other.Move(x - 9000, y);

        Led(world, mob, player, y).Should().BeLessThan(40_000);

        mob.Target.Should().BeNull();
        mob.State.Should().Be(EEntityState.MOVING, "it walks back");
        mob.TargetPositionX.Should().Be(x);
    }

    /// <summary>
    /// The 5000 rule alone: with the 15 s long gone the monster goes on after him, and lets go when it is 5000 from where it was
    /// last hit, not before and not later
    /// </summary>
    [Fact]
    public void WithTheTimeOver_ItGivesUpAtFiveThousandFromTheLastHit()
    {
        var (world, mob, player, x, y) = Unreachable(true);
        using var _w = world;
        Dodge(world, mob, player, 20_000).Should().Be(20_000, "near the place of the hit the time alone changes nothing");

        Led(world, mob, player, y).Should().BeLessThan(40_000);

        MathUtils.Distance(mob.PositionX, mob.PositionY, x, y).Should().BeInRange(5000, 5100);
    }

    /// <summary>
    /// Two attackers, one after the other: the 15 s and the place count from the last hit, whoever gave it, also when the
    /// monster stays after the first. Then it lets go of both and walks back to where the second hit it
    /// </summary>
    [Fact]
    public void WithTwoAttackers_TheLastHitOfEitherCounts()
    {
        var (world, mob, first) = Setup(players: 2, aggressive: false);
        using var _w = world;
        var second = world.Players[1];
        mob.Health = 100_000_000;
        var y = mob.PositionY;
        int LedByBoth(int ms)
        {
            var i = 0;
            for (; i < ms && mob.Target is not null; i += 10)
            {
                first.Move(Math.Max(first.PositionX, mob.PositionX + 1000), y); // both 1000 ahead of it, out of reach
                second.Move(first.PositionX, y);
                world.Tick(10);
            }

            return i;
        }

        first.Move(mob.PositionX + 1000, y);
        mob.Damage(first, EDamageType.NORMAL, 1_000_000);
        world.Tick(10);
        LedByBoth(10_000).Should().Be(10_000);
        var hitX = mob.PositionX;
        mob.Damage(second, EDamageType.NORMAL, 1);
        world.Tick(10);
        mob.Target.Should().Be(first, "the weaker hit does not take it from him");

        LedByBoth(40_000).Should().BeInRange(15_000, 15_600, "from the hit of the second, 10 s after the first's");
        mob.State.Should().Be(EEntityState.MOVING);
        mob.TargetPositionX.Should().BeInRange(hitX - 50, hitX + 50, "back to where the second hit it");
    }

    /// <summary>A target 40 m away is forgotten at once and the monster stays where it is: it does not walk home</summary>
    [Fact]
    public void ATargetFortyMetresAway_IsForgotten_AndItStaysWhereItIs()
    {
        var (world, mob, player) = Setup();
        using var _w = world;
        mob.Proto.AggressiveSight = 9000;
        var (x, y) = (mob.PositionX, mob.PositionY);
        player.Move(x + 1500, y);
        world.Tick(10);
        mob.Target.Should().Be(player);
        Run(world, 500); // it goes after him
        var at = (mob.PositionX, mob.PositionY);
        player.Move(mob.PositionX + 4200, y);
        mob.Target.Should().Be(player);
        Run(world, 100);
        mob.Target.Should().BeNull();
        for (var i = 0; i < 2_000 && mob.State == EEntityState.MOVING; i++) world.Tick(10); // it ends the step it was on
        at = (mob.PositionX, mob.PositionY);
        Run(world, 8_000);
        (mob.PositionX, mob.PositionY).Should().Be(at, "no walk home");
        Math.Abs(at.Item1 - x).Should().BeGreaterThan(300, "it did not go back to where it was born");
    }

    /// <summary>
    /// In a group only the leader (the first alive) decides: the follower, hit by the same player, keeps the target until
    /// the leader lets go, then forgets it and, being more than 10 m from the leader, goes to it
    /// </summary>
    [Fact]
    public void InAGroup_OnlyTheLeaderGivesUp_TheFollowerGoesToIt()
    {
        var (world, leader, player) = Setup(mobs: 2);
        using var _w = world;
        var follower = world.Monsters[1];
        var group = new Pallasite.Game.World.MonsterGroup();
        foreach (var m in world.Monsters) ((Pallasite.Game.World.Map)m.Map!).Join(group, m);
        follower.Move(leader.PositionX, leader.PositionY + 1500); // 15 m behind the leader
        var (x, y) = (leader.PositionX, leader.PositionY);
        player.Move(x + 1000, y);
        leader.Damage(player, EDamageType.NORMAL, 1);
        world.Tick(10);
        follower.Target.Should().Be(player, "the leader's hit gave it a share");

        var lost = Led(world, leader, player, y);
        lost.Should().BeInRange(15_000, 15_600);
        world.Tick(10); // the follower follows the leader's state on its next update
        follower.Target.Should().BeNull("the leader let go");
        follower.State.Should().Be(EEntityState.MOVING, "more than 10 m from its leader");
    }

    /// <summary>
    /// The follower sees a player outside its leader's sight: the group takes him as one, once. The follower does not let him go at its next
    /// update (the leader had none) to take him again, over and over
    /// </summary>
    [Fact]
    public void AFollowerThatSeesAPlayerTheLeaderDoesNot_GivesHimToTheLeader_OneChaseNoStartAndStop()
    {
        var (world, leader, player) = Setup(mobs: 2);
        using var _w = world;
        var follower = world.Monsters[1];
        var group = new Pallasite.Game.World.MonsterGroup();
        foreach (var m in world.Monsters) ((Pallasite.Game.World.Map)m.Map!).Join(group, m);
        var (x, y) = (leader.PositionX, leader.PositionY);
        follower.Move(x, y + 1500);

        player.Move(x, y + 3000); // 15 m from the follower, 30 m from the leader: sight is 20 m

        var starts = 0;
        var had = false;
        for (var i = 0; i < 300; i++)
        {
            world.Tick(10);
            var has = follower.Target is not null;
            if (has && !had) starts++;
            had = has;
        }

        starts.Should().Be(1, "one chase");
        follower.Target.Should().Be(player);
        leader.Target.Should().Be(player, "the group attacks as one");
    }

    private static void MoveAway(MonsterEntity mob, int dx) => mob.Move(mob.PositionX + dx, mob.PositionY);

    /// <summary>
    /// A monster led far from its birth place and left alone comes back by itself: the leash of the random steps (<c>Aggro:WanderRadius</c>,
    /// 1500 by default) walks it in at its next step, 10 to 20 s later
    /// </summary>
    [Fact]
    public void ALedAwayMonsterLeftAlone_ComesBackNearItsBirthPlace_ByTheLeash()
    {
        var (world, mob, _) = Setup(aggressive: false);
        using var _w = world;
        var (x, y) = (mob.PositionX, mob.PositionY);
        MoveAway(mob, 6000);

        Run(world, 60_000);

        MathUtils.Distance(mob.PositionX, mob.PositionY, x, y).Should().BeLessThanOrEqualTo(new Pallasite.Game.Extensions.AggroOptions().WanderRadius);
    }

    [Fact]
    public void ALedAwayFollowerLeftAlone_ComesBackToo()
    {
        var (world, leader, _) = Setup(aggressive: false, mobs: 2);
        using var _w = world;
        var follower = world.Monsters[1];
        var group = new Pallasite.Game.World.MonsterGroup();
        foreach (var m in world.Monsters) ((Pallasite.Game.World.Map)m.Map!).Join(group, m);
        var (fx, fy) = (follower.PositionX, follower.PositionY);
        MoveAway(leader, 6000);
        MoveAway(follower, 6000);

        Run(world, 60_000);

        MathUtils.Distance(follower.PositionX, follower.PositionY, fx, fy).Should().BeLessThanOrEqualTo(new Pallasite.Game.Extensions.AggroOptions().WanderRadius);
    }

    /// <summary>A monster hitting a player who stays at reach does not give up for no reason</summary>
    [Fact]
    public void HittingAStillPlayerInReach_ItDoesNotGiveUp()
    {
        var (world, mob, player) = Setup();
        using var _w = world;
        player.Move(mob.PositionX + 100, mob.PositionY);
        Run(world, 40_000);
        mob.Target.Should().Be(player);
        player.Health.Should().BeLessThan(int.MaxValue);
    }

    [Fact]
    public void ARunningAwayCoward_DoesNotTurnAround()
    {
        var (world, mob, player) = Setup();
        using var _w = world;
        var ai = (SimpleBehaviour)mob.Behaviour!;
        ai.IsCoward = true;
        player.Move(mob.PositionX + 3000, mob.PositionY);
        mob.Damage(player, EDamageType.NORMAL, 1); // hit from afar: it flees
        Run(world, 500);
        mob.Target.Should().BeNull();
        player.Move(mob.PositionX + 500, mob.PositionY);
        Run(world, 500);
        mob.Target.Should().BeNull("it runs from who hit it");
    }

    [Fact]
    public void TheEdgeOfTheView_IsNoLongerATargetThatSendsItHome()
    {
        var (world, mob, player) = Setup();
        using var _w = world;
        var (x, y) = (mob.PositionX, mob.PositionY);
        player.Move(x + 9900, y);
        world.Tick(10);
        mob.NearbyEntities.Count.Should().Be(1);
        mob.Target.Should().BeNull();
        mob.State.Should().Be(EEntityState.IDLE);
        (mob.PositionX, mob.PositionY).Should().Be((x, y));
    }
}
