using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Packets;
using Pallasite.Game;
using Pallasite.Game.Persistence;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>Hair dyes and the bleach (docs/design/hair-dye.md)</summary>
public sealed class HairDyeTests
{
    private const uint Bleach = 70201, WhiteDye = 70202, RedDye = 70204;
    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;

    private static Task UseAsync(HeadlessClient bot, Pallasite.API.Core.Models.ItemInstance item, CancellationToken ct) =>
        bot.SendAsync(new ItemUse { Window = item.Window, Position = (ushort)item.Position }, ct);

    private static Task<ChatOutcoming> ToldAsync(HeadlessClient bot, Text text, CancellationToken ct, params object[] args) =>
        bot.WaitForAsync<ChatOutcoming>(m => m.Message == text.Format(Language.Pt, args), Timeout, ct);

    private static Task HairAsync(TestServer server, PlayerEntity player, uint part, CancellationToken ct) =>
        TestServer.WaitUntilAsync(() => Task.FromResult(player.Player.HairPart == part), $"hair part {part}", ct);

    [Fact]
    public async Task ADyeColoursTheHair_TheNextOneWaitsThreeLevels_TheBleachClears_AndAHairStyleEndsItAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("pinta", "Pinta", ct);
        var player = (PlayerEntity)server.Player("Pinta");
        var white = await server.GiveItemAsync(player, WhiteDye, i => i.Count = 2);
        var red = await server.GiveItemAsync(player, RedDye, i => i.Count = 2);
        var bleach = await server.GiveItemAsync(player, Bleach);
        var style = await server.GiveItemAsync(player, TestServer.HairStyle);
        var level = player.GetPoint(Pallasite.API.Game.Types.Entities.EPoint.LEVEL);

        var seen = bot.WaitForAsync<CharacterUpdate>(u => u.Vid == player.Vid && u.Parts[3] == 1, Timeout, ct);
        await UseAsync(bot, white, ct);
        await seen;
        white.Count.Should().Be(1);

        var soon = ToldAsync(bot, Texts.Items.DyeTooSoon, ct, level + 3);
        await UseAsync(bot, red, ct);
        await soon;
        red.Count.Should().Be(2);

        await UseAsync(bot, bleach, ct); // at any time, and the wait goes with the colour
        await HairAsync(server, player, 0, ct);
        await UseAsync(bot, red, ct);
        await HairAsync(server, player, 3, ct);

        await UseAsync(bot, style, ct);
        await HairAsync(server, player, TestServer.HairStyleShape, ct);
        var styled = ToldAsync(bot, Texts.Items.DyeHairStyleOn, ct);
        await UseAsync(bot, white, ct);
        await styled;
        white.Count.Should().Be(1);
        await UseAsync(bot, style, ct); // off: his own hair, the dye ended when the style went on
        await HairAsync(server, player, 0, ct);
        var stillSoon = ToldAsync(bot, Texts.Items.DyeTooSoon, ct, level + 3); // only the bleach ends the wait
        await UseAsync(bot, white, ct);
        await stillSoon;

        await bot.DisposeAsync();
        var (again, _) = await server.EnterGameAsync("pinta", "Pinta", ct);
        await using var __ = again;
        await HairAsync(server, (PlayerEntity)server.Player("Pinta"), 0, ct);
    }

    /// <summary>The database refuses the item rows: the session ends, and the next login has the stack and the colour as they were</summary>
    [Theory]
    [InlineData(false)] // another dye (the bleach of a stack of two)
    [InlineData(true)] // a hair style put on a dyed head
    public async Task ARefusedWrite_KeepsTheStackAndTheColourAsync(bool puttingOnAStyle)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("recusa", "Recusa", ct);
        var player = (PlayerEntity)server.Player("Recusa");
        var white = await server.GiveItemAsync(player, WhiteDye);
        var bleach = await server.GiveItemAsync(player, Bleach, i => i.Count = 2);
        var style = await server.GiveItemAsync(player, TestServer.HairStyle);
        await UseAsync(bot, white, ct);
        await HairAsync(server, player, 1, ct);
        var queue = server.Services.GetRequiredService<WriteBehindQueue>();
        await queue.FlushAsync();
        queue.RetryBaseDelay = TimeSpan.FromMilliseconds(1);
        await using (var scope = server.Services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<GameDbContext>().Database.ExecuteSqlRawAsync(
                "CREATE TRIGGER refuse_hair BEFORE UPDATE ON Items BEGIN SELECT RAISE(ABORT, 'refused'); END;", ct);

        await UseAsync(bot, puttingOnAStyle ? style : bleach, ct);
        await TestServer.WaitUntilAsync(() => Task.FromResult(server.World.GetPlayer("Recusa") is null), "the session ends", ct);

        await bot.DisposeAsync();
        var (back, _) = await server.EnterGameAsync("recusa", "Recusa", ct);
        await using var __ = back;
        var again = (PlayerEntity)server.Player("Recusa");
        again.Player.HairPart.Should().Be(1);
        await server.OnTheTickAsync(() => again.Inventory.Items.Should().ContainSingle(i => i.ItemId == Bleach).Which.Count.Should().Be(2));
        again.Inventory.EquipmentWindow.Hair.Should().BeNull();
    }
}
