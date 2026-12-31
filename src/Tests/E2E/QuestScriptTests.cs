using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Exchange;
using Pallasite.API.Packets.Party;
using Pallasite.API.Packets.Quest;
using Pallasite.Game.Persistence;
using Pallasite.Game.Quest;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;
using QuestPage = Pallasite.HeadlessClient.QuestPage;

namespace E2E;

/// <summary>
/// The quest language (docs/design/quests/quest-language.md) played by a bot: the second and the third example of the page for writers, as they are written
/// there. A choice that is remembered over a new login, a hunt that ends by itself, a payment in the middle, the prize once
/// </summary>
public sealed class QuestScriptTests
{
    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;
    private const uint Dog = TestServer.WildDog, Wolf = 102;

    private static string Example(string id)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "content", "quests"))) dir = dir.Parent;
        var page = File.ReadAllText(Path.Combine(dir!.FullName, "docs", "guide", "guides", "writing-quests.md")).ReplaceLineEndings("\n");
        return page.Split("```quest\n").Skip(1).Select(b => b[..b.IndexOf("```", StringComparison.Ordinal)]).Single(s => s.Contains($"\nquest {id} ", StringComparison.Ordinal));
    }

    private static TestServer NewServer(string? realm = null) => new()
    {
        QuestTexts = new Dictionary<string, string>(realm is null ? [] : [KeyValuePair.Create("realm.json", realm)]) { ["first_hunt.quest"] = Example("first_hunt"), ["mill_sheep.quest"] = Example("mill_sheep"), ["clear_road.quest"] = Example("clear_road"), ["long_tale.quest"] = Tale },
        ExtraExperience = string.Concat(Enumerable.Range(6, 16).Select(n => $"{n * 1000}\n")),
        GameSettings = o => o.Quests.RefuseBadTexts = true,
        Npcs = [Newcomer.Captain, Newcomer.Guard],
        Copies = [Wolf, 171, 172],
    };

    /// <summary>One person with two numbers: the Captain's and the Guard's</summary>
    private static readonly string Gates = """
        // The keepers of two gates are one person to the quest.
        quest two_gates "Os Portões" | "The Gates"

        npc keeper = 20355, 20354
        item claw = 30028

        start {
            from keeper
            level 5
            offer {
                keeper: "Traz 2 garras a qualquer portão." | "Bring 2 claws to either gate."
            }
        }

        step gather {
            goal claws: bring 2 claw to keeper "Garras" | "Claws"

            on talk keeper {
                if not done {
                    keeper: "Falta {left:claws}." | "{left:claws} to go."
                    stop
                }
                finish {
                    yang 700
                }
                keeper: "Está pago." | "It is paid."
            }
        }
        """.ReplaceLineEndings("\n");

    private static readonly string Tale = """
        // A person who talks for two pages, in one text.
        quest long_tale "O Conto" | "The Tale"

        npc guard = 20354
        npc captain = 20355

        start {
            from guard
            level 5 to 5
            offer {
                guard: "Quando eu era novo, esta aldeia tinha um sino que se ouvia até ao rio. Tocava de manhã, ao meio-dia e quando havia *perigo a sério, daquele que não espera por ninguém*. Uma noite caiu do céu uma pedra negra e o sino calou-se. Desde então ninguém dorme descansado, e os lobos vêm beber à fonte da praça como se fosse deles. Diz isto ao {npc:captain|Capitão}." |
                    "Short."
            }
        }

        step news {
            goal talk captain "Contar ao Capitão" | "Tell the Captain"

            on talk captain {
                finish {
                    yang 10
                }
            }
        }
        """.ReplaceLineEndings("\n");

    private sealed class Clock : TimeProvider
    {
        public TimeSpan Ahead { get; set; }
        public override DateTimeOffset GetUtcNow() => new DateTimeOffset(2030, 3, 1, 12, 0, 0, TimeSpan.Zero) + Ahead;
    }

    private static readonly string Blade = """
        // The blade is ready two hours after it was ordered.
        quest the_blade "A Lâmina" | "The Blade"

        npc guard = 20354

        saved ready_at time

        start {
            from guard
            level 5
            offer {
                guard: "Faço-te uma lâmina." | "I can make you a blade."
            }
            on accept {
                set ready_at to now + 2 hours
                go cooling
            }
        }

        step cooling {
            goal talk guard "Buscar a lâmina" | "Fetch the blade"

            on talk guard {
                if now < ready_at {
                    guard: "Volta daqui a {left:ready_at}." | "Come back in {left:ready_at}."
                    stop
                }
                finish {
                    yang 70
                }
                guard: "Está pronta." | "It is ready."
            }
        }
        """.ReplaceLineEndings("\n");

    /// <summary>A saved moment runs on the clock of the server while the player is away, and is still there when he comes back</summary>
    [Fact]
    public async Task ASavedMoment_IsWaitedFor_AlsoWhileHeIsAwayAsync()
    {
        const string Id = "the_blade";
        var ct = TestContext.Current.CancellationToken;
        var clock = new Clock();
        await using var server = new TestServer
        {
            ReplaceServices = services => services.AddSingleton<TimeProvider>(clock),
            QuestTexts = new Dictionary<string, string> { ["first_hunt.quest"] = Example("first_hunt"), ["the_blade.quest"] = Blade },
            GameSettings = o => o.Quests.RefuseBadTexts = true,
            Npcs = [Newcomer.Captain, Newcomer.Guard],
            Copies = [Wolf],
        };
        await server.InitializeAsync();
        var s = await EnterAsync(server, ct, level: 5);
        var characterId = s.Player.Player.Id;
        await s.TalkAsync(s.Guard, "Faço-te uma lâmina");
        await s.Bot.AnswerQuestAsync(0, ct);
        await s.WaitAsync(Id, "cooling");
        (await s.TalkAsync(s.Guard, "Volta")).Text.Should().Contain("Volta daqui a 2 h.");
        var readyAt = await server.ReadAsync(() => s.Of(Id).State.GetFlag("ready_at"));
        readyAt.Should().Be((int)(clock.GetUtcNow() - new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero)).TotalSeconds + 7200, "seconds since 2026, as the server's own quests save them");

        await s.Bot.DisposeAsync();
        await TestServer.WaitUntilAsync(async () => server.World.GetPlayer("Guioes") is null && (await SavedAsync(server, characterId, Id))?.Flags.Any(f => f.Key == "ready_at" && f.Value == readyAt) == true, "the logout saved the moment", ct);
        clock.Ahead = TimeSpan.FromMinutes(119);
        s = await EnterAsync(server, ct, level: 5);
        await using var _ = s.Bot;
        (await s.TalkAsync(s.Guard, "Volta")).Text.Should().Contain("Volta daqui a 1 min.");
        await s.Bot.ContinueQuestAsync(ct);
        s.Of(Id).State.Name.Should().Be("cooling");

        clock.Ahead = TimeSpan.FromHours(2);
        var gold = s.Player.Player.Gold;
        await s.TalkAsync(s.Guard, "Está pronta");
        await s.WaitAsync(Id, "done");
        s.Player.Player.Gold.Should().Be(gold + 70);
    }

    private static readonly string Forge = """
        // The Guard has a blade made, for yang and claws.
        quest the_forge "A Forja" | "The Forge"

        npc guard = 20354
        item claw = 30028
        item potion = 27001

        saved handed yes or no

        start {
            from guard
            level 5
            offer {
                guard: "Custa 500 yang." | "It costs 500 yang."
            }
            on accept {
                together {
                    take 500 yang
                    go gather
                } otherwise {
                    guard: "Não tens 500 yang." | "You do not have 500 yang."
                }
            }
        }

        step gather {
            goal talk guard "Levar as garras" | "Take the claws"

            on talk guard {
                if not handed {
                    together {
                        take 3 claw
                        set handed to yes
                    }
                    guard: "Agora mais uma." | "Now one more."
                    stop
                }
                finish {
                    take 1 claw
                    item 2 potion
                    yang 70
                }
                guard: "Está pronta." | "It is ready."
            }
        }
        """.ReplaceLineEndings("\n");

    /// <summary>A script takes yang and items, from as many stacks as it needs, all or nothing; without them he reads so and stays where he was</summary>
    [Fact]
    public async Task WhatAScriptTakes_GoesWithWhatItChanges_OrNothingDoesAsync()
    {
        const string Id = "the_forge";
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer
        {
            QuestTexts = new Dictionary<string, string> { ["first_hunt.quest"] = Example("first_hunt"), ["the_forge.quest"] = Forge },
            GameSettings = o => o.Quests.RefuseBadTexts = true,
            Npcs = [Newcomer.Captain, Newcomer.Guard],
            Copies = [Wolf],
        };
        await server.InitializeAsync();
        var s = await EnterAsync(server, ct, level: 5);
        await using var _ = s.Bot;
        int Claws() => s.Player.Inventory.Items.Where(i => i.ItemId == TestServer.QuestClaw).Sum(i => i.Count);

        await server.OnTheTickAsync(() => s.Player.SetPoint(EPoint.GOLD, 499));
        await s.TalkAsync(s.Guard, "Custa 500");
        await s.Bot.AnswerQuestAsync(0, ct);
        (await s.ReadAsync()).Text.Should().Contain("Não tens 500 yang.");
        await s.Bot.ContinueQuestAsync(ct);
        (s.Of(Id).State.Name, s.Player.Player.Gold).Should().Be(("", 499u));

        await server.OnTheTickAsync(() => s.Player.SetPoint(EPoint.GOLD, 600));
        await s.TalkAsync(s.Guard, "Custa 500");
        await s.Bot.AnswerQuestAsync(0, ct);
        await s.WaitAsync(Id, "gather");
        s.Player.Player.Gold.Should().Be(100);

        await server.GiveItemAsync(s.Player, TestServer.QuestClaw, i => i.Count = 2);
        await s.TalkAsync(s.Guard, "Não tens contigo o que é preciso.");
        await s.Bot.ContinueQuestAsync(ct);
        await server.OnTheTickAsync(() => (Claws(), s.Of(Id).State.GetFlag("handed")).Should().Be((2, 0), "two of three are not taken"));

        await server.GiveItemAsync(s.Player, TestServer.QuestClaw, i => i.Count = 2);
        await server.OnTheTickAsync(() => s.Player.Inventory.Items.Count(i => i.ItemId == TestServer.QuestClaw).Should().Be(2, "they are two stacks"));
        await s.TalkAsync(s.Guard, "Agora mais uma.");
        await s.Bot.ContinueQuestAsync(ct);
        await server.OnTheTickAsync(() => (Claws(), s.Of(Id).State.GetFlag("handed")).Should().Be((1, 1)));

        await s.TalkAsync(s.Guard, "Está pronta.");
        await s.WaitAsync(Id, "done");
        await server.OnTheTickAsync(() => (Claws(), s.Player.Player.Gold).Should().Be((0, 170u)));
        await server.OnTheTickAsync(() => s.Player.Inventory.Items.Where(i => i.ItemId == Newcomer.RedPotion).Sum(i => i.Count).Should().Be(2));
    }

    private static readonly string Trade = """
        // The Guard changes a claw for a potion, as often as he is asked, with a wait after each.
        quest the_trade "A Troca" | "The Trade"

        npc guard = 20354
        monster dog = 101
        item claw = 30028
        item potion = 27001

        saved wait time

        start {
            from guard
            level 5
            repeats
            offer {
                if now < wait {
                    guard: "Ainda faltam {left:wait}." | "{left:wait} to go."
                    stop
                }
                if horse_health <= 10 or horse_stamina <= 10 {
                    guard: "O teu cavalo está cansado." | "Your horse is tired."
                    stop
                }
                guard: "Uma garra por uma poção?" | "A claw for a potion?"
            }
            on accept {
                if not has claw {
                    guard: "Não tens uma garra." | "You have no claw."
                    go start
                }
                set wait to now + 12 to 24 hours
                go dogs
            }
        }

        step dogs {
            goal dogs: kill 1 dog "Cães" | "Dogs"

            on talk guard {
                if not done {
                    guard: "Desistes?" | "Do you give up?"
                    choose {
                        option "Desisto." | "I do." {
                            go start
                        }
                        option "Não." | "No." {
                        }
                    }
                    stop
                }
                finish {
                    take 1 claw
                    item 1 potion
                    horse level next
                }
                guard: "O teu cavalo tem nível {horse_level}." | "Your horse is level {horse_level}."
            }
        }
        """.ReplaceLineEndings("\n");

    /// <summary>A quest that repeats is offered again at once: after its end, when he gives up, and when he may not begin. The wait it draws stays through all of it</summary>
    [Fact]
    public async Task AQuestThatRepeats_IsOfferedAgain_AndItsWaitStaysAsync()
    {
        const string Id = "the_trade";
        var ct = TestContext.Current.CancellationToken;
        var clock = new Clock();
        await using var server = new TestServer
        {
            ReplaceServices = services => services.AddSingleton<TimeProvider>(clock),
            QuestTexts = new Dictionary<string, string> { ["first_hunt.quest"] = Example("first_hunt"), ["the_trade.quest"] = Trade.Replace("dog = 101", $"dog = {Dog}", StringComparison.Ordinal) },
            GameSettings = o => o.Quests.RefuseBadTexts = true,
            Npcs = [Newcomer.Captain, Newcomer.Guard],
            Copies = [Wolf],
        };
        await server.InitializeAsync();
        var s = await EnterAsync(server, ct, level: 5);
        await using var _ = s.Bot;
        int Many(uint item) => s.Player.Inventory.Items.Where(i => i.ItemId == item).Sum(i => i.Count);
        async Task AcceptAsync()
        {
            await s.TalkAsync(s.Guard, "Uma garra por uma poção?");
            await s.Bot.AnswerQuestAsync(0, ct);
        }

        await s.TalkAsync(s.Guard, "O teu cavalo está cansado."); // he has none
        await s.Bot.ContinueQuestAsync(ct);
        await server.OnTheTickAsync(() =>
        {
            s.Player.GiveHorse(5);
            s.Player.Player.HorseStamina = 300; // a tenth
        });
        await s.TalkAsync(s.Guard, "O teu cavalo está cansado.");
        await s.Bot.ContinueQuestAsync(ct);
        await server.OnTheTickAsync(() => s.Player.Player.HorseStamina = 301);
        await AcceptAsync();
        (await s.ReadAsync()).Text.Should().Contain("Não tens uma garra.");
        await s.Bot.ContinueQuestAsync(ct);
        await server.OnTheTickAsync(() => (s.Of(Id).State.Name, s.Of(Id).State.GetFlag("wait")).Should().Be(("", 0)));

        await server.GiveItemAsync(s.Player, TestServer.QuestClaw, i => i.Count = 2);
        (int, int) asked = default;
        await server.OnTheTickAsync(() => s.Player.RollInclusive = (low, high) =>
        {
            asked = (low, high);
            return 13;
        });
        await AcceptAsync();
        await s.WaitAsync(Id, "dogs");
        asked.Should().Be((12, 24), "whole hours are drawn");
        var wait = await server.ReadAsync(() => s.Of(Id).State.GetFlag("wait"));
        wait.Should().Be((int)(clock.GetUtcNow() - new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero)).TotalSeconds + 13 * 3600);

        await s.TalkAsync(s.Guard, "Desistes?");
        await s.Bot.AnswerQuestAsync(0, ct);
        await s.WaitAsync(Id, "");
        var page = await s.TalkAsync(s.Guard, "Ainda faltam 13 h.");
        page.Choices.Should().BeEmpty("nothing is offered");
        await s.Bot.ContinueQuestAsync(ct);

        for (var round = 1; round <= 2; round++)
        {
            clock.Ahead += TimeSpan.FromHours(13);
            await AcceptAsync();
            await s.WaitAsync(Id, "dogs");
            await server.OnTheTickAsync(() => s.Of(Id).State.GetFlag("dogs").Should().Be(0));
            await s.KillAsync(Dog, 1);
            await s.TalkAsync(s.Guard, $"O teu cavalo tem nível {5 + round}.");
            await s.WaitAsync(Id, "");
            await server.OnTheTickAsync(() => (s.Player.Player.HorseLevel, s.Player.HorseBars.Stamina).Should().Be(((byte)(5 + round), 3000)));
            await server.OnTheTickAsync(() => (Many(TestServer.QuestClaw), Many(Newcomer.RedPotion)).Should().Be((2 - round, round)));
        }
    }

    private static readonly string Deposit = """
        // The Guard keeps yang in two places, and gives the first one back.
        quest the_deposit "O Depósito" | "The Deposit"

        npc guard = 20354

        saved first yang
        saved second yang

        start {
            from guard
            level 5
            offer {
                guard: "Eu guardo-te os yang." | "I keep your yang."
            }
        }

        step keeping {
            goal talk guard "Falar com o Guarda" | "Talk to the Guard"

            on talk guard {
                guard: "Tenho {first} e {second} yang." | "I have {first} and {second} yang."
                choose {
                    option "Guardar 100" | "Keep 100" {
                        together {
                            take 100 yang into first
                        } otherwise {
                            guard: "Não posso guardar mais." | "I cannot keep more."
                        }
                    }
                    option "Guardar 30" | "Keep 30" {
                        together {
                            take 30 yang into second
                        }
                    }
                    option "Devolver" | "Give back" {
                        finish {
                            give back first
                        }
                        guard: "Devolvi {first}, e {second} não." | "I gave {first} back, and not {second}."
                    }
                    option "Nada" | "Nothing" {
                        stop
                    }
                }
            }
        }
        """.ReplaceLineEndings("\n");

    /// <summary>What was taken into a saved yang is added to what it holds, two answers in one tick pay once and are paid back once, and each name says its own yang</summary>
    [Fact]
    public async Task YangThatIsKept_IsAdded_AndAnswersInOneTickCountOnceAsync()
    {
        const string Id = "the_deposit";
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer
        {
            QuestTexts = new Dictionary<string, string> { ["first_hunt.quest"] = Example("first_hunt"), ["the_deposit.quest"] = Deposit },
            GameSettings = o => o.Quests.RefuseBadTexts = true,
            Npcs = [Newcomer.Captain, Newcomer.Guard],
            Copies = [Wolf],
        };
        await server.InitializeAsync();
        var s = await EnterAsync(server, ct, level: 5);
        await using var _ = s.Bot;
        (uint, int, int) Yang() => (s.Player.Player.Gold, s.Of(Id).State.GetFlag("first"), s.Of(Id).State.GetFlag("second"));
        async Task TwiceAsync(byte answer, (uint, int, int) then)
        {
            await server.OnTheTickAsync(() =>
            {
                var quest = s.Player.CurrentQuest!;
                quest.Answer(answer).Should().BeTrue();
                quest.Answer(answer).Should().BeFalse("the question was answered");
            });
            await server.WaitOnTheTickAsync(() => Yang() == then && !s.Player.RewardPending, $"{then}, it is {Yang()}", ct);
        }

        await server.OnTheTickAsync(() => s.Player.SetPoint(EPoint.GOLD, 1_000));
        await s.TalkAsync(s.Guard, "Eu guardo-te");
        await s.Bot.AnswerQuestAsync(0, ct);
        await s.WaitAsync(Id, "keeping");

        await s.TalkAsync(s.Guard, "Tenho 0 e 0 yang.");
        await TwiceAsync(0, (900u, 100, 0));
        await s.TalkAsync(s.Guard, "Tenho 100 e 0 yang.");
        await TwiceAsync(0, (800u, 200, 0));
        await s.TalkAsync(s.Guard, "Tenho 200 e 0 yang."); // the first 100 are not forgotten
        await TwiceAsync(1, (770u, 200, 30));
        await s.TalkAsync(s.Guard, "Tenho 200 e 30 yang.");

        // more than a character may hold could never be given back
        await server.OnTheTickAsync(() => s.Of(Id).State.SetFlag("first", 1_999_999_950));
        await s.Bot.AnswerQuestAsync(0, ct);
        (await s.ReadAsync()).Text.Should().Contain("Não posso guardar mais.");
        await s.Bot.ContinueQuestAsync(ct);
        await server.OnTheTickAsync(() => Yang().Should().Be((770u, 1_999_999_950, 30)));
        await server.OnTheTickAsync(() => s.Of(Id).State.SetFlag("first", 200));

        await s.TalkAsync(s.Guard, "Tenho 200 e 30 yang.");
        await TwiceAsync(2, (970u, 0, 30));
        (await s.ReadAsync()).Text.Should().Contain("Devolvi 200, e 30 não.");
        await s.WaitAsync(Id, "done");
        await server.OnTheTickAsync(() => Yang().Should().Be((970u, 0, 30)));
    }

    private static readonly string Round = """
        // The Guard sends the player to two places, first as he likes and then one after the other.
        quest the_round "A Ronda" | "The Round"

        npc guard = 20354
        place mill = "old_mill"
        place bridge = "stone_bridge"

        start {
            from guard
            level 5
            offer {
                guard: "Vai ver o moinho e a ponte." | "Go and look at the mill and the bridge."
            }
        }

        step look {
            goal seen: arrive mill, bridge "Ver os sítios" | "See the places"

            on counted seen {
                tell "Ronda: {seen} de {count:seen}." | "Round: {seen} of {count:seen}."
            }

            on done {
                go rounds
            }
        }

        step rounds {
            goal way: arrive bridge, mill, bridge in order "Fazer a ronda" | "Do the round"
            back to guard "Voltar ao Guarda" | "Return to the Guard"

            on talk guard {
                if not done {
                    guard: "Faltam {left:way} de {count:way}." | "{left:way} of {count:way} to go."
                    stop
                }
                finish {
                    yang 7
                }
                guard: "Tudo calmo." | "All quiet."
            }
        }
        """.ReplaceLineEndings("\n");

    /// <summary>A place counts when his own step comes into it, once; in order only the next one counts; the arrows show where he may go, and what was reached is saved</summary>
    [Fact]
    public async Task PlacesOfTheRealm_AreReached_InAnyOrderOrOneAfterTheOtherAsync()
    {
        const string Id = "the_round";
        const int Mill = TestServer.StartX + 2_000, Bridge = TestServer.StartX + 2_800;
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer
        {
            QuestTexts = new Dictionary<string, string> { ["first_hunt.quest"] = Example("first_hunt"), ["the_round.quest"] = Round },
            GameSettings = o =>
            {
                o.Quests.RefuseBadTexts = true;
                o.Quests.Places["old_mill"] = new() { Map = TestServer.MapName, X = Mill, Y = TestServer.StartY, Radius = 300 };
                o.Quests.Places["stone_bridge"] = new() { Map = TestServer.MapName, X = Bridge, Y = TestServer.StartY, Radius = 300 };
            },
            Npcs = [Newcomer.Captain, Newcomer.Guard],
            Copies = [Wolf],
        };
        await server.InitializeAsync();
        var s = await EnterAsync(server, ct, level: 5);
        int Flag(string name) => s.Of(Id).State.GetFlag(name);
        Task<TargetUpdate> ArrowAsync(int x) => s.Bot.WaitForAsync<TargetUpdate>(t => t.X == x && t.Y == TestServer.StartY, Timeout, ct);
        async Task GoToAsync(int x)
        {
            await server.OnTheTickAsync(() => s.Player.PlaceAt(x - 450, TestServer.StartY, notify: false)); // outside, then his own steps
            await s.Bot.MoveToAsync(x, TestServer.StartY, ct);
            await s.Bot.SyncAsync(ct);
        }

        await GoToAsync(Mill); // before the quest: nothing waits for him there
        await server.OnTheTickAsync(() => s.Player.PlaceAt(TestServer.StartX, TestServer.StartY, notify: false));
        await s.TalkAsync(s.Guard, "Vai ver o moinho");
        await s.Bot.AnswerQuestAsync(0, ct);
        await s.WaitAsync(Id, "look");
        (await ArrowAsync(Mill)).Id.Should().NotBe((await ArrowAsync(Bridge)).Id, "one arrow for each");

        await server.OnTheTickAsync(() => s.Player.PushTo(Bridge, TestServer.StartY));
        await server.OnTheTickAsync(() => Flag("seen").Should().Be(0, "a push is no step of his"));
        await GoToAsync(Bridge);
        await s.Bot.WaitForAsync<ChatOutcoming>(m => m.Message == "Ronda: 1 de 2.", Timeout, ct);
        await GoToAsync(Bridge);
        s.Of(Id).State.Name.Should().Be("look", "the same place does not count twice");

        await s.Bot.DisposeAsync();
        await server.WaitOnTheTickAsync(() => server.World.GetPlayer("Guioes") is null, "he left", ct);
        s = await EnterAsync(server, ct);
        await using var _ = s.Bot;
        s.Of(Id).State.Name.Should().Be("look");
        await server.OnTheTickAsync(() => Flag("seen").Should().Be(2, "the second place of the line was reached"));
        await ArrowAsync(Mill);
        await GoToAsync(Mill);
        await s.WaitAsync(Id, "rounds");

        await ArrowAsync(Bridge);
        await GoToAsync(Mill);
        await server.OnTheTickAsync(() => Flag("way").Should().Be(0, "it is not the next one"));
        await GoToAsync(Bridge);
        await GoToAsync(Mill);
        await server.OnTheTickAsync(() => Flag("way").Should().Be(2));
        await server.OnTheTickAsync(() => s.Player.PlaceAt(TestServer.StartX, TestServer.StartY, notify: false));
        await s.TalkAsync(s.Guard, "Faltam 1 de 3.");
        await GoToAsync(Bridge);
        await server.OnTheTickAsync(() => Flag("way").Should().Be(3));
        await server.OnTheTickAsync(() => s.Player.PlaceAt(TestServer.StartX, TestServer.StartY, notify: false));
        await s.TalkAsync(s.Guard, "Tudo calmo.");
        await s.WaitAsync(Id, "done");
    }

    private static readonly string Ride = """
        // The Guard asks for a ride to the mill and a hunt, both in the saddle.
        quest the_ride "A Cavalgada" | "The Ride"

        npc guard = 20354
        monster dog = 101
        place mill = "mill_{kingdom}"
        place far = "far_mill"

        start {
            from guard
            level 5
            offer {
                if map is not mill or map is far {
                    guard: "O moinho não é neste mapa." | "The mill is not on this map."
                    stop
                }
                guard: "Vai a cavalo ao moinho." | "Ride to the mill."
            }
        }

        piece lost(why) {
            tell why
            go again_later
        }

        step ride {
            goal way: arrive mill mounted "Cavalgar até ao moinho" | "Ride to the mill"

            on done {
                go hunt
            }
            on dismount {
                lost("Desmontaste." | "You got off.")
            }
            on placed {
                lost("Foste levado para outro sítio." | "You were taken somewhere else.")
            }
            on logout {
                go again_later
            }
        }

        step hunt {
            goal dogs: kill 2 dog mounted "Cães" | "Dogs"
            back to guard "Voltar ao Guarda" | "Return to the Guard"

            on talk guard {
                if not done or not mounted {
                    guard: "Vem a cavalo, com os cães abatidos." | "Come in the saddle, with the dogs slain."
                    stop
                }
                finish {
                    yang 7
                }
            }
            on dismount {
                lost("Desmontaste." | "You got off.")
            }
            on logout {
                go again_later
            }
        }

        step again_later {
            goal talk guard "Tentar outra vez" | "Try again"

            on talk guard {
                guard: "Outra vez, então." | "Again, then."
                go ride
            }
        }
        """.ReplaceLineEndings("\n");

    /// <summary>In the saddle: getting off, being put somewhere and leaving end the ride; a push does not arrive; the hunt goes on over a map change and not over a login</summary>
    [Fact]
    public async Task WhatIsDoneInTheSaddle_EndsWhenHeGetsOff_IsMoved_OrLeavesAsync()
    {
        const string Id = "the_ride";
        const int Mill = TestServer.StartX + 2_000;
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer
        {
            QuestTexts = new Dictionary<string, string> { ["first_hunt.quest"] = Example("first_hunt"), ["the_ride.quest"] = Ride },
            GameSettings = o =>
            {
                o.Quests.RefuseBadTexts = true;
                foreach (var kingdom in (string[])["shinsoo", "chunjo", "jinno"])
                    o.Quests.Places[$"mill_{kingdom}"] = new() { Map = kingdom == "shinsoo" ? TestServer.MapName : "metin2_map_base", X = Mill, Y = TestServer.StartY, Radius = 300 };
                o.Quests.Places["far_mill"] = new() { Map = "metin2_map_base", X = 1, Y = 1 };
            },
            MoreMaps = ["metin2_map_base 0 0 4 4"],
            Npcs = [Newcomer.Captain, Newcomer.Guard],
            Copies = [Wolf],
        };
        await server.InitializeAsync();
        var s = await EnterAsync(server, ct, level: 5);
        var player = s.Player;
        QuestState State() => player.QuestOf(Id).State;
        Task StepAsync(string step) => server.WaitOnTheTickAsync(() => State().Name == step, $"in {step}, it is in {State().Name}", ct);
        Task<ChatOutcoming> SaidAsync(string line) => s.Bot.WaitForAsync<ChatOutcoming>(m => m.Message == line, Timeout, ct);
        Task PlaceAsync(int x) => server.OnTheTickAsync(() => player.PlaceAt(x, TestServer.StartY, notify: false));
        async Task GoToAsync(int x)
        {
            await PlaceAsync(x - 450);
            await s.Bot.MoveToAsync(x, TestServer.StartY, ct);
            await s.Bot.SyncAsync(ct);
        }
        async Task MountAsync()
        {
            await Task.Delay(2200, ct); // two seconds between getting on and off
            await server.OnTheTickAsync(() => player.GetOnHorse(anywhere: true));
            player.MountVnum.Should().NotBe(0u);
        }
        async Task AgainAsync()
        {
            await StepAsync("again_later");
            await PlaceAsync(TestServer.StartX);
            await s.TalkAsync(s.Guard, "Outra vez");
            await StepAsync("ride");
        }

        await server.OnTheTickAsync(() => player.GiveHorse(5));
        await s.TalkAsync(s.Guard, "Vai a cavalo");
        await s.Bot.AnswerQuestAsync(0, ct);
        await StepAsync("ride");
        await GoToAsync(Mill);
        await server.OnTheTickAsync(() => State().GetFlag("way").Should().Be(0, "he came on foot"));

        await MountAsync();
        await server.OnTheTickAsync(() => player.GetOffHorse());
        await SaidAsync("Desmontaste.");
        await AgainAsync();
        await MountAsync();
        await server.OnTheTickAsync(() => player.Move(TestServer.StartX + 40, TestServer.StartY));
        await SaidAsync("Foste levado para outro sítio.");
        await AgainAsync();

        await server.OnTheTickAsync(() => player.PushTo(Mill, TestServer.StartY));
        await s.Bot.MoveToAsync(Mill + 10, TestServer.StartY, ct); // his own step, in a place he was pushed into
        await s.Bot.SyncAsync(ct);
        await server.OnTheTickAsync(() => State().GetFlag("way").Should().Be(0));
        await GoToAsync(Mill + 900); // out of it by his own steps, and in again
        await GoToAsync(Mill);
        await StepAsync("hunt");

        void Slain() => player.RaiseQuestEvent(new QuestEventArgs(QuestEventKind.Kill, Dog));
        await server.OnTheTickAsync(Slain);
        await server.OnTheTickAsync(() => State().GetFlag("dogs").Should().Be(1));
        await server.OnTheTickAsync(() => player.Teleport(50_000, 60_000));
        await server.FollowWarpAsync("guioes", s.Bot, "Guioes", ct);
        player = (PlayerEntity)server.Player("Guioes");
        await server.WaitOnTheTickAsync(() => player.MountVnum != 0, "he arrives in the saddle", ct);
        await server.OnTheTickAsync(() => (State().Name, State().GetFlag("dogs")).Should().Be(("hunt", 1), "a map change is not getting off"));
        await server.OnTheTickAsync(Slain);
        await server.OnTheTickAsync(() => State().GetFlag("dogs").Should().Be(2));

        await s.Bot.DisposeAsync();
        await StepAsync("again_later"); // of the player who leaves: it is saved with him
        await server.WaitForTheSessionToEndAsync("Guioes", ct);

        // a warp that never ends, or a server that stops: nothing told the quest that he left, so his next login does
        var (again, _) = await server.EnterGameAsync("guioes", "Guioes", ct);
        player = (PlayerEntity)server.Player("Guioes");
        State().Name.Should().Be("again_later");
        await server.OnTheTickAsync(() => State().SetName("hunt"));
        await server.OnTheTickAsync(() => player.Teleport(TestServer.StartX, TestServer.StartY));
        await again.WaitForAsync<Warp>(_ => true, Timeout, ct);
        var account = player.Connection.AccountId!.Value;
        await again.DisposeAsync();
        await server.WaitForTheSessionToEndAsync("Guioes", ct);
        await server.Services.GetRequiredService<ICacheManager>().Shared.DelAsync($"account:token:{account}"); // the time the account stays taken passes here
        State().Name.Should().Be("hunt");
        (again, _) = await server.EnterGameAsync("guioes", "Guioes", ct);
        player = (PlayerEntity)server.Player("Guioes");
        await StepAsync("again_later");
        await again.DisposeAsync();
    }

    private static readonly string Race = """
        // Two dogs in half an hour, or from the beginning.
        quest dog_race "A Corrida" | "The Race"

        npc guard = 20354
        monster dog = 101

        start {
            from guard
            level 5
            offer {
                guard: "Abate 2 cães em meia hora." | "Slay 2 dogs in half an hour."
            }
        }

        step race {
            goal dogs: kill 2 dog "Cães" | "Dogs"
            limit until: 30 minutes {
                tell "O tempo acabou." | "The time is over."
                go late
            }

            on talk guard {
                if not done {
                    guard: "Restam {left:until}." | "{left:until} left."
                    stop
                }
                if chance 100% {
                    finish {
                        yang 70
                    }
                }
                guard: "A tempo!" | "In time!"
            }
        }

        step late {
            goal talk guard "Tentar outra vez" | "Try again"

            on talk guard {
                guard: "Outra vez, então." | "Again, then."
                go race
            }
        }
        """.ReplaceLineEndings("\n");

    /// <summary>The time of a step ends by itself, while he is away too; what was done in time stays done</summary>
    [Fact]
    public async Task ALimit_EndsTheStep_UnlessWhatItAsksWasDoneInTimeAsync()
    {
        const string Id = "dog_race";
        var ct = TestContext.Current.CancellationToken;
        var clock = new Clock();
        await using var server = new TestServer
        {
            ReplaceServices = services => services.AddSingleton<TimeProvider>(clock),
            QuestTexts = new Dictionary<string, string> { ["first_hunt.quest"] = Example("first_hunt"), ["dog_race.quest"] = Race.Replace("dog = 101", $"dog = {Dog}", StringComparison.Ordinal) },
            GameSettings = o => o.Quests.RefuseBadTexts = true,
            Npcs = [Newcomer.Captain, Newcomer.Guard],
            Copies = [Wolf],
        };
        await server.InitializeAsync();
        var s = await EnterAsync(server, ct, level: 5);
        var characterId = s.Player.Player.Id;
        await s.TalkAsync(s.Guard, "Abate 2");
        await s.Bot.AnswerQuestAsync(0, ct);
        await s.WaitAsync(Id, "race");
        (await s.TalkAsync(s.Guard, "Restam")).Text.Should().Contain("Restam 30 min.");
        await s.Bot.ContinueQuestAsync(ct);
        await s.KillAsync(Dog, 1);
        var until = await server.ReadAsync(() => s.Of(Id).State.GetFlag("until"));

        // a kill after the time does not count: it only shows that the time is over
        clock.Ahead = TimeSpan.FromMinutes(31);
        await server.OnTheTickAsync(() => s.Player.RaiseQuestEvent(new QuestEventArgs(QuestEventKind.Kill, Dog, Own: true)));
        await s.WaitAsync(Id, "late");
        await server.OnTheTickAsync(() => s.Of(Id).State.GetFlag("dogs").Should().Be(1));

        // the step begins again with all of its time, and with nothing done
        await s.TalkAsync(s.Guard, "Outra vez");
        await s.WaitAsync(Id, "race");
        await server.OnTheTickAsync(() => (s.Of(Id).State.GetFlag("dogs"), s.Of(Id).State.GetFlag("until")).Should().Be((0, until + 31 * 60)));

        // it ends while he is away
        await s.Bot.DisposeAsync();
        await TestServer.WaitUntilAsync(async () => server.World.GetPlayer("Guioes") is null && (await SavedAsync(server, characterId, Id))?.State == "race", "the logout saved the step", ct);
        clock.Ahead = TimeSpan.FromMinutes(90);
        s = await EnterAsync(server, ct, level: 5);
        await using var _ = s.Bot;
        await s.WaitAsync(Id, "late");

        // it ends by itself while he plays: the moment is put near, and the quest looks at it as at a login
        await s.TalkAsync(s.Guard, "Outra vez");
        await s.WaitAsync(Id, "race");
        await server.OnTheTickAsync(() =>
        {
            s.Of(Id).State.SetFlag("until", ((Pallasite.Game.Quest.Scripts.ScriptQuest)s.Of(Id)).Now);
            s.Player.RaiseQuestEvent(new QuestEventArgs(QuestEventKind.Login));
            clock.Ahead += TimeSpan.FromSeconds(2); // the timer of one second runs on the clock of the machine
        });
        await s.WaitAsync(Id, "late");

        // done in time: he comes to say so when he likes
        await s.TalkAsync(s.Guard, "Outra vez");
        await s.WaitAsync(Id, "race");
        await s.KillAsync(Dog, 2);
        clock.Ahead += TimeSpan.FromHours(5);
        await s.TalkAsync(s.Guard, "A tempo!");
        await s.WaitAsync(Id, "done");
    }

    /// <summary>The time ended and nothing has looked at it yet: he leaves, comes back, and the next kill finds the step ended</summary>
    [Fact]
    public async Task ALimitThatEnded_JustBeforeHeLeaves_HoldsWhenHeIsBackAsync()
    {
        const string Id = "dog_race";
        var ct = TestContext.Current.CancellationToken;
        var clock = new Clock();
        await using var server = new TestServer
        {
            ReplaceServices = services => services.AddSingleton<TimeProvider>(clock),
            QuestTexts = new Dictionary<string, string> { ["first_hunt.quest"] = Example("first_hunt"), ["dog_race.quest"] = Race.Replace("dog = 101", $"dog = {Dog}", StringComparison.Ordinal) },
            GameSettings = o => o.Quests.RefuseBadTexts = true,
            Npcs = [Newcomer.Captain, Newcomer.Guard],
            Copies = [Wolf],
        };
        await server.InitializeAsync();
        var s = await EnterAsync(server, ct, level: 5);
        var characterId = s.Player.Player.Id;
        await s.TalkAsync(s.Guard, "Abate 2");
        await s.Bot.AnswerQuestAsync(0, ct);
        await s.WaitAsync(Id, "race");
        await s.KillAsync(Dog, 1);

        clock.Ahead = TimeSpan.FromMinutes(31);
        s.Of(Id).State.Name.Should().Be("race", "nothing has looked at the time yet");
        await s.Bot.DisposeAsync();
        await TestServer.WaitUntilAsync(async () => server.World.GetPlayer("Guioes") is null && (await SavedAsync(server, characterId, Id))?.Flags.Any(f => f is { Key: "dogs", Value: 1 }) == true, "the logout saved the count", ct);
        s = await EnterAsync(server, ct, level: 5);
        await using var _ = s.Bot;
        await s.KillAsync(Dog, 2); // enough, had the time not ended

        await s.WaitAsync(Id, "late");
        await server.OnTheTickAsync(() => s.Of(Id).State.GetFlag("dogs").Should().Be(1));
    }

    private static readonly string Dice = """
        // One roll, and a page to read after it.
        quest one_roll "O Dado" | "The Die"

        npc guard = 20354

        saved rolled yes or no
        saved won yes or no

        start {
            from guard
            level 5
            offer {
                guard: "Um lance só." | "One roll only."
            }
        }

        step die {
            goal talk guard "Lançar o dado" | "Roll the die"

            on talk guard {
                if rolled {
                    if won {
                        pay horse_prize {
                            horse level 1
                            yang 5
                        }
                        finish {
                            yang 7
                        }
                    }
                    guard: "Já lançaste." | "You have rolled."
                    stop
                }
                set rolled to yes
                if chance 100% {
                    set won to yes
                }
                guard: "O dado rola." | "The die rolls."
                page
                guard: "Vês?" | "Do you see?"
            }
        }
        """.ReplaceLineEndings("\n");

    /// <summary>What a roll decided is saved before the page is sent: who leaves with the page open does not roll again. And a prize does not make a horse worse</summary>
    [Fact]
    public async Task ARoll_IsSaved_BeforeThePageAfterItIsReadAsync()
    {
        const string Id = "one_roll";
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer
        {
            QuestTexts = new Dictionary<string, string> { ["first_hunt.quest"] = Example("first_hunt"), ["one_roll.quest"] = Dice },
            GameSettings = o => o.Quests.RefuseBadTexts = true,
            Npcs = [Newcomer.Captain, Newcomer.Guard],
            Copies = [Wolf],
        };
        await server.InitializeAsync();
        var s = await EnterAsync(server, ct, level: 5);
        var characterId = s.Player.Player.Id;
        await s.TalkAsync(s.Guard, "Um lance");
        await s.Bot.AnswerQuestAsync(0, ct);
        await s.WaitAsync(Id, "die");
        (await s.TalkAsync(s.Guard, "O dado rola")).HasNext.Should().BeTrue();

        await s.Bot.DisposeAsync(); // the page is open
        await TestServer.WaitUntilAsync(async () => server.World.GetPlayer("Guioes") is null && (await SavedAsync(server, characterId, Id))?.Flags.Count(f => f is { Key: "rolled" or "won", Value: 1 }) == 2, "the roll was saved", ct);
        s = await EnterAsync(server, ct, level: 5);
        await using var _ = s.Bot;
        await server.OnTheTickAsync(() => s.Player.GiveHorse(25));
        var before = s.Player.Player.Gold;
        await s.TalkAsync(s.Guard, "Já lançaste");
        await s.WaitAsync(Id, "done");
        s.Player.Player.Gold.Should().Be(before + 12);
        s.Player.Player.HorseLevel.Should().Be(25);
    }

    /// <summary>A text of any length is written once: it is broken between words into lines of 50 letters and pages of six, for who has the original client</summary>
    [Fact]
    public async Task ALongText_WrapsItself_OverLinesAndPagesAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer();
        await server.InitializeAsync();
        var s = await EnterAsync(server, ct, level: 5);
        await using var _ = s.Bot;
        await server.OnTheTickAsync(() => s.Of("clear_road").State.SetName("done")); // the Guard has one quest to speak of

        var first = await s.TalkAsync(s.Guard);
        first.HasNext.Should().BeTrue();
        await s.Bot.ContinueQuestAsync(ct);
        var second = await s.ReadAsync();
        second.Choices.Should().HaveCount(2);

        var lines = $"{first.Text}\n{second.Text}".ReplaceLineEndings("\n").Split('\n', StringSplitOptions.RemoveEmptyEntries);
        lines.Should().HaveCountGreaterThan(6).And.OnlyContain(l => l.Length <= 50);
        string.Join(" ", lines).Should().StartWith("Quando eu era novo, esta aldeia tinha").And.Contain("perigo a sério, daquele que não espera por ninguém. Uma").And.EndWith("Diz isto ao Capitão.");
        await s.Bot.AnswerQuestAsync(0, ct);
        await s.WaitAsync("long_tale", "news");
    }

    private sealed record Scene(TestServer Server, HeadlessClient Bot, PlayerEntity Player, MonsterEntity Captain, MonsterEntity Guard, CancellationToken Ct)
    {
        public Quest Of(string id) => Player.QuestOf(id);

        public async Task<QuestPage> ReadAsync()
        {
            QuestPage page;
            do page = await Bot.ReadQuestAsync(Timeout, Ct);
            while (page.Text.Length == 0 && page.Choices.Count == 0);
            return page;
        }

        public async Task<QuestPage> TalkAsync(MonsterEntity npc)
        {
            await Bot.SendAsync(new ClickNpc { Vid = npc.Vid }, Ct);
            return await ReadAsync();
        }

        public async Task<QuestPage> TalkAsync(MonsterEntity npc, string expected)
        {
            await Bot.SendAsync(new ClickNpc { Vid = npc.Vid }, Ct);
            while (true) if (await ReadAsync() is var page && page.Text.Contains(expected, StringComparison.Ordinal)) return page;
        }

        /// <summary>The quest counts the kill, not the fight: all of them in one tick</summary>
        public async Task KillAsync(uint kind, int count)
        {
            var monsters = Enumerable.Range(0, count).Select(_ => Server.SpawnMonster(kind, Player.PositionX, Player.PositionY + 80)).ToList();
            await Server.WaitOnTheTickAsync(() => monsters.All(m => m.Map is not null), "the monsters are on the map", Ct);
            await Server.OnTheTickAsync(() =>
            {
                foreach (var monster in monsters) monster.Damage(Player, EDamageType.NORMAL, int.MaxValue);
            });
        }

        public Task WaitAsync(string id, string state) => Server.WaitOnTheTickAsync(() => Of(id).State.Name == state, $"{id} is in {state}, it is in '{Of(id).State.Name}'", Ct);
    }

    private static async Task<Scene> EnterAsync(TestServer server, CancellationToken ct, uint? level = null)
    {
        var (bot, _) = await server.EnterGameAsync("guioes", "Guioes", ct);
        var player = (PlayerEntity)server.Player("Guioes");
        var captain = server.SpawnGuard(TestServer.WildDog, player.PositionX + 100, player.PositionY, Newcomer.Captain);
        var guard = server.SpawnGuard(TestServer.WildDog, player.PositionX - 100, player.PositionY, Newcomer.Guard);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == captain.Vid, Timeout, ct);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == guard.Vid, Timeout, ct);
        await server.OnTheTickAsync(() =>
        {
            if (level is { } l) player.SetPoint(EPoint.LEVEL, l);
            if (player.QuestOf("first_hunt").State.Name.Length == 0) player.QuestOf("first_hunt").State.SetName("done"); // the Captain has one quest to speak of
        });
        return new Scene(server, bot, player, captain, guard, ct);
    }

    private static TestServer HuntServer(params (string Id, string Script)[] more) => new()
    {
        QuestTexts = new Dictionary<string, string> { ["first_hunt.quest"] = Example("first_hunt"), ["level_hunts.quest"] = Example("level_hunts") }.Concat(more.Select(x => KeyValuePair.Create($"{x.Id}.quest", x.Script))).ToDictionary(),
        GameSettings = o => o.Quests.RefuseBadTexts = true,
        Npcs = [Newcomer.Captain, Newcomer.Guard],
        Copies = [Wolf],
    };

    /// <summary>The letter goes with the first step and he has one hunt of it, also over a new login; a second is refused and kept, and begins the next round after the prize</summary>
    [Fact]
    public async Task AnItemThatBeginsAQuest_IsUsedUpOnce_AndTheNextOneWaitsAsync()
    {
        const string Id = "old_letter";
        var ct = TestContext.Current.CancellationToken;
        await using var server = HuntServer((Id, Example(Id).Replace("50307", $"{TestServer.QuestClaw}", StringComparison.Ordinal)));
        await server.InitializeAsync();
        var s = await EnterAsync(server, ct, level: 4);
        var characterId = s.Player.Player.Id;
        await server.GiveItemAsync(s.Player, TestServer.QuestClaw);
        await server.GiveItemAsync(s.Player, TestServer.QuestClaw);
        int Letters() => s.Player.Inventory.Items.Where(i => i.ItemId == TestServer.QuestClaw).Sum(i => i.Count);
        Task<int> LettersAsync() => server.ReadAsync(Letters);
        // the step is there while the write is on its way, and the letter goes when it is confirmed (ItemDropPersistenceTests.OnUse holds that write)
        Task LettersLeftAsync(int count) => server.WaitOnTheTickAsync(() => !s.Player.RewardPending && Letters() == count, $"{count} letters are left", ct);
        async Task UseAsync()
        {
            await server.WaitOnTheTickAsync(() => !s.Player.RewardPending && s.Player.CurrentQuest is null, "nothing of the last answer is left", ct);
            var slot = await server.ReadAsync(() => s.Player.Inventory.Items.First(i => i.ItemId == TestServer.QuestClaw).Position);
            await s.Bot.SendAsync(new ItemUse { Window = WindowType.INVENTORY, Position = (ushort)slot }, ct);
        }

        await UseAsync();
        (await s.ReadAsync()).Text.Should().Contain("Ainda não entendes");
        await s.Bot.ContinueQuestAsync(ct);
        (await LettersAsync()).Should().Be(2, "under the level he keeps it");
        await server.OnTheTickAsync(() => s.Player.SetPoint(EPoint.LEVEL, 5));

        await UseAsync();
        (await s.ReadAsync()).Text.Should().Contain("10 lobos");
        (await LettersAsync()).Should().Be(2, "he has not accepted");
        var first = await server.ReadAsync(() => s.Player.Inventory.Items.First(i => i.ItemId == TestServer.QuestClaw).Position);
        await s.Bot.AnswerQuestAsync(0, ct);
        await s.Bot.SendAsync(new ItemUse { Window = WindowType.INVENTORY, Position = (ushort)first }, ct); // again at once: held or gone, it does nothing
        await s.WaitAsync(Id, "hunt");
        await LettersLeftAsync(1);
        (await SavedAsync(server, characterId, Id))?.State.Should().Be("hunt", "the step is written with the letter that went");

        await UseAsync();
        await s.Bot.WaitForAsync<ChatOutcoming>(c => c.Message.Contains("Já tens esta missão", StringComparison.Ordinal), Timeout, ct);
        (await LettersAsync()).Should().Be(1, "it is refused and kept");

        await s.Bot.DisposeAsync();
        await server.WaitOnTheTickAsync(() => server.World.GetPlayer("Guioes") is null, "he is out", ct);
        s = await EnterAsync(server, ct);
        await using var _ = s.Bot;
        (s.Of(Id).State.Name, await LettersAsync()).Should().Be(("hunt", 1));

        var gold = await server.ReadAsync(() => s.Player.Player.Gold);
        await s.KillAsync(Wolf, 10);
        await s.WaitAsync(Id, "");
        (await server.ReadAsync(() => s.Player.Player.Gold)).Should().Be(gold + 1000);
        await s.Bot.WaitForAsync<ChatOutcoming>(c => c.Message.Contains("Cumpriste o que a carta pedia", StringComparison.Ordinal), Timeout, ct);

        await UseAsync();
        await s.ReadAsync();
        await s.Bot.AnswerQuestAsync(0, ct);
        await s.WaitAsync(Id, "hunt");
        await LettersLeftAsync(0);
    }

    /// <summary>A book gives a hunt; the last kill with a full bag pays nothing and tells nothing of the prize; it is paid once after a new login, when there is room; the next book is given up, asked twice</summary>
    [Fact]
    public async Task AMissionBook_GivesAHunt_ThatIsPaidOnceOrGivenUpAsync()
    {
        const string Id = "books";
        var script = $$"""
            // One kind of book.
            quest books "Livro de Missão" | "Mission Book"

            item easy = {{TestServer.QuestClaw}}
            item potion = {{Newcomer.RedPotion}}
            monster wolf = {{Wolf}}

            start {
                on use easy
                repeats
            }

            hunts easy alone {
                kill 2 wolf "Lobos" | "Wolves"
                finish {
                    pick 2 {
                        yang 7613
                        item 3 potion
                        item 4 potion
                    }
                }
            }
            """.ReplaceLineEndings("\n");
        var ct = TestContext.Current.CancellationToken;
        await using var server = HuntServer((Id, script));
        await server.InitializeAsync();
        var s = await EnterAsync(server, ct, level: 5);
        var characterId = s.Player.Player.Id;
        for (var i = 0; i < 3; i++) await server.GiveItemAsync(s.Player, TestServer.QuestClaw);
        int Count(uint item) => s.Player.Inventory.Items.Where(i => i.ItemId == item).Sum(i => i.Count);
        async Task UseAsync()
        {
            await server.WaitOnTheTickAsync(() => !s.Player.RewardPending && s.Player.CurrentQuest is null, "nothing of the last answer is left", ct);
            var slot = await server.ReadAsync(() => s.Player.Inventory.Items.First(i => i.ItemId == TestServer.QuestClaw).Position);
            await s.Bot.SendAsync(new ItemUse { Window = WindowType.INVENTORY, Position = (ushort)slot }, ct);
        }

        await UseAsync();
        await s.WaitAsync(Id, "hunt_easy_wolf");
        await s.Bot.WaitForAsync<ChatOutcoming>(c => c.Message.Contains("Missão: 2 Lobos.", StringComparison.Ordinal), Timeout, ct);
        (await SavedAsync(server, characterId, Id))!.Flags.Should().Contain(f => f.Key == "roll" && f.Value > 0, "the draw is written with the hunt");
        await UseAsync();
        await s.Bot.WaitForAsync<ChatOutcoming>(c => c.Message.Contains("Acaba-a ou desiste dela primeiro", StringComparison.Ordinal), Timeout, ct);
        (await server.ReadAsync(() => Count(TestServer.QuestClaw))).Should().Be(2);

        // the last kill, with no room
        var items = server.Services.GetRequiredService<Pallasite.API.IItemManager>();
        await server.OnTheTickAsync(async () =>
        {
            while (await s.Player.Inventory.PlaceItemAsync(items.CreateItem(items.GetItem(TestServer.Sword)!))) { }
            while (await s.Player.Inventory.PlaceItemAsync(items.CreateItem(items.GetItem(TestServer.PrizeBox)!))) { }
        });
        var (gold, potions) = await server.ReadAsync(() => (s.Player.Player.Gold, Count(Newcomer.RedPotion)));
        await s.KillAsync(Wolf, 2);
        var waits = await s.Bot.WaitForAsync<ChatOutcoming>(c => c.Message.Contains("fica à tua espera", StringComparison.Ordinal), Timeout, ct);
        waits.Message.Should().NotContainAny("7613", $"{Newcomer.RedPotion}", "Poção");
        s.Of(Id).State.Name.Should().Be("hunt_easy_wolf");
        (await server.ReadAsync(() => (s.Player.Player.Gold, Count(Newcomer.RedPotion)))).Should().Be((gold, potions), "all of it or nothing");
        var roll = await server.ReadAsync(() => s.Of(Id).State.GetFlag("roll"));

        await s.Bot.DisposeAsync();
        await TestServer.WaitUntilAsync(async () => server.World.GetPlayer("Guioes") is null && (await SavedAsync(server, characterId, Id))?.Flags.Any(f => f is { Key: "killed", Value: 2 }) == true, "the logout saved the hunt", ct);
        s = await EnterAsync(server, ct);
        await using var _ = s.Bot;
        var line = await s.Bot.WaitForAsync<QuestInfo>(q => q.Title == "Livro de Missão", Timeout, ct);
        await server.WaitOnTheTickAsync(() => !s.Player.RewardPending && s.Player.CurrentQuest is null, "the try of the login is over", ct);
        (s.Of(Id).State.Name, s.Of(Id).State.GetFlag("roll")).Should().Be(("hunt_easy_wolf", roll), "nothing is drawn again");
        await server.OnTheTickAsync(async () =>
        {
            foreach (var box in s.Player.Inventory.Items.Where(i => i.ItemId is TestServer.Sword or TestServer.PrizeBox).ToArray()) await s.Player.DestroyItemAsync(box);
        });
        await s.Bot.SendAsync(new ScriptButton { Index = line.Index }, ct);
        await s.WaitAsync(Id, "");
        await server.WaitOnTheTickAsync(() => !s.Player.RewardPending, "the prize is written", ct);
        var prize = Pallasite.Game.Quest.Scripts.ScriptCompiler.Read($"{Id}.quest", System.Text.Encoding.UTF8.GetBytes(script), new Pallasite.Game.Content.ContentReport())!.Script!.Pays[0].Pick!.Of(roll);
        (await server.ReadAsync(() => (s.Player.Player.Gold, Count(Newcomer.RedPotion)))).Should().Be((gold + prize.Yang, potions + prize.Items.Sum(i => i.Count)), "it is the prize that was drawn at the use");

        await UseAsync();
        await s.WaitAsync(Id, "hunt_easy_wolf");
        line = await s.Bot.WaitForAsync<QuestInfo>(q => q is { Begin: true, Title: "Livro de Missão" }, Timeout, ct);
        await server.WaitOnTheTickAsync(() => !s.Player.RewardPending && s.Player.CurrentQuest is null, "the use is over: a click before that is ignored", ct);
        await s.Bot.SendAsync(new ScriptButton { Index = line.Index }, ct);
        (await s.ReadAsync()).Choices.Should().Equal("Desistir", "Continuar");
        await s.Bot.AnswerQuestAsync(0, ct);
        var sure = await s.ReadAsync();
        (sure.Text.Contains("Perdes a missão", StringComparison.Ordinal), sure.Choices.Count).Should().Be((true, 2));
        await s.Bot.AnswerQuestAsync(0, ct);
        await s.WaitAsync(Id, "");
        await UseAsync();
        await s.WaitAsync(Id, "hunt_easy_wolf");
        await server.WaitOnTheTickAsync(() => !s.Player.RewardPending && Count(TestServer.QuestClaw) == 0, "the last book went with the confirmed write", ct);
    }

    /// <summary>He goes up a level and the line is there; the choice stays over a new login; the levels he passes meanwhile come one after the other</summary>
    [Fact]
    public async Task HuntsOfTheLevels_ComeByThemselves_OneAtATimeAsync()
    {
        const string Id = "level_hunts";
        var ct = TestContext.Current.CancellationToken;
        await using var server = HuntServer();
        await server.InitializeAsync();
        var s = await EnterAsync(server, ct, level: 2);
        var characterId = s.Player.Player.Id;
        await Task.Delay(1500, ct); // longer than the pass that looks at it
        s.Bot.TryTake<QuestInfo>(q => q.Title?.StartsWith("Caçada", StringComparison.Ordinal) == true, out var early).Should().BeFalse("he is not at level 3");

        await server.OnTheTickAsync(() => s.Player.AddPoint(EPoint.EXPERIENCE, 800)); // what level 2 needs
        var line = await s.Bot.WaitForAsync<QuestInfo>(q => q.Begin == true, Timeout, ct);
        s.Player.Player.Level.Should().Be(3);
        line.Title.Should().Be("Caçada 3");

        await s.Bot.SendAsync(new ScriptButton { Index = line.Index }, ct);
        var offer = await s.ReadAsync();
        offer.Text.Should().Contain("Escolhe o que queres caçar.");
        offer.Choices.Should().Equal("3 Cães", "2 Lobos", "Agora não");
        await s.Bot.AnswerQuestAsync(2, ct);
        (await s.ReadAsync()).Text.Should().NotBeEmpty();
        await s.Bot.ContinueQuestAsync(ct);
        s.Of(Id).State.Name.Should().BeEmpty();
        await s.Bot.SendAsync(new ScriptButton { Index = line.Index }, ct); // a no is no end
        await s.ReadAsync();
        await s.Bot.AnswerQuestAsync(1, ct);
        await s.WaitAsync(Id, "hunt_3_wolf");
        await s.KillAsync(Wolf, 1);

        await s.Bot.DisposeAsync();
        await TestServer.WaitUntilAsync(async () => server.World.GetPlayer("Guioes") is null && (await SavedAsync(server, characterId, Id))?.Flags.Any(f => f is { Key: "killed", Value: 1 }) == true, "the logout saved the hunt", ct);
        s = await EnterAsync(server, ct, level: 5); // and he has passed the next hunt
        await using var _ = s.Bot;
        (await s.Bot.WaitForAsync<QuestInfo>(q => q.Begin == true, Timeout, ct)).Title.Should().Be("Caçada 3");
        await s.KillAsync(Dog, 3);
        await server.OnTheTickAsync(() => (s.Of(Id).State.Name, s.Of(Id).State.GetFlag("killed")).Should().Be(("hunt_3_wolf", 1), "he chose the wolves"));
        await s.KillAsync(Wolf, 1);

        var gold = s.Player.Player.Gold;
        line = await s.Bot.WaitForAsync<QuestInfo>(q => q.Begin == true, Timeout, ct);
        line.Title.Should().Be("Caçada 4", "it is another line, and the old one is gone");
        await server.WaitOnTheTickAsync(() => !s.Player.RewardPending, "the prize is written: until then he is busy", ct);
        await s.Bot.SendAsync(new ScriptButton { Index = line.Index }, ct);
        (await s.ReadAsync()).Choices.Should().Equal("4 Cães", "3 Lobos", "Agora não");
        await s.Bot.AnswerQuestAsync(0, ct);
        await s.WaitAsync(Id, "hunt_4_dog");
        await s.KillAsync(Dog, 4);
        line = await s.Bot.WaitForAsync<QuestInfo>(q => q.Begin == true, Timeout, ct);
        line.Title.Should().Be("Caçada 5");
        await server.WaitOnTheTickAsync(() => !s.Player.RewardPending, "the prize is written: until then he is busy", ct);
        s.Player.Player.Gold.Should().BeInRange(gold + 500, gold + 900);

        await s.Bot.SendAsync(new ScriptButton { Index = line.Index }, ct);
        (await s.ReadAsync()).Choices.Should().HaveCount(2, "one kind, and a no");
        await s.Bot.AnswerQuestAsync(0, ct);
        await s.WaitAsync(Id, "hunt_5_wolf");
        await s.KillAsync(Wolf, 5);
        await s.WaitAsync(Id, "done");
        await s.Bot.WaitForAsync<QuestInfo>(q => q.Index == line.Index && q.Begin == false, Timeout, ct);
        await server.OnTheTickAsync(() => (s.Of(Id).State.GetFlag("paid_level"), s.Player.Inventory.Items.Where(i => i.ItemId == Newcomer.RedPotion).Sum(i => i.Count)).Should().Be((5, 5)));
    }

    /// <summary>What one of a party kills counts for each who is near and hunts it</summary>
    [Fact]
    public async Task AHuntInAParty_CountsForWhoIsNearAsync()
    {
        const string Id = "level_hunts";
        var ct = TestContext.Current.CancellationToken;
        await using var server = HuntServer();
        await server.InitializeAsync();
        var s = await EnterAsync(server, ct, level: 3);
        await using var _ = s.Bot;
        var (friend, _) = await server.EnterGameAsync("vizinho", "Vizinho", ct);
        await using var __ = friend;
        var guest = (PlayerEntity)server.Player("Vizinho");
        await s.Bot.SendAsync(new PartyInviteRequest { Vid = guest.Vid }, ct);
        await friend.WaitForAsync<PartyInvite>(p => p.LeaderVid == s.Player.Vid, Timeout, ct);
        await friend.SendAsync(new PartyInviteAnswer { LeaderVid = s.Player.Vid, Accept = 1 }, ct);
        await s.Bot.WaitForAsync<PartyLink>(p => p.Pid == guest.Player.Id, Timeout, ct);
        await server.OnTheTickAsync(() =>
        {
            foreach (var one in new[] { s.Player, guest }) one.QuestOf(Id).State.SetName("hunt_3_dog");
        });

        await s.KillAsync(Dog, 2);

        await server.WaitOnTheTickAsync(() => (s.Of(Id).State.GetFlag("killed"), guest.QuestOf(Id).State.GetFlag("killed")) == (2, 2), "both count the two dogs", ct);
    }

    private static readonly string OnePrize = """
        quest one_prize "Prémio" | "Prize"

        monster dog = 101
        item potion = 27001

        start {
            by itself
            offer {
                tell "Há cães a mais." | "There are too many dogs."
            }
        }

        hunt 3: kill 3 dog "Cães" | "Dogs" {
            yang 500 to 900
            item 5 potion
        }
        """.ReplaceLineEndings("\n");

    /// <summary>The prize of a hunt comes with the last kill, with a click on the line or with the login, and each of them is asked for more than once: kills beyond the
    /// last in the same tick, two clicks one after the other, all three together, and all of them again once it is paid. He has it once, in the database too</summary>
    [Theory]
    [InlineData("kill")]
    [InlineData("click")]
    [InlineData("login")]
    [InlineData("together")]
    public async Task ThePrizeOfAHunt_IsPaidOnce_WhateverAsksForItAsync(string route)
    {
        const string Id = "one_prize";
        var ct = TestContext.Current.CancellationToken;
        await using var server = HuntServer((Id, OnePrize));
        await server.InitializeAsync();
        var s = await EnterAsync(server, ct, level: 3);
        var characterId = s.Player.Player.Id;
        var gold = s.Player.Player.Gold;
        (int Potions, long Yang) Prize() => (s.Player.Inventory.Items.Where(i => i.ItemId == Newcomer.RedPotion).Sum(i => i.Count), (long)s.Player.Player.Gold - gold);
        void AskAgain()
        {
            _ = s.Of(Id).OpenLetterAsync();
            s.Player.RaiseQuestEvent(new QuestEventArgs(QuestEventKind.Login));
        }

        async Task LeaveAndReturnAsync(string state)
        {
            await s.Bot.DisposeAsync();
            await TestServer.WaitUntilAsync(async () => server.World.GetPlayer("Guioes") is null && (await SavedAsync(server, characterId, Id))?.State == state, "the logout saved the hunt", ct);
            s = await EnterAsync(server, ct);
        }

        var line = await s.Bot.WaitForAsync<QuestInfo>(q => q is { Begin: true, Title: "Prémio 3" }, Timeout, ct);
        await s.Bot.SendAsync(new ScriptButton { Index = line.Index }, ct);
        (await s.ReadAsync()).Choices.Should().HaveCount(2);
        await s.Bot.AnswerQuestAsync(0, ct);
        await s.WaitAsync(Id, "hunt_3_dog");

        if (route == "kill") await s.KillAsync(Dog, 6);
        else
        {
            var filler = new List<ItemInstance>();
            foreach (var kind in new[] { TestServer.Sword, TestServer.QuestClaw }) // the big ones first, then single cells until none is left
            {
                while (true)
                {
                    try { filler.Add(await server.GiveItemAsync(s.Player, kind)); }
                    catch (InvalidOperationException) { break; } // no place left for another one
                }
            }

            await s.KillAsync(Dog, 6);
            await s.Bot.SyncAsync(ct);
            (await server.ReadAsync(() => (s.Of(Id).State.Name, s.Of(Id).State.GetFlag("killed"), Prize()))).Should().Be(("hunt_3_dog", 3, (0, 0L)), "no room: he keeps the hunt, and has no part of the prize");
            await server.OnTheTickAsync(async () =>
            {
                foreach (var item in filler) (await s.Player.DestroyItemAsync(item)).Should().BeTrue(); // from the database too: he comes back later
                if (route != "together") return;
                AskAgain();
                AskAgain();
            });
            if (route == "click") for (var i = 0; i < 2; i++) await s.Bot.SendAsync(new ScriptButton { Index = line.Index }, ct);
            if (route == "login") await LeaveAndReturnAsync("hunt_3_dog");
        }

        await s.WaitAsync(Id, "done");
        await server.WaitOnTheTickAsync(() => !s.Player.RewardPending, "the prize is written", ct);
        var paid = await server.ReadAsync(Prize);
        paid.Potions.Should().Be(5);
        paid.Yang.Should().BeInRange(500, 900, "twice the least would be more than the most");

        await s.Bot.SendAsync(new ScriptButton { Index = line.Index }, ct);
        await server.OnTheTickAsync(AskAgain);
        await s.KillAsync(Dog, 3);
        await s.Bot.SyncAsync(ct);
        (await server.ReadAsync(Prize)).Should().Be(paid);
        await LeaveAndReturnAsync("done");
        await using var last = s.Bot;
        (await server.ReadAsync(Prize)).Should().Be(paid, "it is what was written, and the login pays nothing more");
    }

    /// <summary>The number of an answer comes from the client: one that was not offered chooses nothing, and the question is still there for the right one</summary>
    [Fact]
    public async Task AnAnswerAboveTheOptionsOfAHunt_ChoosesNothing_AndTheQuestionStaysAsync()
    {
        const string Id = "level_hunts";
        var ct = TestContext.Current.CancellationToken;
        await using var server = HuntServer();
        await server.InitializeAsync();
        var s = await EnterAsync(server, ct, level: 3);
        await using var _ = s.Bot;
        var line = await s.Bot.WaitForAsync<QuestInfo>(q => q is { Begin: true, Title: "Caçada 3" }, Timeout, ct);
        await s.Bot.SendAsync(new ScriptButton { Index = line.Index }, ct);
        (await s.ReadAsync()).Choices.Should().HaveCount(3);

        foreach (var answer in new byte[] { 3, 4, 250, 251, 255 }) // the first one above, and both sides of the number that means "next"
        {
            await s.Bot.AnswerQuestAsync(answer, ct);
            await s.Bot.SyncAsync(ct);
            (await server.ReadAsync(() => (s.Of(Id).State.Name, ReferenceEquals(s.Player.CurrentQuest, s.Of(Id))))).Should().Be(("", true), $"{answer} is no option");
        }

        await s.Bot.AnswerQuestAsync(1, ct);
        await s.WaitAsync(Id, "hunt_3_wolf");
    }

    /// <summary>A duel keeps nobody from his quests: the page opens as a person's talk does, he chooses, and the duel goes on</summary>
    [Fact]
    public async Task TheLineOfAHunt_OpensInADuelAsync()
    {
        const string Id = "level_hunts";
        var ct = TestContext.Current.CancellationToken;
        await using var server = HuntServer();
        await server.InitializeAsync();
        var s = await EnterAsync(server, ct, level: 3);
        await using var _ = s.Bot;
        var (rival, _) = await server.EnterGameAsync("vizinho", "Vizinho", ct);
        await using var __ = rival;
        var line = await s.Bot.WaitForAsync<QuestInfo>(q => q is { Begin: true, Title: "Caçada 3" }, Timeout, ct);
        await s.Bot.ChatAsync("/pvp Vizinho", ct);
        await rival.WaitForAsync<Pvp>(p => p.Mode == 1, Timeout, ct);
        await rival.ChatAsync("/pvp Guioes", ct);
        await s.Bot.WaitForAsync<Pvp>(p => p.Mode == 2, Timeout, ct);

        await s.Bot.SendAsync(new ScriptButton { Index = line.Index }, ct);
        (await s.ReadAsync()).Choices.Should().HaveCount(3);
        await s.Bot.AnswerQuestAsync(0, ct);

        await s.WaitAsync(Id, "hunt_3_dog");
        (await server.ReadAsync(() => s.Player.InDuel)).Should().BeTrue();
    }

    /// <summary>In a trade the line does nothing; and a trade that begins while the hunt is being offered ends the question, so the answer after it chooses nothing</summary>
    [Fact]
    public async Task TheLineOfAHunt_DoesNothingInATradeAsync()
    {
        const string Id = "level_hunts";
        var ct = TestContext.Current.CancellationToken;
        await using var server = HuntServer();
        await server.InitializeAsync();
        var s = await EnterAsync(server, ct, level: 3);
        await using var _ = s.Bot;
        var (other, _) = await server.EnterGameAsync("vizinho", "Vizinho", ct);
        await using var __ = other;
        var neighbour = server.Player("Vizinho");
        await s.Bot.WaitForAsync<SpawnCharacter>(c => c.Vid == neighbour.Vid, Timeout, ct);
        var line = await s.Bot.WaitForAsync<QuestInfo>(q => q is { Begin: true, Title: "Caçada 3" }, Timeout, ct);
        (string, bool, bool) Now() => (s.Of(Id).State.Name, s.Player.CurrentQuest is null, s.Player.Trade is null);

        await s.Bot.SendAsync(new ScriptButton { Index = line.Index }, ct);
        (await s.ReadAsync()).Choices.Should().HaveCount(3);
        await s.Bot.SendAsync(new ExchangeRequest { Action = ExchangeAction.Start, Arg1 = neighbour.Vid }, ct);
        await s.Bot.WaitForAsync<ExchangeReply>(r => r.Event == ExchangeEvent.Start, Timeout, ct);
        await s.Bot.AnswerQuestAsync(0, ct);
        await s.Bot.SyncAsync(ct);
        (await server.ReadAsync(Now)).Should().Be(("", true, false), "the trade ended the question");

        await s.Bot.SendAsync(new ScriptButton { Index = line.Index }, ct);
        await s.Bot.AnswerQuestAsync(0, ct);
        await s.Bot.SyncAsync(ct);
        (await server.ReadAsync(Now)).Should().Be(("", true, false), "no page opens in a trade, and the trade goes on");

        await s.Bot.SendAsync(new ExchangeRequest { Action = ExchangeAction.Cancel }, ct);
        await server.WaitOnTheTickAsync(() => s.Player.Trade is null, "the trade is over", ct);
        await s.Bot.SendAsync(new ScriptButton { Index = line.Index }, ct);
        (await s.ReadAsync()).Choices.Should().HaveCount(3);
        await s.Bot.AnswerQuestAsync(0, ct);
        await s.WaitAsync(Id, "hunt_3_dog");
    }

    /// <summary>The claws go into a trade after the keeper asked for them. A trade that begins ends the question, so the yes that comes after it answers nothing. And
    /// should a trade ever be there while the question is open, the yes takes nothing and the keeper says that it cannot be done now</summary>
    [Fact]
    public async Task ClawsPutIntoATrade_BeforeTheYes_AreNotTakenAsync()
    {
        const string Id = "two_gates";
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer
        {
            ClawAntiFlags = 0,
            QuestTexts = new Dictionary<string, string> { ["first_hunt.quest"] = Example("first_hunt"), ["two_gates.quest"] = Gates },
            GameSettings = o => o.Quests.RefuseBadTexts = true,
            Npcs = [Newcomer.Captain, Newcomer.Guard],
            Copies = [Wolf],
        };
        await server.InitializeAsync();
        var s = await EnterAsync(server, ct, level: 5);
        await using var _ = s.Bot;
        var (other, _) = await server.EnterGameAsync("vizinho", "Vizinho", ct);
        await using var __ = other;
        var neighbour = (PlayerEntity)server.Player("Vizinho");
        await server.OnTheTickAsync(() => s.Of(Id).State.SetName("gather"));
        await server.GiveItemAsync(s.Player, TestServer.QuestClaw, i => i.Count = 2);
        var claws = await s.Bot.WaitForAsync<SetItem>(i => i.ItemId == TestServer.QuestClaw, Timeout, ct);
        await s.Bot.WaitForAsync<SpawnCharacter>(c => c.Vid == neighbour.Vid, Timeout, ct);
        var add = new ExchangeRequest { Action = ExchangeAction.ItemAdd, Slot = 0, Window = claws.Window, Cell = claws.Position };
        (string, int, int) Now() => (s.Of(Id).State.Name, s.Of(Id).State.GetFlag("claws"), s.Player.Inventory.Items.Where(i => i.ItemId == TestServer.QuestClaw).Sum(i => i.Count));

        // as a player can do it
        await s.TalkAsync(s.Guard, "Queres entregar-mo?");
        await s.Bot.SendAsync(new ExchangeRequest { Action = ExchangeAction.Start, Arg1 = neighbour.Vid }, ct);
        await s.Bot.WaitForAsync<ExchangeReply>(r => r.Event == ExchangeEvent.Start, Timeout, ct);
        await s.Bot.SendAsync(add, ct);
        await other.WaitForAsync<ExchangeReply>(r => r.Event == ExchangeEvent.ItemAdd && r.Arg1 == TestServer.QuestClaw, Timeout, ct);
        await s.Bot.AnswerQuestAsync(0, ct);
        await s.Bot.SyncAsync(ct);
        (await server.ReadAsync(Now)).Should().Be(("gather", 0, 2));
        (await server.ReadAsync(() => s.Player.CurrentQuest is null)).Should().BeTrue("the trade ended the question");

        // and with the trade kept aside while the keeper asks, which no packet can do
        Pallasite.Game.PlayerUtils.Trade? open = null;
        await server.OnTheTickAsync(() => (open, s.Player.Trade) = (s.Player.Trade, null));
        await s.TalkAsync(s.Guard, "Queres entregar-mo?");
        await server.OnTheTickAsync(() => s.Player.Trade = open);
        await s.Bot.AnswerQuestAsync(0, ct);
        (await s.ReadAsync()).Text.Should().Contain("Acaba o que estás a fazer");
        (await server.ReadAsync(Now)).Should().Be(("gather", 0, 2));
    }

    /// <summary>One link of a chain: it drops the claw and takes it back</summary>
    private static string ClawLink(string id, string person, uint npc, string after, string monster, uint vnum) => $$"""
        // A test.
        quest {{id}} "Garras" | "Claws"

        npc {{person}} = {{npc}}
        monster {{monster}} = {{vnum}}
        item claw = 30028

        start {
            from {{person}}
            level 5
            {{after}}
            offer {
                {{person}}: "Traz uma garra." | "Bring a claw."
            }
        }

        step gather {
            goal claws: bring 1 claw to {{person}} "Garra" | "Claw"
            drop claw from {{monster}} 100% up to 1

            on talk {{person}} {
                if not done {
                    {{person}}: "Falta a garra." | "The claw is missing."
                    stop
                }
                finish {
                    yang 10
                }
                {{person}}: "Está pago." | "It is paid."
            }
        }
        """.ReplaceLineEndings("\n");

    /// <summary>Two quests of a chain drop and take the same quest item: the server starts, and each is played with the kills of its own monster</summary>
    [Fact]
    public async Task TwoQuestsOfAChain_ShareAQuestItemAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer
        {
            QuestTexts = new Dictionary<string, string>
            {
                ["first_hunt.quest"] = Example("first_hunt"),
                ["claws_one.quest"] = ClawLink("claws_one", "captain", Newcomer.Captain, "", "dog", Dog),
                ["claws_two.quest"] = ClawLink("claws_two", "guard", Newcomer.Guard, "after claws_one", "wolf", Wolf),
            },
            GameSettings = o => (o.Quests.RefuseBadTexts, o.Portals.FightSeconds) = (true, 0),
            Npcs = [Newcomer.Captain, Newcomer.Guard],
            Copies = [Wolf],
        };
        await server.InitializeAsync();
        var s = await EnterAsync(server, ct, level: 5);
        await using var _ = s.Bot;

        foreach (var (id, person, monster) in new[] { ("claws_one", s.Captain, Dog), ("claws_two", s.Guard, Wolf) })
        {
            await server.OnTheTickAsync(() => s.Of(id).State.SetName("gather"));
            if (monster == Wolf)
            {
                await s.KillAsync(Dog, 1);
                await s.Bot.SyncAsync(ct);
                s.Bot.TryTake<GroundItemAdd>(g => g.ItemId == TestServer.QuestClaw, out var _).Should().BeFalse("the first quest of the chain is done: its monster drops no more");
            }

            await s.KillAsync(monster, 1);
            var onGround = await s.Bot.WaitForAsync<GroundItemAdd>(g => g.ItemId == TestServer.QuestClaw, Timeout, ct);
            await s.Bot.SendAsync(new ItemPickup { Vid = onGround.Vid }, ct);
            await s.Bot.WaitForAsync<SetItem>(i => i.ItemId == TestServer.QuestClaw, Timeout, ct);
            await s.TalkAsync(person);
            await s.Bot.AnswerQuestAsync(0, ct); // yes, hand it over
            await s.WaitAsync(id, "done");
            await s.Bot.ContinueQuestAsync(ct);
        }

        (await server.ReadAsync(() => s.Player.Inventory.Items.Any(i => i.ItemId == TestServer.QuestClaw))).Should().BeFalse("both pieces were handed in");
    }

    /// <summary>A piece left over by the earlier quest of a chain counts for the later one, and is still bound to its owner</summary>
    [Fact]
    public async Task APieceLeftOver_CountsForTheLaterQuest_AndStaysBoundAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer
        {
            ClawAntiFlags = 0, // the server binds it, not the table
            QuestTexts = new Dictionary<string, string>
            {
                ["first_hunt.quest"] = Example("first_hunt"),
                ["claws_one.quest"] = ClawLink("claws_one", "captain", Newcomer.Captain, "", "dog", Dog).Replace("100% up to 1", "100% up to 2", StringComparison.Ordinal),
                ["claws_two.quest"] = ClawLink("claws_two", "guard", Newcomer.Guard, "after claws_one", "wolf", Wolf),
            },
            GameSettings = o => (o.Quests.RefuseBadTexts, o.Portals.FightSeconds) = (true, 0),
            Npcs = [Newcomer.Captain, Newcomer.Guard],
            Copies = [Wolf],
        };
        await server.InitializeAsync();
        var s = await EnterAsync(server, ct, level: 5);
        await using var _ = s.Bot;
        int Claws() => s.Player.Inventory.Items.Where(i => i.ItemId == TestServer.QuestClaw).Sum(i => i.Count);

        await server.OnTheTickAsync(() => s.Of("claws_one").State.SetName("gather"));
        for (var n = 1; n <= 2; n++)
        {
            var had = n;
            await s.KillAsync(Dog, 1);
            var onGround = await s.Bot.WaitForAsync<GroundItemAdd>(g => g.ItemId == TestServer.QuestClaw, Timeout, ct);
            await s.Bot.SendAsync(new ItemPickup { Vid = onGround.Vid }, ct);
            await server.WaitOnTheTickAsync(() => Claws() == had, $"he has {had}", ct);
        }

        await s.TalkAsync(s.Captain);
        await s.Bot.AnswerQuestAsync(0, ct);
        await s.WaitAsync("claws_one", "done");
        await s.Bot.ContinueQuestAsync(ct);
        (await server.ReadAsync(Claws)).Should().Be(1, "it took one of the two");
        const uint bound = Pallasite.Game.Quest.Files.QuestDefinitionChecks.QuestPropertyMask;
        (await server.ReadAsync(() => server.Services.GetRequiredService<IItemManager>().GetItem(TestServer.QuestClaw)!.AntiFlags & bound)).Should().Be(bound);

        await server.OnTheTickAsync(() => s.Of("claws_two").State.SetName("gather"));
        await s.TalkAsync(s.Guard);
        await s.Bot.AnswerQuestAsync(0, ct);
        await s.WaitAsync("claws_two", "done");
        (await server.ReadAsync(Claws)).Should().Be(0, "the piece of the first quest paid the second, with no kill");
    }

    /// <summary>A tradeable drop falls only for the one with the quest, goes to somebody else like any item, and falls again when his bag has none</summary>
    [Fact]
    public async Task ATradeableDrop_IsGivenAway_AndFallsAgainAsync()
    {
        const string Id = "two_gates";
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer
        {
            ClawAntiFlags = 0, // as in the table of a realm where it may be given away
            QuestTexts = new Dictionary<string, string> { ["first_hunt.quest"] = Example("first_hunt"), ["two_gates.quest"] = Gates.Replace("item claw = 30028", "monster dog = 101\nitem claw = 30028", StringComparison.Ordinal).Replace("step gather {\n", "step gather {\n    drop claw from dog 100% up to 1 tradeable\n", StringComparison.Ordinal) },
            GameSettings = o => (o.Quests.RefuseBadTexts, o.Portals.FightSeconds) = (true, 0), // nobody trades just after a fight
            Npcs = [Newcomer.Captain, Newcomer.Guard],
            Copies = [Wolf],
        };
        await server.InitializeAsync();
        var s = await EnterAsync(server, ct, level: 5);
        await using var _ = s.Bot;
        var (other, _) = await server.EnterGameAsync("vizinho", "Vizinho", ct);
        await using var __ = other;
        var neighbour = (PlayerEntity)server.Player("Vizinho");
        await server.OnTheTickAsync(() => s.Of(Id).State.SetName("gather"));
        var dog = server.SpawnMonster(Dog, s.Player.PositionX, s.Player.PositionY + 80);
        var none = await server.ReadAsync(() => (neighbour.RollQuestDrops(dog)?.Count ?? 0, s.Player.RollQuestDrops(dog)?.Count ?? 0));
        none.Should().Be((0, 1), "of one dog, only the quest of the other asks for it");
        await server.OnTheTickAsync(() => dog.Damage(neighbour, EDamageType.NORMAL, int.MaxValue));
        await other.SyncAsync(ct);
        other.TryTake<GroundItemAdd>(g => g.ItemId == TestServer.QuestClaw, out var _).Should().BeFalse("the neighbour killed it");

        await s.KillAsync(Dog, 1);
        var onGround = await s.Bot.WaitForAsync<GroundItemAdd>(g => g.ItemId == TestServer.QuestClaw, Timeout, ct);
        await s.Bot.SendAsync(new ItemPickup { Vid = onGround.Vid }, ct);
        var claw = await s.Bot.WaitForAsync<SetItem>(i => i.ItemId == TestServer.QuestClaw, Timeout, ct);
        await s.KillAsync(Dog, 1);
        await s.Bot.SyncAsync(ct);
        s.Bot.TryTake<GroundItemAdd>(g => g.ItemId == TestServer.QuestClaw, out var _).Should().BeFalse("he has one in his bag");

        await s.Bot.WaitForAsync<SpawnCharacter>(c => c.Vid == neighbour.Vid, Timeout, ct);
        await other.WaitForAsync<SpawnCharacter>(c => c.Vid == s.Player.Vid, Timeout, ct);
        await s.Bot.SendAsync(new ExchangeRequest { Action = ExchangeAction.Start, Arg1 = neighbour.Vid }, ct);
        await s.Bot.WaitForAsync<ExchangeReply>(r => r.Event == ExchangeEvent.Start, Timeout, ct);
        await s.Bot.SendAsync(new ExchangeRequest { Action = ExchangeAction.ItemAdd, Slot = 0, Window = claw.Window, Cell = claw.Position }, ct);
        await other.WaitForAsync<ExchangeReply>(r => r.Event == ExchangeEvent.ItemAdd && r.Arg1 == TestServer.QuestClaw, Timeout, ct);
        await s.Bot.SendAsync(new ExchangeRequest { Action = ExchangeAction.Accept }, ct);
        await other.WaitForAsync<ExchangeReply>(r => r.Event == ExchangeEvent.Accept && r.Arg1 == 1, Timeout, ct);
        await other.SendAsync(new ExchangeRequest { Action = ExchangeAction.Accept }, ct);
        await other.WaitForAsync<SetItem>(i => i.ItemId == TestServer.QuestClaw, Timeout, ct);
        (await server.ReadAsync(() => (s.Player.Inventory.Items.Count(i => i.ItemId == TestServer.QuestClaw), neighbour.Inventory.Items.Count(i => i.ItemId == TestServer.QuestClaw)))).Should().Be((0, 1));

        await s.KillAsync(Dog, 1);
        await s.Bot.WaitForAsync<GroundItemAdd>(g => g.ItemId == TestServer.QuestClaw, Timeout, ct);
    }

    [Fact]
    public async Task ANewQuest_IsPlayedToItsPrize_WithANewLoginInTheMiddleAsync()
    {
        const string Id = "mill_sheep";
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer();
        await server.InitializeAsync();
        var s = await EnterAsync(server, ct);
        var characterId = s.Player.Player.Id;

        (await s.TalkAsync(s.Captain)).Text.Should().Contain("Volta quando tiveres nível 5.", "he is level 1");
        await s.Bot.ContinueQuestAsync(ct);
        await server.OnTheTickAsync(() => s.Player.SetPoint(EPoint.LEVEL, 5));

        // the offer, a yes in the quest's own words, and the question at once
        var page = await s.TalkAsync(s.Captain);
        page.Text.Should().Contain("3 ovelhas");
        page.Choices.Should().Equal("Eu vou.", "Agora não");
        s.Of(Id).State.Name.Should().BeEmpty("reading is not accepting");
        await s.Bot.AnswerQuestAsync(0, ct);
        page = await s.ReadAsync();
        page.Text.Should().Contain("Como os queres apanhar?");
        page.Choices.Should().Equal("À força.", "Com isco.", "E quanto pagas?", "Ainda não sei.");
        await server.OnTheTickAsync(() => s.Of(Id).State.GetFlag("asked").Should().Be(1, "saved before he is asked"));

        // a question of his, and the same question again
        await s.Bot.AnswerQuestAsync(2, ct);
        page = await s.ReadAsync();
        page.Text.Should().Contain("poções aos outros");
        page.HasNext.Should().BeTrue();
        await s.Bot.ContinueQuestAsync(ct);
        (await s.ReadAsync()).Choices.Should().HaveCount(4);
        await s.Bot.AnswerQuestAsync(3, ct); // closing the window
        (await s.ReadAsync()).Text.Should().Contain("Decide antes");
        s.Of(Id).State.Name.Should().Be("plan");

        // another talk remembers the first
        (await s.TalkAsync(s.Captain)).Text.Should().Contain("Então, já decidiste?");
        await s.Bot.AnswerQuestAsync(1, ct);
        (await s.ReadAsync()).Text.Should().Contain("carne de cão");
        await s.WaitAsync(Id, "dogs");
        await server.OnTheTickAsync(() => s.Of(Id).State.GetFlag("way").Should().Be(2));
        await s.KillAsync(Wolf, 3); // not asked for
        await s.KillAsync(Dog, 1);
        await server.OnTheTickAsync(() => s.Of(Id).State.GetFlag("meat").Should().Be(1));

        // leaves and comes back: the step, the count and the choice are there
        await s.Bot.DisposeAsync();
        await TestServer.WaitUntilAsync(async () => server.World.GetPlayer("Guioes") is null && (await SavedAsync(server, characterId, Id))?.Flags.Any(f => f is { Key: "meat", Value: 1 }) == true, "the logout saved the count", ct);
        s = await EnterAsync(server, ct);
        await using var _ = s.Bot;
        s.Of(Id).State.Name.Should().Be("dogs");
        await s.KillAsync(Dog, 1);
        await s.WaitAsync(Id, "few_wolves"); // on done, with nobody talking: a line of the chat
        await s.Bot.WaitForAsync<ChatOutcoming>(m => m.Message.Contains("carne que chegue", StringComparison.Ordinal), Timeout, ct);
        (await s.TalkAsync(s.Captain)).Text.Should().Contain("Ainda ouço uivos");
        await s.Bot.ContinueQuestAsync(ct);
        await s.KillAsync(Wolf, 5);
        await server.OnTheTickAsync(() => s.Of(Id).State.GetFlag("baited").Should().Be(1, "it stops at what is asked"));

        // the prize of the way he chose, once
        var gold = s.Player.Player.Gold;
        (await s.TalkAsync(s.Captain)).Text.Should().Contain("Cabeça primeiro");
        await s.Bot.WaitForAsync<SetItem>(i => i.ItemId == Newcomer.RedPotion && i.Count == 5, Timeout, ct);
        await s.WaitAsync(Id, "done");
        s.Player.Player.Gold.Should().Be(gold);
        await s.Bot.SendAsync(new ClickNpc { Vid = s.Captain.Vid }, ct);
        await Task.Delay(300, ct);
        await server.OnTheTickAsync(() => s.Player.Inventory.Items.Where(i => i.ItemId == Newcomer.RedPotion).Sum(i => i.Count).Should().Be(5));
    }

    /// <summary>Without a <c>busy</c> of its own a script says the realm's (<c>quests/realm.json</c>), and without that the server's</summary>
    [Theory]
    [InlineData(null, "Acaba o que estás a fazer")]
    [InlineData("""{ "busy": { "pt": "Volta mais tarde, viajante.", "en": "Come back later, traveller." } }""", "Volta mais tarde, viajante.")]
    public async Task APlayerWhoWalksAway_ChangesNothingWithHisAnswerAsync(string? realm, string said)
    {
        const string Id = "mill_sheep";
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer(realm);
        await server.InitializeAsync();
        var s = await EnterAsync(server, ct, level: 5);
        await using var _ = s.Bot;
        await s.TalkAsync(s.Captain);
        await s.Bot.AnswerQuestAsync(0, ct);
        (await s.ReadAsync()).Choices.Should().HaveCount(4);

        await server.OnTheTickAsync(() => s.Player.Move(s.Player.PositionX + 4_000, s.Player.PositionY));
        await s.Bot.AnswerQuestAsync(0, ct);

        (await s.ReadAsync()).Text.Should().Contain(said);
        s.Of(Id).State.Name.Should().Be("plan");
        await server.OnTheTickAsync(() => s.Of(Id).State.GetFlag("way").Should().Be(0));
    }

    [Fact]
    public async Task TwoGoalsSideBySide_APaymentInTheMiddle_AndTheOtherPersonEndsItAsync()
    {
        const string Id = "clear_road";
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer();
        await server.InitializeAsync();
        var s = await EnterAsync(server, ct, level: 6);
        await using var _ = s.Bot;
        await server.OnTheTickAsync(() => s.Of("mill_sheep").State.SetName("done")); // or the Captain asks first which of the two

        await s.TalkAsync(s.Guard);
        await s.Bot.AnswerQuestAsync(1, ct);
        (await s.ReadAsync()).Text.Should().Contain("Então vai pelo rio.");
        s.Of(Id).State.Name.Should().BeEmpty();
        await s.TalkAsync(s.Guard);
        await s.Bot.AnswerQuestAsync(0, ct);
        await s.WaitAsync(Id, "road");
        await s.KillAsync(Dog, 1);
        (await s.TalkAsync(s.Guard)).Text.Should().Contain("Já trataste de 1 cães");
        await s.KillAsync(Dog, 1);
        (await s.TalkAsync(s.Guard)).Text.Should().Contain("Faltam os lobos");
        await s.KillAsync(Wolf, 2);

        await s.Bot.SendAsync(new ClickNpc { Vid = s.Guard.Vid }, ct);
        await s.Bot.WaitForAsync<SetItem>(i => i.ItemId == Newcomer.RedPotion && i.Count == 5, Timeout, ct);
        await s.WaitAsync(Id, "news");
        await server.OnTheTickAsync(() => s.Of(Id).State.GetFlag("paid_potions").Should().Be(1));
        var gold = s.Player.Player.Gold;
        (await s.TalkAsync(s.Captain, "a estrada está livre")).Choices.Should().Equal("Está.", "Deixa-me ver outra vez.");
        await s.Bot.AnswerQuestAsync(0, ct);
        (await s.ReadAsync()).Text.Should().Contain("Assim é que se começa.");
        await s.WaitAsync(Id, "done");
        s.Player.Player.Gold.Should().Be(gold + 1_500);
    }

    /// <summary>Two numbers of one person on the same map: the quest starts at the second, each takes a claw and answers, and it is paid once</summary>
    [Fact]
    public async Task TwoNumbersOfOnePerson_StartTakeAndAnswer_AndItIsPaidOnceAsync()
    {
        const string Id = "two_gates";
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer
        {
            QuestTexts = new Dictionary<string, string> { ["first_hunt.quest"] = Example("first_hunt"), ["two_gates.quest"] = Gates },
            GameSettings = o => o.Quests.RefuseBadTexts = true,
            Npcs = [Newcomer.Captain, Newcomer.Guard],
            Copies = [Wolf],
        };
        await server.InitializeAsync();
        var s = await EnterAsync(server, ct, level: 5);
        await using var _ = s.Bot;

        async Task GiveAsync(MonsterEntity to)
        {
            await server.GiveItemAsync(s.Player, TestServer.QuestClaw, i => i.Count = 1);
            var claw = await s.Bot.WaitForAsync<SetItem>(i => i.ItemId == TestServer.QuestClaw, Timeout, ct);
            await s.Bot.SendAsync(new ItemGive { TargetVid = to.Vid, Window = claw.Window, Position = (ushort)claw.Position, Count = 1 }, ct);
            if (s.Of(Id).State.Name == "done") return;
            (await s.ReadAsync()).Text.Should().Contain("Queres entregar-mo?");
            await s.Bot.AnswerQuestAsync(0, ct);
        }

        (await s.TalkAsync(s.Guard)).Text.Should().Contain("qualquer portão");
        await s.Bot.AnswerQuestAsync(0, ct);
        await s.WaitAsync(Id, "gather");
        (await s.TalkAsync(s.Captain)).Text.Should().Contain("Falta 2");
        await s.Bot.ContinueQuestAsync(ct);
        (await s.TalkAsync(s.Guard)).Text.Should().Contain("Falta 2");
        await s.Bot.ContinueQuestAsync(ct);
        var gold = s.Player.Player.Gold;

        await GiveAsync(s.Guard);
        (await s.ReadAsync()).Text.Should().Contain("Falta 1");
        await s.Bot.ContinueQuestAsync(ct);
        await GiveAsync(s.Captain);
        (await s.ReadAsync()).Text.Should().Contain("Está pago.");
        await s.Bot.ContinueQuestAsync(ct);
        await GiveAsync(s.Guard); // the second gate has nothing more to take or to pay
        await s.Bot.SendAsync(new ClickNpc { Vid = s.Guard.Vid }, ct);
        await s.Bot.SyncAsync(ct);

        s.Of(Id).State.Name.Should().Be("done");
        s.Player.Player.Gold.Should().Be(gold + 700, "paid once");
        await server.OnTheTickAsync(() => s.Player.Inventory.Items.Where(i => i.ItemId == TestServer.QuestClaw).Sum(i => (int)i.Count).Should().Be(1, "the last claw was not taken"));
    }

    /// <summary>A payment on the way is made once a round: the talk after it does not pay again, a new day does</summary>
    [Fact]
    public async Task ADailyQuest_PaysOnTheWayAgain_InANewRoundAsync()
    {
        const string Id = "two_gates";
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer
        {
            QuestTexts = new Dictionary<string, string>
            {
                ["first_hunt.quest"] = Example("first_hunt"),
                ["two_gates.quest"] = Gates.Replace("    level 5\n", "    level 5\n    daily \"Volta amanhã.\" | \"Come back tomorrow.\"\n", StringComparison.Ordinal)
                    .Replace("        if not done {\n", "        pay early {\n            yang 100\n        }\n        if not done {\n", StringComparison.Ordinal),
            },
            GameSettings = o => o.Quests.RefuseBadTexts = true,
            Npcs = [Newcomer.Captain, Newcomer.Guard],
            Copies = [Wolf],
        };
        await server.InitializeAsync();
        var s = await EnterAsync(server, ct, level: 5);
        await using var _ = s.Bot;
        var state = s.Of(Id).State;
        var gold = s.Player.Player.Gold;

        for (var round = 1; round <= 2; round++)
        {
            (await s.TalkAsync(s.Guard)).Text.Should().Contain("qualquer portão");
            await s.Bot.AnswerQuestAsync(0, ct);
            await s.WaitAsync(Id, "gather");
            await server.OnTheTickAsync(() => state.GetFlag("claws").Should().Be(0));
            for (var talk = 0; talk < 2; talk++)
            {
                (await s.TalkAsync(s.Guard)).Text.Should().Contain("Falta 2");
                await s.Bot.ContinueQuestAsync(ct);
                s.Player.Player.Gold.Should().Be(gold + 100, "once in the round");
            }

            await server.OnTheTickAsync(() => state.SetFlag("claws", 2));
            (await s.TalkAsync(s.Guard)).Text.Should().Contain("Está pago.");
            await s.Bot.ContinueQuestAsync(ct);
            state.Name.Should().Be("rest");
            s.Player.Player.Gold.Should().Be(gold += 800);
            (await s.TalkAsync(s.Guard)).Text.Should().Contain("Volta amanhã.");
            await s.Bot.ContinueQuestAsync(ct);
            await server.OnTheTickAsync(() => state.SetFlag("day", s.Player.QuestDay - 1)); // the next day
        }
    }

    /// <summary>Two goals of one step want the same item: the question splits what he has between them, and one yes gives both what it said</summary>
    [Fact]
    public async Task TwoGoalsForOneItem_ShareWhatHeBringsAsync()
    {
        const string Id = "two_gates";
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer
        {
            QuestTexts = new Dictionary<string, string>
            {
                ["first_hunt.quest"] = Example("first_hunt"),
                ["two_gates.quest"] = Gates.Replace("\"Garras\" | \"Claws\"\n", "\"Garras\" | \"Claws\"\n    goal more: bring 3 claw to keeper \"Mais garras\" | \"More claws\"\n", StringComparison.Ordinal),
            },
            GameSettings = o => o.Quests.RefuseBadTexts = true,
            Npcs = [Newcomer.Captain, Newcomer.Guard],
            Copies = [Wolf],
        };
        await server.InitializeAsync();
        var s = await EnterAsync(server, ct, level: 5);
        await using var _ = s.Bot;
        await server.OnTheTickAsync(() => s.Of(Id).State.SetName("gather"));
        await server.GiveItemAsync(s.Player, TestServer.QuestClaw, i => i.Count = 4);

        (await s.TalkAsync(s.Guard)).Text.Should().Contain(": 2", Exactly.Twice()).And.NotContain(": 3").And.NotContain(": 4");
        await s.Bot.AnswerQuestAsync(0, ct);
        (await s.ReadAsync()).Text.Should().Contain("Falta 0", "the talk goes on: nothing was too late");

        await server.OnTheTickAsync(() => (s.Of(Id).State.GetFlag("claws"), s.Of(Id).State.GetFlag("more")).Should().Be((2, 2)));
        await server.OnTheTickAsync(() => s.Player.Inventory.Items.Should().NotContain(i => i.ItemId == TestServer.QuestClaw));
    }

    /// <summary><c>boost</c>: the prize is a bonus for a time, on him at once and still on him, with no more time than before, after a new login</summary>
    [Fact]
    public async Task ABonusForATime_IsAPrize_AndIsKeptOverARelogAsync()
    {
        const string Id = "two_gates";
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer
        {
            QuestTexts = new Dictionary<string, string>
            {
                ["first_hunt.quest"] = Example("first_hunt"),
                ["two_gates.quest"] = Gates.Replace("yang 700", "boost attack 50 for 30 minutes", StringComparison.Ordinal),
            },
            GameSettings = o => (o.Quests.RefuseBadTexts, o.Quests.Limits.TimedBonuses) = (true, new() { ["attack"] = 50 }),
            Npcs = [Newcomer.Captain, Newcomer.Guard],
            Copies = [Wolf],
        };
        await server.InitializeAsync();
        var s = await EnterAsync(server, ct, level: 5);
        await server.OnTheTickAsync(() => s.Of(Id).State.SetName("gather"));
        var before = await server.ReadAsync(() => s.Player.GetBonus(EApplyType.ATT_GRADE_BONUS));
        await server.GiveItemAsync(s.Player, TestServer.QuestClaw, i => i.Count = 2);

        await s.TalkAsync(s.Guard);
        await s.Bot.AnswerQuestAsync(0, ct);
        (await s.ReadAsync()).Text.Should().Contain("Está pago.");
        await s.WaitAsync(Id, "done");
        await s.Bot.WaitForAsync<ChatOutcoming>(c => c.Message == "Bónus: Ataque +50, 30 min", Timeout, ct);
        var given = await s.Bot.WaitForAsync<AffectAdd>(a => a.Type == PlayerEntity.QuestBoostAffect, Timeout, ct);
        (given.ApplyValue, given.Duration).Should().Be((50, 1800));
        (await server.ReadAsync(() => s.Player.GetBonus(EApplyType.ATT_GRADE_BONUS))).Should().Be(before + 50);

        await s.Bot.DisposeAsync();
        await server.WaitOnTheTickAsync(() => server.World.GetPlayer("Guioes") is null, "he is out", ct);
        s = await EnterAsync(server, ct);
        await using var _ = s.Bot;
        (await server.ReadAsync(() => s.Player.AffectSecondsLeft(PlayerEntity.QuestBoostAffect, EApplyType.ATT_GRADE_BONUS))).Should().BeInRange(1, 1800);
        (await server.ReadAsync(() => s.Player.GetBonus(EApplyType.ATT_GRADE_BONUS))).Should().Be(before + 50);

        // as a potion's: death takes it off
        await server.OnTheTickAsync(() => s.Player.Damage(s.Guard, EDamageType.NORMAL, int.MaxValue));
        await server.WaitOnTheTickAsync(() => s.Player.AffectSecondsLeft(PlayerEntity.QuestBoostAffect, EApplyType.ATT_GRADE_BONUS) is null, "death takes it off", ct);
        (await server.ReadAsync(() => s.Player.GetBonus(EApplyType.ATT_GRADE_BONUS))).Should().Be(before);
    }

    /// <summary>A goal above one stack is handed over in several goes: the count is kept over a new login and the panel says it (the realm raises MaxItemCount)</summary>
    [Fact]
    public async Task AGoalOfFiveThousand_IsHandedOverInSeveralGoes_AndKeptOverARelogAsync()
    {
        const string Id = "two_gates";
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer
        {
            QuestTexts = new Dictionary<string, string>
            {
                ["first_hunt.quest"] = Example("first_hunt"),
                ["two_gates.quest"] = Gates.Replace("bring 2 claw", "bring 5000 claw", StringComparison.Ordinal),
            },
            GameSettings = o => (o.Quests.RefuseBadTexts, o.Quests.Limits.MaxItemCount) = (true, 5000),
            Npcs = [Newcomer.Captain, Newcomer.Guard],
            Copies = [Wolf],
        };
        await server.InitializeAsync();
        var s = await EnterAsync(server, ct, level: 5);
        await server.OnTheTickAsync(() => s.Of(Id).State.SetName("gather"));
        var gold = await server.ReadAsync(() => s.Player.Player.Gold);

        string Shown(int number) => number.ToString("N0", System.Globalization.CultureInfo.GetCultureInfo("pt-PT")).Replace('\u00A0', '.').Replace(' ', '.'); // as the dialog writes it

        // 7 stacks of 200, then a new login, then 9 and 9: 25 stacks are the 5000
        foreach (var (stacks, given) in new[] { (7, 1400), (9, 3200), (9, 5000) })
        {
            for (var i = 0; i < stacks; i++) await server.GiveItemAsync(s.Player, TestServer.QuestClaw, item => item.Count = 200);
            (await s.TalkAsync(s.Guard)).Text.Should().Contain($": {Shown(stacks * 200)}", "he is asked for what he has");
            await s.Bot.AnswerQuestAsync(0, ct);
            (await s.ReadAsync()).Text.Should().Contain(given < 5000 ? $"Falta {Shown(5000 - given)}" : "Está pago.");
            await s.Bot.ContinueQuestAsync(ct);
            await server.OnTheTickAsync(() => s.Player.Inventory.Items.Should().NotContain(i => i.ItemId == TestServer.QuestClaw));
            if (given == 5000) break;

            await server.OnTheTickAsync(() => s.Of(Id).State.GetFlag("claws").Should().Be(given));
            await s.Bot.DisposeAsync();
            await server.WaitOnTheTickAsync(() => server.World.GetPlayer("Guioes") is null, "he is out", ct);
            s = await EnterAsync(server, ct);
            await server.OnTheTickAsync(() => s.Of(Id).State.GetFlag("claws").Should().Be(given, "it was saved"));
            await s.Bot.SendAsync(new QuestStepsAsk(), ct);
            var panel = await s.Bot.WaitForAsync<QuestSteps>(q => q.Steps.Length > 0, Timeout, ct);
            (panel.Steps[0].Done, panel.Steps[0].Total).Should().Be(((ushort)given, (ushort)5000));
        }

        await using var _ = s.Bot;
        await s.WaitAsync(Id, "done");
        (await server.ReadAsync(() => s.Player.Player.Gold)).Should().Be(gold + 700);
    }

    /// <summary>Two quests want the same item from him: the person asks which, and the one he chose answers in that window, with no page in between that closes it</summary>
    [Fact]
    public async Task AnItemThatTwoQuestsAskFor_AMenuChooses_AndTheQuestAnswersInItsWindowAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var gates = Gates;
        await using var server = new TestServer
        {
            QuestTexts = new Dictionary<string, string> { ["first_hunt.quest"] = Example("first_hunt"), ["two_gates.quest"] = gates, ["old_gates.quest"] = gates.Replace("quest two_gates", "quest old_gates") },
            GameSettings = o => o.Quests.RefuseBadTexts = true,
            Npcs = [Newcomer.Captain, Newcomer.Guard],
            Copies = [Wolf],
        };
        await server.InitializeAsync();
        var s = await EnterAsync(server, ct, level: 5);
        await using var _ = s.Bot;
        await server.OnTheTickAsync(() =>
        {
            s.Of("two_gates").State.SetName("gather");
            s.Of("old_gates").State.SetName("gather");
        });
        await server.GiveItemAsync(s.Player, TestServer.QuestClaw, i => i.Count = 1);
        var claw = await s.Bot.WaitForAsync<SetItem>(i => i.ItemId == TestServer.QuestClaw, Timeout, ct);

        await s.Bot.SendAsync(new ItemGive { TargetVid = s.Guard.Vid, Window = claw.Window, Position = (ushort)claw.Position, Count = 1 }, ct);
        (await s.Bot.ReadQuestAsync(Timeout, ct)).Choices.Should().HaveCount(3, "each quest, and the way out");
        await s.Bot.AnswerQuestAsync(0, ct);
        (await s.Bot.ReadQuestAsync(Timeout, ct)).Text.Should().Contain("Queres entregar-mo?", "the first page after the menu is the quest's own");
        await s.Bot.AnswerQuestAsync(0, ct);

        (await s.Bot.ReadQuestAsync(Timeout, ct)).Text.Should().Contain("Falta 1");
        await server.OnTheTickAsync(() => (s.Of("two_gates").State.GetFlag("claws") + s.Of("old_gates").State.GetFlag("claws")).Should().Be(1, "one of them took it"));
    }

    /// <summary>One person with another number on each map: the arrow is on the one of the player's map, before and after he goes to the other</summary>
    [Fact]
    public async Task APersonWithANumberOnEachMap_HasTheArrowOfThePlayersMapAsync()
    {
        const int OtherX = 50_000, OtherY = 60_000;
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer
        {
            QuestTexts = new Dictionary<string, string> { ["two_gates.quest"] = Gates },
            GameSettings = o => o.Quests.RefuseBadTexts = true,
            Npcs = [Newcomer.Captain, Newcomer.Guard],
            MoreMaps = ["metin2_map_other 0 0 4 4"],
        };
        await server.InitializeAsync();
        var here = server.SpawnGuard(TestServer.WildDog, TestServer.StartX + 300, TestServer.StartY, Newcomer.Guard); // the second number
        var there = server.SpawnGuard(TestServer.WildDog, OtherX + 300, OtherY, Newcomer.Captain);
        var (bot, _) = await server.EnterGameAsync("setas", "Setas", ct);
        await using var _b = bot;
        await server.OnTheTickAsync(() => server.Player("Setas").SetPoint(EPoint.LEVEL, 5));
        await bot.WaitForAsync<Pallasite.API.Packets.Quest.TargetCreate>(t => t.Vid == here.Vid, Timeout, ct);

        await server.OnTheTickAsync(() => server.Player("Setas").Teleport(OtherX, OtherY));
        await server.FollowWarpAsync("setas", bot, "Setas", ct);

        await bot.WaitForAsync<Pallasite.API.Packets.Quest.TargetCreate>(t => t.Vid == there.Vid, Timeout, ct);
    }

    /// <summary>
    /// The feast of the page for writers: nothing before it, an arrow at its start, a page left open over the end begins nothing, whoever has begun may go on for
    /// three days, his wax stays, and with next year's dates it is there again
    /// </summary>
    [Fact]
    public async Task AQuestOfASeason_ComesAndGoesWithItsPeriodAsync()
    {
        const string Id = "night_lanterns";
        var ct = TestContext.Current.CancellationToken;
        var clock = new Clock(); // 2030-03-01 12:00
        var dates = new Dictionary<string, string?>
        {
            ["Game:Periods:Dates:Halloween:Start"] = "2030-03-01 13:00",
            ["Game:Periods:Dates:Halloween:End"] = "2030-03-03 00:00",
        };
        await using var server = new TestServer
        {
            Configuration = dates,
            ReplaceServices = services => services.AddSingleton<TimeProvider>(clock),
            ExtraExperience = string.Concat(Enumerable.Range(6, 16).Select(n => $"{n * 1000}\n")), // the start asks level 10
            QuestTexts = new Dictionary<string, string> { ["first_hunt.quest"] = Example("first_hunt"), [$"{Id}.quest"] = Example(Id).Replace("wolf 20%", "wolf 100%", StringComparison.Ordinal) },
            GameSettings = o => o.Quests.RefuseBadTexts = true,
            Npcs = [Newcomer.Captain, Newcomer.Guard],
            Copies = [Wolf],
        };
        await server.InitializeAsync();
        var s = await EnterAsync(server, ct, level: 10);
        var characterId = s.Player.Player.Id;
        int Wax() => s.Player.Inventory.Items.Where(i => i.ItemId == TestServer.QuestClaw).Sum(i => (int)i.Count);
        async Task GatherAsync(int count)
        {
            for (var i = 0; i < count; i++)
            {
                await s.KillAsync(Wolf, 1);
                var fallen = await s.Bot.WaitForAsync<GroundItemAdd>(g => g.ItemId == TestServer.QuestClaw, Timeout, ct);
                await s.Bot.SendAsync(new ItemPickup { Vid = fallen.Vid }, ct);
                await s.Bot.WaitForAsync<GroundItemRemove>(g => g.Vid == fallen.Vid, Timeout, ct);
            }
        }

        async Task LeaveAsync()
        {
            await s.Bot.DisposeAsync();
            await TestServer.WaitUntilAsync(async () => server.World.GetPlayer("Guioes") is null && (await SavedAsync(server, characterId, Id))?.State == "gather", "the logout saved the quest", ct);
        }

        // the day before: nobody shows the way to the Guard, and he has nothing to say
        await Task.Delay(1500, ct); // longer than the pass that looks at it
        s.Bot.TryTake<TargetCreate>(t => t.Vid == s.Guard.Vid, out var early).Should().BeFalse("the feast has not begun");
        early.Should().BeNull();

        // it begins, and ends, while he stands there
        clock.Ahead = TimeSpan.FromHours(1);
        var arrow = await s.Bot.WaitForAsync<TargetCreate>(t => t.Vid == s.Guard.Vid, Timeout, ct);
        await s.TalkAsync(s.Guard, "As lanternas");
        clock.Ahead = TimeSpan.FromHours(36); // midnight: it is over
        await s.Bot.WaitForAsync<TargetDelete>(t => t.Id == arrow.Id, Timeout, ct);
        await s.Bot.AnswerQuestAsync(0, ct);
        (await s.ReadAsync()).Text.Should().Contain("Isto já não está disponível para ti.");
        s.Of(Id).State.Name.Should().BeEmpty("he accepted what was over");

        // in its last second he begins, and what he takes from the wolves is his
        clock.Ahead = TimeSpan.FromHours(36) - TimeSpan.FromSeconds(1);
        await s.TalkAsync(s.Guard, "As lanternas");
        await s.Bot.AnswerQuestAsync(0, ct);
        await s.WaitAsync(Id, "gather");
        await GatherAsync(2);
        (await server.ReadAsync(Wax)).Should().Be(2);

        // after the end no wolf has any, and what he has is still taken
        clock.Ahead = TimeSpan.FromHours(37);
        await s.KillAsync(Wolf, 2);
        await s.Bot.SyncAsync(ct);
        s.Bot.TryTake<GroundItemAdd>(g => g.ItemId == TestServer.QuestClaw, out var _).Should().BeFalse("the feast is over");
        await LeaveAsync();

        // the three days go by while he is away
        clock.Ahead = TimeSpan.FromHours(36 + 72);
        s = await EnterAsync(server, ct, level: 10);
        await s.WaitAsync(Id, "");
        (await server.ReadAsync(Wax)).Should().Be(2, "nothing is taken out of a bag");
        await s.Bot.DisposeAsync();
        await TestServer.WaitUntilAsync(async () => server.World.GetPlayer("Guioes") is null && (await SavedAsync(server, characterId, Id))?.State.Length is null or 0, "the logout saved that he is out of it", ct);

        // next year: other dates in the options, and another start of the server
        (dates["Game:Periods:Dates:Halloween:Start"], dates["Game:Periods:Dates:Halloween:End"]) = ("2031-03-01 00:00", "2031-03-03 00:00");
        clock.Ahead = TimeSpan.FromDays(365);
        await server.RestartAsync();
        for (var round = 0; round < 2; round++)
        {
            s = await EnterAsync(server, ct, level: 10);
            if (round == 1) break;
            await s.TalkAsync(s.Guard, "As lanternas");
            await s.Bot.AnswerQuestAsync(0, ct);
            await s.WaitAsync(Id, "gather");
            await GatherAsync(3);
            (await server.ReadAsync(Wax)).Should().Be(5, "what he had from the last feast counts");
            var gold = s.Player.Player.Gold;
            await s.TalkAsync(s.Guard);
            await s.Bot.AnswerQuestAsync(0, ct);
            await s.WaitAsync(Id, "rest");
            await TestServer.WaitUntilAsync(async () => await server.ReadAsync(() => s.Player.Player.Gold) == gold + 5000, "he was paid", ct);
            await s.Bot.DisposeAsync();
            await TestServer.WaitUntilAsync(async () => server.World.GetPlayer("Guioes") is null && (await SavedAsync(server, characterId, Id))?.State == "rest", "the logout saved the round", ct);
        }

        // once in each feast, also over a new login
        await using var _ = s.Bot;
        await s.TalkAsync(s.Guard, "Este ano já tens a tua parte feita.");
    }

    private static async Task<QuestStateData?> SavedAsync(TestServer server, uint characterId, string quest)
    {
        using var scope = server.Services.CreateScope();
        return (await scope.ServiceProvider.GetRequiredService<IQuestStateRepository>().GetAsync(characterId)).SingleOrDefault(x => x.QuestId == quest);
    }
}
