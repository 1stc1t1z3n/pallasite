using System.Text;
using AwesomeAssertions;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Monsters;
using Pallasite.Game.Content;
using Pallasite.Game.Extensions;
using Pallasite.Game.Periods;
using Pallasite.Game.Quest.Files;
using Pallasite.Game.Quest.Scripts;
using Xunit;

namespace Game.Tests;

/// <summary>Quests of a season (docs/design/quests/quest-language.md, 3.10): offered in a period of the realm's options, once in each, and over some days after it</summary>
public sealed class QuestPeriodTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("quest-period").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private const string Mode = "each time \"Já me ajudaste.\" | \"You helped me already.\"";

    private static readonly string Feast = $$"""
        // The Guard needs wax for the lanterns of the feast.
        quest feast_wax "As Lanternas" | "The Lanterns"

        npc guard = 20354
        npc captain = 20355
        monster wolf = 102
        item wax = 30028
        period feast = "halloween"

        start {
            from guard
            during feast and 3 days after otherwise "Só na festa." | "Only at the feast."
            {{Mode}}
            offer {
                guard: "Trazes-me cera?" | "Will you bring me wax?"
            }
        }

        step gather {
            goal lumps: bring 2 wax to guard "Cera" | "Wax"
            drop wax from wolf 100% up to 2 during feast
            note "Faltam {left:feast} de festa." | "The feast lasts {left:feast}." if feast is on

            on talk guard {
                pay candle {
                    yang 10
                }
                if done {
                    finish {
                        yang 100
                    }
                    guard: "Obrigado." | "Thank you."
                    stop
                }
                if feast is on {
                    guard: "Continuas?" | "Will you go on?"
                } else {
                    guard: "A festa acabou." | "The feast is over."
                }
                choose {
                    option "Desisto." | "I give up." {
                        go start
                    }
                    option "Sim." | "Yes." {
                        stop
                    }
                }
            }
        }
        """.ReplaceLineEndings("\n");

    private string Write(string name, string text)
    {
        var path = Path.Combine(_folder, name);
        File.WriteAllText(path, text.ReplaceLineEndings("\n"));
        return path;
    }

    private async Task<string> PlayAsync(string script, string commands, params string[] more)
    {
        await using var output = new StringWriter();
        var code = await QuestCheck.RunAsync([QuestPlayTool.Option, Write("feast_wax.quest", script), QuestPlayTool.CommandsOption, Write("commands.txt", commands), .. more], output, TestContext.Current.CancellationToken);
        var told = output.ToString().ReplaceLineEndings("\n");
        code.Should().Be(0, told);
        return told;
    }

    private const string ToThePrize = """
        kill wolf 2
        expect [drop] wax 2
        talk guard
        0
        """;

    /// <summary>The whole of it: offered, done once, silent until the next one, and then again with the payment on the way</summary>
    [Fact]
    public async Task ItIsOfferedInEachPeriod_AndPaidOnceInEachAsync()
    {
        var told = await PlayAsync(Feast, $"""
            talk guard
            0
            expect [step] gather
            expect The feast lasts 1440 h.
            {ToThePrize}
            expect [yang] +110
            expect [step] rest
            talk guard
            expect You helped me already.
            wait 2 days
            talk guard
            expect You helped me already.
            period feast over
            talk guard
            expect You helped me already.
            wait 300 days
            period feast on
            talk guard
            expect Will you bring me wax?
            0
            expect [saved] candle = 0
            {ToThePrize}
            expect [yang] +110
            talk guard
            expect You helped me already.
            """.Replace("[saved] candle", "[saved] paid_candle", StringComparison.Ordinal));
        told.Split("\n[yang] +110").Should().HaveCount(3);
    }

    /// <summary>Point 1: when he accepted, the payments that open and the step are one change of the saved state; giving up opens nothing in the same period</summary>
    [Fact]
    public async Task AcceptingIsOneChange_AndGivingUpOpensNothingAsync()
    {
        using var play = (await QuestPlay.StartAsync(Write("feast_wax.quest", Feast), new QuestPlayOptions(), 0, _ => { }, TestContext.Current.CancellationToken))!;
        var changes = new List<(string State, int Round, int Paid)>();
        play.State.Changed += s => changes.Add((s.Name, s.GetFlag("round_at"), s.GetFlag("paid_candle")));

        (int Yang, int RoundAt) Accept()
        {
            changes.Clear();
            play.Talk("guard").Should().BeNull();
            play.Answer(0).Should().BeNull();
            var round = play.State.GetFlag("round_at");
            changes.Should().Equal([("gather", round, play.State.GetFlag("paid_candle"))], "a stop of the server between two changes would open the payment and not say in which period");
            var before = play.Holds.Yang;
            play.Talk("guard").Should().BeNull();
            return ((int)(play.Holds.Yang - before), round);
        }

        var (paid, first) = Accept();
        paid.Should().Be(10);
        play.Answer(0).Should().BeNull();
        play.State.Name.Should().Be("");
        play.State.GetFlag("round_at").Should().Be(first, "giving up forgets neither when he accepted nor what he was paid");
        play.Wait(TimeSpan.FromHours(1));

        Accept().Should().Be((0, first + 3600), "the same period: it was paid");
        play.Answer(0).Should().BeNull();

        play.Season("feast", "over").Should().BeNull();
        play.Season("feast", "on").Should().BeNull();
        Accept().Yang.Should().Be(10, "another period");
    }

    /// <summary>Point 2: what is answered is asked again at the moment of the answer, and the last second counts</summary>
    [Theory]
    [InlineData(0, "[step] gather")]
    [InlineData(1, "This is no longer available to you.")]
    public async Task APageThatIsLeftOpenOverTheEnd_BeginsNothingAsync(int more, string shows)
    {
        // the period of the dry run began a day ago and lasts 60 days from now
        var told = await PlayAsync(Feast, $"""
            wait 59 days
            wait 86398 seconds
            talk guard
            wait {more + 1} seconds
            0
            expect {shows}
            """);
        told.Contains("[saved] round_at", StringComparison.Ordinal).Should().Be(more == 0);
    }

    /// <summary>The same for a question of <c>on accept</c>: he has not begun before its answer</summary>
    [Theory]
    [InlineData(0, "[step] gather")]
    [InlineData(1, "This is no longer available to you.")]
    public async Task AQuestionOfOnAccept_IsNotPastTheDoorAsync(int more, string shows) =>
        await PlayAsync(Feast.Replace("""
            guard: "Trazes-me cera?" | "Will you bring me wax?"
                }
            """, """
            guard: "Trazes-me cera?" | "Will you bring me wax?"
                }
                on accept {
                    guard: "Juras?" | "Do you swear?"
                    choose {
                        option "Juro." | "I do." {
                            go gather
                        }
                        option "Não." | "No." {
                        }
                    }
                    go start
                }
            """, StringComparison.Ordinal), $"""
            wait 59 days
            wait 86398 seconds
            talk guard
            0
            expect Do you swear?
            wait {more + 1} seconds
            0
            expect {shows}
            """);

    /// <summary>The period closes the door and not the room: he hands in what he has. After the days of grace he is out of it, and his bag is as it was</summary>
    [Fact]
    public async Task WhoIsInTheMiddle_HasTheDaysAfterItAsync()
    {
        const string Begun = """
            talk guard
            0
            kill wolf 1
            expect [drop] wax 1
            period feast over

            """;
        (await PlayAsync(Feast, Begun + """
            kill wolf 5
            talk guard
            0
            expect The feast is over.
            1
            wait 2 days
            bag wax 1
            talk guard
            0
            expect [yang] +100
            """)).Split("[drop]").Should().HaveCount(3, "nothing falls after the end: one in the file, one that fell");

        await PlayAsync(Feast, Begun + """
            wait 3 days
            expect [step] none
            expect The time of this quest is over: The Lanterns. What you gathered stays with you.
            state
            expect [bag] wax 1
            talk guard
            expect Only at the feast.
            period feast on
            talk guard
            0
            expect [step] gather
            """);

        await PlayAsync(Feast, Begun + """
            logout
            wait 3 days
            login
            expect [step] none
            """);

        // the time is over and nothing has looked at it yet: what he does next finds it so
        using var play = (await QuestPlay.StartAsync(Write("feast_wax.quest", Feast), new QuestPlayOptions(), 0, _ => { }, TestContext.Current.CancellationToken))!;
        play.Talk("guard");
        play.Answer(0);
        play.Put("wax", 2);
        play.Season("feast", "over");
        play.Wait(TimeSpan.FromDays(3) - TimeSpan.FromSeconds(2));
        play.Talk("guard").Should().BeNull();
        play.Options.Should().HaveCount(2, "he asks for the wax");
        play.PassUnseen(TimeSpan.FromSeconds(5));
        var had = play.Holds;
        play.Answer(0);
        play.Holds.Bag.Should().Equal(had.Bag, "the time is looked at before anything is taken or paid");
        play.Holds.Yang.Should().Be(had.Yang);
        play.Wait(TimeSpan.Zero);
        play.State.Name.Should().Be("");
    }

    /// <summary>The last kill and the end: what an event asks comes from one reading, so a kill in time ends its goal, and one after the days of grace does not</summary>
    [Fact]
    public async Task AKillCountsByTheMomentItHappenedAsync()
    {
        var script = Feast.Replace("goal lumps: bring 2 wax to guard \"Cera\" | \"Wax\"", "goal wolves: kill 2 wolf \"Lobos\" | \"Wolves\"", StringComparison.Ordinal);
        using var play = (await QuestPlay.StartAsync(Write("feast_wax.quest", script), new QuestPlayOptions(), 0, _ => { }, TestContext.Current.CancellationToken))!;
        play.Talk("guard");
        play.Answer(0);
        play.Season("feast", "over");
        play.Kill("wolf", 1);
        play.State.GetFlag("wolves").Should().Be(1, "after the end it still counts");
        play.PassUnseen(TimeSpan.FromDays(3));
        play.Kill("wolf", 1);
        (play.State.Name, play.State.GetFlag("wolves")).Should().Be(("", 1), "after the days of grace nothing does");
    }

    /// <summary>He did it, or was in it, before the script said <c>each time</c>: nothing opens again in the period that is on</summary>
    [Theory]
    [InlineData("done", "rest")]
    [InlineData("gather", "gather")]
    public async Task WhatWasSavedBeforeItSaidEachTime_CountsInThisPeriodAsync(string saved, string state)
    {
        using var play = (await QuestPlay.StartAsync(Write("feast_wax.quest", Feast), new QuestPlayOptions(), 0, _ => { }, TestContext.Current.CancellationToken))!;
        play.ComeIn([new QuestStateData("feast_wax", saved, [new("paid_candle", 1)])]);
        play.State.Name.Should().Be(state);
        play.Shown("round_at", play.State.GetFlag("round_at")).Should().Be("in this period");
        if (saved == "done") play.Talk("guard");
        play.Pages.LastOrDefault("").Contains("You helped me already.", StringComparison.Ordinal).Should().Be(saved == "done");
        play.Season("feast", "over");
        play.Wait(TimeSpan.FromDays(4));
        play.Season("feast", "on");
        play.Talk("guard");
        play.Answer(0);
        play.State.GetFlag("paid_candle").Should().Be(0, "the next one is another round");
    }

    /// <summary>He gave up before the script said <c>each time</c>: he may begin again, and what he was paid on the way is not paid again before the next period</summary>
    [Fact]
    public async Task WhoGaveUpBeforeItSaidEachTime_BeginsAgainAndIsNotPaidTwiceAsync()
    {
        using var play = (await QuestPlay.StartAsync(Write("feast_wax.quest", Feast), new QuestPlayOptions(), 0, _ => { }, TestContext.Current.CancellationToken))!;
        play.ComeIn([new QuestStateData("feast_wax", "", [new("paid_candle", 1)])]);
        play.Shown("round_at", play.State.GetFlag("round_at")).Should().Be("in this period");

        long Accept()
        {
            var before = play.Holds.Yang;
            play.Talk("guard").Should().BeNull();
            play.Answer(0).Should().BeNull();
            play.State.Name.Should().Be("gather");
            play.Talk("guard").Should().BeNull();
            return play.Holds.Yang - before;
        }

        Accept().Should().Be(0, "he was paid in the period that is on");
        play.Answer(0).Should().BeNull();
        play.Season("feast", "over").Should().BeNull();
        play.Season("feast", "on").Should().BeNull();
        Accept().Should().Be(10, "another period");
    }

    /// <summary>A step that the script does not have any more begins the quest again, and he keeps the period he was paid in</summary>
    [Fact]
    public async Task AStepThatIsGone_DoesNotOpenThePaymentAsync()
    {
        using var play = (await QuestPlay.StartAsync(Write("feast_wax.quest", Feast), new QuestPlayOptions(), 0, _ => { }, TestContext.Current.CancellationToken))!;
        play.Talk("guard");
        play.Answer(0);
        var round = play.State.GetFlag("round_at");
        play.Wait(TimeSpan.FromHours(1));
        play.ComeIn([new QuestStateData("feast_wax", "an_old_step", [new("paid_candle", 1), new("round_at", round)])]);
        (play.State.Name, play.State.GetFlag("round_at")).Should().Be(("", round));
        play.Talk("guard");
        play.Answer(0);
        play.State.GetFlag("paid_candle").Should().Be(1);
    }

    [Fact]
    public async Task ADailyQuest_IsOfEachDayOfTheFeastAsync() =>
        await PlayAsync(Feast.Replace(Mode, "daily \"Amanhã.\" | \"Tomorrow.\"", StringComparison.Ordinal), $"""
            talk guard
            0
            {ToThePrize}
            expect [yang] +110
            talk guard
            expect Tomorrow.
            wait 1 day
            talk guard
            expect Will you bring me wax?
            0
            {ToThePrize}
            period feast over
            talk guard
            expect Only at the feast.
            """);

    /// <summary>Its line is there while the period is on, and again in the next one</summary>
    [Fact]
    public async Task OneThatComesByItself_ComesWithThePeriodAsync()
    {
        var script = Feast.Replace("from guard\n", "by itself\n", StringComparison.Ordinal)
            .Replace(" otherwise \"Só na festa.\" | \"Only at the feast.\"", "", StringComparison.Ordinal).Replace(Mode, "each time", StringComparison.Ordinal).Replace("guard: \"Trazes-me", "tell \"Trazes-me", StringComparison.Ordinal);
        using var play = (await QuestPlay.StartAsync(Write("feast_wax.quest", script), new QuestPlayOptions(), 0, _ => { }, TestContext.Current.CancellationToken))!;
        play.Waiting.Should().Be("The Lanterns");
        play.Season("feast", "over");
        play.Waiting.Should().BeNull();
        play.Season("feast", "on");
        play.Letter().Should().BeNull();
        play.Answer(0);
        play.Put("wax", 2);
        play.Talk("guard");
        play.Answer(0);
        play.State.Name.Should().Be("rest");
        play.Waiting.Should().BeNull();
        play.Season("feast", "over");
        play.Season("feast", "on");
        play.Waiting.Should().Be("The Lanterns");
    }

    /// <summary>Every way: in the period, after it, after the days of grace and in the next one</summary>
    [Fact]
    public async Task EveryWay_GoesOverTheEndAsync()
    {
        await using var output = new StringWriter();
        (await QuestCheck.RunAsync([QuestPlayTool.Option, Write("feast_wax.quest", Feast), QuestPlayTool.AllWaysOption], output, TestContext.Current.CancellationToken)).Should().Be(0);
        output.ToString().Should().Contain("The feast is over.").And.Contain("Only at the feast.").And.Contain("The time of this quest is over").And.Contain("You helped me already.").And.NotContain("! ");
    }

    // ---- what the check says

    private static ContentReport Read(string script, out QuestDefinition? quest)
    {
        var report = new ContentReport();
        quest = ScriptCompiler.Read("feast_wax.quest", Encoding.UTF8.GetBytes(script), report);
        return report;
    }

    [Theory]
    [InlineData("during feast and", "during fest and", "Did you mean 'feast'?")]
    [InlineData("during feast and 3 days after otherwise \"Só na festa.\" | \"Only at the feast.\"", "level 1", "'each time' needs a period")]
    [InlineData("from guard", "from guard\n    once", "only one of them")]
    [InlineData("from guard", "by itself", "outside its period")]
    [InlineData("2 during feast", "2 tradeable during feast", "Game:Periods:Drops")]
    [InlineData("if feast is on {", "if feast is over {", "'on' should stand here")]
    [InlineData("pay candle {", "pay candle {\n            bonus life 5", "'each time' out of 'start'")]
    [InlineData("npc captain = 20355", "saved round_at time", "is a word of the language")]
    [InlineData("period feast = \"halloween\"", "period feast = \" \"", "Game:Periods:Dates")]
    [InlineData("{left:feast}", "{left:feast|dias}", "takes no words")]
    public void AFaultIsSaid(string old, string wrong, string why)
    {
        Feast.Should().Contain(old);
        Read(Feast.Replace(old, wrong, StringComparison.Ordinal), out _).Faults.Where(f => f.Severity == ContentFault.Error).Should().Contain(f => f.Message.Contains(why, StringComparison.Ordinal));
    }

    [Fact]
    public void WhoCouldStayInItForGood_IsAWarning()
    {
        Read(Feast, out _).Faults.Should().BeEmpty();
        Read(Feast.Replace(" and 3 days after", "", StringComparison.Ordinal), out _).Faults.Should().ContainSingle().Which.Should().Match<ContentFault>(f => f.Severity == ContentFault.Warning && f.Message.Contains("only during a period"));
    }

    private sealed class Items(params ItemData[] all) : IItemManager
    {
        public ItemData? GetItem(uint id) => all.FirstOrDefault(i => i.Id == id);
        public bool TryGetItem(uint id, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out ItemData? itemData) => (itemData = GetItem(id)) is not null;
        public ItemData? GetItemByName(ReadOnlySpan<char> name) => null;
        public Task LoadAsync(CancellationToken token = default) => Task.CompletedTask;
        public ItemInstance CreateItem(ItemData proto, byte count = 1) => throw new NotSupportedException();
    }

    private static PeriodsOptions Periods(string name = "Halloween", string start = "2027-10-25 00:00", string end = "2027-11-02 00:00")
    {
        var periods = new PeriodsOptions();
        periods.Dates[name] = new PeriodDates { Start = start, End = end };
        return periods;
    }

    private static IEnumerable<string> Errors(string script, PeriodsOptions? periods = null, uint anti = 0) =>
        Faults(script, periods, anti).Where(f => f.Severity == ContentFault.Error).Select(f => f.Message);

    private static IReadOnlyList<ContentFault> Faults(string script, PeriodsOptions? periods = null, uint anti = 0, uint[]? ordinary = null, uint[]? sold = null)
    {
        var report = Read(script, out var quest);
        quest.Should().NotBeNull(string.Join("; ", report.Faults.Select(f => f.Message)));
        var items = new Items(new ItemData { Id = 30028, AntiFlags = anti, Type = 3 });
        QuestDefinitionChecks.Check(quest!, null, null, items, new QuestLimits { MaxDropPercent = 100 }, new HashSet<uint>(), report, ordinary: ordinary?.ToHashSet(), periods: periods, sold: sold?.ToHashSet());
        return [.. report.Faults];
    }

    private const uint Bound = QuestDefinitionChecks.QuestPropertyMask;

    private static string WithoutItsDrop
    {
        get
        {
            var script = Feast.Replace("    drop wax from wolf 100% up to 2 during feast\n", "", StringComparison.Ordinal);
            script.Should().NotContain("drop wax");
            return script;
        }
    }

    /// <summary>It only changes thing for thing</summary>
    private static string Exchange => WithoutItsDrop.Replace("pay candle {\n            yang 10\n        }\n", "", StringComparison.Ordinal).Replace("yang 100\n", "take 1 wax\n", StringComparison.Ordinal).Replace(Mode, "repeats", StringComparison.Ordinal);

    /// <summary>What an ordinary drop, a chest or a shop hands out can be gathered before the feast: a warning. What only the period drops cannot</summary>
    [Fact]
    public void AGoalItemThatIsThereAllYear_IsAWarning_WhereTheQuestComesBack()
    {
        string[] Warned(string script, PeriodsOptions? periods = null, uint[]? ordinary = null, uint[]? sold = null) =>
            [.. Faults(script, periods, Bound, ordinary, sold).Where(f => f.Code == "all_year_goal").Select(f => f.Severity)];

        Warned(WithoutItsDrop).Should().BeEmpty();
        Warned(WithoutItsDrop, ordinary: [30028]).Should().Equal(ContentFault.Warning);
        Warned(WithoutItsDrop, sold: [30028]).Should().Equal(ContentFault.Warning);
        Warned(Exchange, ordinary: [30028], sold: [30028]).Should().BeEmpty("it changes thing for thing");

        var periods = Periods();
        periods.Dates["easter"] = new PeriodDates { Start = "2027-03-25 00:00", End = "2027-04-02 00:00" };
        periods.Drops.Add(new PeriodDrop { Period = "halloween", Item = 30028, Chance = 1 });
        Warned(WithoutItsDrop, periods, ordinary: [30028]).Should().BeEmpty("it falls in this period, whatever the case of the name");
        periods.Drops[0].Period = "easter";
        Warned(WithoutItsDrop, periods, ordinary: [30028]).Should().Equal(ContentFault.Warning);
    }

    [Fact]
    public void APeriodTheRealmDoesNotHave_IsAFaultWithTheOnesItHas()
    {
        Errors(Feast, Periods()).Should().BeEmpty("a name is read without regard to case");
        Errors(Feast).Should().BeEmpty("without the options of a realm none is looked for");
        Errors(Feast, Periods("easter")).Should().ContainSingle().Which.Should().StartWith("The realm has no period 'halloween'. It has easter.");
        Errors(Feast, new PeriodsOptions()).Should().ContainSingle().Which.Should().Contain("It has none.");
    }

    /// <summary>Point 3: what is left counts at the next feast, so it is his own work</summary>
    [Fact]
    public void AnItemThatIsNotBound_IsNotAskedFor_WhereTheQuestComesBack()
    {
        var bought = WithoutItsDrop;
        Errors(Feast).Should().BeEmpty("the server binds what the quest itself drops");
        Errors(bought, anti: Bound).Should().BeEmpty("the table of the realm binds it");
        Errors(bought).Should().ContainSingle().Which.Should().Contain("is not bound (its flags lack DROP, SELL, GIVE, MYSHOP, SAFEBOX)").And.EndWith("table.");
        foreach (var way in new[] { EAntiFlags.GIVE, EAntiFlags.DROP, EAntiFlags.SELL, EAntiFlags.SAFEBOX, EAntiFlags.MYSHOP })
            Errors(bought, anti: Bound & ~(uint)way).Should().ContainSingle("every way out is closed, as for what a quest drops").Which.Should().Contain($"lack {way})");
        Errors(bought.Replace(Mode, "once", StringComparison.Ordinal)).Should().ContainSingle("he may begin again at the next one");
        Errors(bought.Replace(Mode, "once", StringComparison.Ordinal).Replace(" and 3 days after", "", StringComparison.Ordinal)).Should().BeEmpty("it is done once, for good");
        Errors(Exchange).Should().BeEmpty("it changes thing for thing, as the exchanges of the classic feasts");
    }

    /// <summary>Point 4: the limits of a daily quest, and in a period shorter than a day the part of them that it is of a day</summary>
    [Theory]
    [InlineData("2027-11-02 00:00", 20_000, true)]
    [InlineData("2027-11-02 00:00", 20_001, false)]
    [InlineData("2027-10-26 00:00", 20_000, true)]
    [InlineData("2027-10-25 06:00", 5_000, true)]
    [InlineData("2027-10-25 06:00", 5_001, false)]
    public void ARound_IsHeldToTheLimitsOfADay_OrToItsPartOfOne(string end, int yang, bool fits)
    {
        var script = Feast.Replace("yang 100\n", $"yang {yang - 10}\n", StringComparison.Ordinal);
        var errors = Errors(script, Periods(end: end)).ToArray();
        errors.Should().HaveCount(fits ? 0 : 1);
        if (fits) return;
        errors[0].Should().Contain($"gives {yang} yang").And.Contain("MaxYangDaily is 20000");
        Errors(script.Replace(Mode, "daily \"Amanhã.\" | \"Tomorrow.\"", StringComparison.Ordinal), Periods(end: end)).Any().Should().Be(yang > 20_000, "never looser than a daily one");
    }

    [Fact]
    public void TheExperienceOfARound_ShrinksToo()
    {
        var script = Feast.Replace("yang 100\n", "experience 3% of missing\n", StringComparison.Ordinal);
        Errors(script, Periods()).Should().BeEmpty();
        Errors(script, Periods(end: "2027-10-25 06:00")).Should().ContainSingle().Which.Should().Contain("MaxExperiencePercentDaily is 10, and for a period of 6 h its part of a day is 2.");
    }

    /// <summary><c>--check-quests</c> reads the periods from the settings of the realm, when it is given them</summary>
    [Fact]
    public async Task TheCheckReadsThePeriodsOfTheSettingsAsync()
    {
        var folder = Directory.CreateDirectory(Path.Combine(_folder, "quests")).FullName;
        await File.WriteAllTextAsync(Path.Combine(folder, "feast_wax.quest"), Feast.Replace("100% up", "50% up", StringComparison.Ordinal), TestContext.Current.CancellationToken);

        (await CheckAsync(null)).Code.Should().Be(0);
        (await CheckAsync("""{ "Game": { "Periods": { "Dates": { "halloween": { "Start": "2027-10-25 00:00", "End": "2027-11-02 00:00" } } } } }""")).Code.Should().Be(0);
        var (code, told) = await CheckAsync("""{ "Game": { "Periods": { "Dates": { "easter": { "Start": "2027-03-25 00:00", "End": "2027-04-02 00:00" } } } } }""");
        code.Should().Be(1);
        told.Should().Contain("It has easter.").And.Contain("line 8");
        (await CheckAsync("""{ "Game": { "Periods": { "Dates": { "halloween": { "Start": "2027-10-25", "End": "2027-11-02 00:00" } } } } }""")).Told.Should().Contain("Game:Periods:Dates:halloween");

        async Task<(int? Code, string Told)> CheckAsync(string? settings)
        {
            await using var output = new StringWriter();
            var args = settings is null ? new[] { QuestCheck.Option, folder, "--text" } : [QuestCheck.Option, folder, "--text", "--config", Write("settings.json", settings)];
            return (await QuestCheck.RunAsync(args, output, TestContext.Current.CancellationToken), output.ToString());
        }
    }

    [Fact]
    public async Task ItIsDescribedAsync()
    {
        await using var output = new StringWriter();
        await QuestCheck.RunAsync([ScriptTools.DescribeOption, Write("feast_wax.quest", Feast), "--language", "en", "--texts"], output, TestContext.Current.CancellationToken);
        output.ToString().Should().Contain("during 'halloween' and 72 h after, once in each").And.Contain("Only at the feast.").And.Contain("each time: You helped me already.").And.Contain("during 'halloween'\n".TrimEnd());
    }
}
