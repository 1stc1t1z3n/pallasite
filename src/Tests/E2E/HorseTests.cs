using AwesomeAssertions;
using Pallasite.API.Game.Types;
using Pallasite.API.Packets;
using Pallasite.API.Game.Types.Players;
using Pallasite.HeadlessClient;
using Pallasite.Game.World.Entities;
using Xunit;

namespace E2E;

/// <summary>The horse, piece 2a: the client's key mounts, the one who stands near sees the number come and go</summary>
public class HorseTests
{
    [Fact]
    public async Task WhoMounts_IsSeenWithTheNumberOfHisHorse_ByAnother_AndOnFootAgainWhenHeGetsOffAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (a, _) = await server.EnterGameAsync("horse1", "Horse1", ct);
        await using var _a = a;
        var (b, _) = await server.EnterGameAsync("horse2", "Horse2", ct);
        await using var _b = b;
        var vid = server.Player("Horse1").Vid;
        await server.OnTheTickAsync(() => ((PlayerEntity)server.Player("Horse1")).GiveHorse(25));

        var comes = b.WaitForAsync<CharacterUpdate>(p => p.Vid == vid && p.MountVnum == 20107u, TimeSpan.FromSeconds(15), ct);
        var state = a.WaitForAsync<ChatOutcoming>(m => m.Message.StartsWith("horse_state 25", StringComparison.Ordinal), TimeSpan.FromSeconds(15), ct);
        await a.ChatAsync("/user_horse_ride", ct);
        await comes;
        await state;

        await Task.Delay(2200, ct); // two seconds between getting on and off
        var goes = b.WaitForAsync<CharacterUpdate>(p => p.Vid == vid && p.MountVnum == 0u, TimeSpan.FromSeconds(15), ct);
        await a.ChatAsync("/user_horse_ride", ct); // in the saddle the key gets him off
        await goes;
        ((PlayerEntity)server.Player("Horse1")).MountVnum.Should().Be(0u);
    }

    private static CharacterMove Step(int i, int x, int y) => new()
    {
        MovementType = i % 2 == 0 ? CharacterMovementType.MOVE : CharacterMovementType.WAIT,
        PositionX = x,
        PositionY = y,
        Time = (uint)Environment.TickCount
    };

    private static async Task<bool> ReachesAsync(TestServer server, string name, int x, CancellationToken ct)
    {
        for (var i = 0; i < 40; i++)
        {
            if (((PlayerEntity)server.Player(name)).PositionX >= x) return true;
            await Task.Delay(100, ct);
        }

        return false;
    }

    /// <summary>Horse piece 2b: two steps of 2000 are within the speed of the saddle; on foot, and after getting off and the grace, the second is put back</summary>
    [Fact]
    public async Task InTheSaddle_TheSpeedOfTheHorseIsNotPutBack_AndOnFootTheSameStepsAreAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (rider, _) = await server.EnterGameAsync("speed1", "Speed1", ct);
        await using var _r = rider;
        var (walker, _) = await server.EnterGameAsync("speed2", "Speed2", ct);
        await using var _w = walker;
        await server.OnTheTickAsync(() => ((PlayerEntity)server.Player("Speed1")).GiveHorse(25));
        await rider.ChatAsync("/user_horse_ride", ct);
        await rider.WaitForAsync<ChatOutcoming>(m => m.Message.StartsWith("horse_state", StringComparison.Ordinal), TimeSpan.FromSeconds(15), ct);

        var riding = (PlayerEntity)server.Player("Speed1");
        var (rx, ry) = (riding.PositionX, riding.PositionY);
        await rider.SendAsync(Step(1, rx + 2000, ry), ct);
        await rider.SendAsync(Step(2, rx + 4000, ry), ct);
        (await ReachesAsync(server, "Speed1", rx + 4000, ct)).Should().BeTrue("the speed of the saddle is not put back");

        var foot = (PlayerEntity)server.Player("Speed2");
        var (fx, fy) = (foot.PositionX, foot.PositionY);
        await walker.SendAsync(Step(1, fx + 2000, fy), ct);
        await walker.SendAsync(Step(2, fx + 4000, fy), ct);
        await Task.Delay(1500, ct);
        foot.PositionX.Should().BeLessThan(fx + 4000, "on foot the second step is above the speed");
        walker.PacketLog.Where(e => !e.Sent && e.Connection == "game").Select(e => e.Packet).OfType<RemoveCharacter>()
            .Should().Contain(r => r.Vid == foot.Vid, "he was put back, not only late");

        // after getting off and the grace: the same steps are refused too
        await Task.Delay(2200, ct);
        await rider.ChatAsync("/user_horse_ride", ct);
        await Task.Delay(2500, ct); // the grace of the step under way is over, and the budget is full again
        riding.MountVnum.Should().Be(0u);
        var (ox, oy) = (riding.PositionX, riding.PositionY);
        await rider.SendAsync(Step(3, ox + 2000, oy), ct);
        await rider.SendAsync(Step(4, ox + 4000, oy), ct);
        await Task.Delay(1500, ct);
        riding.PositionX.Should().BeLessThan(ox + 4000, "on foot again the same two steps are not allowed");
    }

    /// <summary>Horse piece 5: from the saddle of a level 10 horse the hit does nothing; from a level 11 one it lands</summary>
    [Fact]
    public async Task InTheSaddle_Level10CannotHit_Level11HitsAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("horse5", "Horse5", ct);
        await using var _a = bot;
        var player = (PlayerEntity)server.Player("Horse5");
        var dog = server.SpawnMonster(TestServer.WildDog, player.PositionX + 100, player.PositionY);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == dog.Vid, HeadlessClient.DefaultTimeout, ct);

        await server.OnTheTickAsync(() => player.GiveHorse(10));
        await bot.ChatAsync("/user_horse_ride", ct);
        for (var i = 0; i < 40 && player.MountVnum == 0; i++) await Task.Delay(100, ct);
        player.MountVnum.Should().NotBe(0u);

        await bot.SendAsync(new Attack { Vid = dog.Vid }, ct);
        await bot.SyncAsync(ct);
        dog.Health.Should().Be((int)dog.Proto.Hp, "a beginner's horse: no hit");

        await Task.Delay(2200, ct);
        await bot.ChatAsync("/user_horse_ride", ct);
        for (var i = 0; i < 40 && player.MountVnum != 0; i++) await Task.Delay(100, ct);
        await server.OnTheTickAsync(() => player.GiveHorse(11));
        await Task.Delay(2200, ct);
        await bot.ChatAsync("/user_horse_ride", ct);
        for (var i = 0; i < 40 && player.MountVnum == 0; i++) await Task.Delay(100, ct);
        player.MountVnum.Should().NotBe(0u);

        (await bot.AttackAsync(dog.Vid, ct)).Damage.Should().BePositive("a war horse");
    }
}
