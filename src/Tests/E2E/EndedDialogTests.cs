using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Exchange;
using Pallasite.API.Packets.PrivateShop;
using Pallasite.API.Packets.Quest;
using Pallasite.Game;
using Pallasite.Game.Quest;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>
/// A player who starts something ends the dialog he left at a question first, and what the end of that dialog changes is
/// seen by the checks that follow: the trade or the shop does not start on the answers from before it
/// </summary>
public sealed class EndedDialogTests
{
    private static readonly TimeSpan Wait = HeadlessClient.DefaultTimeout;

    /// <summary>A dialog that, when it is ended at its question, goes on to another question</summary>
    public sealed class RestlessQuest(QuestState state, IPlayerEntity player) : Quest(state, player)
    {
        public override void Init() => RegisterNpcClickEvent("Inquieto", TestServer.WildDog, (_, _) => TalkAsync());

        private async Task TalkAsync()
        {
            Text("Primeira pergunta.");
            try
            {
                await ChoiceAsync(false, "Sim", "Nao");
            }
            catch (OperationCanceledException)
            {
                Text("Segunda pergunta.");
                await ChoiceAsync(false, "Sim", "Nao");
            }
        }
    }

    /// <summary>A dialog at a [NEXT] that, when it is ended, asks for a text: the new wait is of another kind than the one cancelled</summary>
    public sealed class NextThenInputQuest(QuestState state, IPlayerEntity player) : Quest(state, player)
    {
        public override void Init() => RegisterNpcClickEvent("ProximoEntrada", TestServer.WildDog, (_, _) => TalkAsync());

        private async Task TalkAsync()
        {
            Text("Pagina um.");
            try
            {
                await NextAsync();
            }
            catch (OperationCanceledException)
            {
                Text("Pergunta nova.");
                await InputAsync();
            }
        }
    }

    private static async Task<(TestServer Server, HeadlessClient Bot, PlayerEntity Player)> AtTheQuestionAsync(string name, Type quest, string first,
        CancellationToken ct)
    {
        var server = new TestServer { GameSettings = o => o.PrivateShops.RequiredItem = 0 };
        await server.InitializeAsync();
        server.Services.GetRequiredService<IQuestManager>().RegisterQuest(quest);
        var (bot, _) = await server.EnterGameAsync(name.ToLowerInvariant(), name, ct);
        var player = (PlayerEntity)server.Player(name);
        var npc = server.SpawnMonster(TestServer.WildDog, player.PositionX + 100, player.PositionY);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == npc.Vid, Wait, ct);
        await bot.SendAsync(new ClickNpc { Vid = npc.Vid }, ct);
        await bot.WaitForAsync<QuestScript>(s => s.Source.Contains(first, StringComparison.Ordinal), Wait, ct);
        return (server, bot, player);
    }

    private static MyShopBuild Build(SetItem sword) => new()
    {
        Sign = "Loja", Items = [new MyShopItem { ItemId = sword.ItemId, Count = 1, Window = sword.Window, Position = sword.Position, Price = 5, DisplayPosition = 0 }]
    };

    [Fact]
    public async Task ADialogThatAsksAgainWhenEnded_DoesNotLetAPrivateShopOpenAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, bot, player) = await AtTheQuestionAsync("Inquieto1", typeof(RestlessQuest), "Primeira pergunta", ct);
        await using var _s = server;
        await using var _b = bot;
        await server.GiveItemAsync(player, TestServer.Sword);
        var sword = await bot.WaitForAsync<SetItem>(i => i.ItemId == TestServer.Sword, Wait, ct);

        await bot.SendAsync(Build(sword), ct);

        await bot.WaitForAsync<QuestScript>(s => s.Source.Contains("Segunda pergunta", StringComparison.Ordinal), Wait, ct);
        await bot.WaitForAsync<ChatOutcoming>(m => m.Message == Texts.PrivateShops.CannotOpen.Format(player.Language), Wait, ct);
        await server.OnTheTickAsync(() => (player.OwnShop is null, player.CurrentQuest is not null).Should().Be((true, true)));
    }

    [Fact]
    public async Task ADialogThatAsksAgainWhenEnded_DoesNotLetATradeStartAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, bot, player) = await AtTheQuestionAsync("Inquieto2", typeof(RestlessQuest), "Primeira pergunta", ct);
        await using var _s = server;
        await using var _b = bot;
        var (other, _) = await server.EnterGameAsync("inquieto3", "Inquieto3", ct);
        await using var _o = other;
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == server.Player("Inquieto3").Vid, Wait, ct);

        await bot.SendAsync(new ExchangeRequest { Action = ExchangeAction.Start, Arg1 = server.Player("Inquieto3").Vid }, ct);

        await bot.WaitForAsync<QuestScript>(s => s.Source.Contains("Segunda pergunta", StringComparison.Ordinal), Wait, ct);
        await bot.WaitForAsync<ChatOutcoming>(m => m.Message == Texts.Trade.CannotTradeNow.Format(player.Language), Wait, ct);
        await other.SyncAsync(ct);
        other.PacketLog.Should().NotContain(e => e.Packet is ExchangeReply);
        await server.OnTheTickAsync(() => (player.Trade is null, player.CurrentQuest is not null).Should().Be((true, true)));
    }

    [Fact]
    public async Task ACancelledWait_DoesNotCancelTheQuestionItsScriptAsksNextAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, bot, player) = await AtTheQuestionAsync("Inquieto5", typeof(NextThenInputQuest), "Pagina um", ct);
        await using var _s = server;
        await using var _b = bot;

        await server.OnTheTickAsync(() => player.CurrentQuest!.Cancel());

        await bot.WaitForAsync<QuestScript>(s => s.Source.Contains("Pergunta nova", StringComparison.Ordinal), Wait, ct);
        await server.OnTheTickAsync(() => player.CurrentQuest.Should().BeAssignableTo<Quest>().Which.WaitsAtQuestion.Should().BeTrue("the new question stays open"));
    }

    /// <summary>A dialog at a [NEXT] page is not a question: it is not ended, and it keeps the shop from opening</summary>
    [Fact]
    public async Task ADialogAtANextPage_StaysOpen_AndRefusesAPrivateShopAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, bot, player) = await AtTheQuestionAsync("Inquieto4", typeof(QuestDialogTests.DialogQuest), "Bom dia", ct);
        await using var _s = server;
        await using var _b = bot;
        await server.GiveItemAsync(player, TestServer.Sword);
        var sword = await bot.WaitForAsync<SetItem>(i => i.ItemId == TestServer.Sword, Wait, ct);

        await bot.SendAsync(Build(sword), ct);

        await bot.WaitForAsync<ChatOutcoming>(m => m.Message == Texts.PrivateShops.CannotOpen.Format(player.Language), Wait, ct);
        await server.OnTheTickAsync(() => (player.OwnShop is null, player.CurrentQuest is not null).Should().Be((true, true)));
    }
}
