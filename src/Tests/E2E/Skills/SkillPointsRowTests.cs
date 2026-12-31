using AwesomeAssertions;
using Pallasite.API;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Game.Types.Skills;
using Pallasite.API.Packets;
using Pallasite.Game;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>A skill point, its skill and the player's row are written together: while the row is held by a yang unit, neither is changed</summary>
public sealed class SkillPointsRowTests
{
    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;

    [Fact]
    public async Task APoint_IsSpentOnlyWhenTheRowIsFree_AndThePlayerIsToldAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (bot, player) = await SuraAsync(server, ct);
        await using var _ = bot;
        var told = ToldAsync(bot, ct);

        await server.OnTheTickAsync(() =>
        {
            player.SetPoint(EPoint.SKILL, 1);
            player.BeginYang();
            player.Skills.SkillUp(ESkill.FINGER_STRIKE);
            player.Skills[ESkill.FINGER_STRIKE]!.Level.Should().Be((ESkillLevel)5);
            player.GetPoint(EPoint.SKILL).Should().Be(1u);
            player.EndYang();
        });
        await told;

        await server.OnTheTickAsync(() =>
        {
            player.Skills.SkillUp(ESkill.FINGER_STRIKE);
            player.Skills[ESkill.FINGER_STRIKE]!.Level.Should().Be((ESkillLevel)6);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ASkillReset_IsNotOpenedWhileTheRowIsHeldAsync(bool forgettingBook)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (bot, player) = await SuraAsync(server, ct);
        await using var _ = bot;
        var item = await server.GiveItemAsync(player, forgettingBook ? TestServer.ForgettingBook : TestServer.SkillResetDocument,
            i => i.Sockets[0] = forgettingBook ? (int)ESkill.FINGER_STRIKE : 0);
        var told = ToldAsync(bot, ct);

        await server.OnTheTickAsync(() =>
        {
            player.BeginYang();
            var opened = forgettingBook ? player.ReadForgettingBookAsync(item) : player.ResetSkillWithAsync(item, ESkill.FINGER_STRIKE);
            player.SkillResetInFlight.Should().BeFalse();
            player.Skills[ESkill.FINGER_STRIKE]!.Level.Should().Be((ESkillLevel)5);
            player.Inventory.Items.Should().Contain(item);
            player.EndYang();
        });
        await told;
    }

    private static Task<ChatOutcoming> ToldAsync(HeadlessClient bot, CancellationToken ct) =>
        bot.WaitForAsync<ChatOutcoming>(m => m.Message == Texts.Skills.PointsNotNow.Format(Language.Pt), Timeout, ct);

    private static async Task<(HeadlessClient Bot, PlayerEntity Player)> SuraAsync(TestServer server, CancellationToken ct)
    {
        var (bot, _) = await server.EnterGameAsync("pontos", "Pontos", ct);
        var player = (PlayerEntity)server.Player("Pontos");
        await server.OnTheTickAsync(() =>
        {
            player.SetPoint(EPoint.LEVEL, 30);
            player.Skills.SetSkillGroup(ESkillGroup.BRANCH_A);
            player.Skills.SetLevel(ESkill.FINGER_STRIKE, (ESkillLevel)5);
        });
        return (bot, player);
    }
}
