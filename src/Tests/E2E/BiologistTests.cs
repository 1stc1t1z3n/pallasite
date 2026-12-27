using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API;
using Pallasite.API.Core.Models;

using Pallasite.API.Game.Types.Items;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Quest;
using Pallasite.API.Game.Types.Entities;
using Pallasite.Game.Persistence;
using Pallasite.Game.Quest.Scripts;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

#pragma warning disable CA2000 // the server is the scene's: the test disposes it
namespace E2E;

/// <summary>
/// The Biologist (docs/design/biologist.md): the whole script of its guide (docs/docs/Guides/biologist.md) with short numbers, a fixed clock and a fixed roll. One piece at
/// a time, the wait on the server's clock, the stone, the box and the lasting bonus, in the quest's state alone; and every state that was saved before it was a script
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

    private static string Script()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "content", "quests"))) dir = dir.Parent;
        var script = File.ReadAllText(Path.Combine(dir!.FullName, "docs", "docs", "Guides", "biologist.md")).ReplaceLineEndings("\n").Split("```quest\n")[1].Split("```")[0];
        foreach (var (from, to) in ((string, string)[])[("sample_30 = 30001", $"sample_30 = {TestServer.BioPiece1}"), ("soul_30 = 30002", $"soul_30 = {TestServer.BioStone1}"), ("box_30 = 30003", $"box_30 = {TestServer.BioBox1}"),
            ("sample_40 = 30011", $"sample_40 = {TestServer.BioPiece2}"), ("soul_40 = 30012", $"soul_40 = {TestServer.BioStone2}"), ("elixir = 50910", $"elixir = {TestServer.BioElixir}"),
            ("dog = 101", $"dog = {TestServer.WildDog}"), ("wolf = 102", $"wolf = {TestServer.WildDog}"), ("hand 3 sample_30", "hand 2 sample_30"), ("hand 5 sample_40", "hand 1 sample_40"), (" 5% ", " 100% "), (" 1% ", " 100% "),
            ("    level 30 ", "    level 1 "), ("level < 40", "level < 5"), ("bonus life 100\n", "bonus move_speed 10\n"), ("bonus life 500", "bonus life 1000"), ("bonus defence 50", "bonus defence 120")])
        {
            script.Should().Contain(from);
            script = script.Replace(from, to, StringComparison.Ordinal);
        }

        return script;
    }

    private sealed record Scene(TestServer Server, HeadlessClient Bot, PlayerEntity Player, MonsterEntity Npc, ScriptQuest Quest, int Roll, Clock Clock);

    private static async Task<Scene> StartAsync(int roll, CancellationToken ct, bool open = true)
    {
        var clock = new Clock();
        var server = new TestServer
        {
            Npcs = [NpcRace],
            ReplaceServices = s => s.AddSingleton<TimeProvider>(clock),
            QuestTexts = new Dictionary<string, string> { ["biologist.quest"] = Script() },
            GameSettings = o =>
            {
                o.Quests.RefuseBadTexts = true;
                foreach (var (name, most) in ((string, int)[])[("move_speed", 10), ("life", 1000), ("defence", 120)]) o.Quests.Limits.LastingBonuses[name] = most;
            },
        };
        await server.InitializeAsync();
        var s = await EnterAsync(new Scene(server, null!, null!, null!, null!, roll, clock), ct);
        await server.OnTheTickAsync(() =>
        {
            s.Player.SetPoint(EPoint.LEVEL, 10);
            if (open) s.Quest.State.SetName("level_30");
        });
        return s;
    }

    private static async Task<Scene> EnterAsync(Scene s, CancellationToken ct)
    {
        var (bot, _) = await s.Server.EnterGameAsync("bio", "Bio", ct);
        var player = (PlayerEntity)s.Server.Player("Bio");
        await s.Server.OnTheTickAsync(() => player.RollInclusive = (min, max) => max == 100 ? Math.Clamp(s.Roll, min, max) : min);
        return s with { Bot = bot, Player = player, Npc = await SpawnNpcAsync(s.Server, bot, player, ct), Quest = (ScriptQuest)player.QuestOf("biologist") };
    }

    private static async Task<MonsterEntity> SpawnNpcAsync(TestServer server, HeadlessClient bot, PlayerEntity player, CancellationToken ct)
    {
        var npc = server.SpawnGuard(TestServer.WildDog, player.PositionX + 100, player.PositionY, NpcRace);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == npc.Vid, Wait, ct);
        return npc;
    }

    /// <summary>He says it in the window of a talk, on one of its pages</summary>
    private static async Task<Pallasite.HeadlessClient.QuestPage> SaysAsync(Scene s, string text, CancellationToken ct)
    {
        while (true)
        {
            var page = await s.Bot.ReadQuestAsync(Wait, ct);
            if (page.Text.ReplaceLineEndings(" ").Contains(text, StringComparison.Ordinal)) return page;
        }
    }

    /// <summary>The line that counts down is looked at each second, and the panel is built again only when it says something else</summary>
    [Fact]
    public async Task TheNote_BuildsThePanelAgain_OnlyWhenItSaysSomethingElseAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var s = await StartAsync(1, ct);
        await using var server = s.Server;
        await using var bot = s.Bot;
        List<bool> built = [];
        await server.OnTheTickAsync(() =>
        {
            s.Player.QuestStepsAsked = true;
            s.Quest.State.SetFlag("ready_at", s.Quest.Now + 90 * 60 - 1); // the panel says 2 h, and the minutes in the last hour
            foreach (var wait in (int[])[0, 1, 1, 30 * 60, 1, 60, 60 * 60])
            {
                s.Clock.Ahead += TimeSpan.FromSeconds(wait);
                s.Player.QuestStepsDirty = false;
                s.Quest.TickArrow();
                built.Add(s.Player.QuestStepsDirty);
            }
        });
        built.Should().Equal(true, false, false, true, false, true, true);
    }

    private static Task QuietAsync(Scene s, CancellationToken ct) => TestServer.WaitUntilAsync(() => Task.FromResult(!s.Player.RewardPending && s.Player.CurrentQuest is null), "the talk before is over", ct);

    private static async Task GiveAsync(Scene s, uint item, CancellationToken ct, int count = 1)
    {
        await QuietAsync(s, ct);
        await DragAsync(s, await s.Server.GiveItemAsync(s.Player, item, i => i.Count = (byte)count), ct);
    }

    private static Task DragAsync(Scene s, ItemInstance item, CancellationToken ct) => s.Bot.SendAsync(new ItemGive { TargetVid = s.Npc.Vid, Window = item.Window, Position = (ushort)item.Position, Count = 1 }, ct);

    private static async Task DragAgainAsync(Scene s, uint item, CancellationToken ct)
    {
        await QuietAsync(s, ct);
        await DragAsync(s, await s.Server.ReadAsync(() => s.Player.Inventory.Items.First(i => i.ItemId == item)), ct);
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
        var speed = await s.Server.ReadAsync(() => s.Player.GetBonus(EApplyType.MOV_SPEED));

        await GiveAsync(s, TestServer.BioPiece1, ct);
        await SaysAsync(s, "Aceite! Peças aceites: 1 de 2. Volta daqui a 24 h.", ct);
        (await s.Server.ReadAsync(() => (s.Quest.State.GetFlag("got_30"), Held(s, TestServer.BioPiece1)))).Should().Be((1, 0));

        await GiveAsync(s, TestServer.BioPiece1, ct);
        await SaysAsync(s, "Volta daqui a 24 h.", ct);
        (await s.Server.ReadAsync(() => Held(s, TestServer.BioPiece1))).Should().Be(1, "too early: the piece is not taken");

        s.Clock.Ahead = TimeSpan.FromHours(24);
        await DragAgainAsync(s, TestServer.BioPiece1, ct);
        await SaysAsync(s, "Tenho todas as peças.", ct);
        await TestServer.WaitUntilAsync(() => Task.FromResult(s.Quest.State.Name == "level_30_stone"), "the stone is next", ct);
        await _.OnTheTickAsync(() => s.Quest.State.GetFlag("ready_at").Should().Be(0, "no wait for the stone"));

        await GiveAsync(s, TestServer.BioStone1, ct);
        await SaysAsync(s, "O bónus do nível 30 é teu para sempre", ct);
        (await s.Server.ReadAsync(() => Held(s, TestServer.BioBox1))).Should().Be(1);
        await _.OnTheTickAsync(() => (s.Quest.State.Name, s.Quest.State.GetFlag("got_40")).Should().Be(("level_40", 0), "he has the level for the next one"));
        (await s.Server.ReadAsync(() => s.Player.GetBonus(EApplyType.MOV_SPEED))).Should().Be(speed + 10);
    }

    [Fact]
    public async Task ASpoiledPiece_IsLost_TheCountStays_AndTheWaitStartsAllTheSameAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var s = await StartAsync(roll: 100, ct);
        await using var _ = s.Server;
        await using var __ = s.Bot;

        await GiveAsync(s, TestServer.BioPiece1, ct);
        await SaysAsync(s, "estragada e perdeu-se. Peças aceites: 0 de 2.", ct);

        (await s.Server.ReadAsync(() => (Held(s, TestServer.BioPiece1), s.Quest.State.GetFlag("got_30")))).Should().Be((0, 0));
        await _.OnTheTickAsync(() => s.Quest.State.GetFlag("ready_at").Should().BeGreaterThan(0));
    }

    [Fact]
    public async Task TheElixir_RaisesTheChanceOfTheNextPiece_OnceAndOnlyWhenAPieceCanBeHandedInAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var s = await StartAsync(roll: 80, ct); // above 60 %, within 90 %
        await using var _ = s.Server;
        await using var __ = s.Bot;

        await GiveAsync(s, TestServer.BioPiece1, ct);
        await SaysAsync(s, "estragada e perdeu-se. Peças aceites: 0 de 2.", ct); // no elixir: 80 is a refusal
        await GiveAsync(s, TestServer.BioElixir, ct);
        await SaysAsync(s, "O elixir só serve quando já podes entregar uma peça. Volta daqui a 24 h.", ct);
        (await s.Server.ReadAsync(() => Held(s, TestServer.BioElixir))).Should().Be(1, "not yet: the elixir is not taken");

        s.Clock.Ahead = TimeSpan.FromHours(24);
        await DragAgainAsync(s, TestServer.BioElixir, ct);
        await SaysAsync(s, "Bebeste o elixir", ct);
        await _.OnTheTickAsync(() => s.Quest.State.GetFlag("helped").Should().Be(1));
        await GiveAsync(s, TestServer.BioElixir, ct);
        await SaysAsync(s, "Já tens um elixir ativo.", ct);

        await GiveAsync(s, TestServer.BioPiece1, ct);
        await SaysAsync(s, "Aceite! Peças aceites: 1 de 2. Volta daqui a 24 h.", ct); // with it: 80 is accepted
        await _.OnTheTickAsync(() => s.Quest.State.GetFlag("helped").Should().Be(0, "one piece, one elixir"));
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

        await DragAsync(s, first, ct);
        await DragAsync(s, second, ct);
        await SaysAsync(s, "Aceite! Peças aceites: 1 de 2. Volta daqui a 24 h.", ct);
        await s.Bot.SyncAsync(ct);

        (await s.Server.ReadAsync(() => (s.Quest.State.GetFlag("got_30"), Held(s, TestServer.BioPiece1)))).Should().Be((1, 1), "one was taken, the other is still his");
        await _.OnTheTickAsync(() => s.Quest.State.GetFlag("ready_at").Should().BeGreaterThan(0));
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
        return await EnterAsync(s, ct);
    }

    [Fact]
    public async Task ARelogInTheMiddleOfTheWait_KeepsTheCountAndTheWait_AndTheWaitEndsOnTheClockAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var s = await StartAsync(roll: 1, ct);
        await using var _ = s.Server;
        await GiveAsync(s, TestServer.BioPiece1, ct);
        await SaysAsync(s, "Aceite! Peças aceites: 1 de 2. Volta daqui a 24 h.", ct);
        var wait = await _.ReadAsync(() => s.Quest.State.GetFlag("ready_at"));

        s = await RelogAsync(s, ct);
        await using var __ = s.Bot;
        await _.OnTheTickAsync(() => (s.Quest.State.Name, s.Quest.State.GetFlag("got_30"), s.Quest.State.GetFlag("ready_at")).Should().Be(("level_30", 1, wait)));
        await GiveAsync(s, TestServer.BioPiece1, ct);
        await SaysAsync(s, "Volta daqui a 24 h.", ct);

        // the time goes on while he is away: the wait is the server's clock, not his own
        s.Clock.Ahead = TimeSpan.FromHours(25);
        await DragAgainAsync(s, TestServer.BioPiece1, ct);
        await SaysAsync(s, "Tenho todas as peças.", ct);
    }

    [Fact]
    public async Task TheLastingBonus_IsThereAfterARelog_AndAfterAnEquipmentChangeAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var s = await StartAsync(roll: 1, ct, open: false);
        await using var _ = s.Server;
        var before = await s.Server.ReadAsync(() => s.Player.GetBonus(EApplyType.MOV_SPEED));
        await s.Server.OnTheTickAsync(() =>
        {
            s.Quest.State.SetName("before_40");
            s.Quest.State.SetFlag("paid_stone_30", 1); // the first level is done
            s.Player.RefreshLastingBonuses();
        });
        (await s.Server.ReadAsync(() => s.Player.GetBonus(EApplyType.MOV_SPEED))).Should().Be(before + 10);

        s = await RelogAsync(s, ct);
        await using var __ = s.Bot;
        // read on the tick: the sums are cleared and added again there
        (await s.Server.ReadAsync(() => s.Player.GetBonus(EApplyType.MOV_SPEED))).Should().Be(before + 10, "worked out from the saved payment at the login");

        var armour = await s.Server.GiveItemAsync(s.Player, TestServer.Armour);
        await s.Bot.SendAsync(new ItemUse { Window = armour.Window, Position = (ushort)armour.Position }, ct);
        await TestServer.WaitUntilAsync(() => Task.FromResult(s.Player.Inventory.EquipmentWindow.Body is not null), "the armour is worn", ct);
        (await s.Server.ReadAsync(() => s.Player.GetBonus(EApplyType.MOV_SPEED))).Should().Be(before + 10, "a change of the equipment keeps it");
        await s.Bot.SendAsync(new ItemUse { Window = armour.Window, Position = (ushort)armour.Position }, ct);
        await TestServer.WaitUntilAsync(() => Task.FromResult(s.Player.Inventory.EquipmentWindow.Body is null), "the armour is off", ct);
        (await s.Server.ReadAsync(() => s.Player.GetBonus(EApplyType.MOV_SPEED))).Should().Be(before + 10);
    }

    [Fact]
    public async Task AStepWithChoices_AsksWhichBonus_AndKeepsTheOptionPickedAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var s = await StartAsync(roll: 1, ct, open: false);
        await using var _ = s.Server;
        await using var __ = s.Bot;
        var defence = await s.Server.ReadAsync(() => s.Player.GetBonus(EApplyType.DEF_GRADE_BONUS));
        await s.Server.OnTheTickAsync(() => s.Quest.State.SetName("level_40_stone"));

        await GiveAsync(s, TestServer.BioStone2, ct);
        var page = await SaysAsync(s, "Escolhe o bónus permanente.", ct);
        page.Choices.Should().Equal("Mais 500 de vida", "Mais 50 de defesa", "Agora não");
        await s.Bot.AnswerQuestAsync(1, ct);
        await SaysAsync(s, "O bónus é teu para sempre.", ct);

        await _.OnTheTickAsync(() => (s.Quest.State.Name, s.Quest.State.GetFlag("paid_life_40"), s.Quest.State.GetFlag("paid_defence_40")).Should().Be(("done", 0, 1)));
        (await s.Server.ReadAsync(() => s.Player.GetBonus(EApplyType.DEF_GRADE_BONUS))).Should().Be(defence + 120);
        (await s.Server.ReadAsync(() => Held(s, TestServer.BioStone2))).Should().Be(0);
    }

    [Fact]
    public async Task APieceBelowTheLevelOfTheStep_IsNotTaken_AndTheTalkAcceptsTheFirstStepAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var s = await StartAsync(roll: 1, ct, open: false);
        await using var _ = s.Server;
        await using var __ = s.Bot;

        // before he accepted, a piece is a talk: the offer, and nothing is taken
        await GiveAsync(s, TestServer.BioPiece1, ct);
        var page = await SaysAsync(s, "Traz-me 2 x", ct);
        page.Text.Should().Contain(PieceName(TestServer.BioPiece1));
        await s.Bot.AnswerQuestAsync(1, ct);
        await SaysAsync(s, "", ct);
        (await s.Server.ReadAsync(() => Held(s, TestServer.BioPiece1))).Should().Be(1, "he asked for nothing yet");
        s.Quest.State.Name.Should().BeEmpty();

        await QuietAsync(s, ct);
        await s.Bot.SendAsync(new ClickNpc { Vid = s.Npc.Vid }, ct);
        await SaysAsync(s, "Traz-me 2 x", ct);
        await s.Bot.AnswerQuestAsync(0, ct);
        await TestServer.WaitUntilAsync(() => Task.FromResult(s.Quest.State.Name == "level_30"), "he accepts", ct);

        // below the next level he hears so, and nothing is asked of him
        await s.Server.OnTheTickAsync(() =>
        {
            s.Player.SetPoint(EPoint.LEVEL, 3);
            s.Quest.State.SetName("before_40");
        });
        await GiveAsync(s, TestServer.BioPiece2, ct);
        await SaysAsync(s, "Volta quando fores nível 40.", ct);
        (s.Quest.State.Name, await s.Server.ReadAsync(() => Held(s, TestServer.BioPiece2))).Should().Be(("before_40", 1));
    }

    /// <summary>Kills a dog (the monster of the step's drops) and says which of the four items fell</summary>
    private static async Task<HashSet<uint>> FellAsync(Scene s, CancellationToken ct)
    {
        var dog = s.Server.SpawnMonster(TestServer.WildDog, s.Player.PositionX, s.Player.PositionY + 80);
        await s.Bot.WaitForAsync<SpawnCharacter>(c => c.Vid == dog.Vid, Wait, ct);
        await s.Server.OnTheTickAsync(() =>
        {
            dog.Health = 1;
            s.Player.Health = s.Player.GetPoint(Pallasite.API.Game.Types.Entities.EPoint.MAX_HP);
        });
        await TestServer.KillAsync(s.Bot, s.Player, dog, ct, (int)dog.Proto.Hp - 1);
        await Task.Delay(300, ct); // the drop goes out in the tick of the death
        return [.. new[] { TestServer.BioPiece1, TestServer.BioStone1, TestServer.BioPiece2, TestServer.BioStone2 }.Where(i => s.Bot.TryTake<GroundItemAdd>(g => g.ItemId == i, out _))];
    }

    [Fact]
    public async Task TheDrops_FollowThePartOfTheStep_TheLevel_AndTheEndAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var s = await StartAsync(roll: 1, ct);
        await using var _ = s.Server;
        await using var __ = s.Bot;

        (await FellAsync(s, ct)).Should().BeEquivalentTo([TestServer.BioPiece1], "the pieces first: the piece falls and the stone does not");

        await s.Server.OnTheTickAsync(() => s.Quest.State.SetName("level_30_stone"));
        (await FellAsync(s, ct)).Should().BeEquivalentTo([TestServer.BioStone1], "then the stone falls and the piece does not");

        await s.Server.OnTheTickAsync(() =>
        {
            s.Quest.State.SetName("before_40");
            s.Player.SetPoint(EPoint.LEVEL, 3);
        });
        (await FellAsync(s, ct)).Should().BeEmpty("nothing below the level of the step");

        await s.Server.OnTheTickAsync(() => s.Player.SetPoint(EPoint.LEVEL, 10));
        await QuietAsync(s, ct);
        await s.Server.OnTheTickAsync(() => s.Player.PlaceAt(s.Npc.PositionX - 100, s.Npc.PositionY, notify: false)); // back from the hunt
        await s.Bot.SendAsync(new ClickNpc { Vid = s.Npc.Vid }, ct);
        await TestServer.WaitUntilAsync(() => Task.FromResult(s.Quest.State.Name == "level_40"), "he goes on with the next level", ct);
        await Task.Delay(300, ct);
        foreach (var old in (uint[])[TestServer.BioPiece1, TestServer.BioStone1]) while (s.Bot.TryTake<GroundItemAdd>(g => g.ItemId == old, out var _)) { } // what lies there from before, seen again on the way back
        (await FellAsync(s, ct)).Should().BeEquivalentTo([TestServer.BioPiece2], "at the level it falls");

        await s.Server.OnTheTickAsync(() => s.Quest.State.SetName("done"));
        (await FellAsync(s, ct)).Should().BeEmpty("nothing after the end");
    }

    [Fact]
    public async Task TheQuestPanel_ShowsTheAskTheCount_AndTheHoursOfTheWaitAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var s = await StartAsync(roll: 1, ct);
        await using var _ = s.Server;
        await using var __ = s.Bot;
        await s.Bot.SendAsync(new QuestStepsAsk(), ct);
        var first = await s.Bot.WaitForAsync<QuestSteps>(null, Wait, ct);
        first.Steps.Select(x => (x.Kind, x.Done, x.Total)).Should().Equal((QuestSteps.Item, (ushort)0, (ushort)2));
        first.Steps[0].Text.Should().Contain(PieceName(TestServer.BioPiece1));

        await GiveAsync(s, TestServer.BioPiece1, ct);
        var changed = await s.Bot.WaitForAsync<QuestSteps>(q => q.Steps.Length == 2, Wait, ct);
        changed.Steps[0].Done.Should().Be(1);
        changed.Steps[1].Text.Should().Contain("24");
        changed.Steps[1].Text.Should().NotContain("/", "no command is named");

        // the panel is no clock: whole hours, and the line goes when the wait is over
        s.Clock.Ahead = TimeSpan.FromMinutes(90);
        (await s.Bot.WaitForAsync<QuestSteps>(q => q.Steps.Length == 2 && q.Steps[1].Text != changed.Steps[1].Text, Wait, ct)).Steps[1].Text.Should().Be("Voltar daqui a 23 h");
        s.Clock.Ahead = TimeSpan.FromHours(24);
        await s.Bot.WaitForAsync<QuestSteps>(q => q.Steps.Length == 1, Wait, ct);
    }

    [Fact]
    public async Task ALifeThatWasFull_WithALastingMaxHpBonus_IsFullAfterARelogAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var s = await StartAsync(roll: 1, ct, open: false);
        await using var _ = s.Server;
        await s.Server.OnTheTickAsync(() =>
        {
            s.Quest.State.SetName("done");
            s.Quest.State.SetFlag("paid_life_40", 1); // 1000 more life
            s.Player.RefreshLastingBonuses();
            s.Player.Health = s.Player.GetPoint(EPoint.MAX_HP);
        });
        var full = await s.Server.ReadAsync(() => s.Player.GetPoint(EPoint.MAX_HP));
        full.Should().BeGreaterThan(1000);

        s = await RelogAsync(s, ct);
        await using var __ = s.Bot;

        var (most, health) = await s.Server.ReadAsync(() => (s.Player.GetPoint(EPoint.MAX_HP), s.Player.Health));
        most.Should().Be(full);
        health.Should().Be(full, "the life was not clamped to the maximum before the quests were loaded");
    }

    /// <summary>What was saved before it was a script is read as it is: each player goes on where he was, and nobody loses a bonus</summary>
    [Fact]
    public async Task EverySavedState_OfTheBiologistBeforeItWasAScript_PlaysOnAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var s = await StartAsync(roll: 1, ct, open: false);
        await using var _ = s.Server;
        var now = s.Quest.Now;
        var none = await s.Server.ReadAsync(() => (Speed: s.Player.GetBonus(EApplyType.MOV_SPEED), Life: s.Player.GetBonus(EApplyType.MAX_HP), Defence: s.Player.GetBonus(EApplyType.DEF_GRADE_BONUS)));

        async Task SavedAsync(string state, string expected, (int Speed, int Life, int Defence) more, params (string, int)[] flags)
        {
            await s.Server.OnTheTickAsync(() =>
            {
                foreach (var flag in s.Quest.State.Flags.Keys.ToArray()) s.Quest.State.SetFlag(flag, 0);
                foreach (var (flag, value) in flags) s.Quest.State.SetFlag(flag, value);
                s.Quest.State.SetName(state);
            });
            s = await RelogAsync(s, ct);
            var why = $"'{state}' with {string.Join(", ", flags)}";
            s.Quest.State.Name.Should().Be(expected, why);
            (await s.Server.ReadAsync(() => (s.Player.GetBonus(EApplyType.MOV_SPEED) - none.Speed, s.Player.GetBonus(EApplyType.MAX_HP) - none.Life, s.Player.GetBonus(EApplyType.DEF_GRADE_BONUS) - none.Defence))).Should().Be(more, why);
            foreach (var old in (string[])["step", "part", "got", "wait", "boost", "c2"]) s.Quest.State.HasFlag(old).Should().BeFalse($"{old} is read once: {why}");
        }

        await SavedAsync("", "", default);

        // the first level: nothing in yet, one piece in with its wait, an elixir drunk, the stone
        await SavedAsync("open", "level_30", default, ("step", 1));
        await SavedAsync("open", "level_30", default, ("step", 1), ("got", 1), ("wait", now + 5 * 3600));
        await _.OnTheTickAsync(() => (s.Quest.State.GetFlag("got_30"), s.Quest.State.GetFlag("ready_at")).Should().Be((1, now + 5 * 3600)));
        await GiveAsync(s, TestServer.BioPiece1, ct);
        await SaysAsync(s, "Volta daqui a 5 h.", ct);
        await SavedAsync("open", "level_30", default, ("step", 1), ("got", 1), ("wait", now - 60), ("boost", 1));
        await _.OnTheTickAsync(() => s.Quest.State.GetFlag("helped").Should().Be(1));
        await DragAgainAsync(s, TestServer.BioPiece1, ct);
        await SaysAsync(s, "Tenho todas as peças.", ct);
        await SavedAsync("open", "level_30_stone", default, ("step", 1), ("got", 2), ("part", 1));
        await GiveAsync(s, TestServer.BioStone1, ct);
        await SaysAsync(s, "O bónus do nível 30 é teu para sempre", ct);
        (await s.Server.ReadAsync(() => s.Player.GetBonus(EApplyType.MOV_SPEED))).Should().Be(none.Speed + 10);

        // the second level: the first one's bonus is his in all of them
        await SavedAsync("open", "before_40", (10, 0, 0), ("step", 2));
        await SavedAsync("open", "level_40", (10, 0, 0), ("step", 2), ("wait", now + 3600));
        await SavedAsync("open", "level_40", (10, 0, 0), ("step", 2), ("got", 0), ("boost", 1), ("wait", now - 5));
        await SavedAsync("open", "level_40_stone", (10, 0, 0), ("step", 2), ("part", 1), ("got", 1));

        // the end, with each choice, and with none (a level that had no choice when he did it)
        await SavedAsync("done", "done", (10, 1000, 0), ("step", 3), ("c2", 1));
        await SavedAsync("done", "done", (10, 0, 120), ("step", 3), ("c2", 2));
        await SavedAsync("done", "done", (10, 0, 0), ("step", 3));

        // and at the login after that, from what the script saved itself
        s = await RelogAsync(s, ct);
        (await s.Server.ReadAsync(() => s.Player.GetBonus(EApplyType.MOV_SPEED))).Should().Be(none.Speed + 10);
        await s.Bot.DisposeAsync();
    }
}
