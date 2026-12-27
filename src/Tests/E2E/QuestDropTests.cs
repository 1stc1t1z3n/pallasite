using Microsoft.Extensions.DependencyInjection;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;
using Pallasite.Game.Quest;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>
/// QM-05: a quest drop falls only for the player whose quest has the step active, owned by him, and stops when he holds as many as he
/// needs. The quest is a test one on the wild dog (the seed has no NPC and no quest monster): the NPC is the dog made 20016.
/// </summary>
public sealed class QuestDropTests
{
    private const uint Smith = 20016;

    [Quest("e2e_drops")]
    public sealed class Gatherer(QuestState state, IPlayerEntity player) : Quest(state, player)
    {
        public override void Init()
        {
            RegisterNpcClickEvent("Smith", Smith, (_, _) =>
            {
                State.SetName("gathering");
                Done();
                return Task.CompletedTask;
            });
            RegisterDrop(TestServer.WildDog, TestServer.QuestClaw, 100, 2, () => State.Name == "gathering");
        }
    }

    /// <summary>Drops an item that any player could trade: the flags are not those of a quest item</summary>
    [Quest("e2e_drops_sword")]
    public sealed class SwordGatherer(QuestState state, IPlayerEntity player) : Quest(state, player)
    {
        public override void Init() => RegisterDrop(TestServer.WildDog, TestServer.Sword, 100, 2);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnItemThatCouldBeTradedOrSold_IsReported_AndInDevelopmentTheQuestIsOffAsync(bool strict)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer { GameSettings = o => o.Quests.RefuseBadTexts = strict };
        await server.InitializeAsync();
        server.Services.GetRequiredService<IQuestManager>().RegisterQuest(typeof(SwordGatherer));

        var (bot, _) = await server.EnterGameAsync("espada", "Espada", ct);
        await using var _ = bot;

        var player = server.Player("Espada");
        Assert.Contains(server.Logs, l => l.Contains("SwordGatherer", StringComparison.Ordinal) && l.Contains("lacks the flag GIVE", StringComparison.Ordinal));
        Assert.Equal(!strict, player.Quests.Values.OfType<SwordGatherer>().Any());
    }

    private static async Task<bool> DropsAsync(TestServer server, HeadlessClient bot, CancellationToken ct, uint kind = TestServer.WildDog)
    {
        var player = server.Player("Coletor");
        var dog = server.SpawnMonster(kind, player.PositionX, player.PositionY + 80);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == dog.Vid, HeadlessClient.DefaultTimeout, ct);
        await server.OnTheTickAsync(() =>
        {
            dog.Health = 1;
            player.Health = player.GetPoint(Pallasite.API.Game.Types.Entities.EPoint.MAX_HP);
        });
        await TestServer.KillAsync(bot, player, dog, ct, (int)dog.Proto.Hp - 1);
        await Task.Delay(300, ct); // the drop goes out in the tick of the death
        return bot.TryTake<GroundItemAdd>(g => g.ItemId == TestServer.QuestClaw, out _);
    }

    [Fact]
    public async Task ItDropsOnlyForTheStepAndStopsWhenThePlayerHoldsEnoughAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        server.Services.GetRequiredService<IQuestManager>().RegisterQuest(typeof(Gatherer));
        var (bot, _) = await server.EnterGameAsync("coletor", "Coletor", ct);
        await using var _ = bot;
        var player = (PlayerEntity)server.Player("Coletor");
        var smith = server.SpawnGuard(TestServer.WildDog, player.PositionX + 100, player.PositionY, Smith);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == smith.Vid, HeadlessClient.DefaultTimeout, ct);

        Assert.False(await DropsAsync(server, bot, ct), "without the step it never drops");

        await bot.SendAsync(new ClickNpc { Vid = smith.Vid }, ct);
        await TestServer.WaitUntilAsync(() => Task.FromResult(player.Quests.Values.OfType<Gatherer>().Any(q => q.State.Name == "gathering")), "the step", ct);
        Assert.True(await DropsAsync(server, bot, ct), "with the step, at 100 %, it always drops");

        await server.OnTheTickAsync(() => player.Bag.TryPlaceFirstFree(new ItemInstance { ItemId = TestServer.QuestClaw, Count = 2, IsKey = true }));
        Assert.True(await DropsAsync(server, bot, ct), "a dungeon key of the same number is not one of the quest's");

        await server.GiveItemAsync(player, TestServer.QuestClaw);
        await server.GiveItemAsync(player, TestServer.QuestClaw);
        Assert.False(await DropsAsync(server, bot, ct), "holding the 2 it needs, it stops");
    }

    [Fact]
    public async Task TheSecondKindOfTheMonster_DropsToo_AndCountsAsTheFirstAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer { Copies = [171] };
        await server.InitializeAsync();
        server.Services.GetRequiredService<IQuestManager>().RegisterQuest(typeof(Gatherer));
        var (bot, _) = await server.EnterGameAsync("coletor", "Coletor", ct);
        await using var _ = bot;
        var player = server.Player("Coletor");
        var smith = server.SpawnGuard(TestServer.WildDog, player.PositionX + 100, player.PositionY, Smith);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == smith.Vid, HeadlessClient.DefaultTimeout, ct);
        await bot.SendAsync(new ClickNpc { Vid = smith.Vid }, ct);
        await TestServer.WaitUntilAsync(() => Task.FromResult(player.Quests.Values.OfType<Gatherer>().Any(q => q.State.Name == "gathering")), "the step", ct);

        Assert.True(await DropsAsync(server, bot, ct, kind: 171), "the dog of the second kind drops what the quest asks of the first");
    }
}
