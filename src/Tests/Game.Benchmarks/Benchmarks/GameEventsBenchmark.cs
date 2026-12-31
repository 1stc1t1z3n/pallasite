using BenchmarkDotNet.Attributes;
using NSubstitute;
using Pallasite.API.Features;
using Pallasite.API.Game.World;
using Pallasite.Game.Features;

namespace Game.Benchmarks.Benchmarks;

/// <summary>One event of the features (ADR-008) with listeners that do almost nothing: the cost of the frame around them</summary>
[MemoryDiagnoser]
public class GameEventsBenchmark
{
    [Params(0, 1, 5)] public int _listeners;

    private readonly GameEvents _events = new();
    private readonly IPlayerEntity _player = Substitute.For<IPlayerEntity>();
    private readonly IEntity _monster = Substitute.For<IEntity>();

    private sealed class Listener : IOn<MonsterKilled>, IModify<ExperienceGain>
    {
        private int _count;
        public void On(in MonsterKilled e) => _count++;
        public int Percent(in ExperienceGain e) => _count & 1;
    }

    [GlobalSetup]
    public void GlobalSetup()
    {
        for (var i = 0; i < _listeners; i++) _events.Add("benchmark", new Listener());
    }

    [Benchmark]
    public void Fact() => _events.MonsterKilled.Raise(new(_player, _monster));

    [Benchmark]
    public long Modifier() => _events.Experience.Apply(1000, new(_player, _monster));
}
