using AwesomeAssertions;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Quest;
using Pallasite.Game.Dungeons;
using Pallasite.Game.World;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;
using Texts = Pallasite.Game.Texts;

namespace E2E;

/// <summary>
/// DG-26: seven made-up floors in one run by three bots, with each kind of step of docs/design/dungeons/catacomb-pieces.md in it (M1 to M12 and the clock's
/// lines). Each piece has its own tests; here they follow one another
/// </summary>
public sealed class DungeonSevenFloorsRunTests
{
    private const uint Obelisk = 21_210, Altar = 21_211, Keeper = 21_212;
    private const uint Husk = 21_220, Shade = 21_221, Seal = 21_222, Warden = 21_223, Stone = 21_224, Grunt = 21_225, Pillar = 21_226, Brute = 21_227,
        Lord = 21_228;
    private const uint Token = TestServer.UselessItem, Shard = TestServer.NoDropItem, Toll = TestServer.RefineMaterial, Chest = TestServer.PrizeBox;
    private const string Floor = "metin2_map_base";

    private static string File => $$"""
        {
          "id": "made_up_depths", "map": "{{Floor}}",
          "entry": { "npc": 101, "map": "metin2_map_a1", "minLevel": 1, "maxLevel": 100, "minPlayers": 2, "maxPlayers": 8, "x": 700, "y": 800,
                     "needsQuest": "proof", "waitMinutes": 30 },
          "exit": { "map": "metin2_map_a1", "x": 654, "y": 701 },
          "timeLimitSeconds": 900, "wonSeconds": 3, "rises": { "{{Husk}}": {{Shade}} },
          "sharedFloor": { "at": { "x": 700, "y": 700 }, "npc": {{Obelisk}}, "x": 710, "y": 700, "item": {{Token}} },
          "phases": [
            { "at": { "x": 700, "y": 800 }, "spawn": [ { "monster": {{Husk}}, "x": 712, "y": 800, "count": 2 } ], "until": { "killed": "all" } },
            { "at": { "x": 730, "y": 800 }, "until": { "killed": [ {{Seal}} ] },
              "spawn": [ { "monster": {{TestServer.GateMonster}}, "x": 733, "y": 800, "closes": [ { "x": 733, "y": 780 }, { "x": 733, "y": 820 } ] },
                         { "monster": {{Seal}}, "x": 750, "y": 815, "count": 2 } ] },
            { "at": { "x": 760, "y": 800 },
              "spawn": [ { "monster": {{Warden}}, "places": [ { "x": 772, "y": 790 }, { "x": 772, "y": 810 } ] } ],
              "objects": [ { "npc": {{Altar}}, "x": 763, "y": 800 } ],
              "keys": [ { "item": {{Shard}}, "from": [ {{Warden}} ], "everyKills": [1, 1] } ],
              "until": { "used": { "item": {{Shard}}, "on": {{Altar}} } } },
            { "at": { "x": 760, "y": 800 }, "goOn": { "npc": {{Keeper}}, "x": 763, "y": 800, "noClock": true, "takes": { "item": {{Toll}}, "count": 1 } },
              "spawn": [ { "monster": {{Grunt}}, "x": 775, "y": 800 } ] },
            { "at": { "x": 790, "y": 800 }, "until": { "killed": "true" },
              "doors": [ { "x": 796, "y": 800, "to": [ { "x": 790, "y": 830 } ] } ],
              "trueOne": { "monster": {{Stone}}, "places": [ { "x": 805, "y": 830 }, { "x": 805, "y": 845 } ] },
              "spawn": [ { "monster": {{Grunt}}, "x": 812, "y": 838 } ] },
            { "at": { "x": 820, "y": 800 }, "until": { "killed": {{Brute}} },
              "spawn": [ { "monster": {{Brute}}, "x": 832, "y": 800 }, { "monster": {{Pillar}}, "x": 845, "y": 815, "count": 3 } ],
              "waves": { "spawn": [ { "monster": {{Grunt}} } ], "everySeconds": 5, "maxAlive": 1, "around": {{Brute}}, "experienceFor": 1 } },
            { "at": { "x": 850, "y": 800 }, "spawn": [ { "monster": {{Grunt}}, "x": 862, "y": 800, "count": 2 } ], "until": { "killed": "all" } },
            { "at": { "x": 850, "y": 800 }, "spawn": [ { "monster": {{Lord}}, "x": 865, "y": 800 } ], "until": { "killed": {{Lord}} } }
          ]
        }
        """;

    private static readonly string Drops = $"Group\tLord\n{{\n\tMob\t{Lord}\n\tType\tdrop\n\t1\t{Chest}\t1\t100000000\n}}\n";

    [Fact]
    public async Task ThreeBots_GoDownTheSevenFloorsAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new WholeRun.Clock();
        await using var server = new TestServer
        {
            Dungeons = new Dictionary<string, string> { ["made_up_depths.json"] = File },
            QuestTexts = new Dictionary<string, string> { ["shipped/proof.quest"] = Newcomer.Stub("proof", Obelisk) },
            Npcs = [Obelisk, Altar, Keeper],
            Copies = [Husk, Shade, Seal, Warden, Stone, Grunt, Pillar, Brute, Lord, TestServer.GateMonster],
            MoreMaps = [$"{Floor} 0 0 4 4"],
            MobDrops = Drops,
            ReplaceServices = s => Microsoft.Extensions.DependencyInjection.ServiceCollectionServiceExtensions.AddSingleton<TimeProvider>(s, clock),
            GameSettings = o => (o.Dungeons.EntryEverySeconds, o.Dungeons.ConsentSeconds, o.Portals.FightSeconds, o.Portals.WarpSeconds) = (0, 0, 0, 0),
        };
        await server.InitializeAsync();
        var guard = server.SpawnGuard(101, TestServer.StartX + 300, TestServer.StartY).Vid;
        string[] names = ["Fundo1", "Fundo2", "Fundo3"];
        await using var a = await WholeRun.EnterAsync(server, names[0], guard);
        await using var b = await WholeRun.EnterAsync(server, names[1], guard);
        await using var c = await WholeRun.EnterAsync(server, names[2], guard);
        HeadlessClient[] bots = [a, b, c];
        PlayerEntity P(int i) => WholeRun.Player(server, names[i]);
        await WholeRun.InviteAsync(server, a, names[0], b, names[1]);
        await WholeRun.InviteAsync(server, a, names[0], c, names[2]);
        await server.OnTheTickAsync(() =>
        {
            foreach (var i in Enumerable.Range(0, 3)) P(i).QuestOf("proof").State.SetName("done");
        });

        // floor 1, open: each is taken down by the guard, and the leader's item on the obelisk takes the party into its copy
        foreach (var i in Enumerable.Range(0, 3))
        {
            await bots[i].SendAsync(new ClickNpc { Vid = guard }, ct);
            await WholeRun.WarpAsync(server, (bots[i], names[i]));
        }

        MonsterEntity? Object() => P(0).Map!.Entities.OfType<MonsterEntity>().FirstOrDefault(m => m.Proto.Id == Obelisk);
        await WholeRun.UntilAsync(server, () => Object() is not null, "the obelisk");
        var obelisk = await server.ReadAsync(() => (Object()!.Vid, X: Object()!.PositionX, Y: Object()!.PositionY));
        await server.OnTheTickAsync(() =>
        {
            foreach (var i in Enumerable.Range(0, 3)) P(i).PlaceAt(obelisk.X + 100 * i, obelisk.Y + 100);
        });
        var token = await server.GiveItemAsync(P(0), Token);
        await WholeRun.UntilAsync(server, () => P(0).Map?.GetEntity(obelisk.Vid) is not null, "the obelisk in sight");
        await a.SendAsync(new ItemGive { TargetVid = obelisk.Vid, Window = token.Window, Position = (ushort)token.Position, Count = 1 }, ct);
        await WholeRun.WarpAsync(server, (a, names[0]), (b, names[1]), (c, names[2]));
        var (copy, run) = await server.RunOfAsync(P(0));
        copy.IsCopy.Should().BeTrue();
        (await server.ReadAsync(() => P(0).SpendableOf(Token))).Should().Be(0, "the obelisk took it");
        (int X, int Y) At(int x, int y) => ((int)copy.Position.X + x * 100, (int)copy.Position.Y + y * 100);
        int Of(uint vnum) => run.AliveMonsters.Count(m => m.Proto.Id == vnum && !m.Dead);
        Task FloorAsync(int phase, Func<bool> ready) => WholeRun.UntilAsync(server, () => run.Phase == phase && ready(), $"step {phase + 1}");
        Task KillAsync(uint vnum) => WholeRun.KillAsync(server, run, P(0), m => m.Proto.Id == vnum);

        // floor 2: what falls gets up as another kind, and the floor ends when both lives are gone
        await FloorAsync(0, () => Of(Husk) == 2);
        await KillAsync(Husk);
        await WholeRun.UntilAsync(server, () => (Of(Husk), Of(Shade)) == (0, 2), "up again");
        (await server.ReadAsync(() => run.Phase)).Should().Be(0);
        await KillAsync(Shade);

        // floor 3: a gate across the way, and the seals behind it end the floor; the gate may stand or fall
        await FloorAsync(1, () => Of(Seal) == 2);
        var gate = At(733, 800);
        var (x, y) = await server.ReadAsync(() => (P(0).PositionX, P(0).PositionY));
        await a.MoveToAsync(gate.X + 100, y, ct);
        await a.WaitForAsync<RemoveCharacter>(r => r.Vid == P(0).Vid, WholeRun.Timeout, ct); // put back
        (await server.ReadAsync(() => P(0).PositionX)).Should().Be(x);
        await KillAsync(TestServer.GateMonster);
        await a.MoveToAsync(gate.X + 100, y, ct);
        await WholeRun.UntilAsync(server, () => P(0).PositionX > gate.X, "across");
        await KillAsync(Seal);

        // floor 4: a boss at a drawn place drops the one key, which goes onto the altar
        await FloorAsync(2, () => Of(Warden) == 1);
        var drawn = await server.ReadAsync(() => run.AliveMonsters.Where(m => m.Proto.Id == Warden).Select(m => (m.PositionX, m.PositionY)).Single());
        new[] { At(772, 790), At(772, 810) }.Should().Contain(at => Math.Abs(drawn.PositionX - at.X) < 600 && Math.Abs(drawn.PositionY - at.Y) < 600,
            "at one of its two places, or a few steps from it: it walks");
        await KillAsync(Warden);
        var down = await a.WaitForAsync<GroundItemAdd>(g => g.ItemId == Shard, WholeRun.Timeout, ct);
        await server.OnTheTickAsync(() => P(0).Move(down.PositionX, down.PositionY));
        await a.SendAsync(new ItemPickup { Vid = down.Vid }, ct);
        await WholeRun.UntilAsync(server, () => P(0).Inventory.Items.Any(i => i.IsKey), "the key in the bag");
        var shard = await server.ReadAsync(() => P(0).Inventory.Items.Single(i => i.IsKey));
        var altar = await server.ReadAsync(() => copy.Entities.OfType<MonsterEntity>().First(m => m.Proto.Id == Altar && !m.Dead));
        await server.OnTheTickAsync(() => P(0).Move(altar.PositionX, altar.PositionY));
        await a.SendAsync(new ItemGive { TargetVid = altar.Vid, Window = shard.Window, Position = (ushort)shard.Position, Count = 1 }, ct);

        // the rest, with no clock and a monster in it: each who goes on hands something over, and the one without it is put out
        await FloorAsync(3, () => Of(Grunt) == 1 && run.GoOnNpc is { } npc && copy.GetEntity(npc.Vid) is not null);
        (await server.ReadAsync(() => Enumerable.Range(0, 3).SelectMany(i => P(i).Inventory.Items).Count(i => i.IsKey)))
            .Should().Be(0, "the altar took the shard");
        await server.GiveItemAsync(P(0), Toll);
        await server.GiveItemAsync(P(1), Toll);
        var keeper = await server.ReadAsync(() => run.GoOnNpc!);
        await server.OnTheTickAsync(() => P(0).Move(keeper.PositionX, keeper.PositionY));
        await a.SendAsync(new ClickNpc { Vid = keeper.Vid }, ct);
        await a.WaitForAsync<QuestScript>(null, WholeRun.Timeout, ct);
        await a.SendAsync(new QuestAnswer { Answer = 0 }, ct);
        await c.WaitForAsync<ChatOutcoming>(m => m.Message == Texts.Dungeons.RestWithoutIt.Format(Language.Pt), WholeRun.Timeout, ct);
        await WholeRun.WarpAsync(server, (c, names[2]));
        (await server.ReadAsync(() => (P(2).CopyPlace, P(0).SpendableOf(Toll), P(1).SpendableOf(Toll)))).Should().Be((null, 0, 0));
        var putOut = await server.ReadAsync(() => (Map: (Map)P(2).Map!, X: P(2).PositionX, Y: P(2).PositionY));
        putOut.Map.Name.Should().Be("metin2_map_a1");
        (putOut.X - (int)putOut.Map.Position.X).Should().BeCloseTo(65_400, 200, "the file's exit: each who leaves has his own step beside it");
        (putOut.Y - (int)putOut.Map.Position.Y).Should().BeCloseTo(70_100, 200);

        // floor 5: a one-way door to the room of the stones, one of them true, with a monster beside them
        await FloorAsync(4, () => run.TrueOne is not null && Of(Stone) == 2 && Of(Grunt) == 1);
        var (door, beyond) = (At(796, 800), At(790, 830));
        await a.MoveToAsync(door.X, door.Y, ct);
        await WholeRun.UntilAsync(server, () => (P(0).PositionX, P(0).PositionY) == beyond, "through the door");
        (await server.ReadAsync(() => P(1).PositionY)).Should().BeLessThan(beyond.Y, "the door takes who stepped on it, alone");
        await WholeRun.KillAsync(server, run, P(0), m => ReferenceEquals(m, run.TrueOne));

        // floor 6: a boss in a room fuller than its helpers' limit; they come at the first blow, are replaced, and end with it
        await FloorAsync(5, () => Of(Brute) == 1 && Of(Pillar) == 3);
        (await server.ReadAsync(() => (Of(Grunt), Of(Stone)))).Should().Be((0, 0), "what stood beside the true one went with it");
        await server.OnTheTickAsync(() => run.AliveMonsters.Single(m => m.Proto.Id == Brute).Damage(P(0), EDamageType.NORMAL, 1));
        await WholeRun.UntilAsync(server, () => Of(Grunt) == 1, "a helper");
        await KillAsync(Grunt);
        clock.Advance(TimeSpan.FromSeconds(6));
        await WholeRun.UntilAsync(server, () => Of(Grunt) == 1, "another in its place");
        await KillAsync(Brute);

        // floor 7: everybody dead, then the last boss at the same place; the clock of the copy says what is left on the way
        await FloorAsync(6, () => Of(Grunt) == 2 && Of(Pillar) == 0);
        clock.Advance(TimeSpan.FromSeconds(301));
        await a.WaitForAsync<ChatOutcoming>(m => m.Message.StartsWith("Faltam 10 min nesta cópia", StringComparison.Ordinal), WholeRun.Timeout, ct);
        await KillAsync(Grunt);
        await FloorAsync(7, () => Of(Lord) == 1);
        await server.OnTheTickAsync(() =>
        {
            var lord = run.AliveMonsters.Single(m => m.Proto.Id == Lord);
            foreach (var i in Enumerable.Range(0, 2)) P(i).Move(lord.PositionX, lord.PositionY);
            lord.Damage(P(0), EDamageType.NORMAL, 1_000_000);
        });
        await WholeRun.UntilAsync(server, () => run.Now == DungeonRun.Stage.Won, "the win");
        GroundItem? chest = null;
        await WholeRun.UntilAsync(server, () => (chest = copy.Entities.OfType<GroundItem>().FirstOrDefault(g => g.Item.ItemId == Chest)) is not null, "the chest");
        await a.SendAsync(new ItemPickup { Vid = chest!.Vid }, ct);
        await WholeRun.UntilAsync(server, () => P(0).Inventory.Items.Any(i => i.ItemId == Chest), "the chest in the bag");

        // out by the exit, and the wait runs from there, not from the entry: the run above was over 5 minutes long
        await WholeRun.WarpAsync(server, (a, names[0]), (b, names[1]));
        await WholeRun.UntilAsync(server, () => P(0) is { CopyPlace: null } p && p.Map?.GetEntity(guard) is not null, "out, by the guard");
        await a.SendAsync(new ClickNpc { Vid = guard }, ct);
        await a.WaitForAsync<ChatOutcoming>(m => m.Message.StartsWith("Fundo1 só pode voltar a entrar daqui a ", StringComparison.Ordinal), WholeRun.Timeout, ct);
        clock.Advance(TimeSpan.FromMinutes(26)); // over 30 since the entry, under 30 since he left
        await a.SendAsync(new ClickNpc { Vid = guard }, ct);
        await a.WaitForAsync<ChatOutcoming>(m => m.Message.StartsWith("Fundo1 só pode voltar a entrar daqui a ", StringComparison.Ordinal), WholeRun.Timeout, ct);
        clock.Advance(TimeSpan.FromMinutes(5));
        await a.SendAsync(new ClickNpc { Vid = guard }, ct);
        await WholeRun.WarpAsync(server, (a, names[0]));
        (await server.ReadAsync(() => ((Map)P(0).Map!).Name)).Should().Be(Floor);
    }
}
