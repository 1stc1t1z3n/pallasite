using AwesomeAssertions;
using Pallasite.Game.Quest.Files;
using Pallasite.Game.Quest.Scripts;
using Xunit;

namespace Game.Tests;

/// <summary><c>--play-quest</c>: the shipped scripts in the terminal, by a file of commands and in every way. That its talk is the server's is E2E's <c>QuestPlayTests</c></summary>
public sealed class QuestPlayTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("quest-play").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private static string Shipped(string id)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "content", "quests"))) dir = dir.Parent;
        return Path.Combine(dir!.FullName, "content", "quests", id + ".quest");
    }

    private string Write(string name, string text)
    {
        var path = Path.Combine(_folder, name);
        File.WriteAllText(path, text.ReplaceLineEndings("\n"));
        return path;
    }

    private static async Task<(int? Code, string Told)> RunAsync(params string[] args)
    {
        await using var output = new StringWriter();
        var code = await QuestCheck.RunAsync(args, output, TestContext.Current.CancellationToken);
        return (code, output.ToString().ReplaceLineEndings("\n"));
    }

    private Task<(int? Code, string Told)> PlayAsync(string quest, string commands, params string[] more) =>
        RunAsync([QuestPlayTool.Option, Shipped(quest), QuestPlayTool.CommandsOption, Write("commands.txt", commands), .. more]);

    [Fact]
    public async Task AFileOfCommands_PlaysAQuestToItsPrizeAsync()
    {
        var (code, told) = await PlayAsync("sino_03", """
            talk woman          // the offer
            expect no way back
            0
            0
            expect The path of Body
            back
            expect Which path
            1
            0
            expect [step] skill
            skill
            expect [panel] Wolves 0/15
            kill wolf 14
            relog
            talk woman
            expect 1 Wolves still remain
            kill wolf
            logout
            login
            talk woman
            expect [yang] +3000
            state
            expect blue_potion 5
            """);

        told.Should().NotContain("\n! ");
        code.Should().Be(0);
    }

    [Fact]
    public async Task ItAnswersInTheLanguageAndForTheClassThatIsAskedForAsync()
    {
        var (code, told) = await PlayAsync("sino_03", "talk woman\n0\nexpect 0  Arma Encantada\n", "--language", "pt", "--class", "sura");

        code.Should().Be(0, told);
    }

    [Theory]
    [InlineData("talk woman\nexpect no such words", "! it was not shown: no such words")]
    [InlineData("talk nobody", "'nobody' is no person of the script: woman")]
    [InlineData("0", "! no question waits for an answer")]
    [InlineData("dance", "! that is not a command")]
    [InlineData("logout\ntalk woman", "! he is not in the game")]
    [InlineData("kill wolf 0", "! how many is a number from 1")]
    public async Task ACommandThatCannotBeDone_EndsTheFileWithAFaultAsync(string commands, string why)
    {
        var (code, told) = await PlayAsync("sino_03", commands);

        code.Should().Be(1);
        told.Should().Contain(why);
    }

    [Fact]
    public async Task AScriptWithAFault_IsNotPlayedAsync()
    {
        var bad = Write("bad.quest", (await File.ReadAllTextAsync(Shipped("sino_03"), TestContext.Current.CancellationToken)).Replace("quest sino_03", "quest bad", StringComparison.Ordinal).Replace("go hunt", "go fishing", StringComparison.Ordinal));

        foreach (var mode in new[] { QuestPlayTool.Option, QuestPlayTool.AllWaysOption })
        {
            var (code, told) = await RunAsync(QuestPlayTool.Option, bad, mode);
            code.Should().Be(1);
            told.Should().Contain("fishing");
        }

        (await RunAsync(QuestPlayTool.Option, "nothing.quest")).Code.Should().Be(1);
        (await RunAsync(QuestPlayTool.Option, Shipped("sino_03"), "--class", "monk")).Told.Should().Contain("warrior, ninja, sura, shaman");
    }

    private const string Scout = """
        // Everything a player can do, for a try.
        quest scout "Teste" | "Test"

        npc guard = 20354
        item claw = 30028
        monster dog = 101
        place mill = "old_mill"
        place gate = "gate_{kingdom}"

        start {
            from guard
            level 5
            offer {
                guard: "Olá." | "Hello."
            }
        }

        step walk {
            goal seen: arrive mill, gate "Lugares" | "Places"

            on done {
                go fight
            }
        }

        step fight {
            goal duel: finish duel level 10 other account "Duelo" | "Duel"
            goal dogs: kill 2 dog mounted "Cães" | "Dogs"

            on done {
                go give
            }
        }

        step give {
            goal claws: hand 2 claw to guard "Garras" | "Claws"
            back to guard "Voltar" | "Go back"

            on hand claw to guard {
                together {
                    take 1 claw
                    add 1 to claws
                }
                guard: "Obrigado." | "Thanks."
            }
            on talk guard {
                if not done {
                    guard: "Faltam {left:claws}." | "{left:claws} to go."
                    stop
                }
                finish {
                    yang 5
                }
                guard: "Adeus." | "Bye."
            }
        }
        """;

    [Fact]
    public async Task PlacesDuelsTheSaddleAndTheHand_CountAsInTheGameAsync()
    {
        var file = Write("scout.quest", Scout);
        var commands = Write("commands.txt", """
            talk guard
            leave               // with the window open
            0
            expect talk to me again
            talk guard
            0
            arrive mill
            expect Places 1/2
            arrive gate
            expect [step] fight
            duel 9
            duel 12
            expect Duel (done)
            kill dog
            state
            expect Dogs 0/2
            horse 1
            ride
            kill dog 2
            expect [step] give
            bag claw 2
            dismount
            hand claw to guard
            expect [bag] claw -1
            hand claw to guard
            talk guard
            expect [step] done
            """);

        var (code, told) = await RunAsync(QuestPlayTool.Option, file, QuestPlayTool.CommandsOption, commands);
        code.Should().Be(0, told);

        // without the realm's people it says who is missing, and does not start
        var empty = Directory.CreateDirectory(Path.Combine(_folder, "data")).FullName;
        (await RunAsync(QuestPlayTool.Option, file, "--data", empty)).Should().Match<(int? Code, string Told)>(r => r.Code == 1 && r.Told.Contains("no person or monster 20354"));
        (await RunAsync(QuestPlayTool.Option, file, "--data", Path.Combine(_folder, "none"))).Code.Should().Be(1);
        (await RunAsync(QuestPlayTool.Option, file, "--config", Write("bad.json", "{"))).Told.Should().Contain("config file cannot be read");
    }

    [Fact]
    public async Task TimeAndTheDiceObeyAsync()
    {
        // the Stable Boy's big test: the wait is drawn from 8 to 16 hours, and he pays the horse when it is over
        var (code, told) = await PlayAsync("horse_training", """
            level 40
            horse 10
            bag medal
            bag picture
            yang 500000
            talk boy
            0
            expect [step] big_11
            wait 29 minutes
            talk boy
            expect 1 min
            close
            goals
            roll 9
            talk boy
            expect [roll] 9 of 8 to 16
            wait 8 hours
            talk boy
            expect still needs 1 h
            wait 1 hour
            talk boy
            expect [horse] level 11
            """);

        told.Should().NotContain("\n! ");
        code.Should().Be(0);
    }

    /// <summary>Every shipped script, every way: nothing fails, the search ends, and a quest that has an end reaches it</summary>
    [Theory]
    [InlineData("sino_01", "", "[step] done")]
    [InlineData("sino_02", "", "[step] done")]
    [InlineData("sino_03", "", "The path of Mind. Are you sure?")]
    [InlineData("sino_04", "", "[step] done")]
    [InlineData("sino_05", "", "[step] done")]
    [InlineData("sino_06", "", "[step] done")]
    [InlineData("sino_07", "", "[step] done")]
    [InlineData("sino_d1", "", "You did today's round.")]
    [InlineData("horse", "", "[step] done")]
    [InlineData("horse_training", "level 40\nhorse 10", "Your horse is now level 11.")]
    [InlineData("horse_training", "level 60\nhorse 20", "Your horse is now level 21.")]
    [InlineData("soul_stone", "level 60\npath a\nskill 1", "The training failed. Your mind is not ready yet")]
    public async Task EveryWay_IsWalkedToItsEndAsync(string quest, string before, string reads)
    {
        var (code, told) = await PlayAsync(quest, before, QuestPlayTool.AllWaysOption);

        code.Should().Be(0, told);
        told.Should().NotContain("\n! ").And.NotContain("[log]").And.NotContain("it stops here");
        told.ReplaceLineEndings(" ").Replace("   ", " ", StringComparison.Ordinal).Replace("  ", " ", StringComparison.Ordinal).Should().Contain(reads);
    }
}
