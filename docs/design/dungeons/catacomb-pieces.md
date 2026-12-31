# Dungeon pieces still missing for the Devil's Catacomb

State: **M1 to M12 and the clock's lines of section 3 are built**, and bots go down seven made-up floors with all of them in one run (DG-26, `DungeonSevenFloorsRunTests`); the realm's file and the load measurement are not. It adds to [dungeon-pieces.md](dungeon-pieces.md) (P1 to P16) and [instances.md](instances.md).
Each piece is a general one of the dungeon file. Numbers in the examples are invented; the real ones belong to the realm's own file.

**The classic version has seven floors**, the labyrinth included: one floor open to everybody, then six in a copy for each group. Public pages:
[English](https://en-wiki.metin2.gameforge.com/index.php/Devil%27s_Catacomb), [German](https://de-wiki.metin2.gameforge.com/index.php/The_Devil%27s_Catacomb),
[Portuguese](https://pt-wiki.metin2.gameforge.com/index.php/Catacumbas_do_Dem%C3%B3nio). The English and German pages describe the later six-floor version. Where no page says a thing, it is
marked "our choice".

## 1. What is there already

| The dungeon needs | What does it |
|---|---|
| Level 75 and the Demon Tower finished once | `entry.minLevel`; `entry.needsQuest` (P16) on a quest of the tower |
| A group of 2 or more from the second floor | `entry.minPlayers` |
| One hour from the second floor | `timeLimitSeconds`: the copy is made when the group leaves the first floor |
| The true stone among seven | `trueOne` (P1) |
| A boss hidden in one of the chambers drops a totem; the totem is dragged onto an obelisk | `keys`, `objects`, `until.used` (P2), with the change of M3 |
| All dead, then the boss; the last floor | two phases at the same `at`; `killed: all`, `killed: vnum` |
| The tortoise answers one member | the rest phase with `goOn` (P6), with M4 |
| The prize of the last boss, once, and the end of the run | the drop tables (the chest); a run is won once and closes 60 s later |
| Restart in town puts him outside; a lost connection; return scrolls refused inside | the ordinary rules of a copy |

## 2. The missing pieces

| # | Piece | New words | Size |
|---|---|---|---|
| M1 | Monsters that get up again as another kind | `rises` | S |
| M2 | Gates that close a way until broken | `closes` (and a list in `killed`) | M |
| M3 | A boss's key that cannot be lost | none | S |
| M4 | A thing asked of each member who goes up | `takes` inside `goOn` | S |
| M5 | A wait kept with the character, in minutes, from leaving | `waitMinutes` | S |
| M6 | One-way doors with a drawn layout | `doors`, `to` | M |
| M7 | Helpers round a boss, replaced, experience up to a limit | `around`, `experienceFor` inside `waves` | S |
| M8 | An open first floor on its own map, left through an object | `at`, `npc`, `item` inside `sharedFloor` | M |

### M1. Monsters that get up again

```jsonc
"rises": { "101": 201, "102": 202 }
```

A field of the dungeon. A monster of a left vnum that a player kills gets up in the same tick, on the same spot, as the right one, with full life: the life the dungeon grew for the party too. It holds for whatever the dungeon puts.

- **The risen one is part of the phase** from that tick, so `killed: all` is never true between the two, and `kills` counts the pair once, at the second death.
- The first death gives experience and no items; the second gives both (our choice). A wave's or a call's share of experience and its lack of loot stay with the one that gets up.
- **A quest counts both**, each under its own kind: the first death is a kill of the left vnum, the second of the right one.
- A risen one does not rise again: the start refuses a right vnum that is also a left one, or that has a resurrection number of its own.
- The start refuses a left vnum that a phase ends by, that is a boss aid or that a key falls from: all are counted by vnum.
- Nearly there: `thresholds` calls at a percent of life, not at death.
- The Portuguese page lists a "bad" form of the monsters of the upper floors; that it rises where the first fell is our choice.
- **Test:** two bots, `killed: all`; kill the first life: the other kind stands there, the phase goes on, no loot; kill it: loot, the phase ends. Both deaths in one tick with a blow that hits two.

### M2. Gates

```jsonc
"spawn": [{ "monster": 301, "x": 10, "y": 10, "closes": [{ "x": 8, "y": 10 }, { "x": 12, "y": 10 }] }],
"until": { "killed": [302, 303, 304] }
```

A gate is a monster that neither moves nor strikes (its own table says so). `closes` is a line on the ground: **while that monster lives, the server refuses a step that crosses it**, as it
refuses a step into blocked ground. The ground of the map is open there, so the server holds the gate itself and does not trust the client.

- A gate is a piece of line, not of the map: the walls of the map must close both of its ends, or it is walked round.
- Players only. Every way of moving asks: walking, a dash of a skill, a position sync, a door of M6. Who is put back at a gate is not counted as abusing the movement (our choice).
- A gate is one monster on its line; it does not get up again (no resurrection number, not in `rises`).
- `killed` also takes a list: the phase ends when every monster of those vnums that the phase put is dead. So a file names the seals that wake the tortoise, and the other gates are only in the way.
- The start refuses `closes` on a line with `backAfterSeconds`, or of a monster that moves.
- Nearly there: blocked ground of the map (fixed, cannot open).
- **Test:** a bot walks and dashes across the line and is put back; kills the gate; walks across. A list: two of three dead, the phase goes on.
- Reading of the public pages: the gates must be destroyed (English, German). Which of them the tortoise asks for, no page says: the file's choice.

### M3. A boss's key that cannot be lost

No new word. Today a key phase is refused when its monsters never come back, because the keys could run out; the one case that loads is the key used with a right click. **The same holds for a key
dragged onto an object** when `everyKills` is `[1, 1]` and the phase ends by that one key, on the only object of that NPC: it never goes from the ground while the phase runs. A leaver's key falls and lies there.

- **Test:** the boss dies, the key falls, ten minutes pass, it is still there; a holder leaves and another picks it up and ends the phase.

### M4. A thing asked of each member who goes up

```jsonc
{ "at": { }, "restSeconds": 600, "goOn": { "npc": 101, "x": 10, "y": 10, "takes": { "item": 1, "count": 1 } } }
```

`takes` has the shape of `entry.takes` (P13), always from each. When the group goes up, by the click or by the clock of the rest, the server checks and takes it from each member in that tick, in one
write for all. **Who has none leaves** by the exit, with a line; who has it goes up. If nobody has it, the copy closes.

- Before the one who chooses says yes, the question says how many members present have not got the thing and would leave; if the number grows while he answers, he is asked again.
- When the clock of the rest ends, the thing is taken without a question. The line that announces the rest says so.

- The Shrunken Head: the Portuguese page says it is handed in, the English one that all must carry it. We take it (our reading).
- A member who is away at that moment (also one still on the way in) loses his place (our choice), and a line tells him when he is next in the game, within an hour.
- A write that is refused, or whose outcome is unknown, closes the copy, as at the entry (P13).
- Nearly there: `goOn.minLevel` asks a level of one; `entry.takes` takes a thing at the door.
- **Test:** three bots, one without: two go up with one thing less, one is outside; a relog gives nothing back; two clicks in one tick take once.

### M5. A wait counted from leaving

```jsonc
"entry": { "waitMinutes": 30 }
```

1 to 1440; not with `everyHours`, and so not with `everyHoursFor` either: each who goes up waits. Saved with the character, as `everyHours` is. It counts **from the moment he leaves the copy, by any road**: the end, the clock, the exit, a restart in town, staff,
a lost connection once his place ends (our choice; the pages give 30 minutes and do not agree on the start). It is also written when he goes up, so a stopped server cannot give the entry back: then it
counts from there. A character who is not in the game when his place ends has it written when he is next in it (if the server stops before that, it counts from going up). Coming back to the copy asks nothing.

- Nearly there: `everyHours` (hours, from going up).
- **Test:** leave by each road, ask at the guard 1 minute before and after with a test clock; stop the server inside; a relog inside the absent time comes back.

### M6. One-way doors

```jsonc
"doors": [ { "x": 10, "y": 10, "to": [{ "x": 50, "y": 10 }, { "x": 90, "y": 10 }] },
           { "x": 52, "y": 10, "to": [{ "x": 90, "y": 12 }, { "x": 10, "y": 12 }] } ]
```

A field of a phase. A living member who steps on a door (3 m, our choice) is moved, alone, to its other end in the same copy, with no loading. **All doors of a phase have the same number of ends,
the layouts; one layout is drawn when the phase begins**, for the whole run, and logged when it ends. A door with one end in every layout is a fixed door.
A phase has at most 40 doors (our choice).

- After arriving, no door takes him until he has stepped off every door.
- The dead and monsters are not moved. Nothing tells a client where a door leads.
- The way out is a door like the others; behind it stands the `goOn` object (the runed stake, Portuguese page), and any member who reaches it takes everybody on.
- The start refuses ends on blocked ground, doors with differing numbers of ends, fewer than 1 or more than 8 layouts. It cannot prove that every layout has a way out: the writer of the file checks it.
- Public pages show from 4 to 6 layouts in different years.
- Nearly there: the map's portals (fixed, not of a copy); a phase with another `at` (moves everybody).
- **Test:** one seed for each layout: a bot walks the doors and arrives; the second bot does not move with him; a dead bot stays.

### M7. Helpers round a boss

```jsonc
"spawn": [{ "monster": 401, "x": 10, "y": 10 }],
"waves": { "spawn": [{ "monster": 402 }], "everySeconds": 5, "maxAlive": 3, "around": 401, "experienceFor": 9 },
"until": { "killed": 401 }
```

`waves` also on a phase that ends by `killed: vnum`. With `around`, they begin when that monster is first hurt, appear next to where it stands, and stop when it dies. The first `experienceFor` helpers
give the waves' share of experience; later ones give none, so a boss is no endless farm (our choice). Without the word nothing is limited. No items, as waves.

- `around` is the monster the phase ends by; the helpers' own `x` and `y` are not read; the start refuses `drops` with it. The first helpers come at the first blow, the next every `everySeconds`.
- With `around`, `maxAlive` counts only the living monsters of these waves (one that got up again too), so the helpers come into a full room; the limit of monsters of the copy still holds. Other waves count every monster of the copy that lives.

- That a boss keeps a few helpers by him and calls new ones is our choice; the pages show Azrael and Charon with their company.
- Nearly there: `thresholds` (a group once at each step, no refill).
- **Test:** kill helpers and count: never more than 3; the tenth gives nothing; the boss dies and no more come.

### M8. An open first floor, left through an object

```jsonc
"sharedFloor": { "at": { "x": 10, "y": 10 }, "npc": 501, "x": 40, "y": 40, "item": 601 }
```

`sharedFloor` today (P12) is the guard's own map with a stone. With `at`, **the floor is the dungeon's `map`, open to everybody, and the guard of another map takes one player there**, asking level, quest
and wait of him alone. In place of the stone stands `npc`; **a member drags `item` onto it** and the party goes up into a copy of its own, by the rules of P12 (`goes: "party"`) with the dragger as the breaker,
with one difference: **the living party members may be anywhere on the floor** (the English page: all members are taken). Nobody outside the party goes, and no member is asked a question of his own, as at the tower: the choice of who drags is theirs. One item goes, from the dragger, only when the copy is made. The dragger passes his own checks, the wait among them, or nobody goes up: he reads why, nothing is taken and no wait begins. The item is the one dragged, free in the bag (not worn, not held, not in a trade). The members go up without being asked, but not one who is dead, trading, in a shop or hit by a player lately.

- **Roads to the open floor:** its guard, and logging in where one logged out. Portals, teleporters, return scrolls, party calls and any other move from outside onto the map are refused, as for a map that is only copied. Who logs in there without the level or the quest any more is put at the exit.
- Fighting on the open floor follows the map's own rules, as on every open map.

- The item is an ordinary one that the floor's monsters drop (their drop table).
- `entry.map` is the guard's map, not the floor. `takes`, `everyHours` and `shutSeconds` stay refused.
- Without a group of `entry.minPlayers`, or with a run of the group already open: told why, the item stays.
- `entry.needsQuest` and `waitMinutes` load with this form (today they are refused beside `sharedFloor`).
- **Test:** the guard takes a bot to the floor and refuses one without the quest; a portal or a teleport onto the floor is refused; a login there keeps who meets the entry and puts the other at the exit; a worn item is not taken; a party of two spread over the floor goes up with one item gone; a stranger stays; a second drag while the run is open.

### M9. A rest with monsters, and with no clock

```jsonc
"goOn": { "npc": 501, "x": 10, "y": 10, "noClock": true }, "spawn": [ { "monster": 401, "x": 20, "y": 20 } ]
```

A phase with `goOn` may have lines of `spawn`: ordinary monsters, put once (no `backAfterSeconds`), no end of the phase; those left when the party goes on are removed. With `noClock` the rest has no `restSeconds` and the party goes on only by the NPC: the time of the copy is the only limit (our choice). A rest is not closed for idleness, so keep `timeLimitSeconds` modest. When everybody with a place is in the copy and below `goOn.minLevel`, the copy closes, as at the end of a rest with a clock; a `minLevel` above `entry.maxLevel` stops the start.

### M10. Monsters round the true one

`trueOne` may have lines of `spawn` beside it: ordinary monsters, put once, not of its monster nor a group that holds it; they are no end of the phase and go with it. `waves` stay refused.

### M11. A drawn place

```jsonc
{ "monster": 401, "places": [ { "x": 10, "y": 10 }, { "x": 90, "y": 10 } ] }
```

A line of `spawn` with `places` (2 to 12) stands at one of them, drawn by the server when the phase begins, for each copy. Its `x` and `y` are not read. Not with `closes` nor `backAfterSeconds`. The start checks every place; a character entering the floor does not look toward such a line.

- **Test (M9 to M12):** a room with no clock waits past the longest rest and goes on by the NPC; the true one ends the phase with another monster standing; a drawn line stands on one of its places; helpers come into a room fuller than `maxAlive` and stop at it.

## 3. Small behaviour, no word

The clock of the copy says when 10, 5 and 1 minutes are left, as the clock of a phase does (our choice).

## 4. Not here

| Left out | Why |
|---|---|
| A fallen boss or helper that stands up again, special blows of the bosses | a power of the monster, not of the dungeon |
| The quest that marks the tower as finished; drops of the thing, of the chest | content: the quest script and the drop tables |
| Monsters that come back on a floor | `backAfterSeconds` (P3) has it |

## 5. Tests and order

Every piece is tested headless on the test map with invented numbers and fixed seeds, and adds its fields to `--check-dungeons` and `instances.md`. PRs marked * also go to the `security-engineer`.

| Order | PR | Pieces | Size |
|---|---|---|---|
| 1 | Monsters that rise; the boss's key; the clock's lines | M1, M3, section 3 | S |
| 2 | Gates * | M2 | M |
| 2 | The thing asked of each, and the wait * | M4, M5 | M |
| 3 | Doors * | M6 | M |
| 3 | Helpers round a boss | M7 | S |
| 4 | The open floor and its object * | M8, needs M5 | M |
| 5 | The realm's file (not written) and one climb of all seven floors with bots (done on a made-up file, DG-26) | all | S |

PRs of one order can go side by side.

**Monsters on a floor.** A copy holds 60 dungeon monsters by default and 1500 at most: a floor filled as the classic one raises its own `monstersAtOnce`. Measured: one copy, eight players, 1,300 monsters, p99 of the tick 1.4 ms (table in [dungeon-pieces.md](dungeon-pieces.md), P3).
