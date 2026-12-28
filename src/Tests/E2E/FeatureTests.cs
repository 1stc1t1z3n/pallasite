using System.Collections.Concurrent;
using AwesomeAssertions;
using Game.Tests;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Features;
using Pallasite.API.Game;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Exchange;
using Pallasite.API.Packets.Quest;
using Pallasite.API.PluginTypes;
using Pallasite.Game;
using Pallasite.Game.Commands;
using Pallasite.Game.Features;
using Pallasite.Game.Persistence.Entities;
using Pallasite.Game.Quest;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>ADR-008: a feature from outside the server's assemblies works, and the daily event is one</summary>
public sealed class FeatureTests
{
    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;

    /// <summary>One of everything a feature may bring</summary>
    private sealed class Probe : IFeature
    {
        public static string Id => "probe";

        public static void Configure(IFeatureBuilder feature)
        {
            feature.Add<Listener>();
            feature.AddCommand<ProbeCommand>();
            feature.AddQuest<ProbeQuest>();
            feature.AddPacketHandler<ProbeHandler>();
        }
    }

    private sealed class Listener : IOn<PlayerEntered>, IOn<PlayerLeft>, IOn<MonsterKilled>, IOn<LevelUp>, IAsk<TradeStart>,
        IModify<ExperienceGain>
    {
        public static readonly Text NoTrades = new("probe.no-trades", "Hoje não há trocas.", "No trades today.");
        public ConcurrentQueue<string> Heard { get; } = new();

        public void On(in PlayerEntered e) => Heard.Enqueue($"entered {e.Player.Name}");
        public void On(in PlayerLeft e) => Heard.Enqueue($"left {e.Name}");
        public void On(in MonsterKilled e) => Heard.Enqueue($"killed {e.Monster.EntityClass} by {e.Killer.Name}");
        public void On(in LevelUp e) => Heard.Enqueue($"{e.Player.Name} level {e.Level}");
        public Text? Ask(in TradeStart e) => NoTrades;
        public int Percent(in ExperienceGain e) => 100;
    }

    [Command("probe", "")]
    [CommandNoPermission]
    private sealed class ProbeCommand(Listener listener) : ICommandHandler
    {
        public Task ExecuteAsync(CommandContext context)
        {
            context.Player.SendChatInfo($"heard {listener.Heard.Count}");
            return Task.CompletedTask;
        }
    }

    [Quest("probe")]
    private sealed class ProbeQuest(QuestState state, IPlayerEntity player) : Quest(state, player)
    {
        public override void Init() => RegisterNpcClickEvent("Probe", TestServer.WildDog, (_, _) =>
        {
            Text("A quest of a feature");
            Done();
            return Task.CompletedTask;
        });
    }

    private sealed class ProbeHandler : IGamePacketHandler<ChangeNameRequest>
    {
        public Task ExecuteAsync(GamePacketContext<ChangeNameRequest> ctx, CancellationToken token = default)
        {
            ctx.Connection.Player!.SendChatInfo($"cast {ctx.Packet.Index}");
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task ACommand_AQuest_AHandlerAndTheEvents_OfAFeature_WorkAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer
        {
            Configuration = new Dictionary<string, string?> { ["Features:probe:Enabled"] = "true" },
            ReplaceServices = services => services.AddFeature<Probe>()
        };
        await server.InitializeAsync();
        server.Services.GetRequiredService<IMonsterManager>().GetMonster(TestServer.WildDog)!.Hp = 1;
        var heard = server.Services.GetRequiredService<Listener>().Heard;
        var (bot, _) = await server.EnterGameAsync("sonda", "Sonda", ct);
        await using var _ = bot;
        var (other, _) = await server.EnterGameAsync("outro", "Outro", ct);
        var player = server.Player("Sonda");
        heard.Should().Equal("entered Sonda", "entered Outro");

        await bot.ChatAsync("/probe", ct);
        await bot.WaitForAsync<ChatOutcoming>(m => m.Message == "heard 2", Timeout, ct);
        await bot.SendAsync(new ChangeNameRequest { Index = 7, Name = "x" }, ct);
        await bot.WaitForAsync<ChatOutcoming>(m => m.Message == "cast 7", Timeout, ct);

        await bot.SendAsync(new ExchangeRequest { Action = ExchangeAction.Start, Arg1 = server.Player("Outro").Vid }, ct);
        await bot.WaitForAsync<ChatOutcoming>(m => m.Message == "Hoje não há trocas.", Timeout, ct);

        var dog = server.SpawnMonster(TestServer.WildDog, player.PositionX + 100, player.PositionY);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == dog.Vid, Timeout, ct);
        await bot.SendAsync(new ClickNpc { Vid = dog.Vid }, ct);
        await bot.WaitForAsync<QuestScript>(s => s.Source.Contains("A quest of a feature"), Timeout, ct);
        await TestServer.KillAsync(bot, player, dog, ct);
        await bot.SyncAsync(ct);
        player.GetPoint(EPoint.EXPERIENCE).Should().Be(30, "a dog is 15, and the feature gives 100 % more");

        await server.OnTheTickAsync(() => player.AddPoint(EPoint.LEVEL, 2));
        await other.DisposeAsync();
        await TestServer.WaitUntilAsync(() => Task.FromResult(heard.Count >= 5), "the feature heard Outro leave", ct);
        heard.Skip(2).Should().Equal("killed 101 by Sonda", "Sonda level 3", "left Outro");
    }

    [Fact]
    public async Task TheDailyEvent_OfAGm_IsToldToEachInItsLanguage_AndTheMonstersDropMoreAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer
        {
            Configuration = new Dictionary<string, string?>
            {
                ["Features:daily-event:Enabled"] = "true",
                ["Features:daily-event:ItemDropPercent"] = "100",
                ["Features:daily-event:Maps:0"] = TestServer.MapName
            },
            // the sword drops 25 times in 100 and every roll of the game is at 30 %: never, and with the event always
            MobDrops = "Group\tDog\n{\n\tMob\t101\n\tType\tdrop\n\t1\t10\t1\t100\n}\n",
            ReplaceServices = services => services.Replace(ServiceDescriptor.Singleton<Random>(
                new FixedRandom((min, max) => min + (max - min) * 3 / 10)))
        };
        await server.InitializeAsync();
        server.Services.GetRequiredService<IMonsterManager>().GetMonster(TestServer.WildDog)!.Hp = 1; // three quick kills
        var (pt, _) = await server.EnterGameAsync("evento1", "Evento1", ct);
        await using var _ = pt;
        var (en, _) = await server.EnterGameAsync("evento2", "Evento2", ct);
        await using var __ = en;
        await en.ChatAsync("/language en", ct);
        await en.WaitForAsync<ChatOutcoming>(m => m.Message == "Language: English.", Timeout, ct);

        (await SwordsAfterOneMoreDogAsync()).Should().Be(0, "there is no event");
        await en.ChatAsync("/event start 30", ct); // not a GM
        await en.SyncAsync(ct);
        pt.PacketLog.Select(x => x.Packet).OfType<ChatOutcoming>().Should()
            .NotContain(x => x.MessageType == ChatMessageType.NOTICE);

        await server.OnTheTickAsync(() => server.Player("Evento1").Groups.Add(PermGroup.OperatorGroup));
        await pt.ChatAsync("/event start 30", ct);
        await pt.WaitForAsync<ChatOutcoming>(m => m.MessageType == ChatMessageType.NOTICE &&
            m.Message.StartsWith("Começou o evento!") && m.Message.EndsWith("largam mais 100% de itens."), Timeout, ct);
        await en.WaitForAsync<ChatOutcoming>(m => m.MessageType == ChatMessageType.NOTICE &&
            m.Message.StartsWith("The event has begun!") && m.Message.EndsWith("drop 100% more items."), Timeout, ct);
        (await SwordsAfterOneMoreDogAsync()).Should().Be(1, "the event is on");

        var (late, _) = await server.EnterGameAsync("evento3", "Evento3", ct);
        await using var ___ = late;
        await late.WaitForAsync<ChatOutcoming>(m => m.Message.StartsWith("Há um evento a decorrer até às"), Timeout, ct);

        await pt.ChatAsync("/event stop", ct);
        await pt.WaitForAsync<ChatOutcoming>(m => m.Message == "O evento acabou. Obrigado a todos!", Timeout, ct);
        await en.WaitForAsync<ChatOutcoming>(m => m.Message == "The event is over. Thank you all!", Timeout, ct);
        (await SwordsAfterOneMoreDogAsync()).Should().Be(1, "only the one of the event");
        // the record of the staff commands (S2-122)
        await GmCommandChangeTests.SaysAsync(server, "event", "daily event: off -> on until ", ct);
        await GmCommandChangeTests.SaysAsync(server, "event", " -> off", ct);

        // the swords the bot has seen on the ground so far, after one more kill
        async Task<int> SwordsAfterOneMoreDogAsync()
        {
            var player = server.Player("Evento1");
            var dog = server.SpawnMonster(TestServer.WildDog, player.PositionX + 100, player.PositionY);
            await pt.WaitForAsync<SpawnCharacter>(s => s.Vid == dog.Vid, Timeout, ct);
            await TestServer.KillAsync(pt, player, dog, ct);
            // the items of the kill come in its tick or the next; two answers of the server later they are here
            await pt.SyncAsync(ct);
            await pt.SyncAsync(ct);
            return pt.PacketLog.Select(x => x.Packet).OfType<GroundItemAdd>().Count(g => g.ItemId == TestServer.Sword);
        }
    }
}
