using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Refine;
using Pallasite.Game.PlayerUtils;
using Pallasite.Game.Quest;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>
/// An NPC that refines and also asks for an item of a quest (the village blacksmith): the item goes to the quest only when a quest of that
/// player wants that very item at that moment; everything else goes to the refining window as before, and an item is never given to both.
/// </summary>
public sealed class BlacksmithGiveTests
{
    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;

    [Quest("e2e_blacksmith_give")]
    public sealed class WantsTheClaw(QuestState state, IPlayerEntity player) : Quest(state, player)
    {
        private static int _taken;

        public static int Taken => Volatile.Read(ref _taken);

        public static void Reset() => Volatile.Write(ref _taken, 0);

        public override void Init() => RegisterNpcGiveEvent("Claw", TestServer.WildDog, (_, _, _) =>
        {
            Interlocked.Increment(ref _taken);
            Done();
            return Task.CompletedTask;
        }, (_, item, _) => item.ItemId == TestServer.QuestClaw);
    }

    private static async Task<(TestServer Server, HeadlessClient Bot, PlayerEntity Player, MonsterEntity Smith)> SceneAsync(CancellationToken ct)
    {
        var server = new TestServer();
        await server.InitializeAsync();
        server.Services.GetRequiredService<IQuestManager>().RegisterQuest(typeof(WantsTheClaw));
        var (bot, _) = await server.EnterGameAsync("ferreiro2", "Ferreiro2", ct);
        var player = (PlayerEntity)server.Player("Ferreiro2");
        var smith = server.SpawnMonster(TestServer.WildDog, player.PositionX + 100, player.PositionY);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == smith.Vid, Timeout, ct);
        server.Services.GetRequiredService<RefineTables>().Blacksmiths.Add(TestServer.WildDog);
        return (server, bot, player, smith);
    }

    [Fact]
    public async Task TheItemTheQuestAsksFor_GoesToTheQuest_NotToTheRefiningWindowAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, bot, player, smith) = await SceneAsync(ct);
        await using var _s = server;
        await using var _b = bot;
        WantsTheClaw.Reset();
        var claw = await server.GiveItemAsync(player, TestServer.QuestClaw);

        await bot.SendAsync(new ItemGive { TargetVid = smith.Vid, Window = claw.Window, Position = (ushort)claw.Position, Count = 1 }, ct);

        await TestServer.WaitUntilAsync(() => Task.FromResult(WantsTheClaw.Taken == 1), "the quest took it", ct);
        await Task.Delay(300, ct);
        bot.TryTake<RefineInformation>(_ => true, out _).Should().BeFalse("it was not offered to the refining window too");
    }

    [Fact]
    public async Task AnyOtherItem_GoesToTheRefiningWindow_AndTheQuestNeverSeesItAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, bot, player, smith) = await SceneAsync(ct);
        await using var _s = server;
        await using var _b = bot;
        WantsTheClaw.Reset();
        var sword = await server.GiveItemAsync(player, TestServer.RefineSword);
        await server.GiveItemAsync(player, TestServer.RefineMaterial, s => s.Count = 5);

        await bot.SendAsync(new ItemGive { TargetVid = smith.Vid, Window = sword.Window, Position = (ushort)sword.Position, Count = 1 }, ct);

        await bot.WaitForAsync<RefineInformation>(null, Timeout, ct);
        WantsTheClaw.Taken.Should().Be(0);
    }
}
