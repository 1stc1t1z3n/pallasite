using BenchmarkDotNet.Attributes;
using Pallasite.Game.World;
using Pallasite.Tests;

namespace Game.Benchmarks.Benchmarks;

/// <summary>
/// The tick of a ground the classic respawn leaves fuller than its data (Game:Respawn:Classic): at 2.4 times its monsters (the figure the
/// classic game's model gives for a ground where only leaders are killed), against the same ground at 1 times. Compare the two rows: the cost of a
/// full ground must follow its monsters, nothing more.
/// </summary>
[MemoryDiagnoser]
#pragma warning disable CA1063 // implement IDisposable correctly - not required here
public class WorldUpdateClassicGroundBenchmark : IDisposable
{
    private const int Places = 1000;

    /// <summary>The monsters on the ground, as a percent of what its places hold: 100 is the data, 240 is the ground left by leader-only kills</summary>
    [Params(100, 240)] public int _percentOfPlaces;

    private TickWorld _world = null!;

    [GlobalSetup]
    public void GlobalSetup()
    {
        _world = new TickWorld(Places, 10, settings: new Dictionary<string, string?> { ["Game:Respawn:Classic"] = "true" }, respawnTime: 60);
        var map = (Map)_world.Monsters[0].Map!;
        var extra = Places * (_percentOfPlaces - 100) / 100;
        for (var i = 0; i < extra; i++) map.SpawnMonster(42, 500 + i % 20, 500 + i / 20 % 20);
    }

    [Benchmark]
    public void World_Tick_ClassicGround() => _world.Tick();

    public void Dispose() => _world.Dispose();
}
