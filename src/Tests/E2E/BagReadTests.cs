using AwesomeAssertions;
using Pallasite.API.Core.Models;
using Pallasite.Game.World.Entities;
using Xunit;

namespace E2E;

/// <summary>A player's lists are walked on the tick, never from the test's thread while the tick changes them</summary>
public sealed class BagReadTests(TestServer server) : IClassFixture<TestServer>
{
    [Fact]
    public async Task TheBag_IsReadWhileTheTickChangesItAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, _) = await server.EnterGameAsync("sacoleva", "Sacoleva", ct);
        await using var _b = bot;
        var player = (PlayerEntity)server.Player("Sacoleva");
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var changing = Task.Run(async () =>
        {
            while (!stop.IsCancellationRequested)
            {
                await server.OnTheTickAsync(() =>
                {
                    var item = new ItemInstance { ItemId = TestServer.Sword, Count = 1 };
                    for (var i = 0; i < 100; i++)
                    {
                        player.Bag.TryPlaceFirstFree(item);
                        player.Bag.RemoveItem(item);
                    }
                });
            }
        }, ct);

        for (var i = 0; i < 2000; i++)
        {
            (await server.ReadAsync(() => player.Inventory.Items.Sum(x => (int)x.Count))).Should().BeGreaterThanOrEqualTo(0);
        }

        await stop.CancelAsync();
        await changing;
    }
}
