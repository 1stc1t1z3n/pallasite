using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Pallasite.API;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;
using Pallasite.Game;
using Pallasite.Game.Persistence;
using Pallasite.Game.Services;
using Pallasite.Game.World;
using Pallasite.Game.World.AI;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>The Bravery Cape pulls the idle monsters around (docs/design/bravery-cape.md)</summary>
public sealed class BraveryCapeTests
{
    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;

    [Fact]
    public async Task TheCape_PullsTheIdleMonstersInReach_AndOneIsSpentAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("capa", "Capa", ct);
        await using var __ = bot;
        var player = (PlayerEntity)server.Player("Capa");
        var cape = await server.GiveItemAsync(player, TestServer.BraveryCape, i => i.Count = 3);
        var near = server.SpawnMonster(TestServer.WildDog, player.PositionX + 3500, player.PositionY);
        var far = server.SpawnMonster(TestServer.WildDog, player.PositionX + 6000, player.PositionY);
        var person = server.SpawnGuard(TestServer.WildDog, player.PositionX + 1000, player.PositionY);
        foreach (var vid in new[] { near.Vid, far.Vid, person.Vid })
        {
            await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == vid, Timeout, ct);
        }

        // the draw of each monster fails at 81 of 100: nothing comes, the cape goes all the same
        var draws = 0;
        await server.OnTheTickAsync(() => player.RollInclusive = (_, _) => { draws++; return 81; });
        await bot.SendAsync(new ItemUse { Window = cape.Window, Position = (ushort)cape.Position }, ct);
        await TestServer.WaitUntilAsync(() => Task.FromResult(cape.Count == 2), "one cape spent", ct);
        await TestServer.WaitUntilAsync(() => Task.FromResult(draws > 0), "the monsters are drawn for", ct);
        await server.OnTheTickAsync(() => near.Target.Should().BeNull());

        await server.OnTheTickAsync(() => player.RollInclusive = (_, _) => 80);
        await bot.SendAsync(new ItemUse { Window = cape.Window, Position = (ushort)cape.Position }, ct);
        await TestServer.WaitUntilAsync(() => Task.FromResult(cape.Count == 1), "a second cape spent", ct);
        await TestServer.WaitUntilAsync(() => Task.FromResult(near.Target is not null), "the near one comes", ct);
        await server.OnTheTickAsync(() =>
        {
            near.Target.Should().BeSameAs(player);
            far.Target.Should().BeNull("it stands further than 50 m");
            person.Target.Should().BeNull("only monsters are pulled");
        });
    }

    [Fact]
    public async Task TheCape_LeavesAMonsterThatFightsOrFlees_AsItIsAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("capa", "Capa", ct);
        await using var __ = bot;
        var (second, _) = await server.EnterGameAsync("outro", "Outro", ct);
        await using var ___ = second;
        var player = (PlayerEntity)server.Player("Capa");
        var other = server.Player("Outro");
        var cape = await server.GiveItemAsync(player, TestServer.BraveryCape);
        var fights = server.SpawnMonster(TestServer.WildDog, player.PositionX + 1000, player.PositionY);
        var flees = server.SpawnMonster(TestServer.WildDog, player.PositionX - 1000, player.PositionY);
        var idle = server.SpawnMonster(TestServer.WildDog, player.PositionX, player.PositionY + 1000);
        foreach (var vid in new[] { fights.Vid, flees.Vid, idle.Vid })
        {
            await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == vid, Timeout, ct);
        }

        await server.OnTheTickAsync(() =>
        {
            player.RollInclusive = (_, _) => 1;
            ((SimpleBehaviour)fights.Behaviour!).TookDamage(other, 1);
            var coward = (SimpleBehaviour)flees.Behaviour!;
            coward.IsCoward = true;
            coward.TookDamage(other, 1);
            coward.IsCoward = false; // so that only the flight itself keeps it
        });
        await bot.SendAsync(new ItemUse { Window = cape.Window, Position = (ushort)cape.Position }, ct);
        await TestServer.WaitUntilAsync(() => Task.FromResult(idle.Target is not null), "the idle one comes", ct);
        await server.OnTheTickAsync(() =>
        {
            fights.Target.Should().NotBeSameAs(player);
            flees.Target.Should().NotBeSameAs(player);
        });
    }

    [Fact]
    public async Task TheCape_PullsAWholeGroupAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("capa", "Capa", ct);
        await using var __ = bot;
        var player = (PlayerEntity)server.Player("Capa");
        var cape = await server.GiveItemAsync(player, TestServer.BraveryCape);
        var leader = server.SpawnMonster(TestServer.WildDog, player.PositionX + 1500, player.PositionY);
        var follower = server.SpawnMonster(TestServer.WildDog, player.PositionX + 1700, player.PositionY);
        foreach (var vid in new[] { leader.Vid, follower.Vid })
        {
            await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == vid, Timeout, ct);
        }

        await server.OnTheTickAsync(() =>
        {
            var group = new MonsterGroup { Leader = leader };
            var map = (Map)leader.Map!;
            map.Join(group, leader);
            map.Join(group, follower);
            player.RollInclusive = (_, _) => 1;
        });
        await bot.SendAsync(new ItemUse { Window = cape.Window, Position = (ushort)cape.Position }, ct);
        await TestServer.WaitUntilAsync(() => Task.FromResult(leader.Target is not null && follower.Target is not null), "the group comes", ct);
        await server.OnTheTickAsync(() =>
        {
            leader.Target.Should().BeSameAs(player);
            follower.Target.Should().BeSameAs(player);
        });
    }

    [Fact]
    public async Task ARefusedWrite_CallsNoMonsterAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("capa", "Capa", ct);
        await using var __ = bot;
        var player = (PlayerEntity)server.Player("Capa");
        var cape = await server.GiveItemAsync(player, TestServer.BraveryCape, i => i.Count = 3);
        var near = server.SpawnMonster(TestServer.WildDog, player.PositionX + 1000, player.PositionY);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == near.Vid, Timeout, ct);
        var draws = 0;
        await server.OnTheTickAsync(() => player.RollInclusive = (_, _) => { draws++; return 1; });
        server.Services.GetRequiredService<WriteBehindQueue>().RetryBaseDelay = TimeSpan.FromMilliseconds(1);
        await using (var scope = server.Services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<GameDbContext>().Database.ExecuteSqlRawAsync(
                "CREATE TRIGGER refuse_cape BEFORE UPDATE ON Items BEGIN SELECT RAISE(ABORT, 'refused'); END;", ct);

        await bot.SendAsync(new ItemUse { Window = cape.Window, Position = (ushort)cape.Position }, ct);
        await TestServer.WaitUntilAsync(() => Task.FromResult(server.World.GetPlayer("Capa") is null), "the session ends", ct);

        draws.Should().Be(0, "nothing was spent, so nobody is called");
    }

    private sealed class SafeEverywhere : IMapAttributeProvider
    {
        public Task<IMapAttributeSet?> GetAttributesAsync(string mapName, Coordinates position, uint mapWidth,
            uint mapHeight, CancellationToken cancellationToken = default) => Task.FromResult<IMapAttributeSet?>(new Set());

        private sealed class Set : IMapAttributeSet
        {
            public EMapAttributes GetAttributesAt(Coordinates coords) => EMapAttributes.NON_PVP;
        }
    }

    [Fact]
    public async Task InASafeZone_TheCapeSaysSo_AndIsNotSpentAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer
        {
            ReplaceServices = services =>
            {
                services.RemoveAll<IMapAttributeProvider>();
                services.AddSingleton<IMapAttributeProvider, SafeEverywhere>();
            },
        };
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("seguro", "Seguro", ct);
        await using var __ = bot;
        var player = (PlayerEntity)server.Player("Seguro");
        var cape = await server.GiveItemAsync(player, TestServer.BraveryCape);

        var said = bot.WaitForAsync<ChatOutcoming>(m => m.Message == Texts.Items.CapeNotHere.Format(Language.Pt), Timeout, ct);
        await bot.SendAsync(new ItemUse { Window = cape.Window, Position = (ushort)cape.Position }, ct);
        await said;
        cape.Count.Should().Be(1);
    }
}
