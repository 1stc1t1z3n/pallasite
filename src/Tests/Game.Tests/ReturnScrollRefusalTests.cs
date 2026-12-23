using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Pallasite.API.Core.Models;
using Pallasite.Game.Extensions;
using Pallasite.Game.Matches;
using Pallasite.Game.World;
using Pallasite.Game.World.Entities;
using Pallasite.Tests;

namespace Game.Tests;

/// <summary>The scroll of return marks and returns nowhere it may not: a dungeon copy, a match, a map that is not open. It is refused before anything is written</summary>
public class ReturnScrollRefusalTests
{
    private static ItemInstance Plain() => new() { ItemId = 29006, Count = 1 };

    private static ItemInstance Marked() => new() { ItemId = 29006, Count = 1, Sockets = [PlayerEntity.ScrollMarkSign, 100, 100] };

    public enum Where { Copy, Match, ClosedMap }

    [Theory]
    [InlineData(Where.Copy, false)]
    [InlineData(Where.Copy, true)]
    [InlineData(Where.Match, false)]
    [InlineData(Where.Match, true)]
    [InlineData(Where.ClosedMap, false)]
    [InlineData(Where.ClosedMap, true)]
    public async Task ItIsRefusedThere_AndTheScrollIsAsItWasAsync(Where where, bool marked)
    {
        using var world = new TickWorld(mobs: 0, players: 1);
        var player = world.Players[0];
        world.Tick(0);
        // closed after he is in: a world that is closed from the start does not take him
        if (where == Where.ClosedMap) world.Get<IOptions<GameOptions>>().Value.Maps.Closed.Add("test_map");
        if (where == Where.Copy) player.CopyPlace = new Place(player.Player.Id, (Map)player.Map!, (player.PositionX, player.PositionY), (0, 0));
        if (where == Where.Match)
        {
            player.Player.Id = 101;
            world.Get<MatchRegistry>().Add(new Match(1, [101], [999]) { State = MatchState.Round }).Should().BeTrue();
        }

        var scroll = marked ? Marked() : Plain();
        var before = (int[])scroll.Sockets.Clone();

        await player.ReadReturnScrollAsync(scroll);

        scroll.Sockets.Should().Equal(before, "nothing is written");
        scroll.Count.Should().Be(1, "and nothing is used up");
    }
}
