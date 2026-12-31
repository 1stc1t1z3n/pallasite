using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API.Packets;
using Pallasite.Game.PlayerUtils;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>A server started without the refine files (F2-03)</summary>
public sealed class NoRefineDataServer : IAsyncLifetime
{
    public TestServer Server { get; } = new() { WithoutRefineData = true };

    public ValueTask InitializeAsync() => Server.InitializeAsync();

    public ValueTask DisposeAsync() => Server.DisposeAsync();
}

public sealed class RefineOffTests(NoRefineDataServer fixture) : IClassFixture<NoRefineDataServer>
{
    private readonly TestServer _server = fixture.Server;

    /// <summary>
    /// Without <c>refine_proto.txt</c> the server starts and plays, says in its log that refining is off, and the
    /// blacksmith answers with a clear message instead of a window; nothing is taken.
    /// </summary>
    [Fact]
    public async Task WithoutFiles_StartsLogsAndTheBlacksmithRefusesAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        _server.Logs.Should().Contain(x => x.Contains("refining is OFF", StringComparison.Ordinal));
        var (bot, _) = await _server.EnterGameAsync("semficheiros", "Semficheiros", ct);
        await using var _ = bot;
        var player = (PlayerEntity)_server.Player("Semficheiros");
        var smith = _server.SpawnMonster(TestServer.WildDog, player.PositionX + 100, player.PositionY);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == smith.Vid, HeadlessClient.DefaultTimeout, ct);
        _server.Services.GetRequiredService<RefineTables>().Blacksmiths.Add(TestServer.WildDog);
        var sword = await _server.GiveItemAsync(player, TestServer.RefineSword);

        await bot.SendAsync(new ItemGive { TargetVid = smith.Vid, Window = sword.Window, Position = (ushort)sword.Position, Count = 1 }, ct);

        await bot.WaitForAsync<ChatOutcoming>(c => c.Message.Contains("desligada", StringComparison.Ordinal),
            HeadlessClient.DefaultTimeout, ct);
        sword.ItemId.Should().Be(TestServer.RefineSword);
    }
}

/// <summary>A refine file that is wrong (docs/design/items/item-upgrading.md)</summary>
public sealed class BadRefineScrollTests
{
    /// <summary>A scroll read wrong changes what an item is risked at: the host does not start, and says which line</summary>
    [Fact]
    public async Task ABadScrollLine_StopsTheStartAsync()
    {
#pragma warning disable CA2000 // disposed in the finally, where the host that stopped says its error again
        var server = new TestServer { RefineScrolls = "9100 blessing\n9106 table 0\n" };
#pragma warning restore CA2000
        try
        {
            var act = async () => await server.InitializeAsync();

            (await act.Should().ThrowAsync<Exception>()).Which.ToString().Should().Contain("refine_scrolls.txt line 2");
        }
        finally
        {
            try
            {
                await server.DisposeAsync();
            }
            catch (Pallasite.Game.FatalLoadException)
            {
                // the host that stopped says it again
            }
        }
    }
}
