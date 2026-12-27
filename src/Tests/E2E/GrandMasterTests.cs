using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API;
using Pallasite.API.Game.Skills;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Game.Types.Skills;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Quest;
using Pallasite.API.Packets.Skills;
using Pallasite.Game;
using Pallasite.Game.Persistence;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>
/// S1-111: a soul stone used from the client opens the training dialog; the bot picks the skill and confirms, and,
/// with the new character's alignment (0) under the cost, types the word in the text box (QuestInputString). The
/// skill goes up a grade, the stone is gone, the alignment pays the cost, and the read and the wait are saved.
/// The dialog is the shipped script, content/quests/soul_stone.quest
/// </summary>
public sealed class GrandMasterTests : IAsyncLifetime
{
    private readonly TestServer server = new()
    {
        QuestTexts = new Dictionary<string, string> { ["shipped/soul_stone.quest"] = Newcomer.Shipped("soul_stone.quest") },
        GameSettings = o => o.Quests.RefuseBadTexts = true,
    };

    public async ValueTask InitializeAsync() => await server.InitializeAsync();

    public ValueTask DisposeAsync() => server.DisposeAsync();

    private static async Task<string> SaysAsync(HeadlessClient bot, string text, CancellationToken ct) =>
        (await bot.WaitForAsync<QuestScript>(s => s.Source.Replace("[ENTER]", " ", StringComparison.Ordinal).Contains(text, StringComparison.Ordinal), HeadlessClient.DefaultTimeout, ct)).Source;

    /// <summary>What a player had saved before the dialog was a script goes on: the wait that runs, then the grade and the reads of his skill</summary>
    [Fact]
    public async Task WhatWasSavedBefore_GoesOnAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, character) = await server.EnterGameAsync("antigo", "Antigo", ct, EPlayerClassGendered.WARRIOR_MALE);
        var player = (PlayerEntity)server.Player("Antigo");
        var stone = await server.GiveItemAsync(player, TestServer.SoulStone);
        var slot = await bot.WaitForAsync<SetItem>(i => i.ItemId == TestServer.SoulStone, HeadlessClient.DefaultTimeout, ct);
        await bot.SendAsync(new ItemUse { Window = slot.Window, Position = slot.Position }, ct);
        (await SaysAsync(bot, "Tens de escolher um caminho", ct)).Should().EndWith("[DONE]", "he has no skill path");
        var wait = (int)DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 3600;
        await server.OnTheTickAsync(() =>
        {
            player.SetPoint(EPoint.LEVEL, 30);
            player.Skills.SetSkillGroup(ESkillGroup.BRANCH_A);
            player.Skills.SetLevel(ESkill.THREE_WAY_CUT, ESkillLevel.GRAND_MASTER_G1 + 3);
            ((Skill)player.Skills[ESkill.THREE_WAY_CUT]!).GrandMasterReads = 99;
            player.Player.GrandMasterNextReadTime = wait;
            player.AddAlignment(50000);
        });
        await bot.DisposeAsync();
        await TestServer.WaitUntilAsync(async () =>
        {
            using var scope = server.Services.CreateScope();
            var saved = await scope.ServiceProvider.GetRequiredService<IDbPlayerRepository>().GetPlayerAsync(character.Id);
            return server.World.GetPlayer("Antigo") is null && saved?.GrandMasterNextReadTime == wait;
        }, "he is out, with his wait saved", ct);

        var (again, _) = await server.EnterGameAsync("antigo", "Antigo", ct);
        await using var _1 = again;
        player = (PlayerEntity)server.Player("Antigo");
        (await server.ReadAsync(() => player.Player.GrandMasterNextReadTime)).Should().Be(wait);
        await again.SendAsync(new ItemUse { Window = slot.Window, Position = slot.Position }, ct);
        (await SaysAsync(again, "ainda não está preparada", ct)).Should().EndWith("[DONE]", "the wait he had goes on");
        (await server.ReadAsync(() => player.Inventory.Items.Any(i => i.Id == stone.Id))).Should().BeTrue();

        await server.OnTheTickAsync(() => player.Player.GrandMasterNextReadTime = wait - 3601);
        await again.SendAsync(new ItemUse { Window = slot.Window, Position = slot.Position }, ct);
        await SaysAsync(again, "Three Way Cut", ct);
        await again.SendAsync(new QuestAnswer { Answer = 0 }, ct);
        var page = await SaysAsync(again, "Treinar", ct);
        page.Should().Contain("grau 4").And.Contain("2.500").And.NotContain("negativo", "he has 5,000 alignment");
        await again.SendAsync(new QuestAnswer { Answer = 0 }, ct); // no word to type
        await SaysAsync(again, "está agora no grau 5", ct);
        (await server.ReadAsync(() => (((Skill)player.Skills[ESkill.THREE_WAY_CUT]!).GrandMasterReads, player.Alignment, player.Inventory.Items.Any(i => i.Id == stone.Id)))).Should().Be((100, 25000, false));
    }

    [Fact]
    public async Task SoulStone_ChosenAndConfirmed_TrainsTheSkillAndUsesTheStoneUpAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, character) = await server.EnterGameAsync("graomestre", "GraoMestre", ct,
            EPlayerClassGendered.WARRIOR_MALE);
        var player = (PlayerEntity)server.Player("GraoMestre");
        await server.OnTheTickAsync(() =>
        {
            player.SetPoint(EPoint.LEVEL, 30); // a skill group from level 5
            player.Skills.SetSkillGroup(ESkillGroup.BRANCH_A);
            player.Skills.SetLevel(ESkill.THREE_WAY_CUT, ESkillLevel.GRAND_MASTER_G1);
            // past G1's maximum reads: the read cannot fail, whatever the server's random draws
            ((Skill)player.Skills[ESkill.THREE_WAY_CUT]!).GrandMasterReads = 5;
        });
        var stone = await server.GiveItemAsync(player, TestServer.SoulStone);
        var slot = await bot.WaitForAsync<SetItem>(i => i.ItemId == TestServer.SoulStone,
            HeadlessClient.DefaultTimeout, ct);

        await bot.SendAsync(new ItemUse { Window = slot.Window, Position = slot.Position }, ct);
        await bot.WaitForAsync<QuestScript>(s => s.Source.Contains("Three Way Cut"), HeadlessClient.DefaultTimeout,
            ct);
        await bot.SendAsync(new QuestAnswer { Answer = 0 }, ct); // the skill
        await SaysAsync(bot, "vai ficar negativo", ct); // seven lines: the last is on a page of its own, with the question
        await bot.SendAsync(new QuestAnswer { Answer = 254 }, ct);
        await bot.WaitForAsync<QuestScript>(s => s.Source.Contains("Treinar", StringComparison.Ordinal), HeadlessClient.DefaultTimeout, ct);
        await bot.SendAsync(new QuestAnswer { Answer = 0 }, ct); // train
        await bot.WaitForAsync<QuestScript>(s => s.Source.EndsWith("[INPUT]", StringComparison.Ordinal),
            HeadlessClient.DefaultTimeout, ct);
        await bot.SendAsync(new QuestInputString { Message = "train" }, ct);

        await SaysAsync(bot, "está agora no grau 2", ct);
        await bot.WaitForAsync<SkillLevels>(l => l.Skills[(int)ESkill.THREE_WAY_CUT].Level ==
                                                 ESkillLevel.GRAND_MASTER_G2, HeadlessClient.DefaultTimeout, ct);
        var (left, alignment, next) = await server.ReadAsync(() => (player.Inventory.Items.Contains(stone), player.Alignment, player.Player.GrandMasterNextReadTime));
        left.Should().BeFalse();
        alignment.Should().Be(-10000, "G1's need, 1000, in internal units");
        next.Should().BeGreaterThan(
            (int)DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 8 * 3600 - 60);

        // the stone's removal was committed before the read; the read and the wait go with the save at the logout
        await bot.DisposeAsync();
        await TestServer.WaitUntilAsync(async () =>
        {
            using var scope = server.Services.CreateScope();
            var skills = await scope.ServiceProvider.GetRequiredService<IDbPlayerSkillsRepository>()
                .GetPlayerSkillsAsync(character.Id);
            var items = await scope.ServiceProvider.GetRequiredService<IItemRepository>()
                .GetItemAsync(stone.Id);
            var saved = await scope.ServiceProvider.GetRequiredService<IDbPlayerRepository>()
                .GetPlayerAsync(character.Id);
            return server.World.GetPlayer("GraoMestre") is null && items is null && saved?.Alignment == -10000 &&
                   skills.Any(s => s.SkillId == ESkill.THREE_WAY_CUT && s.Level == ESkillLevel.GRAND_MASTER_G2 &&
                                   s.GrandMasterReads == 6);
        }, "the stone is gone, and the trained skill (6 reads) and the alignment are saved", ct);
    }
}
