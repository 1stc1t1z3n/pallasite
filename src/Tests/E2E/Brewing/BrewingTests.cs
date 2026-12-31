using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Quest;
using Pallasite.Game;
using Pallasite.Game.Brewing;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

#pragma warning disable CA2000 // the server and the bot are disposed with the scene
namespace E2E;

/// <summary>Potion brewing (docs/design/items/potion-brewing.md): herbs into juices, waters and dews at a person, and what drinking them does</summary>
public sealed class BrewingTests
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(15);
    private const uint Affect = 531;

    private static string File => $$"""
        {
          "shares": [ 10, 20, 40, 20, 10 ], "seconds": [ 60, 120, 180, 300, 600 ],
          "persons": [ { "npc": {{TestServer.Brewer}}, "recipes": [ "juice", "water", "dew", "risky" ] } ],
          "recipes": [
            { "id": "juice", "item": {{TestServer.Juice}}, "ingredients": [ { "item": {{TestServer.Herb}} } ] },
            { "id": "water", "item": {{TestServer.Water}}, "ingredients": [ { "item": {{TestServer.Juice}} }, { "item": {{TestServer.Lilac}} } ] },
            { "id": "dew", "item": {{TestServer.Dew}}, "count": 10, "dew": { "apply": {{(int)EApplyType.PENETRATE_PCT}}, "strengths": [ 8, 10, 12, 15, 20 ] },
              "ingredients": [ { "item": {{TestServer.Bottle}}, "count": 10 }, { "item": {{TestServer.Water}}, "count": 2 } ] },
            { "id": "risky", "item": {{TestServer.Juice}}, "chance": 50, "yang": 100, "ingredients": [ { "item": {{TestServer.Lilac}} } ] }
          ]
        }
        """;

    private sealed class Scene : IAsyncDisposable
    {
        public required TestServer Server { get; init; }
        public required HeadlessClient Bot { get; init; }
        public required PlayerEntity Player { get; init; }
        public required MonsterEntity Npc { get; init; }
        public Queue<int> Rolls { get; } = new();

        public async ValueTask DisposeAsync()
        {
            await Bot.DisposeAsync();
            await Server.DisposeAsync();
        }
    }

    /// <summary>A player of <paramref name="level"/> with 5000 yang next to the brewer; the draws are <see cref="Scene.Rolls"/>, then 0</summary>
    private static async Task<Scene> StartAsync(CancellationToken ct, int level = 50)
    {
        var server = new TestServer { Npcs = [TestServer.Brewer] };
        await server.InitializeAsync();
        var service = server.Services.GetRequiredService<BrewingService>();
        Assert.True(BrewingFile.TryParse(File, out var parsed, out var error), error);
        service.Set(parsed);
        var (bot, _) = await server.EnterGameAsync("brew", "Brew", ct);
        var player = (PlayerEntity)server.Player("Brew");
        await server.OnTheTickAsync(() =>
        {
            player.Player.Level = (byte)level;
            player.SetPoint(EPoint.GOLD, 5000);
        });
        var npc = server.SpawnMonster(TestServer.Brewer, player.PositionX + 100, player.PositionY);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == npc.Vid, Wait, ct);
        var scene = new Scene { Server = server, Bot = bot, Player = player, Npc = npc };
        service.Roller = (_, _) => scene.Rolls.TryDequeue(out var roll) ? roll : 0;
        return scene;
    }

    private static Task<ItemInstance> GiveAsync(Scene s, uint item, byte count = 1, bool bound = false) =>
        s.Server.GiveItemAsync(s.Player, item, i => (i.Count, i.Bound) = (count, bound));

    private static Task<QuestScript> QuestionAsync(Scene s, CancellationToken ct) =>
        s.Bot.WaitForAsync<QuestScript>(q => q.Source.Contains("[QUESTION", StringComparison.Ordinal), Wait, ct);

    private static Task<ChatOutcoming> SaysAsync(Scene s, Text text, CancellationToken ct, params object[] args) =>
        s.Bot.WaitForAsync<ChatOutcoming>(m => m.Message == text.Format(Language.Pt, args), Wait, ct);

    /// <summary>The talk: the recipe at <paramref name="recipe"/> of the list, then one (0) or all (2)</summary>
    private static async Task BrewAsync(Scene s, int recipe, int how, CancellationToken ct)
    {
        await s.Bot.SendAsync(new ClickNpc { Vid = s.Npc.Vid }, ct);
        await QuestionAsync(s, ct);
        await s.Bot.SendAsync(new QuestAnswer { Answer = (byte)recipe }, ct);
        await QuestionAsync(s, ct);
        await s.Bot.SendAsync(new QuestAnswer { Answer = (byte)how }, ct);
    }

    private static async Task DrinkAsync(Scene s, uint item, CancellationToken ct)
    {
        var stack = await s.Server.ReadAsync(() => s.Player.Inventory.Items.First(i => i.ItemId == item));
        await s.Bot.SendAsync(new ItemUse { Window = stack.Window, Position = (ushort)stack.Position }, ct);
        await s.Bot.SyncAsync(ct);
    }

    private static int Count(Scene s, uint item) => s.Player.Inventory.Items.Where(i => i.ItemId == item).Sum(i => i.Count);

    [Fact]
    public async Task AJuiceIsBrewedAndDrunk_AndTheSameOneWaitsUntilItEndsAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var s = await StartAsync(ct);
        await GiveAsync(s, TestServer.Herb, 2);

        await BrewAsync(s, recipe: 0, how: 2, ct);
        await SaysAsync(s, Texts.Brewing.Made, ct, 2, 2);
        (await s.Server.ReadAsync(() => Count(s, TestServer.Herb))).Should().Be(0);
        (await s.Server.ReadAsync(() => Count(s, TestServer.Juice))).Should().Be(2);

        await DrinkAsync(s, TestServer.Juice, ct);
        await s.Server.WaitOnTheTickAsync(() => s.Player.HasAffect(Affect, EApplyType.MOV_SPEED), "the juice works", ct);
        await DrinkAsync(s, TestServer.Juice, ct);
        await SaysAsync(s, Texts.Items.EffectAlreadyActive, ct);
        (await s.Server.ReadAsync(() => Count(s, TestServer.Juice))).Should().Be(1, "the second was refused and stays");
    }

    [Fact]
    public async Task ADewIsDrawnOnceForItsTen_AndShutsOutItsWaterAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var s = await StartAsync(ct);
        await GiveAsync(s, TestServer.Bottle, 10);
        await GiveAsync(s, TestServer.Water, 3, bound: true);
        s.Rolls.Enqueue(95); // the strength: the last step
        s.Rolls.Enqueue(30); // the time: the third

        await BrewAsync(s, recipe: 2, how: 0, ct);
        await SaysAsync(s, Texts.Brewing.Made, ct, 1, 1);
        var dews = await s.Server.ReadAsync(() => s.Player.Inventory.Items.Where(i => i.ItemId == TestServer.Dew).ToList());
        dews.Should().ContainSingle();
        await s.Server.OnTheTickAsync(() => (dews[0].Count, dews[0].Bound).Should().Be(((byte)10, true)));
        dews[0].Sockets.Should().Equal((int)EApplyType.PENETRATE_PCT, 20, 180);

        await DrinkAsync(s, TestServer.Dew, ct);
        await s.Server.WaitOnTheTickAsync(() => s.Player.HasAffect(Affect, EApplyType.PENETRATE_PCT), "the dew works", ct);
        await DrinkAsync(s, TestServer.Water, ct);
        await SaysAsync(s, Texts.Items.EffectAlreadyActive, ct);
        ((await s.Server.ReadAsync(() => Count(s, TestServer.Dew))), (await s.Server.ReadAsync(() => Count(s, TestServer.Water)))).Should().Be((9, 1));
    }

    [Fact]
    public async Task AFailureTakesTheIngredientsAndTheYang_AndEndsTheGoAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var s = await StartAsync(ct);
        await GiveAsync(s, TestServer.Lilac, 5);
        s.Rolls.Enqueue(0);
        s.Rolls.Enqueue(99); // the second fails

        await BrewAsync(s, recipe: 3, how: 2, ct);
        await SaysAsync(s, Texts.Brewing.Made, ct, 1, 2);

        ((await s.Server.ReadAsync(() => Count(s, TestServer.Lilac))), (await s.Server.ReadAsync(() => Count(s, TestServer.Juice)))).Should().Be((3, 1));
        s.Player.GetPoint(EPoint.GOLD).Should().Be(4800);
    }

    [Fact]
    public async Task AnItemDraggedOntoThePersonOpensTheTalk_AndStaysHisAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var s = await StartAsync(ct);
        var herb = await GiveAsync(s, TestServer.Herb, 2);

        await s.Bot.SendAsync(new ItemGive { TargetVid = s.Npc.Vid, Window = herb.Window, Position = (ushort)herb.Position, Count = 2 }, ct);
        await QuestionAsync(s, ct);

        (await s.Server.ReadAsync(() => Count(s, TestServer.Herb))).Should().Be(2);
    }

    [Fact]
    public async Task AFullBagCostsNothing_AndADrinkAsksItsLevelAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var s = await StartAsync(ct, level: 10);
        await GiveAsync(s, TestServer.Herb, 2);
        await GiveAsync(s, TestServer.Water);
        for (var i = 2; i < s.Player.Bag.Size; i++) await GiveAsync(s, TestServer.Bottle, 200); // no free cell left

        await BrewAsync(s, recipe: 0, how: 0, ct);
        await SaysAsync(s, Texts.Brewing.NoRoom, ct);
        (await s.Server.ReadAsync(() => Count(s, TestServer.Herb))).Should().Be(2);

        await DrinkAsync(s, TestServer.Water, ct);
        await SaysAsync(s, Texts.Brewing.TooLowToDrink, ct, 32u);
        (await s.Server.ReadAsync(() => Count(s, TestServer.Water))).Should().Be(1);
    }

    [Fact]
    public async Task ABoundHerbNeedsAPlaceOfItsOwnForItsBoundJuice_AskedBeforeAnythingAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var s = await StartAsync(ct);
        await GiveAsync(s, TestServer.Herb, 2, bound: true);
        await GiveAsync(s, TestServer.Juice); // not bound: the bound juice cannot join it
        for (var i = 2; i < s.Player.Bag.Size; i++) await GiveAsync(s, TestServer.Bottle, 200);

        await BrewAsync(s, recipe: 0, how: 0, ct);

        await SaysAsync(s, Texts.Brewing.NoRoom, ct);
        ((await s.Server.ReadAsync(() => Count(s, TestServer.Herb))), (await s.Server.ReadAsync(() => Count(s, TestServer.Juice)))).Should().Be((2, 1));
    }

    [Theory]
    [InlineData((int)EApplyType.PENETRATE_PCT, 20, 180, true)]
    [InlineData((int)EApplyType.CRITICAL_PCT, 20, 180, false)] // not the bonus of its recipe
    [InlineData((int)EApplyType.PENETRATE_PCT, 21, 180, false)] // no step of the strengths
    [InlineData((int)EApplyType.PENETRATE_PCT, 20, 181, false)] // no step of the time
    public async Task ADewRunsOnlyWithWhatItsRecipeCanDrawAsync(int apply, int strength, int seconds, bool runs)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var s = await StartAsync(ct);
        await s.Server.GiveItemAsync(s.Player, TestServer.Dew, i => i.Sockets = [apply, strength, seconds]);

        await DrinkAsync(s, TestServer.Dew, ct);

        if (!runs) await SaysAsync(s, Texts.Items.NoEffectYet, ct);
        else await s.Server.WaitOnTheTickAsync(() => s.Player.HasAffect(Affect, EApplyType.PENETRATE_PCT), "the dew works", ct);
        (await s.Server.ReadAsync(() => Count(s, TestServer.Dew))).Should().Be(runs ? 0 : 1);
    }

    [Fact]
    public async Task ADrinkWithABonusThatCannotBeDrunkStopsTheStartAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var s = await StartAsync(ct);
        var service = s.Server.Services.GetRequiredService<BrewingService>();
        var monsters = s.Server.Services.GetRequiredService<IMonsterManager>();
        Assert.True(BrewingFile.TryParse($$"""
            { "recipes": [ { "id": "a", "item": {{TestServer.CastSpeedDrink}}, "ingredients": [ { "item": {{TestServer.Herb}} } ] } ] }
            """, out var file, out var error), error);
        service.Set(file);

        var validate = () => service.Validate(monsters);

        validate.Should().Throw<FatalLoadException>().WithMessage("*'a'*");
    }
}
