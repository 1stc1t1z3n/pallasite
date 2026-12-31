using BenchmarkDotNet.Attributes;
using Pallasite.API.Packets;
using Pallasite.Game;
using Pallasite.Game.Marriages;
using Pallasite.Game.Persistence.Entities;
using Pallasite.Game.World.Entities;
using Pallasite.Tests;

namespace Game.Benchmarks.Benchmarks;

/// <summary>
/// A hit on a monster among 10 players and the tick that takes it, as <see cref="PlayerAttackBenchmark.Player_Attack_Tick"/>, by a player without a
/// partner, with one, and with one and all the lovers' items at the most love points. What the items give is set by hand: working it out, once a
/// second and at each change of equipment, is not measured.
/// </summary>
[MemoryDiagnoser]
#pragma warning disable CA1063 // implement IDisposable correctly - not requried here
public class CoupleAttackBenchmark : IDisposable
{
    public enum Pair { None, Partner, Items }

    [Params(Pair.None, Pair.Partner, Pair.Items)] public Pair _pair;

    private const LoverItems ALL = LoverItems.Pierce | LoverItems.Critical | LoverItems.Experience | LoverItems.Guard | LoverItems.Attack | LoverItems.Defence;

    private TickWorld _world = null!;
    private Entity _mob = null!;
    private Attack _attack = null!;
    private PlayerEntity Player => _world.Players[0];

    [GlobalSetup]
    public void GlobalSetup()
    {
        _world = new TickWorld(mobs: 1, players: 10, unpacedAttacks: true, firstPlayerId: 1, dice: new Random(144));
        _mob = (Entity)_world.AnyMonster;
        (_mob.PositionX, _mob.PositionY) = (Player.PositionX, Player.PositionY); // within the reach of a hit
        foreach (var p in _world.Players) p.Health = int.MaxValue;
        _attack = new Attack { Vid = _mob.Vid };

        // items that do not reach the hit still run and report a hit that costs nothing more. Twice the damage: the rolls alone make some thousands a little larger
        var (alone, items) = (Damage(Pair.None), Damage(Pair.Items));
        if (alone <= 0 || items < 2 * alone) throw new InvalidOperationException($"1000 hits took {alone} of life, and {items} with the lovers' items");
        Damage(_pair);
    }

    /// <summary>What a thousand hits take of the monster's life</summary>
    private long Damage(Pair pair)
    {
        Player.Marriage = pair == Pair.None ? null : new MarriageView(1, _world.Players[1].Player.Id, _world.Players[1].Name, MarriageState.Married, DateTime.UtcNow, 0);
        Player.Lovers = pair == Pair.Items ? new LoverTiers().At(ALL, 3) : default;
        var before = _mob.Health = long.MaxValue / 2; // never dies
        for (var i = 0; i < 1000; i++) Hit();
        return before - _mob.Health;
    }

    [Benchmark]
    public void Hit()
    {
        Player.QueueForTheTick(new PlayerInbox.Item(_attack, 0, 0));
        _world.Tick(0);
    }

    public void Dispose() => _world.Dispose();
}
