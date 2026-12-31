using AwesomeAssertions;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Packets;
using Pallasite.Game;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>An action that does nothing says why, and a key held down does not fill the chat (docs/design/client/why-not-now.md, "What is said")</summary>
public sealed class SayWhyTests(TestServer server) : IClassFixture<TestServer>
{
    [Fact]
    public async Task AnItemLetGoOnATakenCell_SaysWhy_OnceASecondAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, _) = await server.EnterGameAsync("porque", "Porque", ct);
        await using var _1 = bot;
        var player = (PlayerEntity)server.Player("Porque");
        await server.GiveItemAsync(player, TestServer.RedPotion);
        var first = await bot.WaitForAsync<SetItem>(i => i.ItemId == TestServer.RedPotion, HeadlessClient.DefaultTimeout, ct);
        await server.GiveItemAsync(player, TestServer.SpeedPotion);
        var second = await bot.WaitForAsync<SetItem>(i => i.ItemId == TestServer.SpeedPotion, HeadlessClient.DefaultTimeout, ct);
        second.Position.Should().NotBe(first.Position);

        for (var i = 0; i < 5; i++)
        {
            await bot.SendAsync(new ItemMove
            {
                FromWindow = first.Window, FromPosition = first.Position, ToWindow = second.Window, ToPosition = second.Position, Count = 1,
            }, ct);
        }

        await bot.SyncAsync(ct);

        string[] texts = [Texts.Items.NoRoomThere.Format(Language.Pt), Texts.Items.NoRoomThere.Format(Language.En)];
        bot.PacketLog.Where(e => !e.Sent).Select(e => e.Packet).OfType<ChatOutcoming>().Count(c => texts.Any(t => c.Message.Contains(t, StringComparison.Ordinal)))
            .Should().BeInRange(1, 2, "five moves in a moment, one text a second");
        (await server.ReadAsync(() => player.GetItem(first.Window, first.Position)?.ItemId)).Should().Be(TestServer.RedPotion);
    }
}
