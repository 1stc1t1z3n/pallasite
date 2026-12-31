using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using Pallasite.Game;
using Pallasite.Game.PlayerUtils;
using Pallasite.Game.Quest;
using Pallasite.Game.Quest.Files;

namespace Game.Tests;

/// <summary>A quest file that is wrong stops the start with every fault, as a dungeon file does: nothing runs in its place</summary>
public sealed class QuestFilesStartTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "qstart-" + Guid.NewGuid().ToString("N"));

    public QuestFilesStartTests() => Directory.CreateDirectory(Path.Combine(_root, "quests", "shipped"));

    public void Dispose() => Directory.Delete(_root, true);

    private async Task LoadAsync(string shipped, string? realm = null)
    {
        await WriteAsync("shipped/q_one.quest", shipped);
        if (realm is not null) await WriteAsync("q_one.quest", realm);
        using var files = new PhysicalFileProvider(_root);
        var services = new ServiceCollection().AddSingleton<IFileProvider>(files).BuildServiceProvider();
        await new QuestManager(services, NullLogger<QuestManager>.Instance).LoadAsync(TestContext.Current.CancellationToken);
    }

    private Task WriteAsync(string name, string content) => File.WriteAllTextAsync(Path.Combine(_root, "quests", name), content, TestContext.Current.CancellationToken);

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")] // written on Windows
    public async Task AGoodFile_Starts(string lineEnd)
    {
        await LoadAsync(Script.Replace("\n", lineEnd, StringComparison.Ordinal));
    }

    [Fact]
    public async Task ANameInOffThatNoQuestHas_IsSaidAtTheStart()
    {
        await WriteAsync("shipped/q_one.quest", Script);
        using var files = new PhysicalFileProvider(_root);
        var services = new ServiceCollection().AddSingleton<IFileProvider>(files).Configure<Pallasite.Game.Extensions.GameOptions>(o => o.Quests.Off = ["q_one", "q_onne"]).BuildServiceProvider();
        var log = new ListLogger<QuestManager>();
        var manager = new QuestManager(services, log);
        await manager.LoadAsync(TestContext.Current.CancellationToken);

        manager.ValidateDefinitions();

        log.Messages.Where(l => l.Contains("Game:Quests:Off", StringComparison.Ordinal)).Should().ContainSingle().Which.Should().Contain("'q_onne'");
    }

    [Fact]
    public async Task MoreThanAHundredWarnings_DoNotStopTheStart()
    {
        // each begins on a person who has a shop: one warning a quest
        for (var i = 0; i <= Pallasite.Game.Content.ContentReport.MaxFaults; i++)
            await WriteAsync($"q_{i}.quest", Script.Replace("q_one", $"q_{i}", StringComparison.Ordinal).Replace("npc boss = 20355", "npc boss = 20001", StringComparison.Ordinal));
        using var files = new PhysicalFileProvider(_root);
        var services = new ServiceCollection().AddSingleton<IFileProvider>(files).AddSingleton<Pallasite.API.INpcShopProvider>(new Shops()).BuildServiceProvider();
        var log = new ListLogger<QuestManager>();
        var manager = new QuestManager(services, log);
        await manager.LoadAsync(TestContext.Current.CancellationToken);

        manager.ValidateDefinitions();

        manager.FileQuestCount.Should().Be(Pallasite.Game.Content.ContentReport.MaxFaults + 1);
        log.Messages.Should().Contain(l => l.Contains("more than 100 warnings", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public async Task AFaultyRealmFile_StopsTheStart_TheShippedOneDoesNotRunInItsPlace(string lineEnd)
    {
        var stop = await Assert.ThrowsAsync<FatalLoadException>(() => LoadAsync(Script, Script.Replace("from boss", "from bos", StringComparison.Ordinal).Replace("5 dog", "5 dgo", StringComparison.Ordinal).Replace("\n", lineEnd, StringComparison.Ordinal)));

        stop.Message.Should().Contain("quests/q_one.quest, line 8").And.Contain("quests/q_one.quest, line 15", "every fault comes at once");
    }

    private static readonly string Script = """
        // A hunt and a prize.
        quest q_one "Uma" | "One"

        npc boss = 20355
        monster dog = 106

        start {
            from boss
            offer {
                boss: @a "Vai." | "Go."
            }
        }

        step run {
            goal w: kill 5 dog "Cães" | "Dogs"
            back to boss "Volta" | "Back"

            on talk boss {
                if done {
                    finish {
                        yang 1
                    }
                }
            }
        }
        """.ReplaceLineEndings("\n");

    /// <summary>A quest in JSON, the form before the scripts, never goes missing without a word: the start stops, names every such file at once and says what to do, whatever the file holds</summary>
    [Fact]
    public async Task AQuestInJson_StopsTheStart_NamedWithThePageThatSaysHowToWriteIt()
    {
        await WriteAsync("q_old.quest.json", """{ "format": 1, "id": "q_old" }""");
        await WriteAsync("q_off.quest.json", """{ "enabled": false }""");
        await WriteAsync("shipped/q_left.quest.json", "not even JSON");

        var stop = await Assert.ThrowsAsync<FatalLoadException>(() => LoadAsync(Script));

        const string how = "a quest in JSON is no longer read. Write it as a script (docs/guide/guides/writing-quests.md, 'From a quest in JSON', says how, and players keep what they saved), then take this file away.";
        stop.Message.Should().Contain($"quests/q_old.quest.json: old_quest_file: {how}").And.Contain($"quests/q_off.quest.json: old_quest_file: {how}")
            .And.Contain("quests/shipped/q_left.quest.json: old_quest_file: a quest in JSON is no longer read. The server ships none, so this file is left over from an older version: take it away.");
    }

    /// <summary>The page that the fault names has the part it names</summary>
    [Fact]
    public void ThePageThatTheFaultNames_HasThatPart()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "docs", "guide", "guides", "writing-quests.md"))) dir = dir.Parent;
        File.ReadAllLines(Path.Combine(dir!.FullName, "docs", "guide", "guides", "writing-quests.md")).Should().Contain("## From a quest in JSON");
    }

    [Fact]
    public async Task AFaultyScript_StopsTheStart_AndSaysWhere()
    {
        await File.WriteAllTextAsync(Path.Combine(_root, "quests", "q_one.quest"), Script.Replace("5 dog", "5 dgo", StringComparison.Ordinal), TestContext.Current.CancellationToken);
        var stop = await Assert.ThrowsAsync<FatalLoadException>(() => LoadAsync(Script));
        stop.Message.Should().Contain("quests/q_one.quest, line 15, column 20: unknown_name: there is no monster called 'dgo' in this quest. Did you mean 'dog'?");
    }

    private sealed class Recorder : Microsoft.Extensions.Logging.ILogger<QuestManager>
    {
        public List<string> Warnings { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => true;
        public void Log<TState>(Microsoft.Extensions.Logging.LogLevel logLevel, Microsoft.Extensions.Logging.EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel == Microsoft.Extensions.Logging.LogLevel.Warning) Warnings.Add(formatter(state, exception));
        }
    }

    /// <summary>The realm took a step out of its script: whoever was in it is offered the quest from the start, and what was paid stays paid</summary>
    [Fact]
    public async Task APlayerInAStepTheScriptNoLongerHas_IsOfferedTheQuestAgain_AndKeepsWhatWasPaid()
    {
        await File.WriteAllTextAsync(Path.Combine(_root, "quests", "q_one.quest"), Script.Replace("        if done {", "        pay toll was gate {\n yang 1\n}\n        if done {", StringComparison.Ordinal), TestContext.Current.CancellationToken);
        using var files = new PhysicalFileProvider(_root);
        var log = new Recorder();
        var manager = new QuestManager(new ServiceCollection().AddSingleton<IFileProvider>(files).BuildServiceProvider(), log);
        await manager.LoadAsync(TestContext.Current.CancellationToken);

        for (var i = 0; i < 2; i++) // two players: one line in the log
        {
            var player = NSubstitute.Substitute.For<Pallasite.API.Game.World.IPlayerEntity>();
            NSubstitute.SubstituteExtensions.Returns(player.Quests, new Dictionary<string, Pallasite.API.IQuest>());
            NSubstitute.SubstituteExtensions.Returns(player.Player, new Pallasite.API.Core.Models.PlayerData { Level = 5 });

            manager.InitializePlayer(player, [new Pallasite.API.Core.Models.QuestStateData("q_one", "gone", [new("w", 3), new("tries", 2), new("paid_gate", 1)])]);

            var quest = (Quest)player.Quests["file:q_one"];
            quest.State.Name.Should().BeEmpty();
            quest.State.Flags.Should().Equal(new Dictionary<string, int> { ["paid_toll"] = 1 });
            quest.NpcClickEvents.Single().Condition!(player).Should().BeTrue("the person offers it again");
        }

        log.Warnings.Should().ContainSingle().Which.Should().Contain("q_one").And.Contain("'gone'");
    }

    /// <summary>The file of the horse's rides and hunts became a script. The start says so, and does not go on before the realm wrote it: players may be in the middle of one</summary>
    [Theory]
    [InlineData("horse_tests.json", "horse_training", false)]
    [InlineData("horse_tests.json", "horse_training", true)]
    [InlineData("biologist.json", "biologist", false)]
    [InlineData("biologist.json", "biologist", true)]
    public async Task AnOldFile_IsNamedAtTheStart_WithTheScriptThatReplacesIt(string old, string quest, bool written)
    {
        await File.WriteAllTextAsync(Path.Combine(_root, old), "{}", TestContext.Current.CancellationToken);
        if (written) await File.WriteAllTextAsync(Path.Combine(_root, "quests", $"{quest}.quest"), Script.Replace("q_one", quest, StringComparison.Ordinal), TestContext.Current.CancellationToken);
        using var files = new PhysicalFileProvider(_root);
        var log = new Recorder();
        var load = () => new QuestManager(new ServiceCollection().AddSingleton<IFileProvider>(files).BuildServiceProvider(), log).LoadAsync(TestContext.Current.CancellationToken);

        if (written) await load();
        var said = written ? log.Warnings.Should().ContainSingle().Which : (await load.Should().ThrowAsync<FatalLoadException>()).Which.Message;

        said.Should().StartWith($"{old} is no longer read").And.Contain($"quests/{quest}.quest").And.Contain($"take {old} away");
    }

    private static readonly string TwoOfOne = """
        // What was one step is two now, told by a number that was saved with it.
        quest q_one "Uma" | "One"

        npc boss = 20355
        monster dog = 106

        saved wait time
        saved asked number 0 to 9

        start {
            from boss
            repeats
            offer {
                boss: "Vai." | "Go."
            }
            on accept {
                if level > 20 {
                    go run_high
                }
                if level > 10 {
                    go rest_of_them
                }
                go run_low
            }
        }

        step run_low was run when target is 11 {
            goal low was kills: kill 5 dog "Cães" | "Dogs"
            limit low_end was until: 30 minutes {
                go start
            }

            on done {
                go start
            }
        }

        step run_high was run when target is 21 and part is 2 {
            goal high was kills: kill 9 dog "Cães" | "Dogs"
            limit high_end was until: 30 minutes {
                go start
            }

            on done {
                go start
            }
        }

        step rest_of_them was run {
            goal talk boss "Falar" | "Talk"

            on talk boss {
                go start
            }
        }
        """.ReplaceLineEndings("\n");

    /// <summary>An old step goes on in the new one its numbers name, with its count and its time; who is in no step of a quest that repeats begins again with what it saves from one time to the next</summary>
    [Theory]
    [InlineData("run", 11, 0, "run_low")]
    [InlineData("run", 21, 2, "run_high")]
    [InlineData("run", 21, 1, "rest_of_them")]
    [InlineData("gone", 21, 2, "")]
    public async Task AnOldStep_GoesOnInTheNewOneItsNumbersName(string old, int target, int part, string now)
    {
        await File.WriteAllTextAsync(Path.Combine(_root, "quests", "q_one.quest"), TwoOfOne, TestContext.Current.CancellationToken);
        using var files = new PhysicalFileProvider(_root);
        var manager = new QuestManager(new ServiceCollection().AddSingleton<IFileProvider>(files).BuildServiceProvider(), NullLogger<QuestManager>.Instance);
        await manager.LoadAsync(TestContext.Current.CancellationToken);
        var player = NSubstitute.Substitute.For<Pallasite.API.Game.World.IPlayerEntity>();
        NSubstitute.SubstituteExtensions.Returns(player.Quests, new Dictionary<string, Pallasite.API.IQuest>());
        NSubstitute.SubstituteExtensions.Returns(player.Player, new Pallasite.API.Core.Models.PlayerData { Level = 5 });

        manager.InitializePlayer(player, [new Pallasite.API.Core.Models.QuestStateData("q_one", old, [new("target", target), new("part", part), new("kills", 3), new("until", 900), new("wait", 77)])]);

        var state = ((Quest)player.Quests["file:q_one"]).State;
        state.Name.Should().Be(now);
        state.GetFlag("wait").Should().Be(77);
        (state.GetFlag("kills"), state.GetFlag("until")).Should().Be((0, 0));
        (state.GetFlag("low"), state.GetFlag("low_end"), state.GetFlag("high"), state.GetFlag("high_end")).Should().Be(old == "gone" ? (0, 0, 0, 0) : (3, 900, 3, 900));
    }

    private sealed class Items(params Pallasite.API.Core.Models.ItemData[] all) : Pallasite.API.IItemManager
    {
        public Pallasite.API.Core.Models.ItemData? GetItem(uint id) => all.FirstOrDefault(x => x.Id == id);
        public bool TryGetItem(uint id, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out Pallasite.API.Core.Models.ItemData? itemData) => (itemData = GetItem(id)) is not null;
        public Pallasite.API.Core.Models.ItemData? GetItemByName(ReadOnlySpan<char> name) => null;
        public Task LoadAsync(CancellationToken token = default) => Task.CompletedTask;
        public Pallasite.API.Core.Models.ItemInstance CreateItem(Pallasite.API.Core.Models.ItemData proto, byte count = 1) => throw new NotSupportedException();
    }

    private sealed class Shops(params uint[] sold) : Pallasite.API.INpcShopProvider
    {
        System.Collections.Immutable.ImmutableArray<Pallasite.API.ShopMonsterInfo> Pallasite.API.INpcShopProvider.Shops => [new(20001, [.. sold.Select(i => new Pallasite.API.ShopItemInfo(i))])];
    }

    private async Task<QuestManager> StartAsync(Items items, Shops shops, bool shipped = true, uint chestItem = 0)
    {
        await WriteAsync(shipped ? "shipped/q_one.quest" : "q_one.quest", Script.Replace("monster dog = 106", "monster dog = 106\nitem claw = 30028", StringComparison.Ordinal).Replace("    back to boss", "    drop claw from dog 20% up to 5\n    back to boss", StringComparison.Ordinal));
        using var files = new PhysicalFileProvider(_root);
        var services = new ServiceCollection().AddSingleton<IFileProvider>(files).AddSingleton<Pallasite.API.IItemManager>(items).AddSingleton<Pallasite.API.INpcShopProvider>(shops).AddSingleton(Chest(files, items, chestItem)).BuildServiceProvider();
        var manager = new QuestManager(services, NullLogger<QuestManager>.Instance);
        await manager.LoadAsync(TestContext.Current.CancellationToken);
        manager.ValidateDefinitions();
        return manager;
    }

    /// <summary>A chest that can give the item: a table of the realm that names it (0: none)</summary>
    private static Pallasite.Game.Drops.SpecialItemGroups Chest(IFileProvider files, Items items, uint item)
    {
        var chests = new Pallasite.Game.Drops.SpecialItemGroups(NullLogger<Pallasite.Game.Drops.SpecialItemGroups>.Instance, files, new Pallasite.Game.Services.ParserService(NullLoggerFactory.Instance, files), items);
        if (item != 0) chests.Set([new Pallasite.Game.Drops.BoxGroup(1, Pallasite.Game.Drops.BoxRule.Special, [new Pallasite.Game.Drops.BoxEntry(Pallasite.Game.Drops.BoxKind.Item, item, 1, 100)])]);
        return chests;
    }

    private static Pallasite.API.Core.Models.ItemData Item(uint id, uint anti = 0) => new() { Id = id, AntiFlags = anti, Type = 3 };

    [Fact]
    public async Task WhatAQuestDrops_IsBoundByTheServer_AnOrdinaryItemIsNot()
    {
        var claw = Item(30028);
        var potion = Item(27002);

        await StartAsync(new Items(claw, potion), new Shops());

        const uint all = (uint)(Pallasite.API.Game.Types.Monsters.EAntiFlags.GIVE | Pallasite.API.Game.Types.Monsters.EAntiFlags.SELL | Pallasite.API.Game.Types.Monsters.EAntiFlags.SAFEBOX
            | Pallasite.API.Game.Types.Monsters.EAntiFlags.MYSHOP | Pallasite.API.Game.Types.Monsters.EAntiFlags.DROP);
        (claw.AntiFlags & all).Should().Be(all, "the trade, the sale, the storage, the private shop, the market and the ground all ask these flags");
        potion.AntiFlags.Should().Be(0, "an item no quest drops stays as the table has it");
    }

    [Fact]
    public async Task ADropThatAShopSells_LeavesAShippedQuestOut_AndStopsARealmsOwn_BindingNothing()
    {
        var claw = Item(30028);

        var manager = await StartAsync(new Items(claw), new Shops(30028));
        var stop = await Assert.ThrowsAsync<FatalLoadException>(() => StartAsync(new Items(claw), new Shops(30028), shipped: false));

        manager.FileQuestCount.Should().Be(0);
        claw.AntiFlags.Should().Be(0);
        stop.Message.Should().Contain("sold by a shop");
    }

    /// <summary>The shops are known here and not to <c>--check-quests</c>: what a quest of a season asks for and a shop sells can be bought before it</summary>
    [Theory]
    [InlineData(30028u, 1)]
    [InlineData(27002u, 0)]
    public async Task AGoalOfASeasonThatAShopSells_IsSaidInTheLog(uint sold, int warnings)
    {
        await WriteAsync("feast.quest", """
            // Wax for the feast.
            quest feast "Festa" | "Feast"

            npc guard = 20354
            item wax = 30028
            period feast = "halloween"

            start {
                from guard
                during feast and 3 days after
                each time
                offer {
                    guard: "Trazes-me cera?" | "Will you bring me wax?"
                }
            }

            step gather {
                goal lumps: bring 2 wax to guard "Cera" | "Wax"

                on talk guard {
                    if done {
                        finish {
                            yang 100
                        }
                    }
                }
            }
            """.ReplaceLineEndings("\n"));
        using var files = new PhysicalFileProvider(_root);
        var options = new Pallasite.Game.Extensions.GameOptions();
        options.Periods.Dates["halloween"] = new Pallasite.Game.Periods.PeriodDates { Start = "2027-10-25 00:00", End = "2027-11-02 00:00" };
        var log = new ListLogger<QuestManager>();
        var services = new ServiceCollection().AddSingleton<IFileProvider>(files).AddSingleton<Pallasite.API.IItemManager>(new Items(Item(30028, QuestDefinitionChecks.QuestPropertyMask)))
            .AddSingleton<Pallasite.API.INpcShopProvider>(new Shops(sold)).AddSingleton(Microsoft.Extensions.Options.Options.Create(options)).BuildServiceProvider();
        var manager = new QuestManager(services, log);
        await manager.LoadAsync(TestContext.Current.CancellationToken);

        manager.ValidateDefinitions();

        log.Messages.Count(l => l.Contains("can be had all year", StringComparison.Ordinal)).Should().Be(warnings);
    }

    /// <summary>A second source of the item that begins a quest is allowed, and said: each one is a prize more</summary>
    [Theory]
    [InlineData("", true, false)]
    [InlineData("chest", true, true)]
    [InlineData("period", true, true)]
    [InlineData("chest", false, false)]
    public async Task AnItemThatBeginsAQuest_AndComesFromElsewhereToo_IsAWarning(string from, bool repeats, bool warned)
    {
        await WriteAsync("q_one.quest", Script.Replace("monster dog = 106", "monster dog = 106\nitem claw = 30028", StringComparison.Ordinal)
            .Replace("from boss\n", $"on use claw\n{(repeats ? "    repeats\n" : "")}", StringComparison.Ordinal).Replace("boss: @a \"", "tell @a \"", StringComparison.Ordinal));
        using var files = new PhysicalFileProvider(_root);
        var items = new Items(Item(30028));
        var options = new Pallasite.Game.Extensions.GameOptions();
        if (from == "period") options.Periods.Drops.Add(new Pallasite.Game.Periods.PeriodDrop { Item = 30028, Period = "halloween" });
        var log = new ListLogger<QuestManager>();
        await using var services = new ServiceCollection().AddSingleton<IFileProvider>(files).AddSingleton<Pallasite.API.IItemManager>(items)
            .AddSingleton(Chest(files, items, from == "chest" ? 30028u : 0)).AddSingleton(Microsoft.Extensions.Options.Options.Create(options)).BuildServiceProvider();
        var manager = new QuestManager(services, log);
        await manager.LoadAsync(TestContext.Current.CancellationToken);

        manager.ValidateDefinitions();

        log.Messages.Count(l => l.Contains("also comes from a chest", StringComparison.Ordinal)).Should().Be(warned ? 1 : 0);
    }

    [Fact]
    public void EveryWayAnItemLeavesItsOwner_AsksOnlyFlagsThatTheServerBindsToAQuestsDrop()
    {
        var mask = QuestDefinitionChecks.QuestPropertyMask;
        foreach (var way in new[] { WayOut.Trade, WayOut.Sale, WayOut.Storage, WayOut.PrivateShop, WayOut.Market, WayOut.Ground })
        {
            (way & mask).Should().NotBe(0u, "a way out that asks a flag the server does not bind leaves a bound drop open");
        }
    }

    private sealed class NoMonsters : Pallasite.API.IMonsterManager
    {
        public Task LoadAsync(CancellationToken token = default) => Task.CompletedTask;
        public Pallasite.API.Core.Models.MonsterData? GetMonster(uint id) => null;
        public System.Collections.Immutable.ImmutableArray<Pallasite.API.Core.Models.MonsterData> GetMonsters() => [];
    }

    private async Task<QuestManager> StartWithEmptyTablesAsync(string? realm)
    {
        await WriteAsync("shipped/q_one.quest", Script);
        if (realm is not null) await WriteAsync("q_two.quest", realm);
        using var files = new PhysicalFileProvider(_root);
        var services = new ServiceCollection().AddSingleton<IFileProvider>(files).AddSingleton<Pallasite.API.IItemManager>(new Items())
            .AddSingleton<Pallasite.API.IMonsterManager>(new NoMonsters()).BuildServiceProvider();
        var manager = new QuestManager(services, NullLogger<QuestManager>.Instance);
        await manager.LoadAsync(TestContext.Current.CancellationToken);
        manager.ValidateDefinitions();
        return manager;
    }

    [Fact]
    public async Task AShippedQuestWhoseTheRealmsTablesLackItsPeople_IsLeftOut_TheStartGoesOn()
    {
        var manager = await StartWithEmptyTablesAsync(null);

        manager.FileQuestCount.Should().Be(0);
    }

    [Fact]
    public async Task ARealmsOwnFileThatNamesAPersonTheTablesLack_StopsTheStart()
    {
        var stop = await Assert.ThrowsAsync<FatalLoadException>(() => StartWithEmptyTablesAsync(Script.Replace("q_one", "q_two", StringComparison.Ordinal)));

        stop.Message.Should().Contain("quests/q_two.quest").And.Contain("unknown_npc");
    }

    [Fact]
    public async Task AQuestThatComesAfterOneLeftOut_IsLeftOutToo()
    {
        await WriteAsync("shipped/q_two.quest", Script.Replace("q_one", "q_two", StringComparison.Ordinal).Replace("from boss", "from boss\n    after q_one", StringComparison.Ordinal));

        var manager = await StartWithEmptyTablesAsync(null);

        manager.FileQuestCount.Should().Be(0);
    }

    [Fact]
    public async Task AShippedQuestWhoseDropIsAnOrdinaryItemOfTheRealm_IsLeftOut_AndBindsNothing()
    {
        var claw = Item(30028);

        var manager = await StartAsync(new Items(claw), new Shops(), chestItem: 30028);

        manager.FileQuestCount.Should().Be(0);
        claw.AntiFlags.Should().Be(0, "an ordinary item is not bound for everybody");
    }

    /// <summary>What each craft of the realm takes is an ordinary item: from the files of the data folder, for the server and for the check tool</summary>
    [Theory]
    [InlineData("brewing.json", """{ "recipes": [{ "id": "a", "ingredients": [{ "item": 30028 }], "item": 27001 }] }""")]
    [InlineData("jewellery_ores.txt", "30028 14000-14009")]
    [InlineData("alchemist.json", """{ "npcs": [20001], "fragment": 30028, "playerLevel": 35, "amounts": [1], "bands": [{ "fromLevel": 35, "percent": [50] }], "crystal": { "item": 51002 } }""")]
    [InlineData("refine_proto.txt", "1 100 50 30028 1")]
    [InlineData("refine_scrolls.txt", "30028 blessing")]
    public async Task WhatACraftTakes_IsAnOrdinaryItem(string file, string content)
    {
        var ct = TestContext.Current.CancellationToken;
        await File.WriteAllTextAsync(Path.Combine(_root, file), content, ct);
        using var files = new PhysicalFileProvider(_root);
        var items = new Items(Item(30028));
        var brewing = new Pallasite.Game.Brewing.BrewingService(NullLogger<Pallasite.Game.Brewing.BrewingService>.Instance, files, items);
        var ores = new Pallasite.Game.Jewellery.JewelleryOres(NullLogger<Pallasite.Game.Jewellery.JewelleryOres>.Instance, files);
        var alchemist = new Pallasite.Game.Alchemist.AlchemistService(NullLogger<Pallasite.Game.Alchemist.AlchemistService>.Instance, files, items);
        var refine = new RefineTables(NullLogger<RefineTables>.Instance, files);
        foreach (var craft in new Pallasite.API.ILoadable[] { brewing, ores, alchemist, refine }) await craft.LoadAsync(ct);
        await using var services = new ServiceCollection().AddSingleton(brewing).AddSingleton(ores).AddSingleton(alchemist).AddSingleton(refine).BuildServiceProvider();

        OrdinaryItems.Of(services).Should().Contain(30028u).And.NotContain(0u);
        (await OrdinaryItems.LoadAsync(files, items, ct)).Items.Should().Contain(30028u).And.NotContain(0u);
    }

    /// <summary>The smith of a dungeon and the blacksmith raise the pieces that the table and the recipes let them</summary>
    [Fact]
    public async Task WhatASmithRaises_IsAnOrdinaryItem()
    {
        var ct = TestContext.Current.CancellationToken;
        using var fixtures = new PhysicalFileProvider(Path.Combine(AppContext.BaseDirectory, "Fixtures"));
        var items = new Pallasite.Game.ItemManager(NullLogger<Pallasite.Game.ItemManager>.Instance, fixtures, Microsoft.Extensions.Options.Options.Create(new Pallasite.Game.Extensions.GameOptions()));
        await items.LoadAsync(ct);
        var piece = items.Items.First(i => i.UpgradeId != 0);
        await File.WriteAllTextAsync(Path.Combine(_root, "refine_proto.txt"), $"{piece.UpgradeSet} 100 50", ct);
        using var files = new PhysicalFileProvider(_root);

        var (ordinary, made, _, _) = await OrdinaryItems.LoadAsync(files, items, ct);

        ordinary.Should().Contain(piece.Id);
        made.Should().Contain(piece.UpgradeId).And.NotContain(piece.Id, "nobody makes the first of a line");
        ordinary.Should().BeEquivalentTo(items.Items.Where(i => i.UpgradeId != 0 && i.UpgradeSet == piece.UpgradeSet).Select(i => i.Id));
    }

    /// <summary>The rule of the Alchemist reaches the check at the start and the one of the tool, from his file</summary>
    [Fact]
    public async Task ATradeableDropThatTheAlchemistTakes_StopsTheStart_WhenTheQuestRepeats()
    {
        var ct = TestContext.Current.CancellationToken;
        await File.WriteAllTextAsync(Path.Combine(_root, "alchemist.json"), """{ "npcs": [20001], "fragment": 51001, "playerLevel": 35, "amounts": [1], "bands": [{ "fromLevel": 35, "percent": [50] }] }""", ct);
        using var files = new PhysicalFileProvider(_root);
        var sword = new Pallasite.API.Core.Models.ItemData { Id = 30028, Type = (byte)Pallasite.API.Game.Types.Items.EItemType.WEAPON, Limits = [new() { Type = (byte)Pallasite.API.Game.Types.Items.ELimitType.LEVEL, Value = 35 }] };
        var items = new Items(sword, Item(51001));
        var alchemist = new Pallasite.Game.Alchemist.AlchemistService(NullLogger<Pallasite.Game.Alchemist.AlchemistService>.Instance, files, items);
        await alchemist.LoadAsync(ct);
        var script = Script.Replace("monster dog = 106", "monster dog = 106\nitem claw = 30028", StringComparison.Ordinal).Replace("from boss\n", "from boss\n    repeats\n", StringComparison.Ordinal)
            .Replace("    back to boss", "    drop claw from dog 1% up to 1 tradeable\n    back to boss", StringComparison.Ordinal);
        script = System.Text.RegularExpressions.Regex.Replace(script, @"finish \{[^}]*\}", "finish {\n }");
        await WriteAsync("q_one.quest", script);
        await using var services = new ServiceCollection().AddSingleton<IFileProvider>(files).AddSingleton<Pallasite.API.IItemManager>(items).AddSingleton(alchemist).BuildServiceProvider();
        var manager = new QuestManager(services, NullLogger<QuestManager>.Instance);
        await manager.LoadAsync(ct);

        Assert.Throws<FatalLoadException>(manager.ValidateDefinitions).Message.Should().Contain("the Alchemist gives fragments for it");
        var report = new Pallasite.Game.Content.ContentReport();
        var (_, made, file, _) = await OrdinaryItems.LoadAsync(files, items, ct);
        QuestCheck.Check([("q_one.quest", System.Text.Encoding.UTF8.GetBytes(script))], null, items, new Pallasite.Game.Extensions.QuestLimits(), report, alchemist: file);
        report.Faults.Should().Contain(f => f.Severity == Pallasite.Game.Content.ContentFault.Error && f.Message.Contains("the Alchemist gives fragments for it"));
        made.Should().Contain(51001u, "his fragments come out of his work");
    }

    /// <summary>What another quest takes in one go with its prize ('take 5 claw' in its 'finish') is no quest's to bind</summary>
    [Fact]
    public async Task ADropThatAnotherQuestTakes_LeavesAShippedQuestOut()
    {
        await WriteAsync("shipped/q_two.quest", Script.Replace("q_one", "q_two", StringComparison.Ordinal).Replace("monster dog = 106", "monster dog = 106\nitem claw = 30028", StringComparison.Ordinal).Replace("finish {\n", "finish {\n                take 5 claw\n", StringComparison.Ordinal));
        var claw = Item(30028);

        var manager = await StartAsync(new Items(claw), new Shops());

        manager.FileQuestCount.Should().Be(1, "the one that drops it is left out, the one that takes it stays");
        claw.AntiFlags.Should().Be(0);
    }

    [Fact]
    public async Task ARealmsOwnFileWhoseDropIsAnOrdinaryItemOfTheRealm_StopsTheStart()
    {
        var stop = await Assert.ThrowsAsync<FatalLoadException>(() => StartAsync(new Items(Item(30028)), new Shops(), shipped: false, chestItem: 30028));

        stop.Message.Should().Contain("ordinary_item");
    }
}
