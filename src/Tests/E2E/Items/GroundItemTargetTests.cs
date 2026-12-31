using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API.Core.Models;
using Pallasite.API.Packets;
using Pallasite.Game;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;
using Map = Pallasite.Game.World.Map;

namespace E2E;

/// <summary>What lies on the ground is picked up and nothing else: it is no target, no one to talk to and no one to give to</summary>
public sealed class GroundItemTargetTests(TestServer server) : IClassFixture<TestServer>
{
    [Fact]
    public async Task ChoosingAThingOnTheGround_AsATarget_IsIgnoredAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, player, ground) = await LieBesideAsync("alvochao", "AlvoChao", ct);
        await using var _ = bot;

        await bot.SendAsync(new TargetChange { TargetVid = ground.Vid }, ct);
        await bot.SyncAsync(ct);

        (await server.ReadAsync(() => player.Target)).Should().BeNull();
    }

    [Fact]
    public async Task AClickOnAThingOnTheGround_AsksNobodyAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, _, ground) = await LieBesideAsync("cliquechao", "CliqueChao", ct);
        await using var _ = bot;
        var clicked = false;
        server.Services.GetRequiredService<GameEventManager>().RegisterNpcClickEvent("E2E ground", ground.EntityClass, (_, _) =>
        {
            clicked = true;
            return Task.CompletedTask;
        }, p => p.Name == "CliqueChao");

        await bot.SendAsync(new ClickNpc { Vid = ground.Vid }, ct);
        await bot.SyncAsync(ct);

        (await server.ReadAsync(() => clicked)).Should().BeFalse();
    }

    [Fact]
    public async Task AThingGivenToAThingOnTheGround_GoesNowhereAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, player, ground) = await LieBesideAsync("darchao", "DarChao", ct);
        await using var _ = bot;
        var potion = await server.GiveItemAsync(player, 27001);

        await bot.SendAsync(new ItemGive { TargetVid = ground.Vid, Window = potion.Window, Position = (ushort)potion.Position, Count = 1 }, ct);
        await bot.SyncAsync(ct);

        (await server.ReadAsync(() => player.GivingTo)).Should().Be(0u);
    }

    private async Task<(HeadlessClient Bot, PlayerEntity Player, GroundItem Ground)> LieBesideAsync(string account, string name, CancellationToken ct)
    {
        var (bot, _) = await server.EnterGameAsync(account, name, ct);
        var player = (PlayerEntity)server.Player(name);
        var ground = await server.ReadAsync(() => ((Map)player.Map!).Lay(new ItemInstance { ItemId = 27001, Count = 1 }, player.PositionX + 50, player.PositionY));
        await bot.WaitForAsync<GroundItemAdd>(i => i.Vid == ground.Vid, HeadlessClient.DefaultTimeout, ct);
        return (bot, player, ground);
    }
}
