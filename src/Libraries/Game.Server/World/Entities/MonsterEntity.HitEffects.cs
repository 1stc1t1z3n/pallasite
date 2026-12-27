using Pallasite.API.Game.Types.Entities;
using Pallasite.Game.Extensions;
using Pallasite.Game.Skills;

namespace Pallasite.Game.World.Entities;

/// <summary>
/// What the monster table gives a monster's plain hit: the chances, in percent of the hits, to slow, poison, stun, be critical, pierce and take SP
/// (<c>Enchantments</c> and <c>DrainSp</c>). The effects themselves are the ones of a player's hit
/// </summary>
public partial class MonsterEntity
{
    // the columns of Enchantments, in the table's order: curse, slow, poison, stun, critical, penetrate. Curse has no effect yet
    private const int SlowColumn = 1, PoisonColumn = 2, StunColumn = 3, CriticalColumn = 4, PenetrateColumn = 5;

    private static readonly GameOptions DefaultEffects = new();
    private readonly GameOptions _effects;

    /// <summary>Set while the bolt of a magic monster lands: its plain hit, unlike its skills</summary>
    internal bool Bolting { get; set; }

    internal int StunRestSeconds => _effects.Battle.MonsterStunRestSeconds;

    private int Scaled(long tableValue) => (int)(Math.Min(tableValue, 100) * _effects.Battle.MonsterEffectChancePercent / 100);

    private int EffectChance(int column) => column < Proto.Enchantments.Length ? Scaled(Proto.Enchantments[column]) : 0;

    /// <summary>This monster's plain hit landed on <paramref name="victim"/>, who lived, and took <paramref name="dealt"/> of life</summary>
    internal void LeaveOnVictim(PlayerEntity victim, int dealt)
    {
        PlayerSkills.Afflict(this, victim, EffectChance(PoisonColumn), EffectChance(StunColumn), EffectChance(SlowColumn), _effects.Skills);
        PlayerEntity.BurnMana(this, victim, dealt, Scaled(Proto.DrainSp), _effects.Battle.MonsterSpDrainPercent);
    }

    /// <summary>A monster of the table with SP drain: each hit a player lands on it costs him that much SP, down to none (no draw, no setting)</summary>
    internal void DrainSpiritOf(PlayerEntity attacker)
    {
        var taken = Math.Min(attacker.Mana, Proto.DrainSp);
        if (taken <= 0) return;
        attacker.Mana -= taken;
        attacker.SendPointChange(EPoint.SP, (int)-taken);
    }
}
