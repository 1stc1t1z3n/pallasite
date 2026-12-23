using AwesomeAssertions;
using Pallasite.API;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Game.Types.Skills;
using Pallasite.API.Packets;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>At the last level a skill book asks for no experience and takes none: the book is used up and the wait is set</summary>
public sealed class SkillBookTests(TestServer server) : IClassFixture<TestServer>
{
    [Fact]
    public async Task AtTheLastLevelWithNoExperience_TheBookIsReadAndUsedUpAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, _) = await server.EnterGameAsync("livrofim", "LivroFim", ct, EPlayerClassGendered.WARRIOR_MALE);
        await using var _ = bot;
        var player = (PlayerEntity)server.Player("LivroFim");
        await server.OnTheTickAsync(() =>
        {
            player.SetPoint(EPoint.LEVEL, 5); // the last of the test's experience table
            player.Player.Experience = 0;
            player.Skills.SetSkillGroup(ESkillGroup.BRANCH_A);
            player.Skills.SetLevel(ESkill.THREE_WAY_CUT, ESkillLevel.MASTER_M1); // an active skill is read from master up
        });
        var book = await server.GiveItemAsync(player, TestServer.SkillBook);
        var slot = await bot.WaitForAsync<SetItem>(i => i.ItemId == TestServer.SkillBook, HeadlessClient.DefaultTimeout, ct);

        await bot.SendAsync(new ItemUse { Window = slot.Window, Position = slot.Position }, ct);

        await TestServer.WaitUntilAsync(() => Task.FromResult(!player.Inventory.Items.Contains(book)), "the book is used up", ct);
        player.Player.Experience.Should().Be(0);
        ((Pallasite.API.Game.Skills.Skill)player.Skills[ESkill.THREE_WAY_CUT]!).NextReadTime.Should().BeGreaterThan((int)DateTimeOffset.UtcNow.ToUnixTimeSeconds());
    }
}
