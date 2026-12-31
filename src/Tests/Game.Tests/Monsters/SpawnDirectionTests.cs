using AwesomeAssertions;
using Pallasite.API.Game.Types.Monsters;
using Pallasite.Game.World;
using Pallasite.Tests;
using Xunit;

namespace Game.Tests;

/// <summary>A monster that does not move looks where its spawn line says: 1 is south (0 degrees), which must not be taken as "no direction"; only 0 is random</summary>
public sealed class SpawnDirectionTests
{
    private static List<float> Spawn(ESpawnPointDirection direction, bool noMove, int count = 40)
    {
        using var world = new TickWorld(0, 0);
        var proto = world.Get<Pallasite.API.IMonsterManager>().GetMonster(42)!;
        if (noMove) proto.AiFlag |= EAiFlags.NO_MOVE;
        var map = world.World.GetMapAt(0, 0)!;
        var point = new SpawnPoint { Type = ESpawnPointType.MONSTER, X = 5, Y = 5, Direction = direction };
        var angles = new List<float>();
        for (var i = 0; i < count; i++)
        {
            ((Map)map).TrySpawnMonster(42, point, out var monster).Should().BeTrue();
            angles.Add(monster!.Rotation);
        }

        return angles;
    }

    [Theory]
    [InlineData(ESpawnPointDirection.SOUTH, 0)]
    [InlineData(ESpawnPointDirection.SOUTH_EAST, 45)]
    [InlineData(ESpawnPointDirection.EAST, 90)]
    [InlineData(ESpawnPointDirection.NORTH, 180)]
    [InlineData(ESpawnPointDirection.SOUTH_WEST, 315)]
    public void ADirectionInTheFile_IsKept_SouthIncluded(ESpawnPointDirection direction, float degrees) =>
        Spawn(direction, noMove: true).Should().OnlyContain(a => a == degrees);

    [Fact]
    public void NoDirection_IsDrawn()
    {
        var angles = Spawn(ESpawnPointDirection.RANDOM, noMove: true);
        angles.Distinct().Count().Should().BeGreaterThan(5);
        angles.Should().OnlyContain(a => a >= 0 && a < 360);
    }

    [Fact]
    public void AMonsterThatMoves_IsDrawn_WhateverTheLineSays() =>
        Spawn(ESpawnPointDirection.SOUTH, noMove: false).Distinct().Count().Should().BeGreaterThan(5);
}
