using Pallasite.API.Core.Timekeeping;
using Pallasite.API.Game.World;
using Pallasite.Game.World.AI;

#pragma warning disable CA5394 // game dice, not secrets

namespace Pallasite.Game.World.Entities;

/// <summary>The helpers a monster calls while it fights, by its summon number (docs/design/monster-helpers.md)</summary>
public partial class MonsterEntity
{
    private const int CallChance = 25, KindInGroup = 3, PayingCalls = 3, CallRange = 212; // 212 each way: within 3 m
    private static readonly TimeSpan ThinkEvery = TimeSpan.FromSeconds(1);

    private TimeSpan _thinkAt;
    private int _calls; // of this fight
    private List<MonsterEntity>? _helpers;

    /// <summary>One thought of a fight: maybe one helper joins the group and goes for <paramref name="target"/></summary>
    internal void TryCallHelper(TickContext ctx, IEntity target)
    {
        if (ctx.TotalElapsed < _thinkAt || _map is not Map map) return;
        _thinkAt = ctx.TotalElapsed + ThinkEvery;
        if (Random.Next(1, 101) > CallChance || _calls >= _effects.Battle.MonsterHelpersPerFight) return;
        if (map.Rules is { } rules && !rules.MayCall(1)) return;
        var kind = 0;
        foreach (var mate in Group?.Monsters ?? [])
        {
            if (!mate.Dead && mate.Proto.Id == Proto.SummonId) kind++;
        }

        if (kind >= KindInGroup || _monsters.GetMonster(Proto.SummonId) is null) return;

        var (x, y) = map.FreeGroundAround(PositionX, PositionY, CallRange, Random);
        var helper = new MonsterEntity(_monsters, _dropProvider, _animationManager, _serviceProvider, map, _logger, Proto.SummonId, x, y, Rotation);
        var group = Group ??= new MonsterGroup { Leader = this, Monsters = { this } };
        helper.Group = group;
        group.Monsters.Add(helper);
        helper.Called = true;
        helper.CalledBy = this;
        if (++_calls > PayingCalls) helper.NoKill = helper.NoLoot = true;
        map.Rules?.Called(helper);
        (_helpers ??= []).Add(helper);
        _world.SpawnEntity(helper);
        if (helper.Behaviour is SimpleBehaviour ai) ai.Target = target;
    }

    /// <summary>The caller died or gave up: the helpers still alive leave with it, and the next fight counts from nothing</summary>
    internal void SendHelpersAway()
    {
        _calls = 0;
        if (_helpers is null) return;
        foreach (var helper in _helpers)
        {
            if (!helper.Dead) (_map as Map)?.DespawnEntity(helper);
        }

        _helpers.Clear();
    }
}
