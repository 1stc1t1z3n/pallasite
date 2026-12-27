using System.Text;
using System.Text.Json;
using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Pallasite.API;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Game.Types.Skills;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Party;
using Pallasite.API.Packets.Quest;
using Pallasite.API.Packets.Shop;
using Pallasite.Game;
using Pallasite.Game.World;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>
/// QC-09 and QM-07, end to end: a bot plays the seven quests of the first chain, one after the other, on each of the three first maps, and at every
/// step the client has what it needs: the letter with its title and its counter (GC 81), the step to show (GC 237), and the arrow on the person of the
/// player's own village (GC 125, 123, 124): over the person himself while he is near, on his place while he is not, taken away when the step has no one
/// to go to, and taken away from the place when he comes into view. The quests are the shipped ones, whether each is a class or a file. What the test
/// does by its own means (kills, a skill point, claws, a duel, the stone) is only what the quest counts.
/// </summary>
public sealed class QuestChainTests
{
    /// <summary>The helmet the armor seller of M2 gives a sura (the class or the file of M2 is not what this test knows)</summary>
    private const uint SuraHelmet = 12480;

    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;

    // The people of the villages (the numbers of the realm's NPCs, as the quests name them) and the monsters they ask for
    private const uint Captain = 20355, Guard = 20354, Store = 9003, Armor = 9002, OldWoman = 9006, Smith = 20016;
    private const uint Dog = 101, Wolf = 102, AlphaWolf = 103, BlueWolf = 104, GreyWolf = 106, GreyAlpha = 107, Stone = 8002;

    private static string ContentRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "content", "quests", "sino_01.quest"))) dir = dir.Parent;
        return Path.Combine(dir?.FullName ?? throw new FileNotFoundException("content/quests/sino_01.quest"), "content", "quests");
    }

#pragma warning disable CA1849, VSTHRD103 // a test seed read, before the server starts
    private static TestServer NewServer(string map) => new()
    {
        StartMap = map,
        ExtraExperience = string.Concat(Enumerable.Range(6, 16).Select(n => $"{n * 1000}\n")),
        Npcs = [Captain, Guard, Store, Armor, OldWoman, Smith],
        Copies = [Wolf, 172, AlphaWolf, BlueWolf, GreyWolf, GreyAlpha, Stone],
        // every shipped quest of the first chain as the folder has it: a class has its text file only, a file has its own too
        QuestTexts = Directory.GetFiles(ContentRoot(), "sino_0*")
            .ToDictionary(f => "shipped/" + Path.GetFileName(f), f => File.ReadAllText(f, Encoding.UTF8)),
        GameSettings = o => o.Quests.RefuseBadTexts = true,
    };

    private static string TitleOf(string quest)
    {
        var script = Path.Combine(ContentRoot(), quest + ".quest");
        if (File.Exists(script)) // quest sino_03 "Os Dois Caminhos" | "The Two Paths"
            return File.ReadLines(script, Encoding.UTF8).First(l => l.StartsWith("quest ", StringComparison.Ordinal)).Split('"')[1];
        using var texts = JsonDocument.Parse(File.ReadAllText(Path.Combine(ContentRoot(), quest + ".json"), Encoding.UTF8));
        return texts.RootElement.GetProperty("title").GetProperty("pt").GetString()!;
    }
#pragma warning restore CA1849, VSTHRD103

    [Theory]
    [InlineData("metin2_map_a1", "a leste")]
    [InlineData("metin2_map_b1", "a nordeste")]
    [InlineData("metin2_map_c1", "a nordeste")]
    public async Task TheSevenQuests_ShowTheLetterTheStepAndTheArrowAtEveryStep_OnEachFirstMapAsync(string map, string wherePhrase)
    {
        var ct = TestContext.Current.CancellationToken;
        var (who, friend) = ("Cadeia" + map[^2..], "Amigo" + map[^2..]); // the click events of a shop are static: one name for each run
        await using var server = NewServer(map);
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync(who.ToLowerInvariant(), who, ct);
        await using var _ = bot;
        var (mateBot, _) = await server.EnterGameAsync(friend.ToLowerInvariant(), friend, ct);
        await using var _m = mateBot;
        var player = (PlayerEntity)server.Player(who);
        var mate = (PlayerEntity)server.Player(friend);
        player.Map!.Name.Should().Be(map);

        var shop = new Shop(server.Services.GetRequiredService<IItemManager>(), server.Services.GetRequiredService<ILogger<QuestChainTests>>());
        shop.AddItem(Newcomer.RedPotion, 1, 50);
        server.Services.GetRequiredService<GameEventManager>().RegisterNpcClickEvent("E2E store", Store, (p, vid) =>
        {
            shop.Open(p, vid);
            return Task.CompletedTask;
        }, p => p.Name == who);

        // the village: everybody near but the Old Woman and the Smith, who are out of the player's view (one at each side)
        var near = new Dictionary<uint, MonsterEntity>();
        foreach (var (id, dx, dy) in new[] { (Captain, 100, 0), (Guard, -100, 0), (Store, 0, 100), (Armor, 0, -100) })
        {
            near[id] = server.SpawnGuard(TestServer.WildDog, player.PositionX + dx, player.PositionY + dy, id);
            await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == near[id].Vid, Timeout, ct);
        }

        var oldWoman = server.SpawnGuard(TestServer.WildDog, player.PositionX + 9800, player.PositionY, OldWoman);
        var smith = server.SpawnGuard(TestServer.WildDog, player.PositionX - 9800, player.PositionY, Smith);
        await TestServer.WaitUntilAsync(() => Task.FromResult(oldWoman.Map is not null && smith.Map is not null), "the far people are on the map", ct);

        var chain = new Chain(server, bot, mateBot, player, mate, who, friend, ct);
        await chain.StartAsync();
        MonsterEntity captain = near[Captain], guard = near[Guard], store = near[Store], armor = near[Armor];

        // ---- 1. sino_01: the Captain, the Guard, ten dogs, the Guard again
        const string q1 = "sino_01";
        await chain.CheckAsync(q1, arrowAt: captain, letter: false);
        (await chain.TalkAsync(captain)).Should().NotBeEmpty();
        await chain.WaitStateAsync(q1, "talk_guard");
        await chain.CheckAsync(q1, steps: [(QuestSteps.Person, 0, 1)], arrowAt: guard);
        var said = await chain.TalkAsync(guard);
        string.Join('\n', said.Select(p => p.Text)).Should().Contain(wherePhrase, "the Guard says where the dogs are on this map");
        await chain.WaitStateAsync(q1, "hunting");
        await chain.CheckAsync(q1, left: 10, steps: [(QuestSteps.Monster, 0, 10)], noArrow: true);
        for (var killed = 1; killed <= 2; killed++)
        {
            await chain.KillAsync(Dog, 1);
            await chain.CheckAsync(q1, left: 10 - killed, steps: [(QuestSteps.Monster, killed, 10)], noArrow: true);
        }

        await chain.KillAsync(Dog, 8);
        await chain.CheckAsync(q1, left: 0, steps: [(QuestSteps.Monster, 10, 10)], arrowAt: guard);
        await chain.TalkAsync(guard);
        await chain.WaitStateAsync(q1, "done");
        await chain.CheckAsync(q1, letter: false, next: store);

        // ---- 2. sino_02: the store, a potion bought, the helmet from the armor seller, worn, the report
        const string q2 = "sino_02";
        await chain.LevelAsync(2);
        await chain.CheckAsync(q2, arrowAt: store, letter: false);
        await chain.TalkAsync(store, want: TitleOf(q2));
        await chain.WaitStateAsync(q2, "buy");
        await chain.CheckAsync(q2, steps: [(QuestSteps.Item, 0, 1)], noArrow: true);
        await server.OnTheTickAsync(() => player.SetPoint(EPoint.GOLD, 500));
        await chain.SendClickAsync(store);
        var menu = await chain.ReadPageAsync();
        await bot.AnswerQuestAsync((byte)Math.Max(0, menu.Choices.ToList().FindIndex(c => c == "E2E store")), ct);
        var open = await bot.WaitForAsync<ShopOpen>(o => o.Vid == store.Vid, Timeout, ct);
        await bot.SendAsync(new ShopBuy { Position = open.Items.Single(i => i.ItemId == Newcomer.RedPotion).Position, Count = 1 }, ct);
        await chain.WaitStateAsync(q2, "helmet");
        await chain.CheckAsync(q2, steps: [(QuestSteps.Person, 0, 1)], arrowAt: armor);
        await chain.TalkAsync(armor);
        await chain.WaitStateAsync(q2, "equip");
        await chain.CheckAsync(q2, steps: [(QuestSteps.Item, 0, 1)]);
        var helmet = await bot.WaitForAsync<SetItem>(i => i.ItemId == SuraHelmet, Timeout, ct);
        await bot.SendAsync(new ItemUse { Window = helmet.Window, Position = helmet.Position }, ct);
        await chain.WaitStateAsync(q2, "report");
        await chain.CheckAsync(q2, steps: [(QuestSteps.Person, 0, 1)], arrowAt: armor);
        await chain.TalkAsync(armor);
        await chain.WaitStateAsync(q2, "done");
        await chain.CheckAsync(q2, letter: false, next: oldWoman);

        // ---- 3. sino_03: the Old Woman is out of view (her place, then she herself), a path, a skill point, fifteen wolves
        const string q3 = "sino_03";
        await chain.LevelAsync(5);
        await chain.CheckAsync(q3, arrowAt: oldWoman, letter: false);
        await chain.ArriveAsync(oldWoman);
        await chain.ChoosePathAsync(oldWoman);
        await chain.WaitStateAsync(q3, "skill");
        await chain.CheckAsync(q3);
        await server.OnTheTickAsync(() =>
        {
            player.SetPoint(EPoint.SKILL, 3);
            player.Skills.SkillUp(ESkill.FINGER_STRIKE);
        });
        await chain.WaitStateAsync(q3, "hunt");
        await chain.CheckAsync(q3, left: 15, steps: [(QuestSteps.Monster, 0, 15)], noArrow: true);
        await chain.KillAsync(Wolf, 1);
        await chain.CheckAsync(q3, left: 14, steps: [(QuestSteps.Monster, 1, 15)], noArrow: true);
        await chain.KillAsync(Wolf, 14);
        await chain.CheckAsync(q3, left: 0, steps: [(QuestSteps.Monster, 15, 15)], arrowAt: oldWoman);
        await chain.TalkAsync(oldWoman);
        await chain.WaitStateAsync(q3, "done");
        await chain.CheckAsync(q3, letter: false, next: smith);

        // ---- 4. sino_04: the Smith (out of view, at the other side), five claws handed over in two goes
        const string q4 = "sino_04";
        await chain.LevelAsync(6);
        await chain.CheckAsync(q4, arrowAt: smith, letter: false);
        await chain.ArriveAsync(smith);
        await chain.TalkAsync(smith);
        await chain.WaitStateAsync(q4, "gather");
        await chain.CheckAsync(q4, left: 5, steps: [(QuestSteps.Item, 0, 5)], noArrow: true);
        await chain.HandOverClawsAsync(smith, 2);
        await chain.CheckAsync(q4, left: 3, steps: [(QuestSteps.Item, 2, 5)], noArrow: true);
        await chain.HandOverClawsAsync(smith, 3);
        await chain.WaitStateAsync(q4, "done");
        await chain.CheckAsync(q4, letter: false, next: captain);

        // ---- 5. sino_05: the Captain, the stone that falls to a group of two, the Captain again
        const string q5 = "sino_05";
        await chain.LevelAsync(10);
        await chain.CheckAsync(q5, arrowAt: captain, letter: false);
        await chain.TalkAsync(captain);
        await chain.WaitStateAsync(q5, "stone");
        await chain.CheckAsync(q5, noArrow: true);
        await chain.JoinAsync();
        await chain.FellTheStoneAsync();
        await chain.WaitStateAsync(q5, "fell");
        await chain.CheckAsync(q5, steps: [(QuestSteps.Person, 0, 1)], arrowAt: captain);
        await chain.TalkAsync(captain);
        await chain.WaitStateAsync(q5, "done");
        await chain.CheckAsync(q5, letter: false, next: captain);

        // ---- 6. sino_06: a duel with a character of another account and twenty grey wolves, the Captain
        const string q6 = "sino_06";
        await chain.LevelAsync(12);
        await server.OnTheTickAsync(() => mate.SetPoint(EPoint.LEVEL, 12));
        await chain.CheckAsync(q6, arrowAt: captain, letter: false);
        await chain.TalkAsync(captain);
        await chain.WaitStateAsync(q6, "run");
        await chain.CheckAsync(q6, left: 20, steps: [(QuestSteps.Duel, 0, 1), (QuestSteps.Monster, 0, 20)], noArrow: true);
        await chain.KillAsync(GreyWolf, 1);
        await chain.CheckAsync(q6, left: 19, steps: [(QuestSteps.Duel, 0, 1), (QuestSteps.Monster, 1, 20)], noArrow: true);
        await chain.KillAsync(GreyWolf, 19);
        await chain.CheckAsync(q6, left: 0, steps: [(QuestSteps.Duel, 0, 1), (QuestSteps.Monster, 20, 20)], noArrow: true);
        await chain.DuelAsync();
        await chain.CheckAsync(q6, left: 0, steps: [(QuestSteps.Duel, 1, 1), (QuestSteps.Monster, 20, 20)], arrowAt: captain);
        await chain.TalkAsync(captain);
        await chain.WaitStateAsync(q6, "done");
        await chain.CheckAsync(q6, letter: false, next: smith);

        // ---- 7. sino_07: the Smith offers it, fifteen alpha wolves, the Captain rings the bell
        const string q7 = "sino_07";
        await chain.LevelAsync(16);
        await chain.CheckAsync(q7, arrowAt: smith, letter: false);
        await chain.ArriveAsync(smith);
        await chain.TalkAsync(smith);
        await chain.WaitStateAsync(q7, "hunt");
        await chain.CheckAsync(q7, left: 15, steps: [(QuestSteps.Monster, 0, 15)], noArrow: true);
        await chain.KillAsync(GreyAlpha, 1);
        await chain.CheckAsync(q7, left: 14, steps: [(QuestSteps.Monster, 1, 15)], noArrow: true);
        await chain.KillAsync(GreyAlpha, 14);
        await chain.CheckAsync(q7, left: 0, steps: [(QuestSteps.Monster, 15, 15)], arrowAt: captain);
        await chain.TalkAsync(captain);
        await chain.WaitStateAsync(q7, "done");
        await chain.CheckAsync(q7, letter: false, noArrow: true);
    }

    private readonly record struct Letter(string? Title, string? Counter, int? Left, bool Live);

    /// <summary>What the client of the bot has been told, kept as the client keeps it, and the moves the bot makes</summary>
    private sealed class Chain(TestServer server, HeadlessClient bot, HeadlessClient mateBot, PlayerEntity player, PlayerEntity mate, string who, string friend, CancellationToken ct)
    {
        private readonly Dictionary<ushort, Letter> _letters = [];
        private readonly Dictionary<ushort, QuestStepEntry[]> _steps = [];
        private readonly Dictionary<int, int> _shown = [];
        private readonly Dictionary<int, int> _deleted = [];
        private readonly Dictionary<int, TargetCreate> _create = [];
        private readonly Dictionary<int, TargetUpdate> _update = [];
        private string _lastDialog = "";

        /// <summary>The panel of the client asks once; what follows is sent as it changes</summary>
        public Task StartAsync() => bot.SendAsync(new QuestStepsAsk(), ct);

        private ushort IndexOf(string quest) =>
            (ushort)(player.Quests.Values.OfType<Pallasite.Game.Quest.Quest>().TakeWhile(q => q.State.QuestId != quest).Count() + 1);

        private void Drain()
        {
            while (bot.TryTake<QuestInfo>(null, out var i))
            {
                var old = _letters.GetValueOrDefault(i.Index);
                _letters[i.Index] = i.Begin == false
                    ? old with { Live = false }
                    : new Letter(i.Title ?? old.Title, i.CounterName ?? old.Counter, i.CounterValue ?? (i.Begin == true ? null : old.Left), i.Begin == true || old.Live);
            }

            while (bot.TryTake<QuestSteps>(null, out var s)) _steps[s.Index] = s.Steps;
            while (bot.TryTake<TargetCreate>(null, out var c))
            {
                _shown[c.Id] = _shown.GetValueOrDefault(c.Id) + 1;
                _create[c.Id] = c;
            }

            while (bot.TryTake<TargetUpdate>(null, out var u)) _update[u.Id] = u;
            while (bot.TryTake<TargetDelete>(null, out var d))
            {
                _shown[d.Id] = _shown.GetValueOrDefault(d.Id) - 1;
                _deleted[d.Id] = _deleted.GetValueOrDefault(d.Id) + 1;
            }
        }

        private int[] ShownArrows() => [.. _shown.Where(x => x.Value > 0).Select(x => x.Key)];

        private async Task<bool> UntilAsync(Func<bool> condition, int milliseconds = 4000)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (true)
            {
                Drain();
                if (condition()) return true;
                if (clock.ElapsedMilliseconds > milliseconds) return false;
                await Task.Delay(40, ct);
            }
        }

        private double Distance(MonsterEntity person) =>
            Math.Sqrt(Math.Pow(player.PositionX - person.PositionX, 2) + Math.Pow(player.PositionY - person.PositionY, 2));

        /// <summary>Whether the one arrow is where the player's village has the person: over him when near, on his place when not (the band between is either)</summary>
        private bool ArrowIsOn(MonsterEntity person)
        {
            if (ShownArrows() is not [var id]) return false;
            var (create, distance) = (_create[id], Distance(person));
            if (create.Type == TargetCreate.Character) return create.Vid == person.Vid && distance <= Entity.VIEW_DISTANCE;
            var at = _update.GetValueOrDefault(id);
            return at is not null && (at.X, at.Y) == (person.PositionX, person.PositionY) && distance >= Entity.VIEW_DISTANCE - 600;
        }

        private string Snapshot(string quest)
        {
            var index = IndexOf(quest);
            return $"letter {(_letters.TryGetValue(index, out var l) ? $"{l.Title}/{l.Counter}/{l.Left}/{(l.Live ? "live" : "ended")}" : "none")}; " +
                   $"steps {(_steps.TryGetValue(index, out var s) ? string.Join(",", s.Select(x => $"{x.Kind}:{x.Done}/{x.Total}")) : "none")}; " +
                   $"arrows {string.Join(",", ShownArrows().Select(x => $"{x}:{_create[x].Type}:{_create[x].Vid}@{_update.GetValueOrDefault(x)?.X},{_update.GetValueOrDefault(x)?.Y}"))}";
        }

        /// <summary>
        /// What the client has now for the quest: its letter (the title and, when asked, the counter of what is left; or none once it ended), the steps it
        /// shows (at least one while it runs; the ones given, when given) and the one arrow it has (on the person given, or none)
        /// </summary>
        public async Task CheckAsync(string quest, bool letter = true, int? left = null, (byte Kind, int Done, int Total)[]? steps = null,
            MonsterEntity? arrowAt = null, bool noArrow = false, MonsterEntity? next = null)
        {
            var index = IndexOf(quest);
            await bot.SyncAsync(ct); // every packet of the changes before this line is on the client's side now
            if (letter)
            {
                var title = TitleOf(quest);
                (await UntilAsync(() => _letters.TryGetValue(index, out var l) && l.Live && l.Title == title && (left is null || l.Left == left)))
                    .Should().BeTrue($"{quest}: the letter has its title and the counter {left}. {Snapshot(quest)}");
                (await UntilAsync(() => _steps.TryGetValue(index, out var s) && s.Length > 0
                    && (steps is null || (s.Length >= steps.Length && s.Take(steps.Length).Select(x => (x.Kind, (int)x.Done, (int)x.Total)).SequenceEqual(steps)
                        && s.Skip(steps.Length).All(x => x.Kind == QuestSteps.Person))))) // what is done also shows the way back to the person who takes it in
                    .Should().BeTrue($"{quest}: the step to show {(steps is null ? "(any)" : string.Join(",", steps))}. {Snapshot(quest)}");
            }
            else
            {
                (await UntilAsync(() => !_letters.TryGetValue(index, out var l) || !l.Live))
                    .Should().BeTrue($"{quest}: no letter. {Snapshot(quest)}");
            }

            if (arrowAt is not null)
            {
                (await UntilAsync(() => ArrowIsOn(arrowAt))).Should().BeTrue($"{quest}: the arrow is on the person of this village ({arrowAt.PositionX},{arrowAt.PositionY}, vid {arrowAt.Vid}). {Snapshot(quest)}");
            }
            else if (next is not null)
            {
                // the quest is over: its arrow is gone, and the next quest, when the level allows it, has put its own on its giver
                (await UntilAsync(() => ShownArrows().Length == 0 || ArrowIsOn(next))).Should().BeTrue($"{quest}: no arrow of its own any more. {Snapshot(quest)}");
            }
            else if (noArrow)
            {
                (await UntilAsync(() => ShownArrows().Length == 0, 300)).Should().BeTrue($"{quest}: no one to go to now. {Snapshot(quest)}");
            }
        }

        public async Task WaitStateAsync(string quest, string state)
        {
            var q = player.QuestOf(quest);
            await TestServer.WaitUntilAsync(() => Task.FromResult(q.State.Name == state), $"{quest} is in {state} (it is in {q.State.Name}; the last dialog: {_lastDialog})", ct);
        }

        public Task LevelAsync(uint level) => server.OnTheTickAsync(() =>
        {
            if (player.GetPoint(EPoint.LEVEL) < level) player.SetPoint(EPoint.LEVEL, level);
        });

        /// <summary>
        /// The player comes to the person (the server puts him beside him: a walk of 9,000 units is not what is tested): the place the arrow had is taken
        /// away and the arrow goes over the person himself. A person who is near already changes nothing
        /// </summary>
        public async Task ArriveAsync(MonsterEntity person)
        {
            Drain();
            var arrow = ShownArrows() is [var id] && _create[id].Type == TargetCreate.Place ? id : (int?)null;
            var before = arrow is { } a ? _deleted.GetValueOrDefault(a) : 0;
            await GoNearAsync(person);
            if (arrow is not { } place) return;
            (await UntilAsync(() => _deleted.GetValueOrDefault(place) > before && ShownArrows().Contains(place) && _create[place].Type == TargetCreate.Character))
                .Should().BeTrue("the place is taken away when he arrives, and the arrow goes over the person");
            await server.OnTheTickAsync(() => ArrowIsOn(person).Should().BeTrue());
        }

        private async Task GoNearAsync(MonsterEntity person)
        {
            if (Distance(person) < 2000) return;
            await server.OnTheTickAsync(() => player.Move(person.PositionX + 60, person.PositionY));
            await bot.SyncAsync(ct);
        }

        public async Task SendClickAsync(MonsterEntity npc)
        {
            await GoNearAsync(npc);
            while (bot.TryTake<QuestScript>(null, out _)) { } // what an earlier window left
            await bot.SendAsync(new ClickNpc { Vid = npc.Vid }, ct);
        }

        public Task<Pallasite.HeadlessClient.QuestPage> ReadPageAsync() => bot.ReadQuestAsync(Timeout, ct);

        /// <summary>Clicks the person and plays the dialog to its end: Next on a page, and on a question the choice that has <paramref name="want"/> or else the first</summary>
        public async Task<List<Pallasite.HeadlessClient.QuestPage>> TalkAsync(MonsterEntity npc, string? want = null)
        {
            await SendClickAsync(npc);
            return await ReadDialogAsync(want);
        }

        public async Task<List<Pallasite.HeadlessClient.QuestPage>> ReadDialogAsync(string? want = null)
        {
            var pages = new List<Pallasite.HeadlessClient.QuestPage>();
            for (var turn = 0; turn < 40; turn++)
            {
                Pallasite.HeadlessClient.QuestPage page;
                if (turn > 0) await bot.SyncAsync(ct); // the server has seen the answer: on a busy machine the wait below is too short for that
                try { page = await bot.ReadQuestAsync(TimeSpan.FromSeconds(turn == 0 ? 4 : 0.7), ct); }
                catch (TimeoutException) when (turn > 0) { break; } // the dialog ended with the last answer
                if (page.Text.Length > 0 || page.Choices.Count > 0) pages.Add(page);
                if (page.Choices.Count > 0)
                {
                    var at = want is null ? 0 : page.Choices.ToList().FindIndex(c => c.Contains(want, StringComparison.Ordinal));
                    await bot.AnswerQuestAsync((byte)Math.Max(0, at), ct);
                }
                else if (page.HasNext) await bot.ContinueQuestAsync(ct);
                else
                {
                    await bot.ContinueQuestAsync(ct); // the last page: closes the window
                    if (page.Text.Length > 0) break;
                }
            }

            await bot.SyncAsync(ct);
            while (bot.TryTake<QuestScript>(null, out _)) { } // the empty page that closes an accepted offer
            _lastDialog = string.Join(" | ", pages.Select(p => $"{p.Text.ReplaceLineEndings(" ")} [{string.Join(",", p.Choices)}]"));
            return pages;
        }

        /// <summary>The player kills <paramref name="count"/> of the monster, all in one tick: the quest counts the kill, not the fight</summary>
        public async Task KillAsync(uint kind, int count)
        {
            var monsters = Enumerable.Range(0, count).Select(_ => server.SpawnMonster(kind, player.PositionX, player.PositionY + 80)).ToList();
            await TestServer.WaitUntilAsync(() => Task.FromResult(monsters.All(m => m.Map is not null)), "the monsters are on the map", ct);
            await server.OnTheTickAsync(() =>
            {
                foreach (var monster in monsters) monster.Damage(player, EDamageType.NORMAL, int.MaxValue);
            });
        }

        /// <summary>The player has the claws the wolves of the realm drop, and drags them onto the Smith</summary>
        public async Task HandOverClawsAsync(MonsterEntity smith, int count)
        {
            await GoNearAsync(smith);
            await server.GiveItemAsync(player, TestServer.QuestClaw, i => i.Count = (byte)count);
            var set = await bot.WaitForAsync<SetItem>(i => i.ItemId == TestServer.QuestClaw && i.Count == count, Timeout, ct);
            while (bot.TryTake<QuestScript>(null, out _)) { }
            await bot.SendAsync(new ItemGive { TargetVid = smith.Vid, Window = set.Window, Position = (ushort)set.Position, Count = (byte)count }, ct);
            await ReadDialogAsync();
        }

        /// <summary>
        /// The Old Woman asks for the path: a client that knows the notices opens its window (and answers with a chat line of its own), the others read the
        /// question in the dialog and answer it. The quest steps on at the talk after the choice
        /// </summary>
        public async Task ChoosePathAsync(MonsterEntity oldWoman)
        {
            await TalkAsync(oldWoman); // the dialog goes to its end first: the window is opened after the page that asks
            Notice? window = null;
            try { window = await bot.WaitForAsync<Notice>(n => n.Kind == Notice.KindSkillPathOpen, TimeSpan.FromSeconds(1), ct); }
            catch (TimeoutException) { } // no window: the dialog had the question, and the dialog answered it
            if (window is null) return;
            await bot.ChatAsync("/skillgroup 1", ct);
            await TestServer.WaitUntilAsync(() => Task.FromResult((byte)player.Player.SkillGroup != 0), "the path is chosen", ct);
            await TalkAsync(oldWoman);
        }

        public async Task JoinAsync()
        {
            await server.OnTheTickAsync(() => mate.Move(player.PositionX + 50, player.PositionY));
            await bot.SendAsync(new PartyInviteRequest { Vid = mate.Vid }, ct);
            await mateBot.WaitForAsync<PartyInvite>(p => p.LeaderVid == player.Vid, Timeout, ct);
            await mateBot.SendAsync(new PartyInviteAnswer { LeaderVid = player.Vid, Accept = 1 }, ct);
            await bot.WaitForAsync<PartyLink>(p => p.Pid == mate.Player.Id, Timeout, ct);
        }

        public async Task FellTheStoneAsync()
        {
            var stone = server.SpawnMonster(Stone, player.PositionX + 100, player.PositionY);
            await TestServer.WaitUntilAsync(() => Task.FromResult(stone.Map is not null), "the stone is on the map", ct);
            await server.OnTheTickAsync(() =>
            {
                stone.Damage(mate, EDamageType.NORMAL, (int)(stone.Health / 4)); // the mate takes part by hitting
                stone.Damage(player, EDamageType.NORMAL, int.MaxValue);
            });
        }

        /// <summary>The two duel (each asks the other) and the friend, of another account, falls at the hand of the player</summary>
        public async Task DuelAsync()
        {
            await mateBot.SendAsync(new PartyLeave { Pid = 0 }, ct); // the stone is done: two of a group do not duel
            await mateBot.SyncAsync(ct);
            await bot.SyncAsync(ct);
            await bot.ChatAsync("/pvp " + friend, ct);
            await mateBot.WaitForAsync<Pvp>(p => p.Mode == 1, Timeout, ct);
            await mateBot.ChatAsync("/pvp " + who, ct);
            await bot.WaitForAsync<Pvp>(p => p.Mode == 2, Timeout, ct);
            await server.OnTheTickAsync(() => mate.Damage(player, EDamageType.NORMAL, int.MaxValue));
        }
    }
}
