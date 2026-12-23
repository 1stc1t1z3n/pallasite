using System.Reflection;
using BenchmarkDotNet.Attributes;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Packets;
using Pallasite.Game;
using Pallasite.Game.World.Entities;
using Pallasite.Tests;

namespace Game.Benchmarks.Benchmarks;

/// <summary>
/// A tick of a fight between players, with the PvP modes off and on: three hits, each through the player's queue as the tick runs them.
/// One between two kingdoms, one in a duel inside a kingdom (both land in every build), and one of a player in the free mode on another
/// of his kingdom, which lands only with the modes on (without them it is the refused hit of one kingdom). The check of a hit is inside
/// the whole of it: the damage, the DamageInfo and the broadcast to the six players in view.
/// </summary>
[MemoryDiagnoser]
#pragma warning disable CA1063 // implement IDisposable correctly - not requried here
public class PvpFightBenchmark : IDisposable
{
    [Params(false, true)] public bool Modes;

    private TickWorld _world = null!;
    private PlayerEntity[] _attackers = null!;
    private PlayerEntity[] _victims = null!;
    private PlayerInbox.Item[] _hits = null!;

    [GlobalSetup]
    public void GlobalSetup()
    {
        _world = new TickWorld(0, players: 6, unpacedAttacks: true, firstPlayerId: 1,
            settings: new Dictionary<string, string?> { ["Game:Pvp:Modes"] = Modes ? "true" : "false" });
        var players = _world.Players;
        foreach (var player in players)
        {
            player.Empire = player.Player.Empire = EEmpire.SHINSOO;
            player.SetPoint(EPoint.LEVEL, 50);
        }

        players[1].Empire = players[1].Player.Empire = EEmpire.JINNO; // 0 hits 1: two kingdoms

        var pvp = _world.Get<PvpManager>();
        pvp.Request(players[2], players[3]); // 2 hits 3: a duel
        pvp.Request(players[3], players[2]);

        // 4 hits 5 in the free mode. Asked by name: a build without the modes has no such method, and its 4 is then peaceful
        var choose = typeof(PlayerEntity).GetMethod("ChoosePvpMode", BindingFlags.Instance | BindingFlags.NonPublic);
        var free = choose is not null && Modes;
        if (free) choose!.Invoke(players[4], [2]);

        _attackers = [players[0], players[2], players[4]];
        _victims = [players[1], players[3], players[5]];
        _hits = [.. _victims.Select(v => new PlayerInbox.Item(new Attack { Vid = v.Vid }, 0, 0))];

        // what is measured is what this says: the first two land, the third only in the free mode
        Pvp_Fight_Tick();
        for (var i = 0; i < _victims.Length; i++)
        {
            var landed = _victims[i].Health < 1_000_000_000;
            if (landed != (i < 2 || free)) throw new InvalidOperationException($"Hit {i}: landed {landed}, expected the other");
        }
    }

    [Benchmark]
    public void Pvp_Fight_Tick()
    {
        for (var i = 0; i < _hits.Length; i++)
        {
            _victims[i].Health = 1_000_000_000; // nobody dies, whatever the count of runs
            _attackers[i].QueueForTheTick(_hits[i]);
        }

        _world.Tick(0);
    }

    public void Dispose() => _world.Dispose();
}
