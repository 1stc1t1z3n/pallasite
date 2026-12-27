using AwesomeAssertions;
using Pallasite.API;
using Pallasite.API.Game.Types.Entities;
using Pallasite.Game;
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
        await server.OnTheTickAsync(() => ((PlayerEntity)server.Player("Horse1")).GetOnHorse(anywhere: true)); // the staff way: no call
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
        await server.OnTheTickAsync(() => ((PlayerEntity)server.Player("Speed1")).GetOnHorse(anywhere: true)); // the staff way: no call
        await rider.WaitForAsync<ChatOutcoming>(m => m.Message.StartsWith("horse_state", StringComparison.Ordinal), TimeSpan.FromSeconds(15), ct);

        var riding = (PlayerEntity)server.Player("Speed1");
        var (rx, ry) = await server.ReadAsync(() => (riding.PositionX, riding.PositionY));
        await rider.SendAsync(Step(1, rx + 2000, ry), ct);
        await rider.SendAsync(Step(2, rx + 4000, ry), ct);
        (await ReachesAsync(server, "Speed1", rx + 4000, ct)).Should().BeTrue("the speed of the saddle is not put back");

        var foot = (PlayerEntity)server.Player("Speed2");
        var (fx, fy) = await server.ReadAsync(() => (foot.PositionX, foot.PositionY));
        await walker.SendAsync(Step(1, fx + 2000, fy), ct);
        await walker.SendAsync(Step(2, fx + 4000, fy), ct);
        await Task.Delay(1500, ct);
        foot.PositionX.Should().BeLessThan(fx + 4000, "on foot the second step is above the speed");
        walker.PacketLog.Where(e => !e.Sent && e.Connection == "game").Select(e => e.Packet).OfType<RemoveCharacter>()
            .Should().Contain(r => r.Vid == foot.Vid, "he was put back, not only late");

        // after getting off and the grace: the same steps are refused too
        await Task.Delay(2200, ct);
        await rider.ChatAsync("/user_horse_ride", ct); // in the saddle the key gets him off
        await Task.Delay(2500, ct); // the grace of the step under way is over, and the budget is full again
        riding.MountVnum.Should().Be(0u);
        var (ox, oy) = await server.ReadAsync(() => (riding.PositionX, riding.PositionY));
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
        await server.OnTheTickAsync(() => ((PlayerEntity)server.Player("Horse5")).GetOnHorse(anywhere: true)); // the staff way: no call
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
        await server.OnTheTickAsync(() => ((PlayerEntity)server.Player("Horse5")).GetOnHorse(anywhere: true)); // the staff way: no call
        for (var i = 0; i < 40 && player.MountVnum == 0; i++) await Task.Delay(100, ct);
        player.MountVnum.Should().NotBe(0u);

        (await bot.AttackAsync(dog.Vid, ct)).Damage.Should().BePositive("a war horse");
    }

    /// <summary>
    /// Horse piece 6, with a second bot watching: the call refused by the dice, the call that succeeds, the horse seen, following,
    /// mounted within 3 m and not from afar, and gone at logout
    /// </summary>
    [Fact]
    public async Task TheCalledHorse_IsSeen_Follows_IsMountedNear_AndGoesHomeAtLogoutAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (owner, _) = await server.EnterGameAsync("caller1", "Caller1", ct);
        var (watcher, _) = await server.EnterGameAsync("watcher2", "Watcher2", ct);
        await using var _w = watcher;
        var p = (PlayerEntity)server.Player("Caller1");
        var seal = await server.GiveItemAsync(p, TestServer.HorseSeal);
        await server.OnTheTickAsync(() =>
        {
            p.GiveHorse(5);
            p.Mana = 500;
            p.RollInclusive = (_, _) => 50; // the dice say no
        });

        await owner.SendAsync(new ItemUse { Window = seal.Window, Position = (ushort)seal.Position }, ct);
        await owner.WaitForAsync<ChatOutcoming>(m => m.Message == Texts.Horse.DidNotCome.Format(Language.Pt), HeadlessClient.DefaultTimeout, ct);
        p.CalledHorse.Should().BeNull();
        p.Mana.Should().Be(400, "the SP is gone though it did not come");

        var seen = watcher.WaitForAsync<SpawnCharacter>(s => s.CharacterType == EEntityType.HORSE, HeadlessClient.DefaultTimeout, ct);
        await server.OnTheTickAsync(() => p.RollInclusive = (_, _) => 1);
        await owner.SendAsync(new ItemUse { Window = seal.Window, Position = (ushort)seal.Position }, ct);
        var horse = await seen;
        p.Mana.Should().Be(300);
        p.CalledHorse!.Vid.Should().Be(horse.Vid);

        // from afar the key does not mount it (asked on the same tick that carries him off)
        Text? answer = null;
        await server.OnTheTickAsync(() =>
        {
            p.PositionX += 1000;
            answer = p.GetOnHorse();
        });
        answer.Should().Be(Texts.Horse.TooFar);

        // it follows: a step toward him is seen
        await watcher.WaitForAsync<CharacterMoveOut>(m => m.Vid == horse.Vid, TimeSpan.FromSeconds(15), ct);
        for (var i = 0; i < 80 && Math.Abs(p.CalledHorse!.PositionX - p.PositionX) > 250; i++) await Task.Delay(100, ct);
        Math.Abs(p.CalledHorse!.PositionX - p.PositionX).Should().BeLessThan(300);

        // within 3 m the key mounts: the others see the number come and the horse itself go
        var rides = watcher.WaitForAsync<CharacterUpdate>(u => u.Vid == p.Vid && u.MountVnum == 20101u, HeadlessClient.DefaultTimeout, ct);
        var gone = watcher.WaitForAsync<RemoveCharacter>(r => r.Vid == horse.Vid, HeadlessClient.DefaultTimeout, ct);
        await owner.ChatAsync("/user_horse_ride", ct);
        await rides;
        await gone;

        // on foot, called again, and gone when he leaves the game
        await Task.Delay(2200, ct);
        await owner.ChatAsync("/user_horse_ride", ct);
        for (var i = 0; i < 40 && p.MountVnum != 0; i++) await Task.Delay(100, ct);
        await server.OnTheTickAsync(() => p.Mana = 500);
        var again = watcher.WaitForAsync<SpawnCharacter>(s => s.CharacterType == EEntityType.HORSE, HeadlessClient.DefaultTimeout, ct);
        await owner.SendAsync(new ItemUse { Window = seal.Window, Position = (ushort)seal.Position }, ct);
        var second = await again;
        var leaves = watcher.WaitForAsync<RemoveCharacter>(r => r.Vid == second.Vid, HeadlessClient.DefaultTimeout, ct);
        await owner.DisposeAsync();
        await leaves;
    }

    /// <summary>
    /// A horse put beside its owner far away (30 m or more) leaves the view of those who saw the old place, comes into the view of those who
    /// see the new one, and is removed and shown again to one who sees both
    /// </summary>
    [Fact]
    public async Task AHorsePutBesideItsOwnerFarAway_IsHiddenAtTheOldPlace_ShownAtTheNew_AndRefreshedForBothAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (owner, _) = await server.EnterGameAsync("jumper1", "Jumper1", ct);
        await using var _o = owner;
        var (old, _) = await server.EnterGameAsync("viewold", "ViewOld", ct);
        await using var _a = old;
        var (both, _) = await server.EnterGameAsync("viewboth", "ViewBoth", ct);
        await using var _b = both;
        var (fresh, _) = await server.EnterGameAsync("viewnew", "ViewNew", ct);
        await using var _c = fresh;
        var p = (PlayerEntity)server.Player("Jumper1");
        var (wBoth, wNew) = ((PlayerEntity)server.Player("ViewBoth"), (PlayerEntity)server.Player("ViewNew"));
        var (sx, sy) = await server.ReadAsync(() => (p.PositionX, p.PositionY));
        var map = p.Map!;
        var d = map.IsPositionInside(sx + 20000, sy) ? 1 : -1;

        var called = old.WaitForAsync<SpawnCharacter>(s => s.CharacterType == EEntityType.HORSE, HeadlessClient.DefaultTimeout, ct);
        await server.OnTheTickAsync(() =>
        {
            p.GiveHorse(5);
            p.Mana = 500;
            p.RollInclusive = (_, _) => 1;
            p.CallHorse(out _).Should().BeNull();
        });
        var horse = await called;
        await both.WaitForAsync<SpawnCharacter>(s => s.Vid == horse.Vid, HeadlessClient.DefaultTimeout, ct);

        // the two other watchers go where they see: both places, or only the new one
        await server.OnTheTickAsync(() =>
        {
            wBoth.Move(sx + d * 7000, sy);
            wNew.Move(sx + d * 18000, sy);
        });
        await Task.Delay(500, ct);

        var gone = old.WaitForAsync<RemoveCharacter>(r => r.Vid == horse.Vid, HeadlessClient.DefaultTimeout, ct);
        var again = both.WaitForAsync<SpawnCharacter>(s => s.Vid == horse.Vid && Math.Abs(s.PositionX - (sx + d * 15000)) < 400, HeadlessClient.DefaultTimeout, ct);
        var arrives = fresh.WaitForAsync<SpawnCharacter>(s => s.Vid == horse.Vid && Math.Abs(s.PositionX - (sx + d * 15000)) < 400, HeadlessClient.DefaultTimeout, ct);
        await server.OnTheTickAsync(() => p.Move(sx + d * 15000, sy));
        await gone;
        (await again).Vid.Should().Be(horse.Vid);
        var shown = await arrives;
        Math.Abs(shown.PositionX - (sx + d * 15000)).Should().BeLessThan(400, $"beside its owner at the new place (start {sx},{sy} direction {d}, owner {p.PositionX},{p.PositionY}, horse {p.CalledHorse?.PositionX}, new bot {wNew.PositionX}, both {wBoth.PositionX}, shown {shown.PositionX},{shown.PositionY})");
    }

    /// <summary>A horse called and sent away before the map's next update never stays on the map without an owner</summary>
    [Fact]
    public async Task AHorseCalledAndSentAwayInOneTick_NeverEntersTheMapAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("flick1", "Flick1", ct);
        await using var _b = bot;
        var p = (PlayerEntity)server.Player("Flick1");
        await server.OnTheTickAsync(() =>
        {
            p.GiveHorse(5);
            p.Mana = 500;
            p.RollInclusive = (_, _) => 1;
            p.CallHorse(out _).Should().BeNull();
            p.DismissHorse();
        });
        await Task.Delay(500, ct);
        var left = false;
        await server.OnTheTickAsync(() => left = p.Map!.Entities.OfType<HorseEntity>().Any());
        left.Should().BeFalse();
    }

    /// <summary>Horse piece 7: the wrong food is refused and kept, the right one is used up and gives one point, the key feeds the next</summary>
    [Fact]
    public async Task TheRightFood_GivesOnePoint_TheWrongOneIsRefused_AndTheKeyFeedsAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("eater1", "Eater1", ct);
        await using var _b = bot;
        var p = (PlayerEntity)server.Player("Eater1");
        await server.OnTheTickAsync(() =>
        {
            p.GiveHorse(5);
            p.Player.HorseHealth = 3;
        });
        var carrot = await server.GiveItemAsync(p, TestServer.HorseCarrot);
        var hay = await server.GiveItemAsync(p, TestServer.HorseHay);
        var hay2 = await server.GiveItemAsync(p, TestServer.HorseHay);

        var refused = bot.WaitForAsync<ChatOutcoming>(m => m.Message == Texts.Horse.WrongFood.Format(Language.Pt), HeadlessClient.DefaultTimeout, ct);
        await bot.SendAsync(new ItemUse { Window = carrot.Window, Position = (ushort)carrot.Position }, ct);
        await refused;
        await server.OnTheTickAsync(() => p.Inventory.Items.Should().Contain(i => i.ItemId == TestServer.HorseCarrot));
        p.Player.HorseHealth.Should().Be(3);

        var ate = bot.WaitForAsync<ChatOutcoming>(m => m.Message == Texts.Horse.Fed.Format(Language.Pt), HeadlessClient.DefaultTimeout, ct);
        await bot.SendAsync(new ItemUse { Window = hay.Window, Position = (ushort)hay.Position }, ct);
        await ate;
        p.Player.HorseHealth.Should().Be(4);
        await server.OnTheTickAsync(() => p.Inventory.Items.Count(i => i.ItemId == TestServer.HorseHay).Should().Be(1));

        var ateAgain = bot.WaitForAsync<ChatOutcoming>(m => m.Message == Texts.Horse.Fed.Format(Language.Pt), HeadlessClient.DefaultTimeout, ct);
        await bot.ChatAsync("/user_horse_feed", ct);
        await ateAgain;
        p.Player.HorseHealth.Should().Be(5);
        await server.OnTheTickAsync(() => p.Inventory.Items.Should().NotContain(i => i.ItemId == TestServer.HorseHay));
        _ = hay2;
    }
}
