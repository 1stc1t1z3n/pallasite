#pragma warning disable CA5394 // seeded, for a reproducible property test
using System.Reflection;
using AwesomeAssertions;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.World;
using Pallasite.Game.World;
using Pallasite.Game.World.Entities;
using Pallasite.Tests;

namespace Game.Tests;

/// <summary>
/// Who sees whom after a move did not change when the view stopped being worked out in O(n²): over random moves in
/// and out of each other's view, each player who moved sees exactly what is within the view distance, and each one
/// it sees sees it back.
/// </summary>
public class ViewInACrowdTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void AfterEachMove_AMoverSeesWhatIsInItsView_AndIsSeenBack(int seed)
    {
        var dice = new Random(seed);
        using var world = new TickWorld(mobs: 300, players: 30, spreadMobs: true, dice: new Random(seed));
        foreach (var mob in world.Monsters) mob.Behaviour = null; // they stand still: only the moves change the views
        var map = (Map)world.Players[0].Map!;
        var (cx, cy) = (world.Players[0].PositionX, world.Players[0].PositionY);
        var moved = new List<PlayerEntity>();

        for (var step = 0; step < 200; step++)
        {
            moved.Clear();
            for (var k = 0; k < 5; k++)
            {
                var player = world.Players[dice.Next(world.Players.Count)];
                player.Move(cx + dice.Next(-30_000, 30_001), cy + dice.Next(-30_000, 30_001));
                moved.Add(player);
            }

            world.Tick(10);

            foreach (var player in moved)
            {
                var expected = map.Entities.Where(e => !ReferenceEquals(e, player) && InView(player, e)).Select(e => e.Vid);
                player.NearbyEntities.Select(e => e.Vid).Should().BeEquivalentTo(expected, $"step {step}, player {player.Vid}");
                foreach (var seen in player.NearbyEntities) seen.NearbyEntities.Should().Contain(player);
            }
        }
    }

    /// <summary>
    /// A move that threw half way (a LookAt is not guarded) left what it had found in the map's lists: the next move
    /// starts from nothing, or the one left behind would stay in view for ever, out of range or not
    /// </summary>
    [Fact]
    public void AMoveThatThrewHalfWay_LeavesNothingForTheNext()
    {
        using var world = new TickWorld(mobs: 1, players: 1);
        var (player, mob) = (world.Players[0], world.Monsters[0]);
        mob.Behaviour = null;
        player.Move(mob.PositionX + 100, mob.PositionY);
        world.Tick(10);
        player.NearbyEntities.Should().Contain(mob);

        // what the throw left: the monster found, as if in view
        var map = (Map)player.Map!;
        Field<List<IEntity>>(map, "_nearby").Add(mob);
        player.Move(mob.PositionX + 2 * Entity.VIEW_DISTANCE, mob.PositionY);
        world.Tick(10);

        player.NearbyEntities.Should().NotContain(mob, "out of range");
        mob.NearbyEntities.Should().NotContain(player);
    }

    /// <summary>
    /// While they walk (a far goal every 300 ms, 10 ms ticks), the view of a walker is worked out every 100 units: against
    /// the monsters, who stand, it is at most that late at its border; between two walkers up to three times that. Each
    /// pair is always on both sides. Once they stop, every view is exact
    /// </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void WhileTheyWalk_TheViewsAreRightWithinTheBorder_AndExactOnceTheyStop(int seed)
    {
        var dice = new Random(seed);
        using var world = new TickWorld(mobs: 300, players: 30, spreadMobs: true, dice: new Random(seed));
        foreach (var mob in world.Monsters) mob.Behaviour = null;
        var map = (Map)world.Players[0].Map!;
        var (cx, cy) = (world.Players[0].PositionX, world.Players[0].PositionY);

        for (var tick = 0; tick < 600; tick++)
        {
            for (var i = 0; i < world.Players.Count; i++)
            {
                if ((tick + i) % 30 == 0)
                {
                    world.Players[i].Goto(cx + dice.Next(-15_000, 15_001), cy + dice.Next(-15_000, 15_001), world.Now);
                }
            }

            world.Tick(10);
            foreach (var player in world.Players) Check(map, player, tick, exact: false);
        }

        foreach (var player in world.Players) player.Stop();
        world.Tick(10);

        foreach (var player in world.Players) Check(map, player, -1, exact: true);
    }

    /// <summary>He walks 190 units and stops 40 inside the view of a monster: the last 100 had no view work, the stop has</summary>
    [Fact]
    public void AWalkerWhoStopsJustInsideTheViewOfAMonster_SeesIt()
    {
        using var world = new TickWorld(mobs: 1, players: 1);
        var (player, mob) = (world.Players[0], world.Monsters[0]);
        mob.Behaviour = null;
        player.Move(mob.PositionX - Entity.VIEW_DISTANCE - 150, mob.PositionY);
        world.Tick(10);
        player.NearbyEntities.Should().NotContain(mob);

        player.Goto(mob.PositionX - Entity.VIEW_DISTANCE + 40, mob.PositionY, world.Now);
        for (var i = 0; i < 1000 && player.State == EEntityState.MOVING; i++) world.Tick(10);
        world.Tick(10);

        player.NearbyEntities.Should().Contain(mob);
        mob.NearbyEntities.Should().Contain(player);
    }

    private static void Check(Map map, PlayerEntity player, int tick, bool exact)
    {
        foreach (var seen in player.NearbyEntities) seen.NearbyEntities.Should().Contain(player, $"tick {tick}: both sides");
        foreach (var e in map.Entities)
        {
            if (ReferenceEquals(e, player)) continue;
            // a tick of a walk is a few units: the check of the distance is made at the ticks
            var border = exact ? 0 : e is PlayerEntity ? 3 * Map.ViewRefreshDistance + 30 : Map.ViewRefreshDistance + 10;
            var d = Math.Sqrt(Squared(player, e));
            if (d <= Entity.VIEW_DISTANCE - border)
                player.NearbyEntities.Should().Contain(e, $"tick {tick}: {e.Vid} at {d:0} from {player.Vid}");
            else if (d > Entity.VIEW_DISTANCE + border)
                player.NearbyEntities.Should().NotContain(e, $"tick {tick}: {e.Vid} at {d:0} from {player.Vid}");
        }
    }

    private static long Squared(PlayerEntity a, IEntity b)
    {
        long dx = a.PositionX - b.PositionX, dy = a.PositionY - b.PositionY;
        return dx * dx + dy * dy;
    }

    private static T Field<T>(Map map, string name) =>
        (T)typeof(Map).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(map)!;

    private static bool InView(PlayerEntity a, IEntity b)
    {
        long dx = a.PositionX - b.PositionX, dy = a.PositionY - b.PositionY;
        return dx * dx + dy * dy <= (long)Entity.VIEW_DISTANCE * Entity.VIEW_DISTANCE;
    }
}
