using AwesomeAssertions;
using NSubstitute;
using Pallasite.API.Core.Timekeeping;
using Pallasite.API;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.World.AI;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Entities;
using Pallasite.Core.Utils;
using Pallasite.Game.World;
using Pallasite.Game.World.AI;
using Pallasite.Game.World.Entities;
using Pallasite.Tests;

namespace Game.Tests;

/// <summary>
/// S2-02: a monster standing idle is not updated until its next random step or until something happens to it. Nothing
/// a player can see changes: <see cref="NothingDiffersFromAWorldThatNeverSleeps"/> compares every tick.
/// </summary>
public class SleepingMonsterTests
{
    private const int FAR = 100_000; // from the monsters' centre: out of every view

    private static void Run(TickWorld world, int ms)
    {
        for (var i = 0; i < ms; i += 10) world.Tick(10);
    }

    /// <summary>One monster that sleeps, and one player out of its view</summary>
    private static (TickWorld World, MonsterEntity Mob, PlayerEntity Player) Asleep(bool aggressive = false)
    {
        var world = new TickWorld(mobs: 1, players: 1, spreadMobs: true, dice: new Random(1));
        var mob = world.Monsters[0];
        var player = world.Players[0];
        ((SimpleBehaviour)mob.Behaviour!).IsAggressive = aggressive;
        player.Health = int.MaxValue;
        player.Move(mob.PositionX + FAR, mob.PositionY);
        Run(world, 20);
        mob.Target = null; // whatever it saw at the start
        Run(world, 1000);
        mob.NearbyEntities.Count.Should().Be(0);
        mob.Asleep.Should().BeTrue("it stands idle, with nobody near");
        return (world, mob, player);
    }

    /// <summary>
    /// The same dice and the same players in two worlds, in one of them every monster kept awake as before S2-02:
    /// after every tick each monster is in the same place, state and health, with the same target. In it: random steps
    /// near and far, a player walking through, one hitting and leaving in the middle of the chase, a death and back.
    /// </summary>
    /// <param name="lateMs">How long every 50th tick takes to come (S1-146): below the 500 ms the server clamps</param>
    [Theory]
    [InlineData(10)]
    [InlineData(490)]
    public void NothingDiffersFromAWorldThatNeverSleeps(int lateMs)
    {
        const int MOBS = 100, TICKS = 12_000; // two minutes
        using var sleeping = new TickWorld(MOBS, players: 2, spreadMobs: true, dice: new Random(7));
        using var awake = new TickWorld(MOBS, players: 2, spreadMobs: true, dice: new Random(7));
        (TickWorld World, IReadOnlyList<MonsterEntity> Mobs)[] both =
            [(sleeping, sleeping.Monsters), (awake, awake.Monsters)];
        foreach (var (world, mobs) in both)
        {
            for (var i = 0; i < MOBS; i++)
            {
                var ai = (SimpleBehaviour)mobs[i].Behaviour!;
                ai.IsAggressive = i % 3 == 0;
                ai.IsCoward = i % 3 == 1;
            }

            foreach (var player in world.Players) player.Health = int.MaxValue;
        }

        int slept = 0, moved = 0, fought = 0;
        for (var tick = 0; tick < TICKS; tick++)
        {
            foreach (var (world, mobs) in both)
            {
                if (world == awake)
                {
                    foreach (var mob in mobs) mob.Wake();
                }

                var walker = world.Players[0];
                var fighter = world.Players[1];
                // one walks in a circle that goes in and out of the monsters' views; the other comes, hits and leaves
                var angle = tick / 1500d;
                walker.Move(62_100 + (int)(20_000 * Math.Cos(angle)), 82_100 + (int)(20_000 * Math.Sin(angle)));
                var victim = mobs[tick / 1000 * 7 % MOBS];
                if (tick % 1000 == 400) fighter.Move(victim.PositionX + 300, victim.PositionY);
                if (tick % 1000 is 410 or 450) victim.Damage(fighter, EDamageType.NORMAL, 10);
                if (tick % 1000 == 700) fighter.Move(62_100 + FAR, 62_100);
                if (tick == 5000) mobs[50].Damage(fighter, EDamageType.NORMAL, 1_000_000); // dies far from everyone
                world.Tick(tick % 50 == 49 ? lateMs : 10);
            }

            for (var i = 0; i < MOBS; i++)
            {
                var (a, b) = (both[0].Mobs[i], both[1].Mobs[i]);
                if (a.Asleep) slept++;
                if (a.State == EEntityState.MOVING) moved++;
                if (a.Target is not null) fought++;
                if (See(a) != See(b)) See(a).Should().Be(See(b), "monster {0} at tick {1}", i, tick);
            }
        }

        slept.Should().BeGreaterThan(MOBS * TICKS / 3, "or this compares nothing");
        moved.Should().BePositive();
        fought.Should().BePositive();
        both[0].Mobs[50].Map.Should().BeNull("the dead one left the map");
        sleeping.Connections.Select(c => c.Sent).Should().Equal(awake.Connections.Select(c => c.Sent));
        (sleeping.LoggedErrors + awake.LoggedErrors).Should().Be(0, "{0}", string.Join(" | ", sleeping.FirstErrors));

        static (int, int, float, EEntityState, long, bool, uint?, bool, int) See(MonsterEntity m) => (m.PositionX,
            m.PositionY, m.Rotation, m.State, m.Health, m.Dead, m.Target?.Vid, m.Map is null, m.NearbyEntities.Count);
    }

    [Fact]
    public void FarFromEveryone_ItSleepsBetweenItsRandomSteps()
    {
        var (world, mob, _) = Asleep();
        using var _w = world;
        var (x, y) = (mob.PositionX, mob.PositionY);

        Run(world, 25_000); // the step is 10-20 s after the last one, and takes less than 2 s

        (mob.PositionX, mob.PositionY).Should().NotBe((x, y), "it still wanders with nobody near");
        mob.Asleep.Should().BeTrue("the step is over");
    }

    /// <summary>
    /// S1-146: the server stopped for a minute and its next tick counts 500 ms: every step due meanwhile comes on that
    /// tick, once for each monster and not once for each missed interval, and then they sleep again
    /// </summary>
    [Fact]
    public void AfterALongPause_EachStepDueComesOnceAndTheySleepAgain()
    {
        using var world = new TickWorld(100, players: 1, spreadMobs: true, dice: new Random(3));
        Run(world, 5000); // before the first random step (10-20 s)
        var mobs = world.Monsters;
        mobs.Should().OnlyContain(m => m.Asleep);

        world.ServerTick(60_000);

        mobs.Should().OnlyContain(m => m.State == EEntityState.MOVING && m.MovementStart == world.Now);
        var paused = world.Now;
        Run(world, 2000); // the longest step is 700 units, at 500 a second
        mobs.Should().OnlyContain(m => m.Asleep);
        Run(world, 7900);
        mobs.Should().OnlyContain(m => m.MovementStart == paused, "the next step is 10-20 s after it");
        Run(world, 14_000);
        mobs.Should().OnlyContain(m => m.MovementStart != paused, "and it comes");
        world.LoggedErrors.Should().Be(0);
    }

    public enum Arrival { Teleported, EnteringTheMap }

    /// <summary>A login and a warp are the same to the map: the player enters it (after the warp, on a new connection)</summary>
    [Theory]
    [InlineData(Arrival.Teleported)]
    [InlineData(Arrival.EnteringTheMap)]
    public void APlayerComesIntoView_ItWakesAndComes(Arrival arrival)
    {
        var (world, mob, player) = Asleep(aggressive: true);
        using var _w = world;
        var near = mob.PositionX + 1500; // inside the aggressive sight (2000)
        switch (arrival)
        {
            case Arrival.Teleported:
                player.Move(near, mob.PositionY);
                break;
            case Arrival.EnteringTheMap:
                var game = player.Map!.World;
                game.DespawnEntity(player);
                world.Tick(10);
                player.PositionX = near;
                game.SpawnEntity(player);
                break;
        }

        var from = mob.PositionX;
        Run(world, 500);

        mob.Target.Should().Be(player);
        mob.PositionX.Should().BeGreaterThan(from, "it runs to the player");
    }

    /// <summary>
    /// A player walking comes into view at 10 000, far past the aggressive sight: the monster wakes for nothing (it has
    /// no one to look at) and stays where it is, instead of going back to the spawn for a target it never had
    /// </summary>
    [Fact]
    public void APlayerWalksIntoView_ItHasNoTargetYet()
    {
        var (world, mob, player) = Asleep(aggressive: true);
        using var _w = world;
        var (x, y) = (mob.PositionX, mob.PositionY);

        for (var px = mob.PositionX + 10_050; mob.NearbyEntities.Count == 0; px -= 5)
        {
            player.Move(px, mob.PositionY);
            world.Tick(10);
        }

        mob.Target.Should().BeNull();
        mob.State.Should().Be(EEntityState.IDLE);
        (mob.PositionX, mob.PositionY).Should().Be((x, y));
    }

    [Fact]
    public void InAFightOrRememberingWhoHitIt_ItStaysAwake()
    {
        var (world, mob, player) = Asleep();
        using var _w = world;
        player.Move(mob.PositionX + 100, mob.PositionY);
        mob.Damage(player, EDamageType.NORMAL, 10);

        for (var i = 0; i < 500; i++)
        {
            world.Tick(10);
            mob.Asleep.Should().BeFalse("it fights");
        }

        // out of the fight, the damage still on its list
        mob.Target = null;
        Run(world, 1000);
        mob.State.Should().Be(EEntityState.IDLE);
        mob.Asleep.Should().BeFalse();
    }

    /// <summary>
    /// The target leaves the map: the monster forgets it and does not walk straight home (the classic does not either); it stops and falls asleep
    /// where it stands
    /// </summary>
    [Fact]
    public void TheLastPlayerLeavesInTheMiddleOfAChase_ItForgetsAndSleepsWhereItStands()
    {
        var (world, mob, player) = Asleep();
        using var _w = world;
        var (x, y) = (mob.PositionX, mob.PositionY);
        player.Move(x + 3000, y);
        mob.Damage(player, EDamageType.NORMAL, 10);
        Run(world, 2000);
        mob.PositionX.Should().BeGreaterThan(x + 500, "it chases");
        mob.State.Should().Be(EEntityState.MOVING);

        player.Map!.World.DespawnEntity(player);
        Run(world, 200);
        mob.NearbyEntities.Count.Should().Be(0);
        mob.Target.Should().BeNull("the target is gone");
        Run(world, 3000);

        mob.PositionX.Should().BeGreaterThan(x + 500, "it did not go back at once");
        for (var i = 0; i < 3000 && !mob.Asleep; i++) Run(world, 10);
        mob.Asleep.Should().BeTrue("it falls asleep");
    }

    /// <summary>
    /// It is not stuck far from home: asleep or not, with nobody near its random steps (the leash, 1500 by default) bring it inside again, and
    /// it sleeps once more
    /// </summary>
    [Fact]
    public void ALedAwayMonsterWithNobodyNear_StillComesHomeByItsRandomSteps_ThenSleeps()
    {
        var (world, mob, player) = Asleep();
        using var _w = world;
        var (x, y) = (mob.PositionX, mob.PositionY);
        player.Map!.World.DespawnEntity(player);
        Run(world, 200);
        mob.Move(x + 6000, y);
        Run(world, 1000);
        mob.Asleep.Should().BeTrue("far from home, and asleep until its next step");

        Run(world, 60_000);

        MathUtils.Distance(mob.PositionX, mob.PositionY, x, y).Should().BeLessThanOrEqualTo(new Pallasite.Game.Extensions.AggroOptions().WanderRadius, "the leash walked it back");
        for (var i = 0; i < 3000 && !mob.Asleep; i++) Run(world, 10);
        mob.Asleep.Should().BeTrue("it sleeps again");
    }

    [Fact]
    public void KilledAsleep_ItLeavesTheMapOnTime()
    {
        var (world, mob, player) = Asleep();
        using var _w = world;

        mob.Die();
        Run(world, 4900);
        mob.Map.Should().NotBeNull();
        Run(world, 200);

        mob.Map.Should().BeNull("a corpse stays 5 s");
        player.Map.Should().NotBeNull();
    }

    /// <summary>A command (or a plugin) sends it somewhere</summary>
    [Fact]
    public void SentSomewhereAsleep_ItGoes()
    {
        var (world, mob, _) = Asleep();
        using var _w = world;
        var (x, y) = (mob.PositionX + 400, mob.PositionY);

        mob.Goto(x, y, world.Now);
        Run(world, 1000);

        (mob.PositionX, mob.PositionY).Should().Be((x, y));
    }

    /// <summary>A knockback (Sync), a command: the map follows it to its new place without waking it</summary>
    [Fact]
    public void MovedAsleep_ThePlayersThereSeeIt()
    {
        var (world, mob, player) = Asleep();
        using var _w = world;

        mob.Sync(player.PositionX + 500, player.PositionY);
        world.Tick(10);
        player.Move(player.PositionX + 10, player.PositionY); // views change when a player moves
        world.Tick(10);

        mob.PositionChanged.Should().BeFalse("the map took it to its new place");
        player.NearbyEntities.Contains(mob).Should().BeTrue();
    }

    /// <summary>A command (/transfer), a push: as <see cref="MovedAsleep_ThePlayersThereSeeIt"/>, by the other way</summary>
    [Fact]
    public void MovedByMoveAsleep_ItIsVisitedOnceAndSleepsOn()
    {
        var (world, mob, player) = Asleep();
        using var _w = world;
        mob.Visited.Should().BeFalse();

        mob.Move(player.PositionX + 500, player.PositionY);
        mob.Visited.Should().BeTrue();
        world.Tick(10);
        mob.Visited.Should().BeFalse();
        player.Move(player.PositionX + 10, player.PositionY); // views change when a player moves
        world.Tick(10);

        mob.PositionChanged.Should().BeFalse("the map took it to its new place");
        player.NearbyEntities.Contains(mob).Should().BeTrue();
    }

    /// <summary>The poison bites on its own list, not in a visit: the bite wakes it and it goes for whoever poisoned it</summary>
    [Fact]
    public void PoisonedAsleep_ItWakesWithTheBite()
    {
        var (world, mob, player) = Asleep();
        using var _w = world;
        ComeNear(world, mob, player);
        mob.StartDamageOverTime(EDamageType.POISON, player, 5, 3, TimeSpan.FromSeconds(1));
        mob.Asleep.Should().BeTrue("nothing hurt it yet");
        mob.Visited.Should().BeFalse();
        var life = mob.Health;

        for (var i = 0; i < 200 && mob.Health == life; i++) world.ServerTick(10);

        mob.Health.Should().BeLessThan(life);
        mob.Visited.Should().BeTrue();
        mob.Target.Should().Be(player);
        Run(world, 200);
        mob.State.Should().Be(EEntityState.MOVING, "it goes for him");
    }

    /// <summary>Its hit comes back on it (the hit of a skill that lands when it already sleeps)</summary>
    [Fact]
    public void ReflectedOnAsleep_ItWakes()
    {
        var (world, mob, player) = Asleep();
        using var _w = world;
        ComeNear(world, mob, player);
        player.AddAffect(300, EApplyType.REFLECT_MELEE, 100, 0, 600, 0);
        var life = mob.Health;

        player.Damage(mob, EDamageType.NORMAL, 100);
        mob.Health.Should().BeLessThan(life);
        mob.Visited.Should().BeTrue();
        mob.Target.Should().Be(player);
        Run(world, 200);
        mob.State.Should().Be(EEntityState.MOVING, "it goes for him");
    }

    /// <summary>Near enough to be chased; the monster is a peaceful one and sleeps on</summary>
    private static void ComeNear(TickWorld world, MonsterEntity mob, PlayerEntity player)
    {
        player.Move(mob.PositionX + 2500, mob.PositionY);
        Run(world, 1000);
        mob.Asleep.Should().BeTrue();
        mob.Visited.Should().BeFalse();
    }

    /// <summary>
    /// The third of five wakes the others in the middle of the walk, the last one first: those after it act in this tick, those before it in the next, each
    /// once and in the order they entered the map
    /// </summary>
    [Fact]
    public void WokenInTheMiddleOfTheWalk_EachIsVisitedOnceAndInOrder()
    {
        using var world = new TickWorld(mobs: 5, players: 0, spreadMobs: true, dice: new Random(1));
        var map = (Map)world.World.GetMapAt(0, 0)!;
        var mobs = world.Monsters;
        var visited = new List<int>();
        for (var i = 0; i < mobs.Count; i++) mobs[i].Behaviour = new Noted(world.Get<IMonsterManager>(), i, visited);
        Run(world, 5000);
        mobs.Should().OnlyContain(m => m.Asleep && !m.Visited);
        ((Noted)mobs[2].Behaviour!).Then = () =>
        {
            foreach (var i in new[] { 4, 3, 1, 0 }) mobs[i].Wake();
        };
        visited.Clear();
        var before = map.Visits;

        mobs[2].Wake();
        world.Tick(10);
        visited.Should().Equal(2, 3, 4);
        world.Tick(10);
        visited.Should().Equal(2, 3, 4, 0, 1);
        world.Tick(10);

        visited.Should().HaveCount(5);
        (map.Visits - before).Should().Be(5);
    }

    /// <summary>A monster like the others that notes its visits, and does something once in the next one</summary>
    private sealed class Noted(IMonsterManager monsters, int number, List<int> visited) : SimpleBehaviour(monsters, new Random(number)), IBehaviour
    {
        public Action? Then { get; set; }

        void IBehaviour.Update(TickContext ctx)
        {
            visited.Add(number);
            Update(ctx);
            var then = Then;
            Then = null;
            then?.Invoke();
        }
    }

    [Fact]
    public void GivenAnotherBehaviourAsleep_ItWakesForIt()
    {
        var (world, mob, _) = Asleep();
        using var _w = world;
        var other = Substitute.For<IBehaviour>();

        mob.Behaviour = other;
        world.Tick(10);

        other.Received(1).Init(mob);
    }
}
