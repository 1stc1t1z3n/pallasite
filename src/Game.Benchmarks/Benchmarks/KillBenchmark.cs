using BenchmarkDotNet.Attributes;
using Pallasite.API.Game.Types.Combat;
using Pallasite.Game.World.Entities;
using Pallasite.Tests;

namespace Game.Benchmarks.Benchmarks;

/// <summary>
/// The last hit on a monster: the drops (none here), the death, the experience and the alignment. It is where the
/// server raises most events of the features (ADR-008), with nobody listening
/// </summary>
[MemoryDiagnoser]
#pragma warning disable CA1063 // implement IDisposable correctly - not requried here
public class KillBenchmark : IDisposable
{
    private TickWorld _world = null!;
    private MonsterEntity _monster = null!;
    private PlayerEntity Player => _world.Players[0];

    private static readonly Action<Entity, bool> SetDead =
        typeof(Entity).GetProperty(nameof(Entity.Dead))!.SetMethod!.CreateDelegate<Action<Entity, bool>>();

    [GlobalSetup]
    public void GlobalSetup()
    {
        _world = new TickWorld(mobs: 1, players: 10);
        _monster = _world.Monsters[0];
    }

    [Benchmark]
    public void Kill()
    {
        SetDead(_monster, false); // the map never ticks here, so the body stays
        _monster.Health = 1;
        Player.Player.Experience = 0;
        _monster.Damage(Player, EDamageType.NORMAL, 100);
    }

    public void Dispose() => _world.Dispose();
}
