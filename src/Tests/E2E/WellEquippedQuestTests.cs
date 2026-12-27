using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Pallasite.API;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Game.Types.Quest;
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
    private static readonly uint Helmet = WellEquipped.HelmetOf(EPlayerClass.SURA); // the bot of the tests is a sura

    private static long Total(PlayerEntity p) => new[] { 0, 300, 1100, 2600, 5100 }[p.Player.Level - 1] + p.Player.Experience;

    private static TestServer NewServer(string? errand = null) => new()
    {
        QuestTexts = new Dictionary<string, string> { ["shipped/sino_02.quest"] = Newcomer.Shipped("sino_02.quest"), ["shipped/sino_01.quest"] = Newcomer.Shipped("sino_01.quest") }
            .Concat(errand is null ? [] : [KeyValuePair.Create("two_potions.quest", errand)]).ToDictionary(),
        Npcs = [WellEquipped.Store, WellEquipped.ArmorSeller, Newcomer.Captain, Newcomer.Guard], // M1 must be on to be done
        GameSettings = o => o.Quests.RefuseBadTexts = true,
    };

    /// <summary>
    /// The button of a person's menu is pressed by its text, not by its place: the click events of a shop are process-wide and every test server alive in the process
    /// adds its own to the same person, so the shop buttons come in any number before the quest's one
    /// </summary>
    private static byte ButtonOf(QuestPage menu, string text, string because = "")
    {
        menu.Choices.Count(c => c == text).Should().Be(1, $"the menu has the button once; buttons: {string.Join("|", menu.Choices)} {because}");
        return (byte)menu.Choices.ToList().IndexOf(text);
    }

    private sealed record Scene(HeadlessClient Bot, PlayerEntity Player, MonsterEntity Store, MonsterEntity Armor, Pallasite.Game.Quest.Quest Quest);

    private static async Task<Scene> EnterAsync(TestServer server, string name, bool finishedM1, CancellationToken ct)
    {
        var (bot, _) = await server.EnterGameAsync(name.ToLowerInvariant(), name, ct);
        var player = (PlayerEntity)server.Player(name);
        var shop = new Shop(server.Services.GetRequiredService<IItemManager>(), server.Services.GetRequiredService<ILogger<WellEquippedQuestTests>>());
        shop.AddItem(Newcomer.RedPotion, 1, 50);
        server.Services.GetRequiredService<GameEventManager>().RegisterNpcClickEvent("E2E store", WellEquipped.Store, (p, vid) =>
        {
            shop.Open(p, vid);
            return Task.CompletedTask;
        }, p => p.Name == name);
        var store = server.SpawnGuard(TestServer.WildDog, player.PositionX + 100, player.PositionY, WellEquipped.Store);
        var armor = server.SpawnGuard(TestServer.WildDog, player.PositionX - 100, player.PositionY, WellEquipped.ArmorSeller);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == store.Vid, Timeout, ct);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == armor.Vid, Timeout, ct);
        await server.OnTheTickAsync(() =>
        {
            player.Player.Level = 2;
            player.Player.Experience = 0;
            if (finishedM1) player.QuestOf(Newcomer.Id).State.SetName("done");
        });
        return new Scene(bot, player, store, armor, player.QuestOf(WellEquipped.Id));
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

    /// <summary>
    /// The next page that has a window. A page with the no-window skin is what a window that closes sends, and the client shows nothing for it, so it is the only kind
    /// skipped; anything else that comes is what the player would see, and is kept in <paramref name="seen"/> for the failure message
    /// </summary>
    private static async Task<QuestPage> NextWindowAsync(Scene s, List<string> seen, CancellationToken ct)
    {
        while (true)
        {
            var page = await s.Bot.ReadQuestAsync(Timeout, ct);
            seen.Add($"skin {page.Skin}: [{page.Text}] buttons: {string.Join("|", page.Choices)}");
            if (page.Skin != (byte)QuestSkin.NO_WINDOW) return page;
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
        await s.Bot.AnswerQuestAsync(ButtonOf(page, "Bem Equipado"), ct);
        (await s.Bot.ReadQuestAsync(Timeout, ct)).Text.Should().Contain("Poção Vermelha");
        await s.Bot.AnswerQuestAsync(0, ct); // the offer asks: accepted
        await TestServer.WaitUntilAsync(() => Task.FromResult(s.Quest.State.Name == "buy"), "the errand is accepted", ct);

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
        await server.OnTheTickAsync(() => s.Player.Inventory.Items.Count(i => i.ItemId == Helmet).Should().Be(1, "given once"));

        // wearing it
        await s.Bot.SendAsync(new ItemUse { Window = helmet.Window, Position = helmet.Position }, ct);
        await TestServer.WaitUntilAsync(() => Task.FromResult(s.Quest.State.Name == "report"), "wearing the helmet moved the step", ct);

        var (gold, total) = (s.Player.Player.Gold, Total(s.Player));
        (await TalkAsync(s, s.Armor, "Assenta-te bem", ct)).Text.Should().Contain("Assenta-te bem");
        await s.Bot.ContinueQuestAsync(ct);
        s.Player.Player.Gold.Should().Be(gold + 1_500);
        (Total(s.Player) - total).Should().Be(1_800);
        s.Quest.State.Name.Should().Be("done");
        await s.Bot.SendAsync(new ClickNpc { Vid = s.Armor.Vid }, ct);
        await Task.Delay(500, ct);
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
        await server.OnTheTickAsync(() => s.Quest.State.GetFlag("replaced").Should().Be(1));
        await server.OnTheTickAsync(async () => await s.Player.TakeItemAsync(s.Player.Inventory.Items.Single(i => i.ItemId == Helmet), 1));
        (await TalkAsync(s, s.Armor, "Compra um igual", ct)).Text.Should().Contain("Compra um igual");
        await s.Bot.ContinueQuestAsync(ct);
        await server.OnTheTickAsync(() => s.Player.Inventory.Items.Should().NotContain(i => i.ItemId == Helmet));
        helmet.Should().NotBeNull();
    }

    /// <summary>A player saved by the JSON file that was here before the script: every state it wrote plays on after a login, with the same lines</summary>
    [Theory]
    [InlineData("buy", 0, false, "Poção Vermelha", "buy")]
    [InlineData("helmet", 0, false, "Test Helmet", "equip")]
    [InlineData("equip", 0, false, "Test Helmet", "equip")]
    [InlineData("equip", 1, false, "Compra um igual", "equip")]
    [InlineData("equip", 0, true, "inventário", "equip")]
    [InlineData("report", 0, false, "Assenta-te bem", "done")]
    public async Task ASavedState_PlaysOnFromWhereTheClassLeftItAsync(string saved, int again, bool holds, string said, string after)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer();
        await server.InitializeAsync();
        var before = await EnterAsync(server, "Gravado", finishedM1: true, ct);
        await server.OnTheTickAsync(() =>
        {
            before.Quest.State.SetName(saved);
            if (again != 0) before.Quest.State.SetFlag("elmo_reposto", again); // the name it had in the file
        });
        if (holds) await server.GiveItemAsync(before.Player, Helmet);
        await before.Bot.DisposeAsync();
        await TestServer.WaitUntilAsync(() => Task.FromResult(server.World.GetPlayer("Gravado") is null), "the logout", ct);
        var s = await EnterAsync(server, "Gravado", finishedM1: true, ct);
        await using var _ = s.Bot;
        s.Quest.Should().NotBeSameAs(before.Quest);

        if (saved == "buy")
        {
            // the store has two people to answer for it: the shop and the quest, in a menu; the quest is the second button
            var seen = new List<string>();
            await s.Bot.SendAsync(new ClickNpc { Vid = s.Store.Vid }, ct);
            var menu = await NextWindowAsync(s, seen, ct);
            await s.Bot.AnswerQuestAsync(ButtonOf(menu, "Bem Equipado", $"seen: {string.Join(" ;; ", seen)}"), ct);
            var page = await NextWindowAsync(s, seen, ct);
            page.Text.Should().Contain(said, $"the page after the answer is the errand's; seen: {string.Join(" ;; ", seen)}; server said: {string.Join(" ;; ", server.Logs.Where(l => l.Contains("quest answer", StringComparison.OrdinalIgnoreCase) || l.Contains("NPC event failed", StringComparison.Ordinal)))}");
        }
        else
        {
            (await TalkAsync(s, s.Armor, said, ct)).Text.Should().Contain(said);
        }

        await s.Bot.ContinueQuestAsync(ct);
        s.Quest.State.Name.Should().Be(after);
        if (saved == "equip" && !holds && again == 0) await server.OnTheTickAsync(() => s.Quest.State.GetFlag("replaced").Should().Be(1, "the second helmet is the last"));
    }

    /// <summary>The server stopped after the helmet was paid and before the step moved: it is not given again, and the quest goes on</summary>
    [Fact]
    public async Task AStopAfterTheHelmetWasPaid_GivesNoSecondOne_AndGoesOnAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer();
        await server.InitializeAsync();
        var before = await EnterAsync(server, "Parado", finishedM1: true, ct);
        await server.OnTheTickAsync(() =>
        {
            before.Quest.State.SetName("helmet");
            before.Quest.State.SetFlag("paid_first_helmet", 1);
        });
        await server.GiveItemAsync(before.Player, Helmet);
        var s = await AgainAsync(server, before, "Parado", ct);
        await using var _ = s.Bot;

        await TalkAsync(s, s.Armor, "Test Helmet", ct);
        await s.Bot.ContinueQuestAsync(ct);

        s.Quest.State.Name.Should().Be("equip");
        await server.OnTheTickAsync(() => s.Player.Inventory.Items.Count(i => i.ItemId == Helmet).Should().Be(1, "it was paid before the stop"));
    }

    /// <summary>He saved with the helmet on, in the step that asks for it: the goal is met at once when he comes back</summary>
    [Fact]
    public async Task AHelmetThatWasPutOnBefore_CountsAtTheLoginAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer();
        await server.InitializeAsync();
        var before = await EnterAsync(server, "Vestido", finishedM1: true, ct);
        await server.GiveItemAsync(before.Player, Helmet);
        var helmet = await before.Bot.WaitForAsync<SetItem>(i => i.ItemId == Helmet, Timeout, ct);
        await before.Bot.SendAsync(new ItemUse { Window = helmet.Window, Position = helmet.Position }, ct);
        await TestServer.WaitUntilAsync(() => Task.FromResult(before.Player.Inventory.EquipmentWindow.Head?.ItemId == Helmet), "the helmet is on", ct);
        await server.OnTheTickAsync(() => before.Quest.State.SetName("equip"));

        var s = await AgainAsync(server, before, "Vestido", ct);
        await using var _ = s.Bot;

        await TestServer.WaitUntilAsync(() => Task.FromResult(s.Quest.State.Name == "report"), "what he wears counts", ct);
    }

    private static async Task<Scene> AgainAsync(TestServer server, Scene before, string name, CancellationToken ct)
    {
        await before.Bot.DisposeAsync();
        await TestServer.WaitUntilAsync(() => Task.FromResult(server.World.GetPlayer(name) is null), "the logout", ct);
        return await EnterAsync(server, name, finishedM1: true, ct);
    }

    /// <summary>A goal of two potions counts each purchase, also after one was sold back</summary>
    [Fact]
    public async Task AGoalOfTwo_CountsEachPurchase_AlsoAfterASaleAsync()
    {
        const string Errand = """
            // Two potions for the road.
            quest two_potions "Duas Poções" | "Two Potions"

            npc armor = 9002
            item red_potion = 27001

            start {
                from armor
                offer {
                    armor: "Compra 2 poções." | "Buy 2 potions."
                }
            }

            step shopping {
                goal potions: buy 2 red_potion "Poções" | "Potions"
                back to armor "Voltar" | "Go back"

                on talk armor {
                    if not done {
                        armor: "Falta {left:potions}." | "{left:potions} to go."
                        stop
                    }
                    finish {
                        yang 10
                    }
                }
            }
            """;
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer(Errand.ReplaceLineEndings("\n"));
        await server.InitializeAsync();
        var s = await EnterAsync(server, "Comprador", finishedM1: false, ct);
        await using var _ = s.Bot;
        var quest = s.Player.QuestOf("two_potions");
        await server.OnTheTickAsync(() =>
        {
            quest.State.SetName("shopping");
            s.Player.SetPoint(EPoint.GOLD, 500);
        });
        await s.Bot.SendAsync(new ClickNpc { Vid = s.Store.Vid }, ct);
        var offer = (await s.Bot.WaitForAsync<ShopOpen>(o => o.Vid == s.Store.Vid, Timeout, ct)).Items.Single(i => i.ItemId == Newcomer.RedPotion);

        await s.Bot.SendAsync(new ShopBuy { Position = offer.Position, Count = 1 }, ct);
        var potion = await s.Bot.WaitForAsync<SetItem>(i => i.ItemId == Newcomer.RedPotion, Timeout, ct);
        await server.WaitOnTheTickAsync(() => quest.State.GetFlag("potions") == 1, "the first", ct);
        await s.Bot.SendAsync(new ShopSell { Position = (byte)potion.Position, Count = 1 }, ct);
        await server.WaitOnTheTickAsync(() => !s.Player.Inventory.Items.Any(i => i.ItemId == Newcomer.RedPotion), "it is sold", ct);
        await server.OnTheTickAsync(() => quest.State.GetFlag("potions").Should().Be(1, "a sale takes nothing back"));
        await s.Bot.SendAsync(new ShopBuy { Position = offer.Position, Count = 1 }, ct);

        await server.WaitOnTheTickAsync(() => quest.State.GetFlag("potions") == 2, "the second", ct);
    }

    [Fact]
    public async Task ADoneQuest_SaysNothingAtTheArmorSellerAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer();
        await server.InitializeAsync();
        var s = await EnterAsync(server, "Feito", finishedM1: true, ct);
        await using var _ = s.Bot;
        await server.OnTheTickAsync(() => s.Quest.State.SetName("done"));
        var gold = s.Player.Player.Gold;

        await s.Bot.SendAsync(new ClickNpc { Vid = s.Armor.Vid }, ct);
        await Task.Delay(500, ct);

        s.Bot.TryTake<Pallasite.API.Packets.Quest.QuestScript>(null, out var script).Should().BeFalse();
        s.Player.Player.Gold.Should().Be(gold);
    }
}
