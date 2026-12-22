# Caps on the bonuses against classes and humans (BAL-15, BAL-14)

Owner: `gameplay-engineer`, with the `game-designer`. Decision source: section 4.4 of `game-loop-and-balance.md`.

## What is limited, and where

The sum of everything that gives a point (worn items and their stones, the item's own bonuses, the sash's absorbed
bonus, affects and passives) is limited **when the point is read**, in `PlayerEntity.GetPoint` (`BonusCaps.Read`). Every
reader sees the same number, so the hit, the points packet (the character window) and `/state` cannot disagree.

| Point | Apply | Cap | Read by | Seen in the character window |
|---|---|---|---|---|
| `ATTACK_BONUS_HUMAN` | `ATTACK_BONUS_HUMAN` | 30 % of the sum | `Entity.CalculateAttackBonus` (a player victim) | the capped value (30 for a sum of 50) |
| `ATTACK_BONUS_WARRIOR`, `_ASSASSIN`, `_SURA`, `_SHAMAN` | `ATTACK_BONUS_<class>` | 30 % each | `CalculateAttackBonus`, the victim's job | capped |
| `RESIST_WARRIOR`, `_ASSASSIN`, `_SURA`, `_SHAMAN` | `RESIST_<class>` | 30 % each | `CalculateAttackBonus`, the victim's resistance to the attacker's job | capped |
| Races (animal, orc, mystic, undead, devil, insect...), monsters, stones, bosses, elements | `ATTACK_BONUS_<race>` ... | none | `CalculateAttackBonus` against monsters | as summed |
| Critical, penetration and their resistances | `CRITICAL_PCT`, `PENETRATE_PCT`, `ANTI_*` | none here (soft cap on normal hits is a separate decision, 5.3) | `Entity.Damage` | as summed |

A negative sum reads as 0 (as every point). Monsters have no such points from items: their values come from the monster
table and are not capped.

The item tables keep the classic maximum of `ATTACK_BONUS_HUMAN` (1/2/3/5/10 %, `docs/design/data/item_attr.txt`): five pieces
at level 5 add up to 50 %, which counts as 30 %. A player does not lose the piece, only what is above 30 %.

## BAL-14: the penetration resistance passive on normal hits

The passive (skill `PENETRATION_RESISTANCE`) adds its value through its skill's point-on, as every passive. When that is
`ANTI_PENETRATE_PCT` it is the same point as the items' resistance (`RESIST_PENETRATE`), and `Entity.Damage` subtracts that
point from the attacker's penetration chance on normal hits as on skills (`Entity.PenetrateChance`: the raw percentage on a
normal hit, the soft cap on a skill, less the resistance, never below zero). Without the passive the chance is what it was.
The skill's own table is data we do not ship in the repository: a pack whose passive uses another point-on has to set
`ANTI_PENETRATE_PCT` there.

## Tests

`BonusCapsTests` (the case table), `EquipmentBonusTests` (items and affects summed, the damage of 50 % against humans, a
resistance of 45 %, the packet values, the passive), `NormalHitTests` (`PenetrateChance` table and a hit with and without
resistance), `ItemAttributeDesignTablesTests` (the new maximum).
