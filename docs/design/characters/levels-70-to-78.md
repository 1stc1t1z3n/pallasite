# Levels 70 to 78 (BAL-12)

Author: `game-designer`, 22 Dec 2026. State: **proposal, waiting for the owner**. The hours come from the hunting model of
[game-loop-and-balance.md](game-loop-and-balance.md) (section 2.2), with the correction and the target of the `balance-designer`.

From 60 to 69 a player spends 36 hours. From 70 to 77, **154**: the best place is still the second floor of the Spider Dungeon, 8 to 17 levels
below, and the experience falls from 10.9 million an hour at 70 to 4.0 at 77. At 78 the first floor of the Grotto of Exile opens and it goes back to 12.5.
(Older documents say 183 hours, and 1,299 to 99: they counted monster groups of that cave that cannot spawn.)

| | What | Needs | From 70 to 77 |
|---|---|---|---:|
| today | | | 154 h |
| **A. Main: the upper tower** | the last three floors of the demon tower, for a party, with prizes twice a day | the dungeon engine, and one file | 138 h with two runs a day |
| **B. Cheaper: the red forest worth its level** | the experience of one existing map at 210 %, from level 70 up | one small setting, and one number | **121 h** |
| both | | | 117 h |

**Recommendation: B now, A as the first dungeon.** They do different things. **B solves the hours**, also for whoever plays alone: it is one small
setting, plus a way to reach the map. **A hardly shortens the levels; it is worth making for its prizes and the company.** Neither has a new
monster or drawing, and neither changes the levels outside 70 to 78.

## The target

About **120 hours** from 70 to 77, which is about 8 million an hour alone at level 75. It takes away the wall at 75 to 77 and keeps the way to 99
within 5 % of the approved one.

| Level | 69 | 70 | 71 | 72 | 73 | 74 | 75 | 76 | 77 | 78 |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| Hours today | 5.4 | 7.8 | 9.1 | 10.9 | 13.3 | 16.5 | 21.8 | 29.9 | 45.1 | 16.2 |
| Hours with B | 5.4 | 7.8 | 9.1 | 10.9 | 13.3 | 15.8 | 18.3 | 21.3 | 24.4 | 16.2 |

**Against the approved pace** (targets of section 2.3 there: 75 in 150 to 200 hours, 99 in 1,200 to 1,300):

| Dedicated player | 70 to 77 | To 75 | To 90 | To 99 |
|---|---:|---:|---:|---:|
| Today | 154 h | 154 h | 528 h | 1,268 h |
| **B** | **121 h** | 153 h | 495 h | 1,234 h |
| A, two runs a day (a fifth of the time) | 138 h | 153 h | 512 h | 1,251 h |
| A, half of the time | 121 h | 152 h | 495 h | 1,235 h |
| B and A, two runs a day | 117 h | 152 h | 491 h | 1,230 h |
| B and A, half of the time | 112 h | 151 h | 486 h | 1,225 h |
| A, always in the tower | 104 h | 150 h | 478 h | 1,217 h |

All stay inside both targets. The casual player goes from 233 to 189 hours with B, and from 2,156 to 2,112 to 99.

---

## B. The red forest worth its level

The map `metin2_map_trent02` has monsters of 74 to 82, a boss and metins. It is the right place, and gives 3.8 million an hour at 75: nobody goes
there for the experience.

**One rule:** on this map a kill gives **210 %** of the experience, to players of **level 70 or more**.

| Per hour, alone | 70 | 72 | 74 | 75 | 76 | 77 | 78 |
|---|---:|---:|---:|---:|---:|---:|---:|
| Best place today | 10.9 M | 9.7 M | 7.9 M | 6.7 M | 5.5 M | 4.0 M | 12.5 M |
| Red forest, 100 % | 4.5 M | 4.2 M | 3.9 M | 3.8 M | 3.6 M | 3.6 M | 3.5 M |
| **Red forest, 210 %** | 9.5 M | 8.9 M | 8.3 M | 8.0 M | 7.7 M | 7.5 M | 7.3 M |

What other numbers give, from 70 to 77: 200 % 125 h, **210 % 121 h**, 220 % 117 h, 250 % 105 h.

- **When it pays:** the Spider Dungeon stays the best place up to 73, the forest from 74 to 77, the Grotto of Exile from 78. **From level 70 up** is a guard:
  who is below does not come to be pulled by others.
- **Can one live there?** Its monsters hit somewhat less than the strong ones of the second floor of the Spider Dungeon (about 600 to 750 a blow against 800, estimated on the
  same armour), but some shoot, and there are several of them at a time. It is for who has equipment of 65 or more.
- **Prizes:** the ones of `drop-tables.md` (branch `docs/drop-tables-2`) as they are: three times the pieces and more than four times the yang of the Spider Dungeon.
  *To watch:* the four levels spent there leave some 22 million yang, and the whole of 70 to 77 about 25, against 12 today. If it is too much,
  `GoldAmount` does not help, because it is for every map: the yang table of that document does.
- **Boss:** the one of the map, at its place and time. No daily limit: whoever comes first, with the split by damage that exists.
- **Old school:** it is hunting on a map of the original. The player only notices that it is worth going.

Why not other ways: more experience in the monster table changes the original and the same monsters elsewhere; new monsters with other
numbers need the client to know them; a rate for the levels 70 to 77 would leave everybody in the Spider Dungeon.

### What is missing in the server

| | |
|---|---|
| `Game:Rates:Maps`: map, percent, from which level | does not exist. **S.** Applied to each player's share, next to the server rate and before the cap of a tenth of a level, so the level counts per person and the cap still holds |
| The way there | portals (CT-09) or a teleporter. It is missing for every map, not only for this one |
| Data | one entry in the configuration |

### Tests
| # | Case | Expected |
|---|---|---|
| 1 | a kill of 1000 at the player's level, map with 250, player of 70 | 2500, times the rate |
| 2 | the same, player of 69 | 1000, times the rate |
| 3 | party of 69 and 75 | each share counted with its own rule |
| 4 | a kill that would pass a tenth of the level | the tenth |
| 5 | a map that is not in the list | as today, to the unit |
| 6 | an unknown map, a percent below 0 or above 1000 | the server does not start, and says which entry |
| 7 | drops and yang on that map | unchanged |

---

## A. The upper tower

The demon tower is a dungeon of the original: a party climbs, breaks stones, looks for a key and kills the Reaper. Its last three floors ask
for level 75, and their monsters are of 70 to 75, with a boss of 78 ([official wiki](https://en-wiki.metin2.gameforge.com/index.php/Demon_Tower),
[atlas of a fan site](https://metin2atlas.com/en/map/demon-tower/)). The map (`metin2_map_deviltower1`) and the monsters come with the original game's data, so
there is nothing to draw. Its spawn file only fills the first floor: the rest was called by a script, which is what the file of the dungeon does here.
A player has no way in today.

| | |
|---|---|
| Who | party of **2 to 8**, level **70 to 80**. The original asks for one member of 75; we ask everybody for 70 |
| Where | the guard of the tower, in the temple where he always stood |
| Copies | each party has its own |
| How long | 20 to 25 minutes with four; 45 minutes at most |
| How often | **as often as they like.** The prizes, **twice a day** per character |
| Ticket | none, as in the original |

### Floor by floor
Each floor is an apart place of the same map, so **going up is moving the party inside the map**: no door, and no new loading.

| Floor | What | Ends when |
|---|---|---|
| **7. The stones** | Four metins, of the ones of this floor. Each has its guard, and breaking one calls more | the four are broken |
| **8. The key** | Waves of demons. One of them carries the key: it comes out after 120 to 180 kills, nobody knows when | the key came out |
| **9. The Reaper** | The Reaper and his guard. At 75, 50 and 25 % of life he calls another group | he falls |

- About 400 monsters in all. The Reaper takes four players of 75 about 2 minutes and a half, and two players almost 5.
- Between floors, 30 seconds to breathe. The party goes up together.
- **Dying:** one gets up at the beginning of the floor. Three deaths per person; after that one watches.
- **Losing the connection:** 3 minutes to come back. **Time over:** everybody leaves, without prize.

### Experience
The monsters of the tower give little for their life: by themselves, less than the red forest at 210 %. So two numbers of the dungeon, not of
the monsters:

| | |
|---|---|
| experience of the monsters inside | 300 % |
| for finishing, each one | 500,000, before the rate (1,000,000 at ×2) |

| Party at 75 | One run | Each one receives | Per hour |
|---|---|---:|---:|
| 2 | about 35 min | 6.4 M | 11 M |
| **4** | about 25 min | **4.1 M** | **10 M** |
| 8 | about 18 min, held by the waves | 3.4 M | 11 M |

The minutes are an estimate from the same model, with walking and waiting added; they were not played. With four it is 1.2 times
what one hunts alone in the red forest with B (8.0 M), inside the ceiling of 1.25 of [creating-content.md](../creating-content.md). With two and with
eight it is about 1.4 times, above it: to be measured before opening. A party that can stand the first floor of the Grotto of Exile makes more there (17 M and up), so
the tower does not become the only place to go. Whoever does nothing in the party gets nothing: [party-taking-part.md](../social/party-taking-part.md).

### Prizes
The Reaper and the four stones drop nothing on the ground: otherwise a party would enter, break the stones, leave and enter again. The other monsters
drop what their tables say. At the end, each member who took part and still has one of the two prizes of the day gets **their own**. Many parties run at the
same time and each member draws, so most chances are lower than the ones of a boss in the open. The scroll and the soul stone are higher, for the reason below:

| Prize | Boss of 75 in the open ([drop-tables.md](../items/drop-tables.md)) | Tower, each member |
|---|---:|---:|
| piece of equipment of 65 to 75, with the upgrade of a boss | 3 | 1 |
| skill book | — | 1 |
| material that no monster has | 2 | 1 |
| blessing scroll | 1/15 | **1/3** |
| item that changes bonuses | 1/2 | 1/4 |
| item that adds a bonus | 1/3 | 1/6 |
| first grade sash | 1/3 | **1/6** |
| soul stone | 1/20 | **1/13** |
| special weapon of level 70 | 1/60 | **1/120** |
| bell of level 52 | 1/60 | 1/120 |
| yang | | 60,000 |

**Scroll and soul stone (27 Dec 2026).** An open boss falls in minutes, and a run takes about 25. So these two are measured against 25 minutes of hunting outside, with its metins, and a run
gives at most 1.25 times that, the ceiling of [creating-content.md](../creating-content.md). How often is our choice, no public source.

| Each member, party of four | 25 minutes outside | One run | Run against outside | Prize against an open boss |
|---|---:|---:|---:|---:|
| soul stone | 0.063 | 0.077, all of it the prize | 1.23 times | 1.5 times |
| blessing scroll | 0.42 | 0.47: 0.14 from the monsters of the tower and 0.33 the prize | 1.14 times | 5 times |

The scroll is that far above the boss because outside it comes from ordinary monsters, and in 25 minutes the tower has few for each member. With eight members a run is shorter, and gives
about 1.7 times the soul stones of the same minutes outside: the two prizes a day are the limit. They are one soul stone in six and a half days.

Somebody who takes both prizes every day sees a special weapon about once in two months, and two sashes a week. Everything can be traded. With the
prizes of the day taken, one still gets the experience and helps the others.

### Its place in the world
In the original's list of maps the tower is at (204800, 665600), 3 by 3 squares. The last of its three columns is also covered by a large map that begins at
(256000, 665600). The server keeps one map per square, and the last one loaded wins: part of the tower would belong to the other map.

**Place: (51200, 665600)**, on the same line, 6 squares to the west. The 3 by 3 squares there are free in the server's data and in the client's list, and the
world does not grow. It is one line in the server's `atlasinfo.txt` and the same line in the client's list, published together: the client knows a map by its position.
A realm that does not use the other map can leave the tower where it is. The check of the content (CT-03) already has the rule "map overlapping another".

### Why it is old school
It is the tower everybody remembers, with its order: stones, key, Reaper. A party that talks, no arrow on the ground, no list of tasks, no
ticket from a shop. What is ours: each party has its copy, so nobody waits or steals the boss, and the prize does not depend on who clicks first.

### What is missing in the server

| Missing | Step | Needed for the tower? |
|---|---|---|
| **Instances**: a copy of a map for one party | DG-01, DG-02 | yes |
| Entering together, checks, going back | DG-03, S1-142 for the tests | yes |
| Coming back after losing the connection, server down | DG-04 | yes |
| **Phases and clocks from a file** | DG-05 | yes, **without doors** |
| Boss that calls groups, and returns to its place | DG-06 | yes |
| Twice a day, own prize, collecting later | DG-07, QM-08 for the day | yes. It replaces the **box**, which the server cannot open |
| Doors | part of DG-05 | **no**: floors apart |
| New monsters and items, inheritance, export to the client | CT-01, CT-02, CT-05 | **no** |
| Check of the file | CT-03 | only the part of dungeons |
| Skills of monsters | S2-11, CT-10 | no. Later the Reaper gets better with them |
| In the engine, new for this one | with DG-05 and DG-07 | going to another place of the map; "after N to M kills"; percent of experience; experience as a prize; limit on the prize and not on the entry |

**Only data:** which map and places, groups, waves, times, percent, prizes, texts.

**It could be the first dungeon**, before the mill cellar: the cellar has a new monster and a new sword, so it waits for the packs and for the
client. The tower waits only for the engine.

*To confirm:* that the client opens the tower at its new place with only that line changed; that the floors are really apart in the terrain file; that the client accepts being moved inside that map; the life of the metins with a
party of two.

### Tests
The list of section 5.6 of `creating-content.md`, and:

| # | Case | Expected |
|---|---|---|
| 1 | party with a member of 69, one far away, one alone | refused, and it says who |
| 2 | two parties at the same time | nobody sees the other's monsters, items or chat of the place |
| 3 | the four stones broken | everybody on floor 8, also the one who was far away on floor 7 |
| 4 | fixed random source: key at kill 140 | at 139 nothing, at 140 the floor ends |
| 5 | one hit takes the Reaper from 80 to 20 % | the three groups come, once each |
| 6 | third run of the day | experience yes, prize no, with a text |
| 7 | full bag at the end | the prize waits at the guard, and is taken once |
| 8 | member who did nothing | no experience and no prize; the day's prize is not used |
| 9 | server killed on floor 9 | everybody at the guard, no prize used |
| 10 | 30 copies with 4 bots | the targets of DG-09 |

---

## The next dungeon, with data only

Everything that is of one dungeon is in one file. This is the tower (positions and groups left out):

```jsonc
{
  "id": "upper-tower", "map": "metin2_map_deviltower1",
  "entry": { "npc": 0, "minLevel": 70, "maxLevel": 80, "minPlayers": 2, "maxPlayers": 8 },
  "exit": { "map": "metin2_map_milgyo", "x": 0, "y": 0 },
  "timeLimitSeconds": 2700, "reconnectSeconds": 180, "deaths": 3,
  "experiencePercent": 300,
  "phases": [
    { "id": "stones", "at": { "x": 0, "y": 0 },
      "onStart": [{ "spawnMonster": 0, "count": 4 }],
      "until": { "killed": "all" }, "restSeconds": 30 },
    { "id": "key", "at": { "x": 0, "y": 0 },
      "onStart": [{ "waves": [0, 0, 0], "everySeconds": 40 }],
      "until": { "killedBetween": [120, 180] }, "restSeconds": 30 },
    { "id": "reaper", "at": { "x": 0, "y": 0 },
      "onStart": [{ "spawnMonster": 0 }],
      "until": { "killed": 0 },
      "onEnd": [{ "reward": "reaper" }] }
  ],
  "bosses": { "0": [{ "belowHpPercent": 75, "spawn": 0 }, { "belowHpPercent": 50, "spawn": 0 }, { "belowHpPercent": 25, "spawn": 0 }] },
  "rewards": { "reaper": { "perDay": 2, "experience": 500000, "table": "tower-reaper" } }
}
```

**To make another one:**
1. Choose a map the client has, and copy the file with another `id`.
2. Say who enters, where each floor begins, which groups come and what ends each floor. The conditions: all dead, one killed, so many killed, a place
   reached, an item used, time gone by.
3. Set the experience and the prizes with the budget: at most 1.25 times an hour of hunting at that level.
4. Run the check. It says what does not exist, a floor without end, a boss that never comes.
5. Play it with a party in development, change numbers without a restart (CT-06), and publish.

**Without a line of code, right after:** the **lower tower** (floors 1 to 6, monsters of 57 to 72, bosses of 75, for levels 55 to 70) is the same map and
another file. The third floor of the Spider Dungeon and the catacomb come next in the same way.

**With new monsters and equipment:** first the packs (CT-01 to CT-05): a monster or a piece that takes everything from an existing one and
changes some numbers, and the client's copy of them. With them the mill cellar can be made, and then whatever the owner wants to invent.
**With code:** only a trick the file has no word for.

---

## Order

```
now:    Game:Rates:Maps (S) -> red forest at 210 %            (needs a way to the map: CT-09)
then:   DG-01 -> DG-02 -> DG-03 -> DG-04
                       -> DG-05 (no doors) -> DG-06
                 QM-08 -> DG-07
        -> the file of the upper tower -> DG-09, DG-10 -> played by the owner
after:  the file of the lower tower; CT-01 to CT-05 -> the mill cellar
```

When the tower opens, the metrics decide if the percent of the forest changes, not this page: hours per level from 70 to 77, and where they are spent.

## For the balance-designer
1. The 210 % (it was asked for about 120 hours).
2. The 300 % and the 500,000 of the tower, with 2, 4 and 8 players, measured with skills and potions.
3. The yang of the red forest.
4. The prize table, twice a day.

How the hours were made: the model of `experience_model.py`, level table "Approved", with the experience of one map multiplied, or with a part of the time of each
level spent at 9.7 million an hour, where that is better. The groups of the second floor of the Spider Dungeon with a monster that does not exist are left out.

## Decisions for the owner

1. **The red forest at 210 % of experience from level 70, now?** Recommended: yes. From 70 to 77 it goes from 154 to 121 hours, and 99 comes at about
   1,234 hours instead of 1,268, inside the approved 1,200 to 1,300.
2. **The upper demon tower as the first dungeon, before the mill cellar?** Recommended: yes, for its prizes and for playing together, not to level faster (two runs a
   day take 4 hours more off). It has nothing new to draw and proves most of the engine. The cellar comes after it, with the first monster and sword of our own.
