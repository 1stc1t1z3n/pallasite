using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Skills;
using Pallasite.API.Packets;
using Pallasite.Game;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>The Book of Forgetfulness and the line of the Horse Medal (docs/design/items/items-use.md)</summary>
public sealed class ForgettingBookTests
{
    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;

    private static async Task<ItemUse> GiveAsync(TestServer server, HeadlessClient bot, PlayerEntity player, uint vnum,
        CancellationToken ct, Action<ItemInstance>? setup = null)
    {
        await server.GiveItemAsync(player, vnum, setup);
        var bag = await bot.WaitForAsync<SetItem>(i => i.ItemId == vnum, Timeout, ct);
        return new ItemUse { Window = bag.Window, Position = bag.Position };
    }

    private static Task<ChatOutcoming> SaidAsync(HeadlessClient bot, PlayerEntity player, Text text, CancellationToken ct) =>
        bot.WaitForAsync<ChatOutcoming>(c => c.Message == text.Format(player.Language), Timeout, ct);

    [Fact]
    public async Task TheBook_TakesOnePointOfItsSkill_AndAMasterSkillKeepsTheBookAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("amnesia", "Amnesia", ct);
        await using var _bot = bot;
        var player = (PlayerEntity)server.Player("Amnesia");
        await server.OnTheTickAsync(() =>
        {
            player.SetPoint(EPoint.LEVEL, 40);
            player.Skills.SetSkillGroup(ESkillGroup.BRANCH_A);
            player.Skills.SetLevel(ESkill.FINGER_STRIKE, ESkillLevel.MASTER_M1);
            player.SetPoint(EPoint.SKILL, 0);
        });
        var use = await GiveAsync(server, bot, player, TestServer.ForgettingBook, ct, i => i.Sockets[0] = (int)ESkill.FINGER_STRIKE);

        await bot.SendAsync(use, ct);

        await SaidAsync(bot, player, Texts.Skills.ForgetMaster, ct);
        await server.OnTheTickAsync(() =>
        {
            player.Skills[ESkill.FINGER_STRIKE]!.Level.Should().Be(ESkillLevel.MASTER_M1);
            player.Inventory.Items.Should().Contain(i => i.ItemId == TestServer.ForgettingBook, "kept");
            player.Skills.SetLevel(ESkill.FINGER_STRIKE, ESkillLevel.NORMAL17);
        });

        await bot.SendAsync(use, ct);

        await TestServer.WaitUntilAsync(() => server.ReadAsync(() => player.GetPoint(EPoint.SKILL) == 1 &&
            player.Skills[ESkill.FINGER_STRIKE]!.Level == ESkillLevel.NORMAL17 - 1 &&
            player.Inventory.Items.All(i => i.ItemId != TestServer.ForgettingBook)), "one level down, the point back, the book gone", ct);

        // the first level: the skill is unlearned again
        await server.OnTheTickAsync(() =>
        {
            player.Skills.SetLevel(ESkill.FINGER_STRIKE, (ESkillLevel)1);
            player.SetPoint(EPoint.SKILL, 0);
        });
        var last = await GiveAsync(server, bot, player, TestServer.ForgettingBook, ct, i => i.Sockets[0] = (int)ESkill.FINGER_STRIKE);
        await bot.SendAsync(last, ct);
        await TestServer.WaitUntilAsync(() => server.ReadAsync(() => player.GetPoint(EPoint.SKILL) == 1 &&
            player.Skills[ESkill.FINGER_STRIKE]!.Level == ESkillLevel.UNLEARNED), "unlearned, the point back", ct);

        // a book that is made names a class skill by itself
        var items = server.Services.GetRequiredService<IItemManager>();
        var made = items.CreateItem(items.GetItem(TestServer.ForgettingBook)!);
        ((ESkill)made.Sockets[0]).Should().BeOneOf(Pallasite.Game.Skills.PlayerSkills.ClassSkills);
    }

    [Fact]
    public async Task TheHorseMedal_SaysWhoTakesItAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("medalha", "Medalha", ct);
        await using var _bot = bot;
        var player = (PlayerEntity)server.Player("Medalha");
        var use = await GiveAsync(server, bot, player, TestServer.HorseMedal, ct);

        await bot.SendAsync(use, ct);

        await SaidAsync(bot, player, Texts.Horse.MedalAtStable, ct);
    }
}
