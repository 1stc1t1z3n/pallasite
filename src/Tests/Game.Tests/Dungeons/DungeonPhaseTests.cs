using AwesomeAssertions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Pallasite;
using Pallasite.API.Game.World;
using Pallasite.Game.Services;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Packets;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Players;
using Pallasite.Game;
using Pallasite.Game.Dungeons;
using Pallasite.Game.Extensions;
using Pallasite.Game.World;
using Pallasite.Game.World.Entities;
using Pallasite.Tests;

namespace Game.Tests;

/// <summary>DG-05: the phases of a dungeon, its three ends, the floors, the deaths, the percent of experience and the monsters that drop nothing</summary>
public sealed partial class DungeonPhaseTests : IDisposable
{
    private const string Head = """
        { "id": "cave", "map": "test_map",
          "entry": { "npc": 9000, "minLevel": 5, "maxLevel": 50, "minPlayers": 1, "maxPlayers": 4, "x": 500, "y": 500 },
          "exit": { "map": "test_map", "x": 600, "y": 600 },
        """;

    /// <summary>Group 7: a leader and three members, four monsters for each time it is put</summary>
    private static ISpawnGroupProvider Groups()
    {
        var provider = Substitute.For<ISpawnGroupProvider>();
        provider.GetSpawnGroupsAsync().Returns(Task.FromResult<IEnumerable<SpawnGroup>>(
            [new SpawnGroup { Id = 7, Leader = 42, Members = [new SpawnMember { Id = 42 }, new SpawnMember { Id = 42 }, new SpawnMember { Id = 42 }] }]));
        provider.GetSpawnGroupCollectionsAsync().Returns(Task.FromResult<IEnumerable<SpawnGroupCollection>>([]));
        return provider;
    }

    private readonly TickWorld _tick;
    private Func<Coordinates, EMapAttributes>? _ground; // a wall a test puts up: none until it does
    private uint _nextId = 700;

    // some tests make a copy for each of many seeds and keep them all: more than the 30 of Game:Dungeons:MaxCopies
    public DungeonPhaseTests()
    {
        _tick = new(0, 0, groups: Groups(), items: Protos(), ground: c => _ground?.Invoke(c) ?? EMapAttributes.NONE);
        _tick.Get<IOptions<GameOptions>>().Value.Dungeons.MaxCopies = 1_000;
    }

    public void Dispose() => _tick.Dispose();

    /// <summary>Validates: a fault stops the start</summary>
    private void Validated(DungeonManager manager)
    {
        manager.Validate(_tick.World);
    }

    private static string File(string rest) => Head + rest + "}";

    private static string Spawn(int count, int x = 500, int y = 500) => $"{{ \"monster\": 42, \"x\": {x}, \"y\": {y}, \"count\": {count} }}";

    private (DungeonRun Run, Map Copy) Make(string json, int seed = 1, TimeSpan? noAct = null, int workPercent = 1, int phaseActs = 1, int most = DungeonFile.MaxMonstersAtOnce, Random? dice = null)
    {
        var file = DungeonFile.Parse("cave.json", json);
        var copy = _tick.World.MakeCopy("test_map", 1) ??
                   throw new InvalidOperationException("no copy was made: see Game:Dungeons:MaxCopies and MaxWaitingPerOwner");
        var run = new DungeonRun(copy, file, _tick.Now, Guid.NewGuid(), _tick.World, dice ?? new Random(seed), TimeSpan.FromSeconds(60), noAct) { WorkPercent = workPercent, PhaseActs = phaseActs, MostAtOnce = most };
        copy.Rules = run;
        return (run, copy);
    }

    private PlayerEntity Player(Map copy, int level = 10, uint? id = null, bool enter = true)
    {
        var data = new PlayerData
        {
            Id = id ?? _nextId++, Name = $"F{_nextId}", PlayerClass = EPlayerClassGendered.NINJA_FEMALE, PositionX = 40_000, PositionY = 40_000
        };
        var connection = new FakeConnection(_tick.Get<IServerBase>()) { Packets = [] };
#pragma warning disable CA2000 // the world owns it
        var player = ActivatorUtilities.CreateInstance<PlayerEntity>(_tick.Get<IServiceProvider>(), _tick.World, data, connection);
#pragma warning restore CA2000
        connection.Player = player;
        player.SetPoint(EPoint.LEVEL, (uint)level);
        if (enter) _tick.World.Enter(data.Id, copy, Corner(copy, 500, 500), (40_000, 40_000));
        _tick.World.SpawnEntity(player);
        _tick.Tick();
        return player;
    }

    private static (int X, int Y) Corner(Map map, int x, int y) => DungeonManager.Corner(map, x, y);

    /// <summary>One tick that ends with the rules, as <c>DungeonManager.Update</c> does</summary>
    private bool Step(DungeonRun run, double ms = 100)
    {
        var closed = false;
        _tick.Tick(ms, ctx => closed = run.Step(ctx));
        return closed;
    }

    private static void Kill(DungeonRun run, int count)
    {
        foreach (var monster in run.AliveMonsters.Take(count).ToList()) monster.Die();
    }

    [Fact]
    public void AMonsterThatLeavesTheMapAlive_IsNotWaitedFor_AndIsNoKill()
    {
        var (run, copy) = Make(File($$""" "timeLimitSeconds": 600, "phases": [ { "at": { "x": 500, "y": 500 }, "spawn": [ {{Spawn(1)}} ], "until": { "killed": "all" } } ] """));
        Player(copy).SpawnedOn = copy;
        Step(run, 100);
        Step(run, 100);
        var helper = copy.SpawnMonster(42, 500, 500)!;
        run.Called(helper);
        run.Alive.Should().Be(2);

        copy.DespawnEntity(helper);
        _tick.Tick();

        (run.Alive, run.Kills).Should().Be((1, 0));
    }

    [Fact]
    public void AFileWithPhases_IsRead_AndAWrongOneStopsTheStart()
    {
        var file = DungeonFile.Parse("cave.json", File($$"""
            "timeLimitSeconds": 600, "deaths": 3, "experiencePercent": 300, "noDrops": [42],
            "phases": [ { "at": { "x": 500, "y": 500 }, "spawn": [ {{Spawn(4)}} ], "until": { "killed": "all" }, "restSeconds": 30 },
                        { "at": { "x": 520, "y": 500 }, "waves": { "spawn": [ {{Spawn(2)}} ], "everySeconds": 40, "maxAlive": 60 }, "until": { "kills": [10, 12] } } ]
            """));

        (file.Deaths, file.ExperiencePercent).Should().Be((3, 300));
        file.NoDrops.Should().Equal(42u);
        file.PhaseList.Should().HaveCount(2);
        file.PhaseList[0].Until.Kind.Should().Be(PhaseEnd.EndKind.All);
        file.PhaseList[1].Until.Kind.Should().Be(PhaseEnd.EndKind.Kills);

        foreach (var bad in new[]
                 {
                     """ "phases": [ { "at": { "x": 1, "y": 1 }, "spawn": [ { "monster": 42, "x": 1, "y": 1 } ], "until": { "killed": "none" } } ] """,
                     """ "phases": [ { "at": { "x": 1, "y": 1 }, "waves": { "spawn": [ { "monster": 42, "x": 1, "y": 1 } ], "everySeconds": 10, "maxAlive": 5 }, "until": { "killed": "all" } } ] """,
                     """ "phases": [ { "at": { "x": 1, "y": 1 }, "spawn": [ { "monster": 42, "x": 1, "y": 1, "count": 61 } ], "until": { "killed": "all" } } ] """,
                     """ "phases": [ { "at": { "x": 1, "y": 1 }, "spawn": [ { "monster": 42, "x": 1, "y": 1 } ], "until": { "killed": 77 } } ] """,
                     """ "phases": [ { "at": { "x": 1, "y": 1 }, "spawn": [ { "monster": 42, "x": 1, "y": 1 } ], "until": { "kills": [5, 2] } } ] """,
                     """ "deaths": 99 """,
                     """ "phases": [ { "at": { "x": 1, "y": 1 }, "restSeconds": 60, "goOn": { "npc": 50, "x": 1, "y": 1, "takes": { "item": 1, "from": "leader" } } }, { "at": { "x": 1, "y": 1 }, "spawn": [ { "monster": 42, "x": 1, "y": 1 } ], "until": { "killed": "all" } } ] """,
                     """ "experiencePercent": 0 """,
                     """ "rises": { "42": 43, "43": 44 } """,
                     """ "rises": { "dog": 43 } """,
                     """ "rises": { "42": 43 }, "phases": [ { "at": { "x": 1, "y": 1 }, "spawn": [ { "monster": 42, "x": 1, "y": 1 } ], "keys": [ { "item": 1, "from": [42], "everyKills": [1, 1] } ], "until": { "used": { "item": 1 } } } ] """,
                     """ "rises": { "42": 43 }, "phases": [ { "at": { "x": 1, "y": 1 }, "spawn": [ { "monster": 42, "x": 1, "y": 1 } ], "until": { "killed": 42 } } ] """,
                 })
        {
            var act = () => DungeonFile.Parse("cave.json", File(" \"timeLimitSeconds\": 600, " + bad));
            act.Should().Throw<FatalLoadException>().Which.Message.Should().Contain("dungeons/cave.json");
        }
    }

    [Fact]
    public void KilledAll_EndsAtTheLastKill_NotBefore_AndTheNextPhaseBeginsAfterTheRest()
    {
        var (run, copy) = Make(File($$"""
            "timeLimitSeconds": 600,
            "phases": [ { "at": { "x": 500, "y": 500 }, "spawn": [ {{Spawn(3)}} ], "until": { "killed": "all" }, "restSeconds": 5 },
                        { "at": { "x": 500, "y": 500 }, "spawn": [ {{Spawn(1)}} ], "until": { "killed": "all" } } ]
            """));
        Player(copy);

        Step(run);
        run.Phase.Should().Be(0);
        run.Alive.Should().Be(3);
        Kill(run, 2);
        Step(run);
        run.Now.Should().Be(DungeonRun.Stage.Fighting, "one is still alive");
        Kill(run, 1);
        Step(run);
        run.Now.Should().Be(DungeonRun.Stage.Resting);
        Step(run, 4_000);
        run.Phase.Should().Be(0, "the rest is 5 s");
        Step(run, 1_500);
        (run.Phase, run.Now, run.Alive).Should().Be((1, DungeonRun.Stage.Fighting, 1));
    }

    [Fact]
    public void KillsBetweenNAndM_IsDrawnWhenThePhaseBegins_AndEndsAtThatKill()
    {
        var (run, copy) = Make(File($$"""
            "timeLimitSeconds": 600,
            "phases": [ { "at": { "x": 500, "y": 500 }, "waves": { "spawn": [ {{Spawn(1)}} ], "everySeconds": 5, "maxAlive": 60 }, "until": { "kills": [3, 3] } } ]
            """));
        Player(copy);
        Step(run);
        for (var i = 0; i < 3; i++) Step(run, 5_100); // three waves
        run.Alive.Should().Be(3);

        Kill(run, 2);
        Step(run);
        run.Now.Should().Be(DungeonRun.Stage.Fighting, "at one kill less nothing ends");
        Kill(run, 1);
        Step(run);
        run.Now.Should().Be(DungeonRun.Stage.Won, "the third kill ends the only phase");
    }

    [Fact]
    public void TheLastKillAndTheEndOfTime_InOneTick_AreAWin()
    {
        var (run, copy) = Make(File($$"""
            "timeLimitSeconds": 10,
            "phases": [ { "at": { "x": 500, "y": 500 }, "spawn": [ {{Spawn(1)}} ], "until": { "killed": "all" } } ]
            """));
        Player(copy);
        Step(run);
        Kill(run, 1);

        var closed = Step(run, 11_000); // the kill is noted and the clock is past the limit in the same tick

        run.Now.Should().Be(DungeonRun.Stage.Won);
        closed.Should().BeFalse();
        copy.Closing.Should().BeFalse("the win has its own time");
        Step(run, 61_000).Should().BeTrue("a minute after the win everybody is sent out");
        copy.Closing.Should().BeTrue();
    }

    [Fact]
    public void TheClockClosesTheCopy_WhenNothingWasWon()
    {
        var (run, copy) = Make(File($$"""
            "timeLimitSeconds": 10,
            "phases": [ { "at": { "x": 500, "y": 500 }, "spawn": [ {{Spawn(1)}} ], "until": { "killed": "all" } } ]
            """));
        Player(copy);

        Step(run, 11_000).Should().BeTrue();
        copy.Closing.Should().BeTrue();
    }

    [Fact]
    public void ANewFloor_PutsWhoIsThereAtItsStart_StandsTheDeadUp_AndSetsTheEntryOfWhoIsAbsent()
    {
        var (run, copy) = Make(File($$"""
            "timeLimitSeconds": 600, "deaths": 3,
            "phases": [ { "at": { "x": 500, "y": 500 }, "spawn": [ {{Spawn(1)}} ], "until": { "killed": "all" } },
                        { "at": { "x": 450, "y": 450 }, "spawn": [ {{Spawn(1, 450, 450)}} ], "until": { "killed": "all" } } ]
            """));
        var alive = Player(copy);
        var dead = Player(copy);
        var absent = Player(copy);
        var third = Player(copy);
        Step(run);
        dead.Die();
        _tick.World.DespawnEntity(absent); // not in the world, the place stays
        Kill(run, 1);

        Step(run); // the phase ends
        Step(run); // the rest is 0: the next floor

        var floor = Corner(copy, 450, 450);
        (alive.PositionX, alive.PositionY).Should().Be(floor);
        (dead.PositionX, dead.PositionY).Should().Be(floor);
        dead.Dead.Should().BeFalse("he stands up on the new floor: one death was counted, three are allowed");
        _tick.World.PlaceOf(absent.Player.Id)!.Entry.Should().Be(floor, "he comes back to the start of the floor");
        _tick.World.PlaceOf(alive.Player.Id)!.Entry.Should().Be(floor);
        third.Should().NotBeNull();
    }

    [Fact]
    public void TheThirdDeath_RefusesRestartingHere_AndLeavingStaysAllowed()
    {
        var (run, copy) = Make(File("""
            "timeLimitSeconds": 600, "deaths": 3,
            "phases": [ { "at": { "x": 500, "y": 500 }, "spawn": [ { "monster": 42, "x": 500, "y": 500 } ], "until": { "killed": "all" } } ]
            """));
        var player = Player(copy);
        Step(run);

        for (var death = 1; death <= 3; death++)
        {
            player.Die();
            run.DeathsOf(player.Player.Id).Should().Be(death);
            if (death < 3)
            {
                player.Restart.HereAllowed.Should().BeTrue();
                player.Restart.Here.Should().Be(Corner(copy, 500, 500));
                _tick.Tick(11_000); // the wait of the restart
                player.Respawn(false);
                player.Dead.Should().BeFalse();
            }
        }

        player.Restart.HereAllowed.Should().BeFalse("out of deaths");
        _tick.Tick(11_000);
        player.Respawn(false);
        player.Dead.Should().BeTrue("he lies there");
        player.LeaveCopy().Should().BeTrue("and can still leave");
    }

    [Fact]
    public void WithNoDeathsLimit_NobodyIsRefused()
    {
        var (run, copy) = Make(File("""
            "timeLimitSeconds": 600,
            "phases": [ { "at": { "x": 500, "y": 500 }, "spawn": [ { "monster": 42, "x": 500, "y": 500 } ], "until": { "killed": "all" } } ]
            """));
        var player = Player(copy);
        for (var i = 0; i < 10; i++) run.PlayerDied(player);

        _tick.World.PlaceOf(player.Player.Id)!.Restart!.Value.HereAllowed.Should().BeTrue();
    }

    [Fact]
    public void ThePercentOfExperience_ScalesWhatAKillGives()
    {
        var (run, copy) = Make(File("\"timeLimitSeconds\": 600, \"experiencePercent\": 300"));
        var player = Player(copy);
        var monster = copy.SpawnMonster(42, 500, 500)!;
        _tick.Tick(); // the map takes it in
        copy.Rules = null;
        var plain = player.ScaleAndCapExperience(1000, monster);
        copy.Rules = run;

        player.ScaleAndCapExperience(1000, monster).Should().Be(plain * 3);
        run.ExperiencePercentOf(copy.SpawnMonster(42, 500, 500)!).Should().Be(300);
    }

    [Fact]
    public void AMonsterOfNoDrops_LeavesNothing_AndOneOfAnotherVnumDoes()
    {
        var (run, copy) = Make(File("\"timeLimitSeconds\": 600, \"noDrops\": [42]"));
        var (a, b) = (copy.SpawnMonster(42, 500, 500)!, copy.SpawnMonster(43, 500, 500)!);

        run.NoDrops(a).Should().BeTrue();
        run.NoDrops(b).Should().BeFalse();
    }

    [Fact]
    public void AGroupCountsAllItsMonsters_AtTheLimitItPasses_OneAboveItStopsTheStart()
    {
        DungeonRun.SizeOf(_tick.World, new PhaseSpawn(0, 1, 1, 15, 7)).Should().Be(60, "15 times a leader and three members");
        DungeonRun.SizeOf(_tick.World, new PhaseSpawn(0, 1, 1, 16, 7)).Should().Be(64);
        DungeonRun.SizeOf(_tick.World, new PhaseSpawn(42, 1, 1, 5)).Should().Be(5, "a lone monster counts one");

        void Check(int count)
        {
            var manager = _tick.Get<DungeonManager>();
            manager.Set([DungeonFile.Parse("cave.json", File($$"""
                "timeLimitSeconds": 600,
                "phases": [ { "at": { "x": 500, "y": 500 }, "spawn": [ { "group": 7, "x": 500, "y": 500, "count": {{count}} } ], "until": { "killed": "all" } } ]
                """))]);
            Validated(manager);
        }

        ((Action)(() => Check(15))).Should().NotThrow();
        ((Action)(() => Check(16))).Should().Throw<FatalLoadException>().Which.Message.Should().Contain("64");
    }

    [Fact]
    public void AWaveOfAGroup_WaitsForRoomForAllItsMonsters()
    {
        var (run, copy) = Make(File($$"""
            "timeLimitSeconds": 600,
            "phases": [ { "at": { "x": 500, "y": 500 }, "spawn": [ {{Spawn(5)}} ],
                          "waves": { "spawn": [ { "group": 7, "x": 500, "y": 500 } ], "everySeconds": 5, "maxAlive": 8 }, "until": { "kills": [1000, 1000] } } ]
            """));
        Player(copy);
        Step(run);
        run.Alive.Should().Be(5);

        Step(run, 5_500);
        run.Alive.Should().Be(5, "5 and a group of 4 are 9, more than 8: the wave waits");
        Kill(run, 1);
        Step(run, 100);

        run.Alive.Should().Be(8, "4 left and the group of 4 come");
    }

    [Fact]
    public void AtTheWin_OnlyWhoDidSomething_AndStillHasAPlaceAndDeaths_IsOwedThePrize()
    {
        var file = DungeonFile.Parse("cave.json", File($$"""
            "timeLimitSeconds": 600, "deaths": 1,
            "phases": [ { "at": { "x": 500, "y": 500 }, "spawn": [ {{Spawn(1)}} ], "until": { "killed": "all" } } ],
            "prize": { "perDay": 1, "yang": 10 }
            """));
        var manager = _tick.Get<DungeonManager>();
        manager.Set([file]);
        var (run, copy) = Make(File($$"""
            "timeLimitSeconds": 600, "deaths": 1,
            "phases": [ { "at": { "x": 500, "y": 500 }, "spawn": [ {{Spawn(1)}} ], "until": { "killed": "all" } } ],
            "prize": { "perDay": 1, "yang": 10 }
            """));
        run.OnWon = manager.Won;
        var (worked, idle, outOfDeaths, left) = (Player(copy), Player(copy), Player(copy), Player(copy));
        foreach (var p in new[] { worked, outOfDeaths, left }) p.Worked(1_000_000);
        run.PlayerDied(outOfDeaths); // the one death it has
        _tick.World.RemovePlace(left.Player.Id); // left the copy before the win
        Step(run);
        manager.OwedCharacters.Should().BeEmpty("nothing is owed before the win");

        Kill(run, 1);
        Step(run);

        run.Now.Should().Be(DungeonRun.Stage.Won);
        manager.OwedCharacters.Should().Equal([worked.Player.Id], "who did nothing, who left and who has no deaths left get neither the experience nor the prize");
        idle.CopyPlace.Should().NotBeNull();
    }

    /// <summary>One phase with one monster of 1000 life (a phase asks 10: 1 percent), won with <paramref name="work"/> done by one character: whether the prize is owed to him</summary>
    private bool OwedAfter(Action<PlayerEntity, MonsterEntity> work, int level = 10, int workPercent = 1, int phaseActs = 1)
    {
        var json = File($$"""
            "timeLimitSeconds": 600,
            "phases": [ { "at": { "x": 500, "y": 500 }, "spawn": [ {{Spawn(1)}} ], "until": { "killed": "all" } } ],
            "prize": { "perDay": 1, "yang": 10 }
            """);
        var manager = _tick.Get<DungeonManager>();
        manager.Set([DungeonFile.Parse("cave.json", json)]);
        var (run, copy) = Make(json, workPercent: workPercent, phaseActs: phaseActs);
        run.OnWon = manager.Won;
        var player = Player(copy, level);
        Step(run);
        work(player, run.AliveMonsters.First());
        Kill(run, 1);
        Step(run);
        run.Now.Should().Be(DungeonRun.Stage.Won);
        return manager.OwedCharacters.Contains(player.Player.Id);
    }

    // DG-10: these two were not tested by name; the code was right when the tests were written
    [Fact]
    public void ThePhaseBegins_WhenSixtySecondsPassWithAPlaceThatIsNotThere()
    {
        var json = File($$"""
            "timeLimitSeconds": 600,
            "phases": [ { "at": { "x": 500, "y": 500 }, "spawn": [ {{Spawn(1)}} ], "until": { "killed": "all" } } ]
            """);
        var (run, copy) = Make(json);
        Player(copy);
        _tick.World.Enter(9_999u, copy, Corner(copy, 500, 500), (40_000, 40_000)); // a place with nobody in the world

        Step(run, 30_000);
        run.Now.Should().Be(DungeonRun.Stage.Gathering, "somebody with a place is not here yet");
        Step(run, 31_000);

        run.Now.Should().Be(DungeonRun.Stage.Fighting, "60 seconds are the most it waits");
    }

    [Fact]
    public void TheStopOfTheServer_CountsTheWinsThatWereOwedAndNotCounted()
    {
        var json = File($$"""
            "timeLimitSeconds": 600,
            "phases": [ { "at": { "x": 500, "y": 500 }, "spawn": [ {{Spawn(1)}} ], "until": { "killed": "all" } } ],
            "prize": { "perDay": 1, "yang": 10 }
            """);
        var manager = _tick.Get<DungeonManager>();
        manager.Set([DungeonFile.Parse("cave.json", json)]);
        var (run, copy) = Make(json);
        run.OnWon = manager.Won;
        var player = Player(copy);
        Step(run);
        player.Worked(1_000_000);
        Kill(run, 1);
        Step(run);

        manager.OwedCharacters.Should().Equal([player.Player.Id]);
        manager.Stop().Should().Be(1, "the list lives in memory: the stop says what it loses");
    }

    [Fact]
    public void ATapOnAMonster_DoesNotEarnThePrize_ButAShareOfItsLifeDoes()
    {
        OwedAfter((p, _) => p.Worked(9)).Should().BeFalse("9 of 1000 is under the 1 percent a phase asks");
        OwedAfter((p, _) => p.Worked(10)).Should().BeTrue("10 of 1000 is the share");
    }

    [Fact]
    public void AHitOnTheMonster_WithNoWorkBeyondTheTap_IsNotEnough_ARealHitIs()
    {
        OwedAfter((p, m) => { p.Acted(); m.Damage(p, EDamageType.NORMAL, 1); }).Should().BeFalse("one point of damage is a tap");
        OwedAfter((p, m) => m.Damage(p, EDamageType.NORMAL, 100)).Should().BeTrue("a tenth of its life");
    }

    [Fact]
    public void WhoHoldsTheBlows_TakesPart_WithoutDealingDamage()
    {
        OwedAfter((p, m) => { p.Health = 1000; p.Damage(m, EDamageType.NORMAL, 100); }).Should().BeTrue("the damage the monsters dealt to him counts");
    }

    [Fact]
    public void AHealerOrABuffer_TakesPart_WithTwoCastsOnMembers_NotWithOne()
    {
        OwedAfter((p, _) => p.Cast()).Should().BeFalse("one cast is half of what a phase asks");
        OwedAfter((p, _) => { p.Cast(); p.Cast(); }).Should().BeTrue();
        OwedAfter((p, _) => p.Worked(40)).Should().BeTrue("life given back to members counts in points of life");
    }

    [Fact]
    public void ACastIsHalfTheShare_CountedInHalves_AnOddShareAndAShareOfOneIncluded()
    {
        // 0 percent: a phase asks 1 point, so a cast is half a point: two casts pass and one does not, with nothing rounded to 0
        OwedAfter((p, _) => p.Cast(), workPercent: 0).Should().BeFalse("half a point is not a point");
        OwedAfter((p, _) => { p.Cast(); p.Cast(); }, workPercent: 0).Should().BeTrue();
        // 1 percent of 1000 is 10: a cast and 5 points make 10 in halves (2 * 5 + 10 = 20)
        OwedAfter((p, _) => { p.Cast(); p.Worked(5); }).Should().BeTrue();
        OwedAfter((p, _) => { p.Cast(); p.Worked(4); }).Should().BeFalse();
    }

    [Fact]
    public void TheDamageTaken_CountsAtMostTheLifeTheVictimHad()
    {
        OwedAfter((p, m) =>
        {
            p.Health = 5; // a hit of 100 on 5 points of life is 5 points of work: under the 10 a phase asks
            p.Damage(m, EDamageType.NORMAL, 100);
        }).Should().BeFalse("5 points of life is all that the blow could take");
    }

    [Fact]
    public void ALowLevel_TakesPartWithTheSameShareAsAHighOne()
    {
        OwedAfter((p, _) => p.Worked(10), level: 5).Should().BeTrue();
        OwedAfter((p, _) => p.Worked(10), level: 50).Should().BeTrue();
    }

    private (DungeonManager Manager, DungeonRun Run, Map Copy, PlayerEntity Away) WonWithAnAbsent(string field = "")
    {
        var json = File(field + $$"""
            "timeLimitSeconds": 600,
            "phases": [ { "at": { "x": 500, "y": 500 }, "spawn": [ {{Spawn(1)}} ], "until": { "killed": "all" } } ],
            "prize": { "perDay": 1, "yang": 10 }
            """);
        var manager = _tick.Get<DungeonManager>();
        manager.Set([DungeonFile.Parse("cave.json", json)]);
        var (run, copy) = Make(json);
        run.OnWon = manager.Won;
        Player(copy);
        Step(run); // the phase begins with the one who is here
        var away = Player(copy);
        (_tick.World.PlaceOf(away.Player.Id)!.PhasesRan, _tick.World.PlaceOf(away.Player.Id)!.PhasesActed) = (1, 1); // he worked in the phase that ran, and logged out
        away.LeftTheGame = true;
        Kill(run, 1);
        Step(run);
        run.Now.Should().Be(DungeonRun.Stage.Won);
        return (manager, run, copy, away);
    }

    [Theory]
    [InlineData(1, 2, true)]   // half of the phases that ran: enough
    [InlineData(1, 3, false)]  // a third: not
    [InlineData(0, 2, false)]  // none: never, whatever the share
    [InlineData(3, 3, true)]
    public void ThePrizeAsksForActsInHalfOfThePhasesThatRan(int acted, int ran, bool owed)
    {
        const uint Who = 9_010;
        var json = File($$"""
            "timeLimitSeconds": 600,
            "phases": [ { "at": { "x": 500, "y": 500 }, "spawn": [ {{Spawn(1)}} ], "until": { "killed": "all" } } ],
            "prize": { "perDay": 1, "yang": 10 }
            """);
        var manager = _tick.Get<DungeonManager>();
        var (run, copy) = Make(json);
        _tick.World.Enter(Who, copy, Corner(copy, 500, 500), (40_000, 40_000));
        (_tick.World.PlaceOf(Who)!.PhasesRan, _tick.World.PlaceOf(Who)!.PhasesActed) = (ran, acted);

        manager.Won(run);

        manager.OwedCharacters.Contains(Who).Should().Be(owed);
    }

    [Fact]
    public void APhaseCountsForWhoHasEntered_AlsoWhileHeIsAway_SoComingBackForTheLastOneIsNotEnough()
    {
        var json = File($$"""
            "timeLimitSeconds": 600,
            "phases": [ { "at": { "x": 500, "y": 500 }, "spawn": [ {{Spawn(1)}} ], "until": { "killed": "all" }, "restSeconds": 5 },
                        { "at": { "x": 500, "y": 500 }, "spawn": [ {{Spawn(1)}} ], "until": { "killed": "all" }, "restSeconds": 5 },
                        { "at": { "x": 500, "y": 500 }, "spawn": [ {{Spawn(1)}} ], "until": { "killed": "all" } } ],
            "prize": { "perDay": 1, "yang": 10 }
            """);
        var manager = _tick.Get<DungeonManager>();
        manager.Set([DungeonFile.Parse("cave.json", json)]);
        var (run, copy) = Make(json);
        run.OnWon = manager.Won;
        var worker = Player(copy);
        var late = Player(copy);
        Step(run);
        worker.Worked(1_000_000);
        Kill(run, 1);
        Step(run); // phase 0 ends with both inside: late did nothing
        late.LeftTheGame = true; // away for the second phase
        Step(run, 5_100);
        worker.Worked(1_000_000);
        Kill(run, 1);
        Step(run);
        late.LeftTheGame = false; // back for the last one, where he works
        Step(run, 5_100);
        worker.Worked(1_000_000);
        late.Worked(1_000_000);
        Kill(run, 1);
        Step(run);

        run.Now.Should().Be(DungeonRun.Stage.Won);
        var place = _tick.World.PlaceOf(late.Player.Id)!;
        (place.PhasesRan, place.PhasesActed).Should().Be((3, 1), "the phase he was away for ran for him too");
        manager.OwedCharacters.Should().Equal([worker.Player.Id], "1 of 3 is not half");
    }

    [Fact]
    public void WhoCameInAndWasAwayAtTheEndOfEveryPhaseButTheLast_StillHasRunPhases_NotOneOfOne()
    {
        var json = File($$"""
            "timeLimitSeconds": 600,
            "phases": [ { "at": { "x": 500, "y": 500 }, "spawn": [ {{Spawn(1)}} ], "until": { "killed": "all" }, "restSeconds": 5 },
                        { "at": { "x": 500, "y": 500 }, "spawn": [ {{Spawn(1)}} ], "until": { "killed": "all" } } ],
            "prize": { "perDay": 1, "yang": 10 }
            """);
        var manager = _tick.Get<DungeonManager>();
        manager.Set([DungeonFile.Parse("cave.json", json)]);
        var (run, copy) = Make(json);
        run.OnWon = manager.Won;
        Player(copy);
        var sneaky = Player(copy); // appears in the copy at once
        sneaky.LeftTheGame = true; // and is away when the first phase ends
        Step(run);
        Kill(run, 1);
        Step(run);
        sneaky.LeftTheGame = false;
        Step(run, 5_100);
        sneaky.Worked(1_000_000);
        Kill(run, 1);
        Step(run);

        var place = _tick.World.PlaceOf(sneaky.Player.Id)!;
        (place.PhasesRan, place.PhasesActed).Should().Be((2, 1));
    }

    private const string LongFight = """
        "timeLimitSeconds": 3600,
        "phases": [ { "at": { "x": 500, "y": 500 }, "spawn": [ { "monster": 42, "x": 500, "y": 500 } ], "until": { "killed": "all" } } ]
        """;

    private static bool Told(PlayerEntity player, string start) =>
        ((FakeConnection)player.Connection).Packets!.OfType<ChatOutcoming>().Any(c => c.Message.StartsWith(start, StringComparison.Ordinal));

    [Fact]
    public void WhoDoesNotComeIn_IsWaitedFor60Seconds_AndThenThePhaseBegins()
    {
        var (run, _) = Make(File(LongFight));
        _tick.World.Enter(9_100, run.Copy, Corner(run.Copy, 500, 500), (40_000, 40_000)); // a place for somebody who never comes in

        Step(run, 59_000);
        run.Now.Should().Be(DungeonRun.Stage.Gathering, "59 s: still waiting");

        Step(run, 2_000);
        run.Now.Should().Be(DungeonRun.Stage.Fighting, "60 s: it begins without him");
    }

    [Fact]
    public void AFightNobodyActsIn_IsToldTwoMinutesBefore_AndTheCopyClosesAtTheLimit()
    {
        var (run, copy) = Make(File(LongFight), noAct: TimeSpan.FromSeconds(600));
        var player = Player(copy);
        Step(run);
        run.Now.Should().Be(DungeonRun.Stage.Fighting);

        Step(run, 400_000).Should().BeFalse();
        Told(player, "With no fighting").Should().BeFalse("not yet: 200 s are left");
        Step(run, 100_000).Should().BeFalse();
        Told(player, "With no fighting").Should().BeTrue("100 s are left: told");
        Step(run, 99_000).Should().BeFalse();
        Step(run, 2_000).Should().BeTrue("600 s with no act");

        copy.Closing.Should().BeTrue();
    }

    [Fact]
    public void AnAct_StartsTheCountOfIdleTimeAgain()
    {
        var (run, copy) = Make(File(LongFight), noAct: TimeSpan.FromSeconds(600));
        var player = Player(copy);
        Step(run);
        Step(run, 500_000);
        player.Acted();
        Step(run); // the act is read

        Step(run, 590_000).Should().BeFalse("590 s after the act: the count started again");
        Step(run, 20_000).Should().BeTrue();
    }

    [Fact]
    public void WithNoLimit_NobodyActingNeverClosesTheCopy()
    {
        var (run, copy) = Make(File(LongFight));
        Player(copy);
        Step(run);

        Step(run, 3_000_000).Should().BeFalse();
    }

    [Fact]
    public void APhaseWhereNoMonsterFindsGround_ClosesTheCopyWithAnErrorLine_AndIsNotAWin()
    {
        using var blocked = new TickWorld(0, 0, groups: Groups(), ground: _ => EMapAttributes.BLOCK);
        var file = DungeonFile.Parse("cave.json", File(LongFight));
        var copy = blocked.World.MakeCopy("test_map", 1)!;
        var run = new DungeonRun(copy, file, blocked.Now, Guid.NewGuid(), blocked.World, new Random(1), TimeSpan.FromSeconds(60));
        copy.Rules = run;
        var won = false;
        run.OnWon = _ => won = true;

        var closed = false;
        blocked.Tick(61_000, ctx => closed = run.Step(ctx)); // the gathering ends, the phase begins

        closed.Should().BeTrue();
        run.Broken.Should().Contain("no free ground");
        (copy.Closing, won, run.Now).Should().Be((true, false, DungeonRun.Stage.Fighting), "closed, never won");
    }

    [Fact]
    public void AtTheStop_EachWinThatWasOwedIsCounted_ForALine()
    {
        var (manager, _, _, _) = WonWithAnAbsent();

        manager.Stop().Should().Be(manager.OwedCharacters.Count).And.BeGreaterThan(0);
    }

    [Fact]
    public void ALoggedOutMember_BackInTheWaitIsCounted_AfterItNothingIsOwed()
    {
        var (manager, _, _, away) = WonWithAnAbsent();
        var Absent = away.Player.Id;
        manager.OwedCharacters.Should().Contain(Absent);
        _tick.Tick(160_000, ctx => manager.Update(ctx));
        manager.OwedCharacters.Should().Contain(Absent, "160 s after the win: the wait is the place's, 180");
        _tick.Tick(30_000, ctx => manager.Update(ctx));
        manager.OwedCharacters.Should().NotContain(Absent, "past the wait and away: dropped, with a line in the log");
    }

    [Fact]
    public void ALoggedOutMember_WhoComesBackInTheWait_IsAskedForTheCountAtOnce()
    {
        var (manager, _, _, away) = WonWithAnAbsent();
        var Absent = away.Player.Id;
        _tick.Tick(60_000, ctx => manager.Update(ctx));
        manager.OwedCharacters.Should().Contain(Absent);
        away.LeftTheGame = false; // back, 60 s after the win
        _tick.Tick(1_500, ctx => manager.Update(ctx));
        _tick.Tick(1_500, ctx => manager.Update(ctx));
        manager.OwedCharacters.Should().NotContain(Absent, "he is online and the count was asked for, long before the wait ends");
    }

    [Fact]
    public void AStepWithNothingToDo_AllocatesNothing_WithABossAndWavesOnTheField()
    {
        var (run, copy) = Make(File($$"""
            "timeLimitSeconds": 600,
            "phases": [ { "at": { "x": 500, "y": 500 }, "spawn": [ { "monster": 43, "x": 500, "y": 500 } ],
                          "waves": { "spawn": [ {{Spawn(1)}} ], "everySeconds": 600, "maxAlive": 1 }, "until": { "kills": [1000, 1000] } },
                        { "at": { "x": 500, "y": 500 }, "spawn": [ { "monster": 43, "x": 500, "y": 500 } ], "until": { "killed": 43 } } ]
            """));
        Player(copy);
        Step(run);
        for (var i = 0; i < 50; i++) Step(run); // warm: the jitter and the first calls allocate
        // the step alone is counted, inside a no GC region; the lowest of the runs is the answer (a GC beside it only adds)
        var allocated = long.MaxValue;
        AllocationProbe.Bytes(() =>
        {
            long sum = 0;
            for (var i = 0; i < 100; i++)
            {
                _tick.Tick(100, ctx =>
                {
                    var before = GC.GetAllocatedBytesForCurrentThread();
                    run.Step(ctx);
                    sum += GC.GetAllocatedBytesForCurrentThread() - before;
                });
            }

            allocated = Math.Min(allocated, sum);
        });

        allocated.Should().Be(0, "the step of a copy where nothing happens costs no garbage");
    }

    [Fact]
    public void AStepWithNothingToDo_AllocatesNothing_WithATrueOneAndAClockThatRuns()
    {
        var (run, copy) = Make(File($"\"timeLimitSeconds\": 3600, \"phases\": [ {Stones(", \"limitSeconds\": 3600")} ]"));
        Player(copy);
        Step(run);
        for (var i = 0; i < 50; i++) Step(run); // warm: the jitter and the first calls allocate
        // the step alone is counted, inside a no GC region; the lowest of the runs is the answer (a GC beside it only adds)
        var allocated = long.MaxValue;
        AllocationProbe.Bytes(() =>
        {
            long sum = 0;
            for (var i = 0; i < 100; i++)
            {
                _tick.Tick(100, ctx =>
                {
                    var before = GC.GetAllocatedBytesForCurrentThread();
                    run.Step(ctx);
                    sum += GC.GetAllocatedBytesForCurrentThread() - before;
                });
            }

            allocated = Math.Min(allocated, sum);
        });

        allocated.Should().Be(0, "the step of a copy where nothing happens costs no garbage");
    }

    [Fact]
    public void AStepWithNothingToDo_AllocatesNothing_WithALineThatWaitsToComeBack()
    {
        var (run, copy) = Make(File("\"timeLimitSeconds\": 3600, \"phases\": [ { \"at\": { \"x\": 500, \"y\": 500 }, \"spawn\": [ { \"monster\": 42, \"x\": 500, \"y\": 500, \"backAfterSeconds\": 3600 } ], \"limitSeconds\": 3600, \"until\": { \"kills\": [9, 9] } } ]"));
        Player(copy);
        Step(run);
        Kill(run, 1); // its line waits now
        for (var i = 0; i < 50; i++) Step(run); // warm: the jitter and the first calls allocate
        // the step alone is counted, inside a no GC region; the lowest of the runs is the answer (a GC beside it only adds)
        var allocated = long.MaxValue;
        AllocationProbe.Bytes(() =>
        {
            long sum = 0;
            for (var i = 0; i < 100; i++)
            {
                _tick.Tick(100, ctx =>
                {
                    var before = GC.GetAllocatedBytesForCurrentThread();
                    run.Step(ctx);
                    sum += GC.GetAllocatedBytesForCurrentThread() - before;
                });
            }

            allocated = Math.Min(allocated, sum);
        });

        allocated.Should().Be(0, "the step of a copy where nothing happens costs no garbage");
    }

    [Fact]
    public void TheMonstersOfWaves_CarryNothing_UnlessTheFileSaysSo()
    {
        foreach (var drops in new[] { false, true })
        {
            var (run, copy) = Make(File($$"""
                "timeLimitSeconds": 600,
                "phases": [ { "at": { "x": 500, "y": 500 }, "spawn": [ {{Spawn(1)}} ],
                              "waves": { "spawn": [ {{Spawn(1)}} ], "everySeconds": 5, "maxAlive": 60, "drops": {{(drops ? "true" : "false")}} }, "until": { "kills": [1000, 1000] } } ]
                """));
            Player(copy);
            Step(run);
            var first = run.AliveMonsters.Single();
            Step(run, 5_500);
            var wave = run.AliveMonsters.Single(m => m != first);

            run.NoDrops(first).Should().BeFalse("what the phase put is as every monster");
            run.NoDrops(wave).Should().Be(!drops);
            wave.Called.Should().BeTrue("a wave comes by the clock, with drops or not: a quest does not count its kills");
            wave.CalledOrEmpty.Should().BeTrue();
            first.Called.Should().BeFalse();
        }
    }

    [Fact]
    public void TheBossThatEndsAPhase_IsNotCalled_AndItsHelpIs()
    {
        var (run, copy) = Make(File($$"""
            "timeLimitSeconds": 600,
            "phases": [ { "at": { "x": 500, "y": 500 }, "spawn": [ {{Spawn(1)}} ], "until": { "killed": 42 } } ]
            """));
        Player(copy);
        Step(run);

        var boss = run.AliveMonsters.Single();

        boss.Called.Should().BeFalse("what a phase puts when it begins, the boss that ends it, is a kill a quest counts");
        boss.CalledOrEmpty.Should().BeFalse();
    }

    [Fact]
    public void TheMonstersOfWaves_GiveAQuarterOfTheExperience_UnlessTheFileSays()
    {
        foreach (var (extra, expected) in new[] { ("", 25), (", \"experiencePercent\": 60", 60) })
        {
            var (run, copy) = Make(File($$"""
                "timeLimitSeconds": 600, "experiencePercent": 200,
                "phases": [ { "at": { "x": 500, "y": 500 }, "spawn": [ {{Spawn(1)}} ],
                              "waves": { "spawn": [ {{Spawn(1)}} ], "everySeconds": 5, "maxAlive": 60{{extra}} }, "until": { "kills": [1000, 1000] } } ]
                """));
            Player(copy);
            Step(run);
            var first = run.AliveMonsters.Single();
            Step(run, 5_500);
            var wave = run.AliveMonsters.Single(m => m != first);

            run.ExperiencePercentOf(first).Should().Be(200, "what the phase put gives the percent of the dungeon");
            run.ExperiencePercentOf(wave).Should().Be(expected);
        }
    }

    /// <summary>
    /// A real death: Die runs (and takes the monster out of the run) before the experience is given, which asks the run again. What the
    /// player gains, with the level table of the server loaded (the test world has none, and then nothing is ever gained)
    /// </summary>
    private async Task<long> KillByDamageAsync(PlayerEntity player, MonsterEntity monster)
    {
        await ((ILoadable)_tick.Get<IExperienceManager>()).LoadAsync();
        var before = player.GetPoint(EPoint.EXPERIENCE);
        monster.Damage(player, EDamageType.NORMAL, 1_000_000);
        monster.Dead.Should().BeTrue();
        return player.GetPoint(EPoint.EXPERIENCE) - before;
    }

    [Fact]
    public async Task WhatAWaveGives_AQuarterOfTheSameMonsterInAPhaseWithNoWaves_IsDecidedAtTheDeathAsync()
    {
        var (run, copy) = Make(File($$"""
            "timeLimitSeconds": 600,
            "phases": [ { "at": { "x": 500, "y": 500 }, "spawn": [ {{Spawn(1)}} ],
                          "waves": { "spawn": [ {{Spawn(1)}} ], "everySeconds": 5, "maxAlive": 60 }, "until": { "kills": [1000, 1000] } } ]
            """));
        var player = Player(copy);
        Step(run);
        var plain = run.AliveMonsters.Single();
        Step(run, 5_500);
        var wave = run.AliveMonsters.Single(m => m != plain);
        _tick.Tick(); // the map takes them in: a monster has its map from then

        var whole = await KillByDamageAsync(player, plain);
        var fromAWave = await KillByDamageAsync(player, wave);

        whole.Should().BeGreaterThan(0, "the table is loaded: the kill gives experience");
        fromAWave.Should().Be(whole / 4);
        wave.NoLoot.Should().BeTrue();
    }

    [Fact]
    public async Task WhatABossCalls_GivesAQuarter_AtTheDeath_AndCarriesNothingAsync()
    {
        var (run, copy) = Make(File("""
            "timeLimitSeconds": 600,
            "phases": [ { "at": { "x": 500, "y": 500 }, "spawn": [ { "monster": 43, "x": 500, "y": 500 } ], "until": { "killed": 43 },
                          "thresholds": [ { "belowPercent": 50, "monster": 42, "count": 1 } ] } ]
            """));
        var player = Player(copy);
        Step(run);
        var boss = run.AliveMonsters.Single();
        _tick.Tick();
        boss.Health = boss.Proto.Hp * 40 / 100;
        boss.Damage(player, EDamageType.NORMAL, 1);
        Step(run);
        var called = run.AliveMonsters.Single(m => m != boss);
        _tick.Tick();
        var whole = await KillByDamageAsync(player, copy.SpawnMonster(42, 500, 500)!); // one of the same kind that the run did not put

        var fromACall = await KillByDamageAsync(player, called);

        whole.Should().BeGreaterThan(0);
        fromACall.Should().Be(whole / 4);
        called.NoLoot.Should().BeTrue();
    }

    [Fact]
    public void WhatABossCalls_IsNoKillInTheCountOfTheRun()
    {
        var (run, copy) = Make(File("""
            "timeLimitSeconds": 600,
            "phases": [ { "at": { "x": 500, "y": 500 }, "spawn": [ { "monster": 43, "x": 500, "y": 500 } ], "until": { "killed": 43 },
                          "thresholds": [ { "belowPercent": 50, "monster": 42, "count": 2 } ] } ]
            """));
        var player = Player(copy);
        Step(run);
        _tick.Tick();
        var boss = run.AliveMonsters.Single(m => m.Proto.Id == 43);
        boss.Health = boss.Proto.Hp * 40 / 100;
        boss.Damage(player, EDamageType.NORMAL, 1);
        Step(run);
        var called = run.AliveMonsters.Where(m => m.NoLoot).ToList();
        called.Should().HaveCount(2);

        foreach (var monster in called) monster.Die();
        Step(run);

        run.Kills.Should().Be(0, "the monsters that the boss called are no kills");
    }

    [Fact]
    public async Task ABossThatStandsAgainAsAnother_KeepsThePhaseOpen_UntilThatOneFallsAsync()
    {
        var (run, copy) = Make(File($$"""
            "timeLimitSeconds": 600,
            "phases": [ { "at": { "x": 500, "y": 500 }, "spawn": [ {{Spawn(1)}} ], "until": { "killed": "all" } } ]
            """));
        var player = Player(copy);
        Step(run);
        var first = run.AliveMonsters.Single();
        _tick.Tick();
        first.Proto.ResurrectionId = 43;

        await KillByDamageAsync(player, first);
        Step(run);

        var next = run.AliveMonsters.Should().ContainSingle().Which;
        (next.Proto.Id, run.Kills).Should().Be((43u, 1));
        await KillByDamageAsync(player, next);
        Step(run);
        (run.AliveMonsters.Count(), run.Kills, run.PhasesOver).Should().Be((0, 2, 1)); // both deaths are kills of a phase that counts them
    }

    [Fact]
    public void ARevivedMonster_KeepsItsPlaceOnTheSpawnLine_AndCountsForNoKill()
    {
        var (run, copy) = Make(File("""
            "timeLimitSeconds": 600,
            "phases": [ { "at": { "x": 500, "y": 500 }, "spawn": [ { "group": 7, "x": 500, "y": 500, "backAfterSeconds": 5 } ], "until": { "kills": [100, 100] }, "limitSeconds": 600 } ]
            """));
        var player = Player(copy);
        Step(run);
        _tick.Tick();
        var all = run.AliveMonsters.ToList();
        var first = all[0];
        (first.Proto.AiFlag, first.Proto.RevivePoint) = (Pallasite.API.Game.Types.Monsters.EAiFlags.REVIVE, 100); // one row for all four
        first.Damage(player, EDamageType.NORMAL, 1_000_000);
        for (var i = 0; i < 9; i++) _tick.ServerTick(500);
        Step(run);
        var back = run.AliveMonsters.Except(all).Single();
        first.Proto.RevivePoint = 0; // the others stay down

        foreach (var monster in all.Where(m => m != first)) monster.Die();
        for (var i = 0; i < 16; i++) Step(run, 1_000);

        run.AliveMonsters.Should().Equal([back], "the line does not come back while the revived one stands");
        back.Damage(player, EDamageType.NORMAL, 1_000_000);
        Step(run);
        run.Kills.Should().Be(4, "the second death is no kill");
    }

    [Fact]
    public void APhaseThatCouldNeverEnd_StopsTheStart()
    {
        void Check(string phase)
        {
            var manager = _tick.Get<DungeonManager>();
            manager.Set([DungeonFile.Parse("cave.json", File($"\"timeLimitSeconds\": 600, \"phases\": [ {phase} ]"))]);
            Validated(manager);
        }

        ((Action)(() => Check($$"""{ "at": { "x": 500, "y": 500 }, "spawn": [ {{Spawn(3)}} ], "waves": { "spawn": [ {{Spawn(5)}} ], "everySeconds": 5, "maxAlive": 4 }, "until": { "kills": [10, 10] } }"""))).Should().Throw<FatalLoadException>().Which.Message.Should().Contain("no wave would ever come");
        ((Action)(() => Check($$"""{ "at": { "x": 500, "y": 500 }, "spawn": [ {{Spawn(3)}} ], "waves": { "spawn": [ {{Spawn(5)}} ], "everySeconds": 5, "maxAlive": 5 }, "until": { "kills": [10, 10] } }"""))).Should().NotThrow();
        ((Action)(() => Check($$"""{ "at": { "x": 500, "y": 500 }, "spawn": [ {{Spawn(3)}} ], "until": { "kills": [2, 4] } }"""))).Should().Throw<FatalLoadException>().Which.Message.Should().Contain("could never end");
        ((Action)(() => Check($$"""{ "at": { "x": 500, "y": 500 }, "spawn": [ {{Spawn(3)}} ], "until": { "kills": [2, 3] } }"""))).Should().NotThrow();
    }

    [Fact]
    public void AFloorChange_DoesNotMoveWhoHasAWarpPending()
    {
        var (run, copy) = Make(File($$"""
            "timeLimitSeconds": 600,
            "phases": [ { "at": { "x": 500, "y": 500 }, "spawn": [ {{Spawn(1)}} ], "until": { "killed": "all" } },
                        { "at": { "x": 450, "y": 450 }, "spawn": [ {{Spawn(1)}} ], "until": { "killed": "all" } } ]
            """));
        var player = Player(copy);
        Step(run);
        var (x, y) = (player.PositionX, player.PositionY);
        typeof(PlayerEntity).GetProperty("WarpTo", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetSetMethod(true)!.Invoke(player, [((int X, int Y)?)(1, 1)]); // a warp on its way
        Kill(run, 1);

        Step(run);
        Step(run);

        (player.PositionX, player.PositionY).Should().Be((x, y), "it is leaving: the new floor does not take it");
    }

    [Fact]
    public void AThresholdThatCallsAGroup_CallsItCountTimes()
    {
        var (run, _) = Make(File($$"""
            "timeLimitSeconds": 600,
            "phases": [ { "at": { "x": 500, "y": 500 }, "spawn": [ { "monster": 43, "x": 500, "y": 500 } ], "until": { "killed": 43 },
                          "thresholds": [ { "belowPercent": 50, "group": 7, "count": 2 } ] } ]
            """));
        var player = Player(run.Copy);
        Step(run);
        var boss = run.AliveMonsters.Single();
        _tick.Tick();
        boss.Health = boss.Proto.Hp * 40 / 100;
        boss.Damage(player, EDamageType.NORMAL, 1);

        Step(run);

        run.Alive.Should().Be(1 + 2 * 4, "two times a leader and three members");
    }

    [Fact]
    public void AThreshold_AtItsEdge_CallsBelowAndNotAt()
    {
        // belowPercent 50: the life in whole percent, rounded down, under 50: 49 calls, 50 does not
        var (run, _, boss, player) = Boss();
        boss.Health = boss.Proto.Hp;
        boss.Damage(player, EDamageType.NORMAL, (int)boss.Proto.Hp * 50 / 100);
        boss.HealthPercentage.Should().Be(50);
        Step(run);
        run.Alive.Should().Be(1 + 1, "50 % is not below 50: only the 75 called");

        boss.Damage(player, EDamageType.NORMAL, 1);
        boss.HealthPercentage.Should().Be(49);
        Step(run);
        run.Alive.Should().Be(1 + 1 + 2, "49 % is below 50");
    }

    [Fact]
    public void WhatABossCalls_TogetherWithThePhase_IsInsideTheLimit_AndItNeverCallsItsOwnKind()
    {
        var own = () => DungeonFile.Parse("cave.json", File("""
            "timeLimitSeconds": 600,
            "phases": [ { "at": { "x": 1, "y": 1 }, "spawn": [ { "monster": 42, "x": 1, "y": 1 } ], "until": { "killed": 42 }, "thresholds": [ { "belowPercent": 50, "monster": 42 } ] } ]
            """));
        own.Should().Throw<FatalLoadException>().Which.Message.Should().Contain("own kind");

        var manager = _tick.Get<DungeonManager>();
        manager.Set([DungeonFile.Parse("cave.json", File("""
            "timeLimitSeconds": 600,
            "phases": [ { "at": { "x": 500, "y": 500 }, "spawn": [ { "monster": 43, "x": 500, "y": 500 }, { "monster": 42, "x": 500, "y": 500, "count": 30 } ], "until": { "killed": 43 },
                          "thresholds": [ { "belowPercent": 75, "monster": 42, "count": 15 }, { "belowPercent": 50, "monster": 42, "count": 15 } ] } ]
            """))]);
        ((Action)(() => Validated(manager))).Should().Throw<FatalLoadException>().Which.Message.Should().Contain("61");
        manager.Set([DungeonFile.Parse("cave.json", File("""
            "timeLimitSeconds": 600,
            "phases": [ { "at": { "x": 500, "y": 500 }, "spawn": [ { "monster": 43, "x": 500, "y": 500 }, { "monster": 42, "x": 500, "y": 500, "count": 30 } ], "until": { "killed": 43 },
                          "thresholds": [ { "belowPercent": 75, "monster": 42, "count": 14 }, { "belowPercent": 50, "monster": 42, "count": 15 } ] } ]
            """))]);
        ((Action)(() => Validated(manager))).Should().NotThrow("1 + 30 + 29 = 60");
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(2, true)]
    public async Task WhoLeftDead_WithNoDeathsLeft_GoesToTheExit_AndWithSomeStaysAtTheEntryAsync(int deaths, bool keepsThePlace)
    {
        var (run, copy) = Make(File($"\"timeLimitSeconds\": 600, \"deaths\": {deaths}"));
        var player = Player(copy);
        _tick.World.PlaceOf(player.Player.Id).Should().NotBeNull();
        run.MayComeBack(player).Should().BeTrue("no death yet");

        player.Die(); // what the logout leaves: the place knows, in memory, since a dead player is saved alive
        await _tick.World.PutAtTheEntryAsync(player);

        (_tick.World.PlaceOf(player.Player.Id) is not null).Should().Be(keepsThePlace);
    }

    [Fact]
    public async Task WhoLeftStanding_KeepsThePlace_EvenWithNoDeathsLeftAsync()
    {
        var (run, copy) = Make(File("\"timeLimitSeconds\": 600, \"deaths\": 1"));
        var player = Player(copy);
        run.PlayerDied(player); // the death was counted, but this player stands: the place has no death in it

        await _tick.World.PutAtTheEntryAsync(player);

        _tick.World.PlaceOf(player.Player.Id).Should().NotBeNull();
    }

    [Fact]
    public void ANewFloor_RightAfterADeath_StandsThePlayerUp_WhateverTheWaitOfTheRestart()
    {
        var (run, copy) = Make(File($$"""
            "timeLimitSeconds": 600, "deaths": 3,
            "phases": [ { "at": { "x": 500, "y": 500 }, "spawn": [ {{Spawn(1)}} ], "until": { "killed": "all" } },
                        { "at": { "x": 450, "y": 450 }, "spawn": [ {{Spawn(1)}} ], "until": { "killed": "all" } } ]
            """));
        var player = Player(copy);
        Step(run);
        player.Die();
        Kill(run, 1);

        Step(run);
        Step(run);

        player.Dead.Should().BeFalse("the server stood it up: no wait, no rule of the restart");
    }

    [Fact]
    public void AFloorChange_ShowsThePlayerAgain_AndClosesWhatHadOpen()
    {
        var (run, copy) = Make(File($$"""
            "timeLimitSeconds": 600,
            "phases": [ { "at": { "x": 500, "y": 500 }, "spawn": [ {{Spawn(1)}} ], "until": { "killed": "all" } },
                        { "at": { "x": 450, "y": 450 }, "spawn": [ {{Spawn(1)}} ], "until": { "killed": "all" } } ]
            """));
        var player = Player(copy);
        Step(run);
        Kill(run, 1);
        var sent = ((FakeConnection)player.Connection).Packets!.Count;

        Step(run);
        Step(run);

        ((FakeConnection)player.Connection).Packets!.Skip(sent).OfType<Pallasite.API.Packets.RemoveCharacter>().Should().NotBeEmpty("the client is shown the new place");
    }

    [Fact]
    public void AStepToRestartInACopyWithNoRules_DoesNotMoveToTheCorner()
    {
        var (_, copy) = Make(File("\"timeLimitSeconds\": 600"));
        var player = Player(copy);
        copy.Rules = null;
        var (x, y) = (player.PositionX, player.PositionY);
        player.Die();

        player.Respawn(false);

        (player.PositionX, player.PositionY).Should().Be((x, y));
    }

    [Fact]
    public void WavesWait_WhileTheFieldIsFull_AndComeWhenThereIsRoom()
    {
        var (run, copy) = Make(File($$"""
            "timeLimitSeconds": 600,
            "phases": [ { "at": { "x": 500, "y": 500 }, "spawn": [ {{Spawn(40)}} ],
                          "waves": { "spawn": [ {{Spawn(30)}} ], "everySeconds": 5, "maxAlive": 60 }, "until": { "kills": [1000, 1000] } } ]
            """));
        Player(copy);
        Step(run);
        var first = run.Alive;
        first.Should().BeGreaterThan(30);

        Step(run, 5_500);
        run.Alive.Should().Be(first, "40 and 30 are more than 60: the wave waits");
        Kill(run, 15);
        Step(run, 100);

        run.Alive.Should().BeGreaterThan(first - 15, "now there is room and the wave comes");
    }

    [Fact]
    public void ARunThatEnds_LetsTheManagerDropIt_AndTheMapGoesBackToAsNormalOne()
    {
        var (_, copy) = Make(File("\"timeLimitSeconds\": 600"));

        copy.Rules.Should().NotBeNull();
        var normal = _tick.World.GetMapByName("test_map") as Map;
        normal!.Rules.Should().BeNull("only the copy has rules: the shared map is a normal one");
    }

    private const string BossFile = """
        "timeLimitSeconds": 600,
        "phases": [ { "at": { "x": 500, "y": 500 }, "spawn": [ { "monster": 43, "x": 500, "y": 500 } ], "until": { "killed": 43 },
                      "thresholds": [ { "belowPercent": 75, "monster": 42 }, { "belowPercent": 50, "monster": 42, "count": 2 }, { "belowPercent": 25, "monster": 42 } ] } ]
        """;

    private (DungeonRun Run, Map Copy, MonsterEntity Boss, PlayerEntity Player) Boss()
    {
        var (run, copy) = Make(File(BossFile));
        var player = Player(copy);
        Step(run);
        var boss = run.AliveMonsters.Single();
        _tick.Tick(); // the map takes it in
        boss.Watch.Should().BeSameAs(run, "the boss of a phase with thresholds is watched");
        return (run, copy, boss, player);
    }

    private static IEnumerable<string> Notices(PlayerEntity player) =>
        ((FakeConnection)player.Connection).Packets!.OfType<ChatOutcoming>().Where(c => c.MessageType == ChatMessageType.NOTICE).Select(c => c.Message);

    [Fact]
    public void ThePhaseAndTheWin_AreAnnouncedToEverybodyInTheCopy_InTheirLanguage()
    {
        var (run, copy) = Make(File($$"""
            "timeLimitSeconds": 600,
            "name": { "pt": "A Gruta", "en": "The Grotto" },
            "sayWon": { "pt": "Vitoria!", "en": "Victory!" },
            "phases": [ { "at": { "x": 500, "y": 500 }, "say": { "pt": "Avancem", "en": "Move on" }, "spawn": [ {{Spawn(1)}} ], "until": { "killed": "all" } } ]
            """));
        var player = Player(copy);
        Step(run);
        Notices(player).Should().Equal("Move on");

        Kill(run, 1);
        Step(run);

        Notices(player).Should().Equal("Move on", "Victory!");
        run.File.NameIn(Language.En).Should().Be("The Grotto");
    }

    [Theory]
    [InlineData("\"name\": { \"pt\": \"A\" },", "name: en is missing")]
    [InlineData("\"sayWon\": { \"pt\": \"A {0}\", \"en\": \"B\" },", "brace")]
    [InlineData("\"sayLost\": { \"pt\": \"\", \"en\": \"B\" },", "pt is missing")]
    [InlineData("\"sayLost\": { \"pt\": \"A \u0436\", \"en\": \"B\" },", "Windows-1252")]
    [InlineData("\"name\": { \"pt\": \"A\", \"en\": \"0123456789012345678901234567890123456789X\" },", "at most 40")]
    public void ALineWithoutBothLanguages_OrWithABrace_StopsTheStart(string line, string why)
    {
        var parse = () => DungeonFile.Parse("cave.json", File(line + " \"timeLimitSeconds\": 600"));
        parse.Should().Throw<FatalLoadException>().Which.Message.Should().Contain(why);
    }

    [Fact]
    public void ALineOfMoreThanTheClientTakes_StopsTheStart()
    {
        var long1 = new string('a', TextPair.MaxLength + 1);
        var parse = () => DungeonFile.Parse("cave.json", File($"\"name\": {{ \"pt\": \"{long1}\", \"en\": \"b\" }}, \"timeLimitSeconds\": 600"));
        parse.Should().Throw<FatalLoadException>().Which.Message.Should().Contain("at most");
    }

    private void LoadTheGroupsOfTheStones()
    {
#pragma warning disable VSTHRD002 // the stones read the groups of the service's world, which this fixture does not load
        _tick.Get<IWorld>().LoadAsync().GetAwaiter().GetResult();
#pragma warning restore VSTHRD002
    }

    private (DungeonRun Run, MonsterEntity Stone, PlayerEntity Player) Metin(int others)
    {
        LoadTheGroupsOfTheStones();
        var (run, copy) = Make(File($$"""
            "timeLimitSeconds": 600,
            "phases": [ { "at": { "x": 500, "y": 500 }, "spawn": [ { "monster": 44, "x": 500, "y": 500 }, {{Spawn(others)}} ], "until": { "killed": 44 } } ]
            """));
        var player = Player(copy);
        Step(run);
        _tick.Tick();
        return (run, run.AliveMonsters.Single(m => m.Proto.Id == 44), player);
    }

    [Fact]
    public void AMetinInACopy_CallsItsGroupOnFreeGround_AndTheCallIsCounted()
    {
        var (run, stone, player) = Metin(others: 1);
        run.Alive.Should().Be(2);

        stone.Damage(player, EDamageType.NORMAL, 150); // the first tenth of its life: one group of four

        run.Alive.Should().Be(2 + 4, "the group is one of the copy's monsters, as a boss's call is");
    }

    [Fact]
    public void WhatAMetinCalls_IsNoKillOfAPhaseThatEndsByKills()
    {
        LoadTheGroupsOfTheStones();
        var (run, copy) = Make(File($$"""
            "timeLimitSeconds": 600,
            "phases": [ { "at": { "x": 500, "y": 500 }, "spawn": [ { "monster": 44, "x": 500, "y": 500 }, {{Spawn(1)}} ], "until": { "kills": [2, 2] } } ]
            """));
        var player = Player(copy);
        Step(run);
        _tick.Tick(); // the map takes them in
        var stone = run.AliveMonsters.Single(m => m.Proto.Id == 44);
        stone.Damage(player, EDamageType.NORMAL, 150);
        run.Alive.Should().BeGreaterThan(2);

        foreach (var called in run.AliveMonsters.Where(m => m.Proto.Id == 42 && m.NoLoot).ToList()) called.Die();
        Step(run);

        run.Kills.Should().Be(0, "the monsters that the stone called are no kills of the phase");
    }

    [Fact]
    public void AMetinInACopy_CallsNothing_PastTheLimitOfMonstersOfTheCopy()
    {
        var (run, stone, player) = Metin(others: 57);
        run.Alive.Should().Be(58);

        stone.Damage(player, EDamageType.NORMAL, 150);
        _tick.Tick();

        run.Alive.Should().Be(58, "4 more would be 62 of the 60 that a copy holds at once");
        run.Copy.Entities.OfType<MonsterEntity>().Should().HaveCount(58, "none is on the ground either");
    }

    // S2-112 case 9 and the limit of 60 (docs/design/dungeons/instances.md): a step asks for its groups one by one, and each one is asked of the copy
    [Fact]
    public void AStepThatAsksForTwoGroups_WithRoomForOne_BringsOne_AndALaterStepCallsAgainWhenThereIsRoom()
    {
        var (run, stone, player) = Metin(others: 54);
        run.Alive.Should().Be(55);

        stone.Damage(player, EDamageType.NORMAL, 250); // 750 of 1000: step 3 asks for the group twice
        _tick.Tick();

        run.Alive.Should().Be(55 + 4, "the first group fits (59), the second would be 63 of the 60");

        foreach (var other in run.AliveMonsters.Where(m => m.Proto.Id == 42 && !m.NoLoot).Take(10).ToList()) other.Die();
        Step(run);
        var room = run.Alive;
        room.Should().Be(49);

        stone.Damage(player, EDamageType.NORMAL, 100); // 650: step 4 asks for it twice, and now both fit
        _tick.Tick();

        run.Alive.Should().Be(room + 8, "a later step calls again when the kills made room");
    }

    [Fact]
    public void OneHitFrom80To20_CallsTheThreeThresholdsOnce_AtTheEndOfTheTick()
    {
        var (run, _, boss, player) = Boss();
        boss.Health = (int)boss.Proto.Hp * 80 / 100;
        boss.Damage(player, EDamageType.NORMAL, (int)boss.Proto.Hp * 60 / 100);
        run.Alive.Should().Be(1, "the hit only notes it");

        Step(run);

        run.Alive.Should().Be(1 + 1 + 2 + 1, "75, 50 (two) and 25 all called");
        boss.Damage(player, EDamageType.NORMAL, 1);
        Step(run);
        run.Alive.Should().Be(5, "once each");
    }

    [Fact]
    public void ABossHealedAboveAThreshold_AndHurtAgain_DoesNotCallItAgain()
    {
        var (run, _, boss, player) = Boss();
        boss.Health = (int)boss.Proto.Hp * 80 / 100;
        boss.Damage(player, EDamageType.NORMAL, (int)boss.Proto.Hp * 10 / 100); // 70 %
        Step(run);
        run.Alive.Should().Be(2);

        boss.Health = boss.Proto.Hp; // healed
        boss.Damage(player, EDamageType.NORMAL, (int)boss.Proto.Hp * 30 / 100); // 70 % again
        Step(run);

        run.Alive.Should().Be(2, "the threshold of 75 was called already");
    }

    [Fact]
    public void AHitThatKills_CallsNothing()
    {
        var (run, _, boss, player) = Boss();
        boss.Health = (int)boss.Proto.Hp * 60 / 100;

        boss.Damage(player, EDamageType.NORMAL, (int)boss.Proto.Hp);
        Step(run);

        boss.Dead.Should().BeTrue();
        run.Alive.Should().Be(0);
    }

    [Fact]
    public void AThresholdNeedsAPhaseThatEndsWithTheBoss_AndAKnownShape()
    {
        foreach (var bad in new[]
                 {
                     """ "phases": [ { "at": { "x": 1, "y": 1 }, "spawn": [ { "monster": 42, "x": 1, "y": 1 } ], "until": { "killed": "all" }, "thresholds": [ { "belowPercent": 50, "monster": 42 } ] } ] """,
                     """ "phases": [ { "at": { "x": 1, "y": 1 }, "spawn": [ { "monster": 42, "x": 1, "y": 1 } ], "until": { "killed": 42 }, "thresholds": [ { "belowPercent": 100, "monster": 42 } ] } ] """,
                     """ "phases": [ { "at": { "x": 1, "y": 1 }, "spawn": [ { "monster": 42, "x": 1, "y": 1 } ], "until": { "killed": 42 }, "thresholds": [ { "belowPercent": 50 } ] } ] """,
                 })
        {
            var act = () => DungeonFile.Parse("cave.json", File("\"timeLimitSeconds\": 600, " + bad));
            act.Should().Throw<FatalLoadException>().Which.Message.Should().Contain("phases[0]");
        }
    }

    // ---- the play of a whole dungeon: the acts of a phase, the words, the places ----

    [Fact]
    public void OneBlowOfAStrongCharacter_IsNotATakingPart_FiveActsAre_AndTwoCastsAreEnoughAlone()
    {
        OwedAfter((p, m) => m.Damage(p, EDamageType.NORMAL, 450), phaseActs: 5).Should().BeFalse("one blow is above the share of a small phase, but it is one act");
        OwedAfter((p, m) => { for (var i = 0; i < 5; i++) m.Damage(p, EDamageType.NORMAL, 100); }, phaseActs: 5).Should().BeTrue("five blows");
        OwedAfter((p, _) => { for (var i = 0; i < 4; i++) p.Worked(50); }, phaseActs: 5).Should().BeFalse("four acts of a share that is more than enough");
        OwedAfter((p, _) => { for (var i = 0; i < 5; i++) p.Worked(2); }, phaseActs: 5).Should().BeTrue("five acts of a healing or a blow taken, and the share together");
        OwedAfter((p, _) => { for (var i = 0; i < 5; i++) p.Worked(1); }, phaseActs: 5).Should().BeFalse("five acts that do not make the share");
        OwedAfter((p, _) => { p.Cast(); p.Cast(); }, phaseActs: 5).Should().BeTrue("two casts on members are enough alone");
    }

    private static string Said(PlayerEntity player, Text text, params object[] args) => text.Format(player.Language, args);

    private static bool ToldExactly(PlayerEntity player, string line) =>
        ((FakeConnection)player.Connection).Packets!.OfType<ChatOutcoming>().Any(c => c.Message == line);

    [Fact]
    public void AWinnerWithoutThePrize_IsToldWhy_WithTheNumbers()
    {
        var json = File($$"""
            "timeLimitSeconds": 600,
            "phases": [ { "at": { "x": 500, "y": 500 }, "spawn": [ {{Spawn(1)}} ], "until": { "killed": "all" } } ],
            "prize": { "perDay": 1, "yang": 10 }
            """);
        var manager = _tick.Get<DungeonManager>();
        manager.Set([DungeonFile.Parse("cave.json", json)]);
        var (run, copy) = Make(json);
        run.OnWon = manager.Won;
        var idle = Player(copy);
        Step(run);
        Kill(run, 1);
        Step(run);

        manager.OwedCharacters.Should().BeEmpty();
        ToldExactly(idle, Said(idle, Texts.Dungeons.PrizeNotEnough, 0, 1, 1)).Should().BeTrue("0 of 1 phases, 1 needed");
    }

    [Fact]
    public void EachDeath_SaysHowManyRestartsAreLeft_TheLastSaysItWasTheLast_AndRestartHereIsRefusedWithAClearText()
    {
        var json = File("""
            "timeLimitSeconds": 600, "deaths": 2,
            "phases": [ { "at": { "x": 500, "y": 500 }, "spawn": [ { "monster": 42, "x": 500, "y": 500, "count": 1 } ], "until": { "killed": "all" } } ]
            """);
        var (run, copy) = Make(json);
        var player = Player(copy);
        Step(run);

        run.PlayerDied(player);
        ToldExactly(player, Said(player, Texts.Dungeons.DeathsLeft, 1)).Should().BeTrue("one restart left after the first");
        run.PlayerDied(player);
        ToldExactly(player, Said(player, Texts.Dungeons.OutOfDeaths)).Should().BeTrue("the second was the last");
        Said(player, Texts.Dungeons.OutOfDeaths).Should().Contain("Restart in the city").And.NotContain("guard");

        player.Die();
        player.Respawn(false);
        ToldExactly(player, Said(player, Texts.Dungeons.NoRestartHere)).Should().BeTrue("restart here is refused, and says why");
    }

    [Fact]
    public void TheOthersAreToldWhenAMemberIsTakenAwayLosesTheConnectionIsBackOrLeaves()
    {
        var json = File("""
            "timeLimitSeconds": 600,
            "phases": [ { "at": { "x": 500, "y": 500 }, "spawn": [ { "monster": 42, "x": 500, "y": 500, "count": 1 } ], "until": { "killed": "all" } } ]
            """);
        var (run, copy) = Make(json);
        var (watcher, member) = (Player(copy), Player(copy));
        foreach (var p in new[] { watcher, member }) p.SpawnedOn = copy;
        Step(run, 1_100);

        member.LeftTheGame = true;
        Step(run, 1_100);
        ToldExactly(watcher, Said(watcher, Texts.Dungeons.MemberLost, member.Name)).Should().BeTrue();
        member.LeftTheGame = false;
        Step(run, 1_100);
        ToldExactly(watcher, Said(watcher, Texts.Dungeons.MemberBack, member.Name)).Should().BeTrue();
        member.SpawnedOn = null; // taken somewhere else
        Step(run, 1_100);
        ToldExactly(watcher, Said(watcher, Texts.Dungeons.MemberTaken, member.Name)).Should().BeTrue();
        member.SpawnedOn = copy;
        Step(run, 1_100);
        _tick.World.RemovePlace(member.Player.Id); // he left for good
        Step(run, 1_100);
        ToldExactly(watcher, Said(watcher, Texts.Dungeons.MemberLeft, member.Name)).Should().BeTrue();
    }

    [Fact]
    public void TheMembersOfAParty_AreNotAllPutOnOnePoint_OneOrTwoPacesApartOnWalkableGround()
    {
        var copy = _tick.World.MakeCopy("test_map", 1)!;
        var point = Corner(copy, 500, 500);
        var spots = Enumerable.Range(0, 5).Select(slot => DungeonManager.Spread(copy, point, slot)).ToList();

        spots.Distinct().Should().HaveCount(5);
        spots[0].Should().Be(point, "the first stands on the point");
        spots.Skip(1).Should().OnlyContain(s => Math.Abs(s.X - point.X) <= 200 && Math.Abs(s.Y - point.Y) <= 200);
    }

    [Fact]
    public void AWholeFloorOf32_HasAPlaceEach()
    {
        var copy = _tick.World.MakeCopy("test_map", 1)!;
        var point = Corner(copy, 500, 500);

        Enumerable.Range(0, 32).Select(slot => DungeonManager.Spread(copy, point, slot)).Distinct().Should().HaveCount(32);
    }

    // ---- the boss's life grows with the party ----

    private static string GrowingFile(int percent) => File($$"""
        "timeLimitSeconds": 600,
        "phases": [ { "at": { "x": 500, "y": 500 }, "spawn": [ { "monster": 42, "x": 500, "y": 500, "lifePerMemberPercent": {{percent}} } ], "until": { "killed": "all" } } ]
        """);

    [Theory]
    [InlineData(0, 3, 1000)]    // a file without it: as now
    [InlineData(60, 1, 1000)]   // alone: the life of the prototype
    [InlineData(60, 2, 1600)]   // one more member: +60 %
    [InlineData(60, 3, 2200)]
    public void TheLifeOfWhatAPhasePuts_GrowsForEachMemberAfterTheFirst(int percent, int members, long expected)
    {
        var (run, copy) = Make(GrowingFile(percent));
        for (var i = 0; i < members; i++) Player(copy).SpawnedOn = copy;
        Step(run, 100);
        Step(run, 100);

        var monster = run.AliveMonsters.Single();
        (monster.MaxHealth, monster.Health, monster.HealthPercentage).Should().Be((expected, expected, (byte)100));
        monster.GetPoint(EPoint.MAX_HP).Should().Be((uint)expected);
    }

    [Fact]
    public void TheGrownLife_IsFixedAtTheStartOfTheFloor_SomebodyLeavingChangesNothing_AndTheShareOfWorkTakesIt()
    {
        var (run, copy) = Make(GrowingFile(60), phaseActs: 1);
        var players = new[] { Player(copy), Player(copy), Player(copy) };
        foreach (var p in players) p.SpawnedOn = copy;
        Step(run, 100);
        Step(run, 100);
        var monster = run.AliveMonsters.Single();
        monster.MaxHealth.Should().Be(2200);

        _tick.World.RemovePlace(players[2].Player.Id); // one leaves
        Step(run, 1_100);
        monster.MaxHealth.Should().Be(2200, "it does not change when somebody leaves");

        players[0].Worked(15); // 1 % of 1000 is 10, of 2200 is 22
        Kill(run, 1);
        Step(run);
        _tick.World.PlaceOf(players[0].Player.Id)!.PhasesActed.Should().Be(0, "15 is under 1 % of the real life");
    }

    [Fact]
    public void TheParty_IsCountedByItsPlaces_AMemberAwayCounts_OneWhoLeftForGoodDoesNot()
    {
        // offline when the first floor begins: he has his place, so he counts
        var (run, copy) = Make(GrowingFile(60));
        var players = new[] { Player(copy), Player(copy), Player(copy) };
        foreach (var p in players) p.SpawnedOn = copy;
        players[2].LeftTheGame = true;
        Step(run, 100);
        Step(run, 100);
        run.AliveMonsters.Single().MaxHealth.Should().Be(2200, "three places, one of them offline");

        // one who left before the floor began has no place: two count
        var (run2, copy2) = Make(GrowingFile(60));
        var second = new[] { Player(copy2), Player(copy2), Player(copy2) };
        foreach (var p in second) p.SpawnedOn = copy2;
        _tick.World.RemovePlace(second[2].Player.Id);
        Step(run2, 100);
        Step(run2, 100);
        run2.AliveMonsters.Single().MaxHealth.Should().Be(1600, "two places");
    }

    [Fact]
    public void AFloorThatBeginsAfterTheRestOfAPhase_CountsThePlacesThen_NotWhoIsOnline()
    {
        var (run, copy) = Make(File("""
            "timeLimitSeconds": 600,
            "phases": [ { "at": { "x": 500, "y": 500 }, "spawn": [ { "monster": 42, "x": 500, "y": 500 } ], "until": { "killed": "all" }, "restSeconds": 1 },
                        { "at": { "x": 520, "y": 520 }, "spawn": [ { "monster": 42, "x": 520, "y": 520, "lifePerMemberPercent": 60 } ], "until": { "killed": "all" } } ]
            """));
        var players = new[] { Player(copy), Player(copy), Player(copy) };
        foreach (var p in players) p.SpawnedOn = copy;
        Step(run, 100);
        Step(run, 100);
        Kill(run, 1);
        players[1].LeftTheGame = true; // away while the phase rests: his place stays
        _tick.World.RemovePlace(players[2].Player.Id); // and one leaves for good
        Step(run, 100);
        Step(run, 1_200);
        Step(run, 100);

        run.Phase.Should().Be(1);
        run.AliveMonsters.Single().MaxHealth.Should().Be(1600, "two places when the second floor begins, one of them away");
    }

    [Fact]
    public void AFileWithABadLifePerMember_IsRefused()
    {
        var act = () => DungeonFile.Parse("cave.json", GrowingFile(501));

        act.Should().Throw<FatalLoadException>().Which.Message.Should().Contain("lifePerMemberPercent");
    }
}
