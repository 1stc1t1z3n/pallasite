using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Party;
using Pallasite.API.Packets.Quest;
using Pallasite.API.Packets.Refine;
using Pallasite.Game.Dungeons;
using Pallasite.Game.World;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>An invented tower of nine floors with every piece of dungeon-pieces.md in a row, and a run that the clock ends</summary>
public sealed class DungeonTowerTests
{
    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;

    private const uint Guard = 101, Seal = 20_999;
    private const uint Metin = 21_001, Mob = 21_002, FirstBoss = 21_003, Stone = 21_004, Archer = 21_005, SmithBoss = 21_006, Lord = 21_009;
    private const uint Key = TestServer.UselessItem, Chart = TestServer.NoDropItem, Chest = TestServer.PrizeBox;

    private static readonly string Tower = $$"""
        {
          "id": "tall_tower", "map": "metin2_map_a1", "riseOnTheSpot": true,
          "entry": { "npc": {{Guard}}, "minLevel": 1, "maxLevel": 100, "minPlayers": 1, "maxPlayers": 8, "x": 700, "y": 800 },
          "exit": { "map": "metin2_map_a1", "x": 654, "y": 701 },
          "timeLimitSeconds": 600,
          "sharedFloor": { "stone": {{Metin}}, "x": 660, "y": 701, "afterSeconds": 1 },
          "phases": [
            { "at": { "x": 700, "y": 800 }, "spawn": [ { "monster": {{Mob}}, "x": 712, "y": 800, "count": 3 } ], "until": { "killed": "all" } },
            { "at": { "x": 730, "y": 800 }, "spawn": [ { "monster": {{FirstBoss}}, "x": 742, "y": 800 } ], "until": { "killed": {{FirstBoss}} } },
            { "at": { "x": 760, "y": 800 }, "limitSeconds": 300, "until": { "killed": "true" },
              "trueOne": { "monster": {{Stone}}, "places": [ { "x": 750, "y": 790 }, { "x": 755, "y": 790 }, { "x": 760, "y": 790 }, { "x": 765, "y": 790 },
                                                           { "x": 770, "y": 790 }, { "x": 750, "y": 810 }, { "x": 770, "y": 810 } ] } },
            { "at": { "x": 790, "y": 800 }, "limitSeconds": 300,
              "spawn": [ { "monster": {{Archer}}, "x": 802, "y": 800, "count": 2, "backAfterSeconds": 1 } ],
              "objects": [ { "npc": {{Seal}}, "x": 793, "y": 800 }, { "npc": {{Seal}}, "x": 796, "y": 800 } ],
              "keys": [ { "item": {{Key}}, "from": [ {{Archer}} ], "everyKills": [1, 1] } ],
              "until": { "used": { "item": {{Key}}, "on": {{Seal}} } } },
            { "at": { "x": 820, "y": 800 }, "spawn": [ { "monster": {{SmithBoss}}, "x": 832, "y": 800 } ], "until": { "killed": {{SmithBoss}} } },
            { "at": { "x": 820, "y": 800 }, "restSeconds": 600, "goOn": { "x": 823, "y": 800 },
              "smiths": { "drawnFrom": [ { "npc": {{Seal}}, "takes": "weapon" } ], "yang": false } },
            { "at": { "x": 850, "y": 800 }, "limitSeconds": 300,
              "spawn": [ { "monster": {{Mob}}, "x": 862, "y": 800, "count": 2, "backAfterSeconds": 1 } ],
              "keys": [ { "item": {{Key}}, "from": [ {{Mob}} ], "everyKills": [1, 1], "opensInto": {{Chart}}, "everyOpened": [2, 2] } ],
              "until": { "used": { "item": {{Chart}} } } },
            { "at": { "x": 880, "y": 800 }, "limitSeconds": 300,
              "spawn": [ { "monster": {{Mob}}, "x": 892, "y": 800, "backAfterSeconds": 1 } ],
              "objects": [ { "npc": {{Seal}}, "x": 883, "y": 800 } ],
              "keys": [ { "item": {{Key}}, "from": [ {{Mob}} ], "everyKills": [1, 1] } ],
              "until": { "used": { "item": {{Key}}, "on": {{Seal}} } } },
            { "at": { "x": 910, "y": 800 }, "spawn": [ { "monster": {{Lord}}, "x": 915, "y": 800 } ], "until": { "killed": {{Lord}} } }
          ]
        }
        """;

    // the last boss drops a chest for sure, to whoever did the most damage
    private static readonly string Drops = $"Group\tLord\n{{\n\tMob\t{Lord}\n\tType\tdrop\n\t1\t{Chest}\t1\t100000000\n}}\n";

    private static async Task<T> OnTheTickAsync<T>(TestServer server, Func<T> read)
    {
        var value = default(T)!;
        await server.OnTheTickAsync(() => value = read());
        return value;
    }

    private static Task UntilAsync(TestServer server, Func<bool> holds, string what, CancellationToken ct) =>
        TestServer.WaitUntilAsync(async () => await OnTheTickAsync(server, holds), what, ct);

    [Fact]
    public async Task ThreeBots_ClimbTheNineFloorsAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer
        {
            Dungeons = new Dictionary<string, string> { ["tall_tower.json"] = Tower },
            Npcs = [Seal],
            Copies = [Metin, Mob, FirstBoss, Stone, Archer, SmithBoss, Lord],
            MobDrops = Drops,
            GameSettings = o => (o.Dungeons.WonSeconds, o.Portals.WarpSeconds, o.Portals.FightSeconds, o.Restart.HereSeconds) = (15, 0, 0, 0),
        };
        await server.InitializeAsync();
        string[] names = ["Alto1", "Alto2", "Alto3"];
        var bots = new HeadlessClient[3];
        for (var i = 0; i < 3; i++) (bots[i], _) = await server.EnterGameAsync(names[i].ToLowerInvariant(), names[i], ct);
        try
        {
            await ClimbAsync(server, bots, names, ct);
        }
        finally
        {
            foreach (var bot in bots) await bot.DisposeAsync();
        }
    }

    private static async Task ClimbAsync(TestServer server, HeadlessClient[] bots, string[] names, CancellationToken ct)
    {
        PlayerEntity P(int i) => (PlayerEntity)server.Player(names[i]);
        for (var i = 1; i < 3; i++)
        {
            var (leader, member) = (P(0), P(i));
            await bots[0].SendAsync(new PartyInviteRequest { Vid = member.Vid }, ct);
            await bots[i].WaitForAsync<PartyInvite>(p => p.LeaderVid == leader.Vid, Timeout, ct);
            await bots[i].SendAsync(new PartyInviteAnswer { LeaderVid = leader.Vid, Accept = 1 }, ct);
            await bots[0].WaitForAsync<PartyLink>(p => p.Pid == member.Player.Id, Timeout, ct);
        }

        // floor 1, shared: the stone falls and the party goes up
        var open = (Map)server.World.GetMapByName(TestServer.MapName)!;
        MonsterEntity? metin = null;
        await UntilAsync(server, () => (metin = open.Entities.OfType<MonsterEntity>().FirstOrDefault(m => m.Proto.Id == Metin && !m.Dead)) is not null, "the stone", ct);
        await server.OnTheTickAsync(() => metin!.Damage(P(0), EDamageType.NORMAL, 1_000_000));
        await Task.WhenAll(Enumerable.Range(0, 3).Select(i => server.FollowWarpAsync(names[i].ToLowerInvariant(), bots[i], names[i], ct)));
        var (copy, run) = await server.RunOfAsync(P(0));
        copy.IsCopy.Should().BeTrue();
        for (var i = 0; i < 3; i++) await server.OnTheTickAsync(() => P(i).SpawnedOn.Should().BeSameAs(copy));

        Task FloorAsync(int phase, int alive) => UntilAsync(server, () => run.Phase == phase && run.Alive >= alive, $"floor {phase + 2}", ct);
        Task KillAsync(Func<MonsterEntity, bool> which) => server.OnTheTickAsync(() =>
        {
            foreach (var m in run.AliveMonsters.Where(which).ToList()) m.Damage(P(0), EDamageType.NORMAL, 1_000_000);
        });

        // floor 2: clear it
        await FloorAsync(0, 3);
        await KillAsync(_ => true);

        // floor 3: a boss; one falls on the way and stands up where he fell
        await FloorAsync(1, 1);
        var fell = await OnTheTickAsync(server, () =>
        {
            var at = (P(1).PositionX + 300, P(1).PositionY + 200);
            P(1).Move(at.Item1, at.Item2);
            P(1).Die();
            return at;
        });
        await bots[1].ChatAsync("/restart_here", ct);
        await UntilAsync(server, () => !P(1).Dead, "up again", ct);
        (await OnTheTickAsync(server, () => (P(1).PositionX, P(1).PositionY))).Should().Be(fell);
        await KillAsync(_ => true);

        // floor 4: seven stones, one true, under a clock; one loses the connection and comes back
        await FloorAsync(2, 7);
        var account = P(2).Player.AccountId;
        await bots[2].DisposeAsync();
        await server.WaitForTheSessionToEndAsync("alto3", ct);
        await UntilAsync(server, () => server.World.GetPlayer("Alto3") is null, "gone", ct);
        (bots[2], _) = await server.EnterGameAsync("alto3", "Alto3", ct);
        await UntilAsync(server, () => server.World.GetPlayer("Alto3") is PlayerEntity { SpawnedOn: Map on } && on == copy, "back in the copy", ct);
        P(2).Player.AccountId.Should().Be(account);
        await server.OnTheTickAsync(() => run.TrueOne!.Damage(P(0), EDamageType.NORMAL, 1_000_000));

        // floor 5: archers that come back, two seals
        var seen = new HashSet<uint>();
        async Task<ItemInstance> PickAsync(uint from)
        {
            await UntilAsync(server, () => run.AliveMonsters.Any(m => m.Proto.Id == from), "a monster to fall", ct);
            await server.OnTheTickAsync(() => run.AliveMonsters.First(m => m.Proto.Id == from).Damage(P(0), EDamageType.NORMAL, 1_000_000));
            var down = await bots[0].WaitForAsync<GroundItemAdd>(g => g.ItemId == Key && !seen.Contains(g.Vid), Timeout, ct);
            seen.Add(down.Vid);
            await server.OnTheTickAsync(() => P(0).Move(down.PositionX, down.PositionY));
            await bots[0].SendAsync(new ItemPickup { Vid = down.Vid }, ct);
            await UntilAsync(server, () => P(0).Inventory.Items.Any(i => i.IsKey), "the key in the bag", ct);
            return await OnTheTickAsync(server, () => P(0).Inventory.Items.Single(i => i.IsKey));
        }

        async Task SealAsync(uint from)
        {
            var key = await PickAsync(from);
            var seal = await OnTheTickAsync(server, () => copy.Entities.OfType<MonsterEntity>().First(m => m.Proto.Id == Seal && !m.Dead));
            await server.OnTheTickAsync(() => P(0).Move(seal.PositionX, seal.PositionY));
            await bots[0].SendAsync(new ItemGive { TargetVid = seal.Vid, Window = key.Window, Position = (ushort)key.Position, Count = 1 }, ct);
            await bots[0].WaitForAsync<RemoveCharacter>(r => r.Vid == seal.Vid, Timeout, ct);
        }

        await FloorAsync(3, 2);
        await SealAsync(Archer);
        await SealAsync(Archer);

        // floor 6: a boss, then the rest with the smith on the same floor
        await FloorAsync(4, 1);
        await KillAsync(_ => true);
        await UntilAsync(server, () => run.GoOnNpc is { } npc && copy.GetEntity(npc.Vid) is not null, "the smith", ct);
        var smith = await OnTheTickAsync(server, () => run.GoOnNpc!);
        var sword = await server.GiveItemAsync(P(0), TestServer.RefineSword);
        await server.GiveItemAsync(P(0), TestServer.RefineMaterial, s => s.Count = 5);
        await server.OnTheTickAsync(() => P(0).Move(smith.PositionX, smith.PositionY));
        await bots[0].SendAsync(new ItemGive { TargetVid = smith.Vid, Window = sword.Window, Position = (ushort)sword.Position, Count = 1 }, ct);
        var offer = await bots[0].WaitForAsync<RefineInformation>(null, Timeout, ct);
        await bots[0].SendAsync(new RefineRequest { Position = offer.Position, Type = offer.Type }, ct);
        await UntilAsync(server, () => !P(0).Bag.AnyBusy && P(0).Inventory.Items.All(i => i.ItemId != TestServer.RefineSword), "the raise, either way", ct);
        await bots[0].SendAsync(new ClickNpc { Vid = smith.Vid }, ct);
        await bots[0].WaitForAsync<QuestScript>(q => q.Source.Contains("andar", StringComparison.Ordinal) || q.Source.Contains("floor", StringComparison.Ordinal), Timeout, ct);
        await bots[0].SendAsync(new QuestAnswer { Answer = 0 }, ct);

        // floor 7: a chest that holds the map now and then
        await FloorAsync(6, 2);
        var first = await PickAsync(Mob);
        await bots[0].SendAsync(new ItemUse { Window = first.Window, Position = (ushort)first.Position }, ct);
        await UntilAsync(server, () => P(0).Inventory.Items.All(i => !i.IsKey), "an empty chest", ct);
        var second = await PickAsync(Mob);
        var cell = (ushort)second.Position;
        await bots[0].SendAsync(new ItemUse { Window = second.Window, Position = cell }, ct);
        await UntilAsync(server, () => P(0).Inventory.Items.Any(i => i.ItemId == Chart), "the map", ct);
        await bots[0].SendAsync(new ItemUse { Window = WindowType.INVENTORY, Position = cell }, ct);

        // floor 8: a key and its seal
        await FloorAsync(7, 1);
        await SealAsync(Mob);

        // floor 9: the chest is for who did the most damage
        await FloorAsync(8, 1);
        var lord = await OnTheTickAsync(server, () => run.AliveMonsters.Single());
        await server.OnTheTickAsync(() =>
        {
            foreach (var i in Enumerable.Range(0, 3)) P(i).Move(lord.PositionX, lord.PositionY);
            lord.Damage(P(1), EDamageType.NORMAL, 10);
            lord.Damage(P(0), EDamageType.NORMAL, 1_000_000);
        });
        await UntilAsync(server, () => run.Now == DungeonRun.Stage.Won, "the win", ct);
        GroundItem? chest = null;
        await UntilAsync(server, () => (chest = copy.Entities.OfType<GroundItem>().FirstOrDefault(g => g.Item.ItemId == Chest)) is not null, "the chest", ct);
        chest!.OwnerName.Should().Be("Alto1");
        await bots[0].SendAsync(new ItemPickup { Vid = chest.Vid }, ct);
        await UntilAsync(server, () => P(0).Inventory.Items.Any(i => i.ItemId == Chest), "the chest in the bag", ct);

        await Task.WhenAll(Enumerable.Range(0, 3).Select(i => server.FollowWarpAsync(names[i].ToLowerInvariant(), bots[i], names[i], ct, TimeSpan.FromSeconds(30))));
        for (var i = 0; i < 3; i++) await server.OnTheTickAsync(() => (P(i).CopyPlace, P(i).SpawnedOn).Should().Be((null, open)));
        await server.OnTheTickAsync(() => P(0).Inventory.Items.Should().Contain(i => i.ItemId == Chest).And.NotContain(i => i.IsKey || i.ItemId == Key || i.ItemId == Chart));
    }

    private const string Short = """
        {
          "id": "short_tower", "map": "metin2_map_a1",
          "entry": { "npc": 101, "minLevel": 1, "maxLevel": 100, "minPlayers": 1, "maxPlayers": 8, "x": 800, "y": 800 },
          "exit": { "map": "metin2_map_a1", "x": 654, "y": 701 },
          "timeLimitSeconds": 10, "prize": { "perDay": 1, "yang": 10 },
          "phases": [ { "at": { "x": 800, "y": 800 }, "spawn": [ { "monster": 101, "x": 815, "y": 815 } ], "until": { "killed": "all" } } ]
        }
        """;

    [Fact]
    public async Task TheClockEnds_EverybodyIsOut_NothingIsOwed_AndTheCopyIsGoneAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer
        {
            Dungeons = new Dictionary<string, string> { ["short_tower.json"] = Short },
            GameSettings = o => (o.Dungeons.ConsentSeconds, o.Portals.WarpSeconds) = (0, 0),
        };
        await server.InitializeAsync();
        var guard = server.SpawnGuard(101, TestServer.StartX + 300, TestServer.StartY);
        var (a, _) = await server.EnterGameAsync("curto1", "Curto1", ct);
        await using var _a = a;
        await UntilAsync(server, () => server.Player("Curto1").Map?.GetEntity(guard.Vid) is not null, "the guard", ct);
        await a.SendAsync(new ClickNpc { Vid = guard.Vid }, ct);
        await server.FollowWarpAsync("curto1", a, "Curto1", ct);
        var manager = server.Services.GetRequiredService<DungeonManager>();
        var world = (World)server.World;
        await server.OnTheTickAsync(() => world.Copies.Should().ContainSingle());

        await server.FollowWarpAsync("curto1", a, "Curto1", ct, TimeSpan.FromSeconds(40));

        var player = (PlayerEntity)server.Player("Curto1");
        player.CopyPlace.Should().BeNull();
        await server.OnTheTickAsync(() => player.SpawnedOn.Should().BeSameAs(server.World.GetMapByName(TestServer.MapName)));
        await UntilAsync(server, () => world.Copies.Count == 0 && world.PlaceCount == 0, "the copy gone", ct);
        (await OnTheTickAsync(server, () => manager.OwedCharacters.Count)).Should().Be(0);
    }
}
