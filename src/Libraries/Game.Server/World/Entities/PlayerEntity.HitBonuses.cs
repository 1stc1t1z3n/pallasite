using Pallasite.API.Extensions;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;

#pragma warning disable CA5394 // the game's dice: not a security use

namespace Pallasite.Game.World.Entities;

/// <summary>
/// The item bonuses that work on a hit: the share of the damage taken back as life or spirit, mana burn, the spirit when hit, and the life and spirit of a kill.
/// All of it runs on a hit that did damage and nothing runs per tick (a tick of players with no fight is not slower)
/// </summary>
public partial class PlayerEntity
{
    private readonly int _manaBurnPercent, _killRecoverPercent, _hitSpRecover, _reflectPercent, _stealOneIn, _skillStealChance;

    /// <summary>
    /// The life and spirit steal of a plain hit or shot that did <paramref name="damage"/> (after the critical and the piercing): on one hit in <see cref="_stealOneIn"/>, each of the two on
    /// its own draw, the bonus is the percent of the smaller of the damage and what the victim has that comes to this player. The victim loses the same on top of the damage
    /// (<paramref name="victimLife"/>, <paramref name="victimSpirit"/>); a monster has no spirit to lose, so its spirit is only the base of the spirit stolen
    /// </summary>
    internal void StealOfAHit(Entity victim, int damage, out long victimLife, out long victimSpirit)
    {
        victimLife = 0;
        victimSpirit = 0;
        if (Dead || damage <= 0) return;
        var hp = GetBonus(EApplyType.STEAL_HP);
        if (hp > 0 && Random.Next(_stealOneIn) == 0)
        {
            var amount = Math.Min(Math.Min(damage, victim.Health) * (long)hp / 100, victim.Health); // the bonus has no limit, what is taken never passes the life he has
            if (amount > 0)
            {
                Restore(EPoint.HP, amount);
                victimLife = amount;
            }
        }

        var sp = GetBonus(EApplyType.STEAL_SP);
        if (sp > 0 && Random.Next(_stealOneIn) == 0)
        {
            var had = victim is PlayerEntity target ? target.Mana : victim.Health; // a monster's share is of its life, and it loses nothing
            var amount = Math.Min(Math.Min(damage, had) * (long)sp / 100, had);
            if (amount > 0)
            {
                Restore(EPoint.SP, amount);
                if (victim is PlayerEntity) victimSpirit = amount;
            }
        }

        // what a skill gives back is a rule of its own, after the items': its own roll, the victim loses nothing, and the percent is of his life (also for spirit)
        var skillHp = GetBonus(EApplyType.SKILL_HIT_HP);
        if (skillHp > 0 && Random.Next(1, 101) <= _skillStealChance)
        {
            var amount = Math.Min(Math.Min(damage, victim.Health) * (long)skillHp / 100, victim.Health); // a table value above 100 never gives back more than he had
            if (amount > 0) Restore(EPoint.HP, amount);
        }

        var skillSp = GetBonus(EApplyType.SKILL_HIT_SP);
        if (skillSp > 0 && Random.Next(1, 101) <= _skillStealChance)
        {
            var amount = Math.Min(Math.Min(damage, victim.Health) * (long)skillSp / 100, victim.Health); // a table value above 100 never gives back more than he had
            if (amount > 0) Restore(EPoint.SP, amount);
        }
    }

    /// <summary>
    /// This player's hit on <paramref name="victim"/> did <paramref name="dealt"/> (the life it had, at most): mana burn fires with the bonus as its percent of chance
    /// and takes the configured share of the damage from a player's SP
    /// </summary>
    internal void BonusesOfAHit(Entity victim, int dealt)
    {
        if (Dead || dealt <= 0) return;
        if (victim is PlayerEntity target) BurnMana(this, target, dealt, GetBonus(EApplyType.MANA_BURN_PCT), _manaBurnPercent);
    }

    /// <summary>With <paramref name="chance"/> percent, <paramref name="percent"/> % of <paramref name="dealt"/> goes from the SP of <paramref name="target"/> (no draw without a chance)</summary>
    internal static void BurnMana(Entity attacker, PlayerEntity target, int dealt, int chance, int percent)
    {
        if (chance <= 0 || target.Mana <= 0 || attacker.Random.Next(1, 101) > chance) return;
        var taken = Math.Min(target.Mana, (long)dealt * percent / 100);
        if (taken <= 0) return;
        target.Mana -= taken;
        target.SendPointChange(EPoint.SP, -taken);
    }

    /// <summary>This player was hit and took damage: with the bonus as its percent of chance, some spirit comes back</summary>
    internal void BonusesOfBeingHit()
    {
        var chance = GetBonus(EApplyType.DAMAGE_SP_RECOVER);
        if (chance > 0 && !Dead && Random.Next(1, 101) <= chance) Restore(EPoint.SP, _hitSpRecover);
    }

    /// <summary>This player killed a monster: with the bonus as its percent of chance, the configured share of the maximum comes back</summary>
    internal void BonusesOfAKill()
    {
        if (Dead) return;
        var hp = GetBonus(EApplyType.KILL_HP_RECOVER);
        if (hp > 0 && Random.Next(1, 101) <= hp) Restore(EPoint.HP, GetPoint(EPoint.MAX_HP) * (long)_killRecoverPercent / 100);
        var sp = GetBonus(EApplyType.KILL_SP_RECOVER);
        if (sp > 0 && Random.Next(1, 101) <= sp) Restore(EPoint.SP, GetPoint(EPoint.MAX_SP) * (long)_killRecoverPercent / 100);
    }

    /// <summary>
    /// The reflect bonuses: a plain melee hit (reflect melee) or a magic one (reflect curse) that left this player alive comes back on the attacker with a chance of the
    /// bonus in percent, <see cref="_reflectPercent"/> of its damage. The reflected hit is of its own kind, so it is never reflected, stolen from or afflicted again
    /// </summary>
    internal void BonusesOfReflect(Entity attacker, EDamageType type, int damage)
    {
        var apply = type switch { EDamageType.NORMAL => EApplyType.REFLECT_MELEE, EDamageType.MAGIC => EApplyType.REFLECT_CURSE, _ => EApplyType.NONE };
        if (apply == EApplyType.NONE || attacker == this || attacker.Dead) return;
        var chance = GetBonus(apply);
        if (chance <= 0 || Random.Next(1, 101) > chance) return;
        var back = (int)((long)damage * _reflectPercent / 100);
        if (back > 0) attacker.Damage(this, EDamageType.SPECIAL, back);
    }

    /// <summary>
    /// The dark protection: the bonus in percent of the damage of a hit is taken from the spirit one for one, as far as it lasts; the rest hits the life. Our own
    /// rule (the percent is the skill's value). Returns what the spirit took
    /// </summary>
    internal int ShieldedByMana(int damage)
    {
        var share = Math.Clamp(GetBonus(EApplyType.MANASHIELD), 0, 100);
        if (share == 0 || Mana == 0) return 0;
        var taken = (int)Math.Min(Mana, (long)damage * share / 100);
        if (taken <= 0) return 0;
        Mana -= taken;
        this.SendPointChange(EPoint.SP, -taken);
        return taken;
    }

    private void Restore(EPoint point, long amount)
    {
        if (amount <= 0) return;
        var life = point == EPoint.HP;
        var before = life ? Health : Mana;
        var after = Math.Min(GetPoint(life ? EPoint.MAX_HP : EPoint.MAX_SP), before + amount);
        if (after <= before) return;
        if (life) Health = after;
        else Mana = after;
        this.SendPointChange(point, after - before);
    }
}
