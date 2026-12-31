using System.Net;
using System.Net.Sockets;
using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Players;
using Pallasite.Caching.InMemory;
using Pallasite.Game.Persistence;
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

    private const string Hunts = """
        // Hunts.
        quest hunts "Caçada" | "Hunt"

        monster dog = 101
        monster wolf = 102
        item potion = 27001

        start {
            by itself
            offer {
                tell "Escolhe." | "Choose."
            }
        }

        hunt 3: kill 3 dog or 2 wolf {
            yang 30
        }

        hunt 5: kill 5 dog or 4 wolf {
            yang 50 to 70
            item 1 potion
        }

        hunt 6: kill 1 dog {
            yang 60
        }
        """;

    /// <summary>A bonus for a time has no place in the window's prizes: the last page of the offer names it, and the chat says it when it is paid</summary>
    [Theory]
    [InlineData("pt", "30 minutes", "Bónus: Ataque +50, 30 min")]
    [InlineData("en", "30 minutes", "Bonus: Attack +50, 30 min")]
    [InlineData("pt", "2 hours", "Bónus: Ataque +50, 2 h")]
    [InlineData("en", "90 minutes", "Bonus: Attack +50, 1 h 30 min")]
    public async Task ABonusForATime_IsNamedInTheOffer_AndWhenItIsPaidAsync(string language, string time, string line)
    {
        var file = Write("boost.quest", """
            // One dog, one bonus.
            quest boost "Reforço" | "Boost"

            npc captain = 20355
            monster dog = 101

            start {
                from captain
                offer {
                    captain: "Um cão?" | "A dog?"
                }
            }

            step hunt {
                goal dogs: kill 1 dog "Cães" | "Dogs"
                back to captain "Volta" | "Back"

                on talk captain {
                    if done {
                        finish {
                            boost attack 50 for TIME
                        }
                        captain: "Toma." | "Here."
                    }
                }
            }
            """.Replace("TIME", time, StringComparison.Ordinal));
        var config = Write("appsettings.json", """{ "Game": { "Quests": { "Limits": { "TimedBonuses": { "attack": 50 } } } } }""");

        var (code, told) = await RunAsync(QuestPlayTool.Option, file, QuestPlayTool.CommandsOption, Write("commands.txt", "talk captain\n0\nkill dog\ntalk captain\n"), "--language", language, "--config", config);

        code.Should().Be(0, told);
        told.Split(line).Length.Should().Be(3, "once in the offer and once when it is paid: " + told);
    }

    /// <summary>
    /// The day after, a daily quest is offered again only from its level on. To a player under it the person says what <c>otherwise</c> has, and with no
    /// <c>otherwise</c> he is silent, as before the first time: no empty window
    /// </summary>
    [Theory]
    [InlineData("", "! captain has nothing to say to him now")]
    [InlineData(" otherwise \"Cresce.\" | \"Grow up.\"", "Grow up.")]
    public async Task ADailyQuestAtRest_IsSilentUnderItsLevel_UnlessItHasALineForThatAsync(string otherwise, string answer)
    {
        var file = Write("daily.quest", $$"""
            // One dog a day.
            quest daily "Diária" | "Daily"

            npc captain = 20355
            monster dog = 101

            start {
                from captain
                level 5{{otherwise}}
                daily "Amanhã." | "Tomorrow."
                offer {
                    captain: "Um cão?" | "A dog?"
                }
            }

            step hunt {
                goal dogs: kill 1 dog "Cães" | "Dogs"
                back to captain "Volta ao Capitão" | "Back to the Captain"

                on talk captain {
                    if done {
                        finish {
                            yang 10
                        }
                    }
                }
            }
            """);
        var (_, told) = await RunAsync(QuestPlayTool.Option, file, "--level", "5", QuestPlayTool.CommandsOption, Write("commands.txt", """
            talk captain
            0
            kill dog
            talk captain
            expect [yang] +10
            level 4
            talk captain
            expect Tomorrow.
            wait 1 day
            talk captain
            """));
        told.TrimEnd().Should().EndWith(answer);
    }

    private const string Letter = """
        // A letter is one hunt.
        quest letter "Carta" | "Letter"

        item easy = 50307
        item normal = 50308
        monster dog = 101

        start {
            on use easy, normal
            level 5 otherwise "Cresce." | "Grow up."
            repeats
            //offer
        }

        step hunt {
            goal dogs: kill 1 dog alone "Cães" | "Dogs"

            on done {
                finish {
                    experience 5
                    yang 10
                }
            }
        }
        """;

    private const string Asks = "offer {\n        tell \"Vais?\" | \"Will you go?\"\n    }";

    /// <summary>The item goes with the first step, a second one is refused and kept, and after the prize the next one begins the next round</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnItemThatBeginsAQuest_GoesWithTheFirstStep_AndTheNextOneIsKeptAsync(bool asks)
    {
        var (_, told) = await RunAsync(QuestPlayTool.Option, Write("letter.quest", Letter.ReplaceLineEndings("\n").Replace("//offer", asks ? Asks : "", StringComparison.Ordinal)), "--level", "4", QuestPlayTool.CommandsOption, Write("commands.txt", $"""
            bag easy 2
            bag normal 1
            use easy
            expect Grow up.
            level 5
            use easy
            {(asks ? "1\nuse easy\n0" : "")}
            expect [step] hunt
            use normal
            expect You have this quest already.
            kill dog
            expect [yang] +10
            use normal
            {(asks ? "0" : "")}
            expect [step] hunt
            kill dog
            expect [yang] +10
            use easy
            {(asks ? "0" : "")}
            expect [step] hunt
            use normal
            """.Replace("\n\n", "\n", StringComparison.Ordinal)));
        told.TrimEnd().Should().EndWith("he has no normal: 'bag normal 1' puts one there", "two letters and one of the other kind were three hunts");
    }

    /// <summary>Two uses before the first is written, and an offer that is accepted when the item is no longer there</summary>
    [Fact]
    public async Task OneItemBeginsOneQuest_WhateverHappensMeanwhileAsync()
    {
        using var play = (await QuestPlay.StartAsync(Write("letter.quest", Letter.ReplaceLineEndings("\n").Replace("//offer", Asks, StringComparison.Ordinal)), new QuestPlayOptions { Level = 5 }, 0, _ => { }, TestContext.Current.CancellationToken))!;
        play.Put("easy", 1);
        play.Use("easy").Should().BeNull();
        play.Use("easy").Should().NotBeNull("the offer waits for his answer");
        play.EmptyBag();
        play.Answer(0);
        play.State.Name.Should().Be("", "without the item there is no quest");

        play.Put("easy", 1);
        play.Use("easy").Should().BeNull();
        play.Answer(0);
        (play.State.Name, play.Use("easy")).Should().Be(("hunt", "he has no easy: 'bag easy 1' puts one there"));
    }

    /// <summary>One at a time and in their order, also for who has passed their levels; the choice stays, and a full bag loses nothing</summary>
    [Fact]
    public async Task HuntsComeOneByOne_AndNoneIsLostAsync()
    {
        var file = Write("hunts.quest", Hunts);
        var (code, told) = await RunAsync(QuestPlayTool.Option, file, "--level", "2", QuestPlayTool.CommandsOption, Write("commands.txt", """
            letter
            level 9
            expect [line] Hunt 3: 'letter' opens it
            letter
            expect 1  2 wolf
            2
            expect Come back whenever you like.
            letter
            1
            expect [step] hunt_3_wolf
            kill dog 3
            expect [yang]
            """));
        told.Should().EndWith("! it was not shown: [yang]\n", "a dog counts for nobody who chose the wolves");
        code.Should().Be(1);

        (code, told) = await RunAsync(QuestPlayTool.Option, file, "--level", "9", QuestPlayTool.CommandsOption, Write("commands.txt", """
            letter
            1
            kill wolf
            relog
            letter
            expect wolf 1/2
            kill wolf
            expect [yang] +30
            expect [line] Hunt 5: 'letter' opens it
            letter
            expect 0  5 dog
            0
            bag full
            roll 61
            kill dog 5
            expect You have no room
            letter
            expect You have no room
            bag empty
            roll 70
            letter
            expect [yang] +70
            expect [bag] potion +1
            expect [line] Hunt 6: 'letter' opens it
            letter
            0
            kill dog
            expect [step] done
            relog
            letter
            state
            expect 160 yang, level 9
            """));
        told.Should().NotContain("\n! ");
        code.Should().Be(0);
        (await RunAsync(QuestPlayTool.Option, file, QuestPlayTool.AllWaysOption)).Code.Should().Be(0, "it comes to every hunt, with the level that each asks");
    }

    /// <summary>The script has changed since he was here: a hunt that is new above the last one he was paid for comes, one below does not, and a kind that is gone is chosen again</summary>
    [Theory]
    [InlineData("done", 3, "Hunt 5")]
    [InlineData("done", 4, "Hunt 5")]
    [InlineData("done", 6, null)]
    [InlineData("", 6, null)]
    [InlineData("hunt_5_boar", 3, "Hunt 5")]
    [InlineData("hunt_4_dog", 3, "Hunt 5")]
    public async Task HuntsThatWereAddedOrTakenOut_FollowTheLastOnePaidAsync(string state, int paid, string? waits)
    {
        using var play = await QuestPlay.StartAsync(Write("hunts.quest", Hunts), new QuestPlayOptions(9, EPlayerClassGendered.WARRIOR_MALE, EEmpire.SHINSOO, Language.En), 0, _ => { }, TestContext.Current.CancellationToken);
        var saved = new QuestState("hunts");
        saved.SetName(state);
        saved.SetFlag("paid_level", paid);
        saved.SetFlag("killed", 1);

        play!.ComeIn([saved.ToData(null)]);

        play.Waiting.Should().Be(waits);
        play.State.GetFlag("paid_level").Should().Be(paid);
    }

    /// <summary>A quest with steps comes by itself too: from its level on, after another quest, with a choice of its own</summary>
    [Fact]
    public async Task AQuestWithSteps_ComesByItselfAsync()
    {
        var file = Write("calling.quest", """
            // A calling.
            quest calling "Chamamento" | "The Calling"

            monster dog = 101
            item blade = 19
            saved way one of blade_way = 1, dog_way = 2

            start {
                by itself
                level 5 to 8
                after first_hunt
                offer {
                    tell "Queres?" | "Do you want it?"
                }
                on accept {
                    tell "Como?" | "How?"
                    choose {
                        option "Lâmina" | "Blade" {
                            set way to blade_way
                            go armed
                        }
                        option "Cães" | "Dogs" {
                            set way to dog_way
                            go dogs
                        }
                        option "Nada" | "Nothing" {
                        }
                    }
                    go start
                }
            }

            step armed {
                goal worn: wear blade "Lâmina" | "Blade"

                on done {
                    go dogs
                }
            }

            step dogs {
                goal kills: kill 1 dog "Cão" | "Dog"

                on done {
                    finish {
                        yang 5
                    }
                }
            }
            """);
        var (code, told) = await RunAsync(QuestPlayTool.Option, file, "--level", "4", QuestPlayTool.CommandsOption, Write("commands.txt", """
            wear blade
            letter
            level 9
            letter
            level 8
            expect [line] The Calling: 'letter' opens it
            letter
            0
            expect 2  Nothing
            2
            letter
            0
            0
            expect [step] dogs
            relog
            kill dog
            expect [yang] +5
            expect [step] done
            """));

        told.Should().NotContain("\n! ");
        code.Should().Be(0);
        told.Split('\n').Count(l => l.StartsWith("[line]", StringComparison.Ordinal)).Should().Be(1, "above and below its levels it is not there, and a no leaves it there");
    }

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

    private static readonly string Scout = """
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
        """.ReplaceLineEndings("\n");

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

    /// <summary>
    /// It asks nobody anything, whatever the realm's settings name: a server that runs on the same machine keeps its players and its cache, and the auth server
    /// gets no call. The settings here all lead to one place that listens, and nobody knocks
    /// </summary>
    [Fact]
    public async Task WithTheSettingsOfARealm_NothingIsConnectedToAsync()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var config = Write("appsettings.json", $$"""
            {
              "Database": { "Provider": "mysql", "ConnectionString": "Server=127.0.0.1;Port={{port}};Database=game;Uid=u;Pwd=p;" },
              "Hosting": { "Port": {{port}}, "game": { "Database": { "Provider": "mysql", "ConnectionString": "Server=127.0.0.1;Port={{port}};Uid=u;Pwd=p;" } } },
              "Cache": { "Host": "127.0.0.1", "Port": {{port}}, "Password": "p" },
              "Auth": { "BaseUrl": "http://127.0.0.1:{{port}}", "Credential": "0123456789012345678901234567890123456789" },
              "Management": { "Enabled": true, "Url": "http://127.0.0.1:{{port}}" },
              "OTEL_EXPORTER_OTLP_ENDPOINT": "http://127.0.0.1:{{port}}"
            }
            """);

        // it takes, gives, trains and pays: everything that would write
        var (code, told) = await PlayAsync("horse_training", "level 40\nhorse 10\nskip big_21", QuestPlayTool.AllWaysOption, "--config", config);
        code.Should().Be(0, told);
        (code, told) = await PlayAsync("soul_stone", "level 60\npath a\nskill 1", QuestPlayTool.AllWaysOption, "--config", config);
        code.Should().Be(0, told);
        listener.Pending().Should().BeFalse("nobody was asked");

        using var play = await QuestPlay.StartAsync(Shipped("sino_01"), new QuestPlayOptions { Config = config }, 0, _ => { }, TestContext.Current.CancellationToken);
        using var scope = play!.Services.CreateScope();
        var has = scope.ServiceProvider;
        has.GetService<StackExchange.Redis.IConnectionMultiplexer>().Should().BeNull();
        has.GetRequiredService<ICacheManager>().Shared.Should().BeOfType<InMemoryRedisStore>();
        has.GetRequiredService<ICacheManager>().Server.Should().BeOfType<InMemoryRedisStore>();
        has.GetService<WriteBehindQueue>().Should().BeNull();
        var database = has.GetRequiredService<GameDbContext>();
        database.GetType().Name.Should().Be("NoDatabase");
        FluentActions.Invoking(() => database.Players.Any()).Should().Throw<ArgumentNullException>("it has not even an environment to be set up in");
        (has.GetService<ISanctionService>(), has.GetService<IAccountLanguageWriter>(), has.GetService<IDeleteCodeChecker>(), has.GetService<IHttpClientFactory>()).Should().Be((null, null, null, null));
        listener.Pending().Should().BeFalse();
    }

    private static readonly string Gift = """
        // A gift in the middle, a hunt, and a prize at the end.
        quest q_gift "Um" | "One"

        npc smith = 20016
        monster wolf = 102
        item helmet = 12200

        start {
            from smith
            level 5
            offer {
                smith: "Vai." | "Go."
            }
        }

        step fetch {
            goal talk smith "Falar" | "Talk"

            on talk smith {
                pay gift {
                    item helmet
                }
                go hunt
            }
        }

        step hunt {
            goal wolves: kill 3 wolf "Lobos" | "Wolves"
            back to smith "Voltar" | "Go back"

            on talk smith {
                if not done {
                    smith: "Faltam." | "Not yet."
                    stop
                }
                finish {
                    yang 100
                }
            }
        }
        """.ReplaceLineEndings("\n");

    /// <summary>
    /// The rows that a quest in JSON saved (the step, the counts by their flags, <c>done</c>, or <c>rest</c> with its day), read as at a login into the script that
    /// took its place: one with the same names, and one where all of them are others, with the <c>was</c> that says so. The gift was given on the way out of its
    /// step and nothing marked it: the step after it is the only thing that tells
    /// </summary>
    [Theory]
    [InlineData("done", 0, false)]
    [InlineData("done", 3, false)]
    [InlineData("hunt", 0, true)]
    [InlineData("hunt", 2, true)]
    [InlineData("hunt", 3, true)]
    public async Task WhatAJsonQuestSaved_IsNotPaidAgainAsync(string step, int wolves, bool open)
    {
        var others = Gift.Replace("step fetch {", "step errand was fetch {", StringComparison.Ordinal).Replace("step hunt {", "step chase was hunt {", StringComparison.Ordinal)
            .Replace("goal wolves:", "goal prey was wolves:", StringComparison.Ordinal).Replace("go hunt", "go chase", StringComparison.Ordinal).Replace("pay gift", "pay present", StringComparison.Ordinal);
        foreach (var script in new[] { Gift, others })
        {
            using var play = await PlayWithAsync("q_gift", script, step, wolves == 0 ? [] : [KeyValuePair.Create("wolves", wolves)]);

            play.State.Name.Should().Be(open ? script == Gift ? "hunt" : "chase" : "done");
            for (var i = 0; i < 3; i++)
            {
                // he does all that he can, again and again
                play.Talk("smith");
                if (play.Waits == 2) play.Answer(0);
                play.Close();
                play.Kill("wolf", 3);
            }

            play.Bag.Should().BeEmpty("the gift was given before");
            play.Player.Player.Gold.Should().Be(open ? 100u : 0u, "the prize that he had not got comes once, and one that he had does not");
        }
    }

    /// <summary>A round that was done today rests until the next day, by the day that the JSON quest saved</summary>
    [Fact]
    public async Task TheRestOfAJsonQuest_LastsUntilTheNextDayAsync()
    {
        var script = await File.ReadAllTextAsync(Shipped("sino_d1"), TestContext.Current.CancellationToken);
        var others = script.Replace("step run {", "step round was run {", StringComparison.Ordinal).Replace("goal kills:", "goal prey_count was kills:", StringComparison.Ordinal).Replace(":kills}", ":prey_count}", StringComparison.Ordinal);
        foreach (var text in new[] { script, others })
        {
            int today;
            using (var look = await PlayWithAsync("sino_d1", text, "", [])) today = look.Player.QuestDay;
            using var play = await PlayWithAsync("sino_d1", text, "rest", [KeyValuePair.Create("day", today)]);

            play.Talk("captain").Should().BeNull();
            play.Waits.Should().NotBe(2, "he is told to come back tomorrow, and asked nothing");
            play.Close();
            play.Kill("prey", 30);
            play.Talk("captain");
            (play.State.Name, play.Player.Player.Gold, play.Bag.Count).Should().Be(("rest", 0u, 0));

            play.Close();
            play.Wait(TimeSpan.FromDays(1));
            play.Talk("captain");
            play.Waits.Should().Be(2, "the next day it is offered");
        }
    }

    private async Task<QuestPlay> PlayWithAsync(string id, string script, string step, KeyValuePair<string, int>[] flags)
    {
        var told = new List<string>();
        var play = await QuestPlay.StartAsync(Write(id + ".quest", script), new QuestPlayOptions(), 0, told.Add, TestContext.Current.CancellationToken);
        play.Should().NotBeNull(string.Join('\n', told));
        play!.ComeIn([new QuestStateData(id, step, flags)]);
        foreach (var before in play.Script.After) play.Finished(before);
        return play;
    }

    /// <summary>
    /// The script of the guide with rides and hunts in the saddle: they are walked to the report, and what gets him out of them is told. What another horse has is
    /// named, and is a fault until the file says that it is for another player
    /// </summary>
    [Fact]
    public async Task ARideIsFollowedToItsEnd_AndTheStepsNobodyCameToAreAFaultAsync()
    {
        var text = await File.ReadAllTextAsync(Path.Combine(QuestScriptTests.Repository(), "docs", "guide", "guides", "horse-training.md"), TestContext.Current.CancellationToken);
        var file = Write("horse_training.quest", text.ReplaceLineEndings("\n").Split("```quest\n")[1].Split("```")[0]);
        Task<(int? Code, string Told)> WaysAsync(string before) => RunAsync(QuestPlayTool.Option, file, QuestPlayTool.AllWaysOption, QuestPlayTool.CommandsOption, Write("commands.txt", before));

        var (code, told) = await WaysAsync("level 40\nhorse 3\nmap play\nride");

        code.Should().Be(1);
        told.Should().Contain("== step ride_2").And.Contain("-- gets off\n[chat] The test failed.").And.Contain("-- is put elsewhere\n[chat] You were taken somewhere else")
            .And.Contain("== step back == Report the test").And.Contain("[bag] medal -1\n[horse] level 4")
            .And.Contain("! he never came to: ride_6, hunt_12, hunt_20, big_11, big_21, bigdone, bigwait.");

        (code, told) = await WaysAsync("level 40\nhorse 3\nmap play\nride\nskip ride_6 hunt_12 hunt_20 big_11 big_21\nskip bigdone bigwait");
        code.Should().Be(0, told);

        // on foot he is turned away, so the ride itself is missed too
        (code, told) = await WaysAsync("level 40\nhorse 3\nmap play");
        code.Should().Be(1);
        told.Should().Contain("! he never came to: ride_2,");

        (await WaysAsync("skip nowhere")).Should().Be((1, "! skip: there is no step 'nowhere'\n"));
    }

    [Fact]
    public async Task TheSameTalkWithOtherNumbers_IsToldOnce_AndWhatIsPaidIsToldAsync()
    {
        var file = Write("scout.quest", Scout.Replace("hand 2 claw", "hand 20 claw", StringComparison.Ordinal).Replace("yang 5\n", "yang 5\n                    item 3 claw\n", StringComparison.Ordinal));

        var (code, told) = await RunAsync(QuestPlayTool.Option, file, QuestPlayTool.AllWaysOption);

        code.Should().Be(0, told);
        told.Split("to go.").Should().HaveCount(2, "it is one line");
        told.Should().Contain("  1..20 to go.").And.Contain("-- hand claw to guard\n  Thanks.\n[bag] claw -1")
            .And.Contain("  Bye.\n[step] done\n[bag] claw +3\n[yang] +5").And.Contain("-- talk guard (with a full bag)");
    }

    /// <summary>What a monster drops for the quest is told, with room for it or not, and a bag with some places left takes that much</summary>
    [Fact]
    public async Task WhatFalls_IsTold_AndABagMayHaveSomePlacesLeftAsync()
    {
        var file = Write("scout.quest", Scout.Replace("    back to guard \"Voltar\"", "    drop claw from dog 100% up to 2 tradeable\n    back to guard \"Voltar\"", StringComparison.Ordinal));
        var commands = Write("commands.txt", """
            talk guard
            0
            goals
            goals
            expect [step] give
            bag full
            kill dog
            expect [drop] claw 1
            expect stays on the ground
            bag full 1
            kill dog 2
            expect [drop] claw 2, which he may trade
            expect [bag] claw +2
            """);

        var (code, told) = await RunAsync(QuestPlayTool.Option, file, QuestPlayTool.CommandsOption, commands);

        code.Should().Be(0, told);
        told.Split("\n[drop] his bag is full").Should().HaveCount(2, "the two claws share the place that was left");
        (await RunAsync(QuestPlayTool.Option, file, QuestPlayTool.CommandsOption, Write("commands.txt", "bag full 1000"))).Told.Should().Contain("places of his bag are free");
    }

    /// <summary>Less damage from hits, for good: the point that the fight reads (<see cref="HitBonusTests"/>) has it, after the payment and after a login</summary>
    [Fact]
    public async Task ResistHits_IsALastingBonusThatTheFightReadsAsync()
    {
        using var play = await PlayWithAsync("q_gift", Gift.Replace("finish {\n            yang 100", "finish last {\n            bonus resist_hits 15", StringComparison.Ordinal), "hunt", [KeyValuePair.Create("wolves", 3)]);
        int Point() => (int)play.Player.GetPoint(Pallasite.API.Game.Types.Entities.EPoint.NORMAL_HIT_DEFEND_BONUS);
        Point().Should().Be(0);

        play.Talk("smith");

        play.State.Name.Should().Be("done");
        Point().Should().Be(15);
        play.GoAway();
        play.ComeBack();
        play.Player.RefreshLastingBonuses();
        Point().Should().Be(15);
        new Pallasite.Game.Extensions.QuestLimits { LastingBonuses = { ["resist_hits"] = 15 } }.LastingBonusesAreValid.Should().BeTrue();
    }

    /// <summary>What fills the bag comes from the realm's own table. The one here has a bow of two places, a potion and a ring</summary>
    [Theory]
    [InlineData("item_proto_places", 0)]
    [InlineData("item_proto", 1)] // one item, of two places: nothing in it fills a bag
    public async Task AFullBag_IsFullWithTheRealmsDataTooAsync(string items, int expected)
    {
        var data = Directory.CreateDirectory(Path.Combine(_folder, "data")).FullName;
        File.Copy(Path.Combine("Fixtures", items), Path.Combine(data, "item_proto"));
        File.Copy(Path.Combine("Fixtures", "mob_proto"), Path.Combine(data, "mob_proto"));
        var file = Write("q_gift.quest", """
            // A prize, and nothing before it.
            quest q_gift "Um" | "One"

            npc smith = 101
            item bow = 10

            full "Faz espaço." | "Make room."

            start {
                from smith
                level 1
                offer {
                    smith: "Olá." | "Hello."
                }
            }

            step talk {
                goal talk smith "Falar" | "Talk"

                on talk smith {
                    finish {
                        item bow
                    }
                }
            }
            """);

        var (code, told) = await RunAsync(QuestPlayTool.Option, file, "--data", data, QuestPlayTool.CommandsOption, Write("commands.txt", "talk smith\n0\nbag full\ntalk smith\nexpect Make room.\nbag empty\ntalk smith\nexpect [bag] bow +1"));
        var (all, ways) = await RunAsync(QuestPlayTool.Option, file, "--data", data, QuestPlayTool.AllWaysOption);

        code.Should().Be(expected, told);
        all.Should().Be(expected, ways);
        if (expected == 0) ways.Should().Contain("-- talk smith (with a full bag)\n  Make room.");
        else (told + ways).Split("! the bag cannot be filled").Should().HaveCount(3, "both say it");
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
    [InlineData("horse_training", "level 40\nhorse 10\nskip big_21", "Your horse is now level 11.")]
    [InlineData("horse_training", "level 60\nhorse 20\nskip big_11", "Your horse is now level 21.")]
    [InlineData("soul_stone", "level 60\npath a\nskill 1", "The training failed. Your mind is not ready yet")]
    public async Task EveryWay_IsWalkedToItsEndAsync(string quest, string before, string reads)
    {
        var (code, told) = await PlayAsync(quest, before, QuestPlayTool.AllWaysOption);

        code.Should().Be(0, told);
        told.Should().NotContain("\n! ").And.NotContain("[log]").And.NotContain("it stops here");
        told.ReplaceLineEndings(" ").Replace("   ", " ", StringComparison.Ordinal).Replace("  ", " ", StringComparison.Ordinal).Should().Contain(reads);
    }
}
