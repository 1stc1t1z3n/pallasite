using System.Text;
using AwesomeAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.Types.Monsters;
using Pallasite.Game.Content;
using Pallasite.Game.Extensions;
using Pallasite.Game.Quest.Files;

namespace Game.Tests;

/// <summary>What a definition needs from a realm's data: the same checks stop the start of the server and run in <c>--check-quests</c></summary>
public sealed class QuestDefinitionChecksTests
{
    private sealed class Items(params ItemData[] all) : IItemManager
    {
        public ItemData? GetItem(uint id) => all.FirstOrDefault(i => i.Id == id);
        public bool TryGetItem(uint id, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out ItemData? itemData) => (itemData = GetItem(id)) is not null;
        public ItemData? GetItemByName(ReadOnlySpan<char> name) => null;
        public Task LoadAsync(CancellationToken token = default) => Task.CompletedTask;
        public ItemInstance CreateItem(ItemData proto, byte count = 1) => throw new NotSupportedException();
    }

    private const uint Stackable = 1 << 2;

    private static string Definition(string reward, string drops = "") => $$"""
        { "format": 1, "id": "q_one", "npcs": { "boss": 20355 },
          "start": { "npc": "boss", "pages": [["a"]] },
          "steps": [{ "id": "run", "kind": "kill", "monsters": [106], "count": 5, "shows": { "text": "w.step", "kind": "monster" }, "turnIn": { "npc": "boss", "text": "back" }{{drops}} }],
          "reward": { {{reward}}, "full": "full", "busy": "busy" } }
        """;

    private static ContentReport Check(string json, IItemManager items, QuestLimits? limits = null, IReadOnlySet<uint>? ordinary = null, params uint[] neverNpcs)
    {
        var report = new ContentReport();
        var d = QuestDefinitionReader.Read("q_one.quest.json", Encoding.UTF8.GetBytes(json), report);
        d.Should().NotBeNull(string.Join("; ", report.Faults.Select(f => f.Message)));
        QuestDefinitionChecks.Check(d!, null, null, items, limits ?? new QuestLimits(), new HashSet<uint>(neverNpcs), report, null, ordinary);
        return report;
    }

    private static ItemData Item(uint id, uint flags = 0, uint anti = 0, byte type = 3) => new() { Id = id, Flags = flags, AntiFlags = anti, Type = type };

    [Fact]
    public void ADropThatADropTableNames_IsAnError_AnItemNoTableNamesIsNot()
    {
        const string drops = ", \"drops\": [{ \"monsters\": [106], \"item\": 30028, \"percent\": 20, \"max\": 5 }]";
        var items = new Items(Item(30028, anti: QuestDefinitionChecks.QuestPropertyMask));

        Check(Definition("\"yang\": 10", drops), items, ordinary: new HashSet<uint> { 30028 }).Faults.Should().ContainSingle(f => f.Severity == ContentFault.Error && f.Message.Contains("drop table", StringComparison.Ordinal));
        Check(Definition("\"yang\": 10", drops), items, ordinary: new HashSet<uint> { 27001 }).Faults.Should().BeEmpty();
    }

    /// <summary>A reward has a limit for the part of the experience, and a daily quest lower ones for the yang and for that part</summary>
    [Theory]
    [InlineData("\"yang\": 20000", true, null)]
    [InlineData("\"yang\": 20001", true, "20001 yang; Game:Quests:Limits:MaxYangDaily is 20000")]
    [InlineData("\"yang\": 20001", false, null)]
    [InlineData("\"xp\": { \"percentOfMissing\": 10 }", true, null)]
    [InlineData("\"xp\": { \"percentOfMissing\": 11 }", true, "11 % of the missing experience; Game:Quests:Limits:MaxExperiencePercentDaily is 10")]
    [InlineData("\"xp\": { \"percentOfMissing\": 50 }", false, null)]
    public void ADailyQuest_HasLowerLimits(string reward, bool daily, string? fault)
    {
        var json = Definition(reward);
        if (daily) json = json.Replace("\"start\": {", "\"start\": { \"repeat\": \"daily\", \"rest\": \"t\",", StringComparison.Ordinal);

        var faults = Check(json, new Items()).Faults;

        if (fault is null) faults.Should().BeEmpty();
        else faults.Should().ContainSingle(f => f.Severity == ContentFault.Error).Which.Message.Should().Contain(fault);
    }

    [Theory]
    [InlineData("MaxExperiencePercent", "101", false)]
    [InlineData("MaxExperiencePercent", "100", true)]
    [InlineData("MaxExperiencePercentDaily", "-1", false)]
    [InlineData("MaxExperiencePercentDaily", "0", true)]
    [InlineData("MaxYangDaily", "-1", false)]
    [InlineData("MaxYangDaily", "0", true)]
    public async Task ALimitOutOfItsRange_StopsTheStartAsync(string option, string value, bool starts)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { [$"Game:Quests:Limits:{option}"] = value }).Build();
        await using var services = new ServiceCollection().AddSingleton<IConfiguration>(config).AddGameOptions().BuildServiceProvider();
        var start = () => services.GetRequiredService<IAsyncStartupValidator>().ValidateAsync(TestContext.Current.CancellationToken);

        if (starts) await start.Should().NotThrowAsync();
        else (await start.Should().ThrowAsync<Exception>()).Which.ToString().Should().Contain(option);
    }

    [Fact]
    public void ThePartOfTheExperience_IsHeldToItsOption() =>
        Check(Definition("\"xp\": { \"percentOfMissing\": 31 }"), new Items(), new QuestLimits { MaxExperiencePercent = 30 }).Faults.Should().ContainSingle().Which.Message.Should().Contain("MaxExperiencePercent is 30");

    /// <summary>Above 25 % (a setting) a drop needs a hand-over of its step that asks for it: that is what ends it</summary>
    [Theory]
    [InlineData(25, false, 25, true)]
    [InlineData(26, false, 25, false)]
    [InlineData(100, true, 25, true)]
    [InlineData(100, false, 100, true)]
    public void AFrequentDrop_NeedsAHandOverThatAsksForIt(int percent, bool brought, int limit, bool right)
    {
        var items = new Items(Item(30028, anti: QuestDefinitionChecks.QuestPropertyMask));
        var report = new ContentReport();
        var script = $$"""
            // A test.
            quest q_one "Um" | "One"
            npc boss = 20355
            monster wolf = 106
            item claw = 30028
            start {
                from boss
                offer {
                    boss: "Vai." | "Go."
                }
            }
            step run {
                goal wolves: {{(brought ? "bring 3 claw to boss" : "kill 5 wolf")}} "Lobos" | "Wolves"
                drop claw from wolf {{percent}}% up to 3
                on talk boss {
                    if done {
                        finish {
                            yang 1
                        }
                    }
                }
            }
            """;
        var d = Pallasite.Game.Quest.Scripts.ScriptCompiler.Read("q_one.quest", Encoding.UTF8.GetBytes(script.ReplaceLineEndings("\n")), report);
        d.Should().NotBeNull(string.Join("; ", report.Faults.Select(f => f.Message)));

        QuestDefinitionChecks.Check(d!, null, null, items, new QuestLimits { MaxDropPercentWithoutBring = limit }, new HashSet<uint>(), report);

        if (right) report.Faults.Should().BeEmpty();
        else report.Faults.Should().ContainSingle(f => f.Severity == ContentFault.Error && f.Pointer.StartsWith(", line 14,", StringComparison.Ordinal) && f.Message.Contains("has no end", StringComparison.Ordinal));
    }

    /// <summary>A script's 'on use' takes the place of what the item does by itself: said, for whoever writes it for a potion</summary>
    [Theory]
    [InlineData(27001u, EItemType.USE, 0, 300, true)] // a potion that heals
    [InlineData(50513u, EItemType.USE, 0, 0, false)] // the same kind with nothing in its fields: the Soul Stone
    [InlineData(22000u, EItemType.USE, 1, 1, true)] // the scroll of the city
    [InlineData(25040u, EItemType.USE, 2, 1, false)] // works on another item: it is dragged, not used
    [InlineData(50300u, EItemType.SKILLBOOK, 0, 1, true)]
    [InlineData(71003u, EItemType.QUEST, 0, 0, true)] // by its number
    [InlineData(30028u, EItemType.QUEST, 0, 0, false)]
    public void AnOnUseThatHidesAUseOfItsOwn_IsAWarning(uint id, EItemType type, byte subtype, int value, bool warned)
    {
        var report = new ContentReport();
        var d = Pallasite.Game.Quest.Scripts.ScriptCompiler.Read("q_one.quest", Encoding.UTF8.GetBytes($"// A test.\nquest q_one \"Um\" | \"One\"\nitem thing = {id}\non use thing {{\n    tell \"Olá.\" | \"Hello.\"\n}}\n"), report)!;

        QuestDefinitionChecks.Check(d, null, null, new Items(new ItemData { Id = id, Type = (byte)type, Subtype = subtype, Values = [value, 0, 0, 0, 0, 0] }), new QuestLimits(), new HashSet<uint>(), report);

        report.Faults.Select(f => (f.Code, f.Severity)).Should().Equal(warned ? [("hides_use", ContentFault.Warning)] : []);
    }

    [Fact]
    public void ADropWhoseTableLacksTheFlags_IsOnlyANote_TheServerBindsIt()
    {
        const string drops = ", \"drops\": [{ \"monsters\": [106], \"item\": 30028, \"percent\": 20, \"max\": 5 }]";
        var report = Check(Definition("\"yang\": 10", drops), new Items(Item(30028, anti: (uint)(EAntiFlags.GIVE | EAntiFlags.SELL))));

        report.Faults.Should().ContainSingle(f => f.File == "q_one.quest.json" && f.Severity == ContentFault.Warning && f.Message.StartsWith("Note", StringComparison.Ordinal));
        report.HasErrors.Should().BeFalse();
        Check(Definition("\"yang\": 10", drops), new Items(Item(30028, anti: QuestDefinitionChecks.QuestPropertyMask))).Faults.Should().BeEmpty();
    }

    [Fact]
    public void AnItemOfARewardIsHeldToWhatOnePlaceHolds_AsForTheDungeonsPrize()
    {
        var report = Check(Definition("\"items\": [{ \"item\": 1, \"count\": 2 }, { \"item\": 2, \"count\": 200 }, { \"item\": 3, \"count\": 100 }]"),
            new Items(Item(1), Item(2, Stackable), Item(3)), new QuestLimits { MaxItemCount = 1000 });

        report.Faults.Select(f => f.Pointer).Should().Equal("/reward/items/0/count", "/reward/items/2/count");
    }

    [Fact]
    public void TheExperienceOfAReward_TheItemsNeverGiven_AndTheNpcsOfTheSystem_AreHeld()
    {
        Check(Definition("\"xp\": { \"amount\": 2000000 }"), new Items()).Faults.Should().ContainSingle(f => f.Pointer == "/reward/xp" && f.Code == "over_limit");
        Check(Definition("\"items\": [{ \"item\": 5 }]"), new Items(Item(5)), new QuestLimits { ItemsNeverGiven = [5] }).Faults.Should().ContainSingle(f => f.Code == "bad_value");
        Check(Definition("\"items\": [{ \"item\": 6 }]"), new Items(Item(6, type: 0))).Faults.Should().ContainSingle(f => f.Message.Contains("money"));
        Check(Definition("\"yang\": 1"), new Items(), null, null, 20355).Faults.Should().ContainSingle(f => f.Pointer == "/npcs/boss");
        Check(Definition("\"yang\": 1"), new Items(), new QuestLimits { NpcsNeverUsed = [20355] }).Faults.Should().ContainSingle(f => f.Pointer == "/npcs/boss");
    }

    [Fact]
    public void ANameTwiceInOneObject_IsAFaultOfTheSharedReading()
    {
        var report = new ContentReport();
        QuestDefinitionReader.Read("q_one.quest.json", Encoding.UTF8.GetBytes("{ \"format\": 1, \"format\": 1 }"), report).Should().BeNull();
        report.Faults.Should().Contain(f => f.Code == "duplicate_name");
    }
}
