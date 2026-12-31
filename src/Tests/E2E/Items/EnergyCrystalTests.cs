using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Features;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Exchange;
using Pallasite.API.Packets.Storage;
using Pallasite.API.Packets.Quest;
using Pallasite.Game;
using Pallasite.Game.Alchemist;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

#pragma warning disable CA2000 // the server and the bot are disposed with the scene
namespace E2E;

/// <summary>The energy crystal (docs/design/items/alchemist.md): made at the Alchemist from fragments and yang, used for a share of the worn bonuses</summary>
public sealed class EnergyCrystalTests
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(15);
    private const uint Affect = 531;
    private const byte Point = 128;

    private static string File => $$"""
        { "npcs": [ {{TestServer.Alchemist}} ], "fragment": {{TestServer.Fragment}}, "playerLevel": 35,
          "amounts": [ 4 ], "bands": [ { "fromLevel": 35, "percent": [ 50 ] } ], "crystal": { "item": {{TestServer.Crystal}} } }
        """;

    private sealed class Scene : IAsyncDisposable
    {
        public required TestServer Server { get; init; }
        public required HeadlessClient Bot { get; set; }
        public required PlayerEntity Player { get; set; }
        public required MonsterEntity Npc { get; init; }

        public async ValueTask DisposeAsync()
        {
            await Bot.DisposeAsync();
            await Server.DisposeAsync();
        }
    }

    /// <summary>A level 50 player with 5000 yang next to the Alchemist; every draw is <paramref name="roll"/> (99: the chance fails, 10 %)</summary>
    private static async Task<Scene> StartAsync(CancellationToken ct, int roll = 99, int level = 50)
    {
        var server = new TestServer { Npcs = [TestServer.Alchemist] };
        await server.InitializeAsync();
        var service = server.Services.GetRequiredService<AlchemistService>();
        Assert.True(AlchemistFile.TryParse(File, out var parsed, out var error), error);
        service.Set(parsed);
        service.Roller = (_, _) => roll;
        var (bot, _) = await server.EnterGameAsync("crystal", "Crystal", ct);
        var player = (PlayerEntity)server.Player("Crystal");
        await server.OnTheTickAsync(() =>
        {
            player.Player.Level = (byte)level;
            player.SetPoint(EPoint.GOLD, 5000);
        });
        var npc = server.SpawnMonster(TestServer.Alchemist, player.PositionX + 100, player.PositionY);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == npc.Vid, Wait, ct);
        return new Scene { Server = server, Bot = bot, Player = player, Npc = npc };
    }

    private static async Task RelogAsync(Scene s, CancellationToken ct)
    {
        var accountId = s.Player.Player.AccountId;
        await s.Bot.DisposeAsync();
        await TestServer.WaitUntilAsync(async () =>
        {
            var session = await s.Server.Services.GetRequiredService<ICacheManager>().Shared.ExistsAsync($"account:token:{accountId}");
            return s.Server.World.GetPlayer("Crystal") is null && session == 0;
        }, "he left and was saved", ct);
        (s.Bot, _) = await s.Server.EnterGameAsync("crystal", "Crystal", ct);
        s.Player = (PlayerEntity)s.Server.Player("Crystal");
        await s.Bot.WaitForAsync<SpawnCharacter>(x => x.Vid == s.Npc.Vid, Wait, ct);
    }

    private static Task<ChatOutcoming> SaysAsync(Scene s, Text text, CancellationToken ct, params object[] args) =>
        s.Bot.WaitForAsync<ChatOutcoming>(m => m.Message == text.Format(Language.Pt, args), Wait, ct);

    private static async Task MakeAsync(Scene s, CancellationToken ct)
    {
        await s.Bot.SendAsync(new ClickNpc { Vid = s.Npc.Vid }, ct);
        await s.Bot.WaitForAsync<QuestScript>(q => q.Source.Contains("[QUESTION", StringComparison.Ordinal), Wait, ct);
        await s.Bot.SendAsync(new QuestAnswer { Answer = 0 }, ct);
        await s.Bot.SyncAsync(ct);
    }

    private static int Count(PlayerEntity p, uint item) => p.Inventory.Items.Where(i => i.ItemId == item).Sum(i => i.Count);

    private static ItemInstance[] Crystals(PlayerEntity p) => [.. p.Inventory.Items.Where(i => i.ItemId == TestServer.Crystal).OrderBy(i => i.Position)];

    private static Task<ItemInstance> GiveCrystalAsync(Scene s, int percent, byte count = 1, int seconds = 7200) =>
        s.Server.GiveItemAsync(s.Player, TestServer.Crystal, i => (i.Count, i.Sockets) = (count, [(int)EApplyType.ENERGY, percent, seconds]));

    private static Task UseAsync(Scene s, ItemInstance item, CancellationToken ct) =>
        s.Bot.SendAsync(new ItemUse { Window = item.Window, Position = (ushort)item.Position }, ct);

    [Fact]
    public async Task TheFirstCrystalAlwaysWorks_ALaterOneCanFail_AlsoAfterARelogAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var s = await StartAsync(ct);
        await s.Server.GiveItemAsync(s.Player, TestServer.Fragment, i => i.Count = 20);
        await s.Server.GiveItemAsync(s.Player, TestServer.Fragment, i => i.Count = 45);

        await MakeAsync(s, ct);
        await SaysAsync(s, Texts.Crystal.Made, ct, 10);

        (await s.Server.ReadAsync(() => Count(s.Player, TestServer.Fragment))).Should().Be(35, "20 of one pile and 10 of the other");
        s.Player.GetPoint(EPoint.GOLD).Should().Be(4000);
        (await s.Server.ReadAsync(() => Crystals(s.Player))).Should().ContainSingle().Which.Sockets.Should().Equal((int)EApplyType.ENERGY, 10, 7200);

        await RelogAsync(s, ct);
        await MakeAsync(s, ct);
        await SaysAsync(s, Texts.Crystal.Failed, ct);

        (await s.Server.ReadAsync(() => Count(s.Player, TestServer.Fragment))).Should().Be(5);
        s.Player.GetPoint(EPoint.GOLD).Should().Be(3000);
        (await s.Server.ReadAsync(() => Crystals(s.Player))).Should().ContainSingle();
    }

    [Fact]
    public async Task TwoQuickAnswers_MakeOnlyTheSureOneAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var s = await StartAsync(ct); // a second try would fail, and take its price
        await s.Server.GiveItemAsync(s.Player, TestServer.Fragment, i => i.Count = 60);

        await s.Bot.SendAsync(new ClickNpc { Vid = s.Npc.Vid }, ct);
        await s.Bot.WaitForAsync<QuestScript>(q => q.Source.Contains("[QUESTION", StringComparison.Ordinal), Wait, ct);
        await s.Bot.SendAsync(new QuestAnswer { Answer = 0 }, ct);
        await s.Bot.SendAsync(new QuestAnswer { Answer = 0 }, ct);
        await SaysAsync(s, Texts.Crystal.Made, ct, 10);
        await s.Bot.SyncAsync(ct);

        (await s.Server.ReadAsync(() => Count(s.Player, TestServer.Fragment))).Should().Be(30);
        s.Player.GetPoint(EPoint.GOLD).Should().Be(4000);
        (await s.Server.ReadAsync(() => Crystals(s.Player))).Should().ContainSingle();
    }

    [Theory]
    [InlineData("few fragments")]
    [InlineData("little yang")]
    [InlineData("low level")]
    public async Task WhatHeRefuses_CostsNothingAsync(string what)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var s = await StartAsync(ct, level: what == "low level" ? 34 : 50);
        var fragments = what == "few fragments" ? 29 : 30;
        await s.Server.GiveItemAsync(s.Player, TestServer.Fragment, i => i.Count = (byte)fragments);
        if (what == "little yang") await s.Server.OnTheTickAsync(() => s.Player.SetPoint(EPoint.GOLD, 999));
        var gold = s.Player.GetPoint(EPoint.GOLD);

        await MakeAsync(s, ct);
        if (what == "low level") await SaysAsync(s, Texts.Dismantle.TooLow, ct, 35);
        else await SaysAsync(s, Texts.Crystal.NotEnough, ct, 30, 1000);

        (await s.Server.ReadAsync(() => Count(s.Player, TestServer.Fragment))).Should().Be(fragments);
        s.Player.GetPoint(EPoint.GOLD).Should().Be(gold);
        (await s.Server.ReadAsync(() => Crystals(s.Player))).Should().BeEmpty();
    }

    [Fact]
    public async Task ACrystalInUse_SharesTheSumOfTheWornBonuses_UntilItsTimeIsUpAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var s = await StartAsync(ct);
        var str = (byte)EApplyType.STR;
        var sword = await s.Server.GiveItemAsync(s.Player, TestServer.Sword50, i =>
        {
            i.Attributes[0] = new ItemAttribute(str, 5);
            i.Attributes[5] = new ItemAttribute(str, 100); // a 6th bonus is not counted
        });
        var armour = await s.Server.GiveItemAsync(s.Player, TestServer.Armour, i => i.Attributes[4] = new ItemAttribute(str, 5));
        var (swordCell, armourCell) = await s.Server.ReadAsync(() => (sword.Position, armour.Position));
        await UseAsync(s, sword, ct);
        await UseAsync(s, armour, ct);
        await s.Bot.SyncAsync(ct);
        await s.Server.OnTheTickAsync(() => s.Player.GetBonus(EApplyType.STR).Should().Be(110));
        var crystal = await GiveCrystalAsync(s, 10, count: 2);

        await UseAsync(s, crystal, ct);
        var added = await s.Bot.WaitForAsync<AffectAdd>(a => a.Type == Affect, Wait, ct);
        await s.Bot.SyncAsync(ct);

        (added.PointApplyOn, added.ApplyValue, added.Duration).Should().Be((Point, 10, 7200));
        await s.Server.OnTheTickAsync(() => s.Player.GetBonus(EApplyType.STR).Should().Be(111, "10 % of 5 + 5"));
        (await s.Server.ReadAsync(() => Count(s.Player, TestServer.Crystal))).Should().Be(1, "one of the pile");

        await UseAsync(s, crystal, ct);
        await SaysAsync(s, Texts.Items.EffectAlreadyActive, ct);
        (await s.Server.ReadAsync(() => Count(s.Player, TestServer.Crystal))).Should().Be(1);

        // one piece off counts at once: 10 % of 5 is nothing
        var worn = s.Player.Inventory.EquipmentWindow.Body!;
        await UseAsync(s, worn, ct);
        await s.Bot.SyncAsync(ct);
        await s.Server.OnTheTickAsync(() => s.Player.GetBonus(EApplyType.STR).Should().Be(105));

        await RelogAsync(s, ct);
        var again = await s.Bot.WaitForAsync<AffectAdd>(a => a.Type == Affect, Wait, ct);
        again.Duration.Should().BeInRange(7100, 7200, "the time left");
        await s.Server.OnTheTickAsync(() => s.Player.GetBonus(EApplyType.STR).Should().Be(105));
    }

    [Fact]
    public async Task WhenTheTimeIsUp_EverythingItAddedIsTakenAwayAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var s = await StartAsync(ct);
        var sword = await s.Server.GiveItemAsync(s.Player, TestServer.Sword50, i => i.Attributes[0] = new ItemAttribute((byte)EApplyType.STR, 50));
        await UseAsync(s, sword, ct);
        var crystal = await GiveCrystalAsync(s, 10, seconds: 2);

        await UseAsync(s, crystal, ct);
        await s.Bot.WaitForAsync<AffectAdd>(a => a.Type == Affect, Wait, ct);
        await s.Bot.WaitForAsync<AffectRemove>(a => a.Type == Affect, Wait, ct);
        await s.Bot.SyncAsync(ct);

        await s.Server.OnTheTickAsync(() => s.Player.GetBonus(EApplyType.STR).Should().Be(50));
        await s.Server.OnTheTickAsync(() => s.Player.GetPoint(EPoint.ENERGY).Should().Be(0));
    }

    [Theory]
    [InlineData(200, 7200)] // no strength of the file
    [InlineData(0, 7200)]
    [InlineData(5, 0)] // a listed strength with no time
    public async Task AForgedCrystal_DoesNothing_AndIsKeptAsync(int percent, int seconds)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var s = await StartAsync(ct);
        var crystal = await GiveCrystalAsync(s, percent, seconds: seconds);

        await UseAsync(s, crystal, ct);
        await SaysAsync(s, Texts.Items.NoEffectYet, ct);

        (await s.Server.ReadAsync(() => Crystals(s.Player))).Should().ContainSingle();
        await s.Server.OnTheTickAsync(() => s.Player.HasAffect(Affect).Should().BeFalse());
    }

    [Fact]
    public async Task ATimeLongerThanTheFiles_IsCutToItAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var s = await StartAsync(ct);
        var crystal = await GiveCrystalAsync(s, 5, seconds: 1_000_000);

        await UseAsync(s, crystal, ct);

        (await s.Bot.WaitForAsync<AffectAdd>(a => a.Type == Affect, Wait, ct)).Duration.Should().Be(7200);
    }

    [Fact]
    public async Task TheTimeRunsInTheGameOnly_ALogoutStopsTheClockAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var s = await StartAsync(ct);
        await UseAsync(s, await GiveCrystalAsync(s, 5), ct);
        await s.Bot.WaitForAsync<AffectAdd>(a => a.Type == Affect, Wait, ct);
        await Task.Delay(TimeSpan.FromSeconds(3), ct); // in the game: these count

        var accountId = s.Player.Player.AccountId;
        await s.Bot.DisposeAsync();
        await TestServer.WaitUntilAsync(async () =>
        {
            var session = await s.Server.Services.GetRequiredService<ICacheManager>().Shared.ExistsAsync($"account:token:{accountId}");
            return s.Server.World.GetPlayer("Crystal") is null && session == 0;
        }, "he left and was saved", ct);
        await Task.Delay(TimeSpan.FromSeconds(10), ct); // away: these do not
        (s.Bot, _) = await s.Server.EnterGameAsync("crystal", "Crystal", ct);

        (await s.Bot.WaitForAsync<AffectAdd>(a => a.Type == Affect, Wait, ct)).Duration.Should().BeInRange(7192, 7197);
    }

    [Fact]
    public async Task TheGamesLimits_HoldWithTheShareOnTopAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var s = await StartAsync(ct);
        var sword = await s.Server.GiveItemAsync(s.Player, TestServer.Sword50, i =>
        {
            i.Attributes[0] = new ItemAttribute((byte)EApplyType.MOV_SPEED, 250);
            i.Attributes[1] = new ItemAttribute((byte)EApplyType.ATTACK_SPEED, 250);
            i.Attributes[2] = new ItemAttribute((byte)EApplyType.CRITICAL_PCT, 50);
        });
        await UseAsync(s, sword, ct);

        await UseAsync(s, await GiveCrystalAsync(s, 10), ct);
        await s.Bot.WaitForAsync<AffectAdd>(a => a.Type == Affect, Wait, ct);
        await s.Bot.SyncAsync(ct);

        await s.Server.OnTheTickAsync(() => s.Player.GetBonus(EApplyType.MOV_SPEED).Should().Be(275, "the sum has the share"));
        await s.Server.OnTheTickAsync(() => ((int)s.Player.MovementSpeed, (int)s.Player.AttackSpeed).Should()
            .Be((Entity.PLAYER_MOVEMENT_SPEED_LIMIT, Entity.PLAYER_ATTACK_SPEED_LIMIT)));
        // the critical and the piercing are cut where a hit reads them (the soft cap), after the share
        await s.Server.OnTheTickAsync(() => s.Player.GetPoint(EPoint.CRITICAL_PERCENTAGE).Should().Be(55));
    }

    [Fact]
    public async Task EqualCrystalsStack_OnArrivalAndByDragging_OthersDoNot_AndASplitKeepsTheFieldsAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var s = await StartAsync(ct);
        var pile = await GiveCrystalAsync(s, 5, count: 3);
        var other = await GiveCrystalAsync(s, 7);

        // dropped and picked up: it joins the pile of its own strength only
        await s.Bot.SendAsync(new ItemDrop { Window = pile.Window, Position = (ushort)pile.Position, Count = 2 }, ct);
        var ground = await s.Bot.WaitForAsync<GroundItemAdd>(g => g.ItemId == TestServer.Crystal, Wait, ct);
        await s.Bot.SendAsync(new ItemPickup { Vid = ground.Vid }, ct);
        await s.Bot.WaitForAsync<GroundItemRemove>(g => g.Vid == ground.Vid, Wait, ct);
        await s.Bot.SyncAsync(ct);
        (await s.Server.ReadAsync(() => Crystals(s.Player))).Select(i => ((int)i.Count, i.Sockets[1])).Should().Equal((3, 5), (1, 7));

        // dragged onto another strength: nothing
        await MoveAsync(s, other, (ushort)pile.Position, 1, ct);
        (await s.Server.ReadAsync(() => Crystals(s.Player))).Should().HaveCount(2);

        // split, then dragged back
        await MoveAsync(s, pile, 40, 1, ct);
        (await s.Server.ReadAsync(() => Crystals(s.Player))).Select(i => ((int)i.Count, i.Sockets[1])).Should().Equal((2, 5), (1, 7), (1, 5));
        await MoveAsync(s, (await s.Server.ReadAsync(() => Crystals(s.Player)))[2], (ushort)pile.Position, 1, ct);
        (await s.Server.ReadAsync(() => Crystals(s.Player))).Select(i => ((int)i.Count, i.Sockets[1])).Should().Equal((3, 5), (1, 7));

        await RelogAsync(s, ct);
        (await s.Server.ReadAsync(() => Crystals(s.Player))).Select(i => ((int)i.Count, i.Sockets[0], i.Sockets[1], i.Sockets[2]))
            .Should().Equal((3, (int)EApplyType.ENERGY, 5, 7200), (1, (int)EApplyType.ENERGY, 7, 7200));
    }

    private static async Task MoveAsync(Scene s, ItemInstance item, ushort to, byte count, CancellationToken ct)
    {
        await s.Bot.SendAsync(new ItemMove
        {
            FromWindow = WindowType.INVENTORY, FromPosition = (ushort)item.Position, ToWindow = WindowType.INVENTORY, ToPosition = to, Count = count,
        }, ct);
        await s.Bot.SyncAsync(ct);
    }

    [Fact]
    public async Task APile_KeepsItsFieldsInTheStorageAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var s = await StartAsync(ct);
        s.Server.Services.GetRequiredService<GameEventManager>().RegisterNpcClickEvent("E2E storage", TestServer.WildDog, (p, vid) =>
        {
            if (p is PlayerEntity player && player.Map?.GetEntity(vid) is { } npc) player.Storage.Open(player, npc);
            return Task.CompletedTask;
        });
        var pile = await GiveCrystalAsync(s, 5, count: 3);
        var keeper = s.Server.SpawnMonster(TestServer.WildDog, s.Player.PositionX + 100, s.Player.PositionY);
        await s.Bot.WaitForAsync<SpawnCharacter>(x => x.Vid == keeper.Vid, Wait, ct);
        await s.Bot.SendAsync(new ClickNpc { Vid = keeper.Vid }, ct);
        await s.Bot.WaitForAsync<ChatOutcoming>(m => m.Message == "ShowMeSafeboxPassword", Wait, ct);
        await s.Bot.ChatAsync("/safebox_password 000000", ct);
        await s.Bot.WaitForAsync<SafeboxSize>(x => x.WindowSize == 9, Wait, ct);

        await s.Bot.SendAsync(new SafeboxCheckin { StoragePosition = 5, Window = WindowType.INVENTORY, Position = (ushort)pile.Position }, ct);
        var stored = await s.Bot.WaitForAsync<SafeboxSetItem>(i => i.Position == 5 && i.ItemId == TestServer.Crystal, Wait, ct);
        await s.Bot.SendAsync(new SafeboxCheckout { StoragePosition = 5, Window = WindowType.INVENTORY, Position = 7 }, ct);
        await s.Bot.WaitForAsync<SafeboxDelItem>(d => d.Position == 5, Wait, ct);
        await s.Bot.SyncAsync(ct);

        stored.Sockets.Should().Equal((int)EApplyType.ENERGY, 5, 7200);
        (await s.Server.ReadAsync(() => Crystals(s.Player))).Should().ContainSingle().Which.Sockets.Should().Equal((int)EApplyType.ENERGY, 5, 7200);
        (await s.Server.ReadAsync(() => Count(s.Player, TestServer.Crystal))).Should().Be(3);
    }

    [Fact]
    public async Task APile_KeepsItsFieldsInATradeAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var s = await StartAsync(ct);
        var (b, _) = await s.Server.EnterGameAsync("buyer", "Buyer", ct);
        await using var _b = b;
        var other = (PlayerEntity)s.Server.Player("Buyer");
        await s.Server.GiveItemAsync(other, TestServer.Crystal, i => (i.Count, i.Sockets) = (2, [(int)EApplyType.ENERGY, 5, 7200]));
        var pile = await GiveCrystalAsync(s, 5, count: 3);
        await s.Bot.WaitForAsync<SpawnCharacter>(x => x.Vid == other.Vid, Wait, ct);
        await b.WaitForAsync<SpawnCharacter>(x => x.Vid == s.Player.Vid, Wait, ct);

        await s.Bot.SendAsync(new ExchangeRequest { Action = ExchangeAction.Start, Arg1 = other.Vid }, ct);
        await s.Bot.WaitForAsync<ExchangeReply>(r => r.Event == ExchangeEvent.Start, Wait, ct);
        await b.WaitForAsync<ExchangeReply>(r => r.Event == ExchangeEvent.Start, Wait, ct);
        await s.Bot.SendAsync(new ExchangeRequest { Action = ExchangeAction.ItemAdd, Slot = 0, Window = pile.Window, Cell = (ushort)pile.Position }, ct);
        await b.WaitForAsync<ExchangeReply>(r => r.Event == ExchangeEvent.ItemAdd && r.IsMe == 0, Wait, ct);
        await s.Bot.SendAsync(new ExchangeRequest { Action = ExchangeAction.Accept }, ct);
        await b.WaitForAsync<ExchangeReply>(r => r.Event == ExchangeEvent.Accept && r.Arg1 == 1, Wait, ct);
        await b.SendAsync(new ExchangeRequest { Action = ExchangeAction.Accept }, ct);
        await b.WaitForAsync<ExchangeReply>(r => r.Event == ExchangeEvent.End, Wait, ct);
        await b.SyncAsync(ct);

        (await s.Server.ReadAsync(() => Count(s.Player, TestServer.Crystal))).Should().Be(0);
        (await s.Server.ReadAsync(() => Count(other, TestServer.Crystal))).Should().Be(5);
        (await s.Server.ReadAsync(() => Crystals(other))).Should().AllSatisfy(i => i.Sockets.Should().Equal((int)EApplyType.ENERGY, 5, 7200));
    }

    [Fact]
    public async Task SortingTheBag_JoinsEqualCrystalsOnlyAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var s = await StartAsync(ct);
        await GiveCrystalAsync(s, 5);
        await GiveCrystalAsync(s, 7);
        await s.Server.OnTheTickAsync(() => Crystals(s.Player).Should().HaveCount(2));
        var third = await GiveCrystalAsync(s, 10);
        await s.Server.OnTheTickAsync(() => third.Sockets[1] = 5); // two piles of one strength, which only the sort puts together
        Task? sorting = null;
        await s.Server.OnTheTickAsync(() => sorting = s.Player.SortBagAsync());
        await sorting!;

        (await s.Server.ReadAsync(() => Crystals(s.Player))).Select(i => ((int)i.Count, i.Sockets[1])).Should().BeEquivalentTo([(2, 5), (1, 7)]);
    }
}
