using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Monsters;
using Pallasite.API.Game.Types.Players;

#pragma warning disable CA5394 // game dice, not secrets

namespace Pallasite.Game.World.Entities;

/// <summary>
/// The states of a monster short of life and the death blow (docs/design/monsters/monster-states.md). Each needs its AI flag and a value above 0: for the
/// states the value is a share of life, in percent, strictly under which the state holds; for the death blow it is a chance. Players are told nothing
/// </summary>
public partial class MonsterEntity
{
    // a death blow that passed its chance still has to pass one draw in this many
    private const int DeathBlowOneIn = 4, DeathBlowTimes = 4;

    // looked at once, when it is made: nearly every monster has none of this and reads nothing more of it
    private readonly bool _hasStates, _hasDeathBlow;

    private static (bool States, bool DeathBlow) StatesOf(MonsterData proto)
    {
        bool Has(EAiFlags flag, byte value) => value > 0 && (proto.AiFlag & flag) != 0;
        return (Has(EAiFlags.BERSERK, proto.BerserkPoint) || Has(EAiFlags.STONE_SKIN, proto.StoneSkinPoint) || Has(EAiFlags.GOD_SPEED, proto.GodSpeedPoint),
            Has(EAiFlags.DEATH_BLOW, proto.DeathBlowPoint));
    }

    /// <summary>Its hits are twice as strong, before the defence. Stays until the fight is over, whatever its life does</summary>
    internal bool Berserk { get; private set; }

    /// <summary>It hits at the fastest pace a monster has. Stays until the fight is over</summary>
    internal bool GodSpeed { get; private set; }

    /// <summary>It takes half of every hit: looked at on each hit, with the life before it</summary>
    internal bool StoneSkinned => _hasStates && Under(EAiFlags.STONE_SKIN, Proto.StoneSkinPoint);

    internal float DamageMultiplier => Berserk ? Proto.DamageMultiply * 2 : Proto.DamageMultiply;

    // a value above 100 counts as 100 (MonsterManager warns at the start)
    private bool Under(EAiFlags flag, byte percent) =>
        percent > 0 && (Proto.AiFlag & flag) != 0 && Health * 100 / Math.Max(1, MaxHealth) < Math.Min((int)percent, 100);

    /// <summary>It is in reach and about to hit: the states its life has come to begin</summary>
    internal void EnterStates()
    {
        if (!_hasStates) return;
        Berserk |= Under(EAiFlags.BERSERK, Proto.BerserkPoint);
        GodSpeed |= Under(EAiFlags.GOD_SPEED, Proto.GodSpeedPoint);
    }

    /// <summary>The fight is over (the target lost or dead)</summary>
    internal void EndStates() => (Berserk, GodSpeed) = (false, false);

    /// <summary>The damage of a hit or a skill of this monster on <paramref name="victim"/>, after the defence: a death blow is four times as much. Never on a warrior</summary>
    internal int DeathBlow(PlayerEntity victim, int damage)
    {
        if (!_hasDeathBlow || damage <= 0 || victim.Job == EPlayerClass.WARRIOR) return damage;
        return Random.Next(1, 101) <= Proto.DeathBlowPoint && Random.Next(0, DeathBlowOneIn) == 0
            ? (int)Math.Min(int.MaxValue, (long)damage * DeathBlowTimes)
            : damage;
    }
}
