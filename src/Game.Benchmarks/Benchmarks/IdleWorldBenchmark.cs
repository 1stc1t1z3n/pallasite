using BenchmarkDotNet.Attributes;
using Pallasite.Tests;

namespace Game.Benchmarks.Benchmarks;

/// <summary>
/// One tick at the server's 100 Hz of a whole realm, 30 maps with 4000 monsters each: with nobody on it, and with 10 players together on
/// one map (the other 29 empty). What the maps without players cost (docs/design/world/idle-maps.md)
/// </summary>
[MemoryDiagnoser]
#pragma warning disable CA1063 // implement IDisposable correctly - not requried here
public class IdleWorldBenchmark : IDisposable
{
    [Params(0, 10)] public int _playerAmount;

    private TickWorld _world = null!;

    [GlobalSetup]
    public void GlobalSetup()
    {
        _world = new TickWorld(4000, _playerAmount, spreadMobs: true, idleMaps: 29);
        // the first random steps come after 10-20 s: past them, the share of monsters walking is the steady one
        for (var i = 0; i < 4000; i++) _world.Tick(10);
        Console.WriteLine($"// {_world.World.LocalMaps.Sum(m => m.Entities.Count)} entities, {_world.LoggedErrors} errors logged");
    }

    [Benchmark]
    public void IdleWorld_Tick() => _world.Tick(10);

    public void Dispose() => _world.Dispose();
}
