using AwesomeAssertions;
using Game.Tests.Extensions;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Packets;
using Pallasite.Game;
using Pallasite.Game.Mining;
using Pallasite.Game.Persistence;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>Mining (docs/design/mining.md): a pickaxe in the hand, a click on a vein, strokes, one roll, ore on the ground; the pickaxe NPC and the smelter</summary>
public sealed class MiningTests
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(15);

    private static string File(uint price = 1000, bool stone = true) => $$"""
        { "pickaxes": [ {{string.Join(", ", Enumerable.Range(0, 10).Select(i => TestServer.Pickaxe0 + i))}} ], "pickaxeNpc": {{TestServer.Smith}},
          "spiritStones": [ {{TestServer.SpiritStone}} ],
          "ores": [ { "ore": {{TestServer.RawOre}}, "refined": {{TestServer.RefinedOre}}, "price": {{price}}, "smelter": {{TestServer.Smith}}, "needsStone": {{(stone ? "true" : "false")}} },
                    { "ore": {{TestServer.RawOre2}}, "refined": {{TestServer.RefinedOre2}}, "price": {{price}}, "smelter": {{TestServer.OtherSmith}} } ],
          "places": [ { "id": "valley", "map": "{{TestServer.MapName}}", "x": 10, "y": 10, "range": 1, "kinds": [ { "vein": {{TestServer.VeinRace}}, "ore": {{TestServer.RawOre}}, "weight": 10 } ] } ] }
        """;

    private static async Task<(TestServer Server, HeadlessClient Bot, PlayerEntity Player, MiningService Mining)> StartAsync(
        int grade, Action<MiningOptions>? options = null, bool roll = true, Func<int, int, int>? roller = null, CommitHook? commits = null, CancellationToken ct = default)
    {
        var server = new TestServer
        {
            Npcs = [TestServer.VeinRace, TestServer.Smith, TestServer.OtherSmith],
            MoreMaps = [$"{OtherMap} 0 0 4 4"],
            ReplaceServices = services =>
            {
                if (commits is not null) services.AddSingleton<IInterceptor>(commits);
            },
            GameSettings = o =>
            {
                o.Mining.MinLevel = 1;
                o.Mining.StrokeSeconds = 0.1;
                o.Mining.MinSecondsBetweenClicks = 0;
                options?.Invoke(o.Mining);
            },
        };
        await server.InitializeAsync();
        Assert.True(MiningFile.TryParse(File(), out var parsed, out var error), error);
        var mining = server.Services.GetRequiredService<MiningService>();
        mining.Set(parsed);
        mining.Roller = roller ?? (roll ? (min, _) => min : (_, max) => max - 1); // every draw at the bottom (everything hits), or at the top (nothing does)
        var (bot, _) = await server.EnterGameAsync("miner", "Miner", ct);
        var player = (PlayerEntity)server.Player("Miner");
        var pickaxe = await server.GiveItemAsync(player, TestServer.Pickaxe0 + (uint)grade);
        await bot.SendAsync(new ItemUse { Window = pickaxe.Window, Position = (ushort)pickaxe.Position }, ct);
        await TestServer.WaitUntilAsync(() => Task.FromResult(player.Inventory.EquipmentWindow.Weapon is { } w && w.ItemId == TestServer.Pickaxe0 + (uint)grade), "the pickaxe is worn", ct);
        return (server, bot, player, mining);
    }

    private const string OtherMap = "metin2_map_b1";

    private static async Task<MonsterEntity> VeinAsync(TestServer server, HeadlessClient bot, PlayerEntity player, MiningService mining, int metersAway, CancellationToken ct)
    {
        var vein = server.SpawnMonster(TestServer.VeinRace, player.PositionX + metersAway * 100, player.PositionY);
        var place = mining.File.Places[0];
        await server.OnTheTickAsync(() => vein.Vein = new MiningVein { Kind = place.Kinds[0], Place = place });
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == vein.Vid, Wait, ct);
        return vein;
    }

    private static Task ClickAsync(HeadlessClient bot, MonsterEntity vein, CancellationToken ct) => bot.SendAsync(new ClickNpc { Vid = vein.Vid }, ct);

    private static Task<ChatOutcoming> SaysAsync(HeadlessClient bot, Text text, CancellationToken ct, params object[] args) =>
        bot.WaitForAsync<ChatOutcoming>(m => m.Message == text.Format(Language.Pt, args), Wait, ct);

    private static int Points(PlayerEntity player) => player.Inventory.EquipmentWindow.Weapon!.Sockets[MiningService.PointsSocket];

    [Fact]
    public async Task ADigOnAVeinInReach_ShowsTheStrokes_GivesAPoint_AndPutsTheOreOnTheGroundForTheDiggerAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, bot, player, mining) = await StartAsync(0, ct: ct);
        await using var _ = server;
        await using var __ = bot;
        var vein = await VeinAsync(server, bot, player, mining, 2, ct);
        await ClickAsync(bot, vein, ct);
        var motion = await bot.WaitForAsync<DigMotion>(m => m.Vid == player.Vid && m.TargetVid == vein.Vid, Wait, ct);
        motion.Count.Should().Be(5, "the draw was at the bottom: the fewest strokes");
        await SaysAsync(bot, Texts.Digging.Found, ct, 1);

        Points(player).Should().Be(1);
        player.Digging.Should().BeNull();
        var add = await bot.WaitForAsync<GroundItemAdd>(g => g.ItemId == TestServer.RawOre, Wait, ct);
        GroundItem? ore = null;
        await server.OnTheTickAsync(() => ore = player.Map!.GetEntity(add.Vid) as GroundItem);
        ore.Should().NotBeNull();
        ore!.OwnerName.Should().Be("Miner");
        ore.Item.Count.Should().Be(1);
        MathUtilsDistance(ore, player).Should().BeLessThanOrEqualTo(300, "within 2 m on each side");
    }

    private static double MathUtilsDistance(GroundItem a, PlayerEntity b) => Math.Sqrt(Math.Pow(a.PositionX - b.PositionX, 2) + Math.Pow(a.PositionY - b.PositionY, 2));

    /// <summary>The write of the point takes time: what happens to him meanwhile (nothing, he moved, he went to another map, he left) decides where the ore falls, or that it does not</summary>
    [Theory]
    [InlineData("moved", true)]
    [InlineData("other map", false)]
    [InlineData("left the game", false)]
    public async Task TheOreOfADig_FallsWhereTheDigWas_AndNotForOneWhoWentOrLeftDuringTheWriteAsync(string what, bool falls)
    {
        var ct = TestContext.Current.CancellationToken;
        var commits = new CommitHook();
        var (server, bot, player, mining) = await StartAsync(0, commits: commits, ct: ct);
        await using var _ = server;
        await using var __ = bot;
        var vein = await VeinAsync(server, bot, player, mining, 2, ct);
        (int X, int Y) at = default;
        Task? finishing = null;
        // the write is held until the change is made: answered before FinishAsync awaits it, the rest would run before the change
        var changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
#pragma warning disable VSTHRD003 // the test completes it
        commits.Before = () => changed.Task;
#pragma warning restore VSTHRD003
        await server.OnTheTickAsync(() =>
        {
            at = (player.PositionX, player.PositionY);
            var draw = DigDraw.Make((min, _) => min);
            var session = new DigSession
            {
                Vein = vein, Map = player.Map!, Pickaxe = player.Inventory.EquipmentWindow.Weapon!, Grade = 0, Draw = draw, Length = TimeSpan.Zero,
                StartedAt = 0, At = at, Hp = player.GetPoint(EPoint.HP),
            };
            player.Digging = session;
            finishing = mining.FinishAsync(player, session); // the write is under way; the tick goes on
            switch (what)
            {
                case "moved": player.PositionX += 2000; break;
                case "other map": player.Map = server.World.GetMapByName(OtherMap); break;
                default: player.LeftTheGame = true; break;
            }

            changed.SetResult();
        });
        await finishing!;

        Points(player).Should().Be(1, "the point was written before");
        if (!falls)
        {
            await bot.SyncAsync(ct);
            bot.PacketLog.Should().NotContain(e => !e.Sent && e.Packet is GroundItemAdd);
            var found = Texts.Digging.Found.Format(Language.Pt, 1);
            bot.PacketLog.Should().NotContain(e => !e.Sent && e.Packet is ChatOutcoming && ((ChatOutcoming)e.Packet).Message == found, "no ore was made, and he was told nothing");
            return;
        }

        var add = await bot.WaitForAsync<GroundItemAdd>(g => g.ItemId == TestServer.RawOre, Wait, ct);
        GroundItem? ore = null;
        await server.OnTheTickAsync(() => ore = vein.Map!.GetEntity(add.Vid) as GroundItem);
        ore.Should().NotBeNull();
        Math.Sqrt(Math.Pow(ore!.PositionX - at.X, 2) + Math.Pow(ore.PositionY - at.Y, 2)).Should().BeLessThanOrEqualTo(300, "where the dig was, not where he is now");
    }

    [Fact]
    public async Task ADigThatRollsBadly_GivesAPointAndNoOreAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, bot, player, mining) = await StartAsync(0, roll: false, ct: ct);
        await using var _ = server;
        await using var __ = bot;
        var vein = await VeinAsync(server, bot, player, mining, 2, ct);
        await ClickAsync(bot, vein, ct);
        await SaysAsync(bot, Texts.Digging.Nothing, ct);

        Points(player).Should().Be(1);
        await bot.SyncAsync(ct);
        bot.PacketLog.Should().NotContain(e => !e.Sent && e.Packet is GroundItemAdd);
    }

    [Fact]
    public async Task AVeinOutOfReach_IsRefusedAtTheStart_WithNothingStartedAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, bot, player, mining) = await StartAsync(0, ct: ct);
        await using var _ = server;
        await using var __ = bot;
        var vein = await VeinAsync(server, bot, player, mining, 8, ct);
        await ClickAsync(bot, vein, ct);
        await SaysAsync(bot, Texts.Digging.TooFar, ct);

        player.Digging.Should().BeNull();
        bot.PacketLog.Should().NotContain(e => !e.Sent && e.Packet is DigMotion);
    }

    [Fact]
    public async Task AVeinThatIsOutOfReachAtTheEnd_EndsTheDigWithNoRollAndNoPointAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, bot, player, mining) = await StartAsync(0, o => o.StrokeSeconds = 0.5, ct: ct);
        await using var _ = server;
        await using var __ = bot;
        var vein = await VeinAsync(server, bot, player, mining, 2, ct);
        await ClickAsync(bot, vein, ct);
        await bot.WaitForAsync<DigMotion>(_ => true, Wait, ct);
        await server.OnTheTickAsync(() => vein.PositionX += 1500); // the vein is far now, he has not moved
        await SaysAsync(bot, Texts.Digging.Stopped, ct);

        player.Digging.Should().BeNull();
        Points(player).Should().Be(0);
        await bot.SyncAsync(ct);
        bot.PacketLog.Should().NotContain(e => !e.Sent && e.Packet is GroundItemAdd);
    }

    [Theory]
    [InlineData("a step away")]
    [InlineData("a hit")]
    [InlineData("the pickaxe taken off")]
    public async Task ADigThatIsInterrupted_EndsWithNoRollAndNoPointAsync(string how)
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, bot, player, mining) = await StartAsync(0, o => o.StrokeSeconds = 0.5, ct: ct);
        await using var _ = server;
        await using var __ = bot;
        var vein = await VeinAsync(server, bot, player, mining, 2, ct);
        var pickaxe = player.Inventory.EquipmentWindow.Weapon!; // the item itself: the hand may be empty at the end
        await ClickAsync(bot, vein, ct);
        await bot.WaitForAsync<DigMotion>(_ => true, Wait, ct);
        await server.OnTheTickAsync(() =>
        {
            if (how == "a step away") player.PositionX += 100;
            else if (how == "a hit") player.Health -= 1;
            else player.RemoveItem(player.Inventory.EquipmentWindow.Weapon!);
        });
        await SaysAsync(bot, Texts.Digging.Stopped, ct);

        player.Digging.Should().BeNull();
        pickaxe.Sockets[MiningService.PointsSocket].Should().Be(0, "no dig reached its end");
        await bot.SyncAsync(ct);
        bot.PacketLog.Should().NotContain(e => !e.Sent && e.Packet is GroundItemAdd);
    }

    [Fact]
    public async Task AnotherPickaxeOfTheSameGradePutInTheHand_EndsTheDigWithNoRollAndNoPointAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, bot, player, mining) = await StartAsync(0, o => o.StrokeSeconds = 0.5, ct: ct);
        await using var _ = server;
        await using var __ = bot;
        var first = player.Inventory.EquipmentWindow.Weapon!;
        var second = await server.GiveItemAsync(player, TestServer.Pickaxe0);
        var vein = await VeinAsync(server, bot, player, mining, 2, ct);
        await ClickAsync(bot, vein, ct);
        await bot.WaitForAsync<DigMotion>(_ => true, Wait, ct);
        await bot.SendAsync(new ItemUse { Window = second.Window, Position = (ushort)second.Position }, ct); // the other one into the hand, the first to the bag
        await SaysAsync(bot, Texts.Digging.Stopped, ct);

        player.Inventory.EquipmentWindow.Weapon.Should().BeSameAs(second);
        await server.OnTheTickAsync(() => (first.Sockets[MiningService.PointsSocket], second.Sockets[MiningService.PointsSocket]).Should().Be((0, 0)));
        await bot.SyncAsync(ct);
        bot.PacketLog.Should().NotContain(e => !e.Sent && e.Packet is GroundItemAdd);
    }

    [Fact]
    public async Task ADigWithAFullBag_StillGivesTheOreOnTheGroundAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, bot, player, mining) = await StartAsync(0, ct: ct);
        await using var _ = server;
        await using var __ = bot;
        for (var i = 0; i < 200; i++)
        {
            try
            {
                await server.GiveItemAsync(player, TestServer.Pickaxe0 + 1);
            }
            catch (InvalidOperationException)
            {
                break;
            }
        }

        var vein = await VeinAsync(server, bot, player, mining, 2, ct);
        await ClickAsync(bot, vein, ct);
        await SaysAsync(bot, Texts.Digging.Found, ct, 1);

        await bot.WaitForAsync<GroundItemAdd>(g => g.ItemId == TestServer.RawOre, Wait, ct);
    }

    [Fact]
    public async Task ADigsPointsSurviveARelogAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, bot, player, mining) = await StartAsync(0, ct: ct);
        await using var _ = server;
        var accountId = player.Player.AccountId;
        var vein = await VeinAsync(server, bot, player, mining, 2, ct);
        await ClickAsync(bot, vein, ct);
        await SaysAsync(bot, Texts.Digging.Found, ct, 1);
        await bot.DisposeAsync();
        await TestServer.WaitUntilAsync(async () =>
        {
            var session = await server.Services.GetRequiredService<ICacheManager>().Shared.ExistsAsync($"account:token:{accountId}");
            return server.World.GetPlayer("Miner") is null && session == 0;
        }, "the miner left and was saved", ct);
        var (again, _) = await server.EnterGameAsync("miner", "Miner", ct);
        await using var ___ = again;

        Points((PlayerEntity)server.Player("Miner")).Should().Be(1);
    }

    private static async Task<(TestServer Server, HeadlessClient Bot, PlayerEntity Player, MonsterEntity Smith)> SmithAsync(
        int grade, Action<MiningOptions>? options, bool roll, Func<int, int, int>? roller, CancellationToken ct)
    {
        var (server, bot, player, _) = await StartAsync(grade, options, roll, roller, ct: ct);
        var smith = server.SpawnMonster(TestServer.Smith, player.PositionX + 100, player.PositionY);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == smith.Vid, Wait, ct);
        await server.GiveItemAsync(player, TestServer.Pickaxe0 + (uint)grade); // the one to give: the one in the hand is not given
        return (server, bot, player, smith);
    }

    /// <summary>The pickaxe of this grade that is in the bag (the one in the hand is another item)</summary>
    private static ItemInstance InBag(PlayerEntity player, int grade) =>
        player.Inventory.Items.Single(i => i.ItemId == TestServer.Pickaxe0 + (uint)grade && i.Window == WindowType.INVENTORY && !ReferenceEquals(i, player.Inventory.EquipmentWindow.Weapon));

    private static Task GiveAsync(HeadlessClient bot, MonsterEntity npc, ItemInstance item, CancellationToken ct) =>
        bot.SendAsync(new ItemGive { TargetVid = npc.Vid, Window = item.Window, Position = (ushort)item.Position, Count = (byte)item.Count }, ct);

    [Fact]
    public async Task AFullPickaxe_GivenToTheSmith_BecomesTheNextOne_WithNoPointsAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, bot, player, smith) = await SmithAsync(0, null, roll: true, null, ct);
        await using var _ = server;
        await using var __ = bot;
        var old = (await server.ReadAsync(() => InBag(player, 0)));
        await server.OnTheTickAsync(() => old.Sockets[MiningService.PointsSocket] = (int)MiningRules.PointsToFull[0]);
        await GiveAsync(bot, smith, old, ct);
        await SaysAsync(bot, Texts.Digging.UpgradeOk, ct, 1);

        (await server.ReadAsync(() => InBag(player, 1))).Sockets[MiningService.PointsSocket].Should().Be(0);
        await server.OnTheTickAsync(() => player.Inventory.Items.Should().NotContain(i => ReferenceEquals(i, old), "the old pickaxe is gone"));
    }

    [Fact]
    public async Task AFailedUpgrade_TakesTenPercentOfThePoints_AndTheOneBelowOnTheOtherRuleAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, bot, player, smith) = await SmithAsync(1, null, roll: false, null, ct);
        await using (server)
        await using (bot)
        {
            var old = (await server.ReadAsync(() => InBag(player, 1)));
            await server.OnTheTickAsync(() => old.Sockets[MiningService.PointsSocket] = (int)MiningRules.PointsToFull[1]);
            await GiveAsync(bot, smith, old, ct);
            await SaysAsync(bot, Texts.Digging.UpgradeFailed, ct, 1, 1200);

            old.Sockets[MiningService.PointsSocket].Should().Be(10_800);
            await server.OnTheTickAsync(() => player.Inventory.Items.Should().Contain(i => ReferenceEquals(i, old)));
        }

        var (server2, bot2, player2, smith2) = await SmithAsync(1, o => o.FailedUpgrade = "OneGradeDown", roll: false, null, ct);
        await using (server2)
        await using (bot2)
        {
            var old = (await server2.ReadAsync(() => InBag(player2, 1)));
            await server2.OnTheTickAsync(() => old.Sockets[MiningService.PointsSocket] = (int)MiningRules.PointsToFull[1]);
            await GiveAsync(bot2, smith2, old, ct);
            await SaysAsync(bot2, Texts.Digging.UpgradeFailedDown, ct, 0);

            (await server2.ReadAsync(() => InBag(player2, 0))).Sockets[MiningService.PointsSocket].Should().Be(0);
            await server2.OnTheTickAsync(() => player2.Inventory.Items.Should().NotContain(i => ReferenceEquals(i, old)));
        }
    }

    [Fact]
    public async Task APickaxeThatIsNotFull_IsNotUpgradedAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, bot, player, smith) = await SmithAsync(0, null, roll: true, null, ct);
        await using var _ = server;
        await using var __ = bot;
        var old = (await server.ReadAsync(() => InBag(player, 0)));
        await GiveAsync(bot, smith, old, ct);
        await SaysAsync(bot, Texts.Digging.UpgradeNotFull, ct, 0, 6000);

        await server.OnTheTickAsync(() => player.Inventory.Items.Should().Contain(i => ReferenceEquals(i, old)));
    }

    private static async Task<(TestServer Server, HeadlessClient Bot, PlayerEntity Player, MonsterEntity Smith, ItemInstance Ore)> OreAsync(
        bool roll, bool stone, uint yang, uint oreItem = TestServer.RawOre, uint npc = TestServer.Smith, Func<int, int, int>? roller = null, CancellationToken ct = default)
    {
        var (server, bot, player, smith) = await SmithAsync(0, null, roll, roller, ct);
        if (npc != TestServer.Smith)
        {
            smith = server.SpawnMonster(npc, player.PositionX + 100, player.PositionY);
            await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == smith.Vid, Wait, ct);
        }

        var ore = await server.GiveItemAsync(player, oreItem, i => i.Count = 100);
        if (stone) await server.GiveItemAsync(player, TestServer.SpiritStone, i => i.Count = 2);
        await server.OnTheTickAsync(() => player.SetPoint(EPoint.GOLD, yang));
        return (server, bot, player, smith, ore);
    }

    [Fact]
    public async Task OneHundredOre_AStone_AndTheYang_GiveOneRefinedOre_InOneOperationAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, bot, player, smith, ore) = await OreAsync(roll: true, stone: true, yang: 5000, ct: ct);
        await using var _ = server;
        await using var __ = bot;
        await GiveAsync(bot, smith, ore, ct);
        await SaysAsync(bot, Texts.Digging.SmeltOk, ct);

        await server.OnTheTickAsync(() => player.Inventory.Items.Should().ContainSingle(i => i.ItemId == TestServer.RefinedOre));
        await server.OnTheTickAsync(() => player.Inventory.Items.Should().NotContain(i => i.ItemId == TestServer.RawOre));
        await server.OnTheTickAsync(() => player.Inventory.Items.Single(i => i.ItemId == TestServer.SpiritStone).Count.Should().Be(1));
        player.GetPoint(EPoint.GOLD).Should().Be(4000);
    }

    [Fact]
    public async Task AFailedSmelting_LosesTheOreTheStoneAndTheYang_AndMakesNothingAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, bot, player, smith, ore) = await OreAsync(roll: false, stone: true, yang: 5000, ct: ct);
        await using var _ = server;
        await using var __ = bot;
        await GiveAsync(bot, smith, ore, ct);
        await SaysAsync(bot, Texts.Digging.SmeltFailed, ct);

        await server.OnTheTickAsync(() => player.Inventory.Items.Select(i => i.ItemId).Should().NotContain([TestServer.RefinedOre, TestServer.RawOre]));
        await server.OnTheTickAsync(() => player.Inventory.Items.Single(i => i.ItemId == TestServer.SpiritStone).Count.Should().Be(1));
        player.GetPoint(EPoint.GOLD).Should().Be(4000);
    }

    [Theory]
    [InlineData(false, 5000u, "stone")]
    [InlineData(true, 999u, "yang")]
    public async Task ASmeltingWithOneThingMissing_ChangesNothingAsync(bool stone, uint yang, string missing)
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, bot, player, smith, ore) = await OreAsync(roll: true, stone, yang, ct: ct);
        await using var _ = server;
        await using var __ = bot;
        await GiveAsync(bot, smith, ore, ct);
        if (missing == "stone") await SaysAsync(bot, Texts.Digging.SmeltNoStone, ct);
        else await SaysAsync(bot, Texts.Digging.SmeltNoYang, ct, 1000);

        ore.Count.Should().Be(100);
        await server.OnTheTickAsync(() => player.Inventory.Items.Should().NotContain(i => i.ItemId == TestServer.RefinedOre));
        player.GetPoint(EPoint.GOLD).Should().Be(yang);
    }

    /// <summary>A roll of 45 on the 1 to 100 of the smelting: it passes at 60 % (the smelter of the ore) and fails at 30 % (another smelter), so a wrong chance shows</summary>
    [Theory]
    [InlineData(TestServer.RawOre, TestServer.Smith, true)]
    [InlineData(TestServer.RawOre, TestServer.OtherSmith, false)]
    [InlineData(TestServer.RawOre2, TestServer.OtherSmith, true)]
    [InlineData(TestServer.RawOre2, TestServer.Smith, false)]
    public async Task ASmelting_HasSixtyPercentAtItsOwnSmelterAndThirtyAtAnotherAsync(uint oreItem, uint npc, bool succeeds)
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, bot, player, smelter, ore) = await OreAsync(roll: true, stone: true, yang: 5000, oreItem, npc, (min, max) => min == 1 && max == 101 ? 45 : min, ct);
        await using var _ = server;
        await using var __ = bot;
        await GiveAsync(bot, smelter, ore, ct);
        await SaysAsync(bot, succeeds ? Texts.Digging.SmeltOk : Texts.Digging.SmeltFailed, ct);

        var refined = oreItem == TestServer.RawOre ? TestServer.RefinedOre : TestServer.RefinedOre2;
        await server.OnTheTickAsync(() => player.Inventory.Items.Count(i => i.ItemId == refined).Should().Be(succeeds ? 1 : 0));
    }

    [Fact]
    public async Task AClickTooSoonAfterTheLast_IsRefused_AndNoSecondDigStartsAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, bot, player, mining) = await StartAsync(0, o => o.MinSecondsBetweenClicks = 60, ct: ct);
        await using var _ = server;
        await using var __ = bot;
        var vein = await VeinAsync(server, bot, player, mining, 2, ct);
        await ClickAsync(bot, vein, ct);
        await SaysAsync(bot, Texts.Digging.Found, ct, 1);
        await ClickAsync(bot, vein, ct);
        await SaysAsync(bot, Texts.Digging.TooSoon, ct);
        await bot.SyncAsync(ct);

        player.Digging.Should().BeNull();
        bot.PacketLog.Count(e => !e.Sent && e.Packet is DigMotion).Should().Be(1);
        Points(player).Should().Be(1);
    }

    [Fact]
    public async Task AVeinThatGrows_IsATargetNoBlowHurts_AndGoesWhenItsLifeEndsAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, bot, player, mining) = await StartAsync(0, ct: ct);
        await using var _ = server;
        await using var __ = bot;
        var place = mining.File.Places[0];
        MonsterEntity? vein = null;
        await server.OnTheTickAsync(() => vein = mining.Grow(server.World, place, place.Kinds[0]));
        vein.Should().NotBeNull();
        place.Alive.Should().BeSameAs(vein);

        await server.OnTheTickAsync(() => vein!.Damage(player, EDamageType.NORMAL, 100).Should().Be(-1));
        vein.Health.Should().Be(vein.MaxHealth, "nothing hurts a vein");
        await server.OnTheTickAsync(() => mining.Grow(server.World, place, place.Kinds[0]).Should().BeNull("one vein at a time in a place"));

        await server.OnTheTickAsync(() => MiningService.Remove((Pallasite.Game.World.Map)vein.Map!, vein));
        vein.Vein!.Gone.Should().BeTrue();
        place.Alive.Should().BeNull();
    }
}
