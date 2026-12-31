using AwesomeAssertions;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Packets;
using Pallasite.Game.World.Entities;
using Xunit;

namespace E2E;

/// <summary>docs/design/characters/running-stamina.md</summary>
public sealed class StaminaTests
{
    /// <summary>A hunter runs out after a fight: both he and the one beside him are told to walk, standing fills it, and the walk key is told too</summary>
    [Fact]
    public async Task SpentAfterAFight_BothAreToldTheWalk_AndTheRestGivesItBackAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("folego", "Folego", ct);
        var (other, _) = await server.EnterGameAsync("amigo", "Amigo", ct);
        await using var _a = bot;
        await using var _b = other;
        var player = (PlayerEntity)server.Player("Folego");

        await server.OnTheTickAsync(() =>
        {
            player.Player.Stamina = 3; // the one step of 100 units costs four
            player.NoteAttack();
        });
        var (x, y) = await server.ReadAsync(() => (player.PositionX, player.PositionY));
        await bot.SendAsync(new CharacterMove { MovementType = CharacterMovementType.MOVE, PositionX = x + 100, PositionY = y }, ct);

        await bot.WaitForAsync<ChatOutcoming>(c => c.Message.StartsWith("StartStaminaConsume 25 ", StringComparison.Ordinal), TestServer.ConditionTimeout, ct);
        await bot.WaitForAsync<CharacterPointChange>(c => c.Type == (byte)EPoint.STAMINA && c.Value == 0, TestServer.ConditionTimeout, ct);
        await bot.WaitForAsync<WalkMode>(w => w.Vid == player.Vid && w.Mode == WalkMode.Walk, TestServer.ConditionTimeout, ct);
        await bot.WaitForAsync<ChatOutcoming>(c => c.Message == "StopStaminaConsume 0", TestServer.ConditionTimeout, ct);
        await other.WaitForAsync<WalkMode>(w => w.Vid == player.Vid && w.Mode == WalkMode.Walk, TestServer.ConditionTimeout, ct);

        await other.WaitForAsync<WalkMode>(w => w.Vid == player.Vid && w.Mode == WalkMode.Run, TestServer.ConditionTimeout, ct); // three seconds still
        await server.OnTheTickAsync(() => player.Player.Stamina.Should().Be(player.MaxStamina));

        await bot.ChatAsync("/set_walk_mode", ct);
        await other.WaitForAsync<WalkMode>(w => w.Vid == player.Vid && w.Mode == WalkMode.Walk, TestServer.ConditionTimeout, ct);
        await bot.ChatAsync("/set_run_mode", ct);
        await other.WaitForAsync<WalkMode>(w => w.Vid == player.Vid && w.Mode == WalkMode.Run, TestServer.ConditionTimeout, ct);
    }

    /// <summary>A change of map drops the fall, and a saved 0 arrives as a full bar, running</summary>
    [Fact]
    public async Task SpentThroughAWarp_ArrivesFullAndRunningAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("viagem", "Viagem", ct);
        await using var _a = bot;
        var player = (PlayerEntity)server.Player("Viagem");

        await server.OnTheTickAsync(() =>
        {
            player.Player.Stamina = 1;
            player.NoteAttack();
        });
        var (x, y) = await server.ReadAsync(() => (player.PositionX, player.PositionY));
        await bot.SendAsync(new CharacterMove { MovementType = CharacterMovementType.MOVE, PositionX = x + 100, PositionY = y }, ct);
        await bot.WaitForAsync<ChatOutcoming>(c => c.Message == "StopStaminaConsume 0", TestServer.ConditionTimeout, ct);
        await server.OnTheTickAsync(() => player.Teleport(TestServer.StartX + 500, TestServer.StartY));
        await server.FollowWarpAsync("viagem", bot, "Viagem", ct);

        var arrived = (PlayerEntity)server.Player("Viagem");
        await server.OnTheTickAsync(() =>
        {
            arrived.Walking.Should().BeFalse();
            arrived.Player.Stamina.Should().Be(arrived.MaxStamina);
        });
    }
}
