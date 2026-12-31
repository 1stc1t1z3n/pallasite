using BenchmarkDotNet.Attributes;
using Pallasite.Tests;

namespace Game.Benchmarks.Benchmarks;

/// <summary>The tick with ten players whose running quests want a person who stands on another map: what the quest arrows cost while everybody hunts</summary>
[MemoryDiagnoser]
#pragma warning disable CA1063 // implement IDisposable correctly - not requried here
public class AwayQuestsBenchmark : IDisposable
{
    [Params(0, 5)] public int _quests;

    private TickWorld _world = null!;

    [GlobalSetup]
    public void GlobalSetup()
    {
        _world = new TickWorld(1000, 10);
        _world.GiveAwayQuests(_quests);
    }

    [Benchmark]
    public void Away_Tick() => _world.Tick();

    public void Dispose() => _world.Dispose();
}
