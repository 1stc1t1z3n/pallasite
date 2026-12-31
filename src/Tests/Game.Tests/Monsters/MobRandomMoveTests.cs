using AwesomeAssertions;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Core.Timekeeping;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.World;
using Pallasite.Game.Extensions;
using Pallasite.Game.World.AI;

namespace Game.Tests;

/// <summary>
/// A mob's random step that lands off the map is refused (the original finds no sectree there),
/// instead of throwing in Coordinates for a negative destination or walking out past the far edge.
/// </summary>
public class MobRandomMoveTests
{
    private const int MAP_SIZE = 25600; // one map unit, the map at the origin

    // the dice (S1-81): the step's angle as given (0 = +Y, 90 = +X: sin/cos), the longest step (700), the shortest wait
    private static FixedRandom Dice(int angle) => new((min, max) => (min, max) switch
    {
        (0, 360) => angle,
        _ => max == MOVE_MAX_EXCLUSIVE ? max - 1 : min,
    });

    private const int MOVE_MAX_EXCLUSIVE = 701;

    [Theory]
    [InlineData(100, 100, 225)] // next to the origin, stepping towards negative X and Y
    [InlineData(MAP_SIZE - 100, MAP_SIZE - 100, 45)] // next to the far corner, stepping past the edge
    [InlineData(100, MAP_SIZE - 100, 315)] // the other corners
    [InlineData(MAP_SIZE - 100, 100, 135)]
    public void RandomStepOffTheMapIsRefused(int x, int y, int angle)
    {
        var (ai, destinations) = Mob(x, y, Dice(angle));

        // every attempt (16 per move) lands off the map: the mob stays where it is, without an exception
        Tick(ai, 5).Should().NotThrow();
        destinations.Should().BeEmpty();
    }

    [Fact]
    public void RandomStepOnTheMapIsTaken()
    {
        var (ai, destinations) = Mob(100, 100, Dice(45));

        Tick(ai, 1)();

        // 700 units at 45 degrees: +494.97 on both axes, truncated
        destinations.Should().Equal((594, 594));
    }

    /// <summary>
    /// A mob in a fight does not wander: the random step is for an idle mob with no target, as the original's
    /// idle state. It wandered mid-fight every 10-20 s before, up to 700 units away from the one hitting it (whose hits
    /// were then out of reach: the flaky E2E kills)
    /// </summary>
    [Fact]
    public void AMobWithATarget_DoesNotWander()
    {
        var (ai, destinations) = Mob(100, 100, Dice(45), attackRange: 150, withTarget: true);

        Tick(ai, 5)();

        destinations.Should().BeEmpty("it stands next to its target, attacking");
    }

    /// <summary>
    /// A monster that strolls with no target keeps round the place where it was put: each step started from where it stood, and in time it drifted
    /// away (43 cells in minutes), so a floor that needs it could not end
    /// </summary>
    [Fact]
    public void AStrollingMob_StaysWithinTheRadiusOfItsPlace_AfterManySteps()
    {
        var (ai, destinations) = Mob(12_800, 12_800, new Random(7), follow: true, wanderRadius: 1500);

        Tick(ai, 2_000)();

        destinations.Should().HaveCountGreaterThan(1_000, "it kept strolling");
        destinations.Should().OnlyContain(d => Math.Sqrt(Math.Pow(d.X - 12_800, 2) + Math.Pow(d.Y - 12_800, 2)) <= 1500.5);
    }

    [Fact]
    public void AMobLedAway_StrollsBackIn_AndWithNoRadiusItDriftsAsBefore()
    {
        var (led, ledDestinations) = Mob(12_800, 12_800, new Random(3), follow: true, wanderRadius: 1500);
        var (free, freeDestinations) = Mob(12_800, 12_800, new Random(3), follow: true, wanderRadius: 0);

        Tick(led, 2_000)();
        Tick(free, 2_000)();

        ledDestinations.Max(d => Math.Abs(d.X - 12_800) + Math.Abs(d.Y - 12_800)).Should().BeLessThanOrEqualTo(2_200);
        freeDestinations.Max(d => Math.Abs(d.X - 12_800) + Math.Abs(d.Y - 12_800)).Should().BeGreaterThan(3_000, "with no limit it drifts away, as it did");
    }

    private static (SimpleBehaviour Ai, List<(int X, int Y)> Destinations) Mob(int x, int y, Random dice,
        int attackRange = 0, bool withTarget = false, bool follow = false, int wanderRadius = 1500)
    {
        var (cx, cy) = (x, y);
        var map = Substitute.For<IMap>();
        map.IsPositionInside(Arg.Any<int>(), Arg.Any<int>())
            .Returns(c => c.ArgAt<int>(0) is >= 0 and < MAP_SIZE && c.ArgAt<int>(1) is >= 0 and < MAP_SIZE);
        var mob = Substitute.For<IEntity>();
        mob.PositionX.Returns(_ => cx);
        mob.PositionY.Returns(_ => cy);
        mob.State.Returns(EEntityState.IDLE);
        mob.Map.Returns(map);
        var destinations = new List<(int X, int Y)>();
        mob.When(m => m.Goto(Arg.Any<int>(), Arg.Any<int>(), Arg.Any<ServerTimestamp>()))
            .Do(c =>
            {
                destinations.Add((c.ArgAt<int>(0), c.ArgAt<int>(1)));
                if (follow) (cx, cy) = (c.ArgAt<int>(0), c.ArgAt<int>(1)); // it gets there at once
            });

        var monsters = Substitute.For<IMonsterManager>();
        monsters.GetMonster(Arg.Any<uint>()).Returns(new MonsterData { AttackRange = (ushort)attackRange });
        var ai = new SimpleBehaviour(monsters, dice, new AggroOptions { WanderRadius = wanderRadius });
        ai.Init(mob);
        if (withTarget)
        {
            var target = Substitute.For<IEntity>(); // where the mob is: in its attack range
            target.PositionX.Returns(x);
            target.PositionY.Returns(y);
            target.Map.Returns(map);
            ai.Target = target;
        }

        return (ai, destinations);
    }

    private static Action Tick(SimpleBehaviour ai, int ticks) => () =>
    {
        var time = new FakeTimeProvider();
        var clock = new ServerClock(time);
        var step = TimeSpan.FromSeconds(30); // longer than the wait between random moves: every tick moves
        for (var i = 0; i < ticks; i++)
        {
            time.Advance(step);
            ai.Update(new TickContext(clock, step, clock.Now));
        }
    };
}
