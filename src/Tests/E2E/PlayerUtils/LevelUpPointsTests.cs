using AwesomeAssertions;
using Pallasite.Game;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Packets;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>A character who levels up one level at a time from 9 to 12 is sent 3 support skill points and the defence of his level, with the points the client shows</summary>
public sealed class LevelUpPointsTests
{
    [Fact]
    public async Task LevellingFrom9To12OneByOne_SendsThreeSupportPoints_AndTheDefenceOfTheLevelAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer { ExtraExperience = "6000\n8000\n9000\n10000\n11000\n12000\n13000\n14000\n" };
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("lvl1", "Lvl1", ct);
        await using var _b = bot;
        var player = (PlayerEntity)server.Player("Lvl1");
        await server.OnTheTickAsync(() => { player.SetPoint(EPoint.LEVEL, 9); player.SendPoints(); });
        await Task.Delay(1500, ct);
        var levels = bot.PacketLog.Select(e => e.Packet).OfType<CharacterPoints>().Select(p => p.Points[(int)EPoint.LEVEL]).ToList();
        levels.Should().Contain(9u, "the points of level 9 were sent");
        bot.PacketLog.Select(e => e.Packet).OfType<CharacterPoints>().Last().Points[(int)EPoint.SUB_SKILL].Should().Be(0, "no support point at level 9");

        for (var level = 10; level <= 12; level++) await server.OnTheTickAsync(() => player.AddPoint(EPoint.LEVEL, 1));

        uint[]? shown = null;
        await TestServer.WaitUntilAsync(() =>
        {
            shown = bot.PacketLog.Select(e => e.Packet).OfType<CharacterPoints>().LastOrDefault(p => p.Points[(int)EPoint.LEVEL] == 12)?.Points;
            return Task.FromResult(shown is not null);
        }, "the points of level 12", ct);
        shown![(int)EPoint.SUB_SKILL].Should().Be(3, "one a level from 10 on");
        var vitality = shown[(int)EPoint.HT];
        shown[(int)EPoint.DEFENCE].Should().Be(12 + (uint)Math.Floor(0.8 * vitality), "the defence of level 12, not the one of the login");
    }
}
