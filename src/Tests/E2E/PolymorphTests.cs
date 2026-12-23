using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types;
using Pallasite.API.Packets;
using Pallasite.Game;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>The polymorph balls in the game (docs/design/polymorph.md): the ball is used up, the others see a monster, the form ends by the clock and survives a relog</summary>
public sealed class PolymorphTests
{
    private static MonsterData Dog(TestServer server) => server.Services.GetRequiredService<IMonsterManager>().GetMonster(TestServer.WildDog)!;

    private static async Task<SetItem> BallAsync(TestServer server, HeadlessClient bot, PlayerEntity player, CancellationToken ct, int monster = (int)TestServer.WildDog)
    {
        await server.GiveItemAsync(player, TestServer.PolymorphBall, i => i.Sockets[0] = monster);
        return await bot.WaitForAsync<SetItem>(i => i.ItemId == TestServer.PolymorphBall, HeadlessClient.DefaultTimeout, ct);
    }

    private static async Task<T> OnTheTickAsync<T>(TestServer server, Func<T> read)
    {
        T value = default!;
        await server.OnTheTickAsync(() => value = read());
        return value;
    }

    [Fact]
    public async Task TheBall_IsUsedUp_TheOthersSeeAMonster_AndTheClockEndsItAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer { GameSettings = o => o.Polymorph.BaseSeconds = 3 };
        await server.InitializeAsync();
        var (a, _) = await server.EnterGameAsync("forma", "Forma", ct);
        await using var _a = a;
        var (b, _) = await server.EnterGameAsync("espia", "Espia", ct);
        await using var _b = b;
        var player = (PlayerEntity)server.Player("Forma");
        var slot = await BallAsync(server, a, player, ct);

        await a.SendAsync(new ItemUse { Window = slot.Window, Position = slot.Position }, ct);

        await a.WaitForAsync<AffectAdd>(f => f.Type == PlayerEntity.PolymorphAffect, HeadlessClient.DefaultTimeout, ct);
        var seen = await b.WaitForAsync<SpawnCharacter>(s => s.Vid == player.Vid && s.CharacterType == EEntityType.PLAYER && s.Class == TestServer.WildDog, HeadlessClient.DefaultTimeout, ct);
        seen.Class.Should().Be((ushort)TestServer.WildDog, "the monster's race, as a player of type 6");
        (await OnTheTickAsync(server, () => (player.Inventory.Items.Count(i => i.ItemId == TestServer.PolymorphBall), player.MovementSpeed))).Should()
            .Be((0, (byte)Math.Min((int)Dog(server).MoveSpeed, 200)), "the ball is used up and the speed is the monster's");

        // the clock: back to his own look for the others, and for the player
        await a.WaitForAsync<AffectRemove>(f => f.Type == PlayerEntity.PolymorphAffect, TimeSpan.FromSeconds(10), ct);
        (await OnTheTickAsync(server, () => (player.PolymorphVnum, player.MovementSpeed))).Should().Be((0u, (byte)100), "his own look and speed again");
        // somebody who comes into view now sees the player
        var (c, _) = await server.EnterGameAsync("tarde", "Tarde", ct);
        await using var _c = c;
        (await c.WaitForAsync<SpawnCharacter>(s => s.Vid == player.Vid, HeadlessClient.DefaultTimeout, ct)).CharacterType.Should().Be(EEntityType.PLAYER);
    }

    [Fact]
    public async Task ARangedForm_ShootsWithNoBowAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        Dog(server).BattleType = Pallasite.API.Game.Types.Combat.EBattleType.RANGE;
        Dog(server).AttackRange = 1500;
        var (bot, _) = await server.EnterGameAsync("arqueiro", "Arqueiro", ct);
        await using var _b = bot;
        var player = (PlayerEntity)server.Player("Arqueiro");
        var target = server.SpawnMonster(TestServer.WildDog, player.PositionX + 1_000, player.PositionY);
        long before = 0;
        await server.OnTheTickAsync(() =>
        {
            player.StaffForm(TestServer.WildDog).Should().BeNull();
            target.Health = 1_000_000;
            before = target.Health;
        });
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == target.Vid, HeadlessClient.DefaultTimeout, ct);

        await bot.SendAsync(new FlyTargeting { TargetVid = target.Vid }, ct);
        await bot.SendAsync(new Shoot { Type = 0 }, ct);

        await TestServer.WaitUntilAsync(async () => await OnTheTickAsync(server, () => target.Health) < before, "the shot hit", ct);
    }

    [Fact]
    public async Task AMatchTakesTheForm_AndRefusesANewOne()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (a, _) = await server.EnterGameAsync("luta1", "Luta1", ct);
        await using var _a = a;
        var (b, _) = await server.EnterGameAsync("luta2", "Luta2", ct);
        await using var _b = b;
        var (pa, pb) = ((PlayerEntity)server.Player("Luta1"), (PlayerEntity)server.Player("Luta2"));
        var service = server.Services.GetRequiredService<Pallasite.Game.Matches.ArenaService>();
        var site = new Pallasite.API.Features.ArenaSite(TestServer.MapName, [(800, 800), (802, 800)], [(810, 800), (812, 800)]);
        await server.OnTheTickAsync(() => pa.StaffForm(TestServer.WildDog).Should().BeNull());
        (await OnTheTickAsync(server, () => pa.PolymorphVnum)).Should().Be(TestServer.WildDog);

        await server.OnTheTickAsync(() => service.TryStart([pa.Player.Id], [pb.Player.Id], 20, site).Started.Should().BeTrue());
        await Task.WhenAll(server.FollowWarpAsync("luta1", a, "Luta1", ct), server.FollowWarpAsync("luta2", b, "Luta2", ct));

        (await OnTheTickAsync(server, () => (pa.PolymorphVnum, pa.WhyNotPolymorph(Dog(server))))).Should().Be((0u, Texts.Polymorph.NotHere), "ended at the entry, and no new one inside");
    }

    [Fact]
    public async Task AFormIsKeptByARelog_WithItsTimeAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("volta", "Volta", ct);
        var player = (PlayerEntity)server.Player("Volta");
        var slot = await BallAsync(server, bot, player, ct);
        await bot.SendAsync(new ItemUse { Window = slot.Window, Position = slot.Position }, ct);
        await TestServer.WaitUntilAsync(async () => await OnTheTickAsync(server, () => player.PolymorphVnum) == TestServer.WildDog, "the form", ct);

        await bot.DisposeAsync();
        await TestServer.WaitUntilAsync(() => Task.FromResult(server.World.GetPlayer("Volta") is null), "he left the world", ct);
        await server.Services.GetRequiredService<Pallasite.Game.Persistence.WriteBehindQueue>().FlushAsync();
        var (bot2, _) = await server.EnterGameAsync("volta", "Volta", ct);
        await using var _b = bot2;
        player = (PlayerEntity)server.Player("Volta");

        await TestServer.WaitUntilAsync(async () => await OnTheTickAsync(server, () => player.PolymorphVnum) == TestServer.WildDog, "the form is back", ct);
    }

    [Fact]
    public async Task TheRefusals_KeepTheBall_AndWhatTheFormMakesImpossibleIsRefusedAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        Dog(server).Level = 60; // a level 1 player may be a monster up to 21
        var (bot, _) = await server.EnterGameAsync("recusa", "Recusa", ct);
        await using var _b = bot;
        var player = (PlayerEntity)server.Player("Recusa");

        var tooStrong = await BallAsync(server, bot, player, ct);
        await bot.SendAsync(new ItemUse { Window = tooStrong.Window, Position = tooStrong.Position }, ct);
        await bot.WaitForAsync<ChatOutcoming>(c => c.Message == Texts.Polymorph.TooStrong.Format(Language.Pt), HeadlessClient.DefaultTimeout, ct);
        (await OnTheTickAsync(server, () => (player.PolymorphVnum, player.Inventory.Items.Count(i => i.ItemId == TestServer.PolymorphBall)))).Should().Be((0u, 1));

        Dog(server).Level = 1;
        await bot.SendAsync(new ItemUse { Window = tooStrong.Window, Position = tooStrong.Position }, ct);
        await TestServer.WaitUntilAsync(async () => await OnTheTickAsync(server, () => player.PolymorphVnum) == TestServer.WildDog, "the form", ct);

        // a second ball, and a sword to wear: refused, both stay
        var second = await BallAsync(server, bot, player, ct);
        await bot.SendAsync(new ItemUse { Window = second.Window, Position = second.Position }, ct);
        await bot.WaitForAsync<ChatOutcoming>(c => c.Message == Texts.Polymorph.AlreadyIn.Format(Language.Pt), HeadlessClient.DefaultTimeout, ct);
        await server.GiveItemAsync(player, TestServer.Sword);
        var sword = await bot.WaitForAsync<SetItem>(i => i.ItemId == TestServer.Sword, HeadlessClient.DefaultTimeout, ct);
        await bot.SendAsync(new ItemUse { Window = sword.Window, Position = sword.Position }, ct);
        await bot.WaitForAsync<ChatOutcoming>(c => c.Message == Texts.Polymorph.NotNow.Format(Language.Pt), HeadlessClient.DefaultTimeout, ct);
        (await OnTheTickAsync(server, () => (player.Inventory.Items.Count(i => i.ItemId == TestServer.PolymorphBall), player.Inventory.EquipmentWindow.Weapon))).Should().Be((1, null));
    }
}
