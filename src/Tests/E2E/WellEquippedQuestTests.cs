using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Pallasite.API;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Shop;
using Pallasite.Game;
using Pallasite.Game.Quest;
using Pallasite.Game.World;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>
/// QC-02, M2 "Well Equipped" (sino_02) played by a bot with the real text file: the errand at the general store, the potion bought in its shop
/// (the shop_buy event, from the shop handler after the yang is taken), the class helmet at the armor seller, wearing it (the equip event) and
/// the reward. The two NPCs are the seed's wild dog made NPCs; the shop of the store is a test one at the same id.
/// </summary>
public sealed class WellEquippedQuestTests
{
    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;
    private static readonly uint Helmet = WellEquippedQuest.HelmetOf(EPlayerClass.SURA); // the bot of the tests is a sura

    private static long Total(PlayerEntity p) => new[] { 0, 300, 1100, 2600, 5100 }[p.Player.Level - 1] + p.Player.Experience;

    private static TestServer NewServer()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "content", "quests", "sino_02.json"))) dir = dir.Parent;
        var file = Path.Combine(dir?.FullName ?? throw new FileNotFoundException("content/quests/sino_02.json"), "content", "quests", "sino_02.json");
        return new TestServer
        {
            QuestTexts = new Dictionary<string, string> { ["shipped/sino_02.json"] = File.ReadAllText(file), ["shipped/sino_01.json"] = Newcomer.Shipped("sino_01.json"), ["shipped/sino_01.quest.json"] = Newcomer.Shipped("sino_01.quest.json") },
            Npcs = [WellEquippedQuest.Store, WellEquippedQuest.ArmorSeller, Newcomer.Captain, Newcomer.Guard], // M1 must be on to be done
            GameSettings = o => o.Quests.RefuseBadTexts = true,
        };
    }

    private sealed record Scene(HeadlessClient Bot, PlayerEntity Player, MonsterEntity Store, MonsterEntity Armor, WellEquippedQuest Quest);

    private static async Task<Scene> EnterAsync(TestServer server, string name, bool finishedM1, CancellationToken ct)
    {
        var (bot, _) = await server.EnterGameAsync(name.ToLowerInvariant(), name, ct);
        var player = (PlayerEntity)server.Player(name);
        var shop = new Shop(server.Services.GetRequiredService<IItemManager>(), server.Services.GetRequiredService<ILogger<WellEquippedQuestTests>>());
        shop.AddItem(Newcomer.RedPotion, 1, 50);
        server.Services.GetRequiredService<GameEventManager>().RegisterNpcClickEvent("E2E store", WellEquippedQuest.Store, (p, vid) =>
        {
            shop.Open(p, vid);
            return Task.CompletedTask;
        }, p => p.Name == name);
        var store = server.SpawnGuard(TestServer.WildDog, player.PositionX + 100, player.PositionY, WellEquippedQuest.Store);
        var armor = server.SpawnGuard(TestServer.WildDog, player.PositionX - 100, player.PositionY, WellEquippedQuest.ArmorSeller);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == store.Vid, Timeout, ct);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == armor.Vid, Timeout, ct);
        await server.OnTheTickAsync(() =>
        {
            player.Player.Level = 2;
            player.Player.Experience = 0;
            if (finishedM1) player.QuestOf(Newcomer.Id).State.SetName("done");
        });
        return new Scene(bot, player, store, armor, player.Quests.Values.OfType<WellEquippedQuest>().Single());
    }

    /// <summary>Clicks the NPC and reads pages until one has <paramref name="expected"/> (windows that closed earlier may have left an empty one)</summary>
    private static async Task<QuestPage> TalkAsync(Scene s, MonsterEntity npc, string expected, CancellationToken ct)
    {
        await s.Bot.SendAsync(new ClickNpc { Vid = npc.Vid }, ct);
        while (true)
        {
            var page = await s.Bot.ReadQuestAsync(Timeout, ct);
            if (page.Text.Contains(expected, StringComparison.Ordinal)) return page;
        }
    }

    [Fact]
    public async Task FromTheStoreToTheReward_BuyingAndWearingMoveTheStepsAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer();
        await server.InitializeAsync();
        var s = await EnterAsync(server, "Quipado", finishedM1: true, ct);
        await using var _ = s.Bot;
        await server.OnTheTickAsync(() => s.Player.SetPoint(EPoint.GOLD, 0));

        // the store: the shop and the errand; the errand starts it
        var page = await TalkAsync(s, s.Store, "", ct);
        page.Choices.Should().Equal("E2E store", "Bem Equipado");
        await s.Bot.AnswerQuestAsync(1, ct);
        (await s.Bot.ReadQuestAsync(Timeout, ct)).Text.Should().Contain("Poção Vermelha");
        await s.Bot.ContinueQuestAsync(ct);
        s.Quest.State.Name.Should().Be("buy");

        // without yang the potion is not bought and the step does not move
        await TalkAsync(s, s.Store, "", ct);
        await s.Bot.AnswerQuestAsync(0, ct); // the shop
        var open = await s.Bot.WaitForAsync<ShopOpen>(o => o.Vid == s.Store.Vid, Timeout, ct);
        var offer = open.Items.Single(i => i.ItemId == Newcomer.RedPotion);
        await s.Bot.SendAsync(new ShopBuy { Position = offer.Position, Count = 1 }, ct);
        await s.Bot.WaitForAsync<ShopNotEnoughMoney>(null, Timeout, ct);
        s.Quest.State.Name.Should().Be("buy");

        await server.OnTheTickAsync(() => s.Player.SetPoint(EPoint.GOLD, 500));
        await s.Bot.SendAsync(new ShopBuy { Position = offer.Position, Count = 1 }, ct);
        await s.Bot.WaitForAsync<SetItem>(i => i.ItemId == Newcomer.RedPotion, Timeout, ct);
        await TestServer.WaitUntilAsync(() => Task.FromResult(s.Quest.State.Name == "helmet"), "the potion moved the step", ct);
        await s.Bot.WaitForAsync<ChatOutcoming>(m => m.Message.Contains("Vendedor de Armaduras", StringComparison.Ordinal), Timeout, ct); // where to go next

        // the armor seller gives the helmet of the class, once
        (await TalkAsync(s, s.Armor, "Test Helmet " + Helmet, ct)).Text.Should().Contain("Test Helmet " + Helmet);
        await s.Bot.ContinueQuestAsync(ct);
        var helmet = await s.Bot.WaitForAsync<SetItem>(i => i.ItemId == Helmet, Timeout, ct);
        s.Quest.State.Name.Should().Be("equip");
        (await TalkAsync(s, s.Armor, "inventário", ct)).Text.Should().Contain("inventário");
        await s.Bot.ContinueQuestAsync(ct);
        s.Player.Inventory.Items.Count(i => i.ItemId == Helmet).Should().Be(1, "given once");

        // wearing it
        await s.Bot.SendAsync(new ItemUse { Window = helmet.Window, Position = helmet.Position }, ct);
        await TestServer.WaitUntilAsync(() => Task.FromResult(s.Quest.State.Name == "report"), "wearing the helmet moved the step", ct);

        var (gold, total) = (s.Player.Player.Gold, Total(s.Player));
        (await TalkAsync(s, s.Armor, "Assenta-te bem", ct)).Text.Should().Contain("Assenta-te bem");
        await s.Bot.ContinueQuestAsync(ct);
        s.Player.Player.Gold.Should().Be(gold + 1_500);
        (Total(s.Player) - total).Should().Be(1_800);
        s.Quest.State.Name.Should().Be("done");
        (await TalkAsync(s, s.Armor, "agasalhado", ct)).Text.Should().Contain("agasalhado");
        await s.Bot.ContinueQuestAsync(ct);
        s.Player.Player.Gold.Should().Be(gold + 1_500, "the reward is given once");
    }

    [Fact]
    public async Task WithoutM1_TheStoreOffersNoErrand_AndALostHelmetIsGivenOnceMoreAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer();
        await server.InitializeAsync();
        var s = await EnterAsync(server, "Perdido", finishedM1: false, ct);
        await using var _ = s.Bot;

        // M1 is not done: the click opens the shop at once, no choice
        await s.Bot.SendAsync(new ClickNpc { Vid = s.Store.Vid }, ct);
        await s.Bot.WaitForAsync<ShopOpen>(o => o.Vid == s.Store.Vid, Timeout, ct);
        s.Quest.State.Name.Should().BeEmpty();

        // the helmet was given and is gone: once more, then the seller says to buy one
        await server.OnTheTickAsync(() => s.Quest.State.SetName("equip"));
        (await TalkAsync(s, s.Armor, "Test Helmet " + Helmet, ct)).Text.Should().Contain("Test Helmet " + Helmet);
        await s.Bot.ContinueQuestAsync(ct);
        var helmet = await s.Bot.WaitForAsync<SetItem>(i => i.ItemId == Helmet, Timeout, ct);
        s.Quest.State.GetFlag("elmo_reposto").Should().Be(1);
        await server.OnTheTickAsync(async () => await s.Player.TakeItemAsync(s.Player.Inventory.Items.Single(i => i.ItemId == Helmet), 1));
        (await TalkAsync(s, s.Armor, "Compra outro", ct)).Text.Should().Contain("Compra outro");
        await s.Bot.ContinueQuestAsync(ct);
        s.Player.Inventory.Items.Should().NotContain(i => i.ItemId == Helmet);
        helmet.Should().NotBeNull();
    }
}
