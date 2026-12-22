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

## Proposal, not built: block and dodge (S2-37, PR 23)

PR 23 reads `BLOCK` and `DODGE` with no cap: a roll of 1 to 100 at or below the point misses, so 100 would make a player
immune to normal melee hits (block) or normal arrows (dodge). How high can the points really go with the data we have?

| Source | Block | Dodge | Why |
|---|---|---|---|
| Normal bonus draw (`item_attr.txt`) | 15 (level 5, shield only) | 15 on the shoes and 15 on the helmet = 30 | one shield, one pair of shoes and one helmet are worn; a bonus is drawn once per item; the table has no other piece with them |
| Rare bonuses (`item_attr_rare.txt`) | 0 | 0 | neither is in the rare table |
| Bonus switch and add | the same pieces, the same maximum | the same | they draw from the same table |
| Sash | 0 | 0 | the sash absorbs only the weapon or body armour (section "Sash" of `item-bonuses.md`), which cannot carry them |
| Proto applies of an item | not in the repository | not in the repository | the item data is the pack's; a shield or a set with a fixed `BLOCK` apply adds to the draw |
| Skills, buffs, costumes | not in the repository | not in the repository | the skill table is data we do not ship; PR 23 documents every class starting at 0 |

So **with our own tables the best equipment of level 99 gives 15 % block and 30 % dodge**, and nothing in the repository
can reach 100. What can is data we do not control: a pack's item with a large apply, a skill with a large point-on, or a
bug. Both points also only touch one kind of hit (block: normal melee; dodge: normal arrows), never skills.

Proposal for the `game-designer` to accept or change: limit both to **50 %** where the point is read, in the same place and
with the same helper as the caps above (`BonusCaps`, one more row: `BLOCK`, `DODGE`, limit 50). It never bites with our
own tables (15 and 30) and leaves room for a pack's fixed applies and a skill of a few tens of percent; at 50 % a player
still takes half of the normal hits, so the time to kill of section 4.4 (never below 3 s, 6 to 12 s with server
equipment) does not stretch past double for the normal-hit builds. A tighter pair (block 30, dodge 40) is possible if
packs are expected to add a lot; a cap of 100 is the same as none. The limit would be one number in the class and
`Read` would clamp the point, so the packet and `/state` show the same value the roll uses. Nothing of this is in the
code until the owner answers.
