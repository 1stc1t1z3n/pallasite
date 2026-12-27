# Monsters short of life, and the death blow

What the monster table gives some monsters: an AI flag and a value. Both are needed; a flag with no value, or a value with no flag, does nothing.
Players are told nothing: no message, effect or status. Public pages describe none of this; the rules are our choice.

| State | Value | What it does |
|---|---|---|
| `BERSERK` | share of life, percent | its damage multiplier is doubled, before the defence |
| `STONE_SKIN` | share of life, percent | every hit on it is halved |
| `GOD_SPEED` | share of life, percent | its attack speed is 250, the most a monster has |
| `DEATH_BLOW` | chance, percent | its damage is four times as much, after the defence |

- A share of life is strict, in whole percent rounded down: with 20, the state holds at 19 % and under.
- Berserk and god speed begin when the monster is in reach and about to hit, stay even if it heals, and end when the fight is over (no target left). They can begin again.
- Stone skin is looked at on each hit, with the life before that hit.
- The death blow is drawn on each hit and skill of the monster: the table's chance, then one in four. It never falls on a warrior. Poison and fire ticks are not drawn.
- A value above 100 counts as 100, with a warning at the start for each such monster.
- A hit that did damage still does at least 1 on a stone-skinned monster.
- Spawn packets already sent keep the old attack speed: only who comes into view later sees the faster one.

No settings: the values are the monster table's.
