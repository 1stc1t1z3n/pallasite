using AwesomeAssertions;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Packets;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>The scrolls of the stones, the stone bag and the consumables told by their numbers (docs/design/items-use.md)</summary>
public sealed class RoundThreeItemTests
{
    private const int BROKEN = 28960;

    private static ItemUseToItem Drag(ItemInstance source, ItemInstance target) => new()
    {
        SourceWindow = source.Window, SourcePosition = (ushort)source.Position, TargetWindow = target.Window, TargetPosition = (ushort)target.Position
    };

    private static int Count(PlayerEntity player, uint item) => player.Inventory.Items.Where(i => i.ItemId == item).Sum(i => i.Count);

    [Fact]
    public async Task TheScrolls_GiveTheStonesBack_AndTheBagGivesOneAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("pedras", "Pedras", ct);
        await using var _b = bot;
        var player = (PlayerEntity)server.Player("Pedras");
        var stone = (int)TestServer.PenetrationStone;
        var sword = await server.GiveItemAsync(player, TestServer.Sword, i => i.Sockets = [stone, stone, BROKEN]);
        var correction = await server.GiveItemAsync(player, TestServer.CorrectionScroll);
        var extraction = await server.GiveItemAsync(player, TestServer.ExtractionScroll);

        await bot.SendAsync(Drag(correction, sword), ct);

        await server.WaitOnTheTickAsync(() => Count(player, TestServer.CorrectionScroll) == 0, "corrected", ct);
        await server.OnTheTickAsync(() =>
        {
            sword.Sockets.Should().Equal([stone, 1, BROKEN], "the last whole stone, and no mark");
            Count(player, TestServer.PenetrationStone).Should().Be(1);
        });

        await bot.SendAsync(Drag(extraction, sword), ct);

        await server.WaitOnTheTickAsync(() => Count(player, TestServer.ExtractionScroll) == 0, "extracted", ct);
        await server.OnTheTickAsync(() =>
        {
            sword.Sockets.Should().Equal([BROKEN, 1, BROKEN]);
            Count(player, TestServer.PenetrationStone).Should().Be(2);
        });

        var bag = await server.GiveItemAsync(player, TestServer.StoneBag);
        await bot.SendAsync(new ItemUse { Window = bag.Window, Position = (ushort)bag.Position }, ct);

        await server.WaitOnTheTickAsync(() => Count(player, TestServer.StoneBag) == 0, "opened", ct);
        await server.OnTheTickAsync(() => Count(player, TestServer.PenetrationStone).Should().Be(3, "the only +0 stone of the test table"));
    }

    [Fact]
    public async Task TheFirecrackerTheGoodiesAndTheFish_GiveTheirBonuses_AndDeathEndsThemAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("festa", "Festa", ct);
        await using var _b = bot;
        var player = (PlayerEntity)server.Player("Festa");

        async Task<ItemInstance> UseAsync(uint item)
        {
            var given = await server.GiveItemAsync(player, item);
            await bot.SendAsync(new ItemUse { Window = given.Window, Position = (ushort)given.Position }, ct);
            await bot.SyncAsync(ct);
            return given;
        }

        foreach (var item in new[] { TestServer.BigFirecracker, TestServer.Goodies, TestServer.WarmWine, TestServer.HidingFish })
        {
            await UseAsync(item);
            await server.WaitOnTheTickAsync(() => Count(player, item) == 0, $"used {item}", ct);
        }

        await UseAsync(TestServer.WarmWine); // refused while it runs

        await server.OnTheTickAsync(() =>
        {
            Count(player, TestServer.WarmWine).Should().Be(1, "kept");
            player.GetAffectBonus(EApplyType.STUN_PCT).Should().Be(30);
            player.GetAffectBonus(EApplyType.MALL_ATTACK_BONUS).Should().Be(10, "the goodies and the wine side by side");
            player.GetAffectBonus(EApplyType.MOV_SPEED).Should().Be(20);
            player.UnseenByMonsters.Should().BeTrue();
            player.Die();
            player.GetAffectBonus(EApplyType.STUN_PCT).Should().Be(0);
            player.GetAffectBonus(EApplyType.MOV_SPEED).Should().Be(0);
            player.UnseenByMonsters.Should().BeFalse();
        });
    }
}
