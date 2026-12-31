# Dodge, block and the hit effects (S2-37, BAL-13)

How a normal hit can miss, what the client shows for each kind of hit, and how the damage is rounded. It follows the
classic game (no public source where no page is named); the places where our documents had no number, and we chose one, are marked **(our choice)**.

## When a hit can miss

| | Block | Dodge |
|---|---|---|
| Point | `EPoint.BLOCK` (67) | `EPoint.DODGE` (68) |
| Hits it applies to | a normal melee hit (`EDamageType.NORMAL`): a player's sword, fan or bell, a monster's bite | a normal ranged hit (`EDamageType.NORMAL_RANGE`): a player's arrow, a monster archer's shot |
| Hits it never applies to | arrows, skills of any kind, poison and fire ticks | melee hits, skills of any kind, poison and fire ticks |
| Chance | the victim's point in percent: a roll of 1 to 100 (both inclusive) at or below the point misses | the same, with the dodge point |
| Attacker's and victim's level | no effect on the chance. The levels only change how much a hit that lands takes off, through the hit rate (`game-loop-and-balance.md` §4.1) | no effect, as for block |
| Class | no class blocks or dodges by itself: every class starts at 0 | the same |
| Where the points come from | the item bonus "Block hits" (`BLOCK`), on shields: 2/4/6/10/15 % by level (`item-bonuses.md`); any item whose proto applies `BLOCK` | the item bonus "Dodge arrows" (`DODGE`), on shoes and helmets: 2/4/6/10/15 %; any item whose proto applies `DODGE` |
| Monsters | the monster data has no block point: a monster never blocks | nor a dodge point: a monster never dodges |
| Cap | none: the points of all the worn items add up, 100 or more always misses **(our choice: our documents give no cap, and the original's bonus tables only limit each piece)** | none, as for block **(our choice, the same)** |
| PvP | applies | applies |

The roll belongs to the victim and comes first, before anything else of the hit:

- a blocked or dodged hit takes nothing off, and it rolls no critical and no penetration (a dodged arrow can no longer
  pierce and do the victim's defence in damage);
- the attacker and the victim (when they are players) get a `DamageInfo` of 0 with the `BLOCKED` or `DODGE` flag;
- it pushes nothing back (no knockback) and does not count as the victim's last hit;
- a monster that blocks or dodges still turns on the one who shot at it **(our choice: the original's documents we
  have say nothing about it; a miss that leaves the monster idle would make an archer safe)**.

## What each damage flag shows

`DamageInfo` (GC 135, 0x87): the vid, the flags (1 byte) and the damage (4 bytes). The client draws it over the
victim, for the victim and for the attacker.

| Flag | Bit | When | What the client shows |
|---|---|---|---|
| `NORMAL` | 1 | every hit that is not poison | the number |
| `POISON` | 2 | a poison tick | the number |
| `DODGE` | 4 | a dodged arrow | the "miss" text, no number |
| `BLOCKED` | 8 | a blocked melee hit | the "miss" text, no number |
| `PIERCING` | 16 | a penetration (the victim's defence added back) | the number |
| `CRITICAL` | 32 | a critical (double damage) | the number; the critical effect comes with the packet below |

A hit can be both `CRITICAL` and `PIERCING` (1 + 16 + 32 = 49). `DODGE` and `BLOCKED` always come alone, with 0.

## The effect packet

`SpecialEffect`, the original's `TPacketGCSpecialEffect`, GC 114 (0x72), 6 bytes, packed:

| Byte | Size | Field |
|---|---|---|
| 0 | 1 | header, 0x72 |
| 1 | 1 | the effect: 5 critical, 6 penetration |
| 2 | 4 | the victim's vid, little-endian |

The server sends it when a hit lands as a critical or a penetration, one packet for each (a hit that is both sends
two, the critical first). The client plays the effect on the victim. It goes to the victim, when it is a player, and to
every player who has the victim in view **(our choice: "in view" is the same list the attack broadcast uses)**. A
blocked or dodged hit sends none.

## Damage rounding (BAL-13)

The original turns a fractional damage into an integer by dropping the fraction, toward zero. We used `Math.Floor`,
which goes down: the same for positive values, one less for a negative one. Every step of the normal hit (the hit rate,
a monster's damage multiplier) now truncates.

| Value | `Math.Floor` (before) | Truncated (now, as the original) |
|---|---|---|
| 2.9 | 2 | 2 |
| 2.5 | 2 | 2 |
| 0.4 | 0 | 0 |
| −0.4 | −1 | 0 |
| −2.5 | −3 | −2 |
| −2.9 | −3 | −2 |

A negative value reaches these steps when the attack grade plus the weapon roll is below twice the level (a monster
with a weak attack, a player without a weapon).

Not in this item: the party attacker bonus of BAL-13 needs the party roles, which do not exist yet. Its rule is in
`game-loop-and-balance.md`, section 4.5.
