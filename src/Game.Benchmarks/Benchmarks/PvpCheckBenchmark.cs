using BenchmarkDotNet.Attributes;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Entities;
using Pallasite.Game;
using Pallasite.Tests;

namespace Game.Benchmarks.Benchmarks;

/// <summary>
/// The check of a fight between players, as every hit and every target of an area skill makes it: ten players of two
/// kingdoms, each checking each other (90 checks), with the PvP modes off and on. Half the pairs are of one kingdom and
/// fight no duel: the answer that waits on the duels.
/// </summary>
[MemoryDiagnoser]
#pragma warning disable CA1063 // implement IDisposable correctly - not requried here
public class PvpCheckBenchmark : IDisposable
{
    [Params(false, true)] public bool Modes;

    private TickWorld _world = null!;
    private PvpManager _pvp = null!;

    [GlobalSetup]
    public void GlobalSetup()
    {
        _world = new TickWorld(0, players: 10, firstPlayerId: 1,
            settings: new Dictionary<string, string?> { ["Game:Pvp:Modes"] = Modes ? "true" : "false" });
        _pvp = _world.Get<PvpManager>();
        for (var i = 0; i < _world.Players.Count; i++)
        {
            var player = _world.Players[i];
            player.Empire = player.Player.Empire = i % 2 == 0 ? EEmpire.SHINSOO : EEmpire.JINNO;
            player.SetPoint(EPoint.LEVEL, 50); // as a GM sets it: the mode is worked out with the level
        }
    }

    [Benchmark]
    public int Pvp_CanAttack()
    {
        var allowed = 0;
        var players = _world.Players;
        for (var i = 0; i < players.Count; i++)
        {
            for (var j = 0; j < players.Count; j++)
            {
                if (i != j && _pvp.CanAttack(players[i], players[j])) allowed++;
            }
        }

        return allowed;
    }

    public void Dispose() => _world.Dispose();
}
