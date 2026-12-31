using System.Diagnostics;
using System.Text;
using AwesomeAssertions;
using NSubstitute;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.World;
using Pallasite.Game.Content;
using Pallasite.Game.Extensions;
using Pallasite.Game.Quest;
using Pallasite.Game.Quest.Files;
using Pallasite.Game.Quest.Scripts;
using Xunit;

#pragma warning disable CA5394 // the noise of the fuzz test: the same every time
#pragma warning disable CA1062 // the parameters of the theories

namespace Game.Tests;

/// <summary>The quest language (docs/design/quests/quest-language.md): what is read, what is refused and in which words, and what an event asks of the memory</summary>
public sealed class QuestScriptTests
{
    private const string LongText = "\"Abate todos os lobos que vires " + Fifty + Fifty + Fifty + Fifty + Fifty + Fifty + Fifty + Fifty + Fifty + Fifty + Fifty + "e fica aqui..................." + "\"";
    private const string Fifty = "e depois volta outra vez a falar comigo na praça, ";

    private static readonly string Good = """
        // The Captain asks for wolves.
        quest hunt "A Caçada" | "The Hunt"

        npc captain = 20355
        npc smith = 20016
        monster wolf = 102, 103
        item potion = 27001

        saved tries number 0 to 9
        saved way one of force = 1, bait = 2

        text wait = "Eu espero." | "I can wait."

        start {
            from captain
            level 5
            offer {
                captain: "Abate lobos." | "Slay wolves."
            }
        }

        step field {
            goal wolves: kill 10 wolf "Lobos" | "Wolves"
            back to captain "Voltar" | "Go back"

            on talk captain {
                if not done {
                    captain: "Faltam {left:wolves}." | "{left:wolves} left."
                    stop
                }
                captain: "Queres já o prémio?" | "Do you want the prize now?"
                choose {
                    option "Quero." | "I do." {
                        finish {
                            experience 100
                            item 2 potion
                        }
                        captain: "Toma." | "Here."
                    }
                    option "Depois." | "Later." {
                        captain: wait
                    }
                }
            }
        }
        """.ReplaceLineEndings("\n");

    /// <summary>A script of content/quests</summary>
    internal static ScriptDefinition Shipped(string id) => Compile(File.ReadAllText(Path.Combine(Repository(), "content", "quests", $"{id}.quest")), $"{id}.quest").Quest!.Script!;

    private static (QuestDefinition? Quest, string[] Faults) Compile(string script, string file = "hunt.quest")
    {
        var report = new ContentReport();
        var quest = ScriptCompiler.Read(file, Encoding.UTF8.GetBytes(script), report);
        return (quest, report.Faults.Count == 0 ? [] : report.ToText().Split('\n'));
    }

    /// <summary>The server keeps rows of its own among the quest states, such as the wait of a player who logged out dead</summary>
    [Theory]
    [InlineData("quest hunt", "quest _dead_logout", "_dead_logout.quest", "does not begin with '_'.")]
    [InlineData("saved tries", "saved _until", "hunt.quest", "belong to the server.")]
    public void ANameOfTheServersOwn_IsRefused(string from, string to, string file, string why) =>
        Compile(Good.Replace(from, to, StringComparison.Ordinal), file).Faults.Should().Contain(f => f.EndsWith(why, StringComparison.Ordinal));

    [Fact]
    public void AGoodScript_IsReadWhole()
    {
        var (quest, faults) = Compile(Good);

        faults.Should().BeEmpty();
        quest!.Id.Should().Be("hunt");
        quest.KillIds.Should().Equal(102u, 103u);
        var script = quest.Script!;
        (script.Names[script.From][0], script.MinLevel).Should().Be((20355u, 5));
        var step = script.Steps.Should().ContainSingle().Subject;
        step.Goals.Should().ContainSingle(g => g.Flag == "wolves" && g.Count == 10 && g.TextKey == "wolves.step");
        script.Pays.Should().ContainSingle().Which.Reward.Items.Should().ContainSingle(i => i.Item == 27001 && i.Count == 2);
        script.Texts["title"].Should().Be(new Pallasite.Game.TextPair("A Caçada", "The Hunt"));
    }

    /// <summary>One change that breaks the good script, and the exact line the author reads</summary>
    [Theory]
    [InlineData("captain: \"Abate", "captian: \"Abate", "hunt.quest, line 18, column 9: there is no person called 'captian' in this quest. Did you mean 'captain'?")]
    [InlineData("kill 10 wolf", "kill 10 wulf", "hunt.quest, line 23, column 26: there is no monster called 'wulf' in this quest. Did you mean 'wolf'?")]
    [InlineData("kill 10 wolf", "slay 10 wolf", "hunt.quest, line 23, column 18: 'slay' is not something a goal can ask. There are 'kill', 'arrive', 'bring', 'hand', 'buy', 'wear', 'finish duel', 'raise skill', 'count' and 'talk'.")]
    [InlineData("kill 10 wolf", "wear potoin", "hunt.quest, line 23, column 23: there is no item called 'potoin' in this quest. Did you mean 'potion'?")]
    [InlineData("kill 10 wolf", "bring 10 potoin to captain", "hunt.quest, line 23, column 27: there is no item called 'potoin' in this quest. Did you mean 'potion'?")]
    [InlineData("kill 10 wolf", "bring 10 potion", "hunt.quest, line 23, column 34: 'to' should stand here.")]
    [InlineData("kill 10 wolf", "bring 10 potion to smith", "hunt.quest, line 22, column 6: things are brought to 'smith', but the step 'field' has no 'on talk smith': that is also what he says when he takes them.")]
    [InlineData("    back to captain", "    drop potion from wulf 20% up to 5\n    back to captain", "hunt.quest, line 24, column 22: there is no monster called 'wulf' in this quest. Did you mean 'wolf'?")]
    [InlineData("    back to captain", "    drop potion from wolf 0% up to 5\n    back to captain", "hunt.quest, line 24, column 27: the chance goes from 1 to 100.")]
    [InlineData("    back to captain", "    drop potion from wolf 20%\n    back to captain", "hunt.quest, line 24, column 29: the line ends too early: 'up' is missing.")]
    [InlineData("item 2 potion", "item 2 potion for druid", "hunt.quest, line 36, column 39: there is no class 'druid'. There are warrior, ninja, sura, shaman, lycan.")]
    [InlineData("monster wolf = 102, 103", "monster wolf = by level {\n    to 12: 102\n    to 12: 103\n    above: 101\n}", "hunt.quest, line 8, column 8: the levels must rise: 'to 12' comes after 'to 12'.")]
    [InlineData("monster wolf = 102, 103", "monster wolf = by level {\n    to 12: 102\n}", "hunt.quest, line 6, column 9: 'wolf' has nothing for the highest levels. End it with 'above: 107', so that no level is left out.")]
    [InlineData("monster wolf = 102, 103", "monster wolf = by level {\n    above: 102\n    to 12: 103\n}", "hunt.quest, line 8, column 5: nothing comes after 'above': it takes every level that is left.")]
    [InlineData("monster wolf = 102, 103", "monster wolf = by level {\n    to 12: 102\n    above: 102, 103\n}", "hunt.quest, line 8, column 5: another line begins with 102 too. The first number of each line is what the server remembers, so it must be another one.")]
    [InlineData("experience 100", "experience 51% of missing", "hunt.quest, line 35, column 21: a part of the missing experience goes from 1 to 50%.")]
    [InlineData("experience 100", "add 1 to bells", "hunt.quest, line 35, column 30: there is no variable called 'bells' in this quest.")]
    [InlineData("saved tries number 0 to 9", "server tries = \"Bells\"", "hunt.quest, line 9, column 16: a number of the server is called by lower case letters, digits and '_', 32 at most, and may end in {kingdom}: then each kingdom has its own.")]
    [InlineData("    level 5\n", "    level 5\n    once\n    daily \"Amanhã.\" | \"Tomorrow.\"\n", "hunt.quest, line 18, column 5: a quest is done 'once', 'daily', 'each time' or it 'repeats': only one of them.")]
    [InlineData("kill 10 wolf", "wait 2 hours", "hunt.quest, line 23, column 18: 'wait' is a word of the language that this server does not have yet.")]
    [InlineData("kill 10 wolf", "kill 10 wolf with party of 1", "hunt.quest, line 23, column 45: the party goes from 2 to 8.")]
    [InlineData("kill 10 wolf", "finish duel other", "hunt.quest, line 23, column 36: 'account' should stand here.")]
    [InlineData("kill 10 wolf", "kill 0 wolf", "hunt.quest, line 23, column 23: how many goes from 1 to 10000.")]
    [InlineData("if not done {", "fi not done {", "hunt.quest, line 27, column 9: 'fi' is not something an event does. Did you mean 'if'?")]
    [InlineData("\"Abate lobos.\" | \"Slay wolves.\"", "\"Abate lobos.\"", "hunt.quest, line 18, column 18: the English text is missing: \"português\" | \"english\".")]
    [InlineData("\"Abate lobos.\"", LongText, "hunt.quest, line 18, column 18: the Portuguese text is 611 letters long. A text of a talk has room for 600.")]
    [InlineData("\"Abate lobos.\"", "\"Abate lobos.", "hunt.quest, line 18, column 18: a quote (\") is missing on this line.")]
    [InlineData("\"{left:wolves} left.\"", "\"Some left.\"", "hunt.quest, line 28, column 48: the English text does not have '{left:wolves}', which the Portuguese one has.")]
    [InlineData("captain: wait", "captain: wiat", "hunt.quest, line 41, column 26: there is no text called 'wiat' in this quest. Did you mean 'wait'?")]
    [InlineData("captain: wait", "smith: wait", "hunt.quest, line 41, column 17: the player is talking to 'captain' here, not to 'smith'.")]
    [InlineData("captain: wait", "set tries to 3", "hunt.quest, line 41, column 1: the last option is what closing the window answers, so it must change nothing. Put another option last.")]
    [InlineData("captain: \"Toma.\"", "set tries to 3 //", "hunt.quest, line 38, column 17: the quest has ended here: after 'finish' there are only lines to say.")]
    [InlineData("stop\n", "stop\n            captain: wait\n", "hunt.quest, line 30, column 13: nothing here ever happens: the line above ends the event.")]
    [InlineData("back to captain", "back to smith", "hunt.quest, line 22, column 6: the player is sent back to 'smith', but the step 'field' has no 'on talk smith'.")]
    [InlineData("experience 100", "experience lots", "hunt.quest, line 35, column 32: a number should stand here: the experience.")]
    [InlineData("item 2 potion", "sword 2 potion", "hunt.quest, line 36, column 21: 'sword' is not something that can be paid. There are 'experience', 'yang', 'item', 'horse level 1', 'horse level next', 'give back', 'bonus' and, with them, 'take', 'set', 'add', 'notice' and 'go'.")]
    [InlineData("quest hunt", "quest other", "hunt.quest, line 2, column 7: the quest 'other' must be in a file called 'other.quest'.")]
    [InlineData("npc smith", "npc captain", "hunt.quest, line 5, column 5: the name 'captain' is already used on line 4.")]
    [InlineData("npc smith", "npc level", "hunt.quest, line 5, column 5: 'level' is a word of the language. Choose another name.")]
    [InlineData("npc smith = 20016", "npc smith = 20.016", "hunt.quest, line 5, column 15: a number has no dots: write 35000, not 35.000.")]
    [InlineData("npc smith", "npc áhyu", "hunt.quest, line 5, column 5: names and words have no accents: 'á' cannot stand here. They have the letters a to z, digits and '_'.")]
    [InlineData("item potion = 27001", "item potion = by class {\n    warrior 1, path c 2\n}", "hunt.quest, line 8, column 21: there is no path 'c'. There are none, a, b. Did you mean 'a'?")]
    [InlineData("npc smith", "npc Smith", "hunt.quest, line 5, column 5: names and words are written in small letters.")]
    public void AWrongLine_IsSaidInPlainWords_WithItsPlace(string from, string to, string fault)
    {
        Good.Should().Contain(from);
        var at = Good.IndexOf(from, StringComparison.Ordinal);

        var (quest, faults) = Compile(Good[..at] + to + Good[(at + from.Length)..]);

        quest.Should().BeNull();
        faults.Should().Contain(fault);
    }

    [Theory]
    [InlineData("if way = force {", "to compare, write 'is'.")]
    [InlineData("if way is forse {", "'way' is never 'forse'. It is none, force, bait. Did you mean 'force'?")]
    [InlineData("if way {", "ask what 'way' is: 'way is bait'.")]
    [InlineData("if tries {", "'tries' is a number: ask something of it, such as 'tries > 0'.")]
    [InlineData("if done {", "'done' is about the goals of a step, and there is no step here.")]
    [InlineData("if map {", "the line ends too early: 'is' is missing.")]
    [InlineData("if has 2 potoin {", "there is no item called 'potoin' in this quest. Did you mean 'potion'?")]
    [InlineData("if (level > 5 {", "the line ends too early: ')' is missing.")]
    public void AWrongQuestion_IsSaidInPlainWords(string condition, string fault)
    {
        var script = Good.Replace("        captain: \"Abate lobos.\"", $"        {condition}\n        captain: wait\n        }}\n        captain: \"Abate lobos.\"", StringComparison.Ordinal);

        Compile(script).Faults.Should().Contain(f => f.EndsWith(fault, StringComparison.Ordinal));
    }

    [Fact]
    public void EveryFault_IsSaidAtOnce_AndOneDoesNotHideTheOthers()
    {
        var (_, faults) = Compile(Good.Replace("kill 10 wolf", "kill 10 wulf", StringComparison.Ordinal).Replace("item 2 potion", "item 2 poton", StringComparison.Ordinal).Replace("from captain", "from nobody", StringComparison.Ordinal));

        faults.Should().HaveCount(3, string.Join("\n", faults));
    }

    private static readonly string Tail = """

        step two {
            goal talk captain "Falar" | "Talk"

            on talk captain {
                finish {
                    yang 1
                }
            }
        }
        """.ReplaceLineEndings("\n");

    [Fact]
    public void AStepNobodyEnters_AndOneNobodyLeaves_AreFaults()
    {
        Compile(Good + Tail).Faults.Should().Equal("hunt.quest, line 46, column 6: no player ever enters the step 'two'. Add a 'go two' where he should.");
        var stuck = (Good + Tail).Replace("finish {\n                    experience", "pay x {\n                    go two\n                    experience", StringComparison.Ordinal)
            .Replace("                captain: \"Toma.\" | \"Here.\"\n", "", StringComparison.Ordinal).Replace("        finish {\n            yang 1\n        }\n", "        captain: wait\n", StringComparison.Ordinal);
        Compile(stuck).Faults.Should().Contain(f => f.EndsWith("a player who enters the step 'two' can never leave it. Add a 'go' or a 'finish'.", StringComparison.Ordinal));
    }

    [Fact]
    public void AForgottenBrace_IsSaidWhereItShows()
    {
        var at = Good.IndexOf("}\n\nstep", StringComparison.Ordinal);
        Compile(Good[..at] + Good[(at + 1)..]).Faults.Should().Equal("hunt.quest, line 22, column 1: a '}' is missing before this line: the block of line 14 is still open.");
    }

    /// <summary>A forgotten '}' of an option or an event is the only fault, and it names the block that has none, not the one around it</summary>
    [Theory]
    [InlineData("                captain: \"Toma.\" | \"Here.\"\n            }\n", "                captain: \"Toma.\" | \"Here.\"\n", "hunt.quest, line 39, column 13: a '}' is missing before this line: the block of line 33 is still open.")]
    [InlineData("            stop\n        }\n", "            stop\n", "hunt.quest, line 27, column 21: this '{' is never closed. A '}' is missing.")]
    [InlineData("                captain: wait\n            }\n", "                captain: wait\n", "hunt.quest, line 40, column 41: this '{' is never closed. A '}' is missing.")]
    [InlineData("            stop\n        }\n", "            stop\n        }\n        }\n", "hunt.quest, line 46, column 1: there is no block to close here.")]
    public void ABraceTooFewOrTooMany_IsOneFault(string from, string to, string fault)
    {
        Good.Should().Contain(from);
        Compile(Good.Replace(from, to, StringComparison.Ordinal)).Faults.Should().Equal(fault);
    }

    private static readonly string Hunts = """
        // Two hunts.
        quest hunt "Caçada" | "Hunt"

        monster boar = 178
        monster alpha = 105
        monster pack = 101, 102

        start {
            by itself
            offer {
                tell "Escolhe." | "Choose."
            }
        }

        hunt 7: kill 10 boar or 5 alpha {
            experience 10% of level 7
            yang 800 to 2000
        }

        hunt 9: kill 3 pack "Matilha" | "Pack" {
            experience 2 to 5% of missing
        }
        """.ReplaceLineEndings("\n");

    [Fact]
    public void ARowOfHunts_IsReadWhole()
    {
        var (quest, faults) = Compile(Hunts);

        faults.Should().BeEmpty();
        var script = quest!.Script!;
        (script.From, script.ByItself, script.MinLevel, quest.Start.MinLevel).Should().Be(("", true, 7, 7));
        script.Hunts.Select(h => (h.Level, h.Pay.GoesOn, string.Join(",", h.Kinds.Select(k => script.Steps[k.Step].Name)))).Should().Equal((7, true, "hunt_7_boar,hunt_7_alpha"), (9, false, "hunt_9_pack"));
        var (first, second) = (script.Pays[0].Reward, script.Pays[1].Reward);
        (first.YangFrom, first.Yang, first.PercentOfLevel, first.OfLevel, first.PercentOfMissing).Should().Be((800u, 2000u, 10, 7, 0));
        (second.ExperienceFrom, second.PercentOfMissing, second.Experience).Should().Be((2u, 5, 0u));
        script.Texts["hunt_7_boar.option"].Pt.Should().Be("10 {monster:178}");
        script.Texts["hunt_9_pack.option"].Should().Be(new Pallasite.Game.TextPair("3 Matilha", "3 Pack"));
        ScriptTools.Describe(script, pt: false, Substitute.For<IMarkNames>()).Should().Contain("comes by itself").And.Contain("Level 7: kill 10  (178); or kill 5  (105). Prize: 10% of the experience of level 7, 800 to 2000 yang");
        ScriptTools.Format(Hunts + "\n").Should().Be(Hunts + "\n");
    }

    [Theory]
    [InlineData("hunt 9", "hunt 7", "line 20, column 6: the levels must rise: 'hunt 7' comes after 'hunt 7'.")]
    [InlineData("or 5 alpha", "or 5 boar", "line 15, column 27: 'boar' is there twice.")]
    [InlineData("or 5 alpha", "or 5 alpha or 2 pack \"x\" | \"y\"", "line 15, column 6: he chooses between two kinds of monster at most.")]
    [InlineData("or 5 alpha", "or 5 alhpa", "line 15, column 27: there is no monster called 'alhpa' in this quest. Did you mean 'alpha'?")]
    [InlineData(" \"Matilha\" | \"Pack\"", "", "line 20, column 16: 'pack' is several monsters: write after it what they are called, \"Lobos\" | \"Wolves\".")]
    [InlineData("yang 800 to 2000", "yang 2000 to 800", "line 17, column 18: the smaller number comes first: yang 800 to 2000.")]
    [InlineData("10% of level 7", "51% of level 7", "line 16, column 5: a part of the experience of a level goes from 1 to 50%.")]
    [InlineData("10% of level 7", "10% of boar", "line 16, column 23: a part of the experience is '5% of missing', of what his own level still needs, or '5% of level 20', of all that this level needs.")]
    [InlineData("yang 800 to 2000", "take 1 boar", "line 17, column 5: 'take' cannot stand in a hunt. It holds only its prize: 'experience', 'yang', 'item', 'horse', 'add', 'notice'.")]
    [InlineData("    by itself", "    by itself\n    level 5", "line 10, column 5: each hunt has a level of its own: take this one out.")]
    [InlineData("    by itself", "    by itself\n    repeats", "line 10, column 5: a quest that comes by itself is done once: it cannot be 'repeats'.")]
    [InlineData("tell \"Escolhe", "pack: \"Escolhe", "line 11, column 9: there is no person called 'pack' in this quest.")]
    [InlineData("\"Caçada\" |", "\"A caçada do teu nível agora\" |", "line 2, column 12: the level of the hunt stands after the title ('... 7'), and a title has room for 28 letters with it.")]
    public void WhatAHuntCannotBe_IsSaid(string from, string to, string fault)
    {
        Hunts.Should().Contain(from);
        Compile(Hunts.Replace(from, to, StringComparison.Ordinal)).Faults[0].Should().Be("hunt.quest, " + fault);
    }

    [Theory]
    [InlineData("from captain", "from captain\n    by itself", "a quest comes 'from' somebody or 'by itself', not both.")]
    [InlineData("from captain\n    level 5", "by itself\n    level 5 otherwise \"Não.\" | \"No.\"", "nobody says it: a quest that comes by itself is not there below its level.")]
    [InlineData("from captain", "by itself", "this quest comes by itself, so nobody is there: write 'tell'.")]
    public void AQuestThatComesByItself_HasNobody(string from, string to, string fault) =>
        Compile(Good.Replace(from, to, StringComparison.Ordinal)).Faults.Should().Contain(f => f.EndsWith(fault, StringComparison.Ordinal));

    /// <summary>What is drawn is held to the limits by its biggest number, and no limit is another one for a hunt</summary>
    [Theory]
    [InlineData("yang 800 to 2000", "yang 800 to 100001", "gives 100001 yang; Game:Quests:Limits:MaxYang is 100000.")]
    [InlineData("10% of level 7", "10 to 1000001", "gives 1000001 experience; Game:Quests:Limits:MaxExperience is 1000000.")]
    [InlineData("10% of level 7", "10 to 41% of level 7", "gives 41 % of the experience of a level; Game:Quests:Limits:MaxExperiencePercent is 40.")]
    public void WhatIsDrawn_IsHeldToTheLimits(string from, string to, string fault)
    {
        var (quest, faults) = Compile(Hunts.Replace(from, to, StringComparison.Ordinal));
        faults.Should().BeEmpty();
        var report = new ContentReport();

        QuestDefinitionChecks.Check(quest!, null, null, null, new QuestLimits { MaxExperiencePercent = 40 }, new HashSet<uint>(), report);

        report.Faults.Should().ContainSingle().Which.Message.Should().EndWith(fault);
    }

    [Fact]
    public void AFile_Has64Hunts_AndNotOneMore()
    {
        string Many(int count) => Hunts[..Hunts.IndexOf("hunt 7", StringComparison.Ordinal)] + string.Join("\n", Enumerable.Range(1, count).Select(n => $"hunt {n}: kill 1 boar or 1 alpha {{\n    yang {n}\n}}\n"));

        Compile(Many(64)).Faults.Should().BeEmpty();
        Compile(Many(65)).Faults.Should().ContainSingle().Which.Should().EndWith("a quest has 64 hunts at most. Put the others in a second quest, with 'after hunt' in its 'start'.");
    }

    /// <summary>The words of a round: the monsters of the level, a number of the server, a notice, a part of the experience</summary>
    [Fact]
    public void ADailyRound_IsReadWhole()
    {
        var (quest, faults) = Compile(Round("hunt"));

        faults.Should().BeEmpty();
        var script = quest!.Script!;
        script.Rest.Should().NotBeNull();
        quest.Start.Daily.Should().BeTrue();
        quest.KillIds.Should().BeEquivalentTo([102u, 103u, 101u]);
        var goal = script.Steps[0].Goals.Single();
        goal.Wanted(0, 12).Should().Equal(102u, 103u);
        goal.Wanted(0, 13).Should().Equal(101u);
        goal.Wanted(102, 99).Should().Equal([102u, 103u], "what was chosen when the round began stays");
        goal.Wanted(7, 99).Should().Equal([101u], "a round of an older script: his level chooses");
        var pay = script.Pays.Single();
        (pay.Reward.PercentOfMissing, pay.Reward.Experience).Should().Be((5, 0u));
        pay.Adds.Should().Equal(("bell_{kingdom}", 2));
        pay.Notice.Should().NotBeNull();
        ScriptTools.Describe(script, pt: false, Substitute.For<IMarkNames>()).Should().Contain("every day").And.Contain("to level 12").And.Contain("5% of the missing experience");
    }

    [Theory]
    [InlineData("add 2 to bells", "add 11 to bells", "what is added to a number of the server goes from 1 to 10.")]
    [InlineData("add 2 to bells", "set bells to 2", "a number of the server is only added to, inside 'finish' or 'pay': add 1 to bells.")]
    [InlineData("captain: \"Queres já", "add 1 to bells\n        captain: \"Queres já", "a number of the server is only added to, inside 'finish' or 'pay': add 1 to bells.")]
    [InlineData("Abate lobos.", "Abate {monster:wolf|Lobos}.", "'wolf' is another monster for each level. Write your words at the end of each line of its 'by level', and {monster:wolf} here.")]
    [InlineData("above: 101", "above: 101 \"Cães\" | \"Dogs\"", "either every line has words for its monsters, or none has.")]
    public void WhatARoundCannotDo_IsSaid(string from, string to, string fault)
    {
        var round = Round("hunt");
        round.Should().Contain(from);
        Compile(round.Replace(from, to, StringComparison.Ordinal)).Faults.Should().ContainSingle().Which.Should().EndWith(fault);
    }

    /// <summary>The limits of a round count what is paid on the way too, and one of two ways to the end</summary>
    [Theory]
    [InlineData("finish {\n", "pay early {\nyang 15000\nexperience 5% of missing\n}\nfinish {\nyang 5000\n", null)]
    [InlineData("finish {\n", "pay early {\nyang 15000\n}\nfinish {\nyang 5001\n", "20001 yang; Game:Quests:Limits:MaxYangDaily is 20000.")]
    [InlineData("finish {\n", "pay early {\nexperience 6% of missing\n}\nfinish {\n", "11 % of the missing experience; Game:Quests:Limits:MaxExperiencePercentDaily is 10.")]
    [InlineData("finish {\n", "if level > 50 {\nfinish {\nyang 20000\n}\nstop\n}\nfinish {\nyang 20000\n", null)]
    public void ARoundOfAScript_IsHeldToTheDailyLimits(string from, string to, string? fault)
    {
        var (quest, faults) = Compile(Round("hunt").Replace(from, to, StringComparison.Ordinal));
        faults.Should().BeEmpty();
        var report = new ContentReport();

        QuestDefinitionChecks.Check(quest!, null, null, null, new QuestLimits(), new HashSet<uint>(), report);

        if (fault is null) report.Faults.Should().BeEmpty();
        else report.Faults.Should().ContainSingle().Which.Message.Should().EndWith(fault);
    }

    /// <summary>What the server saves for a round has names of its own: no variable, goal or payment has them, now or before</summary>
    [Theory]
    [InlineData("kind")]
    [InlineData("day")]
    public void TheNamesOfARound_AreTheServers(string name)
    {
        Compile(Good.Replace("saved tries", "saved " + name, StringComparison.Ordinal)).Faults.Should().Contain(f => f.EndsWith($"'{name}' is a word of the language. Choose another name.", StringComparison.Ordinal));
        Compile(Good.Replace("goal wolves:", $"goal {name}:", StringComparison.Ordinal)).Faults.Should().Contain(f => f.EndsWith($"'{name}' is a word of the language. Choose another name.", StringComparison.Ordinal));
        Compile(Good.Replace("number 0 to 9", "number 0 to 9 was " + name, StringComparison.Ordinal)).Faults.Should().ContainSingle().Which.Should().EndWith($"'{name}' is a name the server saves for itself, so it is not an old name.");
    }

    /// <summary>The names of the monsters of a round: the game's own, or the words of the script. By the level before it begins, by what was saved while it runs</summary>
    [Theory]
    [InlineData(false, "", 0, 12, "Faltam 10: 102n ou 103n.")]
    [InlineData(false, "field", 102, 50, "Faltam 10: 102n ou 103n.")]
    [InlineData(false, "field", 101, 5, "Faltam 10: 101n.")]
    [InlineData(false, "rest", 102, 50, "Faltam 10: 101n.")]
    [InlineData(true, "field", 102, 50, "Faltam 10: Lobos.")]
    public void TheMonstersOfTheRound_AreNamed(bool words, string state, int kind, int level, string expected)
    {
        var round = Round("hunt").Replace("Faltam {left:wolves}.", "Faltam {left:wolves}: {monster:wolf}.", StringComparison.Ordinal).Replace("{left:wolves} left.", "{left:wolves} {monster:wolf} left.", StringComparison.Ordinal);
        if (words) round = round.Replace("102, 103\n", "102, 103 \"Lobos\" | \"Wolves\"\n", StringComparison.Ordinal).Replace("above: 101\n", "above: 101 \"Cães\" | \"Dogs\"\n", StringComparison.Ordinal);
        Saying(round, level, state, kind).Should().Be(expected);
    }

    [Theory]
    [InlineData(0, "Faltam 10 na aldeia.")]
    [InlineData(1, "Faltam 10 em Yongan.")]
    [InlineData(3, "Faltam 10 em Pyungmoo.")]
    public void ATextByKingdom_IsTheOneOfThePlayer(int empire, string expected) =>
        Saying(ByKingdom, 5, "field", 0, (EEmpire)empire).Should().Be(expected);

    [Fact]
    public void ATextByKingdom_HasEveryCase() =>
        Compile(ByKingdom.Replace("    else \"na aldeia\" | \"the village\"\n", "", StringComparison.Ordinal)).Faults.Should().Contain(f => f.EndsWith("'where' has nothing for else. Every kingdom must be there.", StringComparison.Ordinal));

    /// <summary>A text given to a piece may be as long as the place where the piece shows it: a talk here, an option there</summary>
    [Fact]
    public void ATextGivenToAPiece_IsHeldToThePlaceThatShowsIt()
    {
        var longer = new string('a', 31);
        var given = Good.Replace("captain: wait", $"say(\"{longer}\" | \"{longer}\")", StringComparison.Ordinal);

        Compile(given + "\npiece say(what) {\n    captain: \"{what}\" | \"{what}\"\n}\n").Faults.Should().BeEmpty();
        Compile(given + "\npiece say(what) {\n    choose {\n        option \"{what}\" | \"{what}\" {\n        }\n        option \"Não.\" | \"No.\" {\n        }\n    }\n}\n").Faults.Should().Contain(f => f.Contains("An option has room for 30", StringComparison.Ordinal));
    }

    private static readonly string ByKingdom = Good.Replace("text wait =", "text where = by kingdom {\n    shinsoo \"em Yongan\" | \"Yongan\"\n    chunjo \"em Joan\" | \"Joan\"\n    jinno \"em Pyungmoo\" | \"Pyungmoo\"\n    else \"na aldeia\" | \"the village\"\n}\ntext wait =", StringComparison.Ordinal)
        .Replace("Faltam {left:wolves}.", "Faltam {left:wolves} {where}.", StringComparison.Ordinal).Replace("{left:wolves} left.", "{left:wolves} left in {where}.", StringComparison.Ordinal);

    /// <summary>What the first line of the talk of <see cref="Good"/> says in Portuguese</summary>
    private static string Saying(string script, int level, string state, int kind, EEmpire empire = EEmpire.SHINSOO, int slain = 0)
    {
        var (quest, faults) = Compile(script);
        faults.Should().BeEmpty();
        var player = Substitute.For<IPlayerEntity>();
        player.Player.Returns(new PlayerData { Level = (byte)level, Empire = empire });
        var names = Substitute.For<IMarkNames>();
        names.NameOf(MarkKind.Monster, Arg.Any<string>()).Returns(c => c.ArgAt<string>(1) + "n");
        var texts = new QuestTexts(Microsoft.Extensions.Logging.Abstractions.NullLogger<QuestTexts>.Instance, new Microsoft.Extensions.FileProviders.NullFileProvider(), Microsoft.Extensions.Options.Options.Create(new GameOptions())) { Names = names };
        texts.Load([], []);
        texts.AddScript(quest!.Id, quest.Script!.Texts);
        var running = new ScriptQuest(new QuestState("hunt"), player, quest!.Script!) { Files = texts };
        if (state.Length > 0) running.State.TryTransition("", state, ("kind", kind), ("wolves", slain));
        return running.Read(((SayAct)((IfAct)quest.Script!.Steps[0].Talks["captain"][0]).Then[0]).Text, null);
    }

    /// <summary>A number of the server belongs to one quest: another that writes it is a fault, unless both say that it is shared</summary>
    [Theory]
    [InlineData(false, false, true)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    public void TwoScriptsWithOneNumberOfTheServer_BothSayShared(bool first, bool second, bool wrong)
    {
        QuestDefinition Quest(string id, bool shared) => Compile(shared ? Round(id).Replace("_{kingdom}\"", "_{kingdom}\" shared", StringComparison.Ordinal) : Round(id), id + ".quest").Quest!;
        var report = new ContentReport();

        QuestCheck.ServerFlagClashes([Quest("hunt", first), Quest("patrol", second)], report);

        report.HasErrors.Should().Be(wrong);
        report.Faults.Should().HaveCount(wrong ? 1 : 0);
    }

    /// <summary>A count chooses between two words, and one language may do so alone</summary>
    [Theory]
    [InlineData(0, "Faltam 10 lobos.")]
    [InlineData(8, "Faltam 2 lobos.")]
    [InlineData(9, "Falta 1 lobo.")]
    [InlineData(10, "Faltam 0 lobos.")]
    public void ACount_ChoosesTheWordForOneOrForMany(int slain, string expected) =>
        Saying(Good.Replace("Faltam {left:wolves}.", "{left:wolves|Falta|Faltam} {left:wolves} {left:wolves|lobo|lobos}.", StringComparison.Ordinal), 5, "field", 0, slain: slain).Should().Be(expected);

    [Theory]
    [InlineData("{left:wolves|lobo}", "after the count come two words")]
    [InlineData("{left:wolves|lobo|}", "after the count come two words")]
    [InlineData("{left:wolves|}", "after the count come two words")]
    [InlineData("{left:wolves||}", "after the count come two words")]
    [InlineData("{left:wolves||lobos}", "after the count come two words")]
    [InlineData("{left:wolves|lobo|lobos|lobinhos}", "after the count come two words")]
    [InlineData("{wolves|}", "after the count come two words")]
    [InlineData("{count:wolves|lobo|lobos}", "{count:wolves} takes no words")]
    [InlineData("{count:wolves|lobo}", "{count:wolves} takes no words")]
    [InlineData("{count:wolves|lobo|lobos|lobinhos}", "{count:wolves} takes no words")]
    [InlineData("{count:wolves|}", "{count:wolves} takes no words")]
    [InlineData("{wolves|lobo|lobos|lobinhos}", "after the count come two words")]
    [InlineData("{wait|lobo|lobos}", "only a number chooses between two words")]
    [InlineData("{left:wolves|lobo;|lobos}", "which the client cannot show")]
    public void AWrongChoiceOfWords_IsSaid(string words, string fault) =>
        Compile(Good.Replace("Faltam {left:wolves}.", words + " {left:wolves}.", StringComparison.Ordinal)).Faults.Should().ContainSingle().Which.Should().Contain(fault);

    /// <summary><c>{{</c> is a brace that the player reads, so what follows it is no mark and names nothing</summary>
    [Theory]
    [InlineData("{{item:nothing}}", 0)]
    [InlineData("{{monster:nothing}}", 0)]
    [InlineData("{{npc:nothing}}", 0)]
    [InlineData("{{npc:captain}}", 0)]
    [InlineData("{npc:captain}", 1)]
    public void AWrittenBrace_IsNoMark(string shown, int bare)
    {
        var (quest, faults) = Compile(Good.Replace("Faltam {left:wolves}.", "Faltam {left:wolves} " + shown + ".", StringComparison.Ordinal).Replace("{left:wolves} left.", "{left:wolves} left " + shown + ".", StringComparison.Ordinal));

        faults.Should().BeEmpty();
        quest!.Script!.BareNames.Should().HaveCount(bare);
    }

    /// <summary>What a script takes stands in a payment or in a <c>together</c>, in a talk</summary>
    [Theory]
    [InlineData("together {\n    take 2 potion\n    take 500 yang\n    set tries to 1\n}", null)]
    [InlineData("together {\n    take 2 potion\n    go field\n} otherwise {\n    captain: wait\n}", null)]
    [InlineData("pay early {\n    take 500 yang\n    item 1 potion\n}", null)]
    [InlineData("together {\n    set tries to 1\n}", "'together' takes something")]
    [InlineData("together {\n    take 1 potion\n    yang 50\n}", "Prizes are in 'pay' and 'finish'")]
    [InlineData("together {\n    take 1 potion\n    take 2 potion\n}", "is there twice")]
    [InlineData("together {\n    take 256 potion\n}", "255 of an item")]
    [InlineData("together {\n    take 0 yang\n}", "how many goes from 1")]
    [InlineData("together {\n    take 1 stone\n}", "stone")]
    [InlineData("together {\n    take 1 potion\n    go field and talk\n}", null)]
    [InlineData("take 1 potion", "'take'")]
    public void WhatIsTaken_StandsInAPayment(string line, string? fault)
    {
        var (_, faults) = Compile(Good.Replace("captain: \"Queres já o prémio?\" | \"Do you want the prize now?\"", line.Contains("go field", StringComparison.Ordinal) ? $"if tries < 1 {{\n{line}\n}}" : line, StringComparison.Ordinal));

        if (fault is null) faults.Should().BeEmpty();
        else faults.Should().Contain(f => f.Contains(fault, StringComparison.Ordinal));
    }

    [Fact]
    public void WhatIsTaken_OutsideATalk_IsAFault()
    {
        var (_, faults) = Compile(Good.Replace("    on talk captain {", "    on done {\n        finish {\n            take 1 potion\n        }\n    }\n\n    on talk captain {", StringComparison.Ordinal));

        faults.Should().Contain(f => f.Contains("nobody is talking to the player here", StringComparison.Ordinal));
    }

    /// <summary>A time that ends must lead somewhere, and its end is not for a script to move</summary>
    [Theory]
    [InlineData("limit until: 30 minutes {\n    go field\n}", null)]
    [InlineData("limit until: 30 minutes {\n    captain: wait\n    go field\n}", null)]
    [InlineData("limit until: 30 minutes {\n    captain: wait\n}", "'limit' must leave the step")]
    [InlineData("limit until: 61 days {\n    go field\n}", "60 days at most")]
    [InlineData("limit until: 30 minutes {\n    choose {\n        option wait {\n        }\n        option wait {\n        }\n    }\n    go field\n}", "nobody is talking")]
    [InlineData("limit until: 30 minutes {\n    set until to now\n    go field\n}", "is the end of a 'limit'")]
    [InlineData("limit tries: 30 minutes {\n    go field\n}", "already used")]
    [InlineData("limit until: 30 minutes {\n    go field\n}\nlimit other: 30 minutes {\n    go field\n}", "one 'limit'")]
    public void ALimit_LeavesTheStep(string line, string? fault)
    {
        var (_, faults) = Compile(Good.Replace("    on talk captain {", $"    {line}\n\n    on talk captain {{", StringComparison.Ordinal));

        if (fault is null) faults.Should().BeEmpty();
        else faults.Should().Contain(f => f.Contains(fault, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("if chance 30% {\n    set tries to 1\n} else {\n    set tries to 2\n}", null)]
    [InlineData("if tries < 1 and chance 30% {\n    set tries to 1\n}", null)]
    [InlineData("if chance 0% {\n    set tries to 1\n}", "the chance goes from 1")]
    [InlineData("if chance 30 {\n    set tries to 1\n}", "'%'")]
    [InlineData("choose {\n    option wait if chance 30% {\n        set tries to 1\n    }\n    option wait {\n    }\n}", "rolled again and again")]
    public void AChance_IsRolledInTheIfOfAnEvent(string line, string? fault)
    {
        var (_, faults) = Compile(Good.Replace("captain: \"Queres já o prémio?\" | \"Do you want the prize now?\"", line, StringComparison.Ordinal));

        if (fault is null) faults.Should().BeEmpty();
        else faults.Should().Contain(f => f.Contains(fault, StringComparison.Ordinal));
    }

    /// <summary>What goes back to a player is what was taken from him: no script may write the number itself</summary>
    [Theory]
    [InlineData("together {\n    take 500 yang into paid\n}", "give back paid", null)]
    [InlineData("together {\n    take 500 yang into paid\n}", "yang 5\ngive back paid", null)]
    [InlineData("together {\n    take 500 yang into tries\n}", "give back paid", "'tries' does not hold yang")]
    [InlineData("together {\n    take 2 potion into paid\n}", "give back paid", "the line should end before")]
    [InlineData("pay first {\n    yang 1\n    take 500 yang into paid\n}", "give back paid", "'into' stands in a 'together'")]
    [InlineData("pay first {\n    give back paid\n}", "yang 1", "'give back' stands in a 'finish'")]
    [InlineData("together {\n    take 500 yang into paid\n}", "give back paid\ngive back paid", "twice")]
    [InlineData("together {\n    take 500 yang into paid\n}", "give back tries", "'tries' does not hold yang")]
    [InlineData("set paid to 500", "give back paid", "only 'take 100 yang into paid' sets it")]
    [InlineData("add 500 to paid", "give back paid", "only 'take 100 yang into paid' sets it")]
    [InlineData("captain: \"São {paid} yang.\" | \"It is {paid} yang.\"", "horse level 1", null)]
    [InlineData("tell wait", "horse level 31", "the level of the horse goes from 1 to 30")]
    [InlineData("tell wait", "horse level 1\nhorse level 2", "twice")]
    [InlineData("if has 500 yang {\n    tell wait\n}", "yang 1", null)]
    [InlineData("if horse_level > 0 and has 2 potion {\n    tell wait\n}", "yang 1", null)]
    [InlineData("if horse_health <= 10 or horse_stamina <= 10 {\n    tell \"Nível {horse_level}.\" | \"Level {horse_level}.\"\n}", "horse level next", null)]
    [InlineData("", "horse level next\nhorse level 3", "'horse' is there twice")]
    public void YangThatWasTaken_GoesBack_AndAHorseIsGiven(string line, string prize, string? fault)
    {
        var script = Good.Replace("saved tries", "saved paid yang\nsaved tries", StringComparison.Ordinal).Replace("experience 100", prize, StringComparison.Ordinal);
        var (_, faults) = Compile(script.Replace("captain: \"Queres já o prémio?\" | \"Do you want the prize now?\"", line, StringComparison.Ordinal));

        if (fault is null) faults.Should().BeEmpty();
        else faults.Should().Contain(f => f.Contains(fault, StringComparison.Ordinal));
    }

    /// <summary>A place has a name in the realm's options: the script holds no coordinate</summary>
    [Theory]
    [InlineData("place mill = \"old_mill\"", "arrive mill", null)]
    [InlineData("place mill = \"old_mill\"", "arrive mill in order", null)]
    [InlineData("place mill = \"mill_{kingdom}\"", "arrive mill", null)]
    [InlineData("place mill = \"mill_{class}\"", "arrive mill", "a place is called by lower case letters")]
    [InlineData("place mill = \"Old Mill\"", "arrive mill", "a place is called by lower case letters")]
    [InlineData("place mill = 100, 200", "arrive mill", "between quotes")]
    [InlineData("place mill = \"old_mill\"", "arrive mil", "there is no place called 'mil' in this quest. Did you mean 'mill'?")]
    [InlineData("place mill = \"old_mill\"", "arrive mill, mill", "a place is there twice")]
    [InlineData("place mill = \"old_mill\"", "arrive mill, mill in order", null)]
    [InlineData("place mill = \"old_mill\"", "arrive mill in", "'order' should stand here")]
    [InlineData("place mill = \"old_mill\"", "arrive mill, mill, mill, mill, mill, mill, mill, mill, mill, mill, mill, mill, mill, mill, mill, mill in order", "15 places at most")]
    [InlineData("place wolf = \"old_mill\"", "arrive wolf", "already used")]
    public void APlace_IsNamed_AndReached(string place, string goal, string? fault)
    {
        var (quest, faults) = Compile(Good.Replace("saved tries", $"{place}\nsaved tries", StringComparison.Ordinal).Replace("kill 10 wolf", goal, StringComparison.Ordinal));

        if (fault is not null) faults.Should().Contain(f => f.Contains(fault, StringComparison.Ordinal));
        else
        {
            faults.Should().BeEmpty();
            IReadOnlyList<ContentFault> Checked(params string[] places)
            {
                var report = new ContentReport();
                QuestDefinitionChecks.Check(quest!, null, null, null, new QuestLimits(), new HashSet<uint>(), report, places: places.ToDictionary(p => p, _ => new QuestPlace(), StringComparer.Ordinal));
                return report.Faults;
            }

            if (place.Contains("{kingdom}", StringComparison.Ordinal))
            {
                Checked("mill_shinsoo", "mill_chunjo", "mill_jinno").Should().BeEmpty();
                Checked("mill_shinsoo", "mill_jinno").Should().ContainSingle().Which.Message.Should().StartWith("The realm has no place 'mill_chunjo'.");
                return;
            }

            Checked("old_mill").Should().BeEmpty();
            Checked("mill").Should().ContainSingle().Which.Message.Should().StartWith("The realm has no place 'old_mill'.");
        }
    }

    /// <summary>In any order a bit is saved for each place, and one that the script does not have any more counts for nothing; in order it is how many</summary>
    [Theory]
    [InlineData(false, 0b101, 2)]
    [InlineData(false, 0b1001, 1)]
    [InlineData(true, 2, 2)]
    public void WhatIsSavedOfPlaces_IsCounted(bool inOrder, int saved, int done) =>
        new ScriptGoal(GoalKind.Arrive, "spots", 3, [], [], "") { InOrder = inOrder }.Done(saved).Should().Be(done);

    /// <summary>He got off, was put somewhere or leaves: nothing there waits for an answer or for a payment, and leaving always leaves the step</summary>
    [Theory]
    [InlineData("on dismount {\n    tell wait\n    go field\n}", null)]
    [InlineData("on placed {\n    set tries to 1\n}", null)]
    [InlineData("on logout {\n    if mounted {\n        set tries to 1\n    }\n    go field\n}", null)]
    [InlineData("on logout {\n    set tries to 1\n}", "'on logout' must leave the step")]
    [InlineData("on dismount {\n    finish {\n        yang 5\n    }\n}", "nothing is paid or asked")]
    [InlineData("on placed {\n    go field\n}\non placed {\n    go field\n}", "already")]
    [InlineData("on dismount or placed or logout {\n    go field\n}", null)]
    [InlineData("on dismount or logout {\n    tell wait\n}", "'on logout' must leave the step")]
    [InlineData("on dismount or done {\n    go field\n}", "and for nothing else")]
    [InlineData("on placed {\n    go field\n}\non dismount or placed {\n    go field\n}", "already")]
    [InlineData("on arrival {\n    go field\n}", "'on dismount', 'on placed' and 'on logout'")]
    public void WhatEndsARide_WaitsForNothing(string line, string? fault)
    {
        var (_, faults) = Compile(Good.Replace("    on talk captain {", $"    {line}\n\n    on talk captain {{", StringComparison.Ordinal).Replace("kill 10 wolf", "kill 10 wolf alone mounted", StringComparison.Ordinal));

        if (fault is null) faults.Should().BeEmpty();
        else faults.Should().Contain(f => f.Contains(fault, StringComparison.Ordinal));
    }

    /// <summary>It happens at every kill, so it only says things</summary>
    [Theory]
    [InlineData("on counted wolves {\n    if done {\n        tell wait\n    } else {\n        tell wait\n    }\n}", null)]
    [InlineData("on counted wolves {\n    set tries to 1\n}", "so it only says things")]
    [InlineData("on counted wolves {\n    go field\n}", "so it only says things")]
    [InlineData("on counted wolves {\n    pay x {\n        yang 5\n    }\n}", "so it only says things")]
    [InlineData("on counted tries {\n    tell wait\n}", "there is no goal called 'tries'")]
    [InlineData("on counted wolves {\n    tell wait\n}\non counted wolves {\n    tell wait\n}", "already")]
    public void WhatIsSaidAtEachKill_ChangesNothing(string line, string? fault)
    {
        var (_, faults) = Compile(Good.Replace("    on talk captain {", $"    {line}\n\n    on talk captain {{", StringComparison.Ordinal).Replace("kill 10 wolf", "kill 10 wolf alone", StringComparison.Ordinal));

        if (fault is null) faults.Should().BeEmpty();
        else faults.Should().Contain(f => f.Contains(fault, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(-5, "0 min")]
    [InlineData(0, "0 min")]
    [InlineData(1, "1 min")]
    [InlineData(3540, "59 min")]
    [InlineData(3541, "1 h")]
    [InlineData(3661, "1 h 2 min")]
    [InlineData(79200, "22 h")]
    public void ATime_IsSaidRoundedUpToAMinute(long seconds, string expected) => ScriptQuest.Lasting(seconds).Should().Be(expected);

    /// <summary>A moment is only compared with a moment, and set from now: a number in its place would let him in at once, or never</summary>
    [Theory]
    [InlineData("if now < ready_at", "set ready_at to now + 22 hours", "{left:ready_at}", null)]
    [InlineData("if ready_at <= now", "set ready_at to now", "{left:ready_at}", null)]
    [InlineData("if now < ready_at", "set ready_at to now + 1 day", "{left:ready_at}", null)]
    [InlineData("if now < 5", "set ready_at to now", "{left:ready_at}", "and with nothing else")]
    [InlineData("if ready_at > level", "set ready_at to now", "{left:ready_at}", "and with nothing else")]
    [InlineData("if level < now", "set ready_at to now", "{left:ready_at}", "and with nothing else")]
    [InlineData("if now is ready_at", "set ready_at to now", "{left:ready_at}", "before or after another")]
    [InlineData("if ready_at", "set ready_at to now", "{left:ready_at}", "before or after another")]
    [InlineData("if now < ready_at", "set ready_at to 5", "{left:ready_at}", "'set ready_at to now' or 'set ready_at to none'")]
    [InlineData("if now < ready_at", "add 1 to ready_at", "{left:ready_at}", "write 'set ready_at to now + 2 hours'")]
    [InlineData("if now < ready_at", "set ready_at to none", "{left:ready_at}", null)]
    [InlineData("if now < ready_at", "set ready_at to now + 12 to 24 hours", "{left:ready_at}", null)]
    [InlineData("if now < ready_at", "set ready_at to now + 24 to 12 hours", "{left:ready_at}", "the longest time comes last")]
    [InlineData("if now < ready_at", "set ready_at to now + 1 to 61 days", "{left:ready_at}", "60 days at most")]
    [InlineData("if now < ready_at", "set ready_at to now + 61 days", "{left:ready_at}", "60 days at most")]
    [InlineData("if now < ready_at", "set ready_at to now + 2 weeks", "{left:ready_at}", "'minutes', 'hours' or 'days'")]
    [InlineData("if now < ready_at", "set ready_at to now + 0 hours", "{left:ready_at}", "how long goes from 1")]
    [InlineData("if now < ready_at", "set tries to now", "{left:ready_at}", "a number should stand here")]
    [InlineData("if now < ready_at", "set ready_at to now", "{ready_at}", "Say how long it is until then")]
    [InlineData("if now < ready_at", "set ready_at to now", "{left:ready_at|a|b}", "takes no words")]
    public void AMoment_IsSetFromNow_AndComparedWithAMoment(string condition, string set, string mark, string? fault)
    {
        var (_, faults) = Compile(Good.Replace("saved tries", "saved ready_at time\nsaved tries", StringComparison.Ordinal)
            .Replace("captain: \"Queres já o prémio?\" | \"Do you want the prize now?\"", $"{condition} {{\n    captain: \"Espera {mark}.\" | \"Wait {mark}.\"\n    stop\n}}\n{set}", StringComparison.Ordinal));

        if (fault is null) faults.Should().BeEmpty();
        else faults.Should().ContainSingle().Which.Should().Contain(fault);
    }

    /// <summary>What he may do as often as he likes gives neither yang nor experience, and other things only for something he hands over</summary>
    [Theory]
    [InlineData("repeats", "take 1 bone\nitem 2 potion", null)]
    [InlineData("repeats", "take 500 yang\nhorse level 3", null)]
    [InlineData("repeats", "set tries to 1", null)]
    [InlineData("repeats", "take 1 bone\nyang 5", "a quest that 'repeats' gives no yang and no experience: he could do it all day long.")]
    [InlineData("repeats", "take 1 bone\nexperience 5% of missing", "gives no yang and no experience")]
    [InlineData("repeats", "item 2 potion", "gives something only for something")]
    [InlineData("repeats", "horse level next", "gives something only for something")]
    [InlineData("repeats", "horse level 3", "gives something only for something")]
    [InlineData("repeats", "add 1 to bells", "gives something only for something")]
    [InlineData("repeats", "boost attack 5 for 1 minute", "gives something only for something")]
    [InlineData("repeats", "take 1 bone\nboost attack 5 for 1 minute", null)]
    [InlineData("daily \"Amanhã.\" | \"Tomorrow.\"\n    repeats", "yang 5", "only one of them")]
    [InlineData("once\n    repeats", "yang 5", "only one of them")]
    public void AQuestThatRepeats_GivesOnlyForSomething(string start, string prize, string? fault)
    {
        var (quest, faults) = Compile(Good.Replace("saved tries", "item bone = 27799\nserver bells = \"bells\"\nsaved tries", StringComparison.Ordinal)
            .Replace("    level 5\n", $"    level 5\n    {start}\n", StringComparison.Ordinal).Replace("experience 100\n                    item 2 potion", prize, StringComparison.Ordinal));

        if (fault is null)
        {
            faults.Should().BeEmpty();
            quest!.Script!.Repeats.Should().BeTrue();
        }
        else faults.Should().Contain(f => f.Contains(fault, StringComparison.Ordinal));
    }

    [Fact]
    public void AQuestThatRepeats_HasNoPaymentOnTheWay() =>
        Compile(Good.Replace("    level 5\n", "    level 5\n    repeats\n", StringComparison.Ordinal).Replace("finish {\n                    experience 100", "pay x {\n                    take 5 yang", StringComparison.Ordinal))
            .Faults.Should().Contain(f => f.Contains("'pay' pays once ever", StringComparison.Ordinal));

    /// <summary>What lasts is one of a closed list, given once by a payment that has a name</summary>
    [Theory]
    [InlineData("once", "finish last", "bonus life 100", null)]
    [InlineData("once", "pay last", "bonus life 100\nbonus attack_speed 5", null)]
    [InlineData("once", "finish", "bonus life 100", "give this 'finish' a name")]
    [InlineData("once", "finish last", "bonus live 100", "there is no bonus 'live'.")]
    [InlineData("once", "finish last", "bonus life 0", "the bonus goes from 1 to 100000")]
    [InlineData("once", "finish last", "bonus life", "the bonus is missing")]
    [InlineData("once", "finish last", "bonus life 1\nbonus life 2", "'bonus life' is there twice")]
    [InlineData("once", "together", "take 1 potion\nbonus life 1", "Prizes are in 'pay' and 'finish'")]
    [InlineData("daily \"Amanhã.\" | \"Tomorrow.\"", "finish last", "bonus life 100", "a lasting bonus is given once")]
    [InlineData("repeats", "finish last", "take 1 potion\nbonus life 100", "a lasting bonus is given once")]
    public void ALastingBonus_IsOneOfTheList_GivenOnceUnderAName(string start, string how, string prize, string? fault)
    {
        var (quest, faults) = Compile(Good.Replace("    level 5\n", $"    level 5\n    {start}\n", StringComparison.Ordinal)
            .Replace("finish {\n                    experience 100\n                    item 2 potion", $"{how} {{\n{prize}", StringComparison.Ordinal));

        if (fault is not null) faults.Should().Contain(f => f.Contains(fault, StringComparison.Ordinal));
        else if (how == "pay last") faults.Should().OnlyContain(f => f.Contains("can never leave it", StringComparison.Ordinal));
        else
        {
            faults.Should().BeEmpty();
            quest!.Script!.Bonuses.Should().Equal(("paid_last", new ScriptBonus("life", 100)));
            quest.Script.Pays.Should().ContainSingle(p => p.Finishes);
        }
    }

    /// <summary>One payment, saved once, cannot stand for two bonuses: which one he has could not be told</summary>
    [Fact]
    public void APieceThatPaysTwoBonuses_UnderOneName_IsRefused()
    {
        var script = Good.Replace("start {", "piece prize(how_much) {\n    finish last {\n        bonus life how_much\n    }\n}\n\nstart {", StringComparison.Ordinal)
            .Replace("finish {\n                    experience 100\n                    item 2 potion\n                }", "prize(100)", StringComparison.Ordinal);

        Compile(script).Faults.Should().BeEmpty();
        Compile(script.Replace("option \"Depois.\"", "option \"Antes.\" | \"Before.\" {\n prize(200)\n }\n option \"Depois.\"", StringComparison.Ordinal)).Faults.Should().Contain(f => f.Contains("both saved as 'paid_last'", StringComparison.Ordinal));
    }

    /// <summary>No script gives a lasting bonus until the realm names it, and all of them together stay under the value it wrote</summary>
    [Fact]
    public void LastingBonuses_AreOffUntilTheRealmNamesThem_AndSummedOverItsQuests()
    {
        QuestDefinition Of(int life) => Compile(Good.Replace("finish {\n                    experience 100", $"finish last {{\n                    bonus life {life}", StringComparison.Ordinal)).Quest!;
        string[] Checked(QuestLimits limits, params QuestDefinition[] quests)
        {
            var report = new ContentReport();
            QuestCheck.LastingBonuses(quests, limits, report);
            return [.. report.Faults.Select(f => f.Message)];
        }

        Checked(new QuestLimits(), Of(100)).Should().ContainSingle().Which.Should().Contain("allows no script to");
        Checked(new QuestLimits { LastingBonuses = { ["mana"] = 500 } }, Of(100)).Should().ContainSingle();
        var limits = new QuestLimits { LastingBonuses = { ["life"] = 250 } };
        Checked(limits, Of(100), Of(150)).Should().BeEmpty();
        Checked(limits, Of(100), Of(151)).Should().ContainSingle().Which.Should().Contain("give 251 of 'life'");

        limits.LastingBonusesAreValid.Should().BeTrue();
        new QuestLimits { LastingBonuses = { ["lives"] = 5 } }.LastingBonusesAreValid.Should().BeFalse();
        new QuestLimits { LastingBonuses = { ["life"] = 0 } }.LastingBonusesAreValid.Should().BeFalse();
    }

    /// <summary>Back to before the first step, from a step or in the place of accepting; an offer may end with no question, but not always</summary>
    [Theory]
    [InlineData("            stop\n", "            go start\n", null)]
    [InlineData("        captain: \"Abate lobos.\" | \"Slay wolves.\"\n    }", "        if level > 50 {\n            stop\n        }\n    }\n    on accept {\n        if level > 40 {\n            go start\n        }\n        go field\n    }", null)]
    [InlineData("        captain: \"Abate lobos.\" | \"Slay wolves.\"\n", "        stop\n", "nobody can ever accept")]
    [InlineData("experience 100\n", "experience 100\n                    go start\n", "'finish' ends the quest")]
    [InlineData("step field {", "step start {", "'start' is a word of the language")]
    public void GoStart_IsBeforeTheFirstStep(string part, string into, string? fault)
    {
        Good.Should().Contain(part);
        var (_, faults) = Compile(Good.Replace(part, into, StringComparison.Ordinal));

        if (fault is null) faults.Should().BeEmpty();
        else faults.Should().Contain(f => f.Contains(fault, StringComparison.Ordinal));
    }

    /// <summary>The limits of a realm look at every prize: also at the second one of a piece that is given another each time</summary>
    [Fact]
    public void APieceThatPaysWhatItIsGiven_IsCheckedEachTime()
    {
        var (quest, faults) = Compile(Good.Replace("step field {", "piece prize(much) {\n    finish {\n        yang much\n    }\n}\n\nstep field {", StringComparison.Ordinal)
            .Replace("finish {\n                    experience 100\n                    item 2 potion\n                }", "if level > 20 {\n                        prize(5)\n                    } else if level > 10 {\n                        prize(5)\n                    } else {\n                        prize(2000000000)\n                    }", StringComparison.Ordinal)
            .Replace("                captain: \"Toma.\" | \"Here.\"\n", "", StringComparison.Ordinal));

        faults.Should().BeEmpty();
        quest!.Script!.Pays.Select(p => p.Reward.Yang).Should().Equal(5u, 2_000_000_000u);
    }

    /// <summary>"os Lobo": the game's names are for one</summary>
    [Theory]
    [InlineData("Abate os {monster:wolf}.", true)]
    [InlineData("Dos *{monster:wolf}* ninguém fala.", true)]
    [InlineData("Abate os {monster:wolf|lobos}.", false)]
    [InlineData("Abate o {monster:wolf}.", false)]
    [InlineData("Mais {monster:wolf}.", false)]
    public void APluralBeforeANameOfTheGame_IsWarned(string pt, bool warned)
    {
        var (quest, faults) = Compile(Good.Replace("Abate lobos.", pt, StringComparison.Ordinal).Replace("Slay wolves.", pt.Contains('*', StringComparison.Ordinal) ? "Slay *{monster:wolf}*." : "Slay {monster:wolf}.", StringComparison.Ordinal));

        quest.Should().NotBeNull("it is a warning");
        faults.Should().HaveCount(warned ? 1 : 0);
        faults.Should().OnlyContain(f => f.Contains("stands before a name of the game", StringComparison.Ordinal));
    }

    /// <summary>All that a player reads, in one language: every text of every shipped script that has one stands there once at least</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ToldWithItsTexts_AScriptLeavesNothingOut(bool pt)
    {
        foreach (var path in Directory.GetFiles(Path.Combine(Repository(), "content", "quests"), "*.quest"))
        {
            var text = File.ReadAllText(path).ReplaceLineEndings("\n");
            var script = Compile(text, Path.GetFileName(path)).Quest!.Script!;

            var told = ScriptTools.Tell(script, pt, Substitute.For<IMarkNames>(), text);

            foreach (var (key, pair) in script.Texts)
            {
                if (key == "title") continue; // the summary above has it
                var start = (pt ? pair.Pt : pair.En).Split('{', '*')[0]; // up to its first name
                if (start.Length > 0) told.Should().Contain(start, $"{Path.GetFileName(path)} has {key}");
            }
        }
    }

    [Fact]
    public void ToldWithItsTexts_TheConditionsAndTheAnswersStandInTheirPlace()
    {
        var text = Round("hunt");
        var told = ScriptTools.Tell(Compile(text).Quest!.Script!, pt: false, Substitute.For<IMarkNames>(), text);

        told.Should().Contain("captain = 20355").And.Contain("daily: Tomorrow.").And.Contain("notice on the map: The bell rang.").And.Contain("goal: Wolves").And.Contain("offer:\n    Slay wolves.")
            .And.Contain("    if not done:\n      <left:wolves> left.\n      (the talk ends)\n").And.Contain("    > I do.\n      notice on the map").And.Contain("    > Later.\n      I can wait.");
    }

    private static string Round(string id) => Good.Replace("quest hunt", "quest " + id, StringComparison.Ordinal)
        .Replace("monster wolf = 102, 103", "monster wolf = by level {\n    to 12: 102, 103\n    above: 101\n}\nserver bells = \"bell_{kingdom}\"", StringComparison.Ordinal)
        .Replace("    level 5\n", "    level 5\n    daily \"Amanhã.\" | \"Tomorrow.\"\n", StringComparison.Ordinal)
        .Replace("experience 100", "experience 5% of missing\nadd 2 to bells\nnotice \"O sino tocou.\" | \"The bell rang.\"", StringComparison.Ordinal);

    /// <summary>A prize in a step with goals asks whether they are done, or sets the saved name that was asked for: then it is given once</summary>
    [Fact]
    public void APrizeThatNothingGuards_IsAWarning()
    {
        var unguarded = Good.Replace("if not done {", "if tries is 0 {");

        Compile(unguarded).Faults.Should().ContainSingle().Which.Should().Contain("without asking if the goals are done");
        Compile(unguarded.Replace("experience 100", "experience 100\n                            set tries to 1")).Faults.Should().BeEmpty();
        // asked beside the way to the prize: it guards nothing
        Compile(Good.Replace("if not done {", "if tries is 0 {").Replace("            stop\n", "").Replace("experience 100", "experience 100\n                            set tries to 1"))
            .Faults.Should().ContainSingle().Which.Should().Contain("without asking if the goals are done");
    }

    /// <summary>A yes or no guards a prize that changes it. One that holds already what the prize sets guards nothing. The prize is where the condition is false</summary>
    [Theory]
    [InlineData("had", "yes", false)]
    [InlineData("not had", "yes", true)]
    [InlineData("had is no", "yes", true)]
    [InlineData("had is not no", "yes", false)]
    [InlineData("not (had is no)", "yes", false)]
    [InlineData("had", "no", true)]
    [InlineData("not had", "no", false)]
    public void APrizeThatLeavesItsGuardAsItWas_IsAWarning(string asks, string sets, bool warned) =>
        Compile(Good.Replace("saved tries", "saved had yes or no\n        saved tries", StringComparison.Ordinal).Replace("if not done {", $"if {asks} {{", StringComparison.Ordinal)
            .Replace("experience 100", $"experience 100\n                            set had to {sets}", StringComparison.Ordinal)).Faults.Should().HaveCount(warned ? 1 : 0);

    /// <summary>The same inside the condition: 'if had { pay ... set had to yes }' is paid without a guard</summary>
    [Theory]
    [InlineData("had", "yes", true)]
    [InlineData("not had", "no", false)]
    public void APrizeInsideItsOwnCondition_IsLookedAtTheSame(string asks, string after, bool warned) =>
        Compile(Good.Replace("saved tries", "saved had yes or no\n        saved tries", StringComparison.Ordinal)
            .Replace("if not done {", $"if {asks} {{\n                    pay x {{\n                        experience 1\n                        set had to yes\n                    }}", StringComparison.Ordinal)
            .Replace("experience 100", $"experience 100\n                            set had to {after}", StringComparison.Ordinal)).Faults.Should().HaveCount(warned ? 1 : 0);

    [Fact]
    public void AMarkInOneLanguageOnly_IsAWarning()
    {
        var (quest, faults) = Compile(Good.Replace("\"Abate lobos.\" | \"Slay wolves.\"", "\"Abate {monster:wolf|lobos} *já*.\" | \"Slay them.\"", StringComparison.Ordinal));

        quest.Should().NotBeNull();
        faults.Should().HaveCount(2).And.OnlyContain(f => f.Contains("(warning) the English text does not have", StringComparison.Ordinal)).And.Contain(f => f.Contains("{monster:wolf}", StringComparison.Ordinal)).And.Contain(f => f.Contains("*strong*", StringComparison.Ordinal));
    }

    [Fact]
    public void APersonOfSeveralNumbers_AnItemOfAPath_AndACountOfOne_AreRead()
    {
        var (quest, faults) = Compile(Good.Replace("npc captain = 20355", "npc captain = 11000, 11002, 11004", StringComparison.Ordinal)
            .Replace("item potion = 27001", "item potion = by class {\n    warrior 20\n    ninja 1003, path b 2003\n    sura 20, path a 21, path b 22\n    shaman 7010\n}", StringComparison.Ordinal)
            .Replace("item 2 potion", "item potion", StringComparison.Ordinal).Replace("Abate lobos.", "Abate lobos, diz o {npc:captain}.", StringComparison.Ordinal).Replace("Slay wolves.", "Slay wolves, says {npc:captain}.", StringComparison.Ordinal));

        faults.Should().BeEmpty();
        quest!.Script!.Names["captain"].Should().Equal(11000u, 11002u, 11004u);
        quest.Npcs.Values.Should().Equal([11000u, 11002u, 11004u, 20016u], "the checks of the realm look at every number");
        quest.Script.Texts.Values.Should().Contain(t => t.Pt == "Abate lobos, diz o {npc:11000}.", "with no word of its own a person has the game's name");
        quest.Script.Pays.Single().Reward.Items.Select(i => (i.Item, i.Count, string.Join(",", i.Classes), string.Join(",", i.Paths))).Should().Equal(
            (20u, 1, "warrior", ""), (1003u, 1, "ninja", "none,a"), (2003u, 1, "ninja", "b"), (20u, 1, "sura", "none"), (21u, 1, "sura", "a"), (22u, 1, "sura", "b"), (7010u, 1, "shaman", ""), (20u, 1, "lycan", "")); // no lycan line: the warrior's
    }

    [Fact]
    public void ThePageForWriters_ListsEveryReservedWord()
    {
        var page = File.ReadAllText(Path.Combine(Repository(), "docs", "guide", "guides", "writing-quests.md")).ReplaceLineEndings("\n");
        var listed = page.Split("**Words that cannot be a name**: ")[1].Split('\n')[0].Split('`').Where((_, i) => i % 2 == 1);

        listed.Should().BeEquivalentTo(ScriptCompiler.Reserved);
    }

    [Fact]
    public void PiecesThatUseEachOther_AreACircle_AndPiecesOfPiecesAreCounted()
    {
        var circle = Good.Replace("captain: wait", "one()", StringComparison.Ordinal) + "\n\npiece one() {\n    two()\n}\n\npiece two() {\n    one()\n}\n";
        Compile(circle).Faults.Should().Equal("hunt.quest, line 52, column 5: the piece 'one' uses itself.");

        // eight times ten: 10^7 lines, cut long before that
        var bomb = new StringBuilder(Good.Replace("captain: wait", "p0()", StringComparison.Ordinal));
        for (var i = 0; i < 7; i++) bomb.Append("\n\npiece p").Append(i).Append("() {\n").Append(string.Concat(Enumerable.Repeat($"    {(i == 6 ? "captain: wait" : $"p{i + 1}()")}\n", 10))).Append('}');
        var clock = Stopwatch.StartNew();
        Compile(bomb.ToString()).Faults.Should().ContainSingle().Which.Should().Contain("the quest is too long");
        clock.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(5));
    }

    /// <summary>What a piece is given is copied into it: a short file that multiplies it at each level is answered with a fault, long before it is big</summary>
    [Theory]
    [InlineData("x", 40, 4, "x ", "")] // the words of a call: 2.5 million
    [InlineData("x", 40, 4, "{x}", "\"")] // the same name again and again in a text
    [InlineData("x, y, z, w", 1, 8, "{x}{y}{z}{w}", "\"")] // four texts in each of four texts, eight deep
    public void PiecesThatMultiplyWhatTheyAreGiven_AreRefusedBeforeTheyGrow(string names, int times, int levels, string repeated, string quote)
    {
        var argument = quote + string.Concat(Enumerable.Repeat(repeated, times)) + quote;
        if (quote.Length > 0) argument += " | " + argument;
        string Called(int i, string with) => $"p{i}({string.Join(", ", names.Split(", ").Select(_ => with))})";
        var script = new StringBuilder(Good.Replace("captain: wait", Called(0, "\"a\" | \"b\""), StringComparison.Ordinal));
        for (var i = 0; i < levels; i++) script.Append("\n\npiece p").Append(i).Append('(').Append(names).Append(") {\n    ").Append(i == levels - 1 ? $"captain: {argument}" : Called(i + 1, argument)).Append("\n}");
        var clock = Stopwatch.StartNew();
        var before = GC.GetAllocatedBytesForCurrentThread();

        var (quest, faults) = Compile(script.ToString());

        var bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        quest.Should().BeNull();
        faults.Where(f => !f.Contains("(warning)", StringComparison.Ordinal)).Should().OnlyContain(f => f.Contains("filled in", StringComparison.Ordinal) || f.Contains("letters long", StringComparison.Ordinal));
        bytes.Should().BeLessThan(50_000_000);
        clock.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(5));
    }

    [Theory]
    [InlineData("pay _x", "")] // the name itself never reaches the saved state: 'paid_' stands before it
    [InlineData("pay x saved as _x", "names that begin with '_' or 'paid_' belong to the server.")]
    [InlineData("pay x saved as paid_y", "names that begin with '_' or 'paid_' belong to the server.")]
    [InlineData("pay x saved as rest", "'rest' is a word of the language. Choose another name.")]
    [InlineData("pay x saved as a_name_of_a_mark_that_goes_on_and_on", "a name has 32 letters at most.")]
    [InlineData("pay x saved as old_mark", "")]
    [InlineData("pay x was y", "")]
    public void TheSavedNameOfAPayment_IsANameLikeTheOthers(string pay, string fault)
    {
        var (_, faults) = Compile(Good.Replace("if not done {", pay + " {\n yang 1\n}\nif not done {", StringComparison.Ordinal));

        if (fault.Length == 0) faults.Where(f => !f.Contains("(warning)", StringComparison.Ordinal)).Should().BeEmpty();
        else faults.Should().Contain(f => f.EndsWith(fault, StringComparison.Ordinal));
    }

    /// <summary>What <c>was</c> names is taken from there: if it is still used, the payment that stays would lose its mark and be paid again</summary>
    [Theory]
    [InlineData("pay x {\n yang 1\n}\npay y was x {\n yang 1\n}", "'x' is still a payment of this quest, so it is not an old name.")]
    [InlineData("pay y was x {\n yang 1\n}\npay x {\n yang 1\n}", "'x' is still a payment of this quest, so it is not an old name.")]
    [InlineData("pay x saved as sold {\n yang 1\n}\npay y was saved as sold {\n yang 1\n}", "'sold' is still a payment of this quest, so it is not an old name.")]
    [InlineData("pay y was saved as wolves {\n yang 1\n}", "'wolves' is still a goal of this quest, so it is not an old name.")]
    [InlineData("pay y was saved as tries {\n yang 1\n}", "'tries' is still a variable of this quest, so it is not an old name.")]
    [InlineData("pay y was wolves {\n yang 1\n}", "")] // the payment 'wolves', saved as paid_wolves: another thing than the goal
    [InlineData("pay y was saved as sold {\n yang 1\n}", "")]
    public void AnOldNameThatIsStillUsed_IsRefused(string pay, string fault)
    {
        var (quest, faults) = Compile(Good.Replace("if not done {", pay + "\nif not done {", StringComparison.Ordinal));

        if (fault.Length == 0) quest.Should().NotBeNull(string.Join('\n', faults));
        else faults.Should().Contain(f => f.EndsWith(fault, StringComparison.Ordinal));
    }

    [Fact]
    public void AnOldNameOfAVariableOrAStep_ThatIsStillUsed_IsRefused()
    {
        Compile(Good.Replace("saved tries number 0 to 9", "saved tries number 0 to 9 was way", StringComparison.Ordinal)).Faults.Should().Contain(f => f.EndsWith("'way' is still a variable of this quest, so it is not an old name.", StringComparison.Ordinal));
        Compile(Good + Tail.Replace("step two", "step two was field", StringComparison.Ordinal)).Faults.Should().Contain(f => f.EndsWith("'field' is still a step of this quest, so it is not an old name.", StringComparison.Ordinal));
    }

    /// <summary>Of several new names of one step the first that fits is taken: after one that always fits, none is asked</summary>
    [Fact]
    public void AStepThatWasTheSameOne_AfterOneThatAlwaysFits_IsRefused() =>
        Compile(Good.Replace("step field", "step field was old", StringComparison.Ordinal) + Tail.Replace("step two", "step two was old when part is 2", StringComparison.Ordinal))
            .Faults.Should().Contain(f => f.EndsWith("'old' is already the old name of 'field'.", StringComparison.Ordinal));

    [Fact]
    public void AnEventThatIsTooLong_IsRefused()
    {
        var longWay = Good.Replace("captain: wait\n", string.Concat(Enumerable.Repeat("captain: wait\n", 201)), StringComparison.Ordinal);
        Compile(longWay).Faults.Should().ContainSingle().Which.Should().Contain("200 is the most");
    }

    [Fact]
    public void TheLimits_OfTheFile()
    {
        Compile(Good + new string('\n', ScriptCompiler.MaxBytes)).Faults.Should().ContainSingle().Which.Should().Contain("bytes");
        var deep = Good.Replace("captain: wait", string.Concat(Enumerable.Repeat("if level > 1 {\n", 12)) + "captain: wait\n" + string.Concat(Enumerable.Repeat("}\n", 12)), StringComparison.Ordinal);
        Compile(deep).Faults.Should().NotBeEmpty();
        Compile("").Quest.Should().BeNull();
        Compile("//").Quest.Should().BeNull();
    }

    [Fact]
    public void AFileWithNoComment_IsOnlyWarned()
    {
        var (quest, faults) = Compile(Good[(Good.IndexOf('\n', StringComparison.Ordinal) + 1)..]);
        quest.Should().NotBeNull();
        faults.Should().ContainSingle().Which.Should().StartWith("hunt.quest, line 1, column 1: (warning) begin the file with a comment");
    }

    /// <summary>
    /// Whatever the file holds, the compiler answers: it does not throw, does not hang, and gives a quest or says why not. The scripts are the good one with
    /// words taken, doubled, moved and changed, and plain noise. The seed is fixed: a failure is the same tomorrow
    /// </summary>
    [Fact]
    public void AnyInput_IsAnswered()
    {
        var random = new Random(20261227);
        var words = System.Text.RegularExpressions.Regex.Matches(Good + Tail + Documented().First(d => d.Name == "mill_sheep.quest").Script, "\"[^\"]*\"|[a-z_]+|\\d+|[^ ]").Select(m => m.Value)
            .Concat(["@a.b", "was", "and", "or", "(", ")", "9999999999", "\\", "{left:", "\"{\"", "\"{x}\"", "\"*\"", "piece", "again", "again()", "skill_path", "\u202E", "ж"]).ToArray();
        var sources = Documented().Select(d => d.Script).Append(Good).ToArray();
        var clock = Stopwatch.StartNew();
        for (var i = 0; i < 4000; i++)
        {
            string script;
            if (i % 5 == 0) script = string.Join(random.Next(4) == 0 ? "\n" : " ", Enumerable.Range(0, random.Next(400)).Select(_ => words[random.Next(words.Length)]));
            else
            {
                var parts = System.Text.RegularExpressions.Regex.Matches(sources[random.Next(sources.Length)], "\"[^\"]*\"|\\w+|\\s+|.").Select(m => m.Value).ToList();
                for (var n = random.Next(1, 6); n > 0; n--)
                {
                    var at = random.Next(parts.Count);
                    switch (random.Next(4))
                    {
                        case 0: parts.RemoveAt(at); break;
                        case 1: parts.Insert(at, " " + words[random.Next(words.Length)] + " "); break;
                        case 2: parts[at] = words[random.Next(words.Length)]; break;
                        default: parts.InsertRange(random.Next(parts.Count), parts.GetRange(at, Math.Min(random.Next(40), parts.Count - at))); break;
                    }
                }

                script = string.Concat(parts);
            }

            try
            {
                var (quest, faults) = Compile(script);
                if (quest is null) faults.Should().NotBeEmpty();
                if (ScriptTools.Format(script) is { } formed) ScriptTools.Format(formed).Should().Be(formed);
            }
            catch (Exception e) when (e is not Xunit.Sdk.XunitException)
            {
                throw new InvalidOperationException($"{e.StackTrace?.Split('\n')[0]} script {i}: {script}", e);
            }
        }

        clock.Elapsed.Should().BeLessThan(TimeSpan.FromMinutes(1));
    }

    // ---- the pages for writers

    internal static string Repository()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "content", "quests"))) dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("content/quests");
    }

    private static (string Name, string Script)[] Documented() =>
        [.. File.ReadAllText(Path.Combine(Repository(), "docs", "guide", "guides", "writing-quests.md")).ReplaceLineEndings("\n").Split("```quest\n").Skip(1).Select(b => b[..b.IndexOf("```", StringComparison.Ordinal)])
            .Select(s => (System.Text.RegularExpressions.Regex.Match(s, "^quest (\\w+)", System.Text.RegularExpressions.RegexOptions.Multiline).Groups[1].Value + ".quest", s))];

    [Fact]
    public void TheExamplesOfThePageForWriters_AreRightAndInForm()
    {
        var all = Documented();
        all.Should().HaveCount(8);
        foreach (var (name, script) in all)
        {
            Compile(script, name).Faults.Should().BeEmpty(name);
            ScriptTools.Format(script).Should().Be(script, name);
        }
    }

    [Theory]
    [InlineData("biologist")]
    [InlineData("horse-training")]
    public void TheWholeScriptOfAPage_IsRightAndInForm(string page)
    {
        var script = File.ReadAllText(Path.Combine(Repository(), "docs", "guide", "guides", $"{page}.md")).ReplaceLineEndings("\n").Split("```quest\n")[1].Split("```")[0];

        Compile(script, page.Replace("horse-", "horse_", StringComparison.Ordinal) + ".quest").Faults.Should().BeEmpty();
        ScriptTools.Format(script).Should().Be(script);
    }

    [Fact]
    public void TheShippedScripts_AreRightAndInForm()
    {
        foreach (var file in Directory.GetFiles(Path.Combine(Repository(), "content", "quests"), "*.quest"))
        {
            var text = File.ReadAllText(file).ReplaceLineEndings("\n");
            Compile(text, Path.GetFileName(file)).Faults.Should().BeEmpty(file);
            ScriptTools.Format(text).Should().Be(text, file);
        }
    }

    [Fact]
    public void TheFormatter_KeepsWordsAndComments_AndLeavesAFaultyFileAlone()
    {
        const string Untidy = "// one\nquest  hunt \"A\"|\"B\"  // the title\nnpc a=1\nnpc b = 2\n\n\n\nstep s{\ngoal x :kill 1 wolf \"A\" |\n\"B\"\non talk a{\n// why\np( a,b )\nif not(level>5){\n\nstop\n}  else  {\nstop\n}\n}\n}\nstep t {\n}";

        ScriptTools.Format(Untidy).Should().Be("""
            // one
            quest hunt "A" | "B" // the title
            npc a = 1
            npc b = 2

            step s {
                goal x: kill 1 wolf "A" |
                    "B"

                on talk a {
                    // why
                    p(a, b)
                    if not (level > 5) {
                        stop
                    } else {
                        stop
                    }
                }
            }

            step t {
            }

            """.ReplaceLineEndings("\n"));
        ScriptTools.Format("step s {\n").Should().BeNull();
    }

    [Fact]
    public void ASummary_TellsWhoTheStepsAndThePrizes()
    {
        var script = Compile(Good).Quest!.Script!;
        ScriptTools.Describe(script, pt: false, new GameMarkNames(null, null)).Should().Be("The Hunt (hunt)\n  Who: captain (20355), level 5+\n  field: kill 10 wolf (102) or wolf (103). Then back to captain (20355)\n  Prize: 100 experience, 2 potion (27001)\n");
        ScriptTools.Describe(script, pt: true, new GameMarkNames(null, null)).Should().StartWith("A Caçada (hunt)\n  Quem: captain (20355), nível 5+\n  field: matar 10 wolf (102)");
    }

    private static readonly string Handed = Good.Replace("item potion = 27001", "item potion = 27001\nitem claw = 30028", StringComparison.Ordinal)
        .Replace("    goal wolves: kill 10 wolf \"Lobos\" | \"Wolves\"\n", "    goal claws: hand 5 claw to captain \"Garras\" | \"Claws\"\n    drop claw from wolf 20% up to 5\n    note \"Pouco\" | \"Few\" if tries < 2\n\n    on hand claw to captain {\n        together {\n            take 1 claw\n            add 1 to claws\n        }\n    }\n", StringComparison.Ordinal)
        .Replace("wolves", "claws", StringComparison.Ordinal);

    /// <summary>What a person takes from the hand is an event: it says what is taken and what counts</summary>
    [Fact]
    public void WhatIsHandedOver_IsAnEvent_ReadAndTold()
    {
        var (quest, faults) = Compile(Handed);

        faults.Should().BeEmpty();
        var step = quest!.Script!.Steps[0];
        step.Hands.Should().ContainSingle(h => h.Item == 30028 && h.Person == "captain");
        step.Notes.Should().ContainSingle();
        quest.Script.Taken.Should().Contain(30028u, "a realm item with this number is checked like any other that a script takes");
        ScriptTools.Describe(quest.Script, pt: false, new GameMarkNames(null, null)).Should().Contain("hand 5 claw (30028) to captain (20355)");
        ScriptTools.Format(Handed).Should().Contain("on hand claw to captain {");
    }

    [Theory]
    [InlineData("on hand claw to captain {", "on hand potion to captain {", "has no 'on hand' for it.")]
    [InlineData("on hand claw to captain {", "on hand claw to smith {", "has no 'on talk smith': who only talks to him hears nothing.")]
    [InlineData("on hand claw to captain {", "on hand claw to captain {\n stop\n }\n on hand claw to captain {", "has an 'on hand claw to captain' already.")]
    [InlineData("on hand claw to captain {", "on hand clew to captain {", "there is no item called 'clew' in this quest. Did you mean 'claw'?")]
    [InlineData("hand 5 claw to captain", "bring 5 claw to captain", "Write 'hand' in the goal, or take the event out.")]
    [InlineData(" if tries < 2", "", "the line ends too early: 'if' is missing.")]
    [InlineData("\"Pouco\" | \"Few\"", "\"{tries} de {left:claws}\" | \"{tries} of {left:claws}\"", "names one thing that changes at most.")]
    public void AWrongHand_IsSaid(string from, string to, string fault)
    {
        Handed.Should().Contain(from);

        Compile(Handed.Replace(from, to, StringComparison.Ordinal)).Faults.Should().Contain(f => f.EndsWith(fault, StringComparison.Ordinal));
    }

    /// <summary>The same events for several steps, and no silent choice between two of one kind</summary>
    [Theory]
    [InlineData("steps field, two", "on logout {\n stop\n }", "'on logout'", true)] // each step is told what the event lacks
    [InlineData("steps field, two", "on level {\n }", "'on level'", true)]
    [InlineData("steps field, two", "on talk captain {\n captain: wait\n }", "the step 'field' has an 'on talk captain' already.", false)]
    [InlineData("steps field, tow", "on done {\n }", "there is no step called 'tow' in this quest. Did you mean 'two'?", false)]
    [InlineData("steps two, two", "on done {\n }", "'two' is there twice.", false)]
    [InlineData("steps two", "letter \"a\" | \"b\"", "'steps' holds only 'on ...' blocks. Goals, drops and the rest are each step's own.", false)]
    public void EventsOfSeveralSteps_StandOnce(string head, string line, string fault, bool part)
    {
        var faults = Compile(Good + Tail + $"\n{head} {{\n{line}\n}}\n").Faults;

        if (part) faults.Should().NotBeEmpty();
        else faults.Should().Contain(f => f.EndsWith(fault, StringComparison.Ordinal));
    }

    [Fact]
    public void EventsOfSeveralSteps_AreEachStepsOwn()
    {
        var script = (Good + Tail).Replace("                captain: \"Toma.\" | \"Here.\"\n", "", StringComparison.Ordinal).Replace("finish {\n                    experience 100\n                    item 2 potion\n                }", "go two", StringComparison.Ordinal)
            + "\nsteps field, two {\n    on path chosen {\n        tell \"Bem.\" | \"Well.\"\n    }\n}\n";

        var (quest, faults) = Compile(script);

        faults.Should().BeEmpty();
        quest!.Script!.Steps.Should().HaveCount(2).And.OnlyContain(s => s.PathChosen != null);
        Compile(ScriptTools.Format(script)!).Faults.Should().BeEmpty();
    }

    // ---- a quest that begins with an item

    private static string Letter => Documented().First(d => d.Name == "old_letter.quest").Script;

    [Theory]
    [InlineData("    on use letter_of_old\n", "    from boss\n    on use letter_of_old\n", "only one of them")]
    [InlineData("    on use letter_of_old\n", "    by itself\n    on use letter_of_old\n", "only one of them")]
    [InlineData("    on use letter_of_old\n", "    on use letter_of_old\n    on use letter_of_old\n", "'on use' is there twice. Several items stand in one line")]
    [InlineData("    on use letter_of_old\n", "    on use letter_of_old, letter_of_old\n", "'letter_of_old' is there twice.")]
    [InlineData("    on use letter_of_old\n", "    on use rock\n", "there is no item called 'rock' in this quest.")]
    [InlineData("    repeats\n", "    repeats\n    on accept {\n        go hunt\n    }\n", "'on accept' has no place in it.")]
    [InlineData("    offer {\n        tell \"A carta pede a morte de 10 lobos. Aceitas?\" | \"The letter asks for the death of 10 wolves. Do you accept?\"\n    }\n", "    refuse \"Não.\" | \"No.\"\n", "nothing is asked: take 'accept'")]
    public void AStartOnUse_SaysWhatIsWrong(string old, string wrong, string why)
    {
        Letter.Should().Contain(old);
        Compile(Letter.Replace(old, wrong, StringComparison.Ordinal).Replace("\nitem", "\nnpc boss = 20355\nitem", StringComparison.Ordinal), "old_letter.quest").Faults.Should().Contain(f => f.Contains(why, StringComparison.Ordinal));
    }

    [Fact]
    public void AStartOnUse_IsToldAndKeepsItsStep()
    {
        var script = Compile(Letter, "old_letter.quest").Quest!.Script!;
        script.BeginsByUse.Should().BeTrue();
        ScriptTools.Describe(script, pt: false, new GameMarkNames(null, null)).Should().Contain("Who: begins with the use of letter_of_old (50307), which is used up, level 5").And.Contain("hunt: kill 10 wolf (102)");
    }

    // ---- the use of an item

    private static readonly string Stone = """
        // a stone that trains
        quest hunt "A Pedra" | "The Stone"

        item stone = 50513

        on use stone {
            choose skill "Qual?" | "Which?" otherwise {
                tell "Nada." | "Nothing."
            }
            tell "{skill}, {skill_grade}, {training_cost}." | "{skill}, {skill_grade}, {training_cost}."
            input "train"
            train skill
            if trained {
                tell "Bem." | "Well."
            }
        }

        """.ReplaceLineEndings("\n");

    [Fact]
    public void AnItemThatIsUsed_IsAWholeQuest_ReadAndTold()
    {
        var script = Stone;
        var (quest, faults) = Compile(script);

        faults.Should().BeEmpty();
        quest!.Script!.Uses.Should().ContainSingle(u => u.Item == 50513);
        quest.Script.Taken.Should().Contain(50513u, "the start checks that the item is there");
        quest.Start.Npcs.Should().BeEmpty();
        ScriptTools.Format(script).Should().Be(script);
        ScriptTools.Describe(quest.Script, pt: false, new GameMarkNames(null, null)).Should().Be("The Stone (hunt)\n  On use: stone (50513)\n");

        var twin = Compile(script.Replace("quest hunt", "quest other", StringComparison.Ordinal), "other.quest").Quest!;
        var report = new ContentReport();
        QuestCheck.UseClashes([quest, twin], report);
        report.ToText().Should().Contain("'other' and 'hunt' both have an 'on use' for item 50513.");
    }

    [Theory]
    [InlineData("on use stone {", "on use rock {", "there is no item called 'rock' in this quest.")]
    [InlineData("on use stone {", "on talk stone {", "only 'on use' stands at the top of the file. Put 'on talk' inside a step.")]
    [InlineData("on use stone {", "saved warned yes or no\non use stone {", "a quest with 'on use' remembers nothing, so it has no 'saved'.")]
    [InlineData("on use stone {", "on use stone {\n stop\n}\non use stone {", "the quest has an 'on use stone' already.")]
    [InlineData("on use stone {", "step field {\n}\non use stone {", "a quest with 'on use' has no 'start' and no steps: what the item does stands in the 'on use' alone.")]
    [InlineData("    train skill", "    go field", "'go' cannot stand in an 'on use'. There are 'tell', 'page', 'choose', 'again', 'if', 'stop', 'input', 'train'.")]
    [InlineData("    input \"train\"", "    choose skill \"A\" | \"B\"", "he chose a skill already.")]
    [InlineData("    input \"train\"", "    input \"\"", "the word he has to write has 1 to 30 letters.")]
    [InlineData("    choose skill \"Qual?\"", "    train skill\n    choose skill \"Qual?\"", "no skill was chosen before this line: write 'choose skill' above it.")]
    [InlineData("    choose skill \"Qual?\"", "    tell \"{skill}\" | \"{skill}\"\n    choose skill \"Qual?\"", "no skill was chosen before this line: write 'choose skill' above it.")]
    [InlineData("    choose skill \"Qual?\"", "    if trained {\n stop\n }\n    choose skill \"Qual?\"", "no skill was chosen before this line: write 'choose skill' above it.")]
    [InlineData("if trained {", "if trained > 1 {", "")]
    public void AWrongUse_IsSaid(string from, string to, string fault)
    {
        var script = Stone;
        script.Should().Contain(from);
        Compile(script.Replace(from, to, StringComparison.Ordinal)).Faults.Should().Contain(f => f.EndsWith(fault, StringComparison.Ordinal));
    }

    /// <summary>A payment that stands for one told by other numbers: they are asked once, and may not be still names of the quest</summary>
    [Theory]
    [InlineData("pay y was paid when part > 1 and c2 is 1", "")]
    [InlineData("pay y was paid when wolves > 1", "'wolves' is still a name of this quest, so it does not say what was paid before.")]
    [InlineData("pay y was paid when part", "the line ends too early: 'is' is missing.")]
    public void APaymentToldByOtherNumbers_IsRead(string pay, string fault)
    {
        var (quest, faults) = Compile(Good.Replace("if not done {", pay + " {\n yang 1\n}\nif not done {", StringComparison.Ordinal));

        if (fault.Length > 0) faults.Should().Contain(f => f.EndsWith(fault, StringComparison.Ordinal));
        else
        {
            quest!.Script!.PaidWhen.Should().ContainSingle(p => p.Mark == "paid_y" && p.When.Length == 2);
            quest.Script.OldFlags.Should().BeEquivalentTo("part", "c2");
        }
    }

    /// <summary>What is brought and what falls are read, told in the summary, and there for the checks of the realm's items</summary>
    [Fact]
    public void BringAndDrop_AreReadAndTold()
    {
        var script = Good.Replace("goal wolves: kill 10 wolf", "drop claw from wolf 20% up to 5\n    goal wolves: bring 5 claw to captain", StringComparison.Ordinal)
            .Replace("item potion = 27001", "item potion = 27001\nitem claw = 30028\nitem weapon = by class {\n    warrior 10\n    ninja 11\n    sura 12\n    shaman 13\n}", StringComparison.Ordinal)
            .Replace("item 2 potion", "item 2 potion for ninja, sura path b\n                    item 1 weapon", StringComparison.Ordinal);

        var (quest, faults) = Compile(script);

        faults.Should().BeEmpty();
        var step = quest!.Script!.Steps[0];
        step.Goals.Should().ContainSingle(g => g.Kind == GoalKind.Bring && g.Item == 30028 && g.Count == 5 && g.Npcs[0] == 20355);
        step.Drops.Should().ContainSingle().Which.Should().BeEquivalentTo(new DropDef([102, 103], 30028, 20, 5));
        quest.Script.Steps[0].Drops.Should().HaveCount(1, "the server binds what a quest drops, and checks it");
        quest.Script.Pays.Single().Reward.Items.Select(i => (i.Item, string.Join(",", i.Classes), string.Join(",", i.Paths))).Should()
            .Equal((27001u, "ninja,sura", "b"), (10u, "warrior", ""), (11u, "ninja", ""), (12u, "sura", ""), (13u, "shaman", ""), (10u, "lycan", ""));
        ScriptTools.Describe(quest.Script, pt: false, new GameMarkNames(null, null)).Should().Contain("field: bring 5 claw (30028) to captain (20355)").And.Contain("claw (30028): 20% from wolf (102) or wolf (103)");
        Compile(script.Replace("    sura 12\n", "", StringComparison.Ordinal)).Faults.Should().Contain(f => f.EndsWith("'weapon' has nothing for sura. Every class must be there.", StringComparison.Ordinal));
    }

    /// <summary>A drop is bound to its owner unless its line says otherwise, and the item is one or the other for every quest</summary>
    [Fact]
    public void ATradeableDrop_IsReadToldAndFormatted_AndEveryDropOfTheItemSaysIt()
    {
        string Of(string word) => Good.Replace("goal wolves: kill 10 wolf", $"drop claw from wolf 1% up to 1{word}\n    goal wolves: kill 10 wolf", StringComparison.Ordinal).Replace("item potion = 27001", "item potion = 27001\nitem claw = 30028", StringComparison.Ordinal);
        string[] Clashes(params string[] words)
        {
            var report = new ContentReport();
            QuestCheck.DropClashes(words.Select(w => Compile(Of(w)).Quest!), report);
            return [.. report.Faults.Select(f => f.Message)];
        }

        var (quest, faults) = Compile(Of(" tradeable"));

        faults.Should().BeEmpty();
        quest!.Script!.Steps[0].Drops.Should().ContainSingle(d => d.Tradeable && d.Max == 1);
        Compile(Of("")).Quest!.Script!.Steps[0].Drops.Should().ContainSingle(d => !d.Tradeable);
        ScriptTools.Describe(quest.Script, pt: false, new GameMarkNames(null, null)).Should().Contain("wolf (103), can be traded");
        ScriptTools.Format(Of(" tradeable").Replace("up to 1 tradeable", "up  to 1   tradeable", StringComparison.Ordinal)).Should().Contain("1% up to 1 tradeable\n");
        Compile(Of(" tradable")).Faults.Should().NotBeEmpty();
        Clashes("", "").Should().BeEmpty();
        Clashes(" tradeable", " tradeable").Should().BeEmpty();
        Clashes(" tradeable", "").Should().ContainSingle().Which.Should().Contain("for every quest or for none");
        Clashes("", " tradeable").Should().ContainSingle();
    }

    [Fact]
    public void TheOldLinesOfOnePerson_AreJoinedIntoOneText()
    {
        const string Old = "step s {\n    on talk a {\n        a: \"Um *dois*\" | \"One *two*\"\n        a: \"*três* {item:x}\" | \"*three* {item:x}\"\n        a: \"quatro.\" |\n            \"four.\"\n        page\n        a: \"Cinco.\" | \"Five.\"\n        // a note\n        a: \"Seis.\" | \"Six.\"\n        a: @seven \"Sete.\" | \"Seven.\"\n        tell \"Oito,\" | \"Eight,\"\n        tell \"nove.\" | \"nine.\"\n    }\n}\n";

        var joined = ScriptTools.Join(Old);

        joined.Should().Be("step s {\n    on talk a {\n        a: \"Um *dois três* {item:x} quatro.\" | \"One *two three* {item:x} four.\"\n        page\n        a: \"Cinco.\" | \"Five.\"\n        // a note\n        a: \"Seis.\" | \"Six.\"\n        a: @seven \"Sete.\" | \"Seven.\"\n        tell \"Oito, nove.\" | \"Eight, nine.\"\n    }\n}\n");
        ScriptTools.Join(joined!).Should().Be(joined);
        ScriptTools.Join("step s {\n").Should().BeNull();

        var (pt, en) = ($"\"{new string('x', 80)}\"", $"\"{new string('y', 80)}\"");
        ScriptTools.Join($"step s {{\n    on talk a {{\n        a: @k {pt} | {en}\n    }}\n}}\n").Should().Contain($"a: @k {pt} |\n            {en}\n", "a long line is broken after its '|', joined or not");
    }

    // ---- the hot path

    [Fact]
    public void AKillThatNoGoalAsksFor_AllocatesNothing()
    {
        var quest = new ScriptQuest(new QuestState("hunt"), Substitute.For<IPlayerEntity>(), Compile(Good).Quest!.Script!);
        quest.Init();
        quest.State.SetName("field");
        var kill = quest.Events.Single(e => e.Kind == QuestEventKind.Kill);
        var other = new QuestEventArgs(QuestEventKind.Kill, 101);
        kill.Condition!(other).Should().BeFalse();

        AllocationProbe.Bytes(() =>
        {
            for (var i = 0; i < 10_000; i++) kill.Condition(other);
        }).Should().Be(0);

        kill.Condition(other with { Id = 102 }).Should().BeTrue();
        kill.Condition(other with { Id = 102, Called = true }).Should().BeFalse();
        quest.State.SetFlag("wolves", 10);
        kill.Condition(other with { Id = 102 }).Should().BeFalse("the goal is reached");
    }

    [Fact]
    public void AKillOfAGoalByLevel_AllocatesNothing()
    {
        using var world = PartyTakingPartTests.Party();
        var quest = new ScriptQuest(new QuestState("hunt"), world.Players[0], Compile(Round("hunt")).Quest!.Script!);
        quest.Init();
        quest.State.SetName("field");
        quest.State.SetFlag("kind", 102);
        var kill = quest.Events.Single(e => e.Kind == QuestEventKind.Kill);
        var (other, his) = (new QuestEventArgs(QuestEventKind.Kill, 101), new QuestEventArgs(QuestEventKind.Kill, 103));
        (kill.Condition!(other), kill.Condition(his)).Should().Be((false, true));

        AllocationProbe.Bytes(() =>
        {
            for (var i = 0; i < 10_000; i++) kill.Condition(i % 2 == 0 ? other : his);
        }).Should().Be(0);
    }

    /// <summary><c>with party of 3</c>: the three are near what fell, alive, and took part. A kill where one is not counts for nobody</summary>
    [Theory]
    [InlineData("near", 1)]
    [InlineData("far", 0)]
    [InlineData("dead", 0)]
    [InlineData("idle", 0)]
    public void AKillOfAParty_CountsOnlyWithAllOfThemThere(string third, int counted)
    {
        using var world = PartyTakingPartTests.Party();
        foreach (var player in world.Players) if (third != "idle" || player != world.Players[2]) player.TookPart();
        if (third == "far") world.Players[2].PositionX += 10_000;
        if (third == "dead") world.Players[2].Damage(world.AnyMonster, Pallasite.API.Game.Types.Combat.EDamageType.NORMAL, int.MaxValue);
        world.Players[2].Dead.Should().Be(third == "dead");
        var quest = new ScriptQuest(new QuestState("hunt"), world.Players[0], Compile(Good.Replace("kill 10 wolf", "kill 10 wolf with party of 3", StringComparison.Ordinal)).Quest!.Script!);
        quest.Init();
        quest.State.SetName("field");

        _ = quest.Events.Single(e => e.Kind == QuestEventKind.Kill).Callback(new QuestEventArgs(QuestEventKind.Kill, 102, Victim: world.AnyMonster));

        quest.State.GetFlag("wolves").Should().Be(counted);
    }

    [Fact]
    public void AKillThatCountsForAParty_AllocatesNothing()
    {
        using var world = PartyTakingPartTests.Party();
        foreach (var player in world.Players) player.TookPart();
        var quest = new ScriptQuest(new QuestState("hunt"), world.Players[0], Compile(Good.Replace("kill 10 wolf", "kill 10000 wolf with party of 2", StringComparison.Ordinal)).Quest!.Script!);
        quest.Init();
        quest.State.SetName("field");
        var kill = quest.Events.Single(e => e.Kind == QuestEventKind.Kill);
        var wolf = new QuestEventArgs(QuestEventKind.Kill, 102, Victim: world.AnyMonster);
        for (var i = 0; i < 100; i++) _ = kill.Callback(wolf); // the array is made at the first

        var runs = 0; // the probe counts again when a GC comes in between
        AllocationProbe.Bytes(() =>
        {
            runs++;
            for (var i = 0; i < 1000; i++) _ = kill.Callback(wolf);
        }, attempts: 9).Should().Be(0); // the goal of 10000 is not reached, which would allocate

        quest.State.GetFlag("wolves").Should().Be(100 + 1000 * runs);
    }
}
