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
    internal sealed class Items(params ItemData[] all) : IItemManager
    {
        public ItemData? GetItem(uint id) => all.FirstOrDefault(i => i.Id == id);
        public bool TryGetItem(uint id, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out ItemData? itemData) => (itemData = GetItem(id)) is not null;
        public ItemData? GetItemByName(ReadOnlySpan<char> name) => null;
        public Task LoadAsync(CancellationToken token = default) => Task.CompletedTask;
        public ItemInstance CreateItem(ItemData proto, byte count = 1) => throw new NotSupportedException();
    }

    private const uint Stackable = 1 << 2;

    /// <summary>A hunt whose prize is these lines</summary>
    private static string Definition(string prize, bool drops = false, bool daily = false) => $$"""
        // A test.
        quest q_one "Um" | "One"
        npc boss = 20355
        monster wolf = 106
        item claw = 30028
        item second = 2
        item third = 3
        start {
            from boss
            {{(daily ? "daily \"Amanhã.\" | \"Tomorrow.\"" : "")}}
            offer {
                boss: "Vai." | "Go."
            }
        }
        step run {
            goal wolves: kill 5 wolf "Lobos" | "Wolves"
            {{(drops ? "drop claw from wolf 20% up to 5" : "")}}
            on talk boss {
                if done {
                    finish {
        {{prize}}
                    }
                }
            }
        }
        """.ReplaceLineEndings("\n");

    private static ContentReport Check(string script, IItemManager items, QuestLimits? limits = null, IReadOnlySet<uint>? ordinary = null, Pallasite.Game.Alchemist.AlchemistFile? alchemist = null, params uint[] neverNpcs)
    {
        var report = new ContentReport();
        var d = Pallasite.Game.Quest.Scripts.ScriptCompiler.Read("q_one.quest", Encoding.UTF8.GetBytes(script), report);
        d.Should().NotBeNull(string.Join("; ", report.Faults.Select(f => f.Message)));
        QuestDefinitionChecks.Check(d!, null, null, items, limits ?? new QuestLimits(), new HashSet<uint>(neverNpcs), report, null, ordinary, null, null, alchemist);
        return report;
    }

    private static ItemData Item(uint id, uint flags = 0, uint anti = 0, byte type = 3) => new() { Id = id, Flags = flags, AntiFlags = anti, Type = type };

    [Fact]
    public void ADropThatADropTableNames_IsAnError_AnItemNoTableNamesIsNot()
    {
        var items = new Items(Item(30028, anti: QuestDefinitionChecks.QuestPropertyMask));

        Check(Definition("yang 10", drops: true), items, ordinary: new HashSet<uint> { 30028 }).Faults.Should().ContainSingle(f => f.Severity == ContentFault.Error && f.Message.Contains("drop table", StringComparison.Ordinal));
        Check(Definition("yang 10", drops: true), items, ordinary: new HashSet<uint> { 27001 }).Faults.Should().BeEmpty();
    }

    /// <summary>A reward has a limit for the part of the experience, and a daily quest lower ones for the yang and for that part</summary>
    [Theory]
    [InlineData("yang 20000", true, null)]
    [InlineData("yang 20001", true, "20001 yang; Game:Quests:Limits:MaxYangDaily is 20000")]
    [InlineData("yang 20001", false, null)]
    [InlineData("experience 10% of missing", true, null)]
    [InlineData("experience 11% of missing", true, "11 % of the missing experience; Game:Quests:Limits:MaxExperiencePercentDaily is 10")]
    [InlineData("experience 50% of missing", false, null)]
    public void ADailyQuest_HasLowerLimits(string reward, bool daily, string? fault)
    {
        var faults = Check(Definition(reward, daily: daily), new Items()).Faults;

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

    [Theory]
    [InlineData("boost attack 50 for 30 minutes", 50, null)]
    [InlineData("boost attack 51 for 30 minutes", 50, "51 of 'attack' for a time; Game:Quests:Limits:TimedBonuses:attack is 50.")]
    [InlineData("boost attack 50 for 30 minutes", null, "this realm allows no script to")]
    public void ABonusForATime_IsGivenOnlyAsFarAsTheRealmAllows(string prize, int? most, string? fault)
    {
        var limits = new QuestLimits { TimedBonuses = most is { } value ? new() { ["attack"] = value } : [] };
        var faults = Check(Definition(prize), new Items(), limits).Faults;

        if (fault is null) faults.Should().BeEmpty();
        else faults.Should().ContainSingle(f => f.Severity == ContentFault.Error).Which.Message.Should().Contain(fault);
    }

    /// <summary>A quest that comes again has its own limit of one reward when the realm sets one, and the fault names the option that was broken</summary>
    [Theory]
    [InlineData("yang 500", false, null, null)]
    [InlineData("experience 500", false, null, null)]
    [InlineData("yang 500", true, "yang", "500 yang; Game:Quests:Limits:MaxYangRepeating is 100")]
    [InlineData("experience 500", true, "experience", "500 experience; Game:Quests:Limits:MaxExperienceRepeating is 100")]
    public void ADailyQuest_HasItsOwnLimitOfOneReward(string reward, bool daily, string? what, string? fault)
    {
        var limits = new QuestLimits { MaxYangRepeating = 100, MaxExperienceRepeating = 100 };
        var faults = Check(Definition(reward, daily: daily), new Items(), limits).Faults;

        if (what is null) faults.Should().BeEmpty();
        else faults.Should().ContainSingle(f => f.Severity == ContentFault.Error).Which.Message.Should().Contain(fault);
    }

    [Theory]
    [InlineData("boost speed 5 for 1 minute", "there is no bonus 'speed'")]
    [InlineData("boost attack 5 for 25 hours", "a 'boost' lasts 24 hours at most.")]
    [InlineData("boost attack 5 for 1 minute\nboost attack 6 for 1 minute", "'boost attack' is there twice.")]
    public void ABonusForATime_ThatIsWrittenWrong_IsAFault(string prize, string fault)
    {
        var report = new ContentReport();
        Pallasite.Game.Quest.Scripts.ScriptCompiler.Read("q_one.quest", Encoding.UTF8.GetBytes(Definition(prize)), report);

        report.Faults.Should().ContainSingle().Which.Message.Should().Contain(fault);
    }

    [Theory]
    [InlineData("yang 100001", "100001 yang; Game:Quests:Limits:MaxYang is 100000")]
    [InlineData("experience 1000001", "1000001 experience; Game:Quests:Limits:MaxExperience is 1000000")]
    public void WithoutItsOwnLimit_ADailyQuestHasTheOneOfEveryReward(string reward, string fault) =>
        Check(Definition(reward, daily: true), new Items(), new QuestLimits { MaxYangDaily = 200_000 }).Faults.Should().ContainSingle().Which.Message.Should().Contain(fault);

    [Fact]
    public void EveryBonus_HasAName() => Pallasite.Game.Texts.Quests.BonusNames.Keys.Should().BeEquivalentTo(Pallasite.Game.Quest.Scripts.ScriptBonus.Names.Keys);

    /// <summary>A goal asks no more than MaxItemCount, and the fault says so</summary>
    [Fact]
    public void AGoalThatAsksForMoreThanMaxItemCount_IsRefused()
    {
        var script = Definition("yang 10").Replace("kill 5 wolf", "bring 201 claw to boss", StringComparison.Ordinal);

        Check(script, new Items()).Faults.Should().Contain(f => f.Severity == ContentFault.Error && f.Message == "201 of an item asked; Game:Quests:Limits:MaxItemCount is 200.");
    }

    [Fact]
    public void ThePartOfTheExperience_IsHeldToItsOption() =>
        Check(Definition("experience 31% of missing"), new Items(), new QuestLimits { MaxExperiencePercent = 30 }).Faults.Should().ContainSingle().Which.Message.Should().Contain("MaxExperiencePercent is 30");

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

    private static string Book(string prize, string again = "repeats") => Definition(prize).Replace("from boss\n", $"on use claw\n{again}\n", StringComparison.Ordinal)
        .Replace("boss: \"Vai.\"", "tell \"Vai.\"", StringComparison.Ordinal);

    /// <summary>The item is what a prize costs, so where it comes from is looked at: never where it has no end</summary>
    [Theory]
    [InlineData("yang 100", "repeats", null)]
    [InlineData("yang 100", "daily \"Amanhã.\" | \"Tomorrow.\"", null)]
    [InlineData("yang 100", "repeats", "sold")]
    [InlineData("yang 100", "repeats", "made")]
    [InlineData("yang 100", "daily \"Amanhã.\" | \"Tomorrow.\"", "sold")]
    [InlineData("yang 100\nitem 1 second", "repeats", "given")]
    [InlineData("yang 5", "repeats", "worth")]
    [InlineData("yang 5\nexperience 5", "repeats", null)]
    [InlineData("yang 99995\nitem 1 third", "repeats", "limit")]
    public void AnItemThatBeginsAQuestThatRepeats_HasAnEnd(string prize, string again, string? wrong)
    {
        var report = new ContentReport();
        var d = Pallasite.Game.Quest.Scripts.ScriptCompiler.Read("q_one.quest", Encoding.UTF8.GetBytes(Book(prize, again)), report);
        d.Should().NotBeNull(string.Join("; ", report.Faults.Select(f => f.Message)));
        ItemData Priced(uint id, uint price) => new() { Id = id, Type = 3, SellPrice = price };
        var items = new Items(Priced(30028, 50), Priced(2, 0), Priced(3, 50));
        var has = new HashSet<uint> { 30028 };
        QuestDefinitionChecks.Check(d!, null, null, items, new QuestLimits(), new HashSet<uint>(), report, sold: wrong == "sold" ? has : null, made: wrong == "made" ? has : null);
        if (wrong == "given")
        {
            // another quest that repeats begins with what this one gives
            var other = Pallasite.Game.Quest.Scripts.ScriptCompiler.Read("q_two.quest", Encoding.UTF8.GetBytes(Book("yang 1").Replace("q_one", "q_two", StringComparison.Ordinal).Replace("on use claw", "on use second", StringComparison.Ordinal)), report)!;
            QuestCheck.GivenAgain([d!, other], report);
        }

        var daily = again != "repeats";
        report.Faults.Select(f => (f.Code, f.Severity)).Should().Equal(wrong switch
        {
            "sold" or "made" or "given" when !daily => [(QuestCheck.BookSourceCode, ContentFault.Error)],
            "worth" => [(QuestDefinitionChecks.PrizeWorthCode, ContentFault.Warning)],
            "limit" => [(QuestDefinitionChecks.PrizeWorthCode, ContentFault.Error)],
            _ => [],
        });
    }

    /// <summary>All the yang of a round that begins with an item is held to one limit: it has one 'finish' and no 'pay' beside it, and of two ways to the end he gets one, so they are not added up</summary>
    [Theory]
    [InlineData("", "yang 60000", null)]
    [InlineData("if level > 50 {\nfinish {\nyang 60000\n}\n} else ", "yang 60000", null)]
    [InlineData("if level > 50 {\nfinish {\nyang 5\n}\n} else ", "yang 99995\nitem 1 third", "Each item used gives 100005 yang, with what a shop pays for its items; Game:Quests:Limits:MaxYang is 100000. Give less, or an item that no shop buys.")]
    [InlineData("", "yang 100001", "The reward gives 100001 yang; Game:Quests:Limits:MaxYang is 100000.")]
    [InlineData("if level > 50 {\npay half {\nyang 60000\n}\n} else ", "yang 60000", "'pay' pays once ever, and this quest 'repeats'. Pay in 'finish', or take 'repeats' out of 'start'.")]
    public void ARoundThatBeginsWithAnItem_IsHeldToOneLimit(string before, string end, string? fault)
    {
        var report = new ContentReport();
        var script = Book(end).Replace("if done {", before + "if done {", StringComparison.Ordinal);
        var d = Pallasite.Game.Quest.Scripts.ScriptCompiler.Read("q_one.quest", Encoding.UTF8.GetBytes(script), report);

        if (d is not null) QuestDefinitionChecks.Check(d, null, null, new Items(new ItemData { Id = 30028, Type = 3 }, new ItemData { Id = 3, Type = 3, SellPrice = 50 }), new QuestLimits(), new HashSet<uint>(), report);

        report.Faults.Select(f => f.Message).Should().Equal(fault is null ? [] : [fault]);
    }

    /// <summary>A tradeable drop needs no flags; the check says when nobody could give it away, and when every shop would pay for it without an end</summary>
    [Theory]
    [InlineData(0u, 0u, null)]
    [InlineData(0u, 50u, "every shop pays 10 yang")]
    [InlineData((uint)EAntiFlags.SELL, 50u, null)]
    [InlineData((uint)EAntiFlags.GIVE, 0u, "does not let anybody give it away")]
    public void ATradeableDrop_IsWarnedOf_WhenTheTableSpoilsIt(uint anti, uint price, string? warning)
    {
        var item = Item(30028, anti: anti);
        item.SellPrice = price;

        var report = Check(Definition("yang 10", drops: true).Replace("up to 5", "up to 5 tradeable", StringComparison.Ordinal), new Items(item));

        report.HasErrors.Should().BeFalse();
        if (warning is null) report.Faults.Should().BeEmpty();
        else report.Faults.Should().ContainSingle().Which.Message.Should().Contain(warning);
    }

    /// <summary>Yang without an end: a quest that can be done again may not drop what every shop buys and he may sell</summary>
    [Theory]
    [InlineData("once", true, 50u, ContentFault.Warning)]
    [InlineData("repeats", true, 50u, ContentFault.Error)]
    [InlineData("daily \"Amanhã.\" | \"Tomorrow.\"", true, 50u, ContentFault.Error)]
    [InlineData("repeats", true, 0u, null)]
    [InlineData("repeats", false, 50u, null)]
    public void ATradeableDropThatAShopBuys_IsAFault_WhenTheQuestCanBeDoneAgain(string again, bool tradeable, uint price, string? severity)
    {
        var item = Item(30028, anti: tradeable ? 0 : QuestDefinitionChecks.QuestPropertyMask);
        item.SellPrice = price;
        var script = Definition("take 1 claw\nitem 1 third", drops: true).Replace("from boss\n", $"from boss\n    {again}\n", StringComparison.Ordinal);
        if (tradeable) script = script.Replace("up to 5", "up to 5 tradeable", StringComparison.Ordinal);

        Check(script, new Items(item, Item(3))).Faults.Select(f => f.Severity).Should().Equal(severity is null ? [] : [severity]);
    }

    /// <summary>Fragments without an end: the Alchemist takes an old weapon by its kind and level, from the first level of his file on. What is bound he never takes</summary>
    [Theory]
    [InlineData("once", true, 35u, ContentFault.Warning)]
    [InlineData("repeats", true, 35u, ContentFault.Error)]
    [InlineData("daily \"Amanhã.\" | \"Tomorrow.\"", true, 35u, ContentFault.Error)]
    [InlineData("repeats", true, 34u, null)]
    [InlineData("repeats", false, 35u, null)]
    public void ATradeableDropThatTheAlchemistTakes_IsAFault_WhenTheQuestCanBeDoneAgain(string again, bool tradeable, uint level, string? severity)
    {
        var item = new ItemData { Id = 30028, AntiFlags = tradeable ? 0 : QuestDefinitionChecks.QuestPropertyMask, Type = (byte)EItemType.WEAPON, Limits = [new() { Type = (byte)ELimitType.LEVEL, Value = level }] };
        var alchemist = new Pallasite.Game.Alchemist.AlchemistFile { Bands = [new() { FromLevel = 35, Percent = [50] }] };
        var script = Definition("take 1 claw\nitem 1 third", drops: true).Replace("from boss\n", $"from boss\n    {again}\n", StringComparison.Ordinal);
        if (tradeable) script = script.Replace("up to 5", "up to 5 tradeable", StringComparison.Ordinal);

        var faults = Check(script, new Items(item, Item(3)), alchemist: alchemist).Faults;

        faults.Select(f => f.Severity).Should().Equal(severity is null ? [] : [severity]);
        faults.Should().OnlyContain(f => f.Message.Contains("the Alchemist gives fragments for it"));
    }

    /// <summary>Whoever can do it again at once sells the prize: a shop may not pay more for it than the same finish takes. One potion is 97 yang at a shop</summary>
    [Theory]
    [InlineData("take 194 yang\nitem 2 potion", null)]
    [InlineData("take 193 yang\nitem 2 potion", "A shop pays 194 yang for what this 'finish' gives, and what it takes is worth 193 (193 yang,")]
    [InlineData("take 2 potion\nitem 2 other", null)]
    [InlineData("take 1 potion\nitem 2 other", "pays 194 yang for what this 'finish' gives, and what it takes is worth 97 (0 yang,")]
    [InlineData("take 1 potion\ntake 97 yang\nitem 2 other", null)]
    [InlineData("take 1 kept\nitem 1 potion", "worth 0 (")] // no shop buys it: nobody knows its worth, so it counts as nothing
    [InlineData("take 1 claw\nitem 1 potion", "worth 0 (")] // the quest drops it, so the server binds it: the price in the table is not paid
    [InlineData("take 1 yang\nitem 200 kept", null)]
    [InlineData("take 1 yang\nhorse level 5", null)]
    [InlineData("take 1 yang\nitem 1 dust", null)] // a shop pays 0 for one and 78 for 200 of them
    [InlineData("take 1 yang\nitem 3 dust", "pays 2 yang")]
    [InlineData("take 100 yang\nitem 1 potion\nitem 1 other for ninja", "pays 194 yang")] // the class that gets the most
    [InlineData("take 1 byclass\nitem 1 potion", "worth 0 (")] // the class that gives the least: the shaman's is not bought
    public void AQuestThatRepeats_GivesNoMoreThanItTakes_AtAShop(string finish, string? fault)
    {
        var report = Check(Prized(finish, "repeats"), Priced());

        if (fault is null) report.HasErrors.Should().BeFalse();
        else
        {
            var found = report.Faults.Should().ContainSingle(f => f.Severity == ContentFault.Error).Which;
            found.Code.Should().Be(QuestDefinitionChecks.PrizeWorthCode);
            found.Message.Should().Contain(fault);
        }

        Check(Prized(finish, "once"), Priced()).HasErrors.Should().BeFalse("what is done once ends");
    }

    /// <summary>What a shop pays for the items of a round is yang of the round, with every payment on the way</summary>
    [Theory]
    [InlineData("yang 19903\nitem 1 potion", "", null)]
    [InlineData("yang 19904\nitem 1 potion", "", "gives 20001 yang, with what a shop pays for its items; Game:Quests:Limits:MaxYangDaily is 20000")]
    [InlineData("yang 20000\nitem 200 kept", "", null)]
    [InlineData("item 200 potion\nitem 7 other", "", "gives 20079 yang")]
    [InlineData("yang 19900\nitem 1 potion for ninja\nitem 1 other for sura", "", null)] // nobody gets both
    [InlineData("yang 19000", "pay early {\nitem 11 potion\n}\n", "gives 20067 yang")]
    [InlineData("take 5000 yang\nyang 19904\nitem 1 potion", "", "gives 20001 yang")] // what is taken is not taken off
    public void ADailyQuest_CountsWhatAShopPaysForItsItems(string finish, string before, string? fault)
    {
        var report = Check(Prized(finish, "daily \"Amanhã.\" | \"Tomorrow.\"").Replace("finish {", before + "finish {", StringComparison.Ordinal), Priced());

        if (fault is null) report.HasErrors.Should().BeFalse();
        else
        {
            var found = report.Faults.Should().ContainSingle(f => f.Severity == ContentFault.Error).Which;
            found.Code.Should().Be(QuestDefinitionChecks.PrizeWorthCode);
            found.Message.Should().Contain(fault);
        }
    }

    /// <summary>One piece used for two ways to the end, which differ only in what one class hands over: both are looked at, whichever is written first</summary>
    [Theory]
    [InlineData("same", "byclass")]
    [InlineData("byclass", "same")]
    public void OnePieceThatTakesAnotherItemOfOneClass_IsCheckedEachTime(string first, string second)
    {
        var script = Prized("take 1 same\nitem 1 potion", "repeats").Replace("start {", "piece prize(what) {\nfinish {\ntake 1 what\nitem 1 potion\n}\n}\nstart {", StringComparison.Ordinal)
            .Replace("if done {", $"if level > 60 {{\nprize({first})\n}}\nif level > 50 {{\nprize({second})\n}}\nif done {{", StringComparison.Ordinal);

        Check(script, Priced()).Faults.Should().ContainSingle(f => f.Code == QuestDefinitionChecks.PrizeWorthCode);
    }

    private static string Prized(string finish, string again) => Definition(finish, drops: true).Replace("from boss\n", $"from boss\n{again}\n", StringComparison.Ordinal)
        .Replace("item third = 3\n", "item third = 3\nitem potion = 11\nitem other = 12\nitem kept = 13\nitem dust = 14\nitem same = by class {\nwarrior 11\nninja 11\nsura 11\nshaman 11\n}\nitem byclass = by class {\nwarrior 11\nninja 11\nsura 11\nshaman 13\n}\n", StringComparison.Ordinal);

    private static Items Priced()
    {
        ItemData Of(uint id, uint price, uint anti = 0)
        {
            var item = Item(id, Stackable, anti);
            item.SellPrice = price;
            return item;
        }

        return new Items(Of(11, 500), Of(12, 500), Of(13, 500, (uint)EAntiFlags.SELL), Of(14, 2), Of(30028, 5000), Item(3));
    }

    [Fact]
    public void ADropWhoseTableLacksTheFlags_IsOnlyANote_TheServerBindsIt()
    {
        var report = Check(Definition("yang 10", drops: true), new Items(Item(30028, anti: (uint)(EAntiFlags.GIVE | EAntiFlags.SELL))));

        report.Faults.Should().ContainSingle(f => f.File == "q_one.quest" && f.Severity == ContentFault.Warning && f.Message.StartsWith("Note", StringComparison.Ordinal));
        report.HasErrors.Should().BeFalse();
        Check(Definition("yang 10", drops: true), new Items(Item(30028, anti: QuestDefinitionChecks.QuestPropertyMask))).Faults.Should().BeEmpty();
    }

    [Fact]
    public void AnItemOfARewardIsHeldToWhatOnePlaceHolds_AsForTheDungeonsPrize()
    {
        var report = Check(Definition("item 2 claw\nitem 200 second\nitem 100 third"),
            new Items(Item(30028), Item(2, Stackable), Item(3)), new QuestLimits { MaxItemCount = 1000 });

        report.Faults.Select(f => f.Message).Should().HaveCount(2).And.Contain(m => m.Contains("2 of item 30028,", StringComparison.Ordinal)).And.Contain(m => m.Contains("100 of item 3,", StringComparison.Ordinal));
    }

    [Fact]
    public void TheExperienceOfAReward_TheItemsNeverGiven_AndTheNpcsOfTheSystem_AreHeld()
    {
        Check(Definition("experience 2000000"), new Items()).Faults.Should().ContainSingle(f => f.Code == "over_limit");
        Check(Definition("item 1 second"), new Items(Item(2)), new QuestLimits { ItemsNeverGiven = [2] }).Faults.Should().ContainSingle(f => f.Code == "bad_value");
        Check(Definition("item 1 second"), new Items(Item(2, type: 0))).Faults.Should().ContainSingle(f => f.Message.Contains("money"));
        Check(Definition("yang 1"), new Items(), null, null, null, 20355).Faults.Should().ContainSingle(f => f.Pointer.StartsWith(", line 3,", StringComparison.Ordinal));
        Check(Definition("yang 1"), new Items(), new QuestLimits { NpcsNeverUsed = [20355] }).Faults.Should().ContainSingle(f => f.Pointer.StartsWith(", line 3,", StringComparison.Ordinal));
    }
}
