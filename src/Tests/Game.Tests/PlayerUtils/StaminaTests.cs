using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NSubstitute;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Packets;
using Pallasite.Game;
using Microsoft.Extensions.Logging.Abstractions;
using Pallasite.Game.PacketHandlers.Game;
using Pallasite.API.Game.Types.Players;
using Pallasite.Game.World.Entities;
using Xunit;

namespace Pallasite.Tests.Game;

/// <summary>docs/design/characters/running-stamina.md</summary>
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

    /// <summary>A client that runs, or walks: a report of the ground covered every <paramref name="every"/> tenths of a second</summary>
    private static int Run(TickWorld world, PlayerEntity player, double seconds, int every = 3)
    {
        var refused = 0;
        var back = player.PositionX > 50_000 ? -1 : 1;
        for (var i = 1; i <= (int)Math.Round(seconds * 10); i++)
        {
            world.Tick(100);
            if (i % every != 0) continue;
            var x = player.PositionX + back * (int)(player.FootSpeed * every * 100);
            if (!player.AcceptClientPosition(x, player.PositionY))
            {
                refused++;
                continue;
            }

            player.NoteStep();
            player.Goto(x, player.PositionY, world.Now);
        }

        return refused;
    }

    private static void Stand(TickWorld world, PlayerEntity player, double seconds)
    {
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
    public void AChosenWalk_IsHeldToAWalkersPace()
    {
        var (world, player, _) = World();
        using var __ = world;
        var run = player.FootSpeed;
        player.ChooseWalk(true);
        world.Tick(100);
        player.FootSpeed.Should().BeLessThan(run);
        Run(world, player, 6).Should().Be(0, "an honest walker");

        var refused = 0;
        var x = player.PositionX;
        for (var i = 1; i <= 30; i++)
        {
            for (var t = 0; t < 3; t++) world.Tick(100);
            x -= (int)(run * 300);
            if (!player.AcceptClientPosition(x, player.PositionY)) refused++;
        }

        refused.Should().BePositive("it says walk and runs");
    }

    [Fact]
    public void ReportsFarApart_CostTheSame_AndEndNoFall()
    {
        var (world, player, connection) = World();
        using var _ = world;
        var max = player.MaxStamina;
        player.NoteAttack();

        Run(world, player, 6, every: 15).Should().Be(0);

        player.Player.Stamina.Should().BeInRange(max - 155, max - 145, "25 for each second of ground covered");
        Commands(connection).Should().ContainSingle().Which.Should().StartWith("StartStaminaConsume ");
    }

    /// <summary>A report as the client sends it, through the handler: a run's ground every 0.3 s</summary>
    private static void Report(TickWorld world, PlayerEntity player, CharacterMovementType type, double speed)
    {
        for (var t = 0; t < 3; t++) world.Tick(100);
        var back = player.PositionX > 50_000 ? -1 : 1;
        CharacterMoveHandler.Apply((IGameConnection)world.Connections[0], new CharacterMove
        {
            MovementType = type, PositionX = player.PositionX + back * (int)(speed * 300), PositionY = player.PositionY,
        }, NullLogger.Instance);
    }

    [Fact]
    public void GroundCoveredByAttackPackets_IsChargedLikeARun()
    {
        var (world, player, _) = World();
        using var __ = world;
        var (max, run) = (player.MaxStamina, player.FootSpeed);

        for (var i = 0; i < 10; i++) Report(world, player, CharacterMovementType.ATTACK, run);

        player.Player.Stamina.Should().BeInRange(max - 80, max - 70, "3 s of ground at 25 a second");
        Stand(world, player, 0.3);
        player.Player.Stamina.Should().BeLessThan(max, "it was travel, no rest");
    }

    [Fact]
    public void ARunsGround_IsChargedUnderAChosenWalk_AlsoWithTheModeSwitchedBackAndForth()
    {
        var (world, player, _) = World();
        using var __ = world;
        var (max, run) = (player.MaxStamina, player.FootSpeed);
        player.NoteAttack();
        for (var i = 0; i < 10; i++)
        {
            player.ChooseWalk(true); // on for the report, off between
            Report(world, player, CharacterMovementType.MOVE, run);
            player.ChooseWalk(false);
            world.Tick(100);
        }

        player.Player.Stamina.Should().BeInRange(max - 80, max - 55, "3 s of running, whatever the mode said, but the room for one late report");
    }

    [Fact]
    public void AnHonestWalker_LosesNothing()
    {
        var (world, player, _) = World();
        using var __ = world;
        var max = player.MaxStamina;
        player.ChooseWalk(true);
        world.Tick(100);
        player.NoteAttack();

        for (var i = 0; i < 20; i++) Report(world, player, CharacterMovementType.MOVE, player.FootSpeed);

        player.Player.Stamina.Should().Be(max);
    }

    [Fact]
    public void AFormWithoutAWalk_WithTheWalkChosen_IsChargedAsRunning()
    {
        var animations = Substitute.For<IAnimationManager>();
        animations.GetAnimation(Arg.Any<uint>(), Arg.Any<AnimationType>(), Arg.Any<AnimationSubType>())
            .Returns(c => c.ArgAt<uint>(0) == 42 && c.ArgAt<AnimationType>(1) == AnimationType.WALK ? null : new Animation(1, 0, -500, 0));
        using var world = new TickWorld(0, 1, firstPlayerId: 10, configure: s => s.Replace(ServiceDescriptor.Singleton(animations)));
        var player = world.Players[0];
        player.RefillStamina();
        player.StaffForm(42).Should().BeNull();
        player.ChooseWalk(true);
        world.Tick(100);
        var max = player.MaxStamina;
        player.NoteAttack();

        Run(world, player, 3).Should().Be(0);

        player.Player.Stamina.Should().BeInRange(max - 80, max - 70);
    }

    [Fact]
    public void Death_EndsTheFall_AndTheSaddleGivesNothingBack()
    {
        var (world, player, connection) = World();
        using var _ = world;
        player.NoteAttack();
        Run(world, player, 2);
        player.Die();
        world.Tick(100);
        Commands(connection).Last().Should().StartWith("StopStaminaConsume ");

        var (other, rider, _) = World();
        using var __ = other;
        var run = rider.FootSpeed;
        rider.Player.HorseLevel = 11;
        rider.Player.HorseHealth = 1000;
        rider.Player.HorseStamina = 1000;
        rider.NoteAttack();
        rider.Player.Stamina = 1;
        Run(other, rider, 1);
        rider.Walking.Should().BeTrue();
        rider.GetOnHorse(anywhere: true).Should().BeNull();
        Stand(other, rider, 10);
        rider.Player.Stamina.Should().Be(0, "no return in the saddle");
        rider.Walking.Should().BeFalse("the horse runs");
        rider.FootSpeed.Should().Be(run, "the pace of his mount is not a walker's");
        rider.GetOffHorse();
        other.Tick(100);
        rider.Walking.Should().BeTrue();
    }

    [Fact]
    public void SpentInAFormWithoutAWalk_HeStandsAndCannotHit_AndAFastPotionWalksFaster()
    {
        var animations = Substitute.For<IAnimationManager>();
        animations.GetAnimation(Arg.Any<uint>(), Arg.Any<AnimationType>(), Arg.Any<AnimationSubType>())
            .Returns(c => c.ArgAt<uint>(0) == 42 && c.ArgAt<AnimationType>(1) == AnimationType.WALK ? null : new Animation(1, 0, -500, 0));
        using var world = new TickWorld(0, 1, firstPlayerId: 10, configure: s => s.Replace(ServiceDescriptor.Singleton(animations)));
        var player = world.Players[0];
        player.NoteAttack();
        player.Player.Stamina = 1;
        Run(world, player, 1);
        var walk = player.FootSpeed;
        player.AddAffect(300, EApplyType.MOV_SPEED, 50, 0, 0, 60);
        player.FootSpeed.Should().BeGreaterThan(walk, "a dash or a potion is on the walk");

        player.StaffForm(42).Should().BeNull();
        world.Tick(100);

        player.IsRooted.Should().BeTrue();
        player.AcceptClientPosition(player.PositionX + 50, player.PositionY).Should().BeFalse();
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
