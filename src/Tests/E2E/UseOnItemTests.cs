using AwesomeAssertions;
using Pallasite.API;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Packets;
using Pallasite.Game;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>Drags of one item onto another that cannot do anything</summary>
public sealed class UseOnItemTests
{
    [Fact]
    public async Task ADoubleClickOnAnItemWithNoUse_SaysSoAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("clica", "Clica", ct);
        await using var __ = bot;
        var player = (PlayerEntity)server.Player("Clica");
        var material = await server.GiveItemAsync(player, TestServer.PlainMaterial);

        var said = bot.WaitForAsync<ChatOutcoming>(m => m.Message == Texts.Items.NoUseAlone.Format(Language.Pt), HeadlessClient.DefaultTimeout, ct);
        await bot.SendAsync(new ItemUse { Window = material.Window, Position = (ushort)material.Position }, ct);
        await said;

        await server.OnTheTickAsync(() => player.Inventory.Items.Should().Contain(material));
        material.Count.Should().Be(1);
    }

    [Fact]
    public async Task ADragThatDoesNothing_SaysWhy_AndSpendsNothingAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("arrasta", "Arrasta", ct);
        await using var __ = bot;
        var player = (PlayerEntity)server.Player("Arrasta");
        var useless = await server.GiveItemAsync(player, TestServer.UselessItem);
        var bracelet = await server.GiveItemAsync(player, TestServer.Bracelet);

        foreach (var (target, answer) in new[] { (bracelet, Texts.Items.NoEffectYet), (useless, Texts.Items.ItemOnItself) })
        {
            var said = bot.WaitForAsync<ChatOutcoming>(m => m.Message == answer.Format(Language.Pt), HeadlessClient.DefaultTimeout, ct);
            await bot.SendAsync(new ItemUseToItem
            {
                SourceWindow = WindowType.INVENTORY, SourcePosition = (ushort)useless.Position,
                TargetWindow = WindowType.INVENTORY, TargetPosition = (ushort)target.Position,
            }, ct);
            await said;
        }

        await server.OnTheTickAsync(() => player.Inventory.Items.Should().Contain(useless).And.Contain(bracelet));
        useless.Count.Should().Be(1);
    }
}
