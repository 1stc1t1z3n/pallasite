using Microsoft.EntityFrameworkCore;
using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Quest;
using Pallasite.API.Packets.Refine;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Packets.Party;
using Pallasite.Game.Dungeons;
using Pallasite.Game.World;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>DG-05: a dungeon with phases from the way in to the way out, with two bots</summary>
public sealed class DungeonRunTests
{
    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;

    private const string File = """
        {
          "id": "test_cave", "map": "metin2_map_a1",
          "entry": { "npc": 101, "minLevel": 1, "maxLevel": 100, "minPlayers": 1, "maxPlayers": 8, "x": 800, "y": 800 },
          "exit": { "map": "metin2_map_a1", "x": 654, "y": 701 },
          "timeLimitSeconds": 600, "deaths": 2, "experiencePercent": 300, "noDrops": [101],
          "phases": [
            { "at": { "x": 800, "y": 800 },
              "spawn": [ { "monster": 101, "x": 800, "y": 800, "count": 2 } ],
              "waves": { "spawn": [ { "monster": 101, "x": 800, "y": 800 } ], "everySeconds": 5, "maxAlive": 10 },
              "until": { "kills": [3, 3] } },
            { "at": { "x": 820, "y": 820 },
              "spawn": [ { "monster": 101, "x": 820, "y": 820 } ], "until": { "killed": "all" } }
          ]
        }
        """;

    // a drop that rolls for sure: the sword of the seed
    private const string Drops = "Group\tDog\n{\n\tMob\t101\n\tType\tdrop\n\t1\t10\t1\t100000000\n}\n";

    private static TestServer NewServer() => new()
    {
        Dungeons = new Dictionary<string, string> { ["test_cave.json"] = File },
        MobDrops = Drops,
        GameSettings = o => (o.Dungeons.EntryEverySeconds, o.Dungeons.WonSeconds, o.Dungeons.ConsentSeconds, o.Restart.HereSeconds, o.Portals.FightSeconds, o.Portals.WarpSeconds) = (0, 2, 0, 0, 0, 0), // nobody is asked, no wait to restart, no wait after the control kill: the rules under test are the phases' and the deaths'
    };

    private static async Task<T> OnTheTickAsync<T>(TestServer server, Func<T> read)
    {
        var value = default(T)!;
        await server.OnTheTickAsync(() => value = read());
        return value;
    }

    [Fact]
    public async Task WhoLosesTheConnectionOnAFloor_ComesBackWithTheSameLife_DeathsLeftAndKillsAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer();
        await server.InitializeAsync();
        var guard = server.SpawnGuard(101, TestServer.StartX + 300, TestServer.StartY);
        var (a, _) = await server.EnterGameAsync("corte1", "Corte1", ct);
        await TestServer.WaitUntilAsync(async () => await OnTheTickAsync(server, () => server.Player("Corte1").Map?.GetEntity(guard.Vid) is not null), "the guard", ct);
        await a.SendAsync(new ClickNpc { Vid = guard.Vid }, ct);
        await server.FollowWarpAsync("corte1", a, "Corte1", ct);
        var p = (PlayerEntity)server.Player("Corte1");
        var (copy, run) = await server.RunOfAsync(p);
        await TestServer.WaitUntilAsync(async () => await OnTheTickAsync(server, () => run is { Phase: 0, Alive: >= 3 }), "the first phase", ct);

        // one death of two, one kill of three
        await server.OnTheTickAsync(() => p.Die());
        await a.ChatAsync("/restart_here", ct);
        await TestServer.WaitUntilAsync(async () => await OnTheTickAsync(server, () => !p.Dead), "up again", ct);
        var (life, spirit) = (0L, 0L);
        await server.OnTheTickAsync(() =>
        {
            run.AliveMonsters.First().Damage(p, EDamageType.NORMAL, 1_000_000);
            (p.Health, p.Mana) = (100, 7);
            (life, spirit) = (p.Health, p.Mana);
        });

        await a.DisposeAsync();
        await server.WaitForTheSessionToEndAsync("corte1", ct);
        var (again, _) = await server.EnterGameAsync("corte1", "Corte1", ct);
        await using var _again = again;
        var back = (PlayerEntity)server.Player("Corte1");
        await server.OnTheTickAsync(() =>
        {
            back.SpawnedOn.Should().BeSameAs(copy);
            (back.Health, back.Mana).Should().Be((life, spirit));
            (run.Phase, run.DeathsOf(back.Player.Id)).Should().Be((0, 1));
            foreach (var m in run.AliveMonsters.Take(2).ToList()) m.Damage(back, EDamageType.NORMAL, 1_000_000);
        });
        await TestServer.WaitUntilAsync(async () => await OnTheTickAsync(server, () => run.Phase == 1), "the kill from before still counts", ct);
        await server.OnTheTickAsync(() => back.Die());
        await server.OnTheTickAsync(() => run.OutOfDeaths(back.Player.Id).Should().BeTrue("the death from before still counts"));
    }

    [Fact]
    public async Task TwoBots_AWave_ANewFloorWithoutReconnecting_DeathsRunOut_TheLastKill_AndBothAreOutAgainAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer();
        await server.InitializeAsync();
        var guard = server.SpawnGuard(101, TestServer.StartX + 300, TestServer.StartY);
        var (a, _) = await server.EnterGameAsync("fase1", "Fase1", ct);
        await using var _a = a;
        var (b, _) = await server.EnterGameAsync("fase2", "Fase2", ct);
        await using var _b = b;
        await TestServer.WaitUntilAsync(async () => await OnTheTickAsync(server, () => server.Player("Fase1").Map?.GetEntity(guard.Vid) is not null), "the guard", ct);
        var (pa, pb) = ((PlayerEntity)server.Player("Fase1"), (PlayerEntity)server.Player("Fase2"));

        // the control: a kill in the open leaves the sword on the ground
        var open = server.SpawnMonster(TestServer.WildDog, pa.PositionX + 100, pa.PositionY);
        await a.WaitForAsync<SpawnCharacter>(s => s.Vid == open.Vid, Timeout, ct);
        await server.OnTheTickAsync(() => open.Damage(pa, EDamageType.NORMAL, 1_000_000));
        (await OnTheTickAsync(server, () => pa.Map!.Entities.OfType<GroundItem>().Count())).Should().BeGreaterThan(0, "a dog of the open map drops");

        await a.SendAsync(new PartyInviteRequest { Vid = pb.Vid }, ct);
        await b.WaitForAsync<PartyInvite>(p => p.LeaderVid == pa.Vid, Timeout, ct);
        await b.SendAsync(new PartyInviteAnswer { LeaderVid = pa.Vid, Accept = 1 }, ct);
        await a.WaitForAsync<PartyLink>(p => p.Pid == pb.Player.Id, Timeout, ct);

        await a.SendAsync(new ClickNpc { Vid = guard.Vid }, ct);
        await Task.WhenAll(server.FollowWarpAsync("fase1", a, "Fase1", ct), server.FollowWarpAsync("fase2", b, "Fase2", ct));
        (pa, pb) = ((PlayerEntity)server.Player("Fase1"), (PlayerEntity)server.Player("Fase2"));
        var (copy, run) = await server.RunOfAsync(pa);

        // everybody is in: the first phase begins, and a wave comes
        await TestServer.WaitUntilAsync(async () => await OnTheTickAsync(server, () => run is { Phase: 0, Alive: >= 3 }), "the first phase and a wave", ct);
        var experience = await OnTheTickAsync(server, () => pa.GetPoint(EPoint.EXPERIENCE));
        var before = a.PacketLog.Count;

        // three kills end it; what is left is taken away
        await server.OnTheTickAsync(() =>
        {
            foreach (var m in run.AliveMonsters.Take(3).ToList()) m.Damage(pa, EDamageType.NORMAL, 1_000_000);
        });
        await TestServer.WaitUntilAsync(async () => await OnTheTickAsync(server, () => run.Phase == 1), "the second floor", ct);
        (await OnTheTickAsync(server, () => pa.GetPoint(EPoint.EXPERIENCE))).Should().BeGreaterThan(experience, "the kills give experience, though they drop nothing");
        (await OnTheTickAsync(server, () => copy.Entities.OfType<GroundItem>().Count())).Should().Be(0, "noDrops: the dogs of the copy leave nothing");

        // the new floor: the same connections, the same entities, the start of the floor, no warp
        var floor = DungeonManager.Corner(copy, 820, 820);
        // one or two paces apart, by the slot of each: the one in slot 0 stands on the start of the floor
        (await OnTheTickAsync(server, () => DungeonManager.Spread(copy, floor, pa.CopyPlace!.Slot))).Should().Be(await OnTheTickAsync(server, () => (pa.PositionX, pa.PositionY)));
        (await OnTheTickAsync(server, () => DungeonManager.Spread(copy, floor, pb.CopyPlace!.Slot))).Should().Be(await OnTheTickAsync(server, () => (pb.PositionX, pb.PositionY)));
        server.Player("Fase1").Should().BeSameAs(pa);
        a.PacketLog.Skip(before).Select(e => e.Packet).OfType<Warp>().Should().BeEmpty("a floor is not a reconnection");
        a.PacketLog.Skip(before).Select(e => e.Packet).OfType<SpawnCharacter>().Should().Contain(s => s.Vid == pa.Vid, "the client is shown again where it stands");

        // the first step after the floor change is taken from the new place: the server does not pull the player back
        a.Position.Should().Be(await OnTheTickAsync(server, () => (pa.PositionX, pa.PositionY)), "the client was told the start of the floor");
        (await a.WalkAsync(cancellationToken: ct)).Should().BeTrue("the steps after the change of floor are accepted, not put back");
        var stood = await OnTheTickAsync(server, () => DungeonManager.Spread(copy, floor, pa.CopyPlace!.Slot));
        (await OnTheTickAsync(server, () => pa.PositionX)).Should().BeInRange(stood.X + 1, stood.X + 400);

        // two deaths: the first restarts here, at the start of the floor; the second is the last
        await server.OnTheTickAsync(() => pb.Die());
        await b.ChatAsync("/restart_here", ct);
        await TestServer.WaitUntilAsync(async () => await OnTheTickAsync(server, () => !pb.Dead), "up again", ct);
        var revived = await OnTheTickAsync(server, () => DungeonManager.Spread(copy, floor, pb.CopyPlace!.Slot));
        (await OnTheTickAsync(server, () => (pb.PositionX, pb.PositionY))).Should().Be(revived);
        await b.SyncAsync(ct);
        b.Position.Should().Be(revived, "the client was told where the revive put him");
        (await b.WalkAsync(cancellationToken: ct)).Should().BeTrue("the steps after a revive on a floor are accepted");
        await server.OnTheTickAsync(() => pb.Die());
        await b.ChatAsync("/restart_here", ct);
        await b.SyncAsync(ct);
        await b.SyncAsync(ct);
        (await OnTheTickAsync(server, () => pb.Dead)).Should().BeTrue("no deaths left: he lies there");

        // who was saved dead with no deaths left does not come back to the copy: the next login is at the exit, alive
        await b.DisposeAsync();
        await server.WaitForTheSessionToEndAsync("fase2", ct);
        var (b2, _) = await server.EnterGameAsync("fase2", "Fase2", ct);
        await using var _b2 = b2;
        var again = (PlayerEntity)server.Player("Fase2");
        again.CopyPlace.Should().BeNull("the place ended");
        await server.OnTheTickAsync(() => again.SpawnedOn.Should().BeSameAs(server.World.GetMapByName(TestServer.MapName), "he is not in the copy"));
        again.Dead.Should().BeFalse();
        await server.OnTheTickAsync(() => (again.PositionX, again.PositionY).Should().Be((409600 + 654 * 100, 896000 + 701 * 100), "at the exit"));

        // the last kill: the win, and a little later everybody is sent to the exit
        await server.OnTheTickAsync(() =>
        {
            foreach (var m in run.AliveMonsters.ToList()) m.Damage(pa, EDamageType.NORMAL, 1_000_000);
        });
        await TestServer.WaitUntilAsync(async () => await OnTheTickAsync(server, () => run.Now == DungeonRun.Stage.Won), "the win", ct);
        await server.FollowWarpAsync("fase1", a, "Fase1", ct);
        foreach (var name in new[] { "Fase1" })
        {
            var p = (PlayerEntity)server.Player(name);
            await server.OnTheTickAsync(() => p.SpawnedOn.Should().BeSameAs(server.World.GetMapByName(TestServer.MapName), name));
            p.CopyPlace.Should().BeNull(name);
            await server.OnTheTickAsync(() => (p.PositionX, p.PositionY).Should().Be((409600 + 654 * 100, 896000 + 701 * 100), name));
        }
    }
    /// <summary>The entry question is the server's own: a click on a person, or an option that does not exist, does not end it; the member says yes and the party goes in</summary>
    [Fact]
    public async Task AMemberWhoClicksAPersonDuringTheEntryQuestion_KeepsTheQuest_AndTheyGoInAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer
        {
            Dungeons = new Dictionary<string, string> { ["test_cave.json"] = File },
            GameSettings = o => (o.Dungeons.EntryEverySeconds, o.Dungeons.WonSeconds, o.Dungeons.ConsentSeconds, o.Restart.HereSeconds, o.Portals.FightSeconds, o.Portals.WarpSeconds) = (0, 2, 30, 0, 0, 0),
        };
        await server.InitializeAsync();
        var guard = server.SpawnGuard(101, TestServer.StartX + 300, TestServer.StartY);
        var person = server.SpawnGuard(TestServer.WildDog, TestServer.StartX + 200, TestServer.StartY, 20355);
        var (a, _) = await server.EnterGameAsync("consent1", "Consent1", ct);
        await using var _a = a;
        var (b, _) = await server.EnterGameAsync("consent2", "Consent2", ct);
        await using var _b = b;
        await TestServer.WaitUntilAsync(async () => await OnTheTickAsync(server, () => server.Player("Consent1").Map?.GetEntity(guard.Vid) is not null && server.Player("Consent1").Map?.GetEntity(person.Vid) is not null), "the people", ct);
        var (pa, pb) = ((PlayerEntity)server.Player("Consent1"), (PlayerEntity)server.Player("Consent2"));
        await a.SendAsync(new PartyInviteRequest { Vid = pb.Vid }, ct);
        await b.WaitForAsync<PartyInvite>(p => p.LeaderVid == pa.Vid, Timeout, ct);
        await b.SendAsync(new PartyInviteAnswer { LeaderVid = pa.Vid, Accept = 1 }, ct);
        await a.WaitForAsync<PartyLink>(p => p.Pid == pb.Player.Id, Timeout, ct);

        await a.SendAsync(new ClickNpc { Vid = guard.Vid }, ct);
        await b.ReadQuestAsync(Timeout, ct); // the question

        await b.AnswerQuestAsync(7, ct); // an option that is not there
        await b.SendAsync(new ClickNpc { Vid = person.Vid }, ct); // a person
        await Task.Delay(500, ct);
        (await OnTheTickAsync(server, () => pb.CurrentQuest is not null)).Should().BeTrue("the question of the server stays open");

        await b.AnswerQuestAsync(0, ct); // the leader said yes by asking
        await Task.WhenAll(server.FollowWarpAsync("consent1", a, "Consent1", ct), server.FollowWarpAsync("consent2", b, "Consent2", ct));
        ((PlayerEntity)server.Player("Consent2")).CopyPlace.Should().NotBeNull("the party went in");
    }

    private const string PrizeFile = """
        {
          "id": "prize_cave", "map": "metin2_map_a1",
          "entry": { "npc": 101, "minLevel": 1, "maxLevel": 100, "minPlayers": 1, "maxPlayers": 8, "x": 800, "y": 800 },
          "exit": { "map": "metin2_map_a1", "x": 654, "y": 701 },
          "timeLimitSeconds": 600,
          "phases": [ { "at": { "x": 800, "y": 800 }, "spawn": [ { "monster": 101, "x": 800, "y": 800 } ], "until": { "killed": "all" } } ],
          "prize": { "perDay": 1, "experience": 1000, "yang": 5000, "items": [ { "item": 10 } ] }
        }
        """;

    [Fact]
    public async Task TheWin_GivesTheItemsAndTheYangOnceADay_AndTheSecondWinOnlyTheExperienceAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer
        {
            Dungeons = new Dictionary<string, string> { ["prize_cave.json"] = PrizeFile },
            GameSettings = o => (o.Dungeons.EntryEverySeconds, o.Dungeons.WonSeconds, o.Dungeons.ConsentSeconds, o.Portals.FightSeconds, o.Portals.WarpSeconds, o.Dungeons.PhaseActs) = (0, 2, 0, 0, 0, 1), // one blow is an act here
        };
        await server.InitializeAsync();
        var guard = server.SpawnGuard(101, TestServer.StartX + 300, TestServer.StartY);
        var (a, _) = await server.EnterGameAsync("premio1", "Premio1", ct);
        await using var _a = a;
        await TestServer.WaitUntilAsync(async () => await OnTheTickAsync(server, () => server.Player("Premio1").Map?.GetEntity(guard.Vid) is not null), "the guard", ct);
        var pa = (PlayerEntity)server.Player("Premio1");
        var yang = await OnTheTickAsync(server, () => pa.GetPoint(EPoint.GOLD));
        var things = await OnTheTickAsync(server, () => pa.Inventory.Items.Count);

        async Task WinAsync(int round)
        {
            await a.SendAsync(new ClickNpc { Vid = guard.Vid }, ct);
            await server.FollowWarpAsync("premio1", a, "Premio1", ct);
            pa = (PlayerEntity)server.Player("Premio1");
            var (_, run) = await server.RunOfAsync(pa);
            await TestServer.WaitUntilAsync(async () => await OnTheTickAsync(server, () => run is { Phase: 0, Alive: >= 1 }), $"the phase of round {round}", ct);
            await server.OnTheTickAsync(() =>
            {
                foreach (var m in run.AliveMonsters.ToList()) m.Damage(pa, EDamageType.NORMAL, 1_000_000);
            });
            await TestServer.WaitUntilAsync(async () => await OnTheTickAsync(server, () => run.Now == DungeonRun.Stage.Won), $"the win of round {round}", ct);
            await server.FollowWarpAsync("premio1", a, "Premio1", ct);
            pa = (PlayerEntity)server.Player("Premio1");
        }

        await WinAsync(1);
        await TestServer.WaitUntilAsync(async () => await OnTheTickAsync(server, () => pa.GetPoint(EPoint.GOLD) == yang + 5000), "the yang of the prize", ct);
        await TestServer.WaitUntilAsync(() => Task.FromResult(a.PacketLog.Select(e => e.Packet).OfType<ChatOutcoming>().Any(m => m.Message.Contains("5.000 yang", StringComparison.Ordinal))),
            "the line of the prize writes the yang with the separator of the language", ct);
        (await OnTheTickAsync(server, () => pa.Inventory.Items.Count)).Should().Be(things + 1, "the item of the prize");
        var quest = await OnTheTickAsync(server, () => pa.GetQuestInstance<Pallasite.Game.Quest.DungeonQuest>()!.State);
        (await OnTheTickAsync(server, () => (quest.Name, quest.GetFlag("n.prize_cave"), quest.GetFlag("seed")))).Should().Be(("free", 1, 0), "given, counted once, the draw gone");

        await WinAsync(2);
        await a.SyncAsync(ct);
        await a.SyncAsync(ct);
        (await OnTheTickAsync(server, () => pa.GetPoint(EPoint.GOLD))).Should().Be(yang + 5000, "the second win of the day gives no prize");
        await TestServer.WaitUntilAsync(() => Task.FromResult(a.PacketLog.Select(e => e.Packet).OfType<ChatOutcoming>().Any(m => m.Message.Contains("250", StringComparison.Ordinal))),
            "the line that says 250 experience was given: a quarter of 1000", ct);
        (await OnTheTickAsync(server, () => (quest.Name, quest.GetFlag("n.prize_cave")))).Should().Be(("free", 1), "and it is not counted");
    }
    [Fact]
    public async Task AWinWithAPrizeThatCannotBeGiven_AsksToMakeRoomOnce_NotEverySecondAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer
        {
            Dungeons = new Dictionary<string, string> { ["prize_cave.json"] = PrizeFile },
            GameSettings = o => (o.Dungeons.EntryEverySeconds, o.Dungeons.WonSeconds, o.Dungeons.ConsentSeconds, o.Portals.FightSeconds, o.Portals.WarpSeconds, o.Dungeons.PhaseActs) = (0, 30, 0, 0, 0, 1),
        };
        await server.InitializeAsync();
        var guard = server.SpawnGuard(101, TestServer.StartX + 300, TestServer.StartY);
        var (a, _) = await server.EnterGameAsync("sala1", "Sala1", ct);
        await using var _a = a;
        await TestServer.WaitUntilAsync(async () => await OnTheTickAsync(server, () => server.Player("Sala1").Map?.GetEntity(guard.Vid) is not null), "the guard", ct);
        await a.SendAsync(new ClickNpc { Vid = guard.Vid }, ct);
        await server.FollowWarpAsync("sala1", a, "Sala1", ct);
        var pa = (PlayerEntity)server.Player("Sala1");
        var (_, run) = await server.RunOfAsync(pa);
        await TestServer.WaitUntilAsync(async () => await OnTheTickAsync(server, () => run is { Phase: 0, Alive: >= 1 }), "the phase", ct);
        await server.OnTheTickAsync(() =>
        {
            // a prize of an earlier win waits, and the yang that would come with it does not fit: it is refused at every try
            var state = pa.GetQuestInstance<Pallasite.Game.Quest.DungeonQuest>()!.State;
            state.SetName("due.prize_cave");
            state.SetFlag("seed", 5);
            pa.Player.Gold = 1_999_999_999;
            foreach (var m in run.AliveMonsters.ToList()) m.Damage(pa, EDamageType.NORMAL, 1_000_000);
        });
        await TestServer.WaitUntilAsync(async () => await OnTheTickAsync(server, () => run.Now == DungeonRun.Stage.Won), "the win", ct);

        static bool MakeRoom(ChatOutcoming c) => c.Message.Contains("make room", StringComparison.Ordinal) || c.Message.Contains("faz espa\u00e7o", StringComparison.Ordinal);
        await a.WaitForAsync<ChatOutcoming>(MakeRoom, Timeout, ct);
        // the count is asked again every second while the prize waits: the text is not
        await FluentActions.Awaiting(() => a.WaitForAsync<ChatOutcoming>(MakeRoom, TimeSpan.FromSeconds(4), ct)).Should().ThrowAsync<Exception>("it was said once for this win");
    }

    [Fact]
    public async Task APartyOfTwo_ClearsTheRoom_EachGetsTheReward_AndBothAreOutAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var file = PrizeFile.Replace("\"y\": 800 } ], \"until\"", "\"y\": 800 }, { \"monster\": 101, \"x\": 810, \"y\": 810 } ], \"until\"");
        await using var server = new TestServer
        {
            Dungeons = new Dictionary<string, string> { ["prize_cave.json"] = file },
            GameSettings = o => (o.Dungeons.EntryEverySeconds, o.Dungeons.WonSeconds, o.Dungeons.ConsentSeconds, o.Portals.FightSeconds, o.Portals.WarpSeconds, o.Dungeons.PhaseActs) = (0, 5, 0, 0, 0, 1),
        };
        await server.InitializeAsync();
        var guard = server.SpawnGuard(101, TestServer.StartX + 300, TestServer.StartY);
        var (a, _) = await server.EnterGameAsync("par1", "Par1", ct);
        await using var _a = a;
        var (b, _) = await server.EnterGameAsync("par2", "Par2", ct);
        await using var _b = b;
        var (pa, pb) = ((PlayerEntity)server.Player("Par1"), (PlayerEntity)server.Player("Par2"));
        await a.SendAsync(new PartyInviteRequest { Vid = pb.Vid }, ct);
        await b.WaitForAsync<PartyInvite>(p => p.LeaderVid == pa.Vid, Timeout, ct);
        await b.SendAsync(new PartyInviteAnswer { LeaderVid = pa.Vid, Accept = 1 }, ct);
        await a.WaitForAsync<PartyLink>(p => p.Pid == pb.Player.Id, Timeout, ct);
        await TestServer.WaitUntilAsync(async () => await OnTheTickAsync(server, () => pa.Map?.GetEntity(guard.Vid) is not null), "the guard", ct);
        var yang = await OnTheTickAsync(server, () => (pa.GetPoint(EPoint.GOLD), pb.GetPoint(EPoint.GOLD)));
        var things = await OnTheTickAsync(server, () => (pa.Inventory.Items.Count, pb.Inventory.Items.Count));

        await a.SendAsync(new ClickNpc { Vid = guard.Vid }, ct);
        await Task.WhenAll(server.FollowWarpAsync("par1", a, "Par1", ct), server.FollowWarpAsync("par2", b, "Par2", ct));
        (pa, pb) = ((PlayerEntity)server.Player("Par1"), (PlayerEntity)server.Player("Par2"));
        var (_, run) = await server.RunOfAsync(pa);
        await TestServer.WaitUntilAsync(async () => await OnTheTickAsync(server, () => run is { Phase: 0, Alive: 2 }), "the room", ct);
        await server.OnTheTickAsync(() =>
        {
            var room = run.AliveMonsters.ToList();
            room[0].Damage(pa, EDamageType.NORMAL, 1_000_000);
            room[1].Damage(pb, EDamageType.NORMAL, 1_000_000);
        });

        await TestServer.WaitUntilAsync(async () => await OnTheTickAsync(server, () => pa.GetPoint(EPoint.GOLD) == yang.Item1 + 5000 && pb.GetPoint(EPoint.GOLD) == yang.Item2 + 5000), "both prizes", ct);
        (await OnTheTickAsync(server, () => (pa.Inventory.Items.Count, pb.Inventory.Items.Count))).Should().Be((things.Item1 + 1, things.Item2 + 1));
        await Task.WhenAll(server.FollowWarpAsync("par1", a, "Par1", ct), server.FollowWarpAsync("par2", b, "Par2", ct));
        var world = (Pallasite.Game.World.World)server.World;
        await TestServer.WaitUntilAsync(async () => await OnTheTickAsync(server, () => world.Copies.Count == 0 && world.PlaceCount == 0), "the copy gone", ct);
    }

    [Fact]
    public async Task AKill_WaitsForWhoStillHasTheDatabaseOpenAsync()
    {
        await using var server = new TestServer();
        await server.InitializeAsync();
        await using var late = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={server.DatabaseFile};Pooling=False");
        await late.OpenAsync(TestContext.Current.CancellationToken);
        await using (var read = late.CreateCommand())
        {
            read.CommandText = "SELECT count(*) FROM sqlite_master";
            await read.ExecuteScalarAsync(TestContext.Current.CancellationToken); // now it holds the write-ahead log
        }

        var kill = server.KillAndRestartAsync();
        await Task.Delay(1000, TestContext.Current.CancellationToken);
        await late.DisposeAsync();

        await kill;
    }

    /// <summary>
    /// Won with a purse too full for the yang: the win is counted and waits. The server is killed, and the guard gives it once; killed again
    /// after that, nothing is given twice
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)] // with what the killed server left in the cache
    public async Task APrizeCountedAndNotGiven_SurvivesAKilledServer_AndIsGivenOnceAsync(bool keepCache)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer
        {
            Dungeons = new Dictionary<string, string> { ["prize_cave.json"] = PrizeFile },
            GameSettings = o => (o.Dungeons.EntryEverySeconds, o.Dungeons.WonSeconds, o.Dungeons.ConsentSeconds, o.Portals.FightSeconds, o.Portals.WarpSeconds, o.Dungeons.PhaseActs) = (0, 30, 0, 0, 0, 1),
        };
        await server.InitializeAsync();
        var guard = server.SpawnGuard(101, TestServer.StartX + 300, TestServer.StartY);
        HeadlessClient? bot = null;
        PlayerEntity pa = null!;
        async Task LogInAsync()
        {
            (bot, _) = await server.EnterGameAsync("morto1", "Morto1", ct);
            pa = (PlayerEntity)server.Player("Morto1");
            await TestServer.WaitUntilAsync(async () => await OnTheTickAsync(server, () => pa.Map?.GetEntity(guard.Vid) is not null), "the guard", ct);
        }

        async Task KillAsync()
        {
            var old = bot!;
            await server.KillAndRestartAsync(keepCache);
            await old.DisposeAsync(); // after the kill: a bot that leaves first is a logout, not a crash
            guard = server.SpawnGuard(101, TestServer.StartX + 300, TestServer.StartY);
            await LogInAsync();
        }

        async Task<bool> RowSaysAsync(string flag)
        {
            var id = pa.Player.Id;
            using var scope = server.Services.CreateScope();
            return await scope.ServiceProvider.GetRequiredService<Pallasite.Game.Persistence.GameDbContext>().PlayerQuestFlags.AsNoTracking().AnyAsync(f => f.PlayerId == id && f.Name == flag, ct);
        }

        await LogInAsync();
        var yang = await OnTheTickAsync(server, () => pa.GetPoint(EPoint.GOLD));
        var things = await OnTheTickAsync(server, () => pa.Inventory.Items.Count);
        await bot!.SendAsync(new ClickNpc { Vid = guard.Vid }, ct);
        await server.FollowWarpAsync("morto1", bot, "Morto1", ct);
        pa = (PlayerEntity)server.Player("Morto1");
        var (_, run) = await server.RunOfAsync(pa);
        await TestServer.WaitUntilAsync(async () => await OnTheTickAsync(server, () => run is { Phase: 0, Alive: >= 1 }), "the phase", ct);
        await server.OnTheTickAsync(() =>
        {
            pa.Player.Gold = 1_999_999_999; // in memory only: the yang of the prize does not fit
            foreach (var m in run.AliveMonsters.ToList()) m.Damage(pa, EDamageType.NORMAL, 1_000_000);
        });
        await TestServer.WaitUntilAsync(() => RowSaysAsync("seed"), "the win counted and waiting", ct);

        await KillAsync();
        (await OnTheTickAsync(server, () => (pa.CopyPlace, pa.GetPoint(EPoint.GOLD), pa.Inventory.Items.Count))).Should().Be((null, 1_999_999_999u, things), "nothing given yet: the purse was saved as full");
        await server.OnTheTickAsync(() => pa.Player.Gold = yang); // he has spent it
        await bot!.SendAsync(new ClickNpc { Vid = guard.Vid }, ct);
        await TestServer.WaitUntilAsync(async () => await OnTheTickAsync(server, () => pa.GetPoint(EPoint.GOLD) == yang + 5000), "the prize at the guard", ct);
        await TestServer.WaitUntilAsync(async () => !await RowSaysAsync("seed"), "the giving saved", ct);

        await KillAsync();
        await bot!.SendAsync(new ClickNpc { Vid = guard.Vid }, ct);
        await server.FollowWarpAsync("morto1", bot, "Morto1", ct);
        await using var _bot = bot;
        pa = (PlayerEntity)server.Player("Morto1");
        var state = await OnTheTickAsync(server, () => pa.GetQuestInstance<Pallasite.Game.Quest.DungeonQuest>()!.State);
        (await OnTheTickAsync(server, () => (pa.CopyPlace is not null, pa.GetPoint(EPoint.GOLD), pa.Inventory.Items.Count, state.Name, state.GetFlag("n.prize_cave"))))
            .Should().Be((true, yang + 5000, things + 1, "free", 1), "in again, the prize once, the win counted once");
    }

    [Fact]
    public async Task APrizeThatWaits_RefusesTheEntry_IsGivenAtTheGuard_AndThenTheEntryIsOpenAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer
        {
            Dungeons = new Dictionary<string, string> { ["prize_cave.json"] = PrizeFile },
            GameSettings = o => (o.Dungeons.EntryEverySeconds, o.Dungeons.ConsentSeconds, o.Portals.FightSeconds, o.Portals.WarpSeconds) = (0, 0, 0, 0),
        };
        await server.InitializeAsync();
        var guard = server.SpawnGuard(101, TestServer.StartX + 300, TestServer.StartY);
        var (a, _) = await server.EnterGameAsync("espera1", "Espera1", ct);
        await using var _a = a;
        await TestServer.WaitUntilAsync(async () => await OnTheTickAsync(server, () => server.Player("Espera1").Map?.GetEntity(guard.Vid) is not null), "the guard", ct);
        var pa = (PlayerEntity)server.Player("Espera1");
        var yang = await OnTheTickAsync(server, () => pa.GetPoint(EPoint.GOLD));
        // the state a stop between the count and the prize leaves: "due", with its draw
        await server.OnTheTickAsync(() =>
        {
            var state = pa.GetQuestInstance<Pallasite.Game.Quest.DungeonQuest>()!.State;
            state.SetName("due.prize_cave");
            state.SetFlag("seed", 5);
        });

        await a.SendAsync(new ClickNpc { Vid = guard.Vid }, ct);
        await a.WaitForAsync<ChatOutcoming>(c => c.Message.Contains("prize", StringComparison.OrdinalIgnoreCase) || c.Message.Contains("pr\u00e9mio", StringComparison.OrdinalIgnoreCase), Timeout, ct);
        (await OnTheTickAsync(server, () => pa.CopyPlace)).Should().BeNull("a prize that waits closes the entry");

        // the guard tried to give it: the bag has room
        await TestServer.WaitUntilAsync(async () => await OnTheTickAsync(server, () => pa.GetPoint(EPoint.GOLD) == yang + 5000), "the prize given at the guard", ct);
        await a.WaitForAsync<ChatOutcoming>(c => c.Message.Contains("Recebeste", StringComparison.Ordinal) || c.Message.Contains("You received", StringComparison.Ordinal), Timeout, ct);
        (await OnTheTickAsync(server, () => pa.GetQuestInstance<Pallasite.Game.Quest.DungeonQuest>()!.State.Name)).Should().Be("free");

        await a.SendAsync(new ClickNpc { Vid = guard.Vid }, ct);
        await server.FollowWarpAsync("espera1", a, "Espera1", ct);
        (await OnTheTickAsync(server, () => ((PlayerEntity)server.Player("Espera1")).CopyPlace)).Should().NotBeNull("with nothing waiting he enters");
    }
    private static (bool In, string Id, int Floor) Told(Notice n)
    {
        var p = n.Payload.ToArray();
        return (p[0] == 1, System.Text.Encoding.ASCII.GetString(p, 1, Notice.DungeonIdSize).TrimEnd('\0'), p[34]);
    }

    [Fact]
    public async Task TheDungeonNotice_TellsIn_ANewFloor_AndOut_OnlyToAClientThatAskedAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer();
        await server.InitializeAsync();
        var guard = server.SpawnGuard(101, TestServer.StartX + 300, TestServer.StartY);
        var (a, _) = await server.EnterGameAsync("aviso1", "Aviso1", ct);
        await using var _a = a;
        await TestServer.WaitUntilAsync(async () => await OnTheTickAsync(server, () => server.Player("Aviso1").Map?.GetEntity(guard.Vid) is not null), "the guard", ct);

        async Task<(bool In, string Id, int Floor)> AskAsync()
        {
            var before = a.PacketLog.Count;
            await a.SendAsync(new Pallasite.API.Packets.Quest.QuestStepsAsk(), ct);
            await TestServer.WaitUntilAsync(() => Task.FromResult(a.PacketLog.Skip(before).Select(e => e.Packet).OfType<Notice>().Any(n => n.Kind == Notice.KindDungeonState)), "the dungeon notice after the ask", ct);
            return Told(a.PacketLog.Skip(before).Select(e => e.Packet).OfType<Notice>().First(n => n.Kind == Notice.KindDungeonState));
        }

        (await AskAsync()).Should().Be((false, "", 0), "out, told once after the ask");

        // a warp begins anew: the client asks again and is told where it is
        await a.SendAsync(new ClickNpc { Vid = guard.Vid }, ct);
        await server.FollowWarpAsync("aviso1", a, "Aviso1", ct);
        var pa = (PlayerEntity)server.Player("Aviso1");
        var (_, run) = await server.RunOfAsync(pa);
        (await AskAsync()).Should().Be((true, "test_cave", 1));

        // a new floor: told without an ask
        await TestServer.WaitUntilAsync(async () => await OnTheTickAsync(server, () => run is { Phase: 0, Alive: >= 3 }), "the first phase and a wave", ct);
        await server.OnTheTickAsync(() =>
        {
            foreach (var m in run.AliveMonsters.Take(3).ToList()) m.Damage(pa, EDamageType.NORMAL, 1_000_000);
        });
        Told(await a.WaitForAsync<Notice>(n => n.Kind == Notice.KindDungeonState && Told(n).Floor == 2, Timeout, ct)).Should().Be((true, "test_cave", 2));

        // the win sends him out; the client asks anew after the warp and is told it is out
        await server.OnTheTickAsync(() =>
        {
            foreach (var m in run.AliveMonsters.ToList()) m.Damage(pa, EDamageType.NORMAL, 1_000_000);
        });
        await TestServer.WaitUntilAsync(async () => await OnTheTickAsync(server, () => run.Now == DungeonRun.Stage.Won), "the win", ct);
        await server.FollowWarpAsync("aviso1", a, "Aviso1", ct);
        (await AskAsync()).Should().Be((false, "", 0));
    }

    [Fact]
    public async Task APrizeThatWaits_OfADungeonThatIsOff_IsStillPaidOnce_ThenTheStateIsFreedAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer
        {
            Dungeons = new Dictionary<string, string> { ["prize_cave.json"] = PrizeFile.Replace("\"id\": \"prize_cave\",", "\"id\": \"prize_cave\", \"enabled\": false,") },
        };
        await server.InitializeAsync();
        var (a, _) = await server.EnterGameAsync("apaga1", "Apaga1", ct);
        await using var _a = a;
        var pa = (PlayerEntity)server.Player("Apaga1");
        var manager = server.Services.GetRequiredService<DungeonManager>();
        manager.Count.Should().Be(0, "it is off: no way in");
        var yang = await OnTheTickAsync(server, () => pa.GetPoint(EPoint.GOLD));
        await server.OnTheTickAsync(() =>
        {
            var state = pa.GetQuestInstance<Pallasite.Game.Quest.DungeonQuest>()!.State;
            state.SetName("due.prize_cave");
            state.SetFlag("seed", 5);
            _ = manager.ClaimAsync(pa);
        });

        await TestServer.WaitUntilAsync(async () => await OnTheTickAsync(server, () => pa.GetPoint(EPoint.GOLD) == yang + 5000), "the prize of the dungeon that is off", ct);
        (await OnTheTickAsync(server, () => pa.GetQuestInstance<Pallasite.Game.Quest.DungeonQuest>()!.State.Name)).Should().Be("free");
        await server.OnTheTickAsync(() => _ = manager.ClaimAsync(pa));
        await a.SyncAsync(ct);
        (await OnTheTickAsync(server, () => pa.GetPoint(EPoint.GOLD))).Should().Be(yang + 5000, "paid once");
    }

    private const string StonesFile = """
        {
          "id": "stones_cave", "map": "metin2_map_a1",
          "entry": { "npc": 101, "minLevel": 1, "maxLevel": 100, "minPlayers": 1, "maxPlayers": 8, "x": 800, "y": 800 },
          "exit": { "map": "metin2_map_a1", "x": 654, "y": 701 },
          "timeLimitSeconds": 600,
          "phases": [ { "at": { "x": 800, "y": 800 }, "limitSeconds": 30, "until": { "killed": "true" },
            "trueOne": { "monster": 101, "sayFalse": { "pt": "Era falsa.", "en": "It was a false one." },
              "places": [ { "x": 804, "y": 800 }, { "x": 808, "y": 800 }, { "x": 812, "y": 800 }, { "x": 800, "y": 804 }, { "x": 800, "y": 808 }, { "x": 800, "y": 812 }, { "x": 808, "y": 808 } ] } } ]
        }
        """;

    /// <summary>Two bots and seven stones, one of them the true one: the first run is lost by the clock of the phase (30 s, for real), the second is won</summary>
    [Fact]
    public async Task TwoBots_SevenStones_OneRunIsLostByTheClock_AndTheNextIsWonAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer
        {
            Dungeons = new Dictionary<string, string> { ["stones_cave.json"] = StonesFile },
            GameSettings = o => (o.Dungeons.EntryEverySeconds, o.Dungeons.WonSeconds, o.Dungeons.ConsentSeconds, o.Portals.FightSeconds, o.Portals.WarpSeconds) = (0, 2, 0, 0, 0),
        };
        await server.InitializeAsync();
        var guard = server.SpawnGuard(101, TestServer.StartX + 300, TestServer.StartY);
        var (a, _) = await server.EnterGameAsync("pedra1", "Pedra1", ct);
        await using var _a = a;
        var (b, _) = await server.EnterGameAsync("pedra2", "Pedra2", ct);
        await using var _b = b;
        await TestServer.WaitUntilAsync(async () => await OnTheTickAsync(server, () => server.Player("Pedra1").Map?.GetEntity(guard.Vid) is not null), "the guard", ct);
        var (pa, pb) = ((PlayerEntity)server.Player("Pedra1"), (PlayerEntity)server.Player("Pedra2"));
        await a.SendAsync(new PartyInviteRequest { Vid = pb.Vid }, ct);
        await b.WaitForAsync<PartyInvite>(p => p.LeaderVid == pa.Vid, Timeout, ct);
        await b.SendAsync(new PartyInviteAnswer { LeaderVid = pa.Vid, Accept = 1 }, ct);
        await a.WaitForAsync<PartyLink>(p => p.Pid == pb.Player.Id, Timeout, ct);

        async Task<DungeonRun> EnterAsync()
        {
            await a.SendAsync(new ClickNpc { Vid = guard.Vid }, ct);
            await Task.WhenAll(server.FollowWarpAsync("pedra1", a, "Pedra1", ct), server.FollowWarpAsync("pedra2", b, "Pedra2", ct));
            var (copy, run) = await server.RunOfAsync(server.Player("Pedra1"));
            await TestServer.WaitUntilAsync(async () => await OnTheTickAsync(server, () => run is { Phase: 0, Alive: 7 }), "the seven stones", ct);
            return run;
        }

        async Task BothOutAsync()
        {
            await Task.WhenAll(server.FollowWarpAsync("pedra1", a, "Pedra1", ct), server.FollowWarpAsync("pedra2", b, "Pedra2", ct));
            foreach (var name in new[] { "Pedra1", "Pedra2" })
            {
                var p = (PlayerEntity)server.Player(name);
                p.CopyPlace.Should().BeNull(name);
                await server.OnTheTickAsync(() => p.SpawnedOn.Should().BeSameAs(server.World.GetMapByName(TestServer.MapName), name));
            }
        }

        // the first run: nobody breaks the true one, and the clock ends it
        var lost = await EnterAsync();
        var stones = await OnTheTickAsync(server, () => lost.AliveMonsters.Select(m => m.Vid).ToHashSet());
        await a.WaitForAsync<ChatOutcoming>(c => c.Message.Contains("dungeon is lost", StringComparison.Ordinal) || c.Message.Contains("foi perdida", StringComparison.Ordinal), TimeSpan.FromSeconds(60), ct);
        lost.Now.Should().NotBe(DungeonRun.Stage.Won);

        // what the bot was sent of each stone: the true one differs from the others in its number and its place, and in no other thing
        var seen = a.PacketLog.Select(e => e.Packet).OfType<SpawnCharacter>().Where(s => stones.Contains(s.Vid))
            .Select(s => (s.CharacterType, s.Class, s.MoveSpeed, s.AttackSpeed, s.State, s.Affects)).ToList();
        seen.Should().HaveCount(7);
        seen.Distinct().Should().ContainSingle();
        await BothOutAsync();

        // the second run: a false one says so, the true one wins
        var won = await EnterAsync();
        await server.OnTheTickAsync(() => won.AliveMonsters.First(m => m != won.TrueOne).Damage((PlayerEntity)server.Player("Pedra1"), EDamageType.NORMAL, 1_000_000));
        await b.WaitForAsync<ChatOutcoming>(c => c.Message is "It was a false one." or "Era falsa.", Timeout, ct);
        await server.OnTheTickAsync(() => won.TrueOne!.Damage((PlayerEntity)server.Player("Pedra1"), EDamageType.NORMAL, 1_000_000));
        await TestServer.WaitUntilAsync(async () => await OnTheTickAsync(server, () => won.Now == DungeonRun.Stage.Won), "the win", ct);
        won.Alive.Should().Be(0, "the others go");
        await BothOutAsync();
    }

    // the stone at 660;701, 600 units from where a new character starts
    private const string SharedFile = """
        {
          "id": "stone_tower", "map": "metin2_map_a1",
          "entry": { "npc": 101, "minLevel": 1, "maxLevel": 100, "minPlayers": 1, "maxPlayers": 8, "x": 800, "y": 800 },
          "exit": { "map": "metin2_map_a1", "x": 654, "y": 701 },
          "timeLimitSeconds": 600,
          "sharedFloor": { "stone": 101, "x": 660, "y": 701, "afterSeconds": 1 },
          "phases": [ { "at": { "x": 815, "y": 815 }, "spawn": [ { "monster": 101, "x": 825, "y": 815 } ], "until": { "killed": "all" } } ]
        }
        """;

    /// <summary>A party and a stranger on the shared floor: the stone stands by itself, one of the party breaks it, and only the party goes up</summary>
    [Fact]
    public async Task TheSharedFloor_TheStoneFalls_AndOnlyTheBreakersPartyGoesUpAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer
        {
            Dungeons = new Dictionary<string, string> { ["stone_tower.json"] = SharedFile },
            GameSettings = o => o.Portals.WarpSeconds = 0,
        };
        await server.InitializeAsync();
        var (a, _) = await server.EnterGameAsync("torre1", "Torre1", ct);
        await using var _a = a;
        var (b, _) = await server.EnterGameAsync("torre2", "Torre2", ct);
        await using var _b = b;
        var (c, _) = await server.EnterGameAsync("torre3", "Torre3", ct);
        await using var _c = c;
        var (pa, pb) = ((PlayerEntity)server.Player("Torre1"), (PlayerEntity)server.Player("Torre2"));
        await a.SendAsync(new PartyInviteRequest { Vid = pb.Vid }, ct);
        await b.WaitForAsync<PartyInvite>(p => p.LeaderVid == pa.Vid, Timeout, ct);
        await b.SendAsync(new PartyInviteAnswer { LeaderVid = pa.Vid, Accept = 1 }, ct);
        await a.WaitForAsync<PartyLink>(p => p.Pid == pb.Player.Id, Timeout, ct);
        var floor = (Map)server.World.GetMapByName(TestServer.MapName)!;
        MonsterEntity? stone = null;
        await TestServer.WaitUntilAsync(async () => await OnTheTickAsync(server, () =>
            (stone = floor.Entities.OfType<MonsterEntity>().FirstOrDefault(m => m.Proto.Id == 101 && !m.Dead)) is not null), "the stone", ct);

        await server.OnTheTickAsync(() => stone!.Damage((PlayerEntity)server.Player("Torre2"), EDamageType.NORMAL, 1_000_000));

        await Task.WhenAll(server.FollowWarpAsync("torre1", a, "Torre1", ct), server.FollowWarpAsync("torre2", b, "Torre2", ct));
        var (copy, run) = await server.RunOfAsync(server.Player("Torre1"));
        await server.OnTheTickAsync(() =>
        {
            copy.IsCopy.Should().BeTrue();
            ((PlayerEntity)server.Player("Torre2")).SpawnedOn.Should().BeSameAs(copy);
            ((PlayerEntity)server.Player("Torre3")).SpawnedOn.Should().BeSameAs(floor, "the others wait for the next stone");
        });
        await TestServer.WaitUntilAsync(async () => await OnTheTickAsync(server, () => run is { Phase: 0, Alive: 1 }), "the floor above", ct);
    }

    /// <summary>The whole floor: three with no party, one below the level. One breaks the stone; who may goes up, the other stays</summary>
    [Fact]
    public async Task TheSharedFloor_OfEverybody_TakesUpStrangers_AndLeavesWhoMayNotAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var whole = SharedFile.Replace("\"afterSeconds\"", "\"goes\": \"floor\", \"most\": 32, \"afterSeconds\"").Replace("\"minLevel\": 1,", "\"minLevel\": 5,");
        await using var server = new TestServer
        {
            Dungeons = new Dictionary<string, string> { ["stone_tower.json"] = whole },
            GameSettings = o => o.Portals.WarpSeconds = 0,
        };
        await server.InitializeAsync();
        var (a, _) = await server.EnterGameAsync("andar1", "Andar1", ct);
        await using var _a = a;
        var (b, _) = await server.EnterGameAsync("andar2", "Andar2", ct);
        await using var _b = b;
        var (c, _) = await server.EnterGameAsync("andar3", "Andar3", ct);
        await using var _c = c;
        PlayerEntity P(int i) => (PlayerEntity)server.Player($"Andar{i}");
        await server.OnTheTickAsync(() =>
        {
            P(1).SetPoint(EPoint.LEVEL, 10);
            P(2).SetPoint(EPoint.LEVEL, 10);
        });
        var floor = (Map)server.World.GetMapByName(TestServer.MapName)!;
        MonsterEntity? stone = null;
        await TestServer.WaitUntilAsync(async () => await OnTheTickAsync(server, () =>
            (stone = floor.Entities.OfType<MonsterEntity>().FirstOrDefault(m => m.Proto.Id == 101 && !m.Dead)) is not null), "the stone", ct);

        await server.OnTheTickAsync(() =>
        {
            P(2).Die(); // the dead of the floor go up too, and stand up inside
            stone!.Damage(P(1), EDamageType.NORMAL, 1_000_000);
        });

        await Task.WhenAll(server.FollowWarpAsync("andar1", a, "Andar1", ct), server.FollowWarpAsync("andar2", b, "Andar2", ct));
        await server.OnTheTickAsync(() => (P(2).Dead, P(2).GetPoint(EPoint.HP) < P(2).GetPoint(EPoint.MAX_HP)).Should().Be((false, true)));
        await server.OnTheTickAsync(() =>
        {
            P(1).SpawnedOn.Should().BeSameAs(P(2).SpawnedOn);
            ((Map)P(1).SpawnedOn!).IsCopy.Should().BeTrue();
            P(3).SpawnedOn.Should().BeSameAs(floor, "below the level of the dungeon");
        });
    }

    /// <summary>A rider goes in by the guard, out by the close of the copy, in the saddle; a dungeon that refuses horses puts him on foot</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARider_InADungeon_KeepsHisHorse_UnlessTheFileRefusesItAsync(bool noHorses)
    {
        var ct = TestContext.Current.CancellationToken;
        var file = SharedFile.Replace("\"sharedFloor\"", $"\"noHorses\": {(noHorses ? "true" : "false")}, \"sharedFloor\"", StringComparison.Ordinal);
        await using var server = new TestServer
        {
            Dungeons = new Dictionary<string, string> { ["stone_tower.json"] = file },
            GameSettings = o => (o.Portals.WarpSeconds, o.Horse.ToggleSeconds, o.Horse.StepGraceMs) = (0, 1, 0),
        };
        await server.InitializeAsync();
        var (a, _) = await server.EnterGameAsync("cavalo1", "Cavalo1", ct);
        await using var _a = a;
        PlayerEntity P() => (PlayerEntity)server.Player("Cavalo1");
        var floor = (Map)server.World.GetMapByName(TestServer.MapName)!;
        MonsterEntity? stone = null;
        await TestServer.WaitUntilAsync(async () => await OnTheTickAsync(server, () =>
            (stone = floor.Entities.OfType<MonsterEntity>().FirstOrDefault(m => m.Proto.Id == 101 && !m.Dead)) is not null), "the stone", ct);
        await server.OnTheTickAsync(() =>
        {
            P().GiveHorse(5);
            P().GetOnHorse(anywhere: true).Should().BeNull("setup");
            stone!.Damage(P(), EDamageType.NORMAL, 1_000_000);
        });

        await server.FollowWarpAsync("cavalo1", a, "Cavalo1", ct);
        var copy = await OnTheTickAsync(server, () => (Map)P().SpawnedOn!);
        copy.IsCopy.Should().BeTrue();
        await TestServer.WaitUntilAsync(async () => await OnTheTickAsync(server, () => noHorses || P().MountVnum != 0), "in the saddle", ct);
        if (noHorses)
        {
            (await OnTheTickAsync(server, () => (P().MountVnum, P().GetOnHorse(anywhere: true)))).Should().Be((0u, Pallasite.Game.Texts.Horse.NotHere));
            return;
        }

        // off the horse and a horse called inside, then the copy closes over him: he is out, the called horse is nowhere
        await Task.Delay(1100, ct);
        await server.OnTheTickAsync(() =>
        {
            P().GetOffHorse();
            P().Mana = 10_000;
            P().RollInclusive = (_, _) => 1;
            P().CallHorse(out _).Should().BeNull();
        });
        await TestServer.WaitUntilAsync(async () => await OnTheTickAsync(server, () => P().CalledHorse is { } h && h.Map == copy), "the called horse", ct);
        await Task.Delay(1100, ct);
        HorseEntity? called = null;
        await server.OnTheTickAsync(() =>
        {
            called = P().CalledHorse;
            called.Should().NotBeNull("it stays with him in the copy");
            P().GetOnHorse(anywhere: true).Should().BeNull("he mounts inside");
            copy.Closing = true;
        });

        await server.FollowWarpAsync("cavalo1", a, "Cavalo1", ct);
        await TestServer.WaitUntilAsync(async () => await OnTheTickAsync(server, () => P().MountVnum != 0), "in the saddle outside", ct);
        await server.OnTheTickAsync(() => P().SpawnedOn.Should().BeSameAs(floor));
        (await OnTheTickAsync(server, () => (P().CalledHorse, floor.Entities.OfType<HorseEntity>().Count()))).Should().Be(((HorseEntity?)null, 0));
    }

    private const string ComeBackFile = """
        {
          "id": "back_cave", "map": "metin2_map_a1",
          "entry": { "npc": 101, "minLevel": 1, "maxLevel": 100, "minPlayers": 1, "maxPlayers": 8, "x": 800, "y": 800 },
          "exit": { "map": "metin2_map_a1", "x": 654, "y": 701 },
          "timeLimitSeconds": 600,
          "phases": [ { "at": { "x": 800, "y": 800 }, "spawn": [ { "monster": 101, "x": 815, "y": 815, "count": 2, "backAfterSeconds": 2 } ], "until": { "kills": [4, 4] }, "limitSeconds": 600 } ]
        }
        """;

    /// <summary>The line of two falls, comes back by itself, falls again: the fourth kill wins and nothing more comes</summary>
    [Fact]
    public async Task ALineThatFallsComesBack_AndTheBotSeesItAgainAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer
        {
            Dungeons = new Dictionary<string, string> { ["back_cave.json"] = ComeBackFile },
            GameSettings = o => (o.Dungeons.EntryEverySeconds, o.Dungeons.WonSeconds, o.Dungeons.ConsentSeconds, o.Portals.FightSeconds, o.Portals.WarpSeconds) = (0, 30, 0, 0, 0),
        };
        await server.InitializeAsync();
        var guard = server.SpawnGuard(101, TestServer.StartX + 300, TestServer.StartY);
        var (a, _) = await server.EnterGameAsync("volta1", "Volta1", ct);
        await using var _a = a;
        await TestServer.WaitUntilAsync(async () => await OnTheTickAsync(server, () => server.Player("Volta1").Map?.GetEntity(guard.Vid) is not null), "the guard", ct);
        await a.SendAsync(new ClickNpc { Vid = guard.Vid }, ct);
        await server.FollowWarpAsync("volta1", a, "Volta1", ct);
        var pa = (PlayerEntity)server.Player("Volta1");
        var (_, run) = await server.RunOfAsync(pa);

        async Task<List<uint>> KillTheTwoAsync()
        {
            await TestServer.WaitUntilAsync(async () => await OnTheTickAsync(server, () => run is { Phase: 0, Alive: 2 }), "the line of two", ct);
            var vids = await OnTheTickAsync(server, () => run.AliveMonsters.Select(m => m.Vid).ToList());
            foreach (var vid in vids) await a.WaitForAsync<SpawnCharacter>(s => s.Vid == vid, Timeout, ct);
            await server.OnTheTickAsync(() =>
            {
                foreach (var m in run.AliveMonsters.ToList()) m.Damage(pa, EDamageType.NORMAL, 1_000_000);
            });
            return vids;
        }

        var first = await KillTheTwoAsync();
        var second = await KillTheTwoAsync();
        second.Should().NotIntersectWith(first);
        await TestServer.WaitUntilAsync(async () => await OnTheTickAsync(server, () => run.Now == DungeonRun.Stage.Won), "the win", ct);
        await Task.Delay(TimeSpan.FromSeconds(4), ct);
        (await OnTheTickAsync(server, () => run.Alive)).Should().Be(0);
    }

    private const uint Seal = 20_999, Key = TestServer.UselessItem;

    private static readonly string KeyFile = $$"""
        {
          "id": "seal_cave", "map": "metin2_map_a1",
          "entry": { "npc": 101, "minLevel": 1, "maxLevel": 100, "minPlayers": 1, "maxPlayers": 8, "x": 800, "y": 800 },
          "exit": { "map": "metin2_map_a1", "x": 654, "y": 701 },
          "timeLimitSeconds": 600,
          "phases": [ { "at": { "x": 800, "y": 800 }, "limitSeconds": 600,
                        "spawn": [ { "monster": 101, "x": 815, "y": 815, "count": 3, "backAfterSeconds": 2 } ],
                        "objects": [ { "npc": {{Seal}}, "x": 803, "y": 800 }, { "npc": {{Seal}}, "x": 806, "y": 800 } ],
                        "keys": [ { "item": {{Key}}, "from": [101], "everyKills": [1, 1] } ],
                        "until": { "used": { "item": {{Key}}, "on": {{Seal}} } } } ]
        }
        """;

    /// <summary>A key falls, is picked up and dragged onto a seal; with the next one in the bag he leaves by the guard, and a relog brings none back</summary>
    private static readonly string SmithFile = $$"""
        {
          "id": "smith_cave", "map": "metin2_map_a1",
          "entry": { "npc": 101, "minLevel": 1, "maxLevel": 100, "minPlayers": 1, "maxPlayers": 8, "x": 800, "y": 800 },
          "exit": { "map": "metin2_map_a1", "x": 654, "y": 701 },
          "timeLimitSeconds": 600,
          "phases": [ { "at": { "x": 800, "y": 800 }, "restSeconds": 600, "goOn": { "x": 803, "y": 800 },
                        "smiths": { "drawnFrom": [ { "npc": {{Seal}}, "takes": "weapon" } ], "chancePlus": 100, "yang": false } },
                      { "at": { "x": 815, "y": 815 }, "spawn": [ { "monster": 101, "x": 825, "y": 815 } ], "until": { "killed": "all" } } ]
        }
        """;

    /// <summary>A sword is raised by the smith of a rest floor through the ordinary window; after a relog he has no second try</summary>
    [Fact]
    public async Task TheSmithOfARestFloor_RaisesAPieceOnce_AlsoAfterARelogAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer
        {
            Dungeons = new Dictionary<string, string> { ["smith_cave.json"] = SmithFile },
            Npcs = [Seal],
            GameSettings = o => (o.Dungeons.EntryEverySeconds, o.Dungeons.ConsentSeconds, o.Portals.WarpSeconds) = (0, 0, 0),
        };
        await server.InitializeAsync();
        var guard = server.SpawnGuard(101, TestServer.StartX + 300, TestServer.StartY);
        var (a, _) = await server.EnterGameAsync("malho1", "Malho1", ct);
        await TestServer.WaitUntilAsync(async () => await OnTheTickAsync(server, () => server.Player("Malho1").Map?.GetEntity(guard.Vid) is not null), "the guard", ct);
        await a.SendAsync(new ClickNpc { Vid = guard.Vid }, ct);
        await server.FollowWarpAsync("malho1", a, "Malho1", ct);
        var player = (PlayerEntity)server.Player("Malho1");
        var (_, run) = await server.RunOfAsync(player);
        await TestServer.WaitUntilAsync(async () => await OnTheTickAsync(server, () => run.GoOnNpc is not null), "the smith", ct);
        var smith = await OnTheTickAsync(server, () => run.GoOnNpc!);
        var sword = await server.GiveItemAsync(player, TestServer.RefineSword);
        await server.GiveItemAsync(player, TestServer.RefineMaterial, s => s.Count = 5);
        var plain = sword.ItemId;

        await a.SendAsync(new ItemGive { TargetVid = smith.Vid, Window = sword.Window, Position = (ushort)sword.Position, Count = 1 }, ct);
        var offer = await a.WaitForAsync<RefineInformation>(null, Timeout, ct);
        await a.SendAsync(new RefineRequest { Position = offer.Position, Type = offer.Type }, ct);
        await TestServer.WaitUntilAsync(async () => await OnTheTickAsync(server, () => sword.ItemId == offer.ResultVnum && !player.IsHeld(sword)), "the raise", ct);
        offer.ResultVnum.Should().NotBe(plain);
        var cell = (ushort)sword.Position;

        var accountId = player.Player.AccountId;
        await a.DisposeAsync();
        await TestServer.WaitUntilAsync(async () =>
        {
            var session = await server.Services.GetRequiredService<ICacheManager>().Shared.ExistsAsync($"account:token:{accountId}");
            return server.World.GetPlayer("Malho1") is null && session == 0;
        }, "he left and was saved", ct);
        var (b, _) = await server.EnterGameAsync("malho1", "Malho1", ct);
        await using var _b = b;
        await TestServer.WaitUntilAsync(async () => await OnTheTickAsync(server, () => server.Player("Malho1").Map?.GetEntity(smith.Vid) is not null), "back beside the smith", ct);

        await b.SendAsync(new ItemGive { TargetVid = smith.Vid, Window = WindowType.INVENTORY, Position = cell, Count = 1 }, ct);

        await b.WaitForAsync<ChatOutcoming>(m => m.Message.Contains("ferreiro", StringComparison.Ordinal) || m.Message.Contains("smith", StringComparison.Ordinal), Timeout, ct);
        b.TryTake<RefineInformation>(_ => true, out _).Should().BeFalse("one try for each in the run");
    }

    private static readonly string RestFile = $$"""
        {
          "id": "rest_cave", "map": "metin2_map_a1", "riseOnTheSpot": true,
          "entry": { "npc": 101, "minLevel": 1, "maxLevel": 100, "minPlayers": 1, "maxPlayers": 8, "x": 800, "y": 800 },
          "exit": { "map": "metin2_map_a1", "x": 654, "y": 701 },
          "timeLimitSeconds": 600,
          "phases": [ { "at": { "x": 800, "y": 800 }, "restSeconds": 600, "goOn": { "npc": {{Seal}}, "x": 803, "y": 800, "minLevel": 1 } },
                      { "at": { "x": 815, "y": 815 }, "spawn": [ { "monster": 101, "x": 825, "y": 815 } ], "until": { "killed": "all" } } ]
        }
        """;

    /// <summary>A click on the NPC of a rest floor, a yes, and the next floor; a death there and "restart here" stands up on the spot</summary>
    [Fact]
    public async Task ARestFloor_GoesOnAtAYes_AndTheFallenRiseWhereTheyFellAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer
        {
            Dungeons = new Dictionary<string, string> { ["rest_cave.json"] = RestFile },
            Npcs = [Seal],
            GameSettings = o => (o.Dungeons.EntryEverySeconds, o.Dungeons.ConsentSeconds, o.Portals.WarpSeconds, o.Restart.HereSeconds) = (0, 0, 0, 0),
        };
        await server.InitializeAsync();
        var guard = server.SpawnGuard(101, TestServer.StartX + 300, TestServer.StartY);
        var (a, _) = await server.EnterGameAsync("piso1", "Piso1", ct);
        await using var _a = a;
        await TestServer.WaitUntilAsync(async () => await OnTheTickAsync(server, () => server.Player("Piso1").Map?.GetEntity(guard.Vid) is not null), "the guard", ct);
        await a.SendAsync(new ClickNpc { Vid = guard.Vid }, ct);
        await server.FollowWarpAsync("piso1", a, "Piso1", ct);
        var player = (PlayerEntity)server.Player("Piso1");
        var (copy, run) = await server.RunOfAsync(player);

        await TestServer.WaitUntilAsync(async () => await OnTheTickAsync(server, () => run.GoOnNpc is { } npc && copy.GetEntity(npc.Vid) is not null), "the NPC of the rest", ct);
        var keeper = await OnTheTickAsync(server, () => run.GoOnNpc!);
        await server.OnTheTickAsync(() => player.Move(keeper.PositionX, keeper.PositionY));
        await a.SendAsync(new ClickNpc { Vid = keeper.Vid }, ct);
        await a.WaitForAsync<QuestScript>(q => q.Source.Contains("andar", StringComparison.Ordinal) || q.Source.Contains("floor", StringComparison.Ordinal), Timeout, ct);
        await a.SendAsync(new QuestAnswer { Answer = 0 }, ct);
        await TestServer.WaitUntilAsync(async () => await OnTheTickAsync(server, () => run is { Phase: 1, Alive: 1 }), "the next floor", ct);

        var (x, y) = await OnTheTickAsync(server, () =>
        {
            var at = (player.PositionX + 300, player.PositionY + 200);
            player.Move(at.Item1, at.Item2);
            player.Die();
            return at;
        });
        await a.ChatAsync("/restart_here", ct);
        await TestServer.WaitUntilAsync(async () => await OnTheTickAsync(server, () => !player.Dead), "up again", ct);
        (await OnTheTickAsync(server, () => (player.PositionX, player.PositionY))).Should().Be((x, y));
    }

    [Theory]
    [InlineData("guard")]
    [InlineData("staff")]
    [InlineData("town")]
    public async Task AKeyClosesASeal_AndWhoLeavesWithOneHasNoneAfterARelogAsync(string way)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer
        {
            Dungeons = new Dictionary<string, string> { ["seal_cave.json"] = KeyFile },
            Npcs = [Seal],
            GameSettings = o => (o.Dungeons.EntryEverySeconds, o.Dungeons.WonSeconds, o.Dungeons.ConsentSeconds, o.Portals.FightSeconds, o.Portals.WarpSeconds, o.Restart.TownSeconds) = (0, 30, 0, 0, 0, 0),
        };
        await server.InitializeAsync();
        var guard = server.SpawnGuard(101, TestServer.StartX + 300, TestServer.StartY);
        var (a, _) = await server.EnterGameAsync("selo1", "Selo1", ct);
        await TestServer.WaitUntilAsync(async () => await OnTheTickAsync(server, () => server.Player("Selo1").Map?.GetEntity(guard.Vid) is not null), "the guard", ct);
        await a.SendAsync(new ClickNpc { Vid = guard.Vid }, ct);
        await server.FollowWarpAsync("selo1", a, "Selo1", ct);
        var pa = (PlayerEntity)server.Player("Selo1");
        var (copy, run) = await server.RunOfAsync(pa);

        var seen = new HashSet<uint>();

        async Task<ItemInstance> GetAKeyAsync()
        {
            await TestServer.WaitUntilAsync(async () => await OnTheTickAsync(server, () => run is { Phase: 0, Alive: >= 1 }), "a monster", ct);
            await server.OnTheTickAsync(() => run.AliveMonsters.First().Damage(pa, EDamageType.NORMAL, 1_000_000));
            var down = await a.WaitForAsync<GroundItemAdd>(g => g.ItemId == Key && !seen.Contains(g.Vid), Timeout, ct); // one in sight is shown again after a move
            await server.OnTheTickAsync(() => pa.Move(down.PositionX, down.PositionY));
            await a.SendAsync(new ItemPickup { Vid = down.Vid }, ct);
            await a.WaitForAsync<SetItem>(i => i.ItemId == Key, Timeout, ct);
            seen.Add(down.Vid);
            return await OnTheTickAsync(server, () => pa.Inventory.Items.Single(i => i.IsKey));
        }

        var key = await GetAKeyAsync();
        var seal = await OnTheTickAsync(server, () => copy.Entities.OfType<MonsterEntity>().First(m => m.Proto.Id == Seal));
        await server.OnTheTickAsync(() => pa.Move(seal.PositionX, seal.PositionY));
        await a.SendAsync(new ItemGive { TargetVid = seal.Vid, Window = key.Window, Position = (ushort)key.Position, Count = 1 }, ct);
        await a.WaitForAsync<RemoveCharacter>(r => r.Vid == seal.Vid, Timeout, ct);
        (await OnTheTickAsync(server, () => pa.Inventory.Items.Any(i => i.IsKey))).Should().BeFalse();

        await GetAKeyAsync();
        // every way out that warps: the key falls inside and is not with him outside
        if (way == "guard") await server.OnTheTickAsync(() => pa.LeaveByWill(0));
        else if (way == "staff") await server.OnTheTickAsync(() => pa.Summon(TestServer.StartX, TestServer.StartY)); // what /tphere does
        else
        {
            await server.OnTheTickAsync(() => pa.Die());
            await a.ChatAsync("/restart_town", ct);
        }
        await server.FollowWarpAsync("selo1", a, "Selo1", ct);
        (await OnTheTickAsync(server, () => server.Player("Selo1").Inventory.Items.Any(i => i.ItemId == Key))).Should().BeFalse();
        (await OnTheTickAsync(server, () => run.KeysDown.Count(g => !g.Gone && g.Item.ItemId == Key))).Should().Be(1, "it fell where he stood");

        var accountId = pa.Player.AccountId;
        await a.DisposeAsync();
        await TestServer.WaitUntilAsync(async () =>
        {
            var session = await server.Services.GetRequiredService<ICacheManager>().Shared.ExistsAsync($"account:token:{accountId}");
            return server.World.GetPlayer("Selo1") is null && session == 0;
        }, "he left and was saved", ct);

        var (b, _) = await server.EnterGameAsync("selo1", "Selo1", ct);
        await using var _b = b;
        (await OnTheTickAsync(server, () => server.Player("Selo1").Inventory.Items.Any(i => i.ItemId == Key))).Should().BeFalse("a key is never a row");
    }

    /// <summary>A member dies with a key in the bag. He rises and uses it; or he lies there and the others close the seals with new ones</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheKeyOfAFallenMember_IsUsedAfterTheRestart_AndTheFloorCanBeFinishedWithoutItAsync(bool rises)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer
        {
            Dungeons = new Dictionary<string, string> { ["seal_cave.json"] = KeyFile },
            Npcs = [Seal],
            GameSettings = o => (o.Dungeons.EntryEverySeconds, o.Dungeons.ConsentSeconds, o.Portals.WarpSeconds, o.Restart.HereSeconds) = (0, 0, 0, 0),
        };
        await server.InitializeAsync();
        var (a, b, pa, pb) = await EnterInAPartyAsync(server, "chave1", "chave2", ct);
        await using var _a = a;
        await using var _b = b;
        var (copy, run) = await server.RunOfAsync(pa);
        var seen = new HashSet<uint>();

        async Task<ItemInstance> GetAKeyAsync(HeadlessClient bot, PlayerEntity player)
        {
            await TestServer.WaitUntilAsync(async () => await OnTheTickAsync(server, () => run is { Phase: 0, Alive: >= 1 }), "a monster", ct);
            await server.OnTheTickAsync(() => run.AliveMonsters.First().Damage(pa, EDamageType.NORMAL, 1_000_000));
            var down = await bot.WaitForAsync<GroundItemAdd>(g => g.ItemId == Key && !seen.Contains(g.Vid), Timeout, ct);
            seen.Add(down.Vid);
            await server.OnTheTickAsync(() => player.Move(down.PositionX, down.PositionY));
            await bot.SendAsync(new ItemPickup { Vid = down.Vid }, ct);
            await TestServer.WaitUntilAsync(async () => await OnTheTickAsync(server, () => player.Inventory.Items.Any(i => i.IsKey)), "the key in the bag", ct);
            return await OnTheTickAsync(server, () => player.Inventory.Items.Single(i => i.IsKey));
        }

        async Task CloseASealAsync(HeadlessClient bot, PlayerEntity player, ItemInstance key)
        {
            var seal = await OnTheTickAsync(server, () => copy.Entities.OfType<MonsterEntity>().First(m => m.Proto.Id == Seal && !m.Dead));
            await server.OnTheTickAsync(() => player.Move(seal.PositionX, seal.PositionY));
            await bot.SendAsync(new ItemGive { TargetVid = seal.Vid, Window = key.Window, Position = (ushort)key.Position, Count = 1 }, ct);
            await bot.WaitForAsync<RemoveCharacter>(r => r.Vid == seal.Vid, Timeout, ct);
        }

        var held = await GetAKeyAsync(b, pb);
        await server.OnTheTickAsync(() => pb.Die());
        await CloseASealAsync(a, pa, await GetAKeyAsync(a, pa));
        (await OnTheTickAsync(server, () => (pb.Dead, pb.Inventory.Items.Count(i => i.IsKey), run.Now))).Should().Be((true, 1, DungeonRun.Stage.Fighting));

        if (rises)
        {
            await b.ChatAsync("/restart_here", ct);
            await TestServer.WaitUntilAsync(async () => await OnTheTickAsync(server, () => !pb.Dead), "up again", ct);
            await CloseASealAsync(b, pb, held);
        }
        else await CloseASealAsync(a, pa, await GetAKeyAsync(a, pa));

        await TestServer.WaitUntilAsync(async () => await OnTheTickAsync(server, () => run.Now == DungeonRun.Stage.Won), "the win", ct);
        (await OnTheTickAsync(server, () => pa.Inventory.Items.Concat(pb.Inventory.Items).Any(i => i.IsKey))).Should().BeFalse("keys end with the phase");
    }

    private static readonly string SmithAboveFile = $$"""
        {
          "id": "smith_above", "map": "metin2_map_a1",
          "entry": { "npc": 101, "minLevel": 1, "maxLevel": 100, "minPlayers": 1, "maxPlayers": 8, "x": 800, "y": 800 },
          "exit": { "map": "metin2_map_a1", "x": 654, "y": 701 },
          "timeLimitSeconds": 600,
          "phases": [ { "at": { "x": 800, "y": 800 }, "spawn": [ { "monster": 101, "x": 815, "y": 815 } ], "until": { "killed": "all" } },
                      { "at": { "x": 800, "y": 800 }, "restSeconds": 600, "goOn": { "x": 803, "y": 800 },
                        "smiths": { "drawnFrom": [ { "npc": {{Seal}}, "takes": "weapon" } ], "chancePlus": 10 } },
                      { "at": { "x": 830, "y": 830 }, "spawn": [ { "monster": 101, "x": 840, "y": 830 } ], "until": { "killed": "all" } } ]
        }
        """;

    /// <summary>A member still lies dead when the party says yes to the smith: he arrives on the next floor standing, walks and hits there</summary>
    [Fact]
    public async Task TheDeadMember_GoesUpFromTheSmith_StandsAtTheNextFloor_AndPlaysOnAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer
        {
            Dungeons = new Dictionary<string, string> { ["smith_above.json"] = SmithAboveFile },
            Npcs = [Seal],
            GameSettings = o => (o.Dungeons.EntryEverySeconds, o.Dungeons.ConsentSeconds, o.Portals.WarpSeconds) = (0, 0, 0),
        };
        await server.InitializeAsync();
        var (a, b, pa, pb) = await EnterInAPartyAsync(server, "ferro1", "ferro2", ct);
        await using var _a = a;
        await using var _b = b;
        var (copy, run) = await server.RunOfAsync(pa);

        await TestServer.WaitUntilAsync(async () => await OnTheTickAsync(server, () => run is { Phase: 0, Alive: 1 }), "the first floor", ct);
        await server.OnTheTickAsync(() =>
        {
            pb.Die();
            run.AliveMonsters.Single().Damage(pa, EDamageType.NORMAL, 1_000_000);
        });
        await TestServer.WaitUntilAsync(async () => await OnTheTickAsync(server, () => run.GoOnNpc is { } npc && copy.GetEntity(npc.Vid) is not null), "the smith", ct);
        var smith = await OnTheTickAsync(server, () => run.GoOnNpc!);
        (await OnTheTickAsync(server, () => pb.Dead)).Should().BeTrue("a rest on the same floor stands nobody up");

        await server.OnTheTickAsync(() => pa.Move(smith.PositionX, smith.PositionY));
        await a.SendAsync(new ClickNpc { Vid = smith.Vid }, ct);
        await a.WaitForAsync<QuestScript>(q => q.Source.Contains("andar", StringComparison.Ordinal) || q.Source.Contains("floor", StringComparison.Ordinal), Timeout, ct);
        await a.SendAsync(new QuestAnswer { Answer = 0 }, ct);
        await TestServer.WaitUntilAsync(async () => await OnTheTickAsync(server, () => run is { Phase: 2, Alive: 1 }), "the next floor", ct);

        var floor = DungeonManager.Corner(copy, 830, 830);
        var at = await OnTheTickAsync(server, () => DungeonManager.Spread(copy, floor, pb.CopyPlace!.Slot));
        (await OnTheTickAsync(server, () => (pb.Dead, pb.PositionX, pb.PositionY))).Should().Be((false, at.X, at.Y));
        await b.SyncAsync(ct);
        b.Position.Should().Be(at, "his client was told where he stands");
        (await b.WalkAsync(cancellationToken: ct)).Should().BeTrue("his steps are accepted");

        var monster = await OnTheTickAsync(server, () => run.AliveMonsters.Single());
        await server.OnTheTickAsync(() => pb.Move(monster.PositionX, monster.PositionY));
        var life = await OnTheTickAsync(server, () => monster.Health);
        await b.SendAsync(new Attack { Vid = monster.Vid }, ct);
        await TestServer.WaitUntilAsync(async () => await OnTheTickAsync(server, () => monster.Health < life), "his blow lands", ct);
    }

    private static async Task<(HeadlessClient A, HeadlessClient B, PlayerEntity PlayerA, PlayerEntity PlayerB)> EnterInAPartyAsync(
        TestServer server, string leader, string member, CancellationToken ct)
    {
        var guard = server.SpawnGuard(101, TestServer.StartX + 300, TestServer.StartY);
        var (first, second) = (char.ToUpperInvariant(leader[0]) + leader[1..], char.ToUpperInvariant(member[0]) + member[1..]);
        var (a, _) = await server.EnterGameAsync(leader, first, ct);
        var (b, _) = await server.EnterGameAsync(member, second, ct);
        var (pa, pb) = ((PlayerEntity)server.Player(first), (PlayerEntity)server.Player(second));
        await a.SendAsync(new PartyInviteRequest { Vid = pb.Vid }, ct);
        await b.WaitForAsync<PartyInvite>(p => p.LeaderVid == pa.Vid, Timeout, ct);
        await b.SendAsync(new PartyInviteAnswer { LeaderVid = pa.Vid, Accept = 1 }, ct);
        await a.WaitForAsync<PartyLink>(p => p.Pid == pb.Player.Id, Timeout, ct);
        await TestServer.WaitUntilAsync(async () => await OnTheTickAsync(server, () => pa.Map?.GetEntity(guard.Vid) is not null), "the guard", ct);
        await a.SendAsync(new ClickNpc { Vid = guard.Vid }, ct);
        await Task.WhenAll(server.FollowWarpAsync(leader, a, first, ct), server.FollowWarpAsync(member, b, second, ct));
        return (a, b, (PlayerEntity)server.Player(first), (PlayerEntity)server.Player(second));
    }
}
