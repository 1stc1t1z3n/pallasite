# Random item bonus tables (bonuses 1–5 and 6–7)

Owner: `game-designer` (with the `gameplay-engineer`). Date: 20 Dec 2026. Phase 2: add and switch bonuses.

We do not have the original server's `item_attr` or `item_attr_rare`: in the original they come from DB
tables and we have no dump. These tables are **our own design**. The values stay close to the classic and
were taken from public sources (below) and from the analysis in `game-loop-and-balance.md`. We did not
copy any file or dump.

**Data files** (in the format `ItemAttributeTables` already reads, F2-17):

- `docs/design/data/item_attr.txt`: bonuses 1 to 5, with 45 lines.
- `docs/design/data/item_attr_rare.txt`: bonuses 6 and 7, with 21 lines.

To use them, copy the two files to the server's data folder (`item_attr.txt` and
`item_attr_rare.txt`).

Each line has these columns:

- `apply`: the name of the `EApplyType`.
- `weight`: the relative probability of the bonus.
- `lv1`–`lv5`: the value at each level.
- The maximum level for each item type, in this order: `weapon body wrist foots neck head shield
  ear`. 0 means the bonus is never drawn for that type.

## How the tables are used (rules already in the server)

The following points describe the current code (`ItemBonuses`). They are not new decisions.

- **Add (bonuses 1–5):**
  - The chance of success depends on how many bonuses the item already has: 100/80/60/50/30 %.
  - The level is drawn with 40/50/10/0/0 % for levels 1 to 5.
  - The bonus is drawn by weight among those that can be drawn for that item type. One the item
    already has is never drawn, including those from the proto.
  - The level drawn is capped at the maximum of that item type's column.
- **Switch (bonuses 1–5):** all bonuses are drawn again. The level is drawn with 0/10/40/35/15 %, or with
  0/10/50/39/1 % with item 76014.
- **Rare (bonuses 6–7):**
  - The draw is uniform. The weight is ignored, so it is set to 1.
  - The bonus is always drawn at the maximum level of the item type, so the item type's column picks
    the value. Example: rare Max HP gives 500 on armor and 200 on the other pieces.

## Bonuses 1–5

Legend of the item type columns: Weapon, Body (armor), Wrist (bracelet), Foots (shoes),
Neck (necklace), Head (helmet), Shield, Ear (earrings). 5 means the bonus is drawn up to
level 5 on that item type and — means it is not drawn.

| Bonus (`EApplyType`) | Weight | Lv. 1–5 | Where it is drawn |
|---|---|---|---|
| Strong against animals, orcs, mystics, undead and devils (`ATTACK_BONUS_ANIMAL`/`ORC`/`MILGYO`/`UNDEAD`/`DEVIL`) | 10 each | 2/4/6/10/20 % | Weapon, Wrist, Head, Shield, Ear |
| Strong against half-humans (`ATTACK_BONUS_HUMAN`) | 4 | 1/2/3/5/10 % | Weapon, Wrist, Head, Shield, Ear |
| Attack value (`ATT_GRADE_BONUS`) | 6 | 5/10/15/30/50 | Body |
| Cast speed (`CAST_SPEED`) | 6 | 2/4/6/10/20 % | Weapon, Body |
| Attack speed (`ATTACK_SPEED`) | 4 | 1/2/3/5/8 % | Foots, Head |
| Movement speed (`MOV_SPEED`) | 6 | 2/4/6/10/20 % | Ear |
| Critical hit (`CRITICAL_PCT`) | 3 | 1/2/3/5/10 % | Weapon, Foots, Neck |
| Piercing hit (`PENETRATE_PCT`) | 3 | 1/2/3/5/10 % | Weapon, Wrist |
| Poison, stun and slow (`POISON_PCT`, `STUN_PCT`, `SLOW_PCT`) | 8, 6, 6 | 1/2/3/5/8 % | Poison: Weapon, Head. Stun: Weapon, Foots, Neck. Slow: Weapon, Foots |
| Poison resistance (`POISON_REDUCE`) | 8 | 1/2/3/4/5 % | Ear |
| Defense against stun and slow (`IMMUNE_STUN`, `IMMUNE_SLOW`) | 3 each | 1 (level 1) | Shield |
| STR, DEX, INT and VIT (`STR`, `DEX`, `INT`, `CON`) | 8 each | 2/4/6/8/12 | Weapon, Shield |
| Max HP (`MAX_HP`) | 5 | 500/1000/1500/2000 (max level 4) | Body, Wrist, Foots, Neck |
| Max SP (`MAX_SP`) | 8 | 10/20/30/50/80 | Body, Wrist, Foots, Neck |
| HP and SP regeneration (`HP_REGEN`, `SP_REGEN`) | 8 each | 4/8/12/20/30 % | Neck, Head |
| Damage absorbed as HP (`STEAL_HP`) | 4 | 1/2/3/5/10 % | Body, Wrist |
| Damage absorbed as SP (`STEAL_SP`) | 6 | 1/2/3/5/10 % | Body, Neck, Head |
| Steal SP (`MANA_BURN_PCT`) | 6 | 1/2/3/5/10 % | Wrist, Ear |
| Defense against sword, two-handed, dagger, bell, fan and arrow (`RESIST_SWORD`/`TWO_HAND`/`DAGGER`/`BELL`/`FAN`/`BOW`) | 8 each | 2/4/6/10/15 % | Body, Foots, Neck, Ear |
| Resistance to fire, lightning and wind (`RESIST_FIRE`/`ELEC`/`WIND`) | 8 each | 2/4/6/10/15 % | Body, Wrist, Head |
| Magic resistance (`RESIST_MAGIC`) | 4 | 2/4/6/10/15 % | Body, Wrist, Head |
| Dodge arrows (`DODGE`) | 6 | 2/4/6/10/15 % | Foots, Head |
| Block hits (`BLOCK`) | 5 | 2/4/6/10/15 % | Shield |
| Reflect melee hits (`REFLECT_MELEE`) | 5 | 1/2/3/6/10 % | Body, Shield |
| EXP and yang double bonus (`EXP_DOUBLE_BONUS`, `GOLD_DOUBLE_BONUS`) | 6 each | 2/4/6/8/20 % | Foots, Neck, Shield |
| Double items (`ITEM_DROP_BONUS`) | 6 | 2/4/6/8/20 % | Wrist, Ear |

## Bonuses 6–7 (rare)

The "Value per item type" column gives the value the bonus has on each piece, because the rare one is always drawn
at the maximum level of that piece.

| Bonus | Lv. 1–5 | Value per item type |
|---|---|---|
| Attack value (`ATT_GRADE_BONUS`) | 5/10/20/35/50 | 50 on the weapon, 20 on the other pieces |
| Max HP (`MAX_HP`) | 50/100/200/350/500 | 500 on armor, 200 on the other pieces |
| Max SP (`MAX_SP`) | 5/10/20/40/80 | 80 on the necklace, 20 on the other pieces |
| Poison and poison resistance (`POISON_PCT`, `POISON_REDUCE`) | 1/2/3/4/5 % | 5 % on all pieces |
| Damage absorbed as SP (`STEAL_SP`) | 1/1/2/2/3 % | 3 % on all pieces |
| Damage absorbed as HP (`STEAL_HP`) | 1/1/2/2/3 % | 3 %, only on shoes |
| Strong against monsters (`ATTACK_BONUS_MONSTER`) | 2/4/6/8/10 % | 10 %, only on the weapon |
| Strong against metin stones (`ATTACK_BONUS_STONE`) | 3/4/5/6/8 % | 8 %, on the weapon and the necklace |
| Strong against bosses (`ATTACK_BONUS_BOSS`) | 1/2/3/4/5 % | 5 %, only on the necklace |
| Strength of lightning, fire, ice, wind, earth and dark (`ATTACK_BONUS_ELEC`…`DARK`) | 2/4/6/8/10 % | 10 %, only on the weapon |
| Resistance to magic, ice, earth and dark (`RESIST_MAGIC`, `RESIST_ICE`/`EARTH`/`DARK`) | 1/2/3/5/8 % | 8 %, only on armor |
| Fall resistance (`IMMUNE_FALL`) | 1 | Only on armor |

## Balance decisions

1. **Maximum level 99 and a 20 % cap on the sash (owner's decisions, 2026-12-20).**
   - The levels in the tables are bonus levels, not character levels, so the cap of 99 does not change
     the values.
   - The sash absorbs at most 20 % of the bonuses of the weapon or the armor. Examples: 10 % critical
     becomes 2 % and 2000 HP becomes 400. No absorbed bonus reaches half of level 5 of
     a piece.
2. **Critical and piercing are seldom drawn (weight 3).**
   - Added up, the items reach 30 % critical (weapon, necklace and shoes at level 5) and 20 % piercing.
   - Level 5 is rare: 1 % on the switch with 76014 and 15 % on the normal switch. A set with 30 %
     critical costs a lot.
   - The soft cap on normal hits (BAL-06, section 4.4) holds the peak.
3. **Bonus against half-humans at the classic values (1/2/3/5/10 %) and with a low weight (4).**
   - Added up over the five pieces where it can be drawn, it gives 50 % at most. There is no rare one against humans.
   - **There is no cap** on the bonuses against class and human, or on the resistances to class (owner's decision:
     whoever has the better equipment wins, as in the original). `CalculateAttackBonus` and `GetPoint` count the sum in
     full; the weight of 4 and the odds of level 5 are what keep the top rare.
4. **No bonus against class (`ATTACK_BONUS_WARRIOR`…) or class resistances in 1–5 or in the
   rare ones.**
   - In the classic they came from specific items and not from the draw.
   - Putting them in the draw would decide PvP by equipment (section 4.3, point 5).
5. **Elements.**
   - The strength against elements and the resistances to ice, earth and dark are only drawn in the rare ones.
   - The resistances to fire, lightning and wind are in bonuses 1–5, as in the classic.
   - All of this only counts against monsters (F2-03), not in PvP.
   - On the weapon, the six elements are 6 of the 14 possible rare ones. This is on purpose: the weapon is the PvE piece.
6. **Contained rares.** Outside each rare's main piece, the value stays at about half or
   less of level 5 of bonuses 1–5, so as not to compete with the bonus switch or with the sash. The
   exceptions are on purpose:
   - 50 attack on the weapon, which does not have that bonus in 1–5;
   - 500 HP on armor;
   - 80 SP on the necklace.
7. **Left out** are the bonuses that do not exist in our `EApplyType`:
   - claw (lycan) and bleeding;
   - "resistance to half-humans";
   - "block piercing";
   - "bonus 1–5 +";
   - bonuses of specific skills.

   The "% of the total" values of the recent rare ones became fixed values.

## Highest sums with no caps (from our tables)

With no cap on the bonuses of the equipment (owner's decision), what a character can reach **from the draw tables of this
folder** (`data/item_attr.txt`, `data/item_attr_rare.txt`) is the best level of each bonus on every piece that can carry it. One
piece never carries the same bonus twice (an apply the item already has is not drawn), so the sum is one value per piece.

| Point | Pieces that can carry it (level 5 values) | Highest sum from the tables | Reaches 100? |
|---|---|---|---|
| `BLOCK` | shield: 15 % (not in the rare table) | **15 %** | No |
| `DODGE` | shoes 15 % + helmet 15 % (not in the rare table) | **30 %** | No |
| `RESIST_WARRIOR`, `RESIST_ASSASSIN`, `RESIST_SURA`, `RESIST_SHAMAN` (class) | none: no class resistance is drawn (decision 4) | **0 %** | No |
| `RESIST_SWORD`, `RESIST_TWO_HAND`, `RESIST_DAGGER`, `RESIST_BELL`, `RESIST_FAN`, `RESIST_BOW` (weapon type, one each) | body, shoes, neck and ear: 15 % each | **60 %** | No |
| `RESIST_FIRE`, `RESIST_ELEC`, `RESIST_WIND` (element, one each) | body, wrist, helmet: 15 % each | **45 %** | No |
| `RESIST_MAGIC` | body, wrist, helmet: 15 % each (the rare 8 % on the body is lower) | **45 %** | No |

**Where the weapon-type resistances count (normal hits).** The victim's `RESIST_SWORD`, `RESIST_TWO_HAND`, `RESIST_DAGGER`, `RESIST_BELL` or
`RESIST_FAN` (by the weapon the attacker holds) or `RESIST_BOW` (an arrow) takes its percent from the hit **before the defence** is
subtracted, in full and with no limit: the same place a skill takes it (`SkillDamage.Mitigate`), and the same formula
(`damage × (100 − resist) / 100`). Bare hands and monsters have no weapon, so nothing is taken from them. At 100 or more the hit is cut to nothing and then
the scratch of 1 to 5 of any hit under 3 remains (never a heal). The skills keep taking it on their own path, so no hit takes it twice.
Before this the sword, two-handed, dagger, bell and fan resistances did nothing on normal hits, and the bow's was taken after the defence.

So **no point that makes a hit miss, or that cuts a class's damage to nothing, reaches 100 from the tables**: block 15 and
dodge 30 are the two that decide a hit, and the class resistance is 0. The sash cannot change that: it absorbs only from a weapon
or body armour (20 % of the value), and neither carries block, dodge or a class resistance.

What 100 does: block or dodge at 100 or more always misses (the roll is 1 to 100, at or below the point). A resistance at 100 or
more (class, or weapon type, bow or magic on a skill) cuts the hit to 0 or under it, and then the rule for any hit under 3 gives a scratch of 1
to 5: it never stops the hit and never heals (pinned in `AttackBonusTests` and `SkillDamageTests`).

What the tables do **not** cover, and so what could push a sum higher (all data we do not ship):
- `BLOCK`, `DODGE` and class resistances written into an `item_proto` of a pack (the proto applies of costumes, set pieces,
  rings and special items);
- the item bonus of a metin stone put in a socket;
- passive and buff skills that add to the point (the ninja's dodge skills, for one).

The server counts all of these in the same point without a limit, so the only way to know the highest real value of a server is to read
its own `item_proto`, stones and skill data. The `/state` command shows the sum of a character. A report that lists the sum of the
three points over the protos of a pack is a small tool to write when a pack is chosen.

## What each bonus does today (audit of 24 Dec 2026)

Reading of `main` after PR 324. Nothing here changes code. "Reads" means a server place consumes the bonus; `GetBonus` sums the worn
items, the stones and the affects (so a skill's buff is the same bonus as an item's). The skill and item data of a real pack are not in
the repository: where a pack may or may not use a bonus, the last column says what we know from our own tables.

Test world (a throwaway test, not committed): a bare-handed player hits a monster, and a monster hits a player, with a bonus added as an
affect. A monster's hit on a player with `DEF_GRADE_BONUS` 50 went from 61 to 10; with `NORMAL_HIT_DEFEND_BONUS`, `REFLECT_MELEE`,
`SKILL_DEFEND_BONUS`, `RESIST_SWORD` or `HP_REGEN` it stayed 61, and the monster lost nothing from the reflect. On the attacker's side the
bare hand does 5 (the scratch rule of a hit under 3), so the test could not show a percentage change, not even for
`ATTACK_BONUS_MONSTER` which is known to work; `CRITICAL_PCT` doubled it, and `STEAL_HP`, `STEAL_SP`, `MANA_BURN_PCT`,
`KILL_HP_RECOVER` and `DAMAGE_SP_RECOVER` moved no HP or SP of the player. For the attacker's percentages the grep of the consumers is the evidence.

### Done (reads the bonus)

| Bonus | Plain hit | Shot | Skill | Monster | Player | Where |
|---|---|---|---|---|---|---|
| `MAX_HP`, `MAX_SP`, `MAX_HP_PCT`, `MAX_SP_PCT` | yes | yes | yes | n/a | yes | `PlayerEntity.GetPoint` (`MaxWithBonus`, caps 3500 and 800 on the percentage) |
| `STR`, `DEX` | yes | yes | yes | n/a | yes | `GetPoint` (`BodyStat`) |
| `ATT_GRADE_BONUS`, `DEF_GRADE_BONUS`, `DEF_GRADE` | yes | yes | yes (formula `atk`, `def`) | n/a | yes | `GetPoint` ATTACK_GRADE and DEFENCE_GRADE |
| `ATTACK_SPEED`, `MOV_SPEED` | yes | yes | yes | n/a | yes | counted speeds (`CalculateAttackSpeed`, `CalculateMovement`), swing budget |
| `CAST_SPEED` | n/a | n/a | cooldown only | n/a | n/a | `PlayerSkills.cs` (cooldown) |
| `CRITICAL_PCT`, `PENETRATE_PCT` | yes | yes | yes (soft cap) | yes | yes | `Entity.Damage` |
| `ANTI_CRITICAL_PCT`, `ANTI_PENETRATE_PCT` | yes | yes | yes | n/a (victim player) | yes | `Entity.Damage` |
| `BLOCK`, `DODGE` | block | dodge | no (as the rule) | n/a | yes | `Entity.Damage` |
| `ATTACK_BONUS_*` race, class, monster, stone, boss, elements | yes | yes | yes (not in a magic hit from the monster side) | yes | human and classes only | `Entity.CalculateAttackBonus` |
| `RESIST_SWORD/TWO_HAND/DAGGER/BELL/FAN/BOW` | yes | yes (bow) | melee and bow skills | monster side from proto | yes | `WeaponResistPoint`, `SkillDamage.Mitigate` |
| `RESIST_WARRIOR/ASSASSIN/SURA/SHAMAN` | yes | yes | yes | n/a | yes | `CalculateAttackBonus` (the attacker's job) |
| `RESIST_FIRE/ELEC/WIND/ICE/EARTH/DARK` | monster elements only | no | monster elements only | n/a | a monster's hit only; no elements in PvP (our rule) | `CalculateAttackBonus`, `SkillElementResist` |
| `RESIST_MAGIC`, `MAGIC_ATTACK_BONUS_PER` | magic hits | n/a | yes | yes | yes | `MagicAttack`, `SkillDamage` |
| `SKILL_DAMAGE_BONUS`, `SKILL_DEFEND_BONUS` | no (skills only) | no | yes | yes | yes | `Entity.Damage` |
| `ATTACK_BONUS` (the point of a form) | yes | yes | yes | n/a | n/a | `AttackBeforeVictim` |
| `BOW_DISTANCE`, `SKILL` | n/a | reach | skill level | n/a | n/a | `FlyTarget`, `PlayerEntity` |
| `GOLD_DOUBLE_BONUS`, `ITEM_DROP_BONUS`, `MALL_GOLD/ITEM/EXP_BONUS` | kills | kills | kills | yes | n/a | `DropProvider`, `PlayerEntity` (experience) |
| `MALL_ATTACK_BONUS`, `MALL_DEF_BONUS` | yes | yes | yes (attack) | yes | yes | `CalculateAttackBonus`, defence |
| `POTION_BONUS` | quick and normal potion | | | | | `ItemUseHandler.DrinkAsync` (the normal potion's pool, `Potions.Pool`, reads it too) |
| `POISON_REDUCE` | n/a | n/a | poison from skills | n/a | yes | `PlayerSkills.Attack` |
| `IMMUNE_STUN`, `IMMUNE_SLOW` | n/a | n/a | stun and slow from skills | n/a | yes | `PlayerEntity.Skills` (`ImmuneFlags`) |
| `CON`, `INT` | yes | yes | yes | n/a | yes | a bonus point counts as a point of HT or IQ: `GetPoint` (HT, IQ), the defence, the life per HT and the spirit per IQ (kept in fields, `StatPointsMax`), the item limits; the stat stops at 0 and 255 |
| `STEAL_HP`, `STEAL_SP` | yes | yes | yes | yes | yes | `PlayerEntity.BonusesOfAHit`: on one plain hit or shot in `Game:Battle:StealOneIn` (10, each of the two on its own draw) the bonus in % of the damage the hit did (at most the life the victim had) comes back as life or spirit, as the public description of the bonus says |
| `MANA_BURN_PCT` | yes | yes | yes | n/a | yes | `BonusesOfAHit`: a chance of the bonus in %; takes `Game:Battle:ManaBurnPercent` (100) % of the damage from a player's SP. Our own amount |
| `DAMAGE_SP_RECOVER` | yes | yes | yes | n/a | yes | `BonusesOfBeingHit`: a chance of the bonus in %; gives back `Game:Battle:HitSpRecover` (5) SP. Our own amount |
| `KILL_HP_RECOVER`, `KILL_SP_RECOVER` | kills | kills | kills | yes | n/a | `BonusesOfAKill`: a chance of the bonus in %; gives back `Game:Battle:KillRecoverPercent` (10) % of the maximum. Our own amount |
| `NORMAL_HIT_DAMAGE_BONUS`, `NORMAL_HIT_DEFEND_BONUS` | yes | yes | no (the skill pair) | yes | yes | `Entity.Damage`, after the critical and the piercing; the defence is capped at 99 % like the skill's |
| `IMMUNE_FALL` | n/a | n/a | n/a | n/a | yes | `Entity.Push`: every push (crush skills, boss pushes, the synced knockback) is refused, 9 times in 10 as the stun and slow immunities; players only, a monster's flag is not read there. The attacker is told the true place of the victim |
| `HP_REGEN`, `SP_REGEN` | n/a | n/a | n/a | n/a | yes | `PlayerEntity` regeneration: each natural step (every 3 s) is bigger by the bonus in percent, counted at `Game:Battle:RegenBonusScalePercent` (100). The way it is counted is our choice, the public sources give only the values |
| `EXP_DOUBLE_BONUS` | kills | kills | kills | yes | n/a | `PlayerEntity.ScaleExperience`: a chance in percent, per kill, of `Game:Battle:ExpDoubleFactor` (2) times the experience; the cut of the level comes after it. No cap of ours |
| `POISON_PCT`, `STUN_PCT`, `SLOW_PCT` | yes | yes | no (a skill has its own table) | yes | yes | `PlayerSkills.AfflictByBonus`, after a plain hit that left the victim alive: a chance of the bonus in %, then the skills' own rules: the poison's level rule, once for a monster and the victim's reduction; the immunity flags; nothing starts over a status already on. Stun lasts `Game:Skills:BonusStunSeconds` (2, and `BonusStunMonsterSeconds` (4) on a monster) and slow `BonusSlowSeconds` (20), the classic's numbers |
| `REFLECT_MELEE`, `REFLECT_CURSE` | yes | yes | yes (a skill's magic hit for the curse) | n/a | yes | `PlayerEntity.BonusesOfReflect`, after a hit that left the wearer alive: a chance of the bonus in %, then `Game:Battle:ReflectPercent` (100) % of the damage goes back as a hit of its own kind (never reflected, stolen from or afflicted again). Melee is for a plain melee hit, curse for a magic one. The amount is our own choice |
| `MANASHIELD` (dark protection, skill 79) | yes | yes | yes | n/a | yes | `PlayerEntity.ShieldedByMana`, called first in `Entity.Damage`: the bonus in % of each hit is taken from the SP one for one, as far as it lasts, and the rest hits the life. Our own rule and our own apply number (100): the client has no point for it, so the affect row sends point 0 |
| `COSTUME_ATTR_BONUS`, `ATTACK_BONUS_*` on sash | by the sash | | | | | `Sash.cs` |

### One plain hit: the order of everything

`Entity.Damage` runs a plain hit (and the part that applies to a skill's) in this order, and `HitOrderTests` pins it with every bonus on one hit:

1. Block or dodge: the hit may end here with nothing else.
2. Critical (x2), then piercing (adds the victim's defence).
3. The plain-hit pair: the attacker's attack bonus, then the victim's defence bonus (capped at 99 %). A skill's hit has its own pair here.
4. Dark protection: the victim's spirit takes its share of the hit; the life takes the rest. From here on "the damage" is what the life took.
5. The damage: the life goes down and the client is told.
6. The attacker's steal of life and spirit, then mana burn. Steps 6 and 7 come from **plain hits and shots only**: not from a skill's hit, from a tick of poison or fire, nor from a reflected hit. Steal counts **the damage the life took**, not the whole hit: the part the dark protection moved to the spirit gives nothing back (a decision: the shield is a defence, not extra damage to feed on).
7. The spirit the victim gets back when hit (after the burn, so a burn cannot be undone by it).
8. The attacker's poison, stun and slow.
9. Reflect, last, so a reflected kill finds everything of the hit done. The reflected hit is of its own kind (never reflected, stolen from or afflicted again) and goes through the same gates as any hit: a safe zone refuses it, and a death by it ends a duel or a match as any kill does.
10. If the life reached 0: the death, and the attacker's kill recovery, experience and drops.

### Does nothing today

"Pack" = whether our own tables (`item_attr*.txt`) can draw it (share of the draw weight of bonuses 1-5, and of the rare ones 6-7).

| Bonus | Classic rule, in our words | Size | Used by |
|---|---|---|---|
| `MELEE_MAGIC_ATTACK_BONUS_PER` | A percentage on the whole hit, melee and magic: the same slot as `ATTACK_BONUS`. | S | not drawn |
| `MAGIC_ATT_GRADE`, `MAGIC_DEF_GRADE` | The magic attack and magic defence grades: the first raises the weapon's magic value in the formulas (`mwep`), the second is taken off a magic hit as the defence is off a melee one. Today the sash adds them and nothing reads them (the player's `MAGIC_ATTACK_GRADE` point is 0). | S | sashes |
| `CURSE_PCT`, `MAX_STAMINA`, `ENERGY`, `EXTRACT_HP_PCT`, `PC_BANG_*` | No known use in a pack and no system behind them (stamina, energy). Leave them. | n/a | none |

### Buffs and debuffs of the skills

The data of a skill says what it changes (`PointOnType` and a second one) and which affect flag it shows. A buff therefore works as far
as the bonus it names is consumed above: attack and defence grades, speeds, critical and piercing, resistances, maximum life and spirit
all work; a buff that names one of the bonuses in the table above does nothing. The flag only changes what the client draws: the server reads
`POISON`, `SLOW`, `STUN`, `FIRE`, the speed potions, `MUYEONG` (the invisibility of the stealth skill) and `REVIVE_INVISIBLE`, and
nothing else.

| Skill | What is built | What is missing | Size |
|---|---|---|---|
| Berserker fury, Aura of the Sword, Strong Body, Enchanted Blade, Enchanted Armor, Swiftness, Attack Up, Feather Walk | their applies (grades, speeds), flag for the client | nothing found; check each against the client's own text | n/a |
| Blessing | the heal and the buff on a member, taking part in a fight | the todo in `Entity.Damage` names it: with a table that gives it defence it already works, so the todo is probably stale | S (check) |
| Dark Protection (flag `MANASHIELD`) | the flag and the affect | while on, a share of every damage taken is paid with spirit instead of life (the share grows with the skill level; with no spirit left the shield ends). Nothing reads the flag | M |
| Reflect (shaman) | the affect | the same hook as `REFLECT_MELEE`; the chance and the share by level | M with the bonus |
| Fear | the affect and the flag | the rule is in the skill's text in the client: it works on the hits the wearer takes (the todo names it), not decided here. Ask the client engineer for the approved text | M |
| Berserker fury | the affect | the same: the todo names it with fear and blessing; read the client's text before building | S to M |
| Dispel, Cure, Life, Add HP | built | | n/a |

The comment `todo handle berserk, fear, blessing skill` and `todo handle reflect melee` in `Entity.Damage` stay true for fear, berserk,
and reflect; `todo calculate hp steal, sp steal, hp recovery, sp recovery and mana burn` stays true for all five. The
`todo reduce damage by weapon type resist` in `RangeAttack` (a monster's shot) is stale: a monster holds no weapon, and a player's bow already
uses `RESIST_BOW` through `WeaponResistPoint`. It can go with the next change to that file.

### Worth building first

1. Done: `CON` and `INT` (M): the only gap that touches a stat people read in the window every day, and a bonus of the tables (5 % of the draw
   weight) and of the potions.
2. Done: `STEAL_HP`, `STEAL_SP`, `MANA_BURN_PCT` (S, one hook in `Entity.Damage` where the todo is): 5 % of the draw (more in the rare ones), a plain Metin2
   bonus players expect, and it lands in one place. Also gives the `KILL_*` and `DAMAGE_SP_RECOVER` hooks next to it.
3. `HP_REGEN`, `SP_REGEN` (S): done.
4. Done: `POISON_PCT`, `STUN_PCT`, `SLOW_PCT` (M): 6.6 % of the draw, and the skill side already has the durations and immunities to reuse.
5. `EXP_DOUBLE_BONUS` (S) and `IMMUNE_FALL` (S): done (the factor of the first is an option, the balance designer may change it).
6. Done: `NORMAL_HIT_DAMAGE_BONUS` and `NORMAL_HIT_DEFEND_BONUS` (S): not drawn by our tables, but a pack's costumes and
   rings may use them; two lines, no new state.
7. Done: `REFLECT_MELEE` (M) with Dark Protection and Reflect (M): the first damage path that goes from the victim back to the attacker; build it
   last, with its own review (a death inside a damage call). Fear and berserk wait for the client's text.

Until these exist, 19 % of the draw weight of bonuses 1-5 and 14 % of the rare ones gives a bonus that does nothing; the two ways to
avoid handing those out meanwhile are to remove the lines from `item_attr.txt` and `item_attr_rare.txt` (a data change, no code), or to build 1-4 first.

## Sources

- Official Metin2 wiki (Gameforge), page "Bonuses", consulted on 20 Dec 2026:
  <https://en-wiki.metin2.gameforge.com/index.php/Bonuses>. From it come the values per level, the item types
  of each bonus 1–5 and the ranges of bonuses 6/7. The wiki describes the current official server. The recent
  bonuses (claw, bleeding, zodiac, etc.) were left out.
- Values we changed relative to the wiki:
  - `BLOCK` at level 4 and 5: the wiki gives 6 % and 8 %; we use 10 % and 15 %, because the wiki itself
    lists 15 % in the sequence.
  - `MAX_HP`: the wiki does not give level 5, so the maximum level is 4.
- The weights and the rare values per item type are ours. They come from the analysis in
  `docs/design/game-loop-and-balance.md` (sections 4.3 and 4.4) and from the probabilities of
  adding and switching that are already in the code.
