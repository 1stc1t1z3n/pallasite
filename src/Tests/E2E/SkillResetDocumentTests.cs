using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Skills;
using Pallasite.API.Packets;
using Pallasite.Game;
using Pallasite.Game.Persistence;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>The Skill Reset Document (docs/design/skill-reset-document.md)</summary>
public sealed class SkillResetDocumentTests
{
    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;

    private static Task UseAsync(HeadlessClient bot, Pallasite.API.Core.Models.ItemInstance item, CancellationToken ct) =>
        bot.SendAsync(new ItemUse { Window = item.Window, Position = (ushort)item.Position }, ct);

    /// <summary>A sura with one skill at M1 and no free point, saved and logged in again, with two documents</summary>
    private static async Task<(HeadlessClient Bot, PlayerEntity Player)> SuraAsync(TestServer server, CancellationToken ct)
    {
        var (first, _) = await server.EnterGameAsync("esquece", "Esquece", ct);
        var before = (PlayerEntity)server.Player("Esquece");
        await server.OnTheTickAsync(() =>
        {
            before.SetPoint(EPoint.LEVEL, 40);
            before.Skills.SetSkillGroup(ESkillGroup.BRANCH_A);
            before.Skills.SetLevel(ESkill.FINGER_STRIKE, ESkillLevel.MASTER_M1);
            before.SetPoint(EPoint.SKILL, 0);
        });
        await server.GiveItemAsync(before, TestServer.SkillResetDocument, i => i.Count = 2);
        await first.DisposeAsync();
        await TestServer.WaitUntilAsync(() => Task.FromResult(server.World.GetPlayer("Esquece") is null), "saved and gone", ct);
        var (bot, _) = await server.EnterGameAsync("esquece", "Esquece", ct);
        return (bot, (PlayerEntity)server.Player("Esquece"));
    }

    /// <summary>A plain sura skill for the test's table, which has one only</summary>
    private static string Row(int id, string name) =>
        $"{id}\t{name}\t3\t1\t40\t0\tHP\t-60\t0\t0\t0\t0\t-60\t0\tATTACK\t\tNONE\t0\t0\t\t0\t0\tMELEE\t1\t1\t500\t0";

    private static Pallasite.API.Core.Models.ItemInstance Documents(PlayerEntity player) =>
        player.Inventory.Items.Single(i => i.ItemId == TestServer.SkillResetDocument);

    [Fact]
    public async Task TheSkillChosen_IsForgotten_AndItsPointsComeBackAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer { SkillRows = [Row(62, "DragonSwirl"), Row(63, "EnchantedBlade")] };
        await server.InitializeAsync();
        var (bot, player) = await SuraAsync(server, ct);

        await UseAsync(bot, Documents(player), ct);
        (await bot.ReadQuestAsync(Timeout, ct)).Choices.Should().HaveCount(2, "one class skill, and close");
        await bot.AnswerQuestAsync(1, ct); // close: nothing spent
        await UseAsync(bot, Documents(player), ct);
        await bot.ReadQuestAsync(Timeout, ct);
        Documents(player).Count.Should().Be(2);
        await bot.AnswerQuestAsync(0, ct);
        await bot.ReadQuestAsync(Timeout, ct);
        await bot.AnswerQuestAsync(0, ct);
        await bot.ReadQuestAsync(Timeout, ct); // cannot be undone
        await bot.AnswerQuestAsync(0, ct);
        await TestServer.WaitUntilAsync(() => Task.FromResult(player.GetPoint(EPoint.SKILL) == 17), "17 points back", ct);
        player.Skills[ESkill.FINGER_STRIKE]!.Level.Should().Be(ESkillLevel.UNLEARNED);
        Documents(player).Count.Should().Be(1);
        await TestServer.WaitUntilAsync(() => Task.FromResult(!player.IsHeld(Documents(player))), "the reset is written", ct);

        // the first skill raised to 17 with a point is a Master for certain, and only the first
        await server.OnTheTickAsync(() =>
        {
            player.Random = new EveryDrawFails();
            player.Skills.SetLevel(ESkill.DRAGON_SWIRL, ESkillLevel.NORMAL17 - 1);
            player.Skills.SetLevel(ESkill.ENCHANTED_BLADE, ESkillLevel.NORMAL17 - 1);
            player.Skills.SkillUp(ESkill.DRAGON_SWIRL);
            player.Skills.SkillUp(ESkill.ENCHANTED_BLADE);
            player.Skills[ESkill.DRAGON_SWIRL]!.Level.Should().Be(ESkillLevel.MASTER_M1);
            player.Skills[ESkill.ENCHANTED_BLADE]!.Level.Should().Be(ESkillLevel.NORMAL17);
            player.Skills.SetLevel(ESkill.DRAGON_SWIRL, ESkillLevel.UNLEARNED);
            player.Skills.SetLevel(ESkill.ENCHANTED_BLADE, ESkillLevel.UNLEARNED);
            player.SetPoint(EPoint.SKILL, 17);
        });

        var nothing = bot.WaitForAsync<ChatOutcoming>(m => m.Message == Texts.Skills.NothingToReset.Format(Language.Pt), Timeout, ct);
        await UseAsync(bot, Documents(player), ct);
        await nothing;

        await bot.DisposeAsync();
        await TestServer.WaitUntilAsync(() => Task.FromResult(server.World.GetPlayer("Esquece") is null), "saved and gone", ct);
        var (again, _) = await server.EnterGameAsync("esquece", "Esquece", ct);
        await using var __ = again;
        var back = (PlayerEntity)server.Player("Esquece");
        back.Skills[ESkill.FINGER_STRIKE]!.Level.Should().Be(ESkillLevel.UNLEARNED);
        back.GetPoint(EPoint.SKILL).Should().Be(17);
        Documents(back).Count.Should().Be(1);
    }

    /// <summary>The document goes while the question is open: the last yes finds it gone and nothing happens</summary>
    [Fact]
    public async Task ADocumentDroppedWhileTheQuestionIsOpen_ResetsNothingAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (bot, player) = await SuraAsync(server, ct);
        await using var _ = bot;
        var documents = Documents(player);

        await UseAsync(bot, documents, ct);
        await bot.ReadQuestAsync(Timeout, ct);
        await bot.AnswerQuestAsync(0, ct);
        await bot.ReadQuestAsync(Timeout, ct);
        await bot.AnswerQuestAsync(0, ct);
        await bot.ReadQuestAsync(Timeout, ct);
        await server.OnTheTickAsync(() => player.RemoveItem(documents));
        await bot.AnswerQuestAsync(0, ct);

        await TestServer.WaitUntilAsync(() => Task.FromResult(player.CurrentQuest is null), "the window is over", ct);
        await server.OnTheTickAsync(() =>
        {
            player.Skills[ESkill.FINGER_STRIKE]!.Level.Should().Be(ESkillLevel.MASTER_M1);
            player.GetPoint(EPoint.SKILL).Should().Be(0);
        });
    }

    private sealed class EveryDrawFails : Random
    {
        public override int Next(int minValue, int maxValue) => maxValue - 1;
    }

    [Fact]
    public async Task ARefusedWrite_KeepsTheDocumentAndTheSkillAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (bot, player) = await SuraAsync(server, ct);
        server.Services.GetRequiredService<WriteBehindQueue>().RetryBaseDelay = TimeSpan.FromMilliseconds(1);
        await using (var scope = server.Services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<GameDbContext>().Database.ExecuteSqlRawAsync(
                "CREATE TRIGGER refuse_reset BEFORE UPDATE ON Items BEGIN SELECT RAISE(ABORT, 'refused'); END;", ct);

        await UseAsync(bot, Documents(player), ct);
        await bot.ReadQuestAsync(Timeout, ct);
        await bot.AnswerQuestAsync(0, ct);
        await bot.ReadQuestAsync(Timeout, ct);
        await bot.AnswerQuestAsync(0, ct);
        await bot.ReadQuestAsync(Timeout, ct); // cannot be undone
        await bot.AnswerQuestAsync(0, ct);
        await TestServer.WaitUntilAsync(() => Task.FromResult(server.World.GetPlayer("Esquece") is null), "the session ends", ct);

        await bot.DisposeAsync();
        var (again, _) = await server.EnterGameAsync("esquece", "Esquece", ct);
        await using var __ = again;
        var back = (PlayerEntity)server.Player("Esquece");
        back.Skills[ESkill.FINGER_STRIKE]!.Level.Should().Be(ESkillLevel.MASTER_M1);
        back.GetPoint(EPoint.SKILL).Should().Be(0);
        Documents(back).Count.Should().Be(2);
    }
}
