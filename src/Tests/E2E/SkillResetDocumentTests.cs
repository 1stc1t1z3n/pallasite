using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Skills;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Storage;
using Pallasite.API.Packets.PrivateShop;
using Pallasite.API.Packets.Exchange;
using Pallasite.API.Game.Types.Items;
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
    private static string Row(int id, string name, string flags = "ATTACK") =>
        $"{id}\t{name}\t3\t1\t40\t0\tHP\t-60\t0\t0\t0\t0\t-60\t0\t{flags}\t\tNONE\t0\t0\t\t0\t0\tMELEE\t1\t1\t500\t0";

    private static Pallasite.API.Core.Models.ItemInstance Documents(PlayerEntity player) =>
        player.Inventory.Items.Single(i => i.ItemId == TestServer.SkillResetDocument);

    [Fact]
    public async Task TheSkillChosen_IsForgotten_AndItsPointsComeBackAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer { SkillRows = [Row(62, "DragonSwirl"), Row(63, "EnchantedBlade")] };
        await server.InitializeAsync();
        var (bot, player) = await SuraAsync(server, ct);

        await UseAsync(bot, await server.ReadAsync(() => Documents(player)), ct);
        (await bot.ReadQuestAsync(Timeout, ct)).Choices.Should().HaveCount(2, "one class skill, and close");
        await bot.AnswerQuestAsync(1, ct); // close: nothing spent
        await UseAsync(bot, await server.ReadAsync(() => Documents(player)), ct);
        await bot.ReadQuestAsync(Timeout, ct);
        await server.OnTheTickAsync(() => Documents(player).Count.Should().Be(2));
        await bot.AnswerQuestAsync(0, ct);
        await bot.ReadQuestAsync(Timeout, ct);
        await bot.AnswerQuestAsync(0, ct);
        await bot.ReadQuestAsync(Timeout, ct); // cannot be undone
        await bot.AnswerQuestAsync(0, ct);
        await TestServer.WaitUntilAsync(() => Task.FromResult(player.GetPoint(EPoint.SKILL) == 17), "17 points back", ct);
        player.Skills[ESkill.FINGER_STRIKE]!.Level.Should().Be(ESkillLevel.UNLEARNED);
        await server.OnTheTickAsync(() => Documents(player).Count.Should().Be(1));
        await server.WaitOnTheTickAsync(() => !player.IsHeld(Documents(player)), "the reset is written", ct);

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
        await UseAsync(bot, await server.ReadAsync(() => Documents(player)), ct);
        await nothing;

        await bot.DisposeAsync();
        await TestServer.WaitUntilAsync(() => Task.FromResult(server.World.GetPlayer("Esquece") is null), "saved and gone", ct);
        var (again, _) = await server.EnterGameAsync("esquece", "Esquece", ct);
        await using var __ = again;
        var back = (PlayerEntity)server.Player("Esquece");
        back.Skills[ESkill.FINGER_STRIKE]!.Level.Should().Be(ESkillLevel.UNLEARNED);
        back.GetPoint(EPoint.SKILL).Should().Be(17);
        await server.OnTheTickAsync(() => Documents(back).Count.Should().Be(1));
    }

    /// <summary>Whatever happens while the last question is open, the last yes looks again: nothing is forgotten and nothing spent</summary>
    [Theory]
    [InlineData("dropped")]
    [InlineData("trade")]
    [InlineData("shop")]
    [InlineData("storage")]
    [InlineData("a choice that is not there")]
    public async Task WhileTheLastQuestionIsOpen_NothingIsForgottenAsync(string what)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer { GameSettings = o => o.Storage.OpenFee = 0 };
        await server.InitializeAsync();
        var (bot, player) = await SuraAsync(server, ct);
        await using var _ = bot;
        var (other, _) = await server.EnterGameAsync("parceiro", "Parceiro", ct);
        await using var __ = other;
        var partner = server.Player("Parceiro");
        var keeper = server.SpawnMonster(TestServer.WildDog, player.PositionX + 100, player.PositionY);
        await bot.WaitForAsync<SpawnCharacter>(x => x.Vid == partner.Vid, Timeout, ct);
        await bot.WaitForAsync<SpawnCharacter>(x => x.Vid == keeper.Vid, Timeout, ct);
        var documents = await server.ReadAsync(() => Documents(player));
        var cell = (ushort)documents.Position;

        if (what == "storage") // the storage opens at its keeper, so before the question
        {
            await server.OnTheTickAsync(() => player.Storage.Open(player, keeper));
            await bot.WaitForAsync<ChatOutcoming>(m => m.Message == "ShowMeSafeboxPassword", Timeout, ct);
            await bot.ChatAsync("/safebox_password 000000", ct);
            await bot.WaitForAsync<SafeboxSize>(x => x.WindowSize > 0, Timeout, ct);
        }

        await UseAsync(bot, documents, ct);
        await bot.ReadQuestAsync(Timeout, ct);
        await bot.AnswerQuestAsync(0, ct);
        await bot.ReadQuestAsync(Timeout, ct);
        await bot.AnswerQuestAsync(0, ct);
        await bot.ReadQuestAsync(Timeout, ct);
        switch (what)
        {
            case "dropped":
                await server.OnTheTickAsync(() => player.RemoveItem(documents));
                break;
            case "trade":
                await bot.SendAsync(new ExchangeRequest { Action = ExchangeAction.Start, Arg1 = partner.Vid }, ct);
                await bot.WaitForAsync<ExchangeReply>(r => r.Event == ExchangeEvent.Start, Timeout, ct);
                await bot.SendAsync(new ExchangeRequest { Action = ExchangeAction.ItemAdd, Slot = 0, Window = documents.Window, Cell = cell }, ct);
                await other.WaitForAsync<ExchangeReply>(r => r.Event == ExchangeEvent.ItemAdd, Timeout, ct);
                break;
            case "shop":
                await bot.SendAsync(new MyShopBuild
                {
                    Sign = "Loja", Items = [new MyShopItem { ItemId = documents.ItemId, Count = 2, Window = documents.Window, Position = cell, Price = 300, DisplayPosition = 0 }]
                }, ct);
                await bot.WaitForAsync<ShopSign>(x => x.Vid == player.Vid, Timeout, ct);
                break;
            case "storage":
                await bot.SendAsync(new SafeboxCheckin { StoragePosition = 1, Window = WindowType.INVENTORY, Position = cell }, ct);
                await server.WaitOnTheTickAsync(() => !player.Inventory.Items.Contains(documents), "stored", ct);
                break;
        }

        await bot.AnswerQuestAsync(what == "a choice that is not there" ? (byte)9 : (byte)0, ct);
        await bot.SendAsync(new TargetChange { TargetVid = player.Vid }, ct); // a later packet: the answer was handled
        await bot.WaitForAsync<SetTarget>(t => t.TargetVid == player.Vid, Timeout, ct);

        await server.OnTheTickAsync(() =>
        {
            player.Skills[ESkill.FINGER_STRIKE]!.Level.Should().Be(ESkillLevel.MASTER_M1);
            player.GetPoint(EPoint.SKILL).Should().Be(0);
            documents.Count.Should().Be(2);
        });
    }

    /// <summary>The promise is the document's alone: the full reset (the paid one, the staff's) gives none, and takes none away</summary>
    [Fact]
    public async Task OnlyTheDocumentPromisesAMaster_AndAFullResetKeepsThePromiseAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (bot, player) = await SuraAsync(server, ct);
        await using var _ = bot;

        ESkillLevel RaisedTo17()
        {
            player.Skills.ClearSkills();
            player.Skills.SetLevel(ESkill.FINGER_STRIKE, ESkillLevel.NORMAL17 - 1);
            player.Skills.SkillUp(ESkill.FINGER_STRIKE);
            return player.Skills[ESkill.FINGER_STRIKE]!.Level;
        }

        await server.OnTheTickAsync(() =>
        {
            player.Random = new EveryDrawFails();
            player.SetPoint(EPoint.LEVEL, 40);
            RaisedTo17().Should().Be(ESkillLevel.NORMAL17, "a full reset promises nothing");
        });

        await UseAsync(bot, await server.ReadAsync(() => Documents(player)), ct);
        await bot.ReadQuestAsync(Timeout, ct);
        await bot.AnswerQuestAsync(0, ct);
        await bot.ReadQuestAsync(Timeout, ct);
        await bot.AnswerQuestAsync(0, ct);
        await bot.ReadQuestAsync(Timeout, ct);
        await bot.AnswerQuestAsync(0, ct);
        await server.WaitOnTheTickAsync(() => player.Skills[ESkill.FINGER_STRIKE]!.Level == ESkillLevel.UNLEARNED && !player.IsHeld(Documents(player)), "forgotten and written", ct);

        await server.OnTheTickAsync(() => RaisedTo17().Should().Be(ESkillLevel.MASTER_M1, "the full reset in between took nothing away"));
    }

    /// <summary>A skill that points cannot raise gives none back, so it is not in the list</summary>
    [Fact]
    public async Task ASkillThatPointsCannotRaise_IsNotInTheListAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer { SkillRows = [Row(62, "BooksOnly", "ATTACK,DISABLE_BY_POINT_UP")] };
        await server.InitializeAsync();
        var (bot, player) = await SuraAsync(server, ct);
        await using var _ = bot;
        await server.OnTheTickAsync(() => player.Skills.SetLevel(ESkill.DRAGON_SWIRL, ESkillLevel.NORMAL17));

        await UseAsync(bot, await server.ReadAsync(() => Documents(player)), ct);

        (await bot.ReadQuestAsync(Timeout, ct)).Choices.Should().HaveCount(2, "the one skill points raise, and close");
    }

    /// <summary>The points that came back are spent while the write is still being tried, and the write is refused: nothing goes under zero</summary>
    [Fact]
    public async Task ARefusedWriteAfterThePointsWereSpent_DoesNotGoUnderZeroAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (bot, player) = await SuraAsync(server, ct);
        await using var _ = bot;
        server.Services.GetRequiredService<WriteBehindQueue>().RetryBaseDelay = TimeSpan.FromMilliseconds(200);
        await using (var scope = server.Services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<GameDbContext>().Database.ExecuteSqlRawAsync(
                "CREATE TRIGGER refuse_reset BEFORE UPDATE ON Items BEGIN SELECT RAISE(ABORT, 'refused'); END;", ct);

        await UseAsync(bot, await server.ReadAsync(() => Documents(player)), ct);
        await bot.ReadQuestAsync(Timeout, ct);
        await bot.AnswerQuestAsync(0, ct);
        await bot.ReadQuestAsync(Timeout, ct);
        await bot.AnswerQuestAsync(0, ct);
        await bot.ReadQuestAsync(Timeout, ct);
        await bot.AnswerQuestAsync(0, ct);
        await TestServer.WaitUntilAsync(() => Task.FromResult(player.GetPoint(EPoint.SKILL) == 17), "given back, not yet written", ct);
        await server.OnTheTickAsync(() => player.SetPoint(EPoint.SKILL, 3));
        await TestServer.WaitUntilAsync(() => Task.FromResult(server.World.GetPlayer("Esquece") is null), "the session ends", ct);
        // the player leaves the world at once; the refused write is undone when its answer gets back to the tick
        await server.WaitOnTheTickAsync(() => !player.SkillResetInFlight, "the refused write is undone", ct);
        (await server.ReadAsync(() => player.GetPoint(EPoint.SKILL))).Should().Be(0);

        // and what he logs in with: nothing was stored of the reset
        var (again, _) = await server.EnterGameAsync("esquece", "Esquece", ct);
        await using var __ = again;
        var back = (PlayerEntity)server.Player("Esquece");
        (await server.ReadAsync(() => (back.GetPoint(EPoint.SKILL), back.Skills[ESkill.FINGER_STRIKE]!.Level))).Should().Be((0u, ESkillLevel.MASTER_M1));
    }

    /// <summary>While the reset is being written its points cannot be spent: a refused write leaves skill, points and levels as before</summary>
    [Fact]
    public async Task WhileTheResetIsWritten_NoSkillIsRaisedWithAPointAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer { SkillRows = [Row(62, "DragonSwirl")] };
        await server.InitializeAsync();
        var (bot, player) = await SuraAsync(server, ct);
        await using var _ = bot;
        server.Services.GetRequiredService<WriteBehindQueue>().RetryBaseDelay = TimeSpan.FromMilliseconds(200);
        await using (var scope = server.Services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<GameDbContext>().Database.ExecuteSqlRawAsync(
                "CREATE TRIGGER refuse_reset BEFORE UPDATE ON Items BEGIN SELECT RAISE(ABORT, 'refused'); END;", ct);

        await UseAsync(bot, await server.ReadAsync(() => Documents(player)), ct);
        await bot.ReadQuestAsync(Timeout, ct);
        await bot.AnswerQuestAsync(0, ct);
        await bot.ReadQuestAsync(Timeout, ct);
        await bot.AnswerQuestAsync(0, ct);
        await bot.ReadQuestAsync(Timeout, ct);
        await bot.AnswerQuestAsync(0, ct);
        await TestServer.WaitUntilAsync(() => Task.FromResult(player.GetPoint(EPoint.SKILL) == 17), "given back, not yet written", ct);
        await bot.ChatAsync($"/skillup {(int)ESkill.DRAGON_SWIRL}", ct);
        await TestServer.WaitUntilAsync(() => Task.FromResult(server.World.GetPlayer("Esquece") is null), "the session ends", ct);

        // the player leaves the world at once; the refused write is undone when its answer gets back to the tick
        await server.WaitOnTheTickAsync(() => !player.SkillResetInFlight, "the refused write is undone", ct);

        (await server.ReadAsync(() => (player.Skills[ESkill.FINGER_STRIKE]!.Level, player.Skills[ESkill.DRAGON_SWIRL]!.Level, player.GetPoint(EPoint.SKILL))))
            .Should().Be((ESkillLevel.MASTER_M1, ESkillLevel.UNLEARNED, 0u));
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

        await UseAsync(bot, await server.ReadAsync(() => Documents(player)), ct);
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
        await server.OnTheTickAsync(() => Documents(back).Count.Should().Be(2));
    }
}
