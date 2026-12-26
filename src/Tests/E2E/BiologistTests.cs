using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Packets;
using Pallasite.Game;
using Pallasite.Game.Biologist;
using Pallasite.Game.Persistence;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

#pragma warning disable CA2000 // the server is the scene's: the test disposes it
namespace E2E;

/// <summary>
/// The Biologist (docs/design/biologist.md) with a file of our own, a fixed clock and a fixed roll: one piece at a time, the wait on the server's clock, the
/// stone, the box and the lasting bonus, in the quest's state alone (no table of its own).
/// </summary>
public sealed class BiologistTests
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(15);
    private const uint NpcRace = 20084;

    private sealed class Clock : TimeProvider
    {
        public TimeSpan Ahead { get; set; }
        public override DateTimeOffset GetUtcNow() => new DateTimeOffset(2030, 3, 1, 12, 0, 0, TimeSpan.Zero) + Ahead;
    }

    private static string File() => $$"""
        { "npc": {{NpcRace}}, "elixir": {{TestServer.BioElixir}},
          "steps": [
            { "level": 1, "piece": {{TestServer.BioPiece1}}, "count": 2, "stone": {{TestServer.BioStone1}}, "box": {{TestServer.BioBox1}}, "bonus": [ { "apply": "MOV_SPEED", "value": 10 } ] },
            { "level": 5, "piece": {{TestServer.BioPiece2}}, "count": 1, "stone": {{TestServer.BioStone2}},
              "choices": [ { "bonuses": [ { "apply": "MAX_HP", "value": 1000 } ] }, { "label": "Defence", "bonuses": [ { "apply": "DEF_GRADE_BONUS", "value": 120 } ] } ] } ] }
        """;

    private sealed record Scene(TestServer Server, HeadlessClient Bot, PlayerEntity Player, MonsterEntity Npc, Pallasite.Game.Quest.Quest Quest, BiologistService Service, Clock Clock);

    private static async Task<Scene> StartAsync(int roll, CancellationToken ct, bool open = true)
    {
        var clock = new Clock();
        var server = new TestServer { ReplaceServices = s => s.AddSingleton<TimeProvider>(clock) };
        await server.InitializeAsync();
        Assert.True(BiologistFile.TryParse(File(), out var file, out var error), error);
        var service = server.Services.GetRequiredService<BiologistService>();
        service.Set(file);
        service.Roller = (min, _) => Math.Clamp(roll, min, 100);
        var (bot, _) = await server.EnterGameAsync("bio", "Bio", ct);
        var player = (PlayerEntity)server.Player("Bio");
        var npc = await SpawnNpcAsync(server, bot, player, ct);
        await server.OnTheTickAsync(() =>
        {
            player.SetPoint(EPoint.LEVEL, 10);
            if (!open) return;
            var state = player.Quests.Values.OfType<Pallasite.Game.Quest.Quest>().Single(q => q.State.QuestId == "biologist").State;
            state.SetName("open");
            state.SetFlag("step", 1);
        });
        return new Scene(server, bot, player, npc, player.Quests.Values.OfType<Pallasite.Game.Quest.Quest>().Single(q => q.State.QuestId == "biologist"), service, clock);
    }

    private static async Task<MonsterEntity> SpawnNpcAsync(TestServer server, HeadlessClient bot, PlayerEntity player, CancellationToken ct)
    {
        var npc = server.SpawnGuard(TestServer.WildDog, player.PositionX + 100, player.PositionY, NpcRace);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == npc.Vid, Wait, ct);
        return npc;
    }

    private static Task<ChatOutcoming> SaysAsync(HeadlessClient bot, Text text, CancellationToken ct, params object[] args) =>
        bot.WaitForAsync<ChatOutcoming>(m => m.Message == text.Format(Language.Pt, args), Wait, ct);

    private static async Task GiveAsync(Scene s, uint item, CancellationToken ct, int count = 1)
    {
        var instance = await s.Server.GiveItemAsync(s.Player, item, i => i.Count = (byte)count);
        await s.Bot.SendAsync(new ItemGive { TargetVid = s.Npc.Vid, Window = instance.Window, Position = (ushort)instance.Position, Count = 1 }, ct);
    }

    private static int Held(Scene s, uint item) => s.Player.Inventory.Items.Where(i => i.ItemId == item).Sum(i => i.Count);

    private static string PieceName(uint item) => "Bio " + item;

    [Fact]
    public async Task AFullStep_TakesThePieces_WaitsOnTheServersClock_AndGivesTheBoxAndTheBonusWithTheStoneAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var s = await StartAsync(roll: 1, ct);
        await using var _ = s.Server;
        await using var __ = s.Bot;
        var speed = s.Player.GetBonus(EApplyType.MOV_SPEED);

        await GiveAsync(s, TestServer.BioPiece1, ct);
        await SaysAsync(s.Bot, Texts.Biologist.Accepted, ct, 1, 2, 22, 0);
        (s.Quest.State.GetFlag("got"), Held(s, TestServer.BioPiece1)).Should().Be((1, 0));

        await GiveAsync(s, TestServer.BioPiece1, ct);
        await SaysAsync(s.Bot, Texts.Biologist.TooEarly, ct, 22, 0);
        Held(s, TestServer.BioPiece1).Should().Be(1, "too early: the piece is not taken");

        s.Clock.Ahead = TimeSpan.FromHours(22);
        await s.Bot.SendAsync(new ItemGive { TargetVid = s.Npc.Vid, Window = s.Player.Inventory.Items.First(i => i.ItemId == TestServer.BioPiece1).Window, Position = (ushort)s.Player.Inventory.Items.First(i => i.ItemId == TestServer.BioPiece1).Position, Count = 1 }, ct);
        await SaysAsync(s.Bot, Texts.Biologist.AcceptedLast, ct, 2, PieceName(TestServer.BioStone1));
        (s.Quest.State.GetFlag("part"), s.Quest.State.GetFlag("wait")).Should().Be((1, 0), "no wait for the stone");

        await GiveAsync(s, TestServer.BioStone1, ct);
        await SaysAsync(s.Bot, Texts.Biologist.StepDone, ct, 1, "MOV_SPEED +10");
        Held(s, TestServer.BioBox1).Should().Be(1);
        (s.Quest.State.Name, s.Quest.State.GetFlag("step"), s.Quest.State.GetFlag("part"), s.Quest.State.GetFlag("got")).Should().Be(("open", 2, 0, 0));
        s.Player.GetBonus(EApplyType.MOV_SPEED).Should().Be(speed + 10);
    }

    [Fact]
    public async Task ASpoiledPiece_IsLost_TheCountStays_AndTheWaitStartsAllTheSameAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var s = await StartAsync(roll: 100, ct);
        await using var _ = s.Server;
        await using var __ = s.Bot;

        await GiveAsync(s, TestServer.BioPiece1, ct);
        await SaysAsync(s.Bot, Texts.Biologist.Spoiled, ct, 0, 2, 22, 0);

        (Held(s, TestServer.BioPiece1), s.Quest.State.GetFlag("got")).Should().Be((0, 0));
        s.Quest.State.GetFlag("wait").Should().BeGreaterThan(0);
    }

    [Fact]
    public async Task TheElixir_RaisesTheChanceOfTheNextPiece_OnceAndOnlyWhenAPieceCanBeHandedInAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var s = await StartAsync(roll: 80, ct); // above 60 %, within 90 %
        await using var _ = s.Server;
        await using var __ = s.Bot;

        await GiveAsync(s, TestServer.BioPiece1, ct);
        await SaysAsync(s.Bot, Texts.Biologist.Spoiled, ct, 0, 2, 22, 0); // no elixir: 80 is a refusal
        await GiveAsync(s, TestServer.BioElixir, ct);
        await SaysAsync(s.Bot, Texts.Biologist.ElixirNotYet, ct, 22, 0);
        Held(s, TestServer.BioElixir).Should().Be(1, "not yet: the elixir is not taken");

        s.Clock.Ahead = TimeSpan.FromHours(22);
        var elixir = s.Player.Inventory.Items.First(i => i.ItemId == TestServer.BioElixir);
        await s.Bot.SendAsync(new ItemGive { TargetVid = s.Npc.Vid, Window = elixir.Window, Position = (ushort)elixir.Position, Count = 1 }, ct);
        await SaysAsync(s.Bot, Texts.Biologist.ElixirDrunk, ct);
        s.Quest.State.GetFlag("boost").Should().Be(1);
        await GiveAsync(s, TestServer.BioElixir, ct);
        await SaysAsync(s.Bot, Texts.Biologist.ElixirAlready, ct);

        await GiveAsync(s, TestServer.BioPiece1, ct);
        await SaysAsync(s.Bot, Texts.Biologist.Accepted, ct, 1, 2, 22, 0); // with it: 80 is accepted
        s.Quest.State.GetFlag("boost").Should().Be(0, "one piece, one elixir");
    }

    [Fact]
    public async Task TwoPiecesHandedInAtOnce_TakeOneAndOnlyOne_AndTheCountAndTheWaitAreThatOfOneAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var s = await StartAsync(roll: 1, ct);
        await using var _ = s.Server;
        await using var __ = s.Bot;
        var first = await s.Server.GiveItemAsync(s.Player, TestServer.BioPiece1);
        var second = await s.Server.GiveItemAsync(s.Player, TestServer.BioPiece1);
        var give = (ItemInstance i) => new ItemGive { TargetVid = s.Npc.Vid, Window = i.Window, Position = (ushort)i.Position, Count = 1 };

        await s.Bot.SendAsync(give(first), ct);
        await s.Bot.SendAsync(give(second), ct);
        await SaysAsync(s.Bot, Texts.Biologist.Accepted, ct, 1, 2, 22, 0);
        await s.Bot.SyncAsync(ct);

        (s.Quest.State.GetFlag("got"), Held(s, TestServer.BioPiece1)).Should().Be((1, 1), "one was taken, the other is still his");
        s.Quest.State.GetFlag("wait").Should().BeGreaterThan(0);
    }

    /// <summary>He leaves and comes back: a new bot, the same server, the same clock</summary>
    private static async Task<Scene> RelogAsync(Scene s, CancellationToken ct)
    {
        var accountId = s.Player.Player.AccountId;
        await s.Bot.DisposeAsync();
        await TestServer.WaitUntilAsync(async () =>
        {
            var session = await s.Server.Services.GetRequiredService<ICacheManager>().Shared.ExistsAsync($"account:token:{accountId}");
            return s.Server.World.GetPlayer("Bio") is null && session == 0;
        }, "he left and was saved", ct);
        var (bot, _) = await s.Server.EnterGameAsync("bio", "Bio", ct);
        var player = (PlayerEntity)s.Server.Player("Bio");
        var npc = await SpawnNpcAsync(s.Server, bot, player, ct);
        return s with { Bot = bot, Player = player, Npc = npc, Quest = player.Quests.Values.OfType<Pallasite.Game.Quest.Quest>().Single(q => q.State.QuestId == "biologist") };
    }

    [Fact]
    public async Task ARelogInTheMiddleOfTheWait_KeepsTheCountAndTheWait_AndTheWaitEndsOnTheClockAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var s = await StartAsync(roll: 1, ct);
        await using var _ = s.Server;
        await GiveAsync(s, TestServer.BioPiece1, ct);
        await SaysAsync(s.Bot, Texts.Biologist.Accepted, ct, 1, 2, 22, 0);
        var wait = s.Quest.State.GetFlag("wait");

        s = await RelogAsync(s, ct);
        await using var __ = s.Bot;
        (s.Quest.State.Name, s.Quest.State.GetFlag("step"), s.Quest.State.GetFlag("got"), s.Quest.State.GetFlag("wait")).Should().Be(("open", 1, 1, wait));
        await GiveAsync(s, TestServer.BioPiece1, ct);
        await SaysAsync(s.Bot, Texts.Biologist.TooEarly, ct, 22, 0);

        // the time goes on while he is away: the wait is the server's clock, not his own
        s.Clock.Ahead = TimeSpan.FromHours(23);
        var piece = s.Player.Inventory.Items.First(i => i.ItemId == TestServer.BioPiece1);
        await s.Bot.SendAsync(new ItemGive { TargetVid = s.Npc.Vid, Window = piece.Window, Position = (ushort)piece.Position, Count = 1 }, ct);
        await SaysAsync(s.Bot, Texts.Biologist.AcceptedLast, ct, 2, PieceName(TestServer.BioStone1));
    }

    [Fact]
    public async Task TheLastingBonus_IsThereAfterARelog_AndAfterAnEquipmentChangeAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var s = await StartAsync(roll: 1, ct, open: false);
        await using var _ = s.Server;
        var before = s.Player.GetBonus(EApplyType.MOV_SPEED);
        await s.Server.OnTheTickAsync(() =>
        {
            s.Quest.State.SetName("open");
            s.Quest.State.SetFlag("step", 2); // the first step is done
            s.Player.RefreshLastingBonuses();
        });
        s.Player.GetBonus(EApplyType.MOV_SPEED).Should().Be(before + 10);

        s = await RelogAsync(s, ct);
        await using var __ = s.Bot;
        s.Player.GetBonus(EApplyType.MOV_SPEED).Should().Be(before + 10, "worked out from the saved state at the login");

        var armour = await s.Server.GiveItemAsync(s.Player, TestServer.Armour);
        await s.Bot.SendAsync(new ItemUse { Window = armour.Window, Position = (ushort)armour.Position }, ct);
        await TestServer.WaitUntilAsync(() => Task.FromResult(s.Player.Inventory.EquipmentWindow.Body is not null), "the armour is worn", ct);
        s.Player.GetBonus(EApplyType.MOV_SPEED).Should().Be(before + 10, "a change of the equipment keeps it");
        await s.Bot.SendAsync(new ItemUse { Window = armour.Window, Position = (ushort)armour.Position }, ct);
        await TestServer.WaitUntilAsync(() => Task.FromResult(s.Player.Inventory.EquipmentWindow.Body is null), "the armour is off", ct);
        s.Player.GetBonus(EApplyType.MOV_SPEED).Should().Be(before + 10);
    }

    [Fact]
    public async Task AStepWithChoices_AsksWhichBonus_AndKeepsTheOptionPickedAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var s = await StartAsync(roll: 1, ct, open: false);
        await using var _ = s.Server;
        await using var __ = s.Bot;
        var defence = s.Player.GetBonus(EApplyType.DEF_GRADE_BONUS);
        await s.Server.OnTheTickAsync(() =>
        {
            s.Quest.State.SetName("open");
            s.Quest.State.SetFlag("step", 2);
            s.Quest.State.SetFlag("part", 1);
        });

        await GiveAsync(s, TestServer.BioStone2, ct);
        var page = await s.Bot.ReadQuestAsync(Wait, ct);
        page.Choices.Should().HaveCount(3, "two bonuses and not now");
        page.Choices[1].Should().Be("Defence");
        await s.Bot.AnswerQuestAsync(1, ct);
        await SaysAsync(s.Bot, Texts.Biologist.StepDone, ct, 2, "Defence");

        (s.Quest.State.Name, s.Quest.State.GetFlag("c2")).Should().Be(("done", 2));
        s.Player.GetBonus(EApplyType.DEF_GRADE_BONUS).Should().Be(defence + 120);
        Held(s, TestServer.BioStone2).Should().Be(0);
    }

    [Fact]
    public async Task APieceBelowTheLevelOfTheStep_IsNotTaken_AndTheTalkAcceptsTheFirstStepAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var s = await StartAsync(roll: 1, ct, open: false);
        await using var _ = s.Server;
        await using var __ = s.Bot;

        await GiveAsync(s, TestServer.BioPiece1, ct);
        await SaysAsync(s.Bot, Texts.Biologist.NothingAsked, ct);
        Held(s, TestServer.BioPiece1).Should().Be(1, "he asked for nothing yet");

        await s.Bot.SendAsync(new ClickNpc { Vid = s.Npc.Vid }, ct);
        var page = await s.Bot.ReadQuestAsync(Wait, ct);
        page.Text.Should().Contain("Passo 1").And.Contain(PieceName(TestServer.BioPiece1));
        await s.Bot.AnswerQuestAsync(0, ct);
        await TestServer.WaitUntilAsync(() => Task.FromResult(s.Quest.State.Name == "open"), "he accepts", ct);

        s.Quest.State.GetFlag("step").Should().Be(1);
    }
}
