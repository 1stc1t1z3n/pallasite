using BenchmarkDotNet.Attributes;
using Pallasite.API.Core.Models;
using Pallasite.Tests;

namespace Game.Benchmarks.Benchmarks;

/// <summary>
/// One tick at the server's 100 Hz with 200 monsters in reach of 10 players, every one of them hitting. Motion 0: no
/// attack motion, every 2 s as before; 1.4: a 1.4 s motion at attack speed 100, the pace of the median common monster.
/// </summary>
[MemoryDiagnoser]
#pragma warning disable CA1063 // implement IDisposable correctly - not requried here
public class MobCrowdAttackBenchmark : IDisposable
{
    [Params(0f, 1.4f)] public float Motion;

    private TickWorld _world = null!;

    [GlobalSetup]
    public void GlobalSetup()
    {
        _world = new TickWorld(200, players: 10, mobAttack: Motion > 0 ? new Animation(Motion, 0, 0, 0) : null);
        foreach (var p in _world.Players) p.Health = int.MaxValue;
        var mobs = _world.Monsters;
        for (var i = 0; i < mobs.Count; i++)
        {
            var player = _world.Players[i % _world.Players.Count];
            mobs[i].Move(player.PositionX + 50, player.PositionY); // inside its reach (150)
            mobs[i].Target = player;
        }

        for (var i = 0; i < 1000; i++) _world.Tick(10);
        Console.WriteLine($"// {_world.LoggedErrors} errors logged");
    }

    [Benchmark]
    [ProbePeriod(1400)] // of ticks of 10 ms: whole periods of 2 s and of 1.4 s
    public void MobCrowdAttack_Tick() => _world.Tick(10);

    public void Dispose() => _world.Dispose();
}
