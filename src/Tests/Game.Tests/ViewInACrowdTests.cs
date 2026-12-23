#pragma warning disable CA5394 // seeded, for a reproducible property test
using AwesomeAssertions;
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

    private static bool InView(PlayerEntity a, IEntity b)
    {
        long dx = a.PositionX - b.PositionX, dy = a.PositionY - b.PositionY;
        return dx * dx + dy * dy <= (long)Entity.VIEW_DISTANCE * Entity.VIEW_DISTANCE;
    }
}
