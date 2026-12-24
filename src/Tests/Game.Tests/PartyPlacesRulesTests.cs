using AwesomeAssertions;
using Pallasite.API.Packets;
using Pallasite.Game.World.Entities;
using Xunit;

namespace Game.Tests;

/// <summary>
/// B2-39 kind 5, the rules as a table: who is told about whom. The exclusions are a security rule (an arena match, a duel and a guild war are
/// <c>Guarded</c>: a position told there is a position seen): the receiver inside, a member inside, the one empty notice on entering, a new start after a warp, and the
/// most of 8.
/// </summary>
public sealed class PartyPlacesRulesTests
{
    private const int View = 10_000;
    private static readonly object Map = new(), OtherMap = new();

    private static PlaceView At(uint id, int x, object? map = null, bool left = false, bool guarded = false) => new(id, map ?? Map, x, 0, left, guarded);

    private static int Far(PlaceView self, PlaceView[] party, out PlaceView[] told, out int hash)
    {
        var into = new PlaceView[Notice.PartyPlacesMax];
        var n = PartyPlaces.Far(self, party, View, into, out hash);
        told = into[..n];
        return n;
    }

    [Fact]
    public void AMemberBeyondTheViewOnTheSameMap_IsTold_ANearOneAndMyselfAreNot()
    {
        var me = At(1, 0);

        Far(me, [me, At(2, View), At(3, View + 1), At(4, 50_000)], out var told, out _).Should().Be(2);

        told.Select(t => t.Id).Should().Equal(3u, 4u);
    }

    [Theory]
    [InlineData(false, false, false)] // the member is on another map
    [InlineData(true, false, true)]   // he left the game
    [InlineData(false, true, true)]   // he is inside an arena match, a duel or a war
    public void AMemberWhoIsAnotherMap_Gone_OrGuarded_IsNotTold(bool left, bool guarded, bool sameMap)
    {
        var me = At(1, 0);

        Far(me, [At(2, 50_000, sameMap ? Map : OtherMap, left, guarded)], out _, out _).Should().Be(0);
    }

    [Fact]
    public void WhenTheReceiverIsGuarded_NobodyIsTold_EvenAFarMemberWhoIsFree()
    {
        var me = At(1, 0, guarded: true);

        Far(me, [At(2, 50_000), At(3, 60_000)], out _, out var hash).Should().Be(0);

        hash.Should().Be(0);
    }

    [Fact]
    public void NoMoreThanEightAreTold_AndAMapThatIsNotThereIsNobody()
    {
        var me = At(1, 0);
        var many = Enumerable.Range(2, 12).Select(i => At((uint)i, 20_000 + i)).ToArray();

        Far(me, many, out var told, out _).Should().Be(Notice.PartyPlacesMax);
        told.Select(t => t.Id).Should().Equal(Enumerable.Range(2, 8).Select(i => (uint)i));
        Far(new PlaceView(1, null, 0, 0, false, false), many, out _, out _).Should().Be(0, "no map: no place");
    }

    [Fact]
    public void TheHash_ChangesWhenAMemberMoves_AndNotWhenNothingDoes()
    {
        var me = At(1, 0);
        Far(me, [At(2, 30_000)], out _, out var first);
        Far(me, [At(2, 30_000)], out _, out var same);
        Far(me, [At(2, 31_000)], out _, out var moved);

        same.Should().Be(first);
        moved.Should().NotBe(first);
    }

    [Fact]
    public void TheToldState_SendsOnAChange_OneEmptyWhenNobodyIsOutOfSightAnyMore_NothingTwice_AndAgainAfterAWarp()
    {
        var told = new PartyPlacesTold();

        told.Changed(0, 0).Should().BeFalse("nothing to tell, nothing told");
        told.Changed(1, 11).Should().BeTrue("a member went out of sight");
        told.Changed(1, 11).Should().BeFalse("nothing moved");
        told.Changed(1, 12).Should().BeTrue("he moved");
        told.Changed(0, 0).Should().BeTrue("entering a match or coming near again: one empty notice");
        told.Changed(0, 0).Should().BeFalse("and not a second");

        told.Changed(2, 21).Should().BeTrue();
        told.Forget(); // a warp: the client forgot
        told.Holds.Should().BeFalse();
        told.Changed(2, 21).Should().BeTrue("told again after the warp");
    }
}
