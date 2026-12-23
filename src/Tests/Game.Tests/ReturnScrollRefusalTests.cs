using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NSubstitute;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Items;
using Pallasite.Game.Extensions;
using Pallasite.Game.Matches;
using Pallasite.Game.World;
using Pallasite.Game.World.Entities;
using Pallasite.Tests;

namespace Game.Tests;

/// <summary>
/// The scroll of return marks and returns nowhere it may not (a dungeon copy, a match, a map that is not open), and writes nothing over a time limit or over
/// sockets of another kind. It is refused before anything is written: the scroll is still in the bag, at its place, with its sockets, and no warp began
/// </summary>
public class ReturnScrollRefusalTests
{
    private const uint Vnum = 29006;

    private static IItemManager Items(params ItemLimitData[] limits)
    {
        var items = Substitute.For<IItemManager>();
        items.GetItem(Vnum).Returns(new ItemData { Id = Vnum, Name = "Return scroll", Size = 1, Type = (byte)EItemType.USE, Subtype = 1, Values = [2, 0, 0, 0, 0, 0], Limits = limits });
        return items;
    }

    private static ItemInstance Scroll(bool marked, int[]? sockets = null) =>
        new() { ItemId = Vnum, Count = 1, Sockets = sockets ?? (marked ? [PlayerEntity.ScrollMarkSign, 100, 100] : [0, 0, 0]) };

    public enum Where { Copy, CopyOfTheStaff, Match, ClosedMap }

    private static async Task AssertRefusedAsync(TickWorld world, PlayerEntity player, ItemInstance scroll)
    {
        player.Bag.TryPlaceFirstFree(scroll).Should().BeTrue();
        var (position, sockets) = (scroll.Position, (int[])scroll.Sockets.Clone());

        await player.ReadReturnScrollAsync(scroll);

        player.Inventory.Items.Should().ContainSingle(i => ReferenceEquals(i, scroll), "it is still in the bag");
        (scroll.Position, scroll.Count).Should().Be((position, (byte)1), "at its place, and not used up");
        scroll.Sockets.Should().Equal(sockets, "nothing is written");
        player.WarpTo.Should().BeNull("no warp began");
        _ = world;
    }

    [Theory]
    [InlineData(Where.Copy, false)]
    [InlineData(Where.Copy, true)]
    [InlineData(Where.CopyOfTheStaff, false)]
    [InlineData(Where.CopyOfTheStaff, true)]
    [InlineData(Where.Match, false)]
    [InlineData(Where.Match, true)]
    [InlineData(Where.ClosedMap, false)]
    [InlineData(Where.ClosedMap, true)]
    public async Task ItIsRefusedThere_AndTheScrollIsAsItWasAsync(Where where, bool marked)
    {
        using var world = new TickWorld(mobs: 0, players: 1, items: Items());
        var player = world.Players[0];
        world.Tick(0);
        var here = (Map)player.Map!;
        if (where == Where.Copy) player.CopyPlace = new Place(player.Player.Id, here, (player.PositionX, player.PositionY), (0, 0));
        if (where == Where.CopyOfTheStaff) player.Map = world.World.MakeCopy("test_map", 10); // on the map of a copy without a place in it, as somebody of the staff may stand
        if (where == Where.Match)
        {
            player.Player.Id = 101;
            world.Get<MatchRegistry>().Add(new Match(1, [101], [999]) { State = MatchState.Round }).Should().BeTrue();
        }

        // closed after he is in: a world that is closed from the start does not take him
        if (where == Where.ClosedMap) world.Get<IOptions<GameOptions>>().Value.Maps.Closed.Add("test_map");

        await AssertRefusedAsync(world, player, Scroll(marked));
    }

    [Theory]
    [InlineData(7)]
    [InlineData(8)]
    [InlineData(9)]
    public async Task AScrollWithATimeLimit_IsNeverMarked_AndNeverUsedAsync(byte limit)
    {
        // REAL_TIME, REAL_TIME_START_FIRST_USE and TIMER_BASED_ON_WEAR keep an end or a duration in sockets 0 and 1
        using var world = new TickWorld(mobs: 0, players: 1, items: Items(new ItemLimitData { Type = limit, Value = 3600 }));
        var player = world.Players[0];
        world.Tick(0);

        await AssertRefusedAsync(world, player, Scroll(false, [1_900_000_000, 0, 0]));
        await AssertRefusedAsync(world, player, Scroll(false)); // before its clock started: still not one that takes a mark
        await AssertRefusedAsync(world, player, Scroll(true)); // and a mark on it is not read either
    }

    [Fact]
    public async Task SocketsOfAnotherKind_AreNotWrittenOverAsync()
    {
        using var world = new TickWorld(mobs: 0, players: 1, items: Items());
        var player = world.Players[0];
        world.Tick(0);

        await AssertRefusedAsync(world, player, Scroll(false, [1, 7, 7]));
        await AssertRefusedAsync(world, player, Scroll(false, [0, 0, 5]));
        await AssertRefusedAsync(world, player, Scroll(false, [PlayerEntity.ScrollMarkSign, -1, 5])); // the sign with no place is not our mark
    }
}
