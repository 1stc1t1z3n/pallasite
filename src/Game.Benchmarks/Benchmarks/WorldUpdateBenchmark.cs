using BenchmarkDotNet.Attributes;
using Pallasite.Tests;

namespace Game.Benchmarks.Benchmarks;

[MemoryDiagnoser]
// no job attribute: the command line picks it (--job short), otherwise BenchmarkDotNet's default job
#pragma warning disable CA1063 // implement IDisposable correctly - not requried here
public class WorldUpdateBenchmark : IDisposable
{
    [Params(0, 100, 1000)] public int _mobAmount;

    [Params(0, 1, 10)] public int _playerAmount;

    /// <summary>Running quests of each player whose person stands on another map (the arrows' half-second pass); 0 is the world as it was</summary>
    [Params(0, 5)] public int _awayQuests;

    private TickWorld _world = null!;

    [GlobalSetup]
    public void GlobalSetup()
    {
        _world = new TickWorld(_mobAmount, _playerAmount);
        _world.GiveAwayQuests(_awayQuests);
    }

    [Benchmark]
    public void World_Tick() => _world.Tick();

    public void Dispose() => _world.Dispose();
}
