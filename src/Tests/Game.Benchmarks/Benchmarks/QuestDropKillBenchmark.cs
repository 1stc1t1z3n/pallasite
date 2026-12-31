using BenchmarkDotNet.Attributes;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.World;
using Pallasite.Game.Content;
using Pallasite.Game.Quest;
using Pallasite.Game.Quest.Scripts;
using Pallasite.Game.World.Entities;
using Pallasite.Tests;

namespace Game.Benchmarks.Benchmarks;

/// <summary>
/// The death of a monster on a map with 50 players, whose quests drop items (QM-05) or do not. <see cref="NotNamed"/> dies in front of quests that wait for
/// other monsters, which is nearly every kill; <see cref="Named"/> is the monster of one quest, whose drop is looked at and does not fall.
/// <see cref="Scripted"/> is the monster that every quest names, each a script: compare it with itself without quests, since its dice are others.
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

    [GlobalSetup(Targets = [nameof(Scripted), nameof(LookScripted)])]
    public void ScriptedSetup()
    {
        var dice = new Dice();
        _world = new TickWorld(mobs: 1, players: PLAYERS, dice: dice);
        _plain = _world.Monsters[0];
        foreach (var player in _world.Players)
        {
            for (var i = 0; i < _quests; i++)
            {
                var quest = Script($"script{i}", player);
                player.Quests[$"script{i}"] = quest;
                player.AddQuestDrops(quest);
            }
        }

        // a drop whose quest is in no step of it still runs and reports a fast, meaningless look
        dice.Roll = 0;
        if (LookScripted() != _quests) throw new InvalidOperationException($"{LookScripted()} of the drops of {_quests} scripts fall");
        dice.Roll = 0.999; // from here on none does: the ground stays empty
    }

    private ScriptQuest Script(string id, PlayerEntity player)
    {
        var report = new ContentReport();
        var script = ScriptCompiler.Read(id + ".quest", System.Text.Encoding.UTF8.GetBytes($$"""
            // The guard wants claws.
            quest {{id}} "Garras" | "Claws"
            npc guard = 20354
            monster prey = {{_plain.Proto.Id}}
            item claw = 30028
            start {
                from guard
                offer {
                    guard: "Vai." | "Go."
                }
            }
            step gather {
                goal claws: bring 5 claw to guard "Garras" | "Claws"
                drop claw from prey 20% up to 5
                on talk guard {
                    if done {
                        finish {
                            yang 1
                        }
                    }
                }
            }
            """.ReplaceLineEndings("\n")), report)?.Script ?? throw new InvalidOperationException(report.ToText());
        var quest = new ScriptQuest(new QuestState(id), player, script);
        quest.Init();
        quest.State.SetName("gather");
        return quest;
    }

    [Benchmark]
    public void NotNamed() => Kill(_plain);

    [Benchmark]
    public void Named() => Kill(_named);

    [Benchmark]
    public void Scripted() => Kill(_plain);

    /// <summary>The look at the quests alone, without the kill around it: what the number of quests adds is lost in the noise of a whole kill</summary>
    [Benchmark]
    public int LookNotNamed() => _world.Players[0].RollQuestDrops(_plain)?.Count ?? 0;

    [Benchmark]
    public int LookNamed() => _world.Players[0].RollQuestDrops(_named)?.Count ?? 0;

    [Benchmark]
    public int LookScripted() => _world.Players[0].RollQuestDrops(_plain)?.Count ?? 0;

    private void Kill(MonsterEntity monster)
    {
        SetDead(monster, false); // the map never ticks here, so the body stays
        monster.Health = 1;
        _world.Players[0].Player.Experience = 0;
        monster.Damage(_world.Players[0], EDamageType.NORMAL, 100);
    }

    public void Dispose() => _world.Dispose();

    /// <summary>Says whether a drop falls</summary>
    private sealed class Dice : Random
    {
        public double Roll { get; set; }
        public override double NextDouble() => Roll;
    }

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
