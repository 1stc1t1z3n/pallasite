using AwesomeAssertions;
using Pallasite.API;
using Pallasite.Game;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Quest;
using Pallasite.Game.World;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>The guard of a dungeon who is also a person of a quest: a step under way that asks for him has the click, the dungeon every other one</summary>
public sealed class DungeonGuardQuestTests
{
    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;
    private const uint Keeper = 21_111, Elder = 21_110;

    private const string Dungeon = """
        {
          "id": "test_cave", "map": "metin2_map_a1",
          "entry": { "npc": 21111, "minLevel": 1, "maxLevel": 100, "minPlayers": 1, "maxPlayers": 8, "x": 800, "y": 800 },
          "exit": { "map": "metin2_map_a1", "x": 654, "y": 701 },
          "timeLimitSeconds": 600
        }
        """;

    private const string Quest = """
        quest proof "Prova" | "Proof"
        npc elder = 21110
        npc keeper = 21111
        monster prey = 101
        start {
            from elder
            offer {
                elder: "Vai." | "Go."
            }
        }
        step ask {
            goal talk keeper "Fala" | "Talk"
            on talk keeper {
                keeper: "Um." | "One."
                go quiet
            }
        }
        step quiet {
            goal kills: kill 1 prey "Caça" | "Hunt"
            back to elder "Volta" | "Back"
            on talk elder {
                go hunt
            }
        }
        step hunt {
            goal more: kill 1 prey "Caça" | "Hunt"
            back to elder "Volta" | "Back"
            on talk keeper {
                keeper: "Dois." | "Two."
            }
            on talk elder {
                if done {
                    finish {
                        yang 1
                    }
                }
            }
        }
        """;

    [Fact]
    public async Task AStepUnderWayHasTheClick_AndNeverClosesTheWayInAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer
        {
            Dungeons = new Dictionary<string, string> { ["test_cave.json"] = Dungeon },
            QuestTexts = new Dictionary<string, string> { ["shipped/proof.quest"] = Quest },
            Npcs = [Elder, Keeper],
            GameSettings = o => (o.Dungeons.EntryEverySeconds, o.Portals.WarpSeconds, o.Portals.FightSeconds) = (0, 0, 0),
        };
        await server.InitializeAsync();
        var guard = server.SpawnGuard(101, TestServer.StartX + 300, TestServer.StartY, Keeper);
        var (a, _) = await server.EnterGameAsync("guarda1", "Guarda1", ct);
        await using var _a = a;
        var player = (PlayerEntity)server.Player("Guarda1");
        await TestServer.WaitUntilAsync(async () => await server.ReadAsync(() => player.Map?.GetEntity(guard.Vid) is not null), "the guard", ct);

        // the step asks for him: the quest's talk, although he is the guard
        await server.OnTheTickAsync(() => player.QuestOf("proof").State.SetName("ask"));
        await a.SendAsync(new ClickNpc { Vid = guard.Vid }, ct);
        await a.WaitForAsync<QuestScript>(q => q.Source.Contains("Um.", StringComparison.Ordinal), Timeout, ct);

        // a talk that can be asked for again and again: heard once, then offered beside the entrance
        await server.OnTheTickAsync(() => player.QuestOf("proof").State.SetName("hunt"));
        await a.SendAsync(new ClickNpc { Vid = guard.Vid }, ct);
        await a.WaitForAsync<QuestScript>(q => q.Source.Contains("Dois.", StringComparison.Ordinal), Timeout, ct);
        await a.SendAsync(new ClickNpc { Vid = guard.Vid }, ct);
        var menu = await a.WaitForAsync<QuestScript>(q => q.Source.Contains("Entrar na masmorra", StringComparison.Ordinal), Timeout, ct);
        menu.Source.Should().Contain("Prova");
        (await server.ReadAsync(() => player.CopyPlace)).Should().BeNull();
        await a.SendAsync(new QuestAnswer { Answer = 1 }, ct);
        await server.FollowWarpAsync("guarda1", a, "Guarda1", ct);

        await ComeBackAndLeaveAsync(server, a, "guarda1", "Guarda1", ct);
    }

    /// <summary>The choice stays on the screen: the answer is taken for what is true when it comes</summary>
    [Theory]
    [InlineData(true)] // somebody else took him in meanwhile: "enter" must not put him out
    [InlineData(false)] // he walked away
    public async Task AnAnswerThatComesLate_IsAskedAgainAsync(bool hasAPlace)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = ServerWithTheQuest();
        await server.InitializeAsync();
        var guard = server.SpawnGuard(101, TestServer.StartX + 300, TestServer.StartY, Keeper);
        var (a, _) = await server.EnterGameAsync("guarda3", "Guarda3", ct);
        await using var _a = a;
        var player = (PlayerEntity)server.Player("Guarda3");
        await TestServer.WaitUntilAsync(async () => await server.ReadAsync(() => player.Map?.GetEntity(guard.Vid) is not null), "the guard", ct);
        await server.OnTheTickAsync(() => player.QuestOf("proof").State.SetName("hunt"));
        await a.SendAsync(new ClickNpc { Vid = guard.Vid }, ct);
        await a.WaitForAsync<QuestScript>(q => q.Source.Contains("Dois.", StringComparison.Ordinal), Timeout, ct);
        await a.SendAsync(new ClickNpc { Vid = guard.Vid }, ct);
        await a.WaitForAsync<QuestScript>(q => q.Source.Contains("Entrar na masmorra", StringComparison.Ordinal), Timeout, ct);

        var world = (Pallasite.Game.World.World)server.World;
        await server.OnTheTickAsync(() =>
        {
            if (!hasAPlace) player.PlaceAt(player.PositionX + 5000, player.PositionY);
            else player.CopyPlace = world.Enter(player.Player.Id, world.MakeCopy(TestServer.MapName, 1)!, (TestServer.StartX, TestServer.StartY), (TestServer.StartX, TestServer.StartY));
        });
        await a.SendAsync(new QuestAnswer { Answer = 1 }, ct);

        if (!hasAPlace) await a.WaitForAsync<ChatOutcoming>(c => c.Message == Texts.Dungeons.GuardFar.Format(Language.Pt), Timeout, ct);
        await a.SyncAsync(ct);
        await server.OnTheTickAsync(() =>
        {
            (world.PlaceOf(player.Player.Id) is not null).Should().Be(hasAPlace);
            player.CurrentQuest.Should().BeNull("the menu is closed");
            player.WarpTo.Should().BeNull();
        });
    }

    private static TestServer ServerWithTheQuest() => new()
    {
        Dungeons = new Dictionary<string, string> { ["test_cave.json"] = Dungeon },
        QuestTexts = new Dictionary<string, string> { ["shipped/proof.quest"] = Quest },
        Npcs = [Elder, Keeper],
        GameSettings = o => (o.Dungeons.EntryEverySeconds, o.Portals.WarpSeconds, o.Portals.FightSeconds) = (0, 0, 0),
    };

    [Theory]
    [InlineData("quiet")] // a step under way that does not ask for him
    [InlineData("")] // nothing begun
    public async Task WithoutSuchAStep_TheDungeonAnswersAsync(string step)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer
        {
            Dungeons = new Dictionary<string, string> { ["test_cave.json"] = Dungeon },
            QuestTexts = new Dictionary<string, string> { ["shipped/proof.quest"] = Quest },
            Npcs = [Elder, Keeper],
            GameSettings = o => (o.Dungeons.EntryEverySeconds, o.Portals.WarpSeconds, o.Portals.FightSeconds) = (0, 0, 0),
        };
        await server.InitializeAsync();
        var guard = server.SpawnGuard(101, TestServer.StartX + 300, TestServer.StartY, Keeper);
        var (a, _) = await server.EnterGameAsync("guarda2", "Guarda2", ct);
        await using var _a = a;
        var player = (PlayerEntity)server.Player("Guarda2");
        await TestServer.WaitUntilAsync(async () => await server.ReadAsync(() => player.Map?.GetEntity(guard.Vid) is not null), "the guard", ct);
        await server.OnTheTickAsync(() => player.QuestOf("proof").State.SetName(step));

        await a.SendAsync(new ClickNpc { Vid = guard.Vid }, ct);
        await server.FollowWarpAsync("guarda2", a, "Guarda2", ct);

        await ComeBackAndLeaveAsync(server, a, "guarda2", "Guarda2", ct);
    }

    /// <summary>A lost connection, back into the copy, and the guard inside is the way out whatever the quest is at: here a step that asks for him</summary>
    private static async Task ComeBackAndLeaveAsync(TestServer server, HeadlessClient bot, string account, string name, CancellationToken ct)
    {
        var copy = (Map)((PlayerEntity)server.Player(name)).SpawnedOn!;
        copy.IsCopy.Should().BeTrue();
        await server.OnTheTickAsync(() => ((PlayerEntity)server.Player(name)).QuestOf("proof").State.SetName("hunt"));
        await bot.DisposeAsync();
        await server.WaitForTheSessionToEndAsync(account, ct);
        var (again, _) = await server.EnterGameAsync(account, name, ct);
        await using var _again = again;
        var player = (PlayerEntity)server.Player(name);
        player.SpawnedOn.Should().BeSameAs(copy);

        var (x, y) = await server.ReadAsync(() => (player.PositionX, player.PositionY));
        var inside = server.SpawnGuard(101, x + 200, y, Keeper, copy);
        await TestServer.WaitUntilAsync(async () => await server.ReadAsync(() => player.Map?.GetEntity(inside.Vid) is not null), "the guard inside", ct);
        await again.SendAsync(new ClickNpc { Vid = inside.Vid }, ct);
        await server.FollowWarpAsync(account, again, name, ct);
        (await server.ReadAsync(() => ((PlayerEntity)server.Player(name)).CopyPlace)).Should().BeNull();
    }

    [Fact]
    public async Task AQuestThatBeginsWithAGuard_StopsTheStartAsync()
    {
        var server = ServerWithAQuestThatBeginsWithTheGuard();
        try
        {
            var start = async () => await server.InitializeAsync();

            (await start.Should().ThrowAsync<FatalLoadException>()).Which.Message.Should().Contain("cannot begin with him");
        }
        finally
        {
            try
            {
                await server.DisposeAsync();
            }
            catch (FatalLoadException)
            {
                // the host that did not start says so again as it stops
            }
        }
    }

    private static TestServer ServerWithAQuestThatBeginsWithTheGuard() => new()
    {
        Dungeons = new Dictionary<string, string> { ["test_cave.json"] = Dungeon },
        QuestTexts = new Dictionary<string, string> { ["shipped/offer.quest"] = Newcomer.Stub("offer", Keeper) },
        Npcs = [Keeper],
    };
}
