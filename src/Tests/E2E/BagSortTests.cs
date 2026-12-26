using AwesomeAssertions;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Packets;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>Sorting the bag (S2-67) over the network: <c>/sort_bag</c> puts equipment before potions and tells the client the two cells</summary>
public sealed class BagSortTests(TestServer server) : IClassFixture<TestServer>
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SortBag_KeepsABoundStackApartFromAPlainOne_WhicheverCellIsLowerAsync(bool boundFirst)
    {
        var ct = TestContext.Current.CancellationToken;
        var (login, name) = boundFirst ? ("ligadoord1", "Ligadoord1") : ("ligadoord2", "Ligadoord2");
        var (bot, _) = await server.EnterGameAsync(login, name, ct);
        await using var _ = bot;
        var player = server.Player(name);
        await server.GiveItemAsync(player, TestServer.StackPotion, i => (i.Count, i.Bound) = (20, boundFirst));
        await server.GiveItemAsync(player, TestServer.StackPotion, i => (i.Count, i.Bound) = (30, !boundFirst));
        await bot.SyncAsync(ct);

        await bot.SendAsync(new ChatIncoming { MessageType = ChatMessageType.NORMAL, Message = "/sort_bag" }, ct);
        await bot.SyncAsync(ct);

        await server.OnTheTickAsync(() => player.Inventory.Items.Where(i => i.ItemId == TestServer.StackPotion)
            .Select(i => (i.Bound, (int)i.Count)).OrderBy(x => x.Bound).ThenBy(x => x.Item2)
            .Should().Equal([(false, boundFirst ? 30 : 20), (true, boundFirst ? 20 : 30)]));
    }

    [Fact]
    public async Task SortBag_PutsTheSwordBeforeThePotion_AndAnswersOnlyWithTheCellsThatChangedAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, _) = await server.EnterGameAsync("organiza", "Organiza", ct);
        await using var _ = bot;
        var player = server.Player("Organiza");
        await server.GiveItemAsync(player, TestServer.StackPotion, i => i.Count = 20); // first cell
        await server.GiveItemAsync(player, TestServer.Sword); // second cell
        await bot.WaitForAsync<SetItem>(i => i.ItemId == TestServer.Sword, HeadlessClient.DefaultTimeout, ct);

        await bot.SendAsync(new ChatIncoming { MessageType = ChatMessageType.NORMAL, Message = "/sort_bag" }, ct);
        var sword = await bot.WaitForAsync<SetItem>(i => i.ItemId == TestServer.Sword && i.Position == 0, HeadlessClient.DefaultTimeout, ct);
        var potion = await bot.WaitForAsync<SetItem>(i => i.ItemId == TestServer.StackPotion && i.Position == 1, HeadlessClient.DefaultTimeout, ct);

        (sword.Window, potion.Window).Should().Be((WindowType.INVENTORY, WindowType.INVENTORY));
        player.Inventory.GetItem(0)!.ItemId.Should().Be(TestServer.Sword);
        player.Inventory.GetItem(1)!.ItemId.Should().Be(TestServer.StackPotion);
    }
}
