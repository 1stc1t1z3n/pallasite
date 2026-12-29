using AwesomeAssertions;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Packets;
using Pallasite.Game;
using Pallasite.Game.World.Entities;
using Xunit;

namespace Pallasite.Tests.Game;

/// <summary>docs/design/running-stamina.md</summary>
public class StaminaTests
{
    private static (TickWorld, PlayerEntity, FakeConnection) World()
    {
        var world = new TickWorld(0, 1, firstPlayerId: 10);
        var player = world.Players[0];
        player.RefillStamina();
        world.Tick(100);
        var connection = (FakeConnection)world.Connections[0];
        connection.Packets = [];
        return (world, player, connection);
    }

    private static void Run(TickWorld world, PlayerEntity player, double seconds)
    {
        for (var i = 0; i < seconds * 10; i++)
        {
            player.NoteStep(true);
            world.Tick(100);
        }
    }

    private static void Stand(TickWorld world, PlayerEntity player, double seconds)
    {
        player.NoteStep(false);
        for (var i = 0; i < seconds * 10; i++) world.Tick(100);
    }

    private static List<string> Commands(FakeConnection connection) => connection.Packets!.OfType<ChatOutcoming>().Select(c => c.Message).ToList();

    [Fact]
    public void ItFalls_OnlyWhileRunningAfterAnOwnAttack_AndStandingFillsItInOneGo()
    {
        var (world, player, connection) = World();
        using var _ = world;
        var max = player.MaxStamina;
        max.Should().Be(800 + 5 * player.GetPoint(EPoint.HT));

        Run(world, player, 2);
        player.Player.Stamina.Should().Be(max, "no attack");

        player.NoteAttack();
        Run(world, player, 4);
        player.Player.Stamina.Should().BeInRange(max - 101, max - 95, "25 a second");

        Stand(world, player, 2);
        player.Player.Stamina.Should().BeLessThan(max);
        Stand(world, player, 1.5);
        player.Player.Stamina.Should().Be(max);
        Commands(connection).Should().HaveCount(2);
        Commands(connection)[0].Should().Be($"StartStaminaConsume 25 {max}");
        Commands(connection)[1].Should().StartWith("StopStaminaConsume ");
    }

    [Fact]
    public void AtZero_HeWalks_ToldInOrder_AndFiveSecondsOfWalkingFillIt()
    {
        var (world, player, connection) = World();
        using var _ = world;
        player.Player.Stamina = 50;
        player.NoteAttack();

        Run(world, player, 3);

        player.Player.Stamina.Should().Be(0);
        player.Walking.Should().BeTrue();
        var sent = connection.Packets!.Where(p => p is CharacterPointChange or WalkMode or ChatOutcoming).ToList();
        sent.Select(p => p switch
        {
            CharacterPointChange c => $"point {c.Value}",
            WalkMode w => $"mode {w.Mode}",
            ChatOutcoming c => c.Message,
            _ => "",
        }).Should().Equal("point 50", "StartStaminaConsume 25 50", "point 0", "mode 1", "StopStaminaConsume 0");

        connection.Packets!.Clear();
        Run(world, player, 4.5); // he has walked for one second already: the steps go on to five
        player.Player.Stamina.Should().BeInRange(player.MaxStamina - 20, player.MaxStamina, "five seconds of walking");
        player.Walking.Should().BeFalse();
        connection.Packets!.OfType<WalkMode>().Should().ContainSingle().Which.Mode.Should().Be(WalkMode.Run);
    }

    [Fact]
    public void AtZero_ARunnersPace_IsPutBack_AfterTheRoomForDelay()
    {
        var (world, player, _) = World();
        using var __ = world;
        player.Player.Stamina = 1;
        player.NoteAttack();
        var (x, y) = (player.PositionX, player.PositionY);
        player.AcceptClientPosition(x, y).Should().BeTrue();
        var run = player.FootSpeed;
        Run(world, player, 1);
        player.Player.Stamina.Should().Be(0);

        var refused = false;
        for (var i = 1; i <= 40 && !refused; i++)
        {
            Run(world, player, 0.3);
            x += (int)(run * 300);
            refused = !player.AcceptClientPosition(x, y);
            if (i <= 3) refused.Should().BeFalse("a moment of delay is no excess");
            if (player.Player.Stamina > 0) break;
        }

        refused.Should().BeTrue();
    }

    [Fact]
    public void TheSaver_HalvesTheFall_AndOffNothingFalls()
    {
        var (world, player, connection) = World();
        using var _ = world;
        player.OverrideSpecialGains(new SpecialGains { StaminaSaved = 50 });
        player.NoteAttack();
        Run(world, player, 4);
        Commands(connection)[0].Should().StartWith("StartStaminaConsume 12 ");
        player.Player.Stamina.Should().BeInRange(player.MaxStamina - 49, player.MaxStamina - 45);

        using var off = new TickWorld(0, 1, firstPlayerId: 10, settings: new Dictionary<string, string?> { ["Game:Stamina:Enabled"] = "false" });
        var other = off.Players[0];
        other.NoteAttack();
        Run(off, other, 40);
        other.Walking.Should().BeFalse();
        other.GetPoint(EPoint.MAX_STAMINA).Should().Be(0);
    }

    [Fact]
    public void TheWalkKey_IsToldToHimAndThoseAround()
    {
        using var world = new TickWorld(0, 2, firstPlayerId: 10);
        world.Tick(100);
        var connections = world.Connections.Cast<FakeConnection>().ToList();
        connections.ForEach(c => c.Packets = []);

        world.Players[0].ChooseWalk(true);
        world.Tick(100);
        world.Tick(100);

        foreach (var connection in connections)
            connection.Packets!.OfType<WalkMode>().Should().ContainSingle().Which.Should().Match<WalkMode>(w => w.Vid == world.Players[0].Vid && w.Mode == WalkMode.Walk);
    }
}
