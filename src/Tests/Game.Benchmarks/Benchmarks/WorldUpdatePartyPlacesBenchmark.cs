using BenchmarkDotNet.Attributes;
using Pallasite.Tests;

namespace Game.Benchmarks.Benchmarks;

/// <summary>
/// Every player asked for notices and is in a party of 8 spread beyond the view distance, moving: every look (each 2 s of game time)
/// sends one notice, the worst case of the party places
/// </summary>
[MemoryDiagnoser]
#pragma warning disable CA1063 // implement IDisposable correctly - not requried here
public class WorldUpdatePartyPlacesBenchmark : IDisposable
{
    [Params(8, 64)] public int _playerAmount;

    private TickWorld _world = null!;
    private int _step;

    [GlobalSetup]
    public void GlobalSetup()
    {
        // no monsters: this case measures the party's places. Monsters that stroll drift in or out of the players' view over a long run (100 of 100 in view
        // after 1 tick, 23 after 20,000 without a limit to the stroll), and the cost of the case would follow them, not the places
        _world = new TickWorld(mobs: 0, players: _playerAmount, firstPlayerId: 1000);
        for (var i = 0; i < _world.Players.Count; i++)
        {
            var player = _world.Players[i];
            player.QuestStepsAsked = true;
            ((FakeConnection)_world.Connections[i]).KnowsNewerPackets = true;
            if (i % 8 != 0) continue;
            var members = Enumerable.Range(i, Math.Min(8, _world.Players.Count - i)).Select(k => _world.Players[k]).ToList();
            var party = new Pallasite.API.Game.Party.PartyData
            {
                LeaderId = player.Player.Id,
                Members = [.. members.Select(m => new Pallasite.API.Game.Party.PartyMember(m.Player.Id, m.Name))],
            };
            foreach (var m in members) m.SetParty(party);
        }
    }

    [Benchmark]
    public void World_Tick_PartyPlaces()
    {
        _step++;
        for (var i = 0; i < _world.Players.Count; i++)
        {
            // 12000 apart (the view distance is 10000), and a little further each time: the places differ at every look
            _world.Players[i].Move(50_000 + i % 8 * 12_000 + _step % 100, 50_000);
        }

        _world.Tick(2100);
    }

    public void Dispose() => _world.Dispose();
}
