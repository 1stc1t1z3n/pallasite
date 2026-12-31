# Back to the classic pace: respawn, death, recovery

Author: `balance-designer`, 26 Dec 2026. State: **proposal**; it follows section 7 of [first-hour.md](first-hour.md). Computed by
[respawn_model.py](../../../tools/analysis/respawn_model.py) on the spawn places of a server's own data (three minutes); nobody played it. The rates (x2.5, x2 from 70) do not change.

**In short**
1. **The classic respawn can be turned on, with a limit: a place does not fill while the monsters left there without a leader are two groups' worth.** The classic refills whenever the leader is gone, whatever followers still stand; without a limit a ground keeps growing.
2. **The classic clock and the dynamic respawn are not on together:** with the clock on, the dynamic one is ignored, with a warning at the start. "Today" on this page is the server's default, dynamic off.
3. **Nobody hunts slower.** One hunter from level 30 up kills about 12 % more an hour, a party of 4 14 to 33 % more, a crowded ground 8 to 59 % more. No rate has to change.
4. **The change that weighs most on one hunter is the SP.** In a fight a warrior gets back about a tenth of what he does today. It should go on together with the respawn, not alone.
5. **Two things here depart from the classic, and wait for the owner:** the limit of two groups (needed), and clocks spread over the time of each place instead of all starting within 16 s (optional).

## 1. The two rules

| | Today | Classic |
|---|---|---|
| When a group comes back | the time of the place after its **last** monster is gone | the place looks at every turn of its own clock, and fills if the **leader** is gone |
| Wait after the kill | the whole time | anything from nothing to the whole time, half on average |
| One follower left alive | the place stays empty | it comes back all the same, and the follower stays |
| The clocks of a map | none | all start within 16 s, so places with the same time fill together, in waves |

"Leader" is the monster the group came with as leader, not the first that is still alive.

## 2. Before and after

A warrior of the level, dedicated (kills whole groups, walks 4.5 m/s to the nearest one), on a ground of 60 places. Per person an hour; "12" and "24" are strangers sharing the 60 places,
with the whole map as crowded. The mean of ten seeds; a change is taken seed by seed against today, and ± is twice its standard error.

| Levels (player) | Who | Kills today | Classic | Classic, clocks spread | For operators with the dynamic respawn on today |
|---|---|---:|---:|---:|---:|
| 1-15 (10) | one | 1,581 | 1,695 (+8 ± 7 %) | 1,687 (+7 ± 7 %) | 1,581 (0) |
| | party of 4 | 966 | 1,287 (+33 ± 2 %) | 1,271 (+32 ± 2 %) | 967 (0) |
| | 12 | 1,212 | 1,487 (+23 ± 1 %) | 1,492 (+23 ± 1 %) | 1,380 (+14 ± 1 %) |
| | 24 | 618 | 979 (+59 ± 2 %) | 985 (+60 ± 2 %) | 802 (+30 ± 1 %) |
| 30-45 (38) | one | 622 | 706 (+13 ± 3 %) | 694 (+12 ± 5 %) | 621 (0) |
| | party of 4 | 360 | 409 (+14 ± 1 %) | 429 (+19 ± 2 %) | 356 (-1 ± 2 %) |
| | 12 | 400 | 470 (+17 ± 1 %) | 559 (+40 ± 1 %) | 524 (+31 ± 2 %) |
| | 24 | 195 | 258 (+33 ± 2 %) | 316 (+63 ± 2 %) | 244 (+25 ± 1 %) |
| 60-75 (70) | one | 709 | 789 (+12 ± 5 %) | 786 (+11 ± 4 %) | 710 (0) |
| | party of 4 | 423 | 487 (+15 ± 1 %) | 486 (+15 ± 1 %) | 425 (0) |
| | 12 | 369 | 399 (+8 ± 3 %) | 544 (+47 ± 1 %) | 459 (+24 ± 2 %) |
| | 24 | 186 | 265 (+43 ± 1 %) | 282 (+52 ± 1 %) | 258 (+39 ± 1 %) |

What they gain an hour, today and classic:

| Levels (player) | Who | Part of a level | Yang | Drops |
|---|---|---:|---:|---:|
| 1-15 (10) | one | 398 %, 375 % (-2 ± 15 %) | 8,700, 8,700 | 124, 130 |
| | party of 4 | 287 %, 366 % (+28 ± 19 %) | 5,300, 6,800 | 74, 98 |
| | 12 | 337 %, 407 % (+21 ± 1 %) | 7,200, 8,800 | 96, 117 |
| | 24 | 170 %, 274 % (+61 ± 3 %) | 3,700, 5,900 | 49, 77 |
| 30-45 (38) | one | 67 %, 75 % (+13 ± 4 %) | 55,800, 62,700 | 80, 91 |
| | party of 4 | 66 %, 75 % (+20 ± 36 %) | 38,000, 43,200 | 51, 58 |
| | 12 | 52 %, 62 % (+19 ± 1 %) | 38,700, 45,700 | 53, 63 |
| | 24 | 25 %, 33 % (+32 ± 2 %) | 18,500, 24,500 | 26, 34 |
| 60-75 (70) | one | 1.9 %, 2.1 % (+11 ± 5 %) | 138,000, 153,000 | 63, 70 |
| | party of 4 | 1.5 %, 1.7 % (+11 ± 6 %) | 88,000, 98,000 | 39, 44 |
| | 12 | 1.0 %, 1.1 % (+7 ± 3 %) | 72,800, 78,100 | 33, 35 |
| | 24 | 0.5 %, 0.7 % (+42 ± 2 %) | 36,600, 52,100 | 17, 24 |

- **How sure:** the kills are within 1 to 3 % for a party and a crowd, and 3 to 7 % for one hunter. The experience of one hunter at level 10 and of a party up to 45 depends on which monsters stand near where they start, by 15 to 36 %: read only the kills there.
- **Nothing to kill:** practically never for one, a party or 12, under any rule. With 24, today 1 %, 10 % and 22 % of the time (level ranges in order), classic 0 %, 3 % and 20 %, clocks spread 0 %, 0 % and 7 %.
  The longest wait at 60-75 falls from 263 s to 71 s.
- **What spreading the clocks adds:** in waves everybody clears the same ground and then walks far for the last groups. Spread, 12 people from 30 up kill 19 to 36 % more than with the classic's waves. It is not needed for anybody to keep the pace of today.
- **An operator who has the dynamic respawn on** loses 10 to 13 % of the kills with 12 on a ground from 30 up when he changes to the classic clock, and gains everywhere else. With the clocks spread he loses nowhere.
- **Yang and drops** move with the kills: about a tenth more for one hunter from 30 up, more in a crowd. Look at the yang by reason after a week.

## 3. Why the classic clock needs a limit

The classic refills a place whenever the leader is gone, whatever followers still stand there, and normal play leaves some: a follower that lost its way, a group somebody ran from. Nothing takes them away.
The model where every follower is left standing gives the ceiling:

| Levels | Without a limit, after 1 h and 4 h | With a limit of two groups, after 1 h and 4 h |
|---|---:|---:|
| 1-15 | 9 and 35 times the normal | 2.0 and 2.0 |
| 30-45 | 4 and 11 | 2.4 and 2.5 |
| 60-75 | 4 and 12 | 2.3 and 2.3 |

- **The limit:** at its turn, a place whose monsters without a leader are as many as two of its largest groups does not fill. It fills at the first turn after some of them die. No time limit is needed.
- **Two and not one:** with hunters who leave a third of the followers alive, a limit of one group held places back on all three grounds, a limit of two never did.

## 4. The other changes

| Change | Today | Classic | What it does |
|---|---|---|---|
| Experience lost at a death (1 death in 3, at most 800,000 before the rate) | 3 % | 4 % at 10-27, 3 % at 28-44, 2 % at 45-62, 1 % from 63 | An average death, in minutes of hunting: level 20 0.4 to 0.5; level 55 2.0 to 1.3; level 63 1.9 to 0.6; level 70 2.9 to 1.6. From 85 the ceiling decides: the same. **Small** |
| Share of the biggest damager | none: by damage | 20 % first, the rest by damage | Half and half becomes 60/40; 70/30 becomes 76/24. A helper always loses a fifth of his share. Nothing changes for one alone or inside a party, which counts as one attacker |
| Experience of a stone's monsters | all to who kills them | half goes to the stone, and is paid when it breaks | Who breaks it loses nothing up to the most one kill gives (a tenth of a level). A whole stone calls about 80 monsters: half of them is 10 % of a level at 10 (so part is lost), 4 % at 38, 0.1 % at 70. Who leaves it for others loses the half |
| Life in a fight | nothing for 10 s after a hit, then 15 + 5 % each 3 s standing | 15 + 1 % each 3 s in the fight, 5 % after 3 s still | 10 life a second at level 10, 39 % of what a group deals; 17 at 38 (4 %) and 26 at 70 (2 %). **It helps the first levels only**; rests start 7 s sooner |
| SP in a fight | 15 + 5 % each 3 s standing, 15 + 1 % moving | 2 + 0.5 %; shaman and black magic sura 2 + 1 % | **Large**, below |

**The SP.** Three attack skills used whenever they are ready, at the middle of their mastery, level 38:

| | SP a second they cost | Comes back today (standing) | Classic, in a fight | A full bar lasts | Full again by resting: today, classic | Blue potions to never stop, an hour |
|---|---:|---:|---:|---:|---:|---:|
| Warrior | 22-25 | 22 | 2.3 (9 to 11 % of the cost) | 44-51 s | 46 s, 158 s | 280-329 medium, 81,000-95,000 yang |
| Ninja (dagger) | 19 | 22 | 2.3 (12 %) | 61 s | 46 s, 158 s | 237, 68,000 yang |
| Shaman (dragon) | 39 | 48 | 9.0 (23 %) | 88 s | 54 s, 89 s | 424, 122,000 yang |

- Today skills are nearly free. With the classic one drinks, rests, or hits with plain blows; to cast without stopping costs more than the 56,000 yang the same hour finds. Nobody will, as in the classic.
- With skills for a tenth of the time and the new respawn, one hunter kills 577 an hour at 38 (today 622, -8 ± 3 %) and 674 at 70 (today 709, -5 ± 4 %); at 10 nothing is lost. **The two changes nearly cancel**, so they should come together.
- The blue potions are also a new yang sink, against the extra yang of section 2.

## 5. What to build, and how to know it is right

| Item | Owner | Size | Done when |
|---|---|---|---|
| The limit of two groups on the classic clock. **Departs from the classic: waits for the owner** | `gameplay-engineer` | S | A test kills 20 leaders at a place and never the rest: it never holds more than two groups' worth of followers and one group. A kill of the rest fills it at the next turn |
| Clocks spread over the time of the place, by a setting that is off. **Departs from the classic: waits for the owner** | `gameplay-engineer` | S | With it on, 100 places of 60 s fill evenly over the minute, not in 16 s |
| The dynamic respawn is ignored while the classic clock is on | `gameplay-engineer` | S | The start warns in one line when both are on, and the times are those of the clock |
| What 2.4 times the monsters on one ground cost | `qa-performance` | S | Measured in CI, against the tick's target, before the clock is on anywhere |
| Respawn and SP by class go on the same day | `tech-lead` | - | One entry in the news for the players |

## 6. What this cannot tell

- One warrior stands for all; on foot, straight lines, no walls, no deaths. A horse makes the walk shorter and the crowd worse. The life a group takes is an estimate with +3 pieces.
- Hunters who gather several groups before hitting: the model takes one at a time.
- How many people really share a ground: 12 and 24 on 60 places are assumptions.
- The size of a stone's groups was taken as that of the maps' groups.
