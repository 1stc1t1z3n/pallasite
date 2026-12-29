using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Pallasite.API;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;
using Pallasite.Game;
using Pallasite.API.Core.Models;
using Pallasite.Game.Extensions;
using Pallasite.Game.Fishing;
using Pallasite.Game.Persistence;
using Pallasite.Game.Services;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

#pragma warning disable CA5394 // the draws of the game, from a seed
namespace E2E;

/// <summary>Fishing (docs/design/fishing.md): a rod in the hand, a bait on it, a cast at water, a bite, a pull; everything decided by the server</summary>
public sealed class FishingTests
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(15);

    /// <summary>Water four meters up the map from the start, nothing else</summary>
    internal sealed class Pond : IMapAttributeProvider
    {
        public Task<IMapAttributeSet?> GetAttributesAsync(string mapName, Coordinates position, uint mapWidth,
            uint mapHeight, CancellationToken cancellationToken = default) => Task.FromResult<IMapAttributeSet?>(new Set());

        private sealed class Set : IMapAttributeSet
        {
            public EMapAttributes GetAttributesAt(Coordinates coords) => coords.Y >= TestServer.StartY + 400 ? EMapAttributes.WATER : coords.X >= TestServer.StartX + 400 ? EMapAttributes.BLOCK : EMapAttributes.NONE; // water ahead (+Y), a wall to the east (+X)
        }
    }

    internal static string File(string timing, string place = TestServer.MapName, int difficulty = 5, int nothing = 0, int weight = 1, string extra = "", string placeExtra = "") => $$"""
        { "fisherman": {{TestServer.WildDog}}, {{extra}} "rods": [ {{TestServer.FishingRod1}}, {{TestServer.FishingRod2}}, {{TestServer.FishingRod3}} ],
          "baits": [ { "item": {{TestServer.FishingBait}}, "strength": 10 } ],
          "fish": [ { "id": "perch", "item": {{TestServer.Perch}}, "difficulty": {{difficulty}}, "timing": "{{timing}}" } ],
          "places": [ { "id": "pond", "maps": [ "{{place}}" ], "nothing": {{nothing}}, {{placeExtra}} "fish": [ { "fish": "perch", "weight": {{weight}} } ] } ] }
        """;

#pragma warning disable CA1068 // the token stays where every caller has it; the options after it are for the few tests that need them
    internal static async Task<(TestServer Server, HeadlessClient Bot, PlayerEntity Player, ItemInstance Rod, ItemInstance Bait)> StartAsync(
        string file, Action<FishingOptions>? options = null, CancellationToken ct = default, string[]? skillRows = null,
        EPlayerClassGendered job = EPlayerClassGendered.SURA_MALE, Action<IServiceCollection>? more = null)
    {
        var server = new TestServer
        {
            Npcs = [TestServer.CampfireNpc],
            SkillRows = skillRows ?? [],
            GameSettings = o =>
            {
                o.Special.Kinds = [new SpecialKind { Name = "fishing-book", Items = [TestServer.FishingBook], Effect = "FishingBook" }];
                o.Fishing.Seed = 7;
                o.Fishing.MinLevel = 1;
                o.Fishing.BiteMinSeconds = 1;
                o.Fishing.BiteMaxSeconds = 1;
                o.Fishing.BestMomentJitterSteps = 0;
                o.Fishing.MinSecondsBetweenCasts = 0;
                options?.Invoke(o.Fishing);
            },
            ReplaceServices = services =>
            {
                services.RemoveAll<IMapAttributeProvider>();
                services.AddSingleton<IMapAttributeProvider, Pond>();
                more?.Invoke(services);
            },
        };
        await server.InitializeAsync();
        Assert.True(FishingFile.TryParse(file, out var parsed, out var error), error);
        server.Services.GetRequiredService<FishingService>().Set(parsed);
        var (bot, _) = await server.EnterGameAsync("angler", "Angler", ct, job);
        var player = (PlayerEntity)server.Player("Angler");
        var rod = await server.GiveItemAsync(player, TestServer.FishingRod1);
        var bait = await server.GiveItemAsync(player, TestServer.FishingBait, i => i.Count = 3);
        await bot.SendAsync(new ItemUse { Window = rod.Window, Position = (ushort)rod.Position }, ct);
        await server.WaitOnTheTickAsync(() => player.Inventory.EquipmentWindow.Weapon is { } w && w.ItemId == TestServer.FishingRod1, "the rod is worn", ct);
        var worn = player.Inventory.EquipmentWindow.Weapon!;
        return (server, bot, player, worn, bait);
    }
#pragma warning restore CA1068

    internal static Task UseBaitAsync(HeadlessClient bot, ItemInstance bait, ItemInstance rod, CancellationToken ct) =>
        bot.SendAsync(new ItemUseToItem { SourceWindow = bait.Window, SourcePosition = (ushort)bait.Position, TargetWindow = rod.Window, TargetPosition = (ushort)rod.Position }, ct);

    internal static Task CastAsync(HeadlessClient bot, CancellationToken ct, byte rotation = 0) => bot.SendAsync(new FishingAction { Rotation = rotation }, ct);

    internal static Task WaitForBaitAsync(TestServer server, PlayerEntity player, int strength, CancellationToken ct) =>
        server.WaitOnTheTickAsync(() => player.Inventory.EquipmentWindow.Weapon!.Sockets[FishingService.BaitSocket] == strength, $"bait strength {strength}", ct);

    [Fact]
    public async Task ARodWithBait_CastAtWater_BitesAndAPullInTimeCatchesAFishAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, bot, player, rod, bait) = await StartAsync(File("always"), ct: ct);
        await using var _ = server;
        await using var __ = bot;
        await UseBaitAsync(bot, bait, rod, ct);
        await WaitForBaitAsync(server, player, 10, ct);
        bait.Count.Should().Be(2);

        await CastAsync(bot, ct);
        await bot.WaitForAsync<FishingNotice>(n => n.Event == FishingEvent.Start && n.Info == player.Vid, Wait, ct);
        await bot.WaitForAsync<FishingNotice>(n => n.Event == FishingEvent.React && n.Info == player.Vid, Wait, ct);
        await CastAsync(bot, ct); // the pull
        await bot.WaitForAsync<FishingNotice>(n => n.Event == FishingEvent.Success && n.Info == player.Vid, Wait, ct);
        await bot.WaitForAsync<FishingNotice>(n => n.Event == FishingEvent.Fish && n.Info == TestServer.Perch, Wait, ct);

        await server.OnTheTickAsync(() => player.Inventory.Items.Should().Contain(i => i.ItemId == TestServer.Perch));
        player.Inventory.EquipmentWindow.Weapon!.Sockets[FishingService.BaitSocket].Should().Be(0, "the bait is used up with the catch");
        player.Fishing.Should().BeNull();
    }

    private static Task<ChatOutcoming> SaidAsync(HeadlessClient bot, Pallasite.API.Text text, CancellationToken ct, params object[] args) =>
        bot.WaitForAsync<ChatOutcoming>(m => m.Message == text.Format(Pallasite.API.Language.Pt, args), Wait, ct);

    private static Task DoubleClickAsync(HeadlessClient bot, ItemInstance item, CancellationToken ct) =>
        bot.SendAsync(new ItemUse { Window = item.Window, Position = (ushort)item.Position }, ct);

    [Fact]
    public async Task ADoubleClickOnABait_PutsItOnTheWornRod_AndSaysSoWithNoRodAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, bot, player, rod, bait) = await StartAsync(File("always"), ct: ct);
        await using var _ = server;
        await using var __ = bot;

        var put = SaidAsync(bot, Pallasite.Game.Texts.Angling.BaitOn, ct, 10);
        await DoubleClickAsync(bot, bait, ct);
        await put;
        await server.OnTheTickAsync(() =>
        {
            rod.Sockets[FishingService.BaitSocket].Should().Be(10);
            bait.Count.Should().Be(2);
        });

        await DoubleClickAsync(bot, rod, ct); // takes it off
        await server.WaitOnTheTickAsync(() => player.Inventory.EquipmentWindow.Weapon is null, "the rod is off", ct);
        var needsRod = SaidAsync(bot, Pallasite.Game.Texts.Angling.BaitNeedsRod, ct);
        await DoubleClickAsync(bot, bait, ct);
        await needsRod;
        bait.Count.Should().Be(2);
    }

    [Fact]
    public async Task ADoubleClickOnABaitInAMatchRound_IsRefusedAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, bot, player, _, bait) = await StartAsync(File("always"), ct: ct);
        await using var __ = server;
        await using var ___ = bot;
        var registry = server.Services.GetRequiredService<Pallasite.Game.Matches.MatchRegistry>();
        var match = new Pallasite.Game.Matches.Match(1, [player.Player.Id], [uint.MaxValue]) { State = Pallasite.Game.Matches.MatchState.Round };
        await server.OnTheTickAsync(() => registry.Add(match));

        var refused = SaidAsync(bot, Pallasite.Game.Texts.Match.NoUse, ct);
        await DoubleClickAsync(bot, bait, ct);
        await refused;
        bait.Count.Should().Be(3);
        await server.OnTheTickAsync(() => registry.Remove(match));
    }

    [Fact]
    public async Task APullBeforeTheBite_StopsAndKeepsTheBaitAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, bot, player, rod, bait) = await StartAsync(File("always"), o => o.BiteMinSeconds = o.BiteMaxSeconds = 30, ct);
        await using var _ = server;
        await using var __ = bot;
        await UseBaitAsync(bot, bait, rod, ct);
        await WaitForBaitAsync(server, player, 10, ct);
        await CastAsync(bot, ct);
        await bot.WaitForAsync<FishingNotice>(n => n.Event == FishingEvent.Start, Wait, ct);
        await CastAsync(bot, ct);
        await bot.WaitForAsync<FishingNotice>(n => n.Event == FishingEvent.Stop && n.Info == player.Vid, Wait, ct);

        player.Inventory.EquipmentWindow.Weapon!.Sockets[FishingService.BaitSocket].Should().Be(10);
        await server.OnTheTickAsync(() => player.Inventory.Items.Should().NotContain(i => i.ItemId == TestServer.Perch));
        player.Fishing.Should().BeNull();
    }

    [Fact]
    public async Task APullAfterTheWindow_LosesTheFishAndTheBaitAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, bot, player, rod, bait) = await StartAsync(File("always"), o => o.PullWindowSeconds = 0.5, ct);
        await using var _ = server;
        await using var __ = bot;
        await UseBaitAsync(bot, bait, rod, ct);
        await WaitForBaitAsync(server, player, 10, ct);
        await CastAsync(bot, ct);
        await bot.WaitForAsync<FishingNotice>(n => n.Event == FishingEvent.React, Wait, ct);
        await bot.WaitForAsync<FishingNotice>(n => n.Event == FishingEvent.Fail && n.Info == player.Vid, Wait, ct);

        player.Inventory.EquipmentWindow.Weapon!.Sockets[FishingService.BaitSocket].Should().Be(0);
        await server.OnTheTickAsync(() => player.Inventory.Items.Should().NotContain(i => i.ItemId == TestServer.Perch));
    }

    [Fact]
    public async Task ACastWithNoWaterInFront_IsRefused_AndTheBaitStaysAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, bot, player, rod, bait) = await StartAsync(File("always"), ct: ct);
        await using var _ = server;
        await using var __ = bot;
        await UseBaitAsync(bot, bait, rod, ct);
        await WaitForBaitAsync(server, player, 10, ct);
        await CastAsync(bot, ct, rotation: 36); // 180 degrees: away from the water
        await bot.WaitForAsync<ChatOutcoming>(m => m.Message == Texts.Angling.NoWater.Format(Language.Pt), Wait, ct);

        player.Fishing.Should().BeNull();
        player.Inventory.EquipmentWindow.Weapon!.Sockets[FishingService.BaitSocket].Should().Be(10);
    }

    [Fact]
    public async Task ACastWhereThereAreNoFish_IsRefused_AndTheBaitStaysAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, bot, player, rod, bait) = await StartAsync(File("always", place: "somewhere_else"), ct: ct);
        await using var _ = server;
        await using var __ = bot;
        await UseBaitAsync(bot, bait, rod, ct);
        await WaitForBaitAsync(server, player, 10, ct);
        await CastAsync(bot, ct);
        await bot.WaitForAsync<ChatOutcoming>(m => m.Message == Texts.Angling.NoFish.Format(Language.Pt), Wait, ct);

        player.Fishing.Should().BeNull();
        player.Inventory.EquipmentWindow.Weapon!.Sockets[FishingService.BaitSocket].Should().Be(10);
    }

    [Fact]
    public async Task AStepAwayFromTheSpot_EndsTheLine_AndTheBaitStaysAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, bot, player, rod, bait) = await StartAsync(File("always"), o => o.BiteMinSeconds = o.BiteMaxSeconds = 30, ct);
        await using var _ = server;
        await using var __ = bot;
        await UseBaitAsync(bot, bait, rod, ct);
        await WaitForBaitAsync(server, player, 10, ct);
        await CastAsync(bot, ct);
        await bot.WaitForAsync<FishingNotice>(n => n.Event == FishingEvent.Start, Wait, ct);
        await server.OnTheTickAsync(() => player.PositionX += 300);
        await bot.WaitForAsync<FishingNotice>(n => n.Event == FishingEvent.Stop, Wait, ct);

        player.Fishing.Should().BeNull();
        player.Inventory.EquipmentWindow.Weapon!.Sockets[FishingService.BaitSocket].Should().Be(10);
    }

    [Fact]
    public async Task WithARodInTheHand_ThePlayerCannotHitAMonsterAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, bot, player, _, _) = await StartAsync(File("always"), ct: ct);
        await using var _ = server;
        await using var __ = bot;
        var dog = server.SpawnMonster(TestServer.WildDog, player.PositionX + 100, player.PositionY);
        await TestServer.WaitUntilAsync(() => Task.FromResult(dog.Map is not null), "the dog is on the map", ct);
        var before = dog.Health;
        for (var i = 0; i < 3; i++) await bot.SendAsync(new Attack { Vid = dog.Vid }, ct);
        await bot.SyncAsync(ct);

        dog.Health.Should().Be(before);
    }

    [Fact]
    public async Task APlaceWhoseFishAllWeighNothing_RefusesTheCast_AndTheBaitStaysAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, bot, player, rod, bait) = await StartAsync(File("always", nothing: 5, weight: 0), ct: ct);
        await using var _ = server;
        await using var __ = bot;
        await UseBaitAsync(bot, bait, rod, ct);
        await WaitForBaitAsync(server, player, 10, ct);
        await CastAsync(bot, ct);
        await bot.WaitForAsync<ChatOutcoming>(m => m.Message == Texts.Angling.NoFish.Format(Language.Pt), Wait, ct);
        await bot.SyncAsync(ct);

        player.Fishing.Should().BeNull();
        player.Inventory.EquipmentWindow.Weapon!.Sockets[FishingService.BaitSocket].Should().Be(10);
        bot.PacketLog.Should().NotContain(e => !e.Sent && e.Packet is FishingNotice, "no line went out");
    }

    private static int SeedWhere(Func<int, bool> fits) => Enumerable.Range(1, 5000).First(fits);

    private static async Task<(TestServer Server, HeadlessClient Bot, PlayerEntity Player, MonsterEntity Fisherman)> FishermanAsync(int seed, CancellationToken ct)
    {
        var (server, bot, player, _, _) = await StartAsync(File("always"), o => o.Seed = seed, ct);
        var fisherman = server.SpawnMonster(TestServer.WildDog, player.PositionX + 100, player.PositionY);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == fisherman.Vid, Wait, ct);
        return (server, bot, player, fisherman);
    }

    private static Task GiveRodAsync(HeadlessClient bot, MonsterEntity fisherman, ItemInstance rod, CancellationToken ct) =>
        bot.SendAsync(new ItemGive { TargetVid = fisherman.Vid, Window = rod.Window, Position = (ushort)rod.Position, Count = 1 }, ct);

    [Fact]
    public async Task AFullRodGivenToTheFisherman_BecomesTheNextOne_WithNoPoints_InOneOperationAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, bot, player, fisherman) = await FishermanAsync(1, ct);
        await using var _ = server;
        await using var __ = bot;
        var old = await server.GiveItemAsync(player, TestServer.FishingRod1, i => i.Sockets[FishingService.PointsSocket] = 10);
        await GiveRodAsync(bot, fisherman, old, ct);
        await bot.WaitForAsync<ChatOutcoming>(m => m.Message == Texts.Angling.UpgradeOk.Format(Language.Pt, 2), Wait, ct);

        var made = await server.ReadAsync(() => player.Inventory.Items.Single(i => i.ItemId == TestServer.FishingRod2));
        made.Sockets[FishingService.PointsSocket].Should().Be(0);
        await server.OnTheTickAsync(() => player.Inventory.Items.Should().NotContain(i => i.Id == old.Id, "the old rod is gone"));
        await server.Services.GetRequiredService<WriteBehindQueue>().FlushAsync();
        using var scope = server.Services.CreateScope();
        var log = scope.ServiceProvider.GetRequiredService<IMovementRepository>();
        var trail = await log.GetItemTrailAsync(old.Id, token: ct);
        trail.Select(x => x.Reason).Should().Equal((short)MoveReason.GmCommand, (short)MoveReason.UpgradeSuccess);
        var (items, _) = await log.GetOperationAsync(trail[^1].OperationId, ct);
        items.Should().HaveCount(2, "the old rod that went and the new one that came, in one operation");
    }

    [Fact]
    public async Task AFailedUpgrade_LeavesTheRodBelow_WithNoPointsAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var seed = SeedWhere(s => new Random(s).Next(100) >= FishingRules.UpgradeChance(2));
        var (server, bot, player, fisherman) = await FishermanAsync(seed, ct);
        await using var _ = server;
        await using var __ = bot;
        var old = await server.GiveItemAsync(player, TestServer.FishingRod2, i => i.Sockets[FishingService.PointsSocket] = 20);
        await GiveRodAsync(bot, fisherman, old, ct);
        await bot.WaitForAsync<ChatOutcoming>(m => m.Message == Texts.Angling.UpgradeFailed.Format(Language.Pt, 1), Wait, ct);

        await server.OnTheTickAsync(() => player.Inventory.Items.Should().NotContain(i => i.Id == old.Id));
        var made = await server.ReadAsync(() => player.Inventory.Items.Single(i => i.ItemId == TestServer.FishingRod1 && i.Id != old.Id && !ReferenceEquals(i, player.Inventory.EquipmentWindow.Weapon)));
        made.Sockets[FishingService.PointsSocket].Should().Be(0);
    }

    [Fact]
    public async Task ARodThatIsNotFull_OrIsWorn_IsNotUpgradedAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, bot, player, fisherman) = await FishermanAsync(1, ct);
        await using var _ = server;
        await using var __ = bot;
        var notFull = await server.GiveItemAsync(player, TestServer.FishingRod2, i => i.Sockets[FishingService.PointsSocket] = 19);
        await GiveRodAsync(bot, fisherman, notFull, ct);
        await bot.WaitForAsync<ChatOutcoming>(m => m.Message == Texts.Angling.UpgradeNotFull.Format(Language.Pt, 19, 20), Wait, ct);

        var worn = player.Inventory.EquipmentWindow.Weapon!;
        await server.OnTheTickAsync(() => worn.Sockets[FishingService.PointsSocket] = 10);
        await GiveRodAsync(bot, fisherman, worn, ct);
        await bot.WaitForAsync<ChatOutcoming>(m => m.Message == Texts.Angling.UpgradeWorn.Format(Language.Pt), Wait, ct);

        await server.OnTheTickAsync(() => player.Inventory.Items.Should().Contain(i => i.Id == notFull.Id));
        player.Inventory.EquipmentWindow.Weapon.Should().BeSameAs(worn);
        await server.OnTheTickAsync(() => player.Inventory.Items.Should().ContainSingle(i => i.ItemId == TestServer.FishingRod2, "no new rod"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task APullAfterTheBite_TrainsTheRodByItsDraw_AndThePointsSurviveARelogAsync(bool trains)
    {
        var ct = TestContext.Current.CancellationToken;
        var shape = new FishingOptions { BiteMinSeconds = 1, BiteMaxSeconds = 1, BestMomentJitterSteps = 0 };
        var seed = SeedWhere(s => (CastDraw.Make(new Random(new Random(s).Next()), shape, 1).TrainRoll % FishingRules.TrainOneIn(1) == 0) == trains);
        var (server, bot, player, rod, bait) = await StartAsync(File("always"), o => o.Seed = seed, ct);
        await using var _ = server;
        var accountId = player.Player.AccountId;
        await UseBaitAsync(bot, bait, rod, ct);
        await WaitForBaitAsync(server, player, 10, ct);
        await CastAsync(bot, ct);
        await bot.WaitForAsync<FishingNotice>(n => n.Event == FishingEvent.React, Wait, ct);
        await CastAsync(bot, ct);
        await bot.WaitForAsync<FishingNotice>(n => n.Event == FishingEvent.Success, Wait, ct);
        var points = trains ? 1 : 0;
        player.Inventory.EquipmentWindow.Weapon!.Sockets[FishingService.PointsSocket].Should().Be(points);

        await bot.DisposeAsync();
        await TestServer.WaitUntilAsync(async () =>
        {
            var session = await server.Services.GetRequiredService<ICacheManager>().Shared.ExistsAsync($"account:token:{accountId}");
            return server.World.GetPlayer("Angler") is null && session == 0;
        }, "the angler left and was saved", ct);
        var (again, _) = await server.EnterGameAsync("angler", "Angler", ct);
        await using var ___ = again;
        var back = (PlayerEntity)server.Player("Angler");
        back.Inventory.EquipmentWindow.Weapon!.Sockets[FishingService.PointsSocket].Should().Be(points);
    }

    internal static Task<ChatOutcoming> SaysAsync(HeadlessClient bot, Text text, CancellationToken ct) =>
        bot.WaitForAsync<ChatOutcoming>(m => m.Message == text.Format(Language.Pt), Wait, ct);

    [Fact]
    public async Task ACastRightAfterAnother_IsToldItIsTooSoon_AndTheLineGoesOnlyAfterThePaceAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, bot, player, rod, bait) = await StartAsync(File("always"), o => { o.MinSecondsBetweenCasts = 60; o.BiteMinSeconds = o.BiteMaxSeconds = 30; }, ct);
        await using var _ = server;
        await using var __ = bot;
        await UseBaitAsync(bot, bait, rod, ct);
        await WaitForBaitAsync(server, player, 10, ct);
        await CastAsync(bot, ct);
        await bot.WaitForAsync<FishingNotice>(n => n.Event == FishingEvent.Start, Wait, ct);
        await CastAsync(bot, ct); // the pull
        await bot.WaitForAsync<FishingNotice>(n => n.Event == FishingEvent.Stop, Wait, ct);
        await CastAsync(bot, ct);
        await SaysAsync(bot, Texts.Angling.TooSoon, ct);

        player.Fishing.Should().BeNull();
    }

    [Fact]
    public async Task TooManyCasts_RefusedOnesToo_AreToldTooManyAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, bot, player, _, _) = await StartAsync(File("always"), o => o.MaxCastsPerWindow = 2, ct);
        await using var _ = server;
        await using var __ = bot;
        await CastAsync(bot, ct); // no bait: refused, and counted
        await SaysAsync(bot, Texts.Angling.NoBait, ct);
        await CastAsync(bot, ct);
        await CastAsync(bot, ct);
        await CastAsync(bot, ct);
        await Task.Delay(1200, ct); // the text of a refusal is told once a second at most
        await CastAsync(bot, ct);
        await SaysAsync(bot, Texts.Angling.TooMany, ct);

        player.Fishing.Should().BeNull();
        bot.PacketLog.Count(e => !e.Sent && e.Packet is ChatOutcoming c && c.Message == Texts.Angling.NoBait.Format(Language.Pt)).Should().BeLessThan(3, "refusals do not each send a line");
    }

    [Fact]
    public async Task AHit_EndsTheLine_AndTheBaitStaysAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, bot, player, rod, bait) = await StartAsync(File("always"), o => o.BiteMinSeconds = o.BiteMaxSeconds = 30, ct);
        await using var _ = server;
        await using var __ = bot;
        await UseBaitAsync(bot, bait, rod, ct);
        await WaitForBaitAsync(server, player, 10, ct);
        await CastAsync(bot, ct);
        await bot.WaitForAsync<FishingNotice>(n => n.Event == FishingEvent.Start, Wait, ct);
        await server.OnTheTickAsync(() => player.Health -= 1);
        await bot.WaitForAsync<FishingNotice>(n => n.Event == FishingEvent.Stop, Wait, ct);

        player.Fishing.Should().BeNull();
        player.Inventory.EquipmentWindow.Weapon!.Sockets[FishingService.BaitSocket].Should().Be(10);
    }

    [Fact]
    public async Task OnAHorse_ACastIsRefused_AndALineThatIsOutEndsAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, bot, player, rod, bait) = await StartAsync(File("always"), o => o.BiteMinSeconds = o.BiteMaxSeconds = 30, ct);
        await using var _ = server;
        await using var __ = bot;
        await UseBaitAsync(bot, bait, rod, ct);
        await WaitForBaitAsync(server, player, 10, ct);
        await CastAsync(bot, ct);
        await bot.WaitForAsync<FishingNotice>(n => n.Event == FishingEvent.Start, Wait, ct);
        await server.OnTheTickAsync(() =>
        {
            player.GiveHorse(25);
            player.GetOnHorse(anywhere: true);
        });
        await bot.WaitForAsync<FishingNotice>(n => n.Event == FishingEvent.Stop, Wait, ct);
        player.Fishing.Should().BeNull();

        await Task.Delay(1200, ct);
        await CastAsync(bot, ct);
        await SaysAsync(bot, Texts.Horse.NotInTheSaddle, ct);
        player.Inventory.EquipmentWindow.Weapon!.Sockets[FishingService.BaitSocket].Should().Be(10);
    }

    [Fact]
    public async Task ARodThatLeavesTheHand_AndAPullRightAfter_LoseNothing_AndOneRodIsLeftAfterARelogAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, bot, player, rod, bait) = await StartAsync(File("always"), ct: ct);
        await using var _ = server;
        var accountId = player.Player.AccountId;
        await UseBaitAsync(bot, bait, rod, ct);
        await WaitForBaitAsync(server, player, 10, ct);
        await CastAsync(bot, ct);
        await bot.WaitForAsync<FishingNotice>(n => n.Event == FishingEvent.React, Wait, ct);
        // in one tick: the rod goes to the bag, and the pull comes right after
        await server.OnTheTickAsync(async () =>
        {
            player.RemoveItem(rod); // out of the hand with no wait: the tick does not run between it and the pull
            await server.Services.GetRequiredService<FishingService>().OnPacketAsync(player, 0);
        });
        await bot.WaitForAsync<FishingNotice>(n => n.Event == FishingEvent.Stop, Wait, ct);
        await bot.SyncAsync(ct);

        player.Fishing.Should().BeNull();
        await server.OnTheTickAsync(() => player.Inventory.Items.Should().NotContain(i => i.ItemId == TestServer.Perch));
        await bot.DisposeAsync();
        await TestServer.WaitUntilAsync(async () =>
        {
            var session = await server.Services.GetRequiredService<ICacheManager>().Shared.ExistsAsync($"account:token:{accountId}");
            return server.World.GetPlayer("Angler") is null && session == 0;
        }, "the angler left and was saved", ct);
        var (again, _) = await server.EnterGameAsync("angler", "Angler", ct);
        await using var ___ = again;
        var back = (PlayerEntity)server.Player("Angler");
        var rods = await server.ReadAsync(() => back.Inventory.Items.Concat(new[] { back.Inventory.EquipmentWindow.Weapon }.OfType<ItemInstance>()).Where(i => i.ItemId == TestServer.FishingRod1).ToList());
        rods.Should().ContainSingle("exactly one rod").Which.Sockets[FishingService.BaitSocket].Should().Be(10);
    }

    [Fact]
    public async Task ACastWithNoBait_IsRefusedAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, bot, player, _, _) = await StartAsync(File("always"), ct: ct);
        await using var _ = server;
        await using var __ = bot;
        await CastAsync(bot, ct);
        await bot.WaitForAsync<ChatOutcoming>(m => m.Message == Texts.Angling.NoBait.Format(Language.Pt), Wait, ct);
        player.Fishing.Should().BeNull();
    }
}
