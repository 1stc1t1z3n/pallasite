# Levels 70 to 78 (BAL-12)

Author: `game-designer`, 22 Dec 2026. State: **proposal, waiting for the owner**. The hours come from the hunting model of
[game-loop-and-balance.md](game-loop-and-balance.md) (section 2.2); the `balance-designer` was asked to confirm them and has not yet.

From 60 to 69 a player spends 40 hours. From 70 to 77, **183**: the best place is still the second spider cave, 8 to 17 levels
below, and the experience falls from 9.9 million an hour at 70 to 3.6 at 77. At 78 the first cave of exile opens and it goes back to 12.5.

| | What | Needs | From 70 to 77 |
|---|---|---|---:|
| today | | | 183 h |
| **A. Main: the upper tower** | the last three floors of the demon tower, for a party, as often as they like, with prizes twice a day | the dungeon engine, and one file | 113 h with half of the time there |
| **B. Cheaper: the red forest worth its level** | the experience of one existing map at 250 %, from level 70 up | one small setting, and one number | 105 h |
| both | | | 94 h |

**Recommendation: B now, A as the first dungeon.** B is one small setting, plus a way to reach the map, and closes the hole for whoever plays alone. A is what one
remembers afterwards. Neither has a new monster, map or drawing, and neither changes the levels outside 70 to 78.

## The target

About **10 million an hour, alone**. It is what continues the line: 12.9 at level 69, 12.5 at 78. The time per level then goes up
without a wall:

| Level | 69 | 70 | 71 | 72 | 73 | 74 | 75 | 76 | 77 | 78 |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| Hours today | 5.9 | 8.6 | 10.2 | 12.4 | 15.5 | 19.8 | 27.1 | 38.2 | 51.2 | 16.2 |
| Hours with B | 5.9 | 7.5 | 8.6 | 10.0 | 11.5 | 13.3 | 15.4 | 17.9 | 20.5 | 16.2 |

**Against the approved pace** (targets of section 2.3 there: 75 in 150 to 200 hours, 99 in 1,200 to 1,300):

| Dedicated player | To 75 | To 90 | To 99 |
|---|---:|---:|---:|
| Today | 165 h | 559 h | 1,299 h |
| B | 150 h | 481 h | 1,221 h |
| A, a quarter of the time in the tower | 158 h | 515 h | 1,254 h |
| A, half of the time | 152 h | 490 h | 1,229 h |
| B and A, half of the time | 146 h | 471 h | 1,210 h |
| A, always in the tower | 143 h | 462 h | 1,201 h |

All stay inside the target for 99; only the last two go a few hours under the one for 75. The casual player goes from 277 to 166 hours with B, and
from 2,203 to 2,092 to 99.

---

## B. The red forest worth its level

The map `metin2_map_trent02` has monsters of 74 to 82, a boss and metins. It is the right place, and gives 3.8 million an hour at 75: nobody goes
there for the experience.

**One rule:** on this map a kill gives **250 %** of the experience, to players of **level 70 or more**.

| Per hour, alone | 70 | 72 | 74 | 75 | 76 | 77 | 78 |
|---|---:|---:|---:|---:|---:|---:|---:|
| Best place today | 9.9 M | 8.6 M | 6.6 M | 5.4 M | 4.3 M | 3.6 M | 12.5 M |
| Red forest, 100 % | 4.5 M | 4.2 M | 3.9 M | 3.8 M | 3.6 M | 3.6 M | 3.5 M |
| **Red forest, 250 %** | 11.3 M | 10.5 M | 9.8 M | 9.5 M | 9.0 M | 8.9 M | 8.7 M |

- **From 70 up** because below it the forest would beat the places of 66 to 69, which are fine. From 78 on it is again the cave that pays.
- **Can one live there?** Its monsters hit somewhat less than the strong ones of the second spider cave (about 600 to 750 a blow against 800, estimated on the
  same armour), but some shoot, and there are several of them at a time. It is for who has equipment of 65 or more.
- **Prizes:** the ones of `drop-tables.md` (branch `docs/drop-tables-2`) as they are: three times the pieces and more than four times the yang of the spider cave.
  *To watch:* about 105 hours there leave some 29 million yang, where 183 hours today leave about 14. If it is too much, `GoldAmount` does not
  help, because it is for every map: the yang table of that document does.
- **Boss:** the one of the map, at its place and time. No daily limit: whoever comes first, with the split by damage that exists.
- **Old school:** it is hunting on a map of the original. The player only notices that it is worth going.

Why not other ways: more experience in the monster table changes the original and the same monsters elsewhere; new monsters with other
numbers need the client to know them; a rate for the levels 70 to 77 would leave everybody in the spider cave.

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
The monsters of the tower give little for their life: by themselves, less than the red forest at 250 %. So two numbers of the dungeon, not of
the monsters:

| | |
|---|---|
| experience of the monsters inside | 300 % |
| for finishing, each one | 1,000,000, before the rate (2,000,000 at ×2) |

| Party at 75 | One run | Each one receives | Per hour |
|---|---|---:|---:|
| 2 | about 35 min | 7.4 M | 13 M |
| **4** | about 25 min | **5.1 M** | **12 M** |
| 8 | about 18 min, held by the waves | 4.4 M | 15 M |

The minutes are an estimate from the same model, with walking and waiting added; they were not played. With four it is 1.2 times
the 10 million target of who hunts alone, inside the ceiling of 1.25 of [creating-content.md](creating-content.md). With eight it is above
that ceiling, but under what eight make hunting together. A party that can
stand the first cave of exile makes more there (17 M and up), so the tower does not become the only place to go.
Whoever does nothing in the party gets nothing: [party-taking-part.md](party-taking-part.md).

### Prizes
The Reaper drops nothing on the ground. Each member who took part and still has one of the two of the day gets **their own**, with chances
taken from the boss column of the drop tables, made smaller because each member draws:

| Prize | Chance per member |
|---|---:|
| a piece of equipment of 65 to 75, with the upgrade of a boss | 1 |
| material that no monster has | 1 |
| blessing scroll | 1/2 |
| spirit stone, +2 to +4 | 1/3 |
| first grade sash | 1/6 |
| special weapon of level 70 | 1/60 |
| yang | 60,000 |

Somebody who takes both prizes every day sees a special weapon about once a month, and two sashes a week. Everything can be traded. With the
prizes of the day taken, one still gets the experience and helps the others.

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

*To confirm:* that the floors are really apart in the terrain file; that the client accepts being moved inside that map; the life of the metins with a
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
  "rewards": { "reaper": { "perDay": 2, "experience": 1000000, "table": "boss-75" } }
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
another file. The third spider cave and the catacomb come next in the same way.

**With new monsters and equipment:** first the packs (CT-01 to CT-05): a monster or a piece that takes everything from an existing one and
changes some numbers, and the client's copy of them. With them the mill cellar can be made, and then whatever the owner wants to invent.
**With code:** only a trick the file has no word for.

---

## Order

```
now:    Game:Rates:Maps (S) -> red forest at 250 %            (needs a way to the map: CT-09)
then:   DG-01 -> DG-02 -> DG-03 -> DG-04
                       -> DG-05 (no doors) -> DG-06
                 QM-08 -> DG-07
        -> the file of the upper tower -> DG-09, DG-10 -> played by the owner
after:  the file of the lower tower; CT-01 to CT-05 -> the mill cellar
```

With both, the percent of the red forest may go down a little when the tower opens (225 %: 116 hours alone). The metrics decide it, not this page:
hours per level from 70 to 77, and where they are spent.

## For the balance-designer
1. The target of 10 million an hour, and the 250 %.
2. The 300 % and the 1,000,000 of the tower, with 2, 4 and 8 players, measured with skills and potions.
3. The yang of 105 hours in the red forest.
4. The prize table, twice a day.

How the hours were made: the model of `experience_model.py`, level table "Approved", with the experience of one map multiplied, or with a part of the time of each
level spent at 12 million an hour (7 for the casual player).

## Decisions for the owner

1. **The red forest at 250 % of experience from level 70, now?** Recommended: yes. It takes the wall away (183 to 105 hours) and leaves 99 at about 1,221 hours,
   inside the approved 1,200 to 1,300.
2. **The upper demon tower as the first dungeon, before the mill cellar?** Recommended: yes. It has nothing new to draw, is the one players remember, and proves the
   whole engine. The cellar comes after it, with the first monster and sword of our own.
