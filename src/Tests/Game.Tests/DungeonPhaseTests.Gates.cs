using AwesomeAssertions;
using Pallasite.Game;
using Pallasite.Game.Dungeons;
using Pallasite.Game.World;

namespace Game.Tests;

/// <summary>Gates and the list in <c>killed</c> (docs/design/catacomb-pieces.md, M2)</summary>
public sealed partial class DungeonPhaseTests
{
    /// <summary>The gate stands on x = 100, from y = 0 to y = 100</summary>
    [Theory]
    [InlineData(50, 50, 150, 50, true)]
    [InlineData(150, 50, 50, 50, true)]
    [InlineData(50, 50, 100, 50, true)] // a point on the line is of the far side of this one: onto it is already across
    [InlineData(100, 50, 150, 50, false)]
    [InlineData(100, 50, 50, 50, true)] // so nobody leaves it to the near side either
    [InlineData(50, 0, 150, 0, true)] // through an end
    [InlineData(50, 101, 150, 101, false)] // past an end
    [InlineData(50, 0, 50, 100, false)]
    [InlineData(150, 100, 50, 10, true)]
    public void AStepThroughAGate_IsTold(int fromX, int fromY, int toX, int toY, bool crosses) =>
        DungeonRun.Crosses((fromX, fromY), (toX, toY), (100, 0), (100, 100)).Should().Be(crosses);

    /// <summary>An honest client may show the way open: it is put back each time and never counted as abuse</summary>
    [Fact]
    public void WalkingAtAShutGate_NeverClosesTheConnection()
    {
        var check = new MovementValidator(0, 0);

        for (var i = 0; i < 40; i++)
        {
            check.Check(200, 0, i * 2500, 1, new ShutAt(100)).Should().Be(MovementVerdict.Corrected);
        }

        (check.LastViolation, check.AnchorX).Should().Be((MovementViolation.Gate, 0));
        check.Check(90, 0, 200_000, 1, new ShutAt(100)).Should().Be(MovementVerdict.Accepted);
    }

    [Theory]
    [InlineData("[ { \"x\": 1, \"y\": 1 } ]")]
    [InlineData("[ { \"x\": 1, \"y\": 1 }, { \"x\": 1, \"y\": 1 } ]")]
    [InlineData("[ { \"x\": 1, \"y\": 1 }, { \"x\": -1, \"y\": 1 } ]")]
    [InlineData("[ { \"x\": 1, \"y\": 1 }, { \"x\": 2, \"y\": 1 } ], \"count\": 2")]
    [InlineData("[ { \"x\": 1, \"y\": 1 }, { \"x\": 2, \"y\": 1 } ], \"backAfterSeconds\": 60")]
    public void AWrongGate_IsRefused(string closes)
    {
        var act = () => DungeonFile.Parse("cave.json", File($"\"timeLimitSeconds\": 600, \"phases\": [ {{ \"at\": {{ \"x\": 500, \"y\": 500 }}, \"spawn\": [ {{ \"monster\": 42, \"x\": 520, \"y\": 520, \"closes\": {closes} }} ], \"until\": {{ \"killed\": \"all\" }} }} ]"));

        act.Should().Throw<FatalLoadException>().Which.Message.Should().Contain("closes is two different places");
    }

    [Theory]
    [InlineData("\"around\": 43", "{ \"killed\": 42 }", "waves.around")]
    [InlineData("\"around\": 42, \"drops\": true", "{ \"killed\": 42 }", "waves.around")]
    [InlineData("\"around\": 42", "{ \"kills\": [1, 1] }", "waves.around")]
    [InlineData("\"experienceFor\": 0", "{ \"killed\": 42 }", "experienceFor")]
    [InlineData("\"experienceFor\": 1", "{ \"killed\": 43 }", "nothing else could ever come")]
    public void AWrongHelperWave_IsRefused(string word, string until, string why)
    {
        var act = () => DungeonFile.Parse("cave.json", File($"\"timeLimitSeconds\": 600, \"phases\": [ {{ \"at\": {{ \"x\": 500, \"y\": 500 }}, \"spawn\": [ {{ \"monster\": 42, \"x\": 520, \"y\": 520 }} ], \"waves\": {{ \"spawn\": [ {{ \"monster\": 43 }} ], \"everySeconds\": 5, \"maxAlive\": 3, {word} }}, \"until\": {until} }} ]"));

        act.Should().Throw<FatalLoadException>().Which.Message.Should().Contain(why);
    }

    private sealed class ShutAt(int x) : IMovementTerrain
    {
        public bool IsWalkable(int atX, int atY) => true;

        public bool Closed(int fromX, int fromY, int toX, int toY) => fromX < x != toX < x;
    }
}
