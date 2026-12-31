using System.Text;
using AwesomeAssertions;
using Pallasite.Game.Content;
using Pallasite.Game.Extensions;
using Pallasite.Game.Quest.Files;
using Pallasite.Game.Quest.Scripts;
using Xunit;

namespace Game.Tests;

/// <summary><c>hunts</c>: an item gives one of a list of hunts, with a prize that is drawn when it is used, saved, and told when it is paid</summary>
public sealed class QuestBooksTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("quest-books").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private static readonly string Books = """
        // Two books.
        quest books "Livro de Missão" | "Mission Book"

        item easy = 50307
        item normal = 50308
        item potion = 27001
        item claw = 30028
        monster dog = 101
        monster wolf = 102
        monster boar = 108

        start {
            on use easy, normal
            level 5 otherwise "Cresce." | "Grow up."
            repeats
        }

        hunts easy alone {
            kill 2 dog
            kill 1 wolf "Lobo" | "Wolf" and 2 dog
            kill 1 boar
            finish {
                pick 2, or all 10% {
                    experience 5000 or 10000 or 20000 or 30000 or 65000
                    yang 4000 or 6000 or 8000 or 12000 or 18000
                    item 1 claw or 5 potion
                }
            }
        }

        hunts normal {
            kill 1 boar
            finish {
                yang 77
            }
        }
        """.ReplaceLineEndings("\n");

    private static (ScriptDefinition? Script, string[] Faults) Compile(string script)
    {
        var report = new ContentReport();
        var quest = ScriptCompiler.Read("books.quest", Encoding.UTF8.GetBytes(script), report);
        return (quest?.Script, [.. report.Faults.Select(f => f.Message)]);
    }

    private static ScriptPick Pick => Compile(Books).Script!.Books[0].Pay.Pick!;

    private async Task<QuestPlay> StartAsync(List<string>? told = null, string? script = null)
    {
        var path = Path.Combine(_folder, "books.quest");
        await File.WriteAllTextAsync(path, script ?? Books, TestContext.Current.CancellationToken);
        var play = (await QuestPlay.StartAsync(path, new QuestPlayOptions { Level = 50 }, 0, line => told?.Add(line), TestContext.Current.CancellationToken))!;
        play.Put("easy", 3);
        play.Put("normal", 1);
        return play;
    }

    [Fact]
    public void AList_IsReadWhole()
    {
        var (script, faults) = Compile(Books);

        faults.Should().BeEmpty();
        script!.Books.Select(b => (b.Item, b.Name, string.Join(",", b.Steps.Select(s => script.Steps[s].Name)))).Should().Equal(
            (50307u, "easy", "hunt_easy_dog,hunt_easy_wolf,hunt_easy_boar"), (50308u, "normal", "hunt_normal_boar"));
        script.Steps.Select(s => s.Goals.TrueForAll(g => g.Alone)).Should().Equal(true, true, true, false);
        script.Steps[1].Goals.Select(g => (g.Flag, g.Count)).Should().Equal(("killed", 1), ("killed_2", 2));
        ScriptTools.Describe(script, pt: false, new Pallasite.Game.Quest.GameMarkNames(null, null)).Should()
            .Contain("easy: 3 hunts, about 18200 experience and 6720 yang, an item 7 times in 10").And
            .Contain("Prize: 2 of [5000 or 10000 or 20000 or 30000 or 65000 experience; 4000 or 6000 or 8000 or 12000 or 18000 yang; 1 claw (30028) or 5 potion (27001)], or all of it 10%").And
            .Contain("normal: 1 hunts\n");
        ScriptTools.Format(Books + "\n").Should().Be(Books + "\n");
    }

    [Theory]
    [InlineData("on use easy, normal", "on use easy", "nothing gives the 'hunts normal': write 'on use normal' in 'start'.")]
    [InlineData("hunts normal {", "hunts potion {", "'on use normal' begins a hunt, and there is no 'hunts normal' to draw it from.")]
    [InlineData("hunts normal {", "hunts easy {", "there is a 'hunts easy' already.")]
    [InlineData("pick 2,", "pick 3,", "'pick 3' draws from more than 3 parts, and there are 3. What he always gets needs no 'pick'.")]
    [InlineData("yang 4000", "experience 4000", "'experience' is there twice.")]
    [InlineData("yang 4000 or 6000", "horse level 1", "'horse' cannot stand in 'pick'. There are 'experience', 'yang' and 'item'.")]
    [InlineData("yang 77", "yang 77\n        pick 1 {\n            yang 5\n            experience 5\n        }", "a 'finish' with a 'pick' holds nothing else: put the whole prize in it.")]
    [InlineData("yang 77", "take 1 claw", "'take' cannot stand in the prize of a hunt.")]
    [InlineData("kill 2 dog\n", "kill 2 dog\n    kill 5 dog and 1 boar\n", "another hunt of this list begins with 'dog', and he is saved in it by that name.")]
    [InlineData("and 2 dog", "and 2 wolf", "'wolf' is in this hunt already.")]
    [InlineData("and 2 dog", "and 2 dog and 3 boar", "a hunt asks for two kinds of monster at most.")]
    [InlineData("kill 2 dog\n", "talk dog\n", "'talk' cannot stand in 'hunts'.")]
    [InlineData("    finish {\n        yang 77\n    }\n", "", "the list has no 'finish', which says what each of its hunts pays.")]
    [InlineData("hunts normal {", "saved x number 0 to 3\n\nhunts normal {", "a quest of hunts remembers by itself which one he is in, so it has no 'saved'.")]
    [InlineData("hunts normal {", "step more {\n    goal more: kill 1 dog \"A\" | \"B\"\n\n    on done {\n        finish {\n        }\n    }\n}\n\nhunts normal {", "a quest with 'hunts' has nothing else to do: no 'step' and no 'hunt'.")]
    [InlineData("hunts normal {", "step more {\n    goal more: kill 1 dog \"A\" | \"B\"\n\n    on done {\n        finish {\n            pick 1 {\n                yang 1\n                experience 1\n            }\n        }\n    }\n}\n\nhunts normal {", "'pick' stands in the 'finish' of 'hunts': there the prize is drawn once, when the item is used, and saved.")]
    public void WhatAListCannotBe_IsSaid(string from, string to, string fault)
    {
        Books.Should().Contain(from);
        Compile(Books.Replace(from, to, StringComparison.Ordinal)).Faults.Should().Contain(f => f.Contains(fault, StringComparison.Ordinal));
    }

    [Fact]
    public void AScript_Has64Hunts_InAllItsListsTogether()
    {
        string Many(int count) => string.Concat(Enumerable.Range(1, count).Select(n => $"monster m{n} = {200 + n}\n")) + "\nhunts normal {\n" + string.Concat(Enumerable.Range(1, count).Select(n => $"    kill 1 m{n}\n"));
        string With(int count) => Books.Replace("\nhunts normal {\n", "\n" + Many(count), StringComparison.Ordinal);

        Compile(With(60)).Faults.Should().BeEmpty();
        Compile(With(61)).Faults.Should().ContainSingle().Which.Should().Be("a quest has 64 hunts at most, in all its lists together.");
    }

    /// <summary>Over a row of saved numbers each pair of parts, each alternative and the whole prize come as often as they should, and the row has the average that the description tells</summary>
    [Fact]
    public void ThePrize_ComesAsOftenAsItShould()
    {
        const int Rolls = 100_000;
        var pick = Pick;
        var prizes = Enumerable.Range(1, Rolls).Select(pick.Of).ToArray();

        double Part(Func<RewardDef, bool> of) => prizes.Count(of) / (double)Rolls;
        Part(p => p.Experience > 0 && p.Yang > 0 && p.Items.Length == 0).Should().BeApproximately(0.3, 0.01);
        Part(p => p.Experience > 0 && p.Yang == 0 && p.Items.Length == 1).Should().BeApproximately(0.3, 0.01);
        Part(p => p.Experience == 0 && p.Yang > 0 && p.Items.Length == 1).Should().BeApproximately(0.3, 0.01);
        Part(p => p.Experience > 0 && p.Yang > 0 && p.Items.Length == 1).Should().BeApproximately(0.1, 0.01);
        foreach (var experience in new uint[] { 5000, 10000, 20000, 30000, 65000 }) Part(p => p.Experience == experience).Should().BeApproximately(0.14, 0.01);
        foreach (var yang in new uint[] { 4000, 6000, 8000, 12000, 18000 }) Part(p => p.Yang == yang).Should().BeApproximately(0.14, 0.01);
        Part(p => p.Items is [{ Item: 30028, Count: 1 }]).Should().BeApproximately(0.35, 0.01);
        Part(p => p.Items is [{ Item: 27001, Count: 5 }]).Should().BeApproximately(0.35, 0.01);

        var (e, y, i) = pick.Average();
        (e, y, Math.Round(i, 6)).Should().Be((18200.0, 6720.0, 0.7));
        prizes.Average(p => p.Experience).Should().BeApproximately(e, e * 0.02);
        prizes.Average(p => p.Yang).Should().BeApproximately(y, y * 0.02);
        pick.Most(p => p.Yang).Should().Be(18000);
        (pick with { All = 0 }).Most(p => p.Items.Length + p.Yang).Should().Be(18001);
    }

    /// <summary>A number that was saved pays the same prize after an update, so what comes out of it does not change</summary>
    [Fact]
    public void ASavedNumber_KeepsItsPrize() =>
        Enumerable.Range(1, 6).Select(Pick.Of).Select(p => $"{p.Experience}/{p.Yang}/{string.Join(",", p.Items.Select(i => i.Item))}").Should().Equal("10000/4000/", "65000/0/30028", "20000/0/30028", "0/8000/27001", "0/18000/27001", "0/8000/30028");

    /// <summary>The hunt and the number of its prize are drawn once, in the write that takes the item; each hunt of the list can come</summary>
    [Fact]
    public async Task TheItem_GivesAHuntOfItsList_AndOnlyOneAtATimeAsync()
    {
        foreach (var (drawn, step) in new[] { (1, "hunt_easy_dog"), (2, "hunt_easy_wolf"), (3, "hunt_easy_boar") })
        {
            var told = new List<string>();
            using var play = await StartAsync(told);
            play.Dice.Laid.Enqueue(drawn);
            play.Dice.Laid.Enqueue(5);

            play.Use("easy").Should().BeNull();

            (play.State.Name, play.State.GetFlag(ScriptPick.Roll), play.Bag[50307]).Should().Be((step, 5, 2));
            if (drawn == 2) told.Should().Contain(t => t.StartsWith("[chat] ", StringComparison.Ordinal) && t.Contains("1 Wolf and 2 ", StringComparison.Ordinal));

            foreach (var other in new[] { "easy", "normal" })
            {
                told.Clear();
                play.Use(other);
                told.Should().Equal("[chat] You have a quest already. Finish it or give it up first.");
            }

            (play.State.Name, play.State.GetFlag(ScriptPick.Roll), play.Bag[50307], play.Bag[50308]).Should().Be((step, 5, 2, 1), "the second one is kept, and nothing is drawn again");
        }
    }

    /// <summary>The last kill with a full bag: the prize waits, whatever he does meanwhile it is the same one, and it is paid once. Nothing tells what it is before</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task APrizeThatHasNoRoom_Waits_AndIsPaidOnceAsync(bool byLogin)
    {
        var roll = Enumerable.Range(1, 1000).First(r => Pick.Of(r) is { Experience: > 0, Yang: > 0, Items.Length: 1 });
        var prize = Pick.Of(roll);
        var told = new List<string>();
        using var play = await StartAsync(told);
        play.Dice.Laid.Enqueue(3);
        play.Dice.Laid.Enqueue(roll);
        play.Use("easy").Should().BeNull();
        play.FillBag().Should().BeNull();
        var before = play.Holds;
        told.Clear();

        play.Kill("boar", 1).Should().BeNull();
        play.GoAway();
        play.ComeBack();
        play.Letter().Should().BeNull();

        play.State.Name.Should().Be("hunt_easy_boar", "the hunt stays open until it is paid");
        play.State.GetFlag(ScriptPick.Roll).Should().Be(roll);
        (play.Holds.Yang, play.Holds.Experience).Should().Be((before.Yang, before.Experience), "all of it or nothing");
        told.Where(t => t.StartsWith("[chat]", StringComparison.Ordinal)).Distinct().Should().ContainSingle().Which.Should().Contain("The prize of the quest waits for you");
        var read = string.Join("\n", told.Concat(play.Pages));
        foreach (var secret in new[] { prize.Yang, prize.Experience, prize.Items[0].Item, (uint)roll }) read.Should().NotContain(secret.ToString(System.Globalization.CultureInfo.InvariantCulture));
        play.Pages[^1].Should().Contain("The prize is still waiting for you.");
        play.Close();

        play.EmptyBag();
        if (byLogin)
        {
            play.GoAway();
            play.ComeBack();
        }
        else play.Letter();

        play.State.Name.Should().Be("");
        play.State.Flags.Values.Should().OnlyContain(v => v == 0);
        play.Holds.Yang.Should().Be(before.Yang + prize.Yang);
        play.Bag[prize.Items[0].Item].Should().Be(prize.Items[0].Count);
        var paid = play.Holds;
        play.Letter();
        play.GoAway();
        play.ComeBack();
        play.Holds.Yang.Should().Be(paid.Yang, "it was paid once");
    }

    /// <summary>More yang than he may hold is said with the same words as a full bag: which one it is would tell him what the prize is</summary>
    [Fact]
    public async Task APrizeWithTooMuchYang_WaitsWithTheSameWordsAsync()
    {
        var told = new List<string>();
        using var play = await StartAsync(told);
        play.Dice.Laid.Enqueue(3);
        play.Dice.Laid.Enqueue(Enumerable.Range(1, 1000).First(r => Pick.Of(r) is { Experience: > 0, Yang: > 0, Items.Length: 0 }));
        play.Use("easy");
        play.SetYang((uint)Pallasite.Game.YangLimit.Max);
        told.Clear();

        play.Kill("boar", 1);

        play.State.Name.Should().Be("hunt_easy_boar");
        told.Should().Contain(t => t.StartsWith("[chat] The prize of the quest waits for you: you cannot take it now.", StringComparison.Ordinal));
        play.SetYang(0);
        play.Letter();
        play.State.Name.Should().Be("");
    }

    /// <summary>Asked twice, and closing either window goes on; then the item is lost and the next one begins at once</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HeGivesAHuntUp_AskedTwiceAsync(bool waits)
    {
        var told = new List<string>();
        using var play = await StartAsync(told);
        play.Dice.Laid.Enqueue(3);
        play.Dice.Laid.Enqueue(Enumerable.Range(1, 1000).First(r => Pick.Of(r).Items.Length > 0));
        play.Use("easy");
        if (waits)
        {
            play.FillBag();
            play.Kill("boar", 1);
        }

        foreach (var answers in new[] { new[] { 1 }, [0, 1], [], [0] })
        {
            play.Letter().Should().BeNull();
            play.Options.Should().Equal("Give up", "Go on");
            foreach (var answer in answers) play.Answer(answer).Should().BeNull();
            if (answers is [0] or [0, 1]) play.Pages.Should().Contain(p => p.Contains("You also lose the prize", StringComparison.Ordinal) == waits && p.Contains("You lose the quest", StringComparison.Ordinal));
            play.Close();
            play.State.Name.Should().Be("hunt_easy_boar");
        }

        play.Letter();
        play.Answer(0);
        play.Answer(0).Should().BeNull();

        play.State.Name.Should().Be("");
        play.State.Flags.Values.Should().OnlyContain(v => v == 0);
        play.Pages[^1].Should().Contain("You gave the quest up.");
        play.Bag.Should().NotContainKeys(30028u, 27001u);
        play.EmptyBag();
        play.Put("easy", 1);
        play.Use("easy").Should().BeNull();
        play.State.Name.Should().StartWith("hunt_easy_");
    }

    /// <summary>He reads the question while the last monster falls: what he was not told is not given up</summary>
    [Fact]
    public async Task AHuntThatEndsWhileHeIsAsked_IsNotGivenUpAsync()
    {
        using var play = await StartAsync();
        play.Dice.Laid.Enqueue(3);
        play.Dice.Laid.Enqueue(Enumerable.Range(1, 1000).First(r => Pick.Of(r).Items.Length > 0));
        play.Use("easy");
        play.FillBag();
        play.Letter();
        play.Answer(0);
        play.State.SetFlag(ScriptHunt.Killed, 1);

        play.Answer(0);

        play.State.Name.Should().Be("hunt_easy_boar");
    }

    /// <summary>The window of an offer shows what the quest pays, when there is one answer. A prize that is drawn is not told there, before or after the draw</summary>
    [Theory]
    [InlineData("pick 1 {\n                    yang 4000 or 6000\n                    experience 5000\n                }", false)]
    [InlineData("yang 77", true)]
    public async Task ADrawnPrize_IsNotInTheWindowAsync(string pays, bool told)
    {
        using var play = await StartAsync(script: $$"""
            // One book.
            quest books "Livro" | "Book"

            item easy = 50307
            item normal = 50308
            monster boar = 108

            start {
                on use easy
                repeats
            }

            hunts easy {
                kill 1 boar
                finish {
                    {{pays}}
                }
            }
            """.ReplaceLineEndings("\n"));
        var quest = play.Player.Quests.Values.OfType<ScriptQuest>().Single();
        (quest.PrizeTold is not null).Should().Be(told);

        play.Use("easy").Should().BeNull();

        play.State.Name.Should().Be("hunt_easy_boar");
        (quest.PrizeTold is not null).Should().Be(told);
    }

    [Fact]
    public async Task APrizeWithoutAPick_IsPaidAsync()
    {
        using var play = await StartAsync();
        play.Use("normal").Should().BeNull();
        var yang = play.Holds.Yang;

        play.Kill("boar", 1).Should().BeNull();

        (play.State.Name, play.Holds.Yang).Should().Be(("", yang + 77));
    }

    /// <summary>The checks see the highest prize that may come and every item that may be in it</summary>
    [Theory]
    [InlineData("", 100000u, null)]
    [InlineData("", 18000u, null)]
    [InlineData("", 17999u, "The reward gives 18000 yang; Game:Quests:Limits:MaxYang is 17999.")]
    [InlineData("priced", 18049u, null)] // five potions at the shop: 48.5
    [InlineData("priced", 18048u, "Each item used gives 18049 yang, with what a shop pays for its items; Game:Quests:Limits:MaxYang is 18048. Give less, or an item that no shop buys.")]
    [InlineData("again", 100000u, "'books' can be done again and gives item 50307")]
    [InlineData("", 100000u, "The reward gives 18000 yang; Game:Quests:Limits:MaxYangRepeating is 17999.", 17999u)] // the book 'repeats'
    [InlineData("priced", 100000u, "Each item used gives 18049 yang, with what a shop pays for its items; Game:Quests:Limits:MaxYangRepeating is 18048.", 18048u)]
    public void TheChecks_SeeTheHighestPrize(string how, uint maxYang, string? fault, uint? repeating = null)
    {
        var report = new ContentReport();
        var quest = ScriptCompiler.Read("books.quest", Encoding.UTF8.GetBytes(how == "again" ? Books.Replace("or 5 potion", "or 1 easy", StringComparison.Ordinal) : Books), report)!;
        var items = new QuestDefinitionChecksTests.Items([.. new uint[] { 50307, 50308, 30028 }.Select(i => new Pallasite.API.Core.Models.ItemData { Id = i, Type = 3 }),
            new Pallasite.API.Core.Models.ItemData { Id = 27001, Type = 3, SellPrice = how == "priced" ? 50u : 0u, Flags = (uint)Pallasite.Game.PlayerUtils.Inventory.StackableFlag }]);

        QuestDefinitionChecks.Check(quest, null, null, items, new QuestLimits { MaxYang = maxYang, MaxYangRepeating = repeating }, new HashSet<uint>(), report);
        QuestCheck.GivenAgain([quest], report);

        report.Faults.Where(f => f.Severity == ContentFault.Error).Select(f => f.Message).Should().HaveCount(fault is null ? 0 : 1).And.OnlyContain(m => m.StartsWith(fault!, StringComparison.Ordinal));
    }

    /// <summary>A drawn prize is checked option by option: one in the middle of its line that is over a limit is a fault too</summary>
    [Theory]
    [InlineData("experience 5000 or 10000 or", "experience 5000 or 99000 or", "experience; Game:Quests:Limits:MaxExperienceRepeating is 70000.")]
    [InlineData("yang 4000 or 6000 or", "yang 4000 or 99000 or", "yang; Game:Quests:Limits:MaxYangRepeating is 20000.")]
    [InlineData("item 1 claw or 5 potion", "item 1 claw or 9 potion or 1 claw", "9 of an item; Game:Quests:Limits:MaxItemCount is 5.")]
    public void EachOptionOfADrawnPrize_IsHeldToTheLimits(string line, string instead, string fault)
    {
        var report = new ContentReport();
        var quest = ScriptCompiler.Read("books.quest", Encoding.UTF8.GetBytes(Books.Replace(line, instead, StringComparison.Ordinal)), report)!;
        var items = new QuestDefinitionChecksTests.Items([.. new uint[] { 50307, 50308, 27001, 30028 }.Select(i => new Pallasite.API.Core.Models.ItemData { Id = i, Type = 3, Flags = (uint)Pallasite.Game.PlayerUtils.Inventory.StackableFlag })]);

        QuestDefinitionChecks.Check(quest, null, null, items, new QuestLimits { MaxExperienceRepeating = 70_000, MaxYangRepeating = 20_000, MaxItemCount = 5 }, new HashSet<uint>(), report);

        report.Faults.Should().ContainSingle(f => f.Severity == ContentFault.Error).Which.Message.Should().Contain(fault);
    }

    [Fact]
    public async Task EveryWay_ReachesEachHuntAsync()
    {
        var path = Path.Combine(_folder, "books.quest");
        await File.WriteAllTextAsync(path, Books, TestContext.Current.CancellationToken);
        await using var output = new StringWriter();

        var code = await QuestCheck.RunAsync([QuestPlayTool.Option, path, "--all-ways"], output, TestContext.Current.CancellationToken);

        code.Should().Be(0, output.ToString());
    }
}
