using AwesomeAssertions;
using Pallasite.API.Core.Models;
using Pallasite.Game.World.Entities;

namespace Game.Tests;

/// <summary>What is a mark on a scroll of return: the sign in socket 0 and a place in the other two, nothing else</summary>
public class ReturnScrollMarkTests
{
    [Theory]
    [InlineData(new[] { PlayerEntity.ScrollMarkSign, 10, 20 }, true)]
    [InlineData(new[] { PlayerEntity.ScrollMarkSign, 0, 0 }, true)]
    [InlineData(new[] { 0, 0, 0 }, false)]
    [InlineData(new[] { 1, 10, 20 }, false)] // sockets a table puts there: not the sign
    [InlineData(new[] { PlayerEntity.ScrollMarkSign, -1, 20 }, false)]
    [InlineData(new[] { PlayerEntity.ScrollMarkSign, 10, -20 }, false)]
    public void OnlyTheSignAndAPlaceMakeAMark(int[] sockets, bool marked) =>
        PlayerEntity.IsMarked(new ItemInstance { Sockets = sockets }).Should().Be(marked);
}
