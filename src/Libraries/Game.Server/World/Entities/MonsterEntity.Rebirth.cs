using Pallasite.API.Game.Types.Monsters;

#pragma warning disable CA5394 // game dice, not secrets

namespace Pallasite.Game.World.Entities;

/// <summary>The dead that stand again (docs/design/monsters/monster-rebirth.md): the resurrection number and the reviver companion</summary>
public partial class MonsterEntity
{
    private const int LieIfLucky = 3, LieIfNot = 2; // seconds a body that may be revived lies before the draw that decides

    private TimeSpan _lie; // above zero: a companion may revive it after this
    private int _lieSince; // the phases that were over at the death

    // only a death by a player's hand: a command, a stone that takes its calls with it or a dungeon that clears its floor raise nobody
    private bool Resurrects => Slayer is not null && !NoKill && !IsHelper && RisesInto != 0 && _monsters.GetMonster(RisesInto) is not null;

    private uint RisesInto => (_map as Map)?.Rules is { } rules ? rules.RisesInto(this) : Proto.ResurrectionId;

    private static bool IsReviver(MonsterEntity monster) => !monster.Dead && monster.Proto.RevivePoint > 0 && (monster.Proto.AiFlag & EAiFlags.REVIVE) != 0;

    private bool HasReviver()
    {
        if (Group is null) return false;
        foreach (var mate in Group.Monsters)
        {
            if (mate != this && IsReviver(mate)) return true;
        }

        return false;
    }

    /// <summary>Every living companion with the reviver flag draws its own chance</summary>
    private bool AnyoneRevives()
    {
        var yes = false;
        foreach (var mate in Group?.Monsters ?? [])
        {
            if (mate != this && IsReviver(mate)) yes |= mate.Random.Next(1, 101) <= mate.Proto.RevivePoint;
        }

        return yes;
    }

    /// <summary>At the death: the monster of the resurrection number stands at once on the spot, or the wait for a reviver begins</summary>
    private void BeforeTheBodyFalls()
    {
        if (Resurrects)
        {
            if (_map is Map map) map.SpawnInPlaceOf(RisesInto, this, next =>
                {
                    next.TakeOverCalls(this);
                    map.Rules?.Reborn(this, next);
                });
            return;
        }

        if (Slayer is not null && !NoKill && !IsHelper && HasReviver())
        {
            _lie = TimeSpan.FromSeconds(AnyoneRevives() ? LieIfLucky : LieIfNot);
            _lieSince = (_map as Map)?.Rules?.PhasesOver ?? 0;
        }
    }

    /// <summary>The body has lain long enough: a second, separate draw decides. True when it stood again and this body is gone</summary>
    private bool TryBeRevived()
    {
        _lie = TimeSpan.Zero;
        // not on a map that is going, nor into the next phase of a copy
        if (_map is not Map map || map.Going || (map.Rules?.PhasesOver ?? 0) != _lieSince || !AnyoneRevives()) return false;
        var slayer = Slayer;
        map.SpawnInPlaceOf(Proto.Id, this, next =>
        {
            next.NoKill = next.NoLoot = true; // its second death gives nothing at all
            next.Line = Line;
            next.TakeOverCalls(this);
            map.Rules?.Called(next); // and a dungeon does not count it again
            next.Target = slayer?.Map == map ? slayer : null;
        });
        map.DespawnEntity(this);
        return true;
    }
}
