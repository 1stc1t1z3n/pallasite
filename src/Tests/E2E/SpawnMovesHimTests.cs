using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Packets;
using Pallasite.Game;
using Pallasite.Game.Extensions;
using Pallasite.Game.Persistence;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>What the selection told the client and what the entry does can differ: the map closes in between. The client is told, not left standing at the old point</summary>
public sealed class SpawnMovesHimTests
{
    [Fact]
    public async Task AMapThatClosesBetweenTheSelectionAndTheEntry_WarpsTheClient_ToTheStartOfHisKingdomAsync()
    {
        const string Other = "metin2_map_other";
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer { MoreMaps = [$"{Other} 0 0 4 4"] };
        await server.InitializeAsync();
        var (first, _) = await server.EnterGameAsync("corre1", "Corre1", ct);
        await first.DisposeAsync();
        await server.WaitForTheSessionToEndAsync("corre1", ct);
        using (var scope = server.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<GameDbContext>().Players.Where(p => p.Name == "Corre1")
                .ExecuteUpdateAsync(s => s.SetProperty(p => p.PositionX, 50_000).SetProperty(p => p.PositionY, 60_000), ct);
        }

        await using var bot = await HeadlessClient.ConnectAsync(server.Auth, server.Game, "corre1", TestServer.Password, cancellationToken: ct);
        await bot.CreateOrSelectCharacterAsync("Corre1", EPlayerClassGendered.SURA_MALE, ct);

        await TestServer.WaitUntilAsync(() => Task.FromResult(bot.Position is not null), "the position of the selection", ct); // handled: the map was open
        bot.Position.Should().Be((50_000, 60_000));
        await server.OnTheTickAsync(() => server.Services.GetRequiredService<IOptions<GameOptions>>().Value.Maps.Closed = [Other]); // closed between the selection and the entry
        await bot.EnterGameAsync(ct);

        var warp = await server.FollowWarpAsync("corre1", bot, "Corre1", ct);
        (warp.PositionX, warp.PositionY).Should().Be((475_000, 966_100), "the start of his kingdom, not the point of a closed map");
        bot.Position.Should().Be((475_000, 966_100));
        (await bot.WalkAsync(cancellationToken: ct)).Should().BeTrue();
    }
}
