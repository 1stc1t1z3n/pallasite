# The magic blow of a monster

A monster whose battle type in `mob_proto` is MAGIC (29 kinds on the maps) hits from a distance with a bolt. Code: `Entity.MagicAttack`, the range in
`SimpleBehaviour.HitRange`. Tests: `MonsterMagicHitTests`, `MonsterMagicTests`. The other kind with no blow of its own, SPECIAL, is the stones' (8001 to 8027
and 8101 to 8114 in the realm's table): the special kind is the stones', which have no blow.

## The value, in order

| Step | Rule | Comes from |
|---|---|---|
| 1. The hit | The same value as a melee monster's: attack grade (`level x 2 + St x 2`), twice a draw between the two numbers of the damage range, the hit rate, then the level again (`AttackBeforeVictim`) | `mob_proto`: level, St, Dx, damage range |
| 2. Event rate | `Game:Battle:MobDamageRate` percent, on a hit against a player | options |
| 3. Element | Less 0.3 % per point of the victim's resistance to the monster's element (its attack race flags) | `mob_proto` race flags, victim's resistances |
| 4. Multiplier | times the monster's `DamageMultiply` | `mob_proto` |
| 5. Defence | Minus the victim's defence in full: `grade x (100 + bonus) / 100`. The monster's own grade is `level + Ht + Defence` | victim's gear |
| 6. Floor | Under 3 becomes a draw of 1 to 5 | rule of every hit |
| 7. Magic resistance | `value x (100 - r) / 100`; at 100 and more it is 0, never a heal | victim's `RESIST_MAGIC` |

Steps 1 to 6 are the function of the melee hit (`MeleeAttackValue`), so the two cannot drift apart; a test compares the two with fixed dice.

## What counts and what does not

The blow is dealt as a **skill's** damage (`EDamageType.MAGIC`): the victim's defence against skills lowers it (99 % at most). It is not a normal hit, so
**block and dodge do not apply**, there is no reflection, and the resistances to swords, two-handed, daggers, bells, fans and arrows play no part.
A death by it is a death by a monster (experience loss as any monster's), and it counts as taking part in a fight. Nothing on the dead and nothing in a
zone without PvP, as every hit.

**What a plain hit leaves:** the bolt is the monster's plain hit, so the chances of the monster table (slow, poison, stun, critical, piercing) go
with it as with a melee hit, the critical and the piercing chance not capped. Its skills have none of them.

The SP drain of the table also works the other way: each hit a player lands (plain or skill, not a tick of poison or a reflected hit) on such a monster costs the player that many SP, down to none. No setting. The plain hit of the monster itself takes SP only with
`Game:Battle:MonsterSpDrainPercent` above 0 (our addition, off by default).

**The magic attack bonus counted twice; for a monster it is 0.** `AttackBeforeVictim` adds the attacker's `MAGIC_ATTACK_BONUS` to the percentages of the
attack, and `Damage` for MAGIC multiplies by it again. A monster has the point at 0 (it is not in `MonsterEntity.GetPoint`), so for it
neither counts. For a player's magic skill both apply; whether that is right is a question of the skills, not of this blow, and is not changed here.

## Range and pace

- It walks in to 80 % of its attack range (`GetPreferredApproachDistance`, as the archers) and **hits up to 115 % of the range** from where it stands. The other
  battle types hit at their range as before.
- The targeting packet (`ProjectilePacket`, as the archers') goes first and the hit follows in the same tick.
- How often it hits is not changed: the monster's own pace, from its attack motion and attack speed (`MonsterEntity.AttackInterval`).
