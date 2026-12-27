using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Pallasite.API;
using Pallasite.API.Game.Types;
using Pallasite.Game.Services;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;
using Pallasite.Game;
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
        await server.OnTheTickAsync(() => player.RollInclusive = (_, _) => 81);
        await bot.SendAsync(new ItemUse { Window = cape.Window, Position = (ushort)cape.Position }, ct);
        await TestServer.WaitUntilAsync(() => Task.FromResult(cape.Count == 2), "one cape spent", ct);
        await server.OnTheTickAsync(() => near.Target.Should().BeNull());

        await server.OnTheTickAsync(() => player.RollInclusive = (_, _) => 80);
        await bot.SendAsync(new ItemUse { Window = cape.Window, Position = (ushort)cape.Position }, ct);
        await TestServer.WaitUntilAsync(() => Task.FromResult(cape.Count == 1), "a second cape spent", ct);
        await server.OnTheTickAsync(() =>
        {
            near.Target.Should().BeSameAs(player);
            far.Target.Should().BeNull("it stands further than 50 m");
            person.Target.Should().BeNull("only monsters are pulled");
        });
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
