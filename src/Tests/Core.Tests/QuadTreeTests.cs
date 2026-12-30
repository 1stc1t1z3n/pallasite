using AwesomeAssertions;
using NSubstitute;
using Pallasite.API.Game.World;
using Pallasite.Core.Utils;
using Xunit;

namespace Core.Tests;

/// <summary>An entity of the world is filed in the tree exactly once, also when it moved and the tree was not told yet</summary>
public class QuadTreeTests
{
    private static IEntity At(int x, int y)
    {
        var entity = Substitute.For<IEntity>();
        entity.PositionX.Returns(x);
        entity.PositionY.Returns(y);
        return entity;
    }

    private static List<IEntity> All(QuadTree tree)
    {
        var found = new List<IEntity>();
        tree.QueryAround(found, 500, 500, 2000);
        return found;
    }

    [Fact]
    public void ASplit_KeepsAnEntity_ThatLeftTheQuadAndWasNotToldYet()
    {
        var tree = new QuadTree(0, 0, 1000, 1000, 1);
        var mover = At(10, 10);
        var far = At(900, 900);
        tree.Insert(mover);
        tree.Insert(far); // the first split: the mover is now in a quad of its own

        mover.PositionX.Returns(900); // moved, the tree not told yet
        var other = At(20, 20);
        tree.Insert(other); // splits the quad it is filed in

        All(tree).Should().BeEquivalentTo([mover, far, other]);
        tree.UpdatePosition(mover);
        All(tree).Should().BeEquivalentTo([mover, far, other]);
        var near = new List<IEntity>();
        tree.QueryAround(near, 900, 10, 5);
        near.Should().ContainSingle().Which.Should().BeSameAs(mover);
    }

    [Fact]
    public void APositionOutsideTheTree_KeepsTheEntityWhereItWas()
    {
        var tree = new QuadTree(0, 0, 1000, 1000, 1);
        var entity = At(10, 10);
        tree.Insert(entity);

        entity.PositionX.Returns(1000); // the right edge is outside
        tree.UpdatePosition(entity);

        All(tree).Should().ContainSingle().Which.Should().BeSameAs(entity);
    }
}
