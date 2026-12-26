using AwesomeAssertions;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Packets;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>The apply types the server keeps for itself (from <see cref="ApplyTypes.FirstOwn"/> up) cannot come from items</summary>
public sealed class ItemOwnApplyTests(TestServer server) : IClassFixture<TestServer>
{
    [Fact]
    public async Task AWornItemWithAStoredBonusOfAServerApply_GivesNothing_WhileANormalBonusCountsAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, _) = await server.EnterGameAsync("proprio1", "Proprio1", ct);
        await using var _ = bot;
        var player = server.Player("Proprio1");
        await server.GiveItemAsync(player, TestServer.Armour, i =>
        {
            i.Attributes[0] = new ItemAttribute { Type = (byte)EApplyType.MAX_HP, Value = 70 };
            i.Attributes[1] = new ItemAttribute { Type = (byte)EApplyType.MANASHIELD, Value = 90 };
        });
        var bag = await bot.WaitForAsync<SetItem>(i => i.ItemId == TestServer.Armour, HeadlessClient.DefaultTimeout, ct);

        await bot.SendAsync(new ItemUse { Window = bag.Window, Position = bag.Position }, ct);
        await bot.WaitForAsync<SetItem>(i => i.ItemId == TestServer.Armour && i.Position != bag.Position, HeadlessClient.DefaultTimeout, ct);

        await server.OnTheTickAsync(() =>
        {
            ((PlayerEntity)player).GetBonus(EApplyType.MAX_HP).Should().Be(70, "a normal bonus still counts");
            ((PlayerEntity)player).GetBonus(EApplyType.MANASHIELD).Should().Be(0);
        });
    }

    [Fact]
    public async Task AnAffectItemWhoseApplyIsTheServersOwn_IsRefusedAndNotUsedUp_ANormalOneWorksAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, _) = await server.EnterGameAsync("proprio2", "Proprio2", ct);
        await using var _ = bot;
        var player = server.Player("Proprio2");
        await server.GiveItemAsync(player, TestServer.SparingScrollOwnApply);
        await server.GiveItemAsync(player, TestServer.SparingScroll);
        var bad = await bot.WaitForAsync<SetItem>(i => i.ItemId == TestServer.SparingScrollOwnApply, HeadlessClient.DefaultTimeout, ct);
        var good = await bot.WaitForAsync<SetItem>(i => i.ItemId == TestServer.SparingScroll, HeadlessClient.DefaultTimeout, ct);

        await bot.SendAsync(new ItemUse { Window = bad.Window, Position = bad.Position }, ct);
        await bot.SyncAsync(ct);
        await server.OnTheTickAsync(() =>
        {
            player.Inventory.Items.Should().Contain(i => i.ItemId == TestServer.SparingScrollOwnApply, "not used up");
            ((PlayerEntity)player).HasAffect(PlayerEntity.NoDeathLossAffect).Should().BeFalse();
        });

        await bot.SendAsync(new ItemUse { Window = good.Window, Position = good.Position }, ct);
        await bot.WaitForAsync<AffectAdd>(a => a.Type == PlayerEntity.NoDeathLossAffect, HeadlessClient.DefaultTimeout, ct);
        await server.OnTheTickAsync(() => player.Inventory.Items.Should().NotContain(i => i.ItemId == TestServer.SparingScroll));
    }
}
