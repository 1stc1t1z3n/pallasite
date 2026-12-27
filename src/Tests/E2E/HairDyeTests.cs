using AwesomeAssertions;
using Pallasite.API;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Packets;
using Pallasite.Game;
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
    public async Task ADyeColoursTheHair_TheNextOneWaitsThreeLevels_TheBleachClears_AndAHairStyleHidesItOnlyWhileWornAsync()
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
        await UseAsync(bot, style, ct); // off: the colour is back
        await HairAsync(server, player, 3, ct);

        await bot.DisposeAsync();
        var (again, _) = await server.EnterGameAsync("pinta", "Pinta", ct);
        await using var __ = again;
        await HairAsync(server, (PlayerEntity)server.Player("Pinta"), 3, ct);
    }
}
