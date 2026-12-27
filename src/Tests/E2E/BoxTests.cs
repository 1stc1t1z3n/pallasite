using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API.Core.Models;
using Pallasite.API.Packets;
using Pallasite.Game.Persistence;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>A box with prizes (S2-68) opened by a bot: the box goes, the prizes come, in one operation of the log</summary>
public sealed class BoxTests(TestServer server) : IClassFixture<TestServer>
{
    [Fact]
    public async Task UsingTheBox_GivesItsPrizes_AndTheLogHasOneOperationAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, character) = await server.EnterGameAsync("caixa", "Caixa", ct);
        await using var _ = bot;
        var player = server.Player("Caixa");
        var gold = player.Player.Gold;
        var box = await server.GiveItemAsync(player, TestServer.PrizeBox);
        var slot = await bot.WaitForAsync<SetItem>(i => i.ItemId == TestServer.PrizeBox, HeadlessClient.DefaultTimeout, ct);

        await bot.SendAsync(new ItemUse { Window = slot.Window, Position = slot.Position }, ct);
        await bot.WaitForAsync<SetItem>(i => i.ItemId == TestServer.Sword, HeadlessClient.DefaultTimeout, ct);

        player.Player.Gold.Should().Be(gold + 777);
        await server.OnTheTickAsync(() => player.Inventory.Items.Select(i => i.ItemId).Should().Equal(TestServer.Sword));
        await server.Services.GetRequiredService<WriteBehindQueue>().FlushAsync();
        using var scope = server.Services.CreateScope();
        var log = scope.ServiceProvider.GetRequiredService<IMovementRepository>();
        var trail = await log.GetItemTrailAsync(box.Id, token: ct);
        trail.Select(x => x.Reason).Should().Equal((short)MoveReason.GmCommand, (short)MoveReason.BoxOpened);
        var (items, yang) = await log.GetOperationAsync(trail[^1].OperationId, ct);
        items.Should().HaveCount(2, "the box that went and the sword that came");
        yang.Should().ContainSingle().Which.Reason.Should().Be((short)MoveReason.BoxOpened);
        character.Id.Should().BeGreaterThan(0u);
    }
}
