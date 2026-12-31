using AwesomeAssertions;
using Pallasite.API;
using Pallasite.API.Game.Types;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.Types.Skills;
using Pallasite.API.Game.Types.Players;
using Pallasite.Game;
using Pallasite.Game.Dungeons;
using Pallasite.Game.World;
using Pallasite.Game.World.Entities;
using Pallasite.Tests;

namespace Game.Tests;

/// <summary>A boss with moves and bands (docs/design/dungeons/dungeon-pieces.md, P17). The numbers are made up</summary>
public sealed partial class DungeonPhaseTests
{
    private const string Blast = "\"id\": \"blast\", \"slot\": 2, \"pause\": [10, 10], \"reach\": 40, \"kind\": \"magic\", \"damage\": [100, 100], \"hitAfter\": 1, \"hold\": 2";

    private static string Fight(string boss) =>
        $"\"timeLimitSeconds\": 600, \"phases\": [ {{ \"at\": {{ \"x\": 500, \"y\": 500 }}, \"spawn\": [ {{ \"monster\": 42, \"x\": 520, \"y\": 520 }} ], \"boss\": {{ {boss} }}, \"until\": {{ \"killed\": 42 }} }} ]";

    /// <summary>A fight that has begun: the boss is hurt, the player has 1000 of life</summary>
    private (DungeonRun Run, MonsterEntity Boss, PlayerEntity Player) Moving(string boss, Random? dice = null)
    {
        var (run, copy) = Make(File(Fight(boss)), dice: dice);
        var player = Player(copy);
        Step(run);
        var monster = run.AliveMonsters.Single();
        monster.Health = monster.MaxHealth - 1;
        player.Player.MaxHp = 1000;
        player.MaxChanged();
        player.GetPoint(EPoint.MAX_HP).Should().Be(1000);
        player.Health = 1000;
        player.Move(monster.PositionX - 1000, monster.PositionY);
        return (run, monster, player);
    }

    private void Seconds(DungeonRun run, double seconds)
    {
        for (var i = 0; i < seconds * 10; i++) Step(run);
    }

    [Theory]
    [InlineData("\"plainBlows\": false", "needs moves")]
    [InlineData("\"moves\": [ { \"id\": \"a\", \"slot\": 5, \"pause\": [1, 2], \"reach\": 5, \"damage\": [1, 2] } ]", "slot is 0 to 4")]
    [InlineData("\"moves\": [ { \"id\": \"a\", \"slot\": 0, \"pause\": [2, 1], \"reach\": 5, \"damage\": [1, 2] } ]", "pause")]
    [InlineData("\"moves\": [ { \"id\": \"a\", \"slot\": 0, \"pause\": [1, 2], \"reach\": 5, \"damage\": [1, 2], \"hitAfter\": 3 } ]", "hold")]
    [InlineData("\"moves\": [ { \"id\": \"a\", \"slot\": 0, \"pause\": [1, 2], \"reach\": 5, \"damage\": [1, 2], \"kind\": \"fire\" } ]", "melee, ranged or magic")]
    [InlineData("\"moves\": [ { \"id\": \"a\", \"slot\": 0, \"pause\": [1, 2], \"reach\": 5, \"damage\": [1, 2], \"hitAfter\": 0, \"hold\": 0.5 } ]", "hold 1 to 60")]
    [InlineData("\"moves\": [ { \"id\": \"a\", \"slot\": 0, \"pause\": [2, 3], \"reach\": 5, \"damage\": [1, 2] } ], \"bands\": [ { \"belowPercent\": 50, \"pausePercent\": 40 } ]", "at least 1 s")]
    [InlineData("\"moves\": [ { \"id\": \"a\", \"slot\": 0, \"pause\": [1, 2], \"reach\": 5, \"damage\": [1, 2], \"lifePercent\": [60, 60] } ], \"bands\": [ { \"belowPercent\": 50, \"damagePercent\": 200 } ]", "at most 100")]
    [InlineData("\"moves\": [ { \"id\": \"a\", \"slot\": 0, \"pause\": [1, 2], \"reach\": 5, \"damage\": [1, 2], \"match\": { \"classDraws\": 2, \"sexPercent\": 10, \"lifePercent\": [0, 34] } } ]", "at most 100")]
    [InlineData("\"bands\": [ { \"belowPercent\": 50, \"order\": [\"a\"] } ]", "order names moves")]
    [InlineData("\"bands\": [ { \"belowPercent\": 50 }, { \"belowPercent\": 50 } ]", "of its own")]
    public void AWrongBoss_IsRefused(string boss, string why)
    {
        var act = () => DungeonFile.Parse("cave.json", File(Fight(boss)));

        act.Should().Throw<FatalLoadException>().Which.Message.Should().Contain(why);
    }

    [Theory]
    [InlineData(false, 0u, 2, 2)] // only moves, can be stunned, and a move shorter than a blow
    [InlineData(false, 1u, 3, 0)]
    [InlineData(true, 0u, 3, 0)]
    public void ABossThatIsLikelyAMistake_IsWarned(bool plain, uint immune, int reach, int warnings)
    {
        var boss = new PhaseBoss([new BossMove("a", 0, [1, 2], reach, [1, 2])], plain);

        DungeonManager.BossWarnings(boss, new MonsterData { Id = 42, ImmuneFlag = immune }).Should().HaveCount(warnings);
    }

    [Fact]
    public void AMoveHitsAfterItsTime_AndWaitsItsPause()
    {
        var (run, _, player) = Moving($"\"plainBlows\": false, \"moves\": [ {{ {Blast}, \"lifePercent\": [10, 10] }} ]");

        Seconds(run, 0.5);
        player.Health.Should().Be(1000, "the motion is seen first");
        Seconds(run, 1);
        player.Health.Should().Be(1000 - 100 - 100);
        Seconds(run, 8);
        player.Health = 1000; // full again: the life that comes back by itself cannot blur the next hit
        Seconds(run, 0.3);
        player.Health.Should().Be(1000, "the pause is 10 s from the start of the move");
        Seconds(run, 1.7);
        player.Health.Should().BeInRange(800, 899);
    }

    [Theory]
    [InlineData(false, 100)] // every draw at the bottom: two warriors and a man; she is a ninja
    [InlineData(true, 200)] // at the top: two shamans and a woman
    public void WhatTheUseDrew_IsAddedToWhoFits(bool top, int damage)
    {
        var (run, _, player) = Moving($"\"plainBlows\": false, \"moves\": [ {{ {Blast}, \"match\": {{ \"classDraws\": 2, \"sexPercent\": 100, \"lifePercent\": [10, 10] }} }} ]",
            top ? FixedRandom.Highest : FixedRandom.Lowest);

        Seconds(run, 1.5);

        player.Health.Should().Be(1000 - damage);
    }

    [Fact]
    public void TheBandOfHisLife_ChangesWhatHeDealsAndTakes()
    {
        var (run, boss, player) = Moving($"\"plainBlows\": false, \"moves\": [ {{ {Blast} }} ], \"bands\": [ {{ \"belowPercent\": 50, \"damagePercent\": 300, \"takenPercent\": 50, \"lifePlus\": {{ \"blast\": 10 }} }} ]");
        run.Taken(100, boss).Should().Be(100);
        boss.Health = boss.MaxHealth / 2;

        run.Taken(100, boss).Should().Be(50);
        Seconds(run, 1.5);
        player.Health.Should().Be(1000 - (100 + 100) * 3);
    }

    [Fact]
    public void WhoHasJustGotUp_IsSparedByAllOfIt()
    {
        var (run, _, player) = Moving($"\"plainBlows\": false, \"moves\": [ {{ {Blast}, \"stun\": [3, 3], \"throw\": 5 }} ]");
        player.AddAffect(215, EApplyType.NONE, 0, (uint)EAffectFlags.REVIVE_INVISIBLE, 30, 0, evenIfZero: true);
        var at = (player.PositionX, player.PositionY);

        Seconds(run, 1.5);

        (player.Health, player.IsStunned, player.PositionX, player.PositionY).Should().Be((1000L, false, at.PositionX, at.PositionY));
    }

    [Theory]
    [InlineData("false")]
    [InlineData("true")]
    public void AThrowGoesAwayOrTowardsHim_NeverPast(string toBoss)
    {
        var (run, boss, player) = Moving($"\"plainBlows\": false, \"moves\": [ {{ {Blast}, \"stun\": [3, 3], \"throw\": 30, \"throwToBoss\": {toBoss} }} ]");
        double Far() => Math.Sqrt(Math.Pow(player.PositionX - boss.PositionX, 2) + Math.Pow(player.PositionY - boss.PositionY, 2));
        var before = Far();

        Seconds(run, 1.5);

        player.IsStunned.Should().BeTrue();
        if (toBoss == "true") Far().Should().BeInRange(50, 150, "he ends a metre short of the boss");
        else Far().Should().BeGreaterThan(before);
    }

    [Fact]
    public void AThrowStopsBeforeAWall()
    {
        var (run, boss, player) = Moving($"\"plainBlows\": false, \"moves\": [ {{ {Blast}, \"throw\": 30 }} ]");
        var wall = player.PositionX - 500; // thrown away from the boss, that is westwards
        _ground = c => c.X >= wall - 200 && c.X < wall ? EMapAttributes.BLOCK : EMapAttributes.NONE;

        Seconds(run, 1.5);

        player.PositionX.Should().BeInRange(wall, wall + 400);
        boss.Dead.Should().BeFalse();
    }

    /// <summary>On the tick: a boss that waits, one whose move is ready with nobody near and one in a move allocate nothing</summary>
    [Theory]
    [InlineData(1)] // ready, nobody in reach: it looks every tick
    [InlineData(100)] // in a move
    public void ABossWithMoves_AllocatesNothingOnItsTicks(int reach)
    {
        var (run, boss, _) = Moving($"\"plainBlows\": false, \"moves\": [ {{ {Blast.Replace("\"reach\": 40", $"\"reach\": {reach}", StringComparison.Ordinal).Replace("\"hold\": 2", "\"hold\": 60", StringComparison.Ordinal)} }} ]");
        var clock = boss.Moves!;
        var allocated = long.MaxValue;
        _tick.Tick(100, ctx =>
        {
            run.MoveBoss(boss, clock, ctx); // the start of a move sends a packet: not counted
            clock.Landed = clock.Holding;
            AllocationProbe.Bytes(() =>
            {
                var before = GC.GetAllocatedBytesForCurrentThread();
                for (var i = 0; i < 1000; i++) run.MoveBoss(boss, clock, ctx);
                allocated = Math.Min(allocated, GC.GetAllocatedBytesForCurrentThread() - before);
            });
        });

        clock.Holding.Should().Be(reach == 100);
        allocated.Should().Be(0);
    }
}
