using System.Buffers.Binary;
using AwesomeAssertions;
using Microsoft.Extensions.Configuration;
using Pallasite.API;
using Pallasite.API.Game.Types;
using Pallasite.API.Packets;
using Pallasite.Game.World;
using Pallasite.Game.World.Entities;
using Pallasite.Tests;

namespace Game.Tests;

/// <summary>The leap of the skills that end behind their victim: the server puts the player there, on ground the line allows, and tells the clients</summary>
public class LeapTests
{
    private const int X = 50000, Y = 50000;

    private static (TickWorld World, PlayerEntity Player, MonsterEntity Mob) Setup(Func<Coordinates, EMapAttributes>? ground = null, int distance = 400)
    {
        var world = new TickWorld(mobs: 1, players: 1, ground: ground);
        var player = world.Players[0];
        player.Health = int.MaxValue;
        world.Tick(0);
        player.Move(X, Y);
        var mob = world.Monsters[0];
        mob.Stop();
        mob.PositionX = X + distance;
        mob.PositionY = Y;
        world.Connections[0].Packets = [];
        return (world, player, mob);
    }

    private static (int X, int Y)? Told(TickWorld world, uint vid)
    {
        var packet = world.Connections[0].Packets!.OfType<SyncPositionOut>().SingleOrDefault(p => BinaryPrimitives.ReadUInt32LittleEndian(p.Data) == vid);
        return packet is null ? null : (BinaryPrimitives.ReadInt32LittleEndian(packet.Data.AsSpan(4)), BinaryPrimitives.ReadInt32LittleEndian(packet.Data.AsSpan(8)));
    }

    [Fact]
    public void OnFreeGround_ThePlayerLandsBehindTheVictim_AndHisClientIsTold()
    {
        var (world, player, mob) = Setup();
        using var _w = world;

        player.LeapBehind(mob, 100).Should().BeTrue();

        (player.PositionX, player.PositionY).Should().Be((X + 500, Y));
        Told(world, player.Vid).Should().Be((X + 500, Y));
    }

    [Fact]
    public void AWallBehindTheVictim_PutsThePlayerOnThisSideOfIt()
    {
        var (world, player, mob) = Setup(c => c.X >= X + 450 ? EMapAttributes.BLOCK : EMapAttributes.NONE);
        using var _w = world;

        player.LeapBehind(mob, 100).Should().BeTrue();

        (player.PositionX, player.PositionY).Should().Be((X + 300, Y));
    }

    [Fact]
    public void AWallBetween_MeansNoLeap_AndNothingIsSent()
    {
        var (world, player, mob) = Setup(c => c.X >= X + 100 && c.X < X + 200 ? EMapAttributes.BLOCK : EMapAttributes.NONE);
        using var _w = world;

        player.LeapBehind(mob, 100).Should().BeFalse();

        (player.PositionX, player.PositionY).Should().Be((X, Y));
        Told(world, player.Vid).Should().BeNull();
    }

    [Fact]
    public void ANonPvpCellBehindIsNotLandedOn_ButTheNearSideIs()
    {
        var (world, player, mob) = Setup(c => c.X >= X + 480 ? EMapAttributes.NON_PVP : EMapAttributes.NONE);
        using var _w = world;

        player.LeapBehind(mob, 100).Should().BeTrue();

        player.PositionX.Should().Be(X + 300);
    }

    [Fact]
    public void ASkillSetToZero_InTheSettings_HasNoLeap_AndAnEmptyListTurnsNothingOff()
    {
        var (world, player, mob) = Setup();
        using var _w = world;
        var settings = new Microsoft.Extensions.Configuration.ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Game:Skills:Leaps:32"] = "0"
        }).Build();
        var options = new Pallasite.Game.Extensions.SkillsOptions();
        Pallasite.API.Extensions.OptionsExtensions.BindOptions(settings.GetSection("Game:Skills"), options);

        options.Leaps[32].Should().Be(0);
        options.Leaps[36].Should().Be(100, "the built-in ones stay: the settings are added to them");
        player.LeapBehind(mob, options.Leaps[32]).Should().BeFalse();
        (player.PositionX, player.PositionY).Should().Be((X, Y));
        Told(world, player.Vid).Should().BeNull();
    }

    [Fact]
    public void AVictimFarAway_IsNoWayToTravel()
    {
        var (world, player, mob) = Setup(distance: Pallasite.Game.World.Entities.PlayerEntity.LeapMaxReach + 1);
        using var _w = world;

        player.LeapBehind(mob, 100).Should().BeFalse();

        player.PositionX.Should().Be(X);
    }

    [Fact]
    public void TheMovementCheck_GoesOnFromTheNewPlace_AndNoFreeBudgetComesOfIt()
    {
        var (world, player, mob) = Setup();
        using var _w = world;
        player.LeapBehind(mob, 100).Should().BeTrue();

        // the client reports where the server put it: accepted; a place far from it is not
        player.AcceptClientPosition(X + 510, Y).Should().BeTrue();
        player.AcceptClientPosition(X + 510 + 2600, Y).Should().BeFalse();
    }
}
