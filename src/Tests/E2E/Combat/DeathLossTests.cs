using AwesomeAssertions;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Packets;
using Pallasite.Game;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>A monster kills a character, who restarts on the spot: he loses experience, and the client is told the new number and why</summary>
public sealed class DeathLossTests
{
    [Fact]
    public async Task BelowTheLevelThatLoses_TheDeathIsNotToldToCostAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("semcusto", "Semcusto", ct);
        await using var _b = bot;
        var player = server.Player("Semcusto");
        var dog = server.SpawnMonster(TestServer.WildDog, player.PositionX + 100, player.PositionY);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == dog.Vid, HeadlessClient.DefaultTimeout, ct);
        await server.OnTheTickAsync(() => player.Damage(dog, EDamageType.NORMAL, 1_000_000)); // level 1: below Game:Death:MinLevel

        await bot.WaitForAsync<CharacterDead>(d => d.Vid == player.Vid, HeadlessClient.DefaultTimeout, ct);
        await bot.SyncAsync(ct);

        bot.PacketLog.Count(e => !e.Sent && e.Packet is ChatOutcoming c && c.Message == Texts.Combat.DeathMayCost.Format(player.Language)).Should().Be(0);
    }

    [Fact]
    public async Task ADeathInADuel_IsNotToldToCost_AsItTakesNothingAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer { GameSettings = o => (o.Death.OneIn, o.Death.MinLevel, o.Death.SharePercent) = (1, 1, 3) };
        await server.InitializeAsync();
        var (red, _) = await server.EnterGameAsync("duelr", "Duelr", ct);
        await using var _r = red;
        var (blue, _) = await server.EnterGameAsync("duelb", "Duelb", ct);
        await using var _b = blue;
        var (player, other) = (server.Player("Duelr"), server.Player("Duelb"));
        await red.ChatAsync("/pvp Duelb", ct);
        await blue.WaitForAsync<Pvp>(p => p.Mode == 1, HeadlessClient.DefaultTimeout, ct);
        await blue.ChatAsync("/pvp Duelr", ct);
        await red.WaitForAsync<Pvp>(p => p.Mode == 2, HeadlessClient.DefaultTimeout, ct);
        var dog = server.SpawnMonster(TestServer.WildDog, player.PositionX + 100, player.PositionY);
        await red.WaitForAsync<SpawnCharacter>(s => s.Vid == dog.Vid, HeadlessClient.DefaultTimeout, ct);
        await server.OnTheTickAsync(() =>
        {
            player.Player.Level = 4;
            player.Player.Experience = 1_000;
            player.Damage(dog, EDamageType.NORMAL, 1_000_000);
        });

        await red.WaitForAsync<CharacterDead>(d => d.Vid == player.Vid, HeadlessClient.DefaultTimeout, ct);
        await red.SyncAsync(ct);

        red.PacketLog.Count(e => !e.Sent && e.Packet is ChatOutcoming c && c.Message == Texts.Combat.DeathMayCost.Format(player.Language)).Should().Be(0);
        _ = other;
    }

    [Fact]
    public async Task AMonsterKills_TheRestartOnTheSpotTakesExperience_AndTheClientIsToldAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer { GameSettings = o => (o.Death.OneIn, o.Death.MinLevel, o.Death.SharePercent, o.Restart.HereSeconds) = (1, 1, 3, 0) }; // a flat 3 % at level 4, below the classic bands
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("cai", "Cai", ct);
        await using var _b = bot;
        var player = server.Player("Cai");
        var dog = server.SpawnMonster(TestServer.WildDog, player.PositionX + 100, player.PositionY);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == dog.Vid, HeadlessClient.DefaultTimeout, ct);
        uint needed = 0;
        await server.OnTheTickAsync(() =>
        {
            player.Player.Level = 4; // the seed table has five levels
            player.Player.Experience = 1_000;
            needed = player.GetPoint(EPoint.NEEDED_EXPERIENCE);
            player.Damage(dog, EDamageType.NORMAL, 1_000_000);
        });
        var dead = false;
        await server.OnTheTickAsync(() => dead = player.Dead);
        dead.Should().BeTrue();

        await bot.ChatAsync("/restart_here", ct);

        await TestServer.WaitUntilAsync(async () =>
        {
            var up = false;
            await server.OnTheTickAsync(() => up = !player.Dead);
            return up;
        }, "up again", ct);
        var lost = (uint)((long)needed * 3 / 100);
        needed.Should().BeGreaterThan(0u);
        await bot.WaitForAsync<ChatOutcoming>(c => c.Message == Texts.Combat.DeathMayCost.Format(player.Language), HeadlessClient.DefaultTimeout, ct); // told at the death: it can cost
        await bot.WaitForAsync<CharacterPointChange>(p => p.Type == (byte)EPoint.EXPERIENCE && p.Amount == -(int)lost,
            HeadlessClient.DefaultTimeout, ct);
        await bot.WaitForAsync<ChatOutcoming>(c => c.Message.Contains("lost", StringComparison.Ordinal) || c.Message.Contains("Perdeste", StringComparison.Ordinal),
            HeadlessClient.DefaultTimeout, ct);
        var now = 0u;
        await server.OnTheTickAsync(() => now = player.GetPoint(EPoint.EXPERIENCE));
        now.Should().Be(1_000 - lost);
    }

    /// <summary>A warp has begun when the last blow lands: he arrives alive, with the loss of the death taken once</summary>
    [Fact]
    public async Task KilledWhileAWarpLeaves_TheLossIsTakenOnce_AndNotAgainOnArrivalAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer { GameSettings = o => (o.Death.OneIn, o.Death.MinLevel, o.Death.SharePercent) = (1, 1, 3) };
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("viaja", "Viaja", ct);
        await using var _b = bot;
        var player = (PlayerEntity)server.Player("Viaja");
        var dog = server.SpawnMonster(TestServer.WildDog, player.PositionX + 100, player.PositionY);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == dog.Vid, HeadlessClient.DefaultTimeout, ct);
        uint needed = 0;
        await server.OnTheTickAsync(() =>
        {
            player.Player.Level = 4; // the seed table has five levels
            player.Player.Experience = 1_000;
            needed = player.GetPoint(EPoint.NEEDED_EXPERIENCE);
            player.Teleport(player.PositionX + 3000, player.PositionY + 2000);
            player.Damage(dog, EDamageType.NORMAL, 1_000_000); // the same tick: he has not left yet
            player.Dead.Should().BeTrue();
        });
        var left = 1_000 - (uint)((long)needed * 3 / 100);
        left.Should().BeLessThan(1_000u);

        await server.FollowWarpAsync("viaja", bot, "Viaja", ct);

        // told on arrival, with the words of any death
        var told = Texts.Combat.DeathLost.Format(player.Language, 1_000 - left);
        await bot.WaitForAsync<ChatOutcoming>(c => c.Message == told, HeadlessClient.DefaultTimeout, ct);

        var arrived = (PlayerEntity)server.Player("Viaja");
        await server.OnTheTickAsync(() => (arrived.Dead, arrived.GetPoint(EPoint.EXPERIENCE)).Should().Be((false, left)));
        await bot.DisposeAsync();
        await server.WaitForTheSessionToEndAsync("viaja", ct);
        var (again, _) = await server.EnterGameAsync("viaja", "Viaja", ct);
        await using var _a = again;
        await server.OnTheTickAsync(() => server.Player("Viaja").GetPoint(EPoint.EXPERIENCE).Should().Be(left));
    }

    /// <summary>
    /// A charm that halves the loss, worn in a special place through the client's own packet: the death takes half of the 3 %, the client is told that
    /// half, and the charm stays on. One of the operator's list, and with no list the Goddess Tear
    /// </summary>
    [Theory]
    [InlineData(TestServer.HalvingCharm, true)]
    [InlineData(TestServer.GoddessTear, false)]
    public async Task AWornHalvingCharm_HalvesTheLoss_TheClientIsToldTheHalf_AndTheCharmStaysAsync(uint item, bool listed)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer { GameSettings = o => (o.Death.OneIn, o.Death.MinLevel, o.Death.SharePercent, o.Restart.HereSeconds, o.Death.HalfLossItems) = (1, 1, 3, 0, listed ? [item] : []) };
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("amuleto", "Amuleto", ct);
        await using var _b = bot;
        var player = server.Player("Amuleto");
        await server.GiveItemAsync(player, item);
        var bag = await bot.WaitForAsync<SetItem>(i => i.ItemId == item, HeadlessClient.DefaultTimeout, ct);
        await bot.SendAsync(new ItemUse { Window = bag.Window, Position = bag.Position }, ct);
        await bot.WaitForAsync<SetItem>(i => i.ItemId == item && i.Position != bag.Position, HeadlessClient.DefaultTimeout, ct);
        var dog = server.SpawnMonster(TestServer.WildDog, player.PositionX + 100, player.PositionY);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == dog.Vid, HeadlessClient.DefaultTimeout, ct);
        uint needed = 0;
        await server.OnTheTickAsync(() =>
        {
            player.Player.Level = 4; // the seed table has five levels
            player.Player.Experience = 1_000;
            needed = player.GetPoint(EPoint.NEEDED_EXPERIENCE);
            player.Damage(dog, EDamageType.NORMAL, 1_000_000);
        });

        await bot.ChatAsync("/restart_here", ct);

        var half = (uint)((long)needed * 3 / 100) / 2;
        needed.Should().BeGreaterThan(0u);
        await bot.WaitForAsync<CharacterPointChange>(p => p.Type == (byte)EPoint.EXPERIENCE && p.Amount == -(int)half, HeadlessClient.DefaultTimeout, ct);
        var (now, charm) = (0u, 0u);
        await server.OnTheTickAsync(() => (now, charm) = (player.GetPoint(EPoint.EXPERIENCE), player.Inventory.EquipmentWindow.Unique1?.ItemId ?? 0));
        (now, charm).Should().Be((1_000 - half, item));
    }
}
