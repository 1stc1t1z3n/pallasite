using AwesomeAssertions;
using Pallasite.API;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Packets;
using Pallasite.Game;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>Refined ore in jewellery (docs/design/ore-in-jewellery.md)</summary>
public sealed class JewelleryTests
{
    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;

    private static async Task UseOnAsync(HeadlessClient bot, Pallasite.API.Core.Models.ItemInstance used, Pallasite.API.Core.Models.ItemInstance piece, Text answer, CancellationToken ct)
    {
        var said = bot.WaitForAsync<ChatOutcoming>(m => m.Message == answer.Format(Language.Pt), Timeout, ct);
        await bot.SendAsync(new ItemUseToItem
        {
            SourceWindow = WindowType.INVENTORY, SourcePosition = (ushort)used.Position,
            TargetWindow = WindowType.INVENTORY, TargetPosition = (ushort)piece.Position,
        }, ct);
        await said;
    }

    [Fact]
    public async Task ADiamondOpensAPlace_AnOreFillsIt_AndTheWornPieceGivesMoreUntilItIsTakenOffAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("joalheiro", "Joalheiro", ct);
        await using var __ = bot;
        var player = (PlayerEntity)server.Player("Joalheiro");
        await server.OnTheTickAsync(() => player.RollInclusive = (min, _) => min);
        var bracelet = await server.GiveItemAsync(player, TestServer.Bracelet);
        var diamond = await server.GiveItemAsync(player, TestServer.Diamond);
        var ore = await server.GiveItemAsync(player, TestServer.CopperOre);

        await UseOnAsync(bot, diamond, bracelet, Texts.Jewellery.PlaceOpened, ct);
        await UseOnAsync(bot, ore, bracelet, Texts.Jewellery.OreIn, ct);

        await server.OnTheTickAsync(() =>
        {
            bracelet.Sockets.Should().Equal(1, 1, 86400);
            player.Inventory.Items.Should().NotContain(diamond).And.NotContain(ore);
        });

        await bot.SendAsync(new ItemUse { Window = WindowType.INVENTORY, Position = (ushort)bracelet.Position }, ct);
        await TestServer.WaitUntilAsync(() => Task.FromResult(player.Inventory.EquipmentWindow.GetItem(EquipmentSlot.BRACELET) is not null), "the bracelet is worn", ct);
        await server.OnTheTickAsync(() =>
        {
            player.GetBonus(EApplyType.MAX_HP).Should().Be(198);
            player.GetBonus(EApplyType.CRITICAL_PCT).Should().Be(6);
        });

        await bot.SendAsync(new ItemUse { Window = WindowType.INVENTORY, Position = (ushort)bracelet.Position }, ct);
        await TestServer.WaitUntilAsync(() => Task.FromResult(player.Inventory.EquipmentWindow.GetItem(EquipmentSlot.BRACELET) is null), "the bracelet is off", ct);
        await server.OnTheTickAsync(() =>
        {
            player.GetBonus(EApplyType.MAX_HP).Should().Be(0);
            bracelet.Sockets[2].Should().BeInRange(86390, 86400, "only the time worn is taken");
        });
    }
}
