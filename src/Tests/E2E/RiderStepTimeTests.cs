using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Packets;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>A step in the saddle is told to the others with the time the horse takes, not the walk's</summary>
public class RiderStepTimeTests
{
    /// <summary>Everyone runs 500 units a second</summary>
    private sealed class Runs : IAnimationManager, ILoadable
    {
        public Task LoadAsync(CancellationToken token = default) => Task.CompletedTask;


        public Animation? GetAnimation(uint id, AnimationType type, AnimationSubType subType) =>
            type == AnimationType.ATTACK ? null : new Animation(1, 0, -500, 0);
    }

    private static CharacterMove Step(int x, int y) => new()
    {
        MovementType = CharacterMovementType.MOVE, PositionX = x, PositionY = y, Time = (uint)Environment.TickCount,
    };

    [Fact]
    public async Task AStepInTheSaddle_IsToldToAnotherWithTheHorsesTime_AndOnFootWithTheWalksAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer
        {
            ReplaceServices = s => s.Replace(ServiceDescriptor.Singleton<IAnimationManager>(new Runs())),
        };
        await server.InitializeAsync();
        var (rider, _) = await server.EnterGameAsync("ride1", "Ride1", ct);
        await using var _r = rider;
        var (other, _) = await server.EnterGameAsync("ride2", "Ride2", ct);
        await using var _o = other;
        var player = (PlayerEntity)server.Player("Ride1");
        await server.OnTheTickAsync(() => player.GiveHorse(25));
        await server.OnTheTickAsync(() => player.GetOnHorse(anywhere: true));
        await rider.WaitForAsync<ChatOutcoming>(m => m.Message.StartsWith("horse_state", StringComparison.Ordinal), TimeSpan.FromSeconds(15), ct);

        // 650 units at 500 a second is 1,300 ms; the horse's 260 % makes it 500
        var (x, y) = await server.ReadAsync(() => (player.PositionX, player.PositionY));
        await rider.SendAsync(Step(x + 650, y), ct);
        var told = await other.WaitForAsync<CharacterMoveOut>(m => m.Vid == player.Vid && m.MovementType == CharacterMovementType.MOVE, TimeSpan.FromSeconds(15), ct);
        told.Duration.Should().Be(500u);

        await Task.Delay(2200, ct); // two seconds between getting on and off
        await rider.ChatAsync("/user_horse_ride", ct); // in the saddle the key gets him off
        await TestServer.WaitUntilAsync(() => Task.FromResult(player.MountVnum == 0), "he is on foot", ct);
        await Task.Delay(2500, ct); // the step under way after getting off is over
        var (fx, fy) = await server.ReadAsync(() => (player.PositionX, player.PositionY));
        await rider.SendAsync(Step(fx + 650, fy), ct);
        var foot = await other.WaitForAsync<CharacterMoveOut>(m => m.Vid == player.Vid && m.PositionX == fx + 650, TimeSpan.FromSeconds(15), ct);
        foot.Duration.Should().Be(1300u);
    }
}
