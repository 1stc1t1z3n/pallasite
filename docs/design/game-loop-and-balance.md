# Game loop and balance

Author: `balance-designer`, 20 Dec 2026. State: study for a decision (not a spec yet).

Basis of comparison: the behaviour of the original game, against the `main` of our server on 20 Dec 2026.
The numbers come from a private analysis script that only prints aggregates. No table of the original goes
into the repo (rule 9). The formulas below are described in words.

## Summary

1. **The original XP curve is a wall after 80.** From 1 to 99 it is 19.6 billion XP, and
   65 % of that is between 90 and 99. With rates at ×1, the model gives about **2,650 h of dedicated
   play to 99** (about 4,500 h of casual play). There is also a content hole
   between 70 and 78. From 99 on, each level costs about 2.2 to 2.5 billion and there are no mobs
   above level 100: the reference client's 120 is unreachable (more than 100,000 h).
2. **Our server does not have an economy yet.** Monsters do not give gold (`MinGold`/`MaxGold` are
   in the model but not used). Selling to an NPC pays 5.15 times more than in the original and ignores the
   stack amount. `GetMobItemRate` returned `100_000_000` (fixed in S1-68: it is 100 now), which overflowed the `int` in the drop
   calculation. Before opening a beta, this has to be fixed.
3. **The original's drop data comes empty.** In the extracted package, `common_drop_item`,
   `etc_drop_item` and `drop_item_group` have 0 bytes. Spirit stones only drop from metins of
   level 25 to 70 (60 % per metin), and books and upp have no source in the files. The drop table
   has to be designed by us, which serves rule 9 and the goal of having content of our own.
4. **In PvP, the original is more balanced than people say, but by chance.** At level 75, with G1
   and equal +7 equipment, the average time to kill is between 5 and 15 s and the average DPS between 690
   (healing shaman) and 1,180 (body warrior). The real imbalances come from the rules: magic and bow
   skills ignore defense, penetration adds the victim's defense to the damage, critical
   has no cap on normal hits, and bonuses against classes and the sash multiply everything. In our
   combat there are three divergences from the original (see section 4.3).
5. **Decisions accepted by the owner (2026-12-20):** "Yes, I accept level 99 and the 20 % sash cap".
   - **Maximum level at launch: 99.**
   - **Sash: absorption cap of 20 % at launch**, applied on the server (rule 3, F2-04).

   - **Launch XP rate: ×2.5 from 1 to 69 and ×2 from 70 to 98** ("Yes, I accept the XP rate",
     2026-12-20): ~163 h to 75 and ~1,300 h of dedicated play to 99. It goes in the launch profile of
     `Game:Rates` (BAL-01); the code default stays ×1.
6. **Experience rules worked out on 22 Dec 2026** (sections 2.4, 2.5 and 3.5): one level-difference table for every
   monster, the one these hours were computed with; a death by a monster costs 4, 3, 2 or 1 % of the level (by level band: 10, 28, 45, 63), one time in three, with a
   cap that follows the rate; and a +9 from level 45 up is rare by the original's chances, so what we tune is how many
   scrolls drop.

   **Recommendation:** gold and drops at ×1 until there is telemetry. Metrics of yang and item inflow and outflow
   by source from the first day of the beta.

The items proposed to the `producer` are in section 6 (BAL-01 to BAL-12).

---

## 1. Game loop

### 1.1 In the original (the reference client)

| Scale | What the player does | What they gain | What brings them back |
|---|---|---|---|
| **1 h session** | Hunts on a map of their band (groups of 4 to 6 mobs with area skills), breaks metins, sells junk to the NPC, buys potions, raises skills with books | XP (1 to 10 million per hour between 30 and 90 in the dedicated model), 10,000 to 250,000 yang per hour, spirit stones, materials | The next level, the next +4 stone, a rare drop, the guild group |
| **Day** | 2 to 4 sessions: hunting, a dungeon (Demon Tower, caves), biologist, refining a piece, private shops, a duel or guild war | +7/+9 equipment, switched bonuses (enchanting), a skill grade (M → G), yang from sales | Timers (biologist, dungeons), events (OX, happy hour), the guild |
| **Weeks** | From 75 to 90: Exile caves; 90+: Dragon Cape and bay; sash, Dragon stones, kingdom war | Grade 4 sash, Dragon stones, titles, ranking | The 99, PvP (guild wars, arena), the economy of offline shops |

### 1.2 On our server today (`main`, 20 Dec 2026)

| Scale | What the player does | What they gain | What brings them back |
|---|---|---|---|
| **1 h session** | Hunts (normal hits and buff skills; attack skills still do not deal damage: `Damage` only accepts `NORMAL` and `NORMAL_RANGE`), picks up drops, sells to the NPC, buys potions | XP (with no cap per hit nor party sharing) and yang **only from NPC sales** (monsters do not give gold) | The level |
| **Day** | Party, guild, `/pvp` with acceptance | Nothing that accumulates beyond the level | Little: there are no chained quests (state in #72), refining, trades, dungeons or events |
| **Weeks** | Does not exist | — | — |

Our loop today is an XP treadmill without an economy and without a goal after the level. Phase 2 of the
ROADMAP (trades, refining, quests, dungeons) and the client systems (`client-systems.md`)
fill in the middle. This study gives the numbers so that filling it in does not inflate the economy nor
shorten progression.

### 1.3 Diagram

```mermaid
flowchart LR
  subgraph Sessao["Session (1 h)"]
    C[Hunt mobs and metins] --> D[XP + yang + drops]
    D --> V[Sell to NPC / private shop]
    V --> P[Buy potions and scrolls]
    P --> C
  end
  subgraph Dia["Day"]
    D --> R[Refine / enchant equipment]
    R --> DG[Dungeon / biologist / event]
    DG --> D
  end
  subgraph Semanas["Weeks"]
    R --> E[Final equipment: +9, sash, Dragon stones]
    E --> PVP[PvP: duels, guild, kingdoms, arena]
    PVP -->|ranking, prestige| E
    E -->|new level map| C
  end
```

The "Day" and "Weeks" boxes do not exist yet on our server. Each Phase 2 system
adds an arrow, and each arrow is a source or a sink that section 3 has to measure.

---

## 2. Progression

### 2.1 XP curve of the original

The table used by the English locale is the "common" one of 120 levels. The aggregates per band (XP to
pass all the levels of the band):

| Band | XP of the band | Cumulative XP | % of the total up to 99 |
|---|---:|---:|---:|
| 1–9 | 68,600 | 68,600 | 0.0 % |
| 10–19 | 1.48 M | 1.54 M | 0.0 % |
| 20–29 | 10.8 M | 12.3 M | 0.1 % |
| 30–39 | 39.9 M | 52.2 M | 0.2 % |
| 40–49 | 103 M | 155 M | 0.5 % |
| 50–59 | 224 M | 379 M | 1.1 % |
| 60–69 | 523 M | 902 M | 2.7 % |
| 70–79 | 1.47 B | 2.37 B | 7.5 % |
| 80–89 | 4.57 B | 6.94 B | 23.3 % |
| 90–98 | 12.65 B | **19.59 B** | 64.6 % |
| 99–104 | 13.25 B | 32.84 B | — |
| 105–109 | 11.84 B | 44.68 B | — |
| 110–114 | 12.15 B | 56.83 B | — |
| 115–119 | 12.39 B | 69.22 B | — |

(M = million, B = billion.)

The XP of each kill follows these rules of the original (in words):
- Mob XP × percentage by level difference. The table goes from 1 % (the mob is 15 or more
  levels below) to 180 % (15 or more above); it is worth 100 % at the same level and one level
  below. The same table is used for bosses: the harsher boss table only counts for gold and item drops.
- Premium, ring and event multipliers, and then the server rate (100 % by default).
- **Cap per kill:** at most 1/10 of the XP missing for the next level.
- Split among the attackers according to damage and by party (distribution table by level).
- Dying to a monster may take away a percentage of the level's XP (section 2.5).
- Status points: 1 for every quarter of the level, 3 per level, **only up to 90**.

### 2.2 Model of hours to 99

**Assumptions** (all are parameters of the script):
- The player is a reference warrior: ST = 6 + 2 per level up to 90, the best two-handed weapon
  or sword +5 available at their level in the `item_proto`, normal hit with the original formula (section
  4.1) against the defense of each mob, at 1.5 hits per second.
- Skills multiply the DPS of normal hits by 1.5. It is the ratio the PvP model gives the
  body warrior (1,176 / 817).
- The player hunts in groups of mobs with area skills (AoE factor) and spends 3 s per kill (walking,
  picking up). Kills per minute have a cap (the pace of spawn and pull).
- For each level, the model chooses the field map or open dungeon with the most XP per hour, only
  among the maps whose mob level average does not go over the player's level + 8. The spawns come from the
  original's regen files, with the groups resolved.
- Rates at ×1, no premium, no XP rings, no party and no deaths.

Two profiles:

| | Casual (cap of 10 kills/min, AoE ×2) | Dedicated (cap of 30 kills/min, AoE ×5) |
|---|---:|---:|
| To 30 | 31 h | 18 h |
| To 50 | 140 h | 89 h |
| To 75 | 586 h | 374 h |
| To 90 | 1,924 h | 1,162 h |
| **To 99** | **4,490 h** | **2,646 h** |
| To 105 | 10,225 h | 5,953 h |
| To 120 | > 240,000 h | > 139,000 h |

First version of this study: 4,650 h and 8,577 h to 99. The script was reading the regen types `g` and `r` the wrong way round; the review of PR #73 fixed that. In the original, `m` is a mob, `g`/`ga` a group from
`group.txt` (all members) and `r` a group of groups from `group_group.txt` (one group drawn; the
original draws it uniformly and ignores the weight, which changes the sums by
about 1.3 %). Commented lines do not count. At levels 1 and 2 no map passes the level filter; there the
model uses the map with the lowest level average.

**Maps the model chooses:** b1/a1 (mobs of level ~12) up to ~25; a3 at 30; Seungryong valley at
40; spider cave 1 at 50; spider cave 2 (mobs of level ~64) from 60 to 77; Exile
caves 1 (~85) from 78 to 84 and caves 2 (~90) from 85 to 104; mist forest and Thunder Mountain from
105. **There is a content hole between 70 and 78:** spider 2 is below the player and
caves 1 are still 8 or more levels above. The 71–80 band takes 456 h, against 110 h at 61–70. It is
the right place for a new dungeon or map of level ~75 (to be passed to the `quest-designer` and the
`game-designer`). From 99 up, the mobs are below the player and the percentage drops with each
level (92 % at 105, 50 % at 110, 1 % from 115 on).

### 2.3 Comparison with the "old-school" we want

The ROADMAP asks for classic progression, but the target audience (Portuguese speakers, small community, competing
with private servers that sell themselves on quality of life) is not going to give 2,650 h to 99. I propose
these targets for the dedicated player (~4 h per day):

| Milestone | Target | Original ×1 (model) | With the decided rate (section 5.1) |
|---|---:|---:|---:|
| 30 (end of the tutorial and the first quests) | 5–10 h | 18 h | ~7 h |
| 75 (medium PvP, caves) | 150–200 h (~6 weeks) | 374 h | ~163 h |
| 90 (end of most of the content) | 450–550 h (~4 months) | 1,162 h | ~557 h |
| 99 (top, **maximum level decided**) | 1,200–1,300 h (~10 months) | 2,646 h | ~1,299 h |

In the casual profile, the proposal gives ~254 h to 75 and ~2,206 h to 99. Alternatives that the script
also computes (`--exp-rates`): ×2 on everything gives 187 h and 1,323 h; ×2.5 up to 79 and ×2 after gives
150 h and 1,256 h.

It is still old-school: 99 is rare and 90–99 is the longest phase, but it fits in a year of play.

### 2.4 Experience by level difference: which table

Computed on 22 Dec 2026 with `docs/design/experience_model.py`, the hunting model of section 2.2 reduced to experience.
It gives the same 1,299 h (dedicated) and 2,206 h (casual) as the study.

**What the approved hours assumed.** Three tables were going around, and they only differ in part:

| Monster against the player | Today's code (every monster) | Study (the reference server) | Public wiki of today's game |
|---|---:|---:|---:|
| 15 or more below | 1 % | 1 % | 1 % |
| −11 | 15 % | 30 % | 30 % |
| −10 | 30 % | 50 % | 50 % |
| −8 | 90 % | 80 % | 80 % |
| −5 | 93 % | 92 % | 92 % |
| −1 and 0 | 99 % and 100 % | 100 % | 100 % |
| +5 | 125 % | 125 % | 110 % |
| +10 | 150 % | 150 % | 120 % |
| 15 or more above | 180 % | 180 % | 130 % |

The study used the middle one for all monsters. Below the player it is the wiki's; above the player it is today's code.
It is already in our code as the normal table of the item drops (`Game:Drops:Delta`).

**Hours by level range, alone, dedicated**, with the approved rates (×2.5 from 1 to 69, ×2 from 70 to 98). The wiki column
is the same with the boss table for bosses, because bosses do not weigh (below):

| Levels | Study's table (approved) | Today's code | Wiki's table |
|---|---:|---:|---:|
| 1–9 | 0.2 | 0.2 (0 %) | 0.2 (+8 %) |
| 10–19 | 2.0 | 2.0 (+1 %) | 2.2 (+13 %) |
| 20–29 | 5.2 | 5.2 (0 %) | 5.8 (+12 %) |
| 30–39 | 9.8 | 9.8 (0 %) | 11.1 (+14 %) |
| 40–49 | 18.8 | 18.8 (0 %) | 20.7 (+11 %) |
| 50–59 | 23.1 | 23.2 (0 %) | 25.5 (+10 %) |
| 60–69 | 39.4 | 39.4 (0 %) | 40.9 (+4 %) |
| 70–79 | 212.0 | 224.7 (**+6 %**) | 221.5 (+5 %) |
| 80–89 | 246.4 | 246.4 (0 %) | 280.2 (**+14 %**) |
| 90–98 | 741.9 | 743.1 (0 %) | 752.1 (+1 %) |
| **1 to 99** | **1,299** | **1,313 (+1.1 %)** | **1,360 (+4.7 %)** |

The casual profile moves by about the same percentages (2,206, 2,230 and 2,313 h).

**In a party**, total hours from 1 to 99 for each member, all of the same level, with the party bonus of
`party-experience.md` (without its 5 points after 30 minutes):

| Members | How they hunt | Study's table | Today's code | Wiki's table |
|---:|---|---:|---:|---:|
| 2 | each on a pack, in range of each other | 1,159 | 1,172 | 1,214 |
| 4 | same | 1,031 | 1,042 | 1,080 |
| 8 | same | 649 | 656 | 680 |
| 4 | same, monsters up to 15 levels above | 878 | 879 | 940 (+7 %) |
| 2 | all on the same pack | 1,782 | 1,800 | 1,866 |
| 4 | all on the same pack | 2,688 | 2,714 | 2,815 |
| 8 | all on the same pack | 3,036 | 3,049 | 3,176 |

A real party is somewhere between the two ways of hunting. On the same pack the monsters die so fast that walking takes
most of the time, so against ordinary monsters a party only pays if it spreads. At best, a full party halves the approved
hours: that comes from the bonus table, not from the level difference. With everybody at one level, sharing by level and
in equal parts give the same.

**Bosses do not move the pace.** A boss of the player's level is worth about 0.3 to 3 minutes of hunting (the median of
each range from 40 up; the best one, 28 minutes). The two tables differ only below the player, by at most 20 points.

**Decision.**
1. Experience uses **the study's table for every monster, bosses included**. It keeps the approved pace, it corrects the
   6 % that 70–79 is slower today, and it is what the reference server does. BAL-04 asked for a boss table on experience
   too: that was a mistake of this study, the boss table is for gold and drops.
2. **Not the wiki's table above the player.** It describes today's game, whose maximum is 120. It would make 10 to 59 and
   80 to 89 more than 10 % slower. If it were wanted anyway, ×2.7 up to 69 and ×2.1 from 70 bring the total back
   (1,293 h), but 80–89 stays 8 % slower; to correct every range it takes about ×2.8 up to 59, ×2.6 at 60–69, ×2.1 at
   70–79, ×2.3 at 80–89 and ×2.03 at 90–98.
3. **Cap per kill: a tenth of the level, applied last**, after the server rate and on each member's share. The approved
   hours already had it there. From 1 to 99 it costs less than 0.1 h.
4. **Status points up to level 90**, as in the original. They do not touch the hours: the model's attributes already stop
   at 90.

**The cap on the first maps.** With the real monsters there, a monster of level 1 at ×2.5 is already cut (37 becomes 30), so level
1 takes at least 10 kills instead of 8. Minutes to go from level 1 to 16, hunting only, on monsters up to 5 levels away
(in brackets, levels 1 to 3):

| | No cap | Cap after the rate | Cap before the rate |
|---|---:|---:|---:|
| Alone | 70.5 (1.1) | 71.4 (1.9) | 70.7 (1.2) |
| Party of 2 | 63.0 (1.0) | 63.2 (1.2) | 63.0 (1.0) |
| Party of 8, bonus of 100 % | 35.3 (0.5) | 35.3 (0.6) | 35.3 (0.5) |

Alone it costs one minute, all of it in levels 1 to 5; a party of eight loses nothing, because each share is a
quarter of the monster. Hunting monsters up to 10 levels away the cost alone is 1.7 minutes (3 %). The order matters little
to the pace and a lot to the abuse: before the rate, one kill could give a quarter of a level up to 69 and a fifth from 70,
and a character carried by strong friends would level in 4 or 5 kills instead of 10. **It stays after the rate.**

### 2.5 Losing experience on death

**Status: built** (`Game:Death`, `PlayerEntity.SettleDeathLoss`; the item that halves the loss is not built).

**In the original:** when a monster kills the player there is one chance in three of losing a share of the experience the
next level needs. The wiki says 3 %; in the reference server it goes down with the level, from 5 % to 1 %. The cap is
800,000. Nothing is lost below level 10, when another player kills, or when reviving in the city.

**Does 800,000 still mean anything?** Yes: 3 % reaches it at level 58, and before that it never applies. But with our rates
the same 800,000 is earned in half the time or less, so the cap has to grow with the rate to cost what it did.

**Rule for us:**

| Point | Value |
|---|---|
| When | A monster (or its poison or fire) kills a player of level 10 or more, and they **revive on the spot** |
| Chance | 1 in 3 |
| Share | 3 % of the experience the next level needs |
| Cap | 800,000 × the server rate of that level: 2,000,000 up to 69 (reached at 68), 1,600,000 from 70 |
| Floor | The experience of the level goes down to 0 at most: **a level is never lost**, nor status points already spent |
| Never | Reviving in the city; killed by a player; in a duel, a guild war or the arena, even if a monster gives the last hit; at the maximum level |
| Items | One halves the loss; the other avoids it and is only spent when there would have been one |
| Leaving the game while dead, or being warped away dead | Counts as reviving on the spot, and the loss is taken as he leaves. A way out that stands him up first (a war's end, a new floor) takes nothing |
| Message | At a restart on the spot (and as a dead character goes into a dungeon) the player is told how much was lost, or that nothing was. One who leaves the world dead (logs out, or is warped away) is not told |

**What it costs**, in minutes of hunting alone (dedicated). "On average" already counts the one in three:

| Level | Hours of the level | Loss | When it happens | On average per death | Average with 800,000 fixed | Average with no cap |
|---:|---:|---:|---:|---:|---:|---:|
| 20 | 0.7 | 14,160 | 1.3 min | 0.4 min | 0.4 min | 0.4 min |
| 50 | 1.9 | 460,200 | 3.5 min | 1.2 min | 1.2 min | 1.2 min |
| 75 | 25.4 | 1,600,000 | 17.8 min | 5.9 min | 3.0 min | 15.3 min |
| 95 | 87.0 | 1,600,000 | 5.5 min | 1.8 min | 0.9 min | 52.2 min |

It is a real choice: a few minutes at risk, or the walk back from the city. Without a cap, a loss at 95 would cost 2.6 h
and nobody would revive on the spot. Level 75 is the dearest because it is in the content hole (section 2.2); it goes down
when BAL-12 fills it. The approved hours do not count deaths. One death per hour, always revived on the spot, adds 2 % at
level 50, 10 % at 75 and 3 % at 95; whoever revives in the city loses no experience.

### 2.6 The launch curve: `exp.csv`

The file the server ships with is `src/Libraries/Game.Server/Data/exp.csv`, 99 levels, written by `docs/design/experience_curve.py`
(BAL-10). The curve is our own: level 1 needs 300 and each level needs a fixed percentage more than the one before. The
percentage changes every ten levels, and the numbers are rounded to three digits:

| Levels | 2–9 | 10–19 | 20–29 | 30–39 | 40–49 | 50–59 | 60–69 | 70–79 | 80–89 | 90–99 |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| More per level | 78 % | 28 % | 19.5 % | 11.5 % | 9 % | 7.5 % | 9.5 % | 11.5 % | 12.5 % | 8.5 % |

Level 90 adds a step of 25 %, once: the last stretch is meant to be felt, and without it the last levels would not fit in a
signed 32-bit number (the largest is 2.07 billion).

| Levels | Total against the original | Hours with the original's curve | Hours with ours |
|---|---:|---:|---:|
| 1–9 | 0.0 % | 0.2 | 0.2 (0 %) |
| 10–19 | +1.2 % | 2.0 | 2.0 (+1 %) |
| 20–29 | +0.4 % | 5.2 | 5.0 (−3 %) |
| 30–39 | +1.5 % | 9.8 | 10.0 (+3 %) |
| 40–49 | +0.9 % | 18.8 | 18.8 (0 %) |
| 50–59 | +1.2 % | 23.1 | 23.3 (+1 %) |
| 60–69 | +0.2 % | 39.4 | 39.5 (0 %) |
| 70–79 | −1.1 % | 212.0 | 217.7 (+3 %) |
| 80–89 | 0.0 % | 246.4 | 242.9 (−1 %) |
| 90–98 | +0.3 % | 741.9 | 739.4 (0 %) |
| **1 to 99** | **+0.1 %** | **1,299** | **1,299 (0 %)** |

Hours alone, dedicated, approved rates and the table of section 2.4. Level 75 takes 165 h (163 before), 90 takes 559 h (557), and
the casual profile 2,203 h (2,206). Only the totals follow the original: a single level can be up to 37 % below (level 3)
or 34 % above (level 90). The loss on death of section 2.5 keeps its cost: 1.2, 3.6, 17.8 and 5.5 minutes at levels 20, 50, 75 and 95.

**Where the server takes it.** Today, only from `exp.csv` in the operator's data folder, which git ignores; without it there
are no levels. Until that changes, copy the file there, as with the bonus tables. Proposal for the `gameplay-engineer`: build
this file into the server and use it when the data folder has none, so that a new installation has levels from the start and
the operator's own file still wins.

---

## 3. Economy

### 3.1 Sources of yang

**Gold from monsters (original):** on each kill there is a probability that gold drops, which depends on the
mob's rank (20 % pawn, 25 % knight, 30 % strong knight, 50 % boss, 100 % king/metin) × the
level difference percentage (the same table as XP) × the server rate. The amount is
uniform between `GOLD_MIN` and `GOLD_MAX` of the `mob_proto`. There is a 1 % chance of 10 piles dropping, with the
full amount each (×10), and rare ×5/×10 (1/10,000 and 1/50,000). Bosses split the gold into 25 to
35 piles.

**Gold per hour** (dedicated model, ×1, hunting only; metins also give 100 to 5,000 per stone):

| Band | Yang/h (dedicated) | Yang/h (casual) |
|---|---:|---:|
| 1–10 | 25,000 | 15,000 |
| 11–20 | 20,000 | 11,000 |
| 21–30 | 48,000 | 29,000 |
| 31–40 | 72,000 | 48,000 |
| 41–50 | 93,000 | 58,000 |
| 51–60 | 141,000 | 83,000 |
| 61–70 | 160,000 | 102,000 |
| 71–80 | 135,000 | 84,000 |
| 81–90 | 215,000 | 123,000 |
| 91–99 | 180,000 | 104,000 |

Added up to 99, a player creates about **450 million yang** from hunting alone (~190 M to 90),
in both profiles: the profile changes the hours, but not the gold per kill. With the proposed XP rates, the
player spends fewer hours at each level and creates ~220 M to 99. The client's
yang limit is `u32` (4.29 billion): that is why the reference client has the won (1 won = 100 M of
yang, F2-12).

**Sale to an NPC (original):** the proto's purchase price × the amount (or the amount divided by the
price, for items counted per unit), **÷ 5**, minus a **3 % fee**. A +0 weapon of 61–90 yields
~112,000 yang.

### 3.2 Sinks

| Sink | Original | Order of magnitude |
|---|---|---|
| Potions | NPC shops (the price is in the DB's `shop` table, not extracted). In the proto, the small/medium/large red costs 32/96/160 and the blue 96/288/480 | 200 to 400 potions per hour from 60: 30,000 to 60,000 yang/h, about 1/3 of the hunting gold |
| Refining +0 → +9 | Costs in `refine_proto` (DB, not extracted). Blessing scroll at 5,000 in the proto, pearls at 12,000–24,000 | The biggest mid-game sink; to be measured when we have the data (BAL-08) |
| Sash | Combination at 100,000 / 200,000 / 300,000 / 500,000 per attempt, charged even when it fails | **First grade 4 sash: ~16 grade 1 sashes and ~2.4 M yang. 20 % sash (decided cap): ~139 grade 1 sashes and ~24 M yang; a 25 % one would cost ~230 and ~40 M** (expected-value model with the spec's rates) |
| Skill books | Generic book at 1,000 in the proto; the real cost is time (a delay of 18 to 30 h between readings) | Small in yang |
| Private / offline shops | Shop cost (`shop_cost`) and the won fee (3 %) | Small; useful as a transaction fee |
| Repair | Does not exist in Metin2 (no durability) | — |
| Guild | Investment of guild XP and yang | Medium, only at the end of the game |

**Inflation risk in the original:** in the mid-game hunting gives 140,000 to 215,000 yang per hour and
potions take ~1/3. Without expensive refining or sash, more than 100,000 yang per hour per active
player is left over. With 200 players active 3 h per day, that is ~60 M of new yang per day in the economy. In
private servers, the sinks that hold this are refining (+7 → +9) and the sash. If those
systems come in late, prices in private shops go up in a few weeks.

### 3.3 Item drops (stones, books and upp)

**Original formula, in words:** on each kill a "delta" is calculated (the percentage by
level difference; boss table for bosses that are not metins), with rares +500 and +1000, × the
item rate. Each drop entry passes if `percentage in the file × 10,000 × delta / 100` is
greater than or equal to a random number from 1 to 4,000,000. With delta 100, **1 % in the file gives 1/400 per
kill** (0.25 %). The "kill" groups give an item every N kills on average. The metins' spirit stones:
`stone percentage × delta × 400` against the same 4,000,000, that is, the stone's percentage is the direct
probability with delta 100.

**What is in the reference client data:**

| Source | Content |
|---|---|
| `common_drop_item`, `etc_drop_item`, `drop_item_group` | **Empty (0 bytes)** |
| `mob_drop_item` | A single group (an event boss) |
| Spirit stones of the metins | Metins from 25 to 70: **60 % per metin**. The grade distribution rises with the metin's level: at level 25, +0/+1/+2 at 30 % each, +3 at 9 % and +4 at 1 %; at level 70, 0 % of +0, 26 % of +1, 41 % of +2, 30 % of +3 and 3 % of +4. Metins from 5 to 20 and from 75 to 105 give no stone |
| Skill books, blessing scrolls, pearls and refining materials | **No source in the files** (maybe in quests or the DB) |

The drop table has to be designed by us (BAL-09). Targets in section 5.2.

### 3.4 What our server already implements and what is missing

The review of PR #73 confirmed the seven bugs of this section and of 4.3 (item rate and overflow,
empty `Delta`, `ATTACK_BONUS`, hit rate, critical of hits, NPC sale and mob gold). The
fix goes in a separate PR; items BAL-01 to BAL-06 keep the rest (configuration and decisions).

| Piece | State in `main` |
|---|---|
| Gold from monsters | **Does not exist.** `MonsterData.MinGold`/`MaxGold` are loaded and never used |
| Sale to NPC | `Shop.SellAsync` pays `proto.SellPrice` (the shop price column) once per stack: **5.15 times the original** on single items (+0 weapon of 61–90: 576,000 against 112,000) and **amount ignored** on stacks (200 potions are worth one) |
| Purchase from NPC | `BuyPrice × count` or the shop price: correct |
| Drop formula | The same as the original in structure (`DropProvider`), but `PlayerEntity.GetMobItemRate()` returned **100,000,000** without premium (fixed in S1-68: it is 100 now). `delta × 100,000,000` overflows the `int`: with delta 100 it gives ~14 M (always passes); with delta 85 it gives a negative number (never passes). The `Game:Drops:Delta` tables come empty by default and no configuration in the repo defines them: `MinMax(0, x, -1)` gives −1 and every mob kill throws `ArgumentOutOfRangeException` in `CalculateDrops` |
| Metin stones | Implemented like the original; `MetinStones`/`SpiritStones` empty by default |
| Server rates (XP, gold, items) | The XP rate by level range exists (`Game:Rates:Exp`, BAL-01); gold and item rates do not (`// todo: implement server rates`) |
| XP table | `exp.csv` in the data folder; the maximum level is the number of rows. Ours for launch is `src/Libraries/Game.Server/Data/exp.csv` (section 2.6) |
| XP % by level difference | One table for every monster, bosses included, the same as the item drops (BAL-04, `docs/design/exp-rules.md`; 50 % at −10) |
| XP cap per kill (1/10 of the level) | Done (BAL-04, `docs/design/exp-rules.md`): after the rate, per member's share |
| XP sharing (damage, party) | Party half: see `docs/design/party-experience.md`; the split by damage between attackers does not exist: the last attacker takes everything |
| Status points | Capped at level 90 (BAL-04); a character above it keeps what it has |
| Refining, sash, trades, private shops | Do not exist (Phase 2, F2-04, F2-10) |

### 3.5 What an upgrade costs

The chances are the original's and are not changed. The figures come from the server's private data
(`refine_proto.txt`) with the same script. The website's calculator is right: a weapon like the Poison Sword from +0 to
+9 takes on average **2,756 swords** at the blacksmith, where a failure destroys the item, or **1,184 blessing scrolls**,
where it takes one level. Most weapons and armors from about level 45 to 75 have these chances. Those below are far easier.

Average from +0, counting the item that succeeds:

| Up to | Items of level 45–75 at the blacksmith | Yang | Blessing scrolls | Yang (without the scrolls) | Items of level 25–42: blacksmith / scrolls |
|---|---:|---:|---:|---:|---:|
| +5 | 7 | 0.12 M | 13 | 0.10 M | 2 / 7 |
| +6 | 17 | 0.37 M | 23 | 0.27 M | 4 / 10 |
| +7 | 55 | 1.4 M | 50 | 0.8 M | 8 / 15 |
| +8 | 276 | 7.4 M | 162 | 3.4 M | 20 / 25 |
| +9 | **2,756** | **76 M** | **1,184** | **28.5 M** | 68 / 52 |

- It is an average, not a promise: 37 % of those who spend 2,756 swords still have no +9.
- With scrolls, 1,022 of the 1,184 go on the last step, from +8 to +9.
- The scrolls with chances of their own change everything: 96 of the better type are enough for the +9, and 480 of the
  other. One of the better type is worth about 12 blessing scrolls, so it has to be rarer in that proportion.

**Time for one player alone** (dedicated), with the 135,000 yang per hour of level 71–80 and the scrolls of section 5.2:

| Up to | Hours for the scrolls at 1 every 3 h | At 1 per hour (proposal) | Hours for the yang |
|---|---:|---:|---:|
| +7 | 149 | 50 | 6 |
| +8 | 487 | 162 | 25 |
| +9 | **3,553** | **1,184** | 211 |

At the blacksmith the yang alone takes 563 h, and with one sword found per hour (an assumption) the swords take 2,756 h.

**Is it a sensible target for a launch?** As something rare for the whole server, yes. As a personal goal, not with one
scroll every 3 h: 3,553 h is almost three times the way to 99, about two and a half years at 4 h per day. A normal player,
at 2 h per day and finding scrolls at the same pace, would need almost five years.

**Proposal for the drop table (BAL-09): one blessing scroll per hour from level 45, instead of one every 3 h.** Then +7 is
a goal of about 50 h, +8 of about 160 h, and a +9 made alone takes about as long as the way from 75 to 99 (1,135 h). With
200 players hunting 3 h per day, the whole server finds the scrolls for about one +9 every two days, if all go on that.
The better scrolls stay out of the ordinary drops: only events and hard bosses. All of it is measured from the first day of
the beta (section 5.4) before it goes up again.

---

## 4. Combat and PvP

### 4.1 Formulas of the original (in words)

**Base attack (attack grade):** 2 × level + the class's stat bonus. The warrior and the sura add 2 × ST,
the ninja (4 × ST + 2 × DX) / 3 and the shaman (4 × ST + 2 × IQ) / 3. Mounted, the stat bonus never falls
below 2 × ST and the attack goes up with the horse's level. The attack grade bonuses (affects,
sash) are added.

**Defense (defence grade):** level + HT / 1.25 + sum of the armors (body, helmet, boots and shield: base
value + 2 × refine) + bonuses. **Magic defense:** level + (3 × IQ + HT) / 3 + half of the armor.

**Hit rate (AR):** the attacker's is (min(90, (4 × DX + 2 × level) / 6) + 210) / 300, from 0.7 to
1.0. The victim's is min(90, (4 × DX + 2 × level) / 6), used as (2·E + 5) / (E + 95) × 0.3. **Bug in the
original: the level used in the victim's part is the attacker's.** AR = the attacker's minus the victim's.

**Normal hit:** weapon damage = random between the weapon's min and max, × 2. Attack =
(attack grade + weapon damage − 2 × level) × AR + 2 × level + 2 × the weapon's refine bonus. Then:
× (100 + attack bonus % + magic/melee bonus %) / 100, race/element/class bonus (against mobs
there is an "else" chain, see `client-systems.md` §1), the victim's resistance to the attacker's
class, and −defence grade × (100 + defence bonus %) / 100. Below 3 it becomes a value from 1 to 5.

**Skills:** each skill's formula uses `atk` (the normal hit against the victim **without** the defense),
`mwep` (the weapon's magic attack + the refine), `ar`, the stats, `lv` and `k` = the power of the skill's
level / 100. Then:
- **Melee:** − weapon resistance, **− the defence grade**.
- **Bow:** − bow resistance, **no defense**.
- **Magic:** race/class bonus, − RESIST_MAGIC, **no defense**.
- Finally × (100 + SKILL_DAMAGE_BONUS) % × (100 − SKILL_DEFEND_BONUS, max 99) %; on normal hits the
  equivalent pair is NORMAL_HIT_DAMAGE_BONUS / NORMAL_HIT_DEFEND_BONUS.

**Critical:** damage × 2. On **skills** the percentage goes through a soft cap (below 10 it is
halved; from 10 up, 5 + (x − 10) / 4: 50 gives 15 %). On **normal hits** the raw percentage is used.
In both cases the victim's critical resistance is subtracted.

**Penetration:** adds the victim's defense to the damage (defence grade × (100 + defence bonus %) / 100), that is, it cancels
the defense. Soft cap equal to the critical's on skills and raw percentage on normal hits;
the victim's resistance passive (skill) and penetration resistance are subtracted.

**Others:** block (normal melee hits only) and dodge (normal ranged hits only) in
%; melee reflect; Hosin (resistance to normal hits); mana shield (1/3 of the damage to
SP); capped item shop bonuses (+300 attack and −200 damage at most).

**Elements (F2-03):** only against NPCs. The player's element bonus counts against `ATT_x` mobs, and the
player's resistance is worth 0.3 % per point against mobs of that element. **In PvP nothing applies.**
**Sash (F2-04):** gives a percentage (1 % to 25 %) of the attack or defense and of the bonuses of the
absorbed item. **It applies in PvP in full.**

### 4.2 Comparison of the 8 builds

**Assumptions:** both players at the same level; the best +7 weapon of the class and the best +7 body
armor in the `item_proto` up to that level; no accessories, no item bonuses, no critical or
penetration. Stats add up what the level gives (for example, the body warrior at ST 90, DX 45,
HT 85). Own buffs only the flat attack and defense ones (Sword Aura, Strong Body, Enchanted
Blade, Enchanted Armor, Dark Protection, Attack+). Each attack skill is used whenever the
cooldown allows, with 1 s of cast; the rest of the time it is normal hits (1.5 per second, 3
with daggers). Control (stun, slow, poison), movement and party buffs are left out. HP with the draw per level at the
average (40).

**Level 75, skills at G1 (k = 0.82):**

| Build | HP | DEF | ATT | Average DPS | Hits only | Average time to die |
|---|---:|---:|---:|---:|---:|---:|
| Body warrior | 6,960 | 275 | 670 | **1,176** | 817 | 7.5 s |
| Mental warrior | 7,560 | **507** | 330 | 887 | 381 | **11.5 s** |
| Dagger ninja | 5,810 | 251 | 316 | 993 | 749 | **6.5 s** |
| Archer ninja | 6,810 | 271 | 283 | 1,021 | 685 | 7.8 s |
| Weapon sura | 6,210 | 325 | 576 | 958 | 588 | 6.8 s |
| Dark magic sura | 7,210 | 328 | 200 | 853 | 253 | 7.9 s |
| Dragon shaman | 7,060 | 275 | 236 | 734 | 189 | 7.4 s |
| Healing shaman | 7,060 | 275 | 268 | **690** | 304 | 7.4 s |

Time to kill, in seconds (the row attacks the column):

| | W. body | W. mental | N. dagger | N. bow | S. weapon | S. DM | Sh. dragon | Sh. heal |
|---|---:|---:|---:|---:|---:|---:|---:|---:|
| Body warrior | 5.7 | 8.1 | 5.0 | 6.0 | 5.1 | 5.9 | 5.6 | 5.6 |
| Mental warrior | 7.4 | 11.9 | 6.4 | 7.7 | 6.8 | 8.0 | 7.4 | 7.4 |
| Dagger ninja | 6.4 | 14.9 | 5.3 | 6.6 | 6.2 | 7.3 | 6.3 | 6.3 |
| Archer ninja | 6.6 | 9.3 | 5.7 | 6.8 | 5.9 | 6.9 | 6.5 | 6.5 |
| Weapon sura | 7.0 | 10.3 | 6.0 | 7.3 | 6.3 | 7.3 | 6.9 | 6.9 |
| Dark magic sura | 7.9 | 10.7 | 6.8 | 8.2 | 7.1 | 8.3 | 7.8 | 7.8 |
| Dragon shaman | 9.2 | 12.1 | 8.1 | 9.8 | 8.2 | 9.6 | 9.0 | 9.0 |
| Healing shaman | 9.6 | 14.9 | 8.4 | 10.2 | 8.7 | 10.1 | 9.4 | 9.4 |

**Level 99, skills at P (k = 1.25):** the range tightens. DPS from 1,124 (healing shaman) to 1,608 (weapon
sura); time to die from 4.8 s (dagger ninja) to 8.2 s (mental warrior).

**What can be read:**
- Without item bonuses, the classes stay within ±25 % of the average DPS. The shaman is support (party
  buffs are not in the model), and the mental warrior is the tank (+55 % time to die).
- The mages (dark magic sura, shamans) barely depend on hits. Since their skills ignore
  defense, **+9 armor does not stop them**: only magic resistance and bonuses against classes.
- The dagger ninja against the mental warrior (14.9 s) is the worst matchup: Strong Body's defense
  takes away almost all the damage of the fast hits.
- The time to kill (5 to 15 s) is already short. With bonus against class (30 % in this example), 20 % critical on
  hits and a 19 % sash, it drops to 2 to 6 s, and PvP becomes about who hits first.

### 4.3 Known imbalances of the original and divergences of our server

**In the original (not to be copied without deciding):**
1. Magic and bow skills ignore defense (in the original, the defense subtraction is commented out
   in those two cases). Mages scale with IQ and the weapon, and defense does not stop them.
2. The hit rate uses the attacker's level in the victim's part: the victim's level does not count.
3. Critical and penetration without a cap on normal hits and with a cap on skills. Items with 20 % or more
   critical give more to the hit builds (dagger ninja, body warrior).
4. Penetration adds the victim's defense: the more tank, the more penetration hurts. On a tank
   with 500 defense, 20 % penetration is worth +100 average damage per hit.
5. Bonus against class and resistance to class stack without a cap (against human, against warrior,
   resistance to warrior). PvP is decided by equipment. **We keep it: owner's decision** (no cap on any bonus of the
   equipment; whoever has the better equipment wins).
6. Stun and slow without diminishing returns: control chains of the DM sura and the
   healing shaman.
7. Sash and Dragon stones: the sash at 25 % gives a quarter of a second weapon with the bonuses. It is the biggest
   power jump of the end game.

**In our `main` (to align or decide now):**
- **Critical on normal hits with the skills' cap** (`Entity.Damage`): a player with 30 %
  critical gets 10 % instead of 30 %. As `Damage` only handles normal hits, the cap is never the right one.
- **`ATTACK_BONUS` in integer division:** `attack *= (int)((100 + bonus) / 100)` ignores any bonus
  below 100 % (30 % attack does nothing) and doubles the attack when it reaches 100 %.
- **Hit rate with the victim's level:** it is more "correct" than the original, but it is not the same.
  I propose following the original and recording the decision in the test (section 5.3).
- Already in the backlog: `ATTACK_GRADE` the same for all jobs (S1-39); empty `CalculateAttackBonus`
  (F2-03); attack skills without damage (`NotImplementedException` in `Damage`).

### 4.4 What we want for "demanding PvP"

Measurable targets (in the script's simulator and, later, in the fidelity tests):
- **Time to kill 1v1 with "server" equipment (+9, average bonuses, 19 % sash): 6 to 12 s.**
  Never below 3 s, even with the best equipment: nobody dies without being able to react.
- **Average DPS of each build within ±15 % of the mean** with the same equipment, apart from the tank (mental:
  −30 % DPS, +40 % time to die) and the support (shamans: −20 % DPS and party buffs).
- **No skill takes more than 35 % of the HP of a victim of the same level** without a class bonus.
- Diminishing returns on control: the second stun within 10 s lasts half as long, the third
  fails. In arena matches only, counted from the start of the first stun, restarted in each round
  (`arenas.md`, section 3). Slow has no rule yet.

To get there, when the systems are implemented:
- **Elements (F2-03):** keep out of PvP (as in the original and as the spec proposes). Elements
  are PvE progression, and PvP stays readable.
- **Sash (F2-04), decision accepted by the owner on 2026-12-20:** absorption cap of 20 % at launch
  (without the grade 4 upgrades from 20 % to 25 %). The server applies the cap on creation, on combination and
  when reading the absorption socket (rule 3: an item with more than 20 % coming from the DB or a bug is set
  to 20 %). A 25 % sash only if telemetry shows that the end game needs one more step.
  Absorbed bonuses count in PvP, but the absorbed bonus against class is limited to the same cap
  as items (below).
- **Bonus against class and against human:** **no cap**, neither on the attack nor on the resistance to each class,
  and none on block and dodge (owner's decision: whoever has the better equipment wins). The sash's 20 % above stays.
- **Critical and penetration:** soft cap also on normal hits (the same as skills). This is the
  only point where I deliberately depart from the original: it cuts the peak of the hit builds without
  touching skills.
- **Magic without defense:** keep (it is the game's 15-year balance), but give magic defense a role:
  −1 % magic damage per 10 magic defense above 100, with a cap of 30 %. Decision for the
  `game-designer`, sheet in BAL-06.

### 4.5 The party's attack bonus (BAL-13)

Written on 22 Dec 2026 from the public wikis of the game: the pages on the leadership skill (English, German, Portuguese,
French, Spanish and Polish) and the German pages on the attack value and on damage. What they do not say, or do not agree on,
is marked **our choice**.

**The rule.** The leader of a party gives a member the attacker role. While that member is near the leader, their
physical hits gain a flat number that depends only on the level of the **leader's** leadership skill:

| Leadership | 0–4 | 5 | 6 | 7 | 8 | 9 | 10 | 11 | 12 | 13 | 14 | 15 | 16 | 17 | 18 | 19 |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| Bonus | 0 | 15 | 17 | 18 | 19 | 20 | 20 | 21 | 22 | 24 | 25 | 25 | 27 | 28 | 28 | 30 |

| Leadership | M1 | M2 | M3 | M4 | M5 | M6 | M7 | M8 | M9 | M10 |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| Bonus | 35 | 35 | 37 | 38 | 38 | 40 | 41 | 43 | 44 | 46 |

| Leadership | G1 | G2 | G3 | G4 | G5 | G6 | G7 | G8 | G9 | G10 | P |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| Bonus | 50 | 52 | 53 | 55 | 56 | 59 | 60 | 62 | 65 | 67 | 72 |

**Where the sources disagree.** English, German and Portuguese give this table, and French the same to within
1 point. The Spanish page has higher numbers (40 at M1, 59 at G1) and starts at level 10; the text of the Portuguese page says 11, against its own
table; the Polish one starts at level 1. We take the table the most pages share, from level 5.

**When it holds**, looked at on each hit (or at most one second old, our choice):

| Point | Rule |
|---|---|
| Role | The member has the attacker role, given by the leader. A member has one role at most; the leader cannot take one |
| How many attackers | Two in a party, three when the leader is at P (English and French; German says one below P, Spanish two at P). **Our choice** between them |
| Distance | Attacker and leader on the same map, less than **5,000 units** apart. The wikis say "as for sharing experience"; the number is **our choice**, the range the server already uses there. At exactly 5,000 it does not count |
| Leader | Online and alive (**our choice**, as for sharing experience). Away, dead or offline, the bonus stops and the role is kept: it comes back when the leader does |
| Members near | **They do not count.** No source ties the attack bonus to how many there are; only the experience bonus grows with them. An attacker alone with the leader gets all of it |
| Leader's level | Only the leadership skill counts, not the character's level, nor the attacker's own leadership |
| Ends | The leader takes the role away, the member leaves, or the party ends |
| Against whom | Monsters, metin stones and players alike (**our choice**: no source makes a difference) |

**Not included, on purpose:** the part of the bonus that goes back to the leader, and the two later skills that raise it for the
member and for the leader. They came with much later versions of the game.

**Where it comes in.** For the normal melee hit, the arrow, and the melee and bow skills that start from them. Magic skills and
monsters never have it.

1. Attack grade + 2 × the weapon's draw − 2 × level.
2. Times the hit rate, **truncated toward zero**.
3. Plus 2 × level, plus 2 × the weapon's upgrade bonus, **plus the party bonus**, added once (not doubled).
4. The attack bonuses in percent, truncated; then race, class and element.
5. Minus the victim's defense; and the rest as today.

So the hit rate does not reduce it, and the percentages raise it. It is a whole number and needs no rounding of its own. It must
not go into the attack grade: there the hit rate would cut it, and the wiki's formula puts it apart. The two places in our code are the
shared melee base and the arrow; in the arrow, the loss by distance still applies to the final damage, bonus included.

**Worked examples**, for the melee hit, with no race, class or element bonus, and the victim's defense bonus at 0. "Draw" is the weapon's, before
doubling, and "hit" is the damage after the defense:

| # | Level | DX | Victim's DX | Attack grade | Draw | Upgrade bonus | Attack bonus % | Defense | Leader's skill | Distance | Party bonus | After step 2 | Step 3 | Step 4 | Hit | Hit without the role |
|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| 1 | 30 | 40 | 20 | 120 | 45 | 10 | 0 | 50 | 19 | 1,000 | 30 | 103 | 213 | 213 | **163** | 133 |
| 2 | 30 | 40 | 20 | 120 | 45 | 10 | 0 | 50 | M1 | 1,000 | 35 | 103 | 218 | 218 | **168** | 133 |
| 3 | 50 | 60 | 40 | 220 | 80 | 15 | 20 | 120 | G1 | 4,999 | 50 | 192 | 372 | 446 | **326** | 266 |
| 4 | 50 | 60 | 40 | 220 | 80 | 15 | 20 | 120 | G1 | 5,000 | 0 | 192 | 322 | 386 | **266** | 266 |
| 5 | 75 | 45 | 60 | 330 | 110 | 38 | 0 | 230 | P | 0 | 72 | 252 | 550 | 550 | **320** | 248 |
| 6 | 75 | 90 | 60 | 290 | 95 | 27 | 35 | 230 | M6 | 3,000 | 40 | 240 | 484 | 653 | **423** | 369 |
| 7 | 90 | 60 | 90 | 360 | 140 | 50 | 10 | 300 | 5 | 2,500 | 15 | 291 | 586 | 644 | **344** | 328 |
| 8 | 90 | 60 | 90 | 360 | 140 | 50 | 10 | 300 | 4 | 2,500 | 0 | 291 | 571 | 628 | **328** | 328 |

Example 3 checks that the percentage applies to the bonus (50 becomes 60); 3 and 4, the edge of the distance; 7 and 8, the first
level that gives anything.

**The approved pace holds.** Alone nothing changes: 1,299 h. With the bonus held from level 1 to 99, which nobody can do, a spread party of
section 2.4 gets faster by this much (`experience_model.py`):

| Party | Attackers | Bonus | Hours to 99 without | With |
|---:|---:|---:|---:|---:|
| 2 | 1 | 35 (M1) | 1,159 | 1,138 (−1.8 %) |
| 4 | 2 | 35 (M1) | 1,031 | 1,012 (−1.8 %) |
| 8 | 2 | 35 (M1) | 649 | 643 (−0.9 %) |
| 8 | 2 | 50 (G1) | 649 | 641 (−1.3 %) |
| 8 | 3 | 72 (P) | 649 | 632 (−2.7 %) |
| 2 | 1 | 72 (P) | 1,159 | 1,118 (−3.5 %) |

In PvP it weighs more on whoever hits fast and weak, because it is the same number on every hit. A leader at P takes about 230
books read well, so it is a goal of many months; if the telemetry of section 5.4 shows group fights ending below the 3 s of section 4.4, this
is the first place to look.

**As built.** The state byte of `PartySetState` and `PartyUpdate`: 0 no role, 1 the leader, 2 attacker, 3 tank, 4 support, 5 skill master, 6 berserker, 7 defender; the flag 1 gives the role and 0 takes it away. The client only asks for 2 to 7, so 0 and 1 are ignored by the server. To change a role it sends the old one with 0, then the new one with 1. Only the attacker (2) has an effect; 3 to 7 are refused with a text that says the role is not available yet. The leader gives (`PartySetStateHandler`), one `PartyData.Attackers` list under the manager's lock, at most 2 (3 with the leader at P); every member is told with a `PartyUpdate` and a message; the role goes with the member who leaves. The bonus is `PartyRoles.AttackBonus` in `Entity` at the two places above (melee base and arrow), by the leader's leadership level, on each hit, with the eight examples as a test (`PartyRolesTests`). The leader changes one role a second at most (`PartyData.RoleChangeIntervalMs`, counted for the changes that did something; a text says to wait). The bonus goes to the first attackers only, up to what the leader's leadership allows at the time of the hit (two, three at P): if the leadership falls below P (or another member leads) the third attacker keeps the role and loses the bonus, with no message and no write.

---

## 5. Recommendations

### 5.1 XP, gold and drop rates (old number → new and why)

| Rate | Original | Proposal | Reason |
|---|---|---|---|
| XP, levels 1–69 | ×1 | **×2.5: decision accepted by the owner on 2026-12-20** ("Yes, I accept the XP rate") | 75 in ~163 h (target 150–200 h); makes up for the content hole at 70–78 |
| XP, levels 70–98 | ×1 | **×2: decision accepted by the owner on 2026-12-20** | Puts 99 at ~1,299 h of dedicated play (target: under 1,300 h) |
| Maximum level | 120 (reference client) | **99 at launch: decision accepted by the owner on 2026-12-20** ("Yes, I accept level 99 and the 20 % sash cap"); 105 only with new content | There are no mobs above 100; 99–120 costs 50 billion XP and has nowhere to be earned |
| Sash absorption | up to 25 % | **20 %: decision accepted by the owner on 2026-12-20**, applied on the server | Cuts the biggest PvP power jump (section 4.4) and lowers the cost from ~40 M to ~24 M yang |
| XP cap per kill | 1/10 of the level | **1/10 of the level** | Cuts "power leveling" on mobs far above, with no effect on normal hunting |
| Mob gold (probability and amount) | ×1 | **×1** | Old-school scarcity; only goes up with telemetry (weekly inflation < 3 %) |
| Sale to NPC | price ÷ 5 − 3 % | **same as the original** | It is today the only source on our server, and at 5× it inflates before sinks exist |
| Item drops | ×1 (no data) | **×1 over the new table** (5.2) | The new table is already designed for the intended pace |
| Metin stones | 60 % from 25 to 70 | **60 %, extended to the metins from 75 to 105** (grade +2 to +4) | High-level metins give nothing in the reference client data; they are the best place to put the end-game stone source |
| XP by level difference | normal table for every mob | **the same** (today: the boss table for every mob) | The approved hours were computed with it (section 2.4) |
| XP penalty on death | table per level, cap of 800,000 | **1 in 3, 3 % of the level, cap of 800,000 × the rate; 0 in the city, to a player, in a duel, guild war or arena** (section 2.5) | It costs minutes, not hours; nobody should refuse a duel for fear of losing XP |

### 5.2 Drop targets per hour (for the new table, BAL-09)

The tables themselves are in `drop-tables.md`, written for the server by `drop_tables.py`. This section has the targets they start from.

Computed for the dedicated profile (~700 to 1,000 kills per hour up to 60, ~600 from 60 to 90). The
probability per kill is the target per hour divided by the kills per hour. In our formula, with
delta 100, an entry of x % in the file gives x/400 per kill.

| Item | Band | Target | Per kill (normal) | Bosses / metins |
|---|---|---|---|---|
| Skill book (of the class) | 20–60 | 1 every 2 h | none: metins only | 1/2 per metin, of any class |
| Skill book | 60–90 | 1 every 1.5 h | none: metins only | 2/3 per metin, of any class; none at 75 to 89 |
| Soul stone (G → P) | 40+ | 1 every 6.7 h (it was 25 h; the sum is in `drop-tables.md`, section 2.4) | none | 1/32 per metin, 1/20 per boss |
| Blessing scroll | 50+ | 1 per hour (section 3.5, decided on 27 Dec 2026) | ~1/700 to 1/800 | 1/15 per boss, 1/50 per metin from 85 |
| Refining materials (mob parts) | per map | 4 to 6 per hour | ~1/180 | 3 per boss |
| Spirit stones | metins 25–70 and 90–105 | 1 every ~6 metins | — | 60 % per metin (the grade rises with the level) |

**Who drops each thing follows the public wikis** since 27 Dec 2026 (`drop-tables.md`, section 2.3), so books and soul stones left the ordinary monsters. The
hours count four metins and half a boss.

When implementing each system:
- **Refining (Phase 2 item 2):** ~8–12 h of hunting gold of the band (1.1 to 1.6 M at 135,000/h) is what a weapon of 75
  costs from +0 to **+7** at the blacksmith, with the original's table. The +9 costs 28.5 M with blessing scrolls and
  76 M at the blacksmith (section 3.5): it is the main sink of yang and is not to be lowered.
- **Sash (F2-04):** keep the original's prices. The first grade 4 sash, from 12 % to 19 %, costs
  ~16 grade 1 sashes and ~2.4 M yang, about 11 h of gold of the 81–90 band. **With the decided 20 % cap**,
  the maximum sash costs ~139 grade 1 sashes and ~24 M yang (a 25 % one would cost ~230
  and ~40 M). The source of the grade 1 sashes (quest, boss drop or NPC) has to exist beforehand: without it
  the system does not start.
- **Private and offline shops (F2-10):** a 3 % fee on sales, destroyed (it goes to
  nobody). It is the only sink that grows with the economy.
- **Trades (Phase 2 item 1):** no fee, but with a log (audit).
- **Won (F2-12):** only after the money supply per active player passes 500 M (see the metrics).

### 5.3 Combat: what to align in the code now

1. Critical of normal hits with the raw percentage, as in the original (hit penetration is already
   raw in our code, `Entity.cs`; it only lacks the penetration resistance passive). Afterwards, if the
   `game-designer` accepts, the soft cap of section 4.4 with a switch
   (`Game:Combat:SoftCapNormalHits`).
2. `ATTACK_BONUS` and `MAGIC_ATTACK_BONUS` in real percentage (multiply and then divide).
3. The victim's hit rate with the attacker's level, as in the original, with a test and a comment
   explaining the choice.
4. XP: the normal table for every monster, bosses included (section 2.4); the 1/10 cap; the loss on death (section 2.5).

### 5.4 Economy metrics (telemetry, linked to S0-06)

In the "Pallasite:Game" `Meter`, which already exists (`GameServer.Meter`) and which S0-06's LoadTest already reads:

| Metric | Type | Tags | What for |
|---|---|---|---|
| `YangCreated` | Counter (long) | `source` = mob, npc_sell, quest, event, gm | Yang inflow |
| `YangDestroyed` | Counter (long) | `sink` = npc_buy, refine, sash, shop_tax, guild, death_drop | Yang outflow |
| `YangSupply` | ObservableGauge | — | Sum of the yang of online players (and a daily snapshot of all, from the DB, outside the tick) |
| `ItemsCreated` / `ItemsDestroyed` | Counter | `category` = stone, book, upp, equip, potion, sash; `source` / `sink` | Items by source and by sink |
| `ExpGained` | Counter | `band` = 1-29, 30-59, 60-89, 90-99; `source` = mob, quest | XP per band |
| `LevelReached` | Histogram (h of play) | `level` at milestones (30, 50, 75, 90, 99) | Real time to each milestone, against the targets of 2.3 |
| `Kills` | Counter | `map`, `rank` | Kills per hour and per map (validates the model) |
| `PvpFightDuration` | Histogram (s) | `attacker_job`, `victim_job` | Real time to kill, against the targets of 4.4 |

**As built (BAL-07).** The four counters are `YangCreated`, `YangDestroyed`, `ItemsCreated` and `ItemsDestroyed`, tagged only by `reason` (a `MoveReason`; no categories until somebody needs them), and the gauge is `YangOnline`: the yang of the players online now, the offline ones are not in it, so the alert of 1 % of the money supply stays out (it needs the database). `EconomyMeter` (`CorePluginAPI/Core/Models`) holds fixed `long[]` totals, one `Interlocked.Add` per count, nothing allocated. The lines of the movement log feed it when their batch is committed: a line with no owner before is made, with no owner after is destroyed, a transfer is neither; yang changes count by sign, except `Trade` and `PrivateShop`, where only what is left over in the operation (a fee) counts. The ground is part of the supply: a monster's drops are made at its death (`MobDrop`), what nobody picks up is destroyed when its time ends (`GroundExpired`), and what a player drops and another picks up is not counted (`Dropped`, `PickedUp`, `YangDropped`, `YangPickedUp` are left out). Left out because they only move or reshape what exists (so splitting and joining stacks cannot make the gross numbers grow): the ground reasons above, `StackMerged`, `StackSplit`, `StorageDeposit` and `StorageWithdraw` (one list, `EconomyMeter.IsMoveOnly`). An item number 1 is yang: a drop of it is counted as yang with its amount, which is also what the pickup credits. With the movement log off (`LogMovements`) only the ground is counted: the kills and what expires. Measured: 20,000 kills of 7 counts each, median of 60 alternating pairs, 0.1 us more per kill, no allocation (`EconomyMeterTests`).

Rules: the counters are incremented on the tick (without allocating: tags from a fixed set, like pre-created
`TagList`s), and player names never go in the tags. The `devops-sre` alerts:
weekly inflation (`YangCreated − YangDestroyed`) / `YangSupply` > 5 %; a source with
more than 50 % of the yang created (sign of an exploit or a bot); a player with more than 1 % of the money
supply in a day (audit).

---

## 6. Items proposed for the `producer`

Provisional ids (BAL-xx). The `producer` assigns the final ones and the sprint.

| ID | Title | Owner | Est. | Acceptance criteria |
|---|---|---|---|---|
| BAL-01 | Configurable server rates (`Game:Rates`, in %, documented in `game.md`): XP **per level band** (list of pairs starting level → rate, for example `Exp: [{From: 1, Rate: 250}, {From: 70, Rate: 200}]`), `GoldDrop`, `GoldAmount` and `Item`. The code default is 100 (×1) for everything; the launch profile (the `Game`'s `appsettings`) carries the XP rate decided on 2026-12-20 (×2.5 from 1 to 69, ×2 from 70 to 98). It includes the fix of `GetMobItemRate` (100 without premium; sums in `long`, no overflow); `Game:Drops:Delta` tables with default values so as not to index −1 | gameplay-engineer | S | Tests: with delta 85 and 100 the drop probability is the formula's (no overflow); premium does not reduce the rate; without `Delta` configured the kill does not throw; without configuration the XP of a kill is the ×1 one; with the launch profile, a kill at level 69 gives ×2.5 and at 70 gives ×2 (the 1/10 level cap applies after the rate) |
| BAL-02 | Mob gold like the original: probability by rank × level difference × rate, amount between `GOLD_MIN` and `GOLD_MAX`, boss piles, 1 % of ×10; gold without an owner, as `AddGroundItem` already does. Depends on BAL-01 | gameplay-engineer | S | Tests by table (rank, level difference) with fixed random; 10,000 kills of a pawn of the same level give 20 % ± 1 % gold drops and the right average amount; E2E scenario: killing mobs drops yang that can be picked up |
| BAL-03 | Sale to NPC like the original: shop price × amount (or amount ÷ price for items counted per unit), ÷ 5, − 3 % | gameplay-engineer | S | Tests: selling a weapon of price 1,000 gives 194; selling a stack of 200 pays for the 200; the S1-42 path (DB failure) stays green |
| BAL-04 | XP like the original: the normal level-difference table for every monster (section 2.4), cap of 1/10 of the level per kill, status points only up to 90, XP loss on death (section 2.5) | gameplay-engineer | S | Tests by table: −10 levels gives 50 %, −1 gives 100 % and +15 gives 180 %, on a normal mob and on a boss; a kill never gives more than 1/10 of the level, after the rate and per party member; at level 91 there are no new points; with a fixed draw, reviving on the spot takes 3 % up to 800,000 × the rate, never below 0 in the level, and losing and regaining it gives no extra status points; nothing is lost in the city, below level 10, to a player, in a duel, guild war or arena; logging out dead counts as reviving on the spot |
| BAL-05 | XP split by damage and by party (party bonus by number of members and distribution by level), with the `game-designer`'s spec | gameplay-engineer (with game-designer) | M | Spec in the PR; tests: two attackers at 50/50 damage take half each; a party of 3 of the same level receives the spec's bonus; whoever is not near (outside the field of view) does not receive; E2E scenario with 2 bots in a party |
| BAL-06 | Combat aligned with the original: raw critical on normal hits (penetration is already raw; the penetration resistance passive is added), `ATTACK_BONUS` in real percentage, hit rate with the attacker's level (written decision); soft cap on hits and magic defense behind options (`Game:Combat`), off by default. Together with S1-39 | gameplay-engineer (with game-designer) | M | Tests by table with values computed by the original formula: 30 % critical gives 30 % on normal hits; +30 % attack raises damage 30 %; with the options on, the cap and the magic reduction give the values of section 4.4 |
| BAL-07 | Economy telemetry (table of section 5.4) in `GameServer.Meter`, without allocations on the tick, and inflation and concentration alerts | devops-sre (with gameplay-engineer) | M | The metrics show up in Prometheus/Aspire; a tick benchmark with the metrics does not regress more than 5 %; test: buying, selling and picking up gold moves the right counters; the alerts are documented |
| BAL-08 | Extract the missing reference client data to the resources folder (outside the repo): `shop`, `shop_item`, `refine_proto` and `skill_proto` tables from the MySQL dump (part 002) and the server's drop files from the VM, if they are full there | persistence-engineer | S | Files in the reference server data (kept outside the repository)db/` with a note in the resources' `README`; nothing in the repo; the analysis script now reads `refine_proto` and `shop` and the study is updated with the refining and potion costs |
| BAL-09 | Own drop table (written by us, not copied): books, soul stone, scrolls, materials per map and metin stones from 75 to 105, with the targets of section 5.2, in the formats `DropProvider` reads. Depends on BAL-01 | balance-designer (with gameplay-engineer) | M | The files load without warnings; a simulation of 100,000 kills per band (script or test) stays within ±10 % of the targets per hour; no line copied from the original |
| BAL-10 | Server `exp.csv` for launch: 99 levels with the original's curve (the numbers are a game curve, but they are generated by a formula of ours that approximates it to ±2 % per band) and the rates of section 5.1 by configuration. Maximum level 99 and XP rate decided by the owner on 2026-12-20 (record in the ROADMAP) | balance-designer (with game-designer) | S | `src/Libraries/Game.Server/Data/exp.csv` with 99 rows, generated by `docs/design/experience_curve.py` (section 2.6); the total per band stays within ±2 % of the table in section 2.1; with the rates, the model gives 75/90/99 within the targets of section 2.3 |
| BAL-11 | Sash cap in F2-04: maximum absorption of 20 % (owner's decision, 2026-12-20) applied **on the server** (rule 3): on creating grade 4, on combining (no upgrades above 20 %) and on loading the item (a socket with more than 20 % becomes 20 %, with a log warning). The value stays in configuration (`Game:Sash:MaxAbsorption`, 20 by default). It goes into the F2-04 criteria | gameplay-engineer (with game-designer) | S | Tests: the grade 4 created never goes over 20 %; combining a 20 % sash is refused without charging yang; an item with 25 % in the DB loads at 20 %; the client receives the capped value; sash E2E scenario with the combination stopping at 20 % |
| BAL-12 | Content hole at 70–78 (section 2.2): spiders 2 (mobs of level ~64) are below the player and the Exile caves 1 (~85) still 8 or more levels above; the 71–80 band takes 456 h against 110 h at 61–70. A map or dungeon around level 75 (mobs of 72 to 78), with a `game-designer` spec and `quest-designer` quests | game-designer (with quest-designer and balance-designer) | M | Spec with map or dungeon, mobs and levels; with the proposed spawns, the script's model gives the 71–80 band at most 1.5 times the hours of the 61–70 band (today 4.1 times) |

**Notes for the `game-designer`** (decisions of 2026-12-20, the owner's words: "Yes, I accept level 99
and the 20 % sash cap"):
- Maximum level 99 at launch: the content and quests up to 99 are enough; the 70–78 hole (section
  2.2) asks for a map or dungeon of level ~75.
- Sash: the F2-04 spec (`client-systems.md`, §2) has to say that the maximum absorption is
  20 % and that the server applies the cap (not the client), as in BAL-11. The combination table at grade 4
  becomes "random between current + 1 and min(current + 5, 20)".
- Launch XP rate accepted by the owner on 2026-12-20 ("Yes, I accept the XP rate"): ×2.5 from 1 to
  69 and ×2 from 70 to 98, in the launch profile of `Game:Rates` (BAL-01).
- The 70–78 content hole is in BAL-12 (map or dungeon around level 75).

### Dependencies and order

```
BAL-01 ─┬─ BAL-02 ─┐
        ├─ BAL-03 ─┼─ BAL-07 (measure) ─ beta
        └─ BAL-09 ─┘
BAL-04 ─ BAL-05
BAL-06 (with S1-39) ─ F2-03 elements ─ F2-04 sash (with BAL-11)
BAL-08 ─ update of this study (refining, shops)
BAL-10 (before the closed beta)
BAL-12 (map or dungeon of ~75, before the open beta)
```

## Appendix: limits of this study

- The hunting model is of a single reference player (warrior) and always chooses the best map.
  In practice, parties hunt faster and casual players slower: the two profiles
  give the range. The `LevelReached` metric (5.4) replaces the model as soon as there are players.
- The PvP model has no item bonuses, critical, control, movement or party buffs. It serves
  to compare rules and classes among themselves, not to predict real duels.
- Sections 2.4 and 2.5 are for hunting alone or in a party of one level, without quests, XP items or the 70–78 content of
  BAL-12. In 3.5, how often a scroll or a sword is found is an assumption: there is no drop table yet.
- NPC shop prices: to be extracted (BAL-08).
- The skill formulas come from the client's skill table (read-only, evaluated by an evaluator
  with an allow list in the script). The server's `skill_proto` may have different cooldowns (see the note
  on Berserk in `docs/qa/reference-client-validation.md`).

## Double shot (skill 46)

The table's one hit is the damage of the whole volley. Every arrow of the level lands (2 + floor(6 * k) of them: 2 at level 1, 3 at 10, 5 at 20, 6 at 30, 9 at 40, the same count the client fires)
and each carries its share of that hit. The one hit is rolled on the first arrow that lands on each victim, with the formula, the victim's own defence, resistance and element and the scratch rule
asked once for it (the arrows on another victim take shares of that victim's hit, not of the first one's); it is divided by the arrows and the remainder goes one point at a time to the first arrows, so a full volley on one target adds up to the
table's one hit exactly, at every level. A hit smaller than the arrows leaves the last arrows with 0: they land and do nothing. An arrow that does not
land (the target is dead or out of reach) loses its share: the share is not given to another arrow. The skill's own effect (poison, stun, ...) is rolled once for the volley,
on the first arrow that lands; the life and spirit taken follow the damage of each arrow; a critical hit is rolled on each arrow and doubles its share
only, and a piercing arrow adds its share of the victim's defence (1/N of it). Arrows still come from the quiver one by one.
