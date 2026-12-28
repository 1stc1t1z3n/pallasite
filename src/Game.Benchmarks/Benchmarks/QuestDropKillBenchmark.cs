using BenchmarkDotNet.Attributes;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.World;
using Pallasite.Game.Quest;
using Pallasite.Game.World.Entities;
using Pallasite.Tests;

namespace Game.Benchmarks.Benchmarks;

/// <summary>
/// The death of a monster on a map with 50 players, whose quests drop items (QM-05) or do not. <see cref="NotNamed"/> dies in front of quests that wait for
/// other monsters, which is nearly every kill; <see cref="Named"/> is the monster of one quest, whose drop is looked at and does not fall.
/// </summary>
[MemoryDiagnoser]
#pragma warning disable CA1063 // implement IDisposable correctly - not requried here
public class QuestDropKillBenchmark : IDisposable
{
    private const int PLAYERS = 50, STEPS = 3, MONSTERS = 2;

    /// <summary>The quests with drops that each player has</summary>
    [Params(0, 5)] public int _quests;

    private TickWorld _world = null!;
    private MonsterEntity _plain = null!, _named = null!;

    private static readonly Action<Entity, bool> SetDead =
        typeof(Entity).GetProperty(nameof(Entity.Dead))!.SetMethod!.CreateDelegate<Action<Entity, bool>>();

    [GlobalSetup]
    public void GlobalSetup()
    {
        if (_world is not null) throw new InvalidOperationException("set up twice: a case has one set-up, its own or the one without a target"); // CI prepares a case to see this
        _world = new TickWorld(mobs: 1, players: PLAYERS);
        _plain = _named = _world.Monsters[0];
        foreach (var player in _world.Players)
        {
            for (var i = 0; i < _quests; i++)
            {
                var quest = new DropQuest(new QuestState($"drops{i}"), player, (uint)(90_000 + i * 100));
                quest.Init();
                player.Quests[$"drops{i}"] = quest;
                player.AddQuestDrops(quest);
            }
        }
    }

    [GlobalSetup(Targets = [nameof(Named), nameof(LookNamed)])]
    public void NamedSetup()
    {
        GlobalSetup();
        foreach (var player in _world.Players)
        {
            if (_quests == 0) continue;
            var quest = new DropQuest(new QuestState("named"), player, _named.Proto.Id);
            quest.Init();
            player.Quests["named"] = quest;
            player.AddQuestDrops(quest);
        }
    }

    [Benchmark]
    public void NotNamed() => Kill(_plain);

    [Benchmark]
    public void Named() => Kill(_named);

    /// <summary>The look at the quests alone, without the kill around it: what the number of quests adds is lost in the noise of a whole kill</summary>
    [Benchmark]
    public int LookNotNamed() => _world.Players[0].RollQuestDrops(_plain)?.Count ?? 0;

    [Benchmark]
    public int LookNamed() => _world.Players[0].RollQuestDrops(_named)?.Count ?? 0;

    private void Kill(MonsterEntity monster)
    {
        SetDead(monster, false); // the map never ticks here, so the body stays
        monster.Health = 1;
        _world.Players[0].Player.Experience = 0;
        monster.Damage(_world.Players[0], EDamageType.NORMAL, 100);
    }

    public void Dispose() => _world.Dispose();

    /// <summary>A quest of three steps, each with a drop from two monsters; he is in the first one</summary>
    private sealed class DropQuest(QuestState state, IPlayerEntity player, uint first) : Quest(state, player)
    {
        public override void Init()
        {
            for (var s = 0; s < STEPS; s++)
            {
                var step = s;
                for (uint m = 0; m < MONSTERS; m++) RegisterDrop(first + (uint)s * MONSTERS + m, 30_028, 0, 5, () => State.GetFlag("step") == step);
            }
        }
    }
}
