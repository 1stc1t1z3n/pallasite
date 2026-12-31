# Dungeon pieces for a tower of many floors

Author: `game-designer`, 27 Dec 2026. State: **first the classic tower, then the rest.** P1 to P3, P6 and P10 to P22 are built (DG-15 to DG-20, DG-22, DG-23 and DG-25 of the [backlog](../../project/BACKLOG.md)); P4, P5 and P7 to P9 wait for a realm that asks.
It adds to [instances.md](instances.md), which stays the page of the engine. Numbers in the examples are invented; the numbers of a real dungeon belong to the realm's own file.

**For the player:** the classic climb. Strangers and friends meet at the first stone and go up together, look for the true stone among false ones, drag key stones from the
bag onto the seals, try their luck at the smith, and one strong enough takes all of them to the top. A lost connection does not stop anybody.

## 1. What exists and is reused

| The tower needs | What does it today |
|---|---|
| A tower of its own for each party, entry by the guard, a yes from each member | copies, the guard, the question to the party |
| Going up together, with no new loading | a phase whose `at` is another place |
| Two tasks on one floor (all dead, then the boss) | two phases with the same `at` |
| Break the stone; kill all; kill the boss | `until: killed` with a vnum or `all` |
| A boss that calls helpers | `thresholds` |
| A boss whose life grows with the party | `lifePerMemberPercent` |
| Monsters that keep coming | `waves` |
| Deaths, the longest life of a copy, what is said at each floor | `deaths`, `timeLimitSeconds`, `say` |
| Nothing on the ground from a stone or a boss | `noDrops` |
| A prize for each one who took part, once a day, kept while the bag is full | `prize`, the share of work and the acts |
| A chest as a prize | [item-boxes.md](../items/item-boxes.md): the prize is the chest, and the chest opens from the bag |
| Picking a thing up, clicking a figure | the pick up and click packets, already read by the server |

A classic tower also needs **no prize of the file**: its bosses drop their chests by the drop tables, to who did the most damage, and a list of the tables can ask a level of him.

## 2. The pieces that are missing

**Built now, for the classic tower:**

| # | Piece | Size |
|---|---|---|
| P1 | The true one among false ones | S |
| P11 | A phase with a clock: the run is lost at its end | S, with P1 |
| P2 | Key items and seals | M |
| P3 | Monsters that come back, line by line, and a higher limit at once | S, with P2 |
| P6 | A floor where the players say when to go on, and a level is asked of one of them | S |
| P10 | A smith inside, one try for each | M |
| P12 | A first floor shared by everybody | M |

**Later, only if a realm asks, because each one changes how a classic tower plays or is not needed for it:**

| # | Piece | Size |
|---|---|---|
| P4 | Parts: a prize in the middle, a level asked of each, deaths for each part | M |
| P5 | Several prizes that wait | M |
| P7 | The goal on the screen (until then, lines of text say it) | S on the server, and the client's panel |
| P8 | The time to come back, for each dungeon (without it `Game:Dungeons:AbsentSeconds`) | S |
| P9 | Beginning at a later part | S |

### P1. The true one among false ones

```jsonc
"trueOne": { "monster": 101, "places": [{ "x": 10, "y": 10 }, { "x": 20, "y": 10 }, { "x": 30, "y": 10 }],
             "sayFalse": { "pt": "Era falsa.", "en": "It was a false one." } },
"until": { "killed": "true" }
```

- One is put at each place, all of the same vnum and life. **Then** the server draws the true one among those that were put: a place with no free ground cannot hold it, and the order of the making says nothing.
- A false one that falls says `sayFalse`. When the true one falls the phase ends and the others go away. With seven, it is one to seven stones, by luck.

| Rule | Why |
|---|---|
| Nothing that leaves the server tells them apart | the answer must not be readable |
| The draw is written to the log when the phase **ends**, never before | staff and players are told the same |
| All fall in the same tick: the true one was among them, so the phase is won, and `sayFalse` is not said | |

`"falseGoesAtPercent"` (1 to 99, off when absent): a false one that has lost that much of its life goes away with the `sayFalse` line. False ones then leave no loot, give no experience and count as no kill, also when one blow kills them. The true one gives no sign.

`Why()` refuses: fewer than 2 or more than 12 places, `waves` beside it (lines of `spawn` may stand beside it: [catacomb-pieces.md](catacomb-pieces.md), M10), `killed: "true"` without `trueOne`, and `trueOne` with a different end. It lifts "it puts nothing" for it. The start refuses a place with no free ground.

**Later, a small field:** a false one that takes another with it (of 7, then 3 on average and 4 at most). It changes the luck of the floor, so it is not classic.

### P11. A phase with a clock

`"limitSeconds": 900` on a phase, 30 to 3600; without it there is none. The end of the phase is asked first, so a win in the last tick is a win.

At the limit **the run is lost**: one line says so, the copy closes and everybody goes out, by the road of any copy that closes. Origin: our choice, for the classic feel (no public source says what happens).

The time is said to everybody when the phase begins, and when 10, 5 and 1 minutes are left (those that fit in the limit).

### P2. Key items and seals

A **key** is an item that falls inside, goes to the bag, and is **dragged from the bag onto an object** (a seal). An **object** is an NPC of the copy that takes keys.

```jsonc
"objects": [{ "npc": 101, "x": 10, "y": 10 }, { "npc": 101, "x": 30, "y": 10 }],
"keys": [{ "item": 1, "from": [102, 103], "everyKills": [15, 25] },
         { "item": 2, "from": [102], "everyKills": [8, 12], "false": true }],
"mostInBag": 5,
"until": { "used": { "item": 1, "on": 101 } }
```

**The keys came back to the bag. How, without the old dangers.** The first plan made real items: rows in the database, taken back at every login. The second made them a state of
the copy, with a click instead of the drag. This is both: **the key is a real cell of the bag in memory, and never a row.**

- **The player has a set of the keys in his bag, compared by reference**, as the bag's own marks of what is being written are. A field on the item alone could be lost by a copy or a serialization, and the key would become an ordinary item.
- `ItemInstance` also gets a mark that lives only in memory, as `SplitFrom` does. It is the second line, for who sees the item and not the player: the writers and plugins.
- **`IsHeld` reads the set and answers yes for a key**, also for one whose copy has ended. That is the one question that every way out of a cell asks already: move, drop, destroy, use, sell, trade, shop, storage, sash, upgrade, stack, quest, death. So all of them refuse it with no new code, and the test that tries each way covers it.
- **Whatever counts the bag by item number without asking `IsHeld` must not count a key**: the counters of what a quest wants carried, a delivery, a plugin. The start refuses such a number (below), and the bag's list shows the mark to plugins ([API-BREAKS.md](../../project/API-BREAKS.md)).
- **Three roads let it through, each asked before `IsHeld`, each whole in one step of the tick with no await:** give (`ItemGive`, on an object), use (`ItemUse`), drop (`ItemDrop`). They go to the copy and never on to the road of real items. Its pick up goes the same way.

| The danger | What stops it |
|---|---|
| A change of the bag outside the tick | the cell is taken by `TryPlaceFirstFree` and freed by `RemoveItem`, both in memory in the tick. The roads that write take their cell before they wait, so two items never get one cell |
| A key outside the copy | **the keys leave the bag in the same step of the tick that begins the way out** (`DespawnPlayerAsync`, a warp, the restart in town, staff), before any save is queued. **The sweep**, once a tick, walks one list of who holds a key now: with nobody on it, it is one test and costs players without a key nothing. It takes every key whose holder is not inside, or whose copy has ended or is gone, out of the bag. The list is the world's and not the copy's, so it needs no living copy, and for a holder who is dead, in another form, or whose connection is being replaced. At a login the bag is read from the rows, where no key ever was: **no sweep, also after a stop of the server** |
| A second source | nothing else can make one: a shop, a box or a command makes an item without the mark, and an object refuses that. The start also refuses a key item that a drop table, shop, box, quest or prize gives, or that anything asks for (below) |
| A row by mistake | **whatever writes items skips a key, and never throws**: the saves of the repository, `SetAsync`, and the queue of the write unit (`QueueItem`, `QueueItemDelete`, the grant, the move of a cell). Inside a unit the key is **left out and the rest is written**, with at most a line of debug log. A throw would break the whole save and end the session of who carries a key. An operation that means to move a key was refused before, by `IsHeld` |

**The rules:**

- **It falls** from the monsters of `from`, on the ground, for anybody. How many of them it takes is drawn between the two numbers of `everyKills`, again after each key: luck, with a longest wait. **Two equal numbers are a plain count with no luck**: `[5, 5]` is a key at every fifth. The copy counts, all the monsters of `from` together, whoever kills them; the count starts with the phase. Keys go on falling while the phase runs, so **no lost key can block the floor** and nothing has to be brought back.
- **It lies there 5 minutes**, as any item. At most 20 lie on one copy; more wait for room.
- **Picking up** needs a free cell. Each takes one cell and never stacks. With a full bag the usual line is said and it stays for another member. **At most `mostInBag` of one key in one bag** (1 to 45, 5 by default; our choice): one more stays on the ground.
- **Giving it to a friend:** drop it on the ground. The trade window refuses it.
- **Dragged onto an open object**, within the reach of `ItemGive`: the key goes, the object closes and goes away, and all read "2 of 5". Any object, any order. An object that wants another key says so and nothing is lost.
- **A false key** (`"false": true`) on the object is lost, with a line. It has another item, so another name.
- **Used with a right click:** `"until": { "used": { "item": 3 } }` with no `on` ends the phase. `"opensInto": 3, "everyOpened": [1, 3]` on a key turns it into item 3 in the same cell, at the first to third one opened (drawn); the others are empty and go. That is a chest with a map in it.
- **Who leaves, loses the connection, is taken away by staff or restarts in town:** his keys fall on the ground where he stood, before his save. If the copy is closing they only end.
- With the phase, its clock, or the copy (closed, won, or left by the last member) all keys end, on the ground and in the bags.
- **A member who keeps keys and never uses them does not stop the floor**, with a clock or without one: what is in a bag does not count for the 20 on the ground, more go on falling, and he can hold no more than `mostInBag`. So a key does not fall from a bag after a while: nothing would be gained. Where there is a P11 clock, it ends his too.
- Objects cannot be hurt and are no monster of the phase.

**What the player sees, with packets that exist:** `GroundItemAdd`, `ItemPickup`, `SetItem` in the bag, `ItemGive` for the drag, `RemoveCharacter` for the seal, a line of chat. The flags on the wire are the table's own, so that a client does not stop the drag by itself; the server refuses the rest.

A later road for items (mail, a storage of the guild) asks `IsHeld` where it starts, as the others do.

**One thing that is not as with other items:** a key cannot be moved to another cell, and the sort of the bag waits while one is in it.

At each road the server asks again: the key is of **this** copy and the copy is alive, he is alive, inside it, in the phase that runs, within reach, the object open, and the key **this very one** at that cell. Two members on one key or one object in one tick: the first gets it, the second changes nothing.

Closing an object counts as one cast on a member for [taking part](../social/party-taking-part.md), where a prize asks for it.

`Why()` and the start refuse: an item that does not exist or is larger than one cell; an item that **anything asks for or uses up** by its number (a quest, a recipe, a scroll or material of the upgrades, the horse's and the Biologist's lists, the return scroll); a `from` that the phase never puts; `used` with no object of that NPC; `used` with a false key; `everyKills` outside 1 to 500; `everyOpened` outside 1 to 20; `mostInBag` outside 1 to 45; and **a phase with a key of which no `from` comes back** (P3 or `waves`), for its keys could run out. One case cannot run out and loads: the key the phase ends by, used with a right click (`until.used` without `on`), with `everyKills` `[1, 1]`; the thing a phase ends by that way never goes from the ground.

### P3. Monsters that come back

```jsonc
"spawn": [{ "group": 201, "x": 10, "y": 10, "backAfterSeconds": 180 }, { "monster": 105, "x": 20, "y": 10, "backAfterSeconds": 10 }]
```

Our choice for a floor that never empties: **each line of `spawn` comes back by itself**, `backAfterSeconds` (1 to 3600) after the last monster it put has fallen, at its own place and with its own time.
Without the field a line is put once, as today. `waves` stay as they are, for the dungeons that have them.

- What comes back is an ordinary monster: its drops, its experience, and quests count it. A phase with such a line has a clock of its own (P11): the start refuses it without `limitSeconds`. The shared first floor is no phase and has its own clock (P12).
- Never more alive than the phase put at the start, and never over the limit at once: a line that does not fit waits (a boss's calls take room too).
- Nothing comes back on top of a player: with somebody within 5 paces of its point the line waits 5 seconds, at most 3 times, and then it is put anyway.
- Such a phase ends by `used`, by `killed` with the vnum of a line that does not come back, or by `kills`. `Why()` refuses it with `killed: all`.
- **For the build:** one deadline for each line, looked at in the run's own once-a-second update; nothing goes on the event queue, for a line or for a monster.
- A monster knows its line by an index, and its death lowers that line's count of the living, with no lookup.
- A place with no free ground at that moment moves the line's deadline 5 seconds later.

**The limit of 60 monsters at once** (`MaxMonstersAtOnce`, groups counted) is too low for a floor of 40 to 50 groups. It becomes an option of the server, `Game:Dungeons:MaxMonstersAtOnce`, 60 by default
and 1500 at most (measured: one copy, eight players, 1,300 monsters, p99 of the tick 1.4 ms; table below). A realm passes test 28 with its own number before it raises it. The copies of the server hold together at most `Game:Dungeons:MaxMonstersOfCopies` monsters (6000 by default, our choice, no public source): a running copy counts with the monsters that live in it, never less than half of its own number at once (whole until its first floor begins; nothing once won or closing), and a new one counts whole; one that would pass the limit is refused at the entry, before anything is taken (the guard, the stone, the object of an open floor, a party or alone, staff too). Who has a place on a running copy is never refused. A file whose own number passes the limit stops the start. Past four fifths of it, or at a refusal, a line goes to the log and a notice to the staff online, at most once in ten minutes (looked at when a copy is asked for).

The limit is soft: copies that fill a floor at the same time can hold more than it together. The margin is what was measured: 6,500 monsters all chasing, p99 of the tick 5.7 ms.

What was measured (one machine of 10 cores, loopback bots that do not move or strike and cannot die, every monster chasing, one point; one run each):

| copies x monsters | tick p50 / p99 / max, ms | time in ticks | longest tick as eight arrive, ms | one player: at the arrival, then per second |
|---|---|---|---|---|
| 1 x 300 | 0.08 / 0.31 / 34 | 1.0 % | 22 to 33 | 18 KiB, then 4 KiB |
| 1 x 1300 | 0.12 / 1.4 / 32 | 1.7 % | 35 to 51 | 60 KiB, then 18 KiB |
| 1 x 1500 | 0.14 / 1.1 / 34 | 1.9 % | 72 to 80 | 68 KiB, then 21 KiB |
| 5 x 1300 | 1.1 / 5.7 / 59 (13.5 p99 with the machine full) | 13 % | 23 (110 with the machine full) | 60 KiB, then 18 KiB |

A first measurement gave about 15 % too much for what is per second or a share of the time (its window was longer than counted): 1,300 monsters are about 650 hits a second on the players, not 758; its tick times stand.

### P4. Parts (later)

A long dungeon is cut in parts. **A part ends at a phase with a `prize`**; the last one is the `prize` of the file.

```jsonc
{ "at": { }, "until": { "killed": 104 },
  "prize": { "perDay": 1, "countsAs": "tower_low", "items": [{ "item": 5 }] } },
{ "at": { }, "partMinLevel": 60, "deaths": 3 }
```

- **The prize** of a part is counted when its last phase ends, with the rules of today, for the phases **of that part** only. Whoever leaves later has it already.
- **`partMinLevel`** (another name than the entry's `minLevel`, which is asked at the door) is asked of each member when the part begins, by his level at that moment. Who has it goes up. Who does not is thanked, keeps his prize and is taken to the exit. If nobody has it, the run ends there as a win.
- **The question to the party says it before anybody enters:** who would stop, and where.
- **`deaths`** begins again with the part. Who had none left in the part before gets no prize of it, as today, and does not go up.
- **`experienceMostPercent`** of a prize: the experience of a win is never more than this share of what the character's level asks. One dungeon for a wide range of levels needs it, or the lowest gains whole levels.
  **With `experienceOverLimitPercent`:** the ceiling comes first, then the share of a win after the day's prizes: `min(experience, ceiling) x share`. The other way round, a low level under the ceiling would get as much from the second win as from the first.
  Example: experience 600,000, a level that asks 1,000,000, ceiling 10 %, share 25 %: the first win gives 100,000 and the next ones 25,000. Without the field there is no ceiling, as today. The level is the one at the count of the win.

The start refuses `partMinLevel` or `deaths` on a phase that does not begin a part (somebody would be sent away with nothing), and two prizes of one file that count under the same name.

### P5. Several prizes that wait (later)

Today one prize can wait for room in the bag, and the state of the internal quest names it. With two in one run, a full bag at the middle would put the second win at risk: it is asked again only while the character is connected.

- Each prize that waits has its own flag, with its seed. At most one for each `countsAs`; a second win of the same name is refused as today.
- Giving goes through them one by one, each in its own write unit, the oldest first. The guard and the end of a run both try.
- A character saved in the old form is read and moved to the new one by the first change.
- The count of flags at the start (`MaxFlagsPerQuest`) knows the new number for each prize.

### P6. A floor where the players say when to go on

```jsonc
{ "at": { }, "restSeconds": 600, "goOn": { "npc": 101, "x": 10, "y": 10, "minLevel": 60 } }
```

**It extends the `restSeconds` that exists**, the pause after a phase (0 to 600). A phase with `goOn` is a **rest phase**: no `waves` or `until`, only its NPC and its pause (monsters in it, and a rest with no pause: [catacomb-pieces.md](catacomb-pieces.md), M9).
`Why()` lifts its two refusals ("it puts nothing", "until is missing") for this phase alone. It refuses a rest phase with monsters, with an end, with `restSeconds` 0, or as the last of the file.

- **Any member of `goOn.minLevel` or more** clicks the NPC, says yes, and **everybody** in the copy goes up, whatever their level. Without the field any member may.
- One below it who clicks reads which level is needed. Nothing happens to him.
- At `restSeconds`: with a member of that level inside, all go up by themselves. With none, the copy closes. That is said when the phase begins, so nobody waits for nothing.
- A rest is no phase for the share of phases a prize asks for, and the close of a copy where nobody acts does not run in it. The clock of the run goes on.
- With it, a field of the dungeon, `riseOnTheSpot` (off by default): the fallen stand up where they fell, not at the start of the floor.

### P7. The goal on the screen (later)

Our client's `Notice` frame says the dungeon and the floor (kind 4). The goal is **one more kind of the same frame**, the next that is free: no new packet, header or ask. It carries numbers and ids; the texts are the client's.

| Field | Meaning |
|---|---|
| kind of goal | break, kill all, kill the boss, find the true one, use the keys, rest |
| vnum | the monster, item or object |
| done, needed | for example keys used, 2 of 5; 0 needed: no count is shown |
| seconds left of the copy | sent when the goal changes and on coming in; the client counts down |
| restarts left | of this player |

- Sent when something in it changed, at most once a tick, to who is in the copy, and whole to who comes back.
- **It never says what the server keeps secret:** neither the true one, nor how many kills are missing for a key.
- A client that does not know the kind gets nothing new and reads the lines of `say`, as today.
- A byte-for-byte test, as for the other kinds of the notice.

### P8. The time to come back

`"absentSeconds"` in the file, 30 to 1800; without it the server's `Game:Dungeons:AbsentSeconds`. A copy stays open while somebody has a place, so a player alone has it too.

- The clock of the copy, the waves and the bosses do not wait for anybody.
- He comes back at the start of the floor where the party is now, with the life he was saved with. A connection lost is no way to heal.
- Who died before he left is counted as today.
- If the win falls while he is away, his prize waits as long as his place would have, and never less than `PrizeWaitSeconds`.

### P9. Beginning at a later part (later)

`"laterStart": true` on the first phase of a part. The guard then offers it to a party in which **every** member already had the prize of the part before **today**, and names who had not.
It needs no new saved data: the day's count of that prize is the proof. It gives nothing by itself, and the prizes count as always. So a run that was cut by the clock, by a stop of the server or by dinner goes on the same day.

### P10. A smith inside

```jsonc
"restSeconds": 600, "goOn": { "x": 10, "y": 10, "minLevel": 60 },
"smiths": { "drawnFrom": [{ "npc": 102, "takes": "weapon" }, { "npc": 103, "takes": "armor" }, { "npc": 104, "takes": "jewel" }], "triesEach": 1, "chancePlus": 10 }
```

One of the list is drawn when the phase begins, and stands at `goOn`'s place, so `goOn` has no `npc` of its own. **Dragging** a piece onto him opens the upgrade of [item-upgrading.md](../items/item-upgrading.md); a **click** is P6. The same window, checks, yang, materials, risk and single write unit; the realm may leave out the yang (`"yang": false`) or the materials (`"materials": false`). `chancePlus` is in points on top of the table (0: as in town), never above 100.

| Rule | Why |
|---|---|
| One try for each member, in each run | |
| The try is spent when the upgrade is confirmed, before anything waits, and comes back only if the write was refused | asking, reading the window or having too little yang costs nothing; confirming twice does nothing |
| It lives on the place, not on the connection | a relog gives no second try |
| `takes`: `weapon`; `armor` is body armour, helmet and shield; `jewel` is every other piece that is worn. A piece of another kind, or one that the smith of the town refuses: he says so, no try spent | |
| He is never locked to one player: each has his own offer, and closing the window leaves nothing behind | several may stand at him at once |
| Only on a rest phase; off unless the file has it | it takes materials out of the economy's sinks: the realm decides |

### P12. A first floor shared by everybody

```jsonc
"sharedFloor": { "stone": 105, "x": 10, "y": 10, "everySeconds": 1000, "retrySeconds": 60, "afterSeconds": 6, "goes": "floor", "most": 32 }
```

The first floor is the guard's map itself (`entry.map`, or `map`), an ordinary open map with its own rules; `x` and `y` are of that map. The stone is the dungeon's own, not a spawn line.

- **The stone comes** at the start and then every `everySeconds` from that start, as the classic respawn. One stands at most.
- **6 seconds after it falls** (`afterSeconds`, our choice: time to pick things up), the group of the **last blow** goes up into a copy of its own; the party is told so at once, with no question. Everybody else stays and waits for the next one; two groups on one stone are one winner, once. A stone that no player's blow broke takes nobody up.
- **The group** is the party of the breaker at the going up (who joins in those seconds goes too): those who could enter at the guard now, of the level, alive, within 30 m of the breaker, no window open, no duel or war enemy, and no hit from or on another player in the last `Game:Portals:FightSeconds` (monsters and the stone hold nobody). Who is not stays and the breaker reads why. A breaker outside the level range still opens the way for his party and stays. Alone, he goes alone. No leader needed.
- **`goes`** says who goes up. `party` (the default) is the rule above. `floor`, with `most` (1 to 32), takes **everybody on the guard's map**, in a party or not (the [English wiki](https://en-wiki.metin2.gameforge.com/index.php/Demon_Tower) says so of the classic tower): each one is asked the same things for himself (level, free, no duel or war enemy in sight, no fresh fight with a player, the limit of live copies of his account and address), nobody has to be near anybody, and who fails stays below and reads why while the others go. More than `most`: the breaker, then his party, then the nearest to the stone; the rest read that the tower is full (32: our choice). Staff who is hidden only watches and is not taken. The breaker need not be among them. `entry.minPlayers` still holds; `entry.maxPlayers` does not.
- **The dead of the whole floor go up too** (`"goes": "floor"` only; no public source). They stand up inside with the life of a restart, our choice because death does not travel with a warp; the death is paid as at a restart on the spot, once, before the warp.
- **Strangers in one run** (our choice): the run has no rule of its own for players against players. What holds on the floor below holds inside: another kingdom, a war enemy, the modes of one kingdom and duels. Parties stay as they were. Keys belong to whoever holds them; the rest phase lets anybody of its level say "go on"; a lost connection keeps the place as for anybody; a prize for the most damage goes by each player's damage as outside.
- **No free copy:** the group is told and the stone is back after `retrySeconds`; the clock keeps its own turns. **Anything else** that keeps them down (fewer than `minPlayers`, nobody ready, the breaker gone, the limit of live copies): the stone keeps its time. A turn that falls while a group waits to go up is served right after.
- **The guard** lets nobody in: he says that the stone stands, or how many minutes are missing.
- The limits of live copies of an account and of an address hold here as at the guard; `Game:Dungeons:EntryEverySeconds` is not asked here (the clock of the stone is the pause), and the copy made here counts for that pause at any guard. The way out is the ordinary one of a copy.
- Nothing is saved: after a restart a stone stands at once.

Without the field the guard makes the copy at once, as today.

## 2b. For two short group bosses (27 Dec 2026)

Two classic bosses ([Dragon's Temple](https://en-wiki.metin2.gameforge.com/index.php/Dragon%27s_Temple), [Spider Queen's Nest](https://en-wiki.metin2.gameforge.com/index.php/Spider_Queen%27s_Nest)) need little that the tower did not.

**There already:** at least N players (`entry.minPlayers`); an hour or 20 minutes (`timeLimitSeconds`); stones that come back from time to time (`backAfterSeconds` on their spawn line, with `limitSeconds`; `noDrops` if they should leave nothing); a thing that calls a second boss, only in that copy and once (a phase whose `keys` fall from the first boss and that ends by `until.used` without `on`; the next phase spawns the second boss: the key is a cell in memory, ends with its phase and never leaves the copy; the first boss does not come back, see the end of P2).

**Missing:** P13, P14, P15.

### P13. A thing taken at the entry

`"entry": { ..., "takes": { "item": 1, "count": 5, "from": "each" } }`, `from` is `each` (every member) or `leader` (the leader alone), `count` 1 to 200.
- Asked with the other rules of the entry, so also again after the party's yes. The first who has not got it is named and nobody goes.
- Taken only when the party goes up, in the same tick and in one write: all or nothing with the entry. A member whose travel does not begin pays nothing; nobody goes when the leader who pays cannot go (`leader`): nothing is taken and the copy closes. The copy closes too when the write of what was taken is refused, or when it is not known whether it was written.
- If the database refuses that write, the sessions in it end, the things are still theirs and the copy closes: nobody comes back to the run with them. Only free stacks of the bag count (not worn, not in a trade, a shop or the sash window, not expired).
- Nothing is given back after that: not at a death, a lost connection, leaving, a lost run or a server that stops. Coming back to the copy asks nothing again.
- Not with `sharedFloor`.

The thing that calls a second boss (see "There already") is in the bag of whoever picked it up: a member may hold it and never use it, and the run then ends by its time.

### P14. Once in so many hours

`"entry": { ..., "everyHours": 24 }` (1 to 168), for each character, counted from the moment it goes up; the daily limit of the prize (`prize.perDay`) stays as it is and is another thing.
- Saved with the character (the quest `dungeon`), in the same write as P13. Files with the same `prize.countsAs` share the wait.
- Leaving, dying, a lost connection or a lost run do not give it back; coming back to the copy is not a new entry. A member who is waiting is named with the time left, and nobody goes.
- Not with `sharedFloor`.

### P15. A boss that its stones and eggs hold up

On a phase that ends by `{"killed": vnum}` (that vnum is the boss):

```json
"bossAids": [
  { "monster": 1, "shields": true },
  { "monster": 2, "lifeBackPercent": 2 },
  { "monster": 3, "damagePercent": 10 },
  { "monster": 4, "fallen": true, "defencePercent": -15, "damagePercent": 10 }
]
```

`monster` is one that a `spawn` line of the phase puts (not the boss). Each effect counts once for every one of them **standing**, or, with `"fallen": true`, for every one the phase puts that is **not** standing (broken eggs; one that comes back counts as standing again).
- `shields`: while one stands, a blow does nothing to the boss (it reads as a block, and the boss still turns on who hit).
- `lifeBackPercent` (1 to 20): that share of his whole life, every 5 seconds.
- `defencePercent` (-100 to 90): he takes that much less damage (below zero, more). Together never below a tenth nor above three times.
- `damagePercent` (-50 to 200): his blows do that much more. Together never below a tenth nor above five times.
- A shielding monster that comes back quickly (`backAfterSeconds`) can make the boss impossible to kill: the writer of the file weighs that against how long the party takes to break them all.
- Asked at each blow from the monsters that are in the copy at that moment: nothing is counted and kept, so it cannot go wrong when one is removed, comes back or stands up again. Deaths and departures of players change nothing.

### P16. A quest before entering

`"entry": { ..., "needsQuest": "name" }`: the id of one quest that every member has finished (its state is `done`). Asked with the other rules of the entry; the first who has not is named, with the quest when it has a title, and nobody goes; one who never accepted the quest is told to accept it first, one who has not finished it that he has not finished it. Who clicks is told what he lacks on his own (level, quest, wait) before the number of players. Coming back to the copy asks nothing.
- The start stops on an id that no quest has (or whose quest is off), and on a script with `repeats`, `daily` or `each time`: it comes again, so it does not stay finished.
- Not with `sharedFloor`.

## 2c. Bosses with moves (P17 to P22 built)

All of it is general and off when not written. The numbers below are invented. Distances are in the metres of the file's coordinates, times in seconds.

### P17. Moves of a boss

On a phase that ends by `{"killed": vnum}`; that monster is the boss.

```json
"boss": {
  "plainBlows": false,
  "movesBelowPercent": 90,
  "moves": [
    { "id": "breath", "slot": 0, "pause": [20, 25], "hitAfter": 1.5, "hold": 4, "reach": 20, "kind": "magic",
      "damage": [1000, 1500], "lifePercent": [0, 0],
      "match": { "classDraws": 2, "sexPercent": 50, "lifePercent": [5, 8], "stun": [0, 0] } },
    { "id": "quake", "slot": 1, "pause": [30, 40], "hitAfter": 2, "hold": 5, "reach": 15, "kind": "melee",
      "damage": [800, 900], "stun": [1, 2], "throw": 6, "throwToBoss": true, "thenFarthest": true }
  ],
  "bands": [
    { "belowPercent": 60, "order": ["quake", "breath"], "pausePercent": 120, "damagePercent": 115, "takenPercent": 100,
      "lifePlus": { "breath": 5 }, "lifeBackPlus": 3 }
  ]
}
```

- **One clock per boss of a copy.** At the start every move is ready. When the fight has begun (the boss has a target or is hurt), he is free, not stunned, at or below `movesBelowPercent` and somebody is within the reach, the first ready move in the order of the band starts. `hold` is the time until any move may start again; `pause` is drawn at each use.
- **The look** is the packet our monster skills already send (`MOB_SKILL`, argument `slot`, 0 to 4). No new packet. A model with no motion in that slot shows nothing: to be looked at in the game.
- **The hit**, `hitAfter` after the start: every living player of the copy within `reach`, all round, counted from the boss's edge as a melee hit on him is. A boss stunned or dead by then loses the move.
- **Who has just got up again** and cannot be hurt is spared by all of a move: the damage, the stun and the throw.
- **Damage** is drawn from `damage`, plus the drawn share of that player's maximum life, then goes the ordinary way: what `kind` (`melee`, `ranged`, `magic`) is resisted by, the band, the aids, `Damage`. PvP is not touched.
- **`match`** is drawn at each use: `classDraws` classes (0 to 2, the same one may come twice) and, `sexPercent` of the times, a sex. A player adds `lifePercent` and `stun` once for each of them that fits. Nothing is said of the draw.
- **`throw`** lands only on free ground of the copy, never through a wall or out of the room: it is the push there is, which stops before a wall, safe ground and the entry. It goes away from the boss or, with `throwToBoss`, towards him and never past him. `thenFarthest`: the boss turns on the farthest player hit.
- **`plainBlows: false`**: the boss hits only by moves. **`bands`** are read by the boss's life, the lowest that fits; each field left out stays as above. `damagePercent` and `takenPercent` count for plain blows too, so a band alone says "harder and tougher when nearly dead".
- **Floors and ceiling** (checked at the start): `hold` is at least 1 s, a pause after a band's `pausePercent` at least 1 s, and the share of life of one hit, with the matches and after the band, at most 100. A warning is logged for a boss with no plain blows and no immunity to stun, and for a move that reaches less than 3 m (less than a melee hit on the boss).
- **Our choice:** a hidden player within reach is hit, and so shown; the classes of `match` are drawn with equal chances.
- A throw opens the 1.5 s in which late position reports of the client are not counted, also when one was open: two throws in a row count no fault.
- Nothing is allocated in a tick but the one packet when a move starts: the times are arrays made with the boss.
- **Cost** on the tick, per boss, apart from that packet: nothing allocated; about 0.13 µs while a move runs and 0.4 µs while one is ready and nobody is in reach (Release build, one player in the copy, one developer PC).

### P18. Life back in a fight

`"lifeBack": [ { "monster": vnum, "percent": 3, "every": 20 } ]` on a phase: each living one of that kind that has been hurt gets that share of its whole life back, for the boss and for what stands round him alike.
- An aid of P15 changes the boss's line for each one standing: `"lifeBackSooner": 5` (seconds off, never under 1) and `"lifeBackPlus": 4` (points more). The band's `lifeBackPlus` adds to it. The `lifeBackPercent` of P15 stays as it is.
- One line for each monster, up to 8; `percent` 1 to 100, `every` 1 to 600. Each line has its own clock from the start of the phase. `lifeBackSooner`, `lifeBackPlus` and the band's need a line for the boss. A warning is logged at the start when the boss can get back more than 5 % of his life a second with all that stands.

### P19. Strength by how many stand

An aid of P15: `"strengthOf": 6`: the boss takes and deals `6 / (standing + 1)` times as much, 2 to 20. With all of six eggs standing it is below 1, with none it is 6. It counts after the band and the other aids. Several aids with `strengthOf` (one for each kind, when the stones are drawn) count their standing together and give one number.
- The ceiling of 100 % of the life per hit of P17 holds before `strengthOf` and the aids, not after.

### P20. Stones drawn at each return

A line of `spawn` takes `"oneOf": [vnum, vnum, ...]` in place of `monster`: one is drawn each time the line puts a monster, with equal chances. An aid names one kind and counts those standing, as today; not `fallen` for a drawn kind.
- 2 to 8 different monsters, none of them the boss; lines of `spawn` only, not of waves. A key from only some of the kinds of a line that does not come back is refused.

### P21. One group at a time

`"entry": { ..., "shutSeconds": 1800 }`: from an entry, for everybody on the game server, the guard refuses until the time has passed and the copy has ended. Who clicks reads it after what he lacks on his own (level, quest, wait) and before the number of players. A new line says the minutes left. An entry that does not happen shuts nothing.
- 1 to 86400 seconds; not with `sharedFloor`. Files that share the count of the day's prizes share the shut time.
- Kept in memory: a restart opens the place. With more than one game server each counts alone.
- The shut time runs even when the group leaves early. With `everyHoursFor` `leader` the others do not wait, so what the entry gives must be limited by what it takes.

### P22. Numbers of one file

`"wonSeconds"` and `"monstersAtOnce"` (1 to 1500) on the file take the place of `Game:Dungeons:WonSeconds` and `MaxMonstersAtOnce` for that dungeon. `"entry": { "everyHours": 1, "everyHoursFor": "leader" }` (`each` when not said): only the one who starts is asked and only he begins to wait.
- `wonSeconds` is 1 to 600. 1500 is the ceiling of the server for `monstersAtOnce`, whatever the options say.

### Order of the PRs

1. P17, moves and bands. 2. P18, life back. 3. P19, with P20. 4. P21. 5. P22.

Both kinds of group boss are played whole by bots on made-up files, from the guard to the way out (DG-26, `DungeonGroupBossRunTests`).

Helpers that a boss keeps calling are piece M7 of `docs/design/dungeons/catacomb-pieces.md` (`around` and `experienceFor` inside `waves`), not part of this.

Not covered: a mount that hits a stone harder, a monster that comes when another falls outside a dungeon, lines to the whole server, staying inside until the shut time ends.

## 3. Words of the quest language?

**Not of quests.** The page of the quest language keeps waves, floors and keys of a dungeon in the engine, and that holds: a quest belongs to one player, a dungeon to a party. No new word for quests is needed: a quest asks for a kill inside a dungeon with the `kill` it has.

**Yes, of dungeon files, later, with the same parser.** A dungeon is content that people read and change, so it deserves the same form: braces, names at the top, both languages beside each other, faults with a line. The order proposed to the `tech-lead`:

1. The pieces are built as fields of today's file. That is where the rules, the checks and the tests live.
2. **Dungeon scripts wait until the quest language has been in `main` for a while** and its words have settled. No PR of section 6 waits for them.
3. Then `<id>.dungeon` uses its parser, names, texts, faults and formatter, and fills **the same records** as the JSON. `Why()` stays the only check of what a file says: the parser adds faults of writing, never a second set of rules. A JSON file and a script of one id is a fault. JSON goes when the last file has moved.

| Piece | Words |
|---|---|
| P1, P11 | `true one of 7 stone at ... `, `on false { tell ... }`, `within 15 minutes` |
| P2 | `key`, `seal`, `drop key from ... every 15 to 25 kills`, `until every seal has key`, `until key used` |
| P3 | `put imp group at ... back after 180 seconds` |
| P4 | `part`, `level 60`, `deaths 3`, `prize { }` |
| P5 | none: it is saving |
| P6, P10 | `rest up to 10 minutes`, `go on with ... from level 60`, `one smith of ... 1 try` |
| P12 | `shared floor: stone ... every ...` |
| P7 | the line of a `goal`, as in quests |
| P8, P9 | `come back within 10 minutes`, `may start here` |

How a floor could read (invented numbers):

```
floor seals at 10, 10 {
    tell "Arrastem 1 Pedra para cada Selo" | "Drag 1 Stone onto each Seal"
    within 20 minutes
    put seal at 12, 12 and 30, 12 and 30, 30
    put 4 imp group at 14, 14 back after 60 seconds
    put 2 shaman group at 28, 28 back after 60 seconds
    drop keystone from imp, shaman every 15 to 25 kills
    until every seal has keystone
}
```

## 4. Not needed

| Not built | Why |
|---|---|
| Doors | floors are places apart |
| An entry ticket, a wait between runs | the classic tower has none; a dungeon with a `prize` has its limit of the day |
| Going on after a stop of the server | the copy ends, what was picked up or upgraded is saved. P4 and P9 would give more, later |
| Targets that cannot be hurt, phases in a drawn order, class conditions, something to defend, a dungeon of a guild | no floor asks for them |
| Resetting a boss that nobody fights | the clock runs |
| Keys as rows of the database | P2 has them in the bag without one |
| A special chest object | a prize that is a box already works |

## 5. Tests

All of them run on the test map with invented numbers and **fixed seeds** (no test has luck of its own: a red one is red every time), **without the map of any real dungeon**.

| # | Piece | Case | Expected |
|---|---|---|---|
| 1 | P1 | 7 places, each of the 7 as the true one, broken in every order | ends with the true one, never before; the others go |
| 2 | P1 | what each bot received since the phase began | nothing differs between the true one and the others but number and place |
| 2b | P1 | the draw alone, seeds 1 to 10,000; one place that could not be filled | each falls between 13 and 16 % of the time (one in seven is 14.3); never the empty place |
| 3 | P1 | the true one and a false one in the same tick | won, once |
| 4 | P2 | a key at kill 15 with the draw at 15 | at 14 nothing, at 15 one key |
| 5 | P2 | 20 keys on the ground; one is picked up | no other falls; the next one falls |
| 6 | P2 | the holder disconnects, leaves by the guard, is warped by staff, restarts in town | all his keys on the ground where he stood, in the step that begins the way out and before his save is queued; none in his bag when he is back |
| 7 | P2 | the server stops with keys in three bags and starts | no key in any bag; no row was ever written |
| 7b | P2 | a logout save and a periodic save with keys still in the bag, put there by the test | both succeed, the other items and the character are written, no row for a key, the session goes on |
| 7c | P2 | a quest that wants 5 of an item carried, a delivery, with a key of that number in the bag; at the start, a key number that a quest, a recipe, a scroll or material, the horse, the Biologist or the return scroll asks for | not counted, not taken; the start refuses each file |
| 7d | P2 | a key through every copy and serialization of an item (cache, ground, snapshot, clone); the mark taken off by the test | still held, still no row |
| 7e | P2 | the copy ends by a close, by a win, by its last member leaving; the holder dead, in another form, or with his connection being replaced | no key in any bag at the next tick |
| 7f | P2 | a write unit with a key and two other items | the two are written, the key is not, nothing thrown |
| 7g | P2 | a key in a quick slot: used by the slot; then a restart of the server | the road of use; the slot points at an empty cell and does nothing |
| 8 | P2 | two members on one object in one tick; a repeated packet; from too far; dead; from another copy; after the phase ended; a cell with another item; another window; the cell changed in the same tick; a drop with a count of 2; an object of another copy | one close; the others change nothing |
| 9 | P2 | each way out of a cell with a key: move, wear, sort, clear the bag, trade (adding and accepting), own shop, storage, market, sash, sell, destroy, use on an item (both sides), upgrade (piece, scroll, material), split, join, a reward that joins a stack, quest, death | refused; the key is where it was |
| 10 | P2 | property, fixed seeds: pick up, drop, use, buy, trade, leave, login, death in random order, 100,000 steps | every key is in one place only; no two items in one cell; the rows never hold a key |
| 11 | P2 | a false key on the object; an item of the same number made by a command; a full bag; a sixth of one key, and a third with `mostInBag` 2 | the key gone, the object open; refused; the key stays on the ground each time |
| 11b | P2 | a chest key used 3 times with the draw at 3; the map used | two empty, then the map in that cell; the phase ends |
| 11c | P2 | a member holds 5 and uses none, no clock | keys go on falling, the others win the floor |
| 11d | P2 | nobody holds a key, 300 players | the sweep looks at no player and allocates nothing |
| 12 | P3 | a group and a stone with their own times; one of the group left alive; the phase ends | each back at its time, the group only after its last one; nothing comes after the end |
| 12b | P3 | files: `backAfterSeconds` with `killed: all`; 61 monsters with the option at 60 and at 300 | refused; refused, good |
| 13 | P4 | a party of 60, 60 and 59, `partMinLevel` 60 | all three are paid the first part; the third is at the exit; the other two go up |
| 14 | P4 | nobody of 60; one who reaches 60 in the part before | the run ends as won; he goes up |
| 15 | P4 | works only in the first part; only in the second | paid for that one alone |
| 16 | P4 | experience above `experienceMostPercent`, the first win and one after the day's prizes; the same below the ceiling | the ceiling, then the share of the ceiling; the experience, then its share |
| 17 | P5 | a full bag at both prizes, a relog, room made | both given, each with the items of its first draw |
| 18 | P5 | a character saved with a waiting prize in today's form | paid once |
| 19 | P5 | property: win, claim, full bag, refused write, relog, stop | prizes given = prizes counted, or waiting; never two |
| 20 | P6 | one of the level clicks; one below it; nobody, with one of the level inside; nobody, with none | all go up, the low ones too; a line; all go up at `restSeconds`; the copy closes and it was said at the start |
| 21 | P6 | a rest among phases, prize asking for half of them; nobody acts in it for its whole time | the rest is not counted; the copy stays |
| 21b | P6 | files: a rest phase; one with waves, with `until`, last, without `restSeconds`; a phase with no `goOn` that puts nothing | good; refused, each with its reason |
| 22 | P7 | each kind, byte for byte; a client that never asked | the bytes; nothing sent |
| 23 | P7 | keys and the true one | no field changes with the kills or with the draw |
| 24 | P8 | back 1 s before and 1 s after the time; alone and in a party; two floors later | the floor of now; the exit |
| 25 | P9 | all had the prize today; one had it yesterday; the day changes at the question | offered; refused with his name; refused |
| 26 | P10 | confirm twice; relog after the try; no yang; refused write; a piece of another smith; 95 % with 10 more | one upgrade; no try; try kept; try back; refused, try kept; 100 % |
| 27 | all | E2E: three bots, two in a party and a stranger, climb nine small floors with every piece of the classic tower; one relogs with a key | all go up from the first floor; the key on the ground; copy gone |
| 28 | all | 30 copies of 260 monsters alive, with keys and monsters that come back, 8 players in each; the same at 60 is the baseline | tick p99 below 20 ms, half of the 40 ms between two ticks at 25 Hz (the target of the [ROADMAP](../../project/ROADMAP.md)); no allocation in the tick. **The gate for raising `MaxMonstersAtOnce`** |
| 29 | P11 | the limit with the true one alive; the last blow in the tick of the limit | the run is lost, everybody outside; won |
| 30 | P11 | the time said, for limits of 900, 600, 90 and 30 | at the start and at 10, 5 and 1 minutes left, those that fit |
| 31 | P1 | a false one that loses the percent; one killed in one blow beyond it | it goes with its line, no loot, no experience, no kill; the same |
| 32 | P11, P1 | files: 1 place, 13 places, `waves` beside `trueOne`, `limitSeconds` 29 and 3601 | refused, each with its reason |
| 33 | P11, P2 | the limit with 3 of 5 seals closed and a key in a bag | the run is lost, no key anywhere |
| 34 | P12 | the stone falls: the party of the last blow, a stranger; two groups in one tick; a dead, a far, a low member (on the whole floor the dead go up and pay the death once) | one copy 6 s later, the last blow only; who is not ready stays |
| 35 | P12 | no free copy; fewer than `minPlayers`, breaker gone, nobody of the level, limit of account or address; a hit between players; a kill by command | back in `retrySeconds` only with no free copy; who was hit by a player stays; nobody moves |
| 36 | P12 | the clock; a restart before the group went up; a click on the guard | every `everySeconds` from the start; a stone at once, nobody moves; no copy |

## 6. The steps

Each is one PR, changes nothing for a file that does not use it, and adds its fields to `--check-dungeons` and to `instances.md`. Those marked * also go to the `security-engineer`.

| Order | PR | Pieces | Size | Owner | Needs |
|---|---|---|---|---|---|
| 1 | The floor of the false stones | P1, P11 | S | gameplay-engineer | - |
| 2 | Key items and seals * | P2, P3 | M | gameplay-engineer | 1 |
| 2 | The floor where the players say when to go on | P6 | S | gameplay-engineer | 1 |
| 3 | The smith * | P10 | M | gameplay-engineer | P6 |
| 3 | The shared first floor * | P12 | M | gameplay-engineer | - |
| 4 | The whole climb with bots | test 27, 28 | S | qa-automation | all above |
| later | Parts, waiting prizes *, the goal on the screen, the time to come back, a later start | P4, P5, P7, P8, P9 | M, M, S, S, S | as each comes | a realm that asks |

Those of one order can go side by side. They need 1 only because they change the same two files.
**What waits for a map:** only the realm's file (places, counts) and playing it. If the realm has no collision file for the map, CT-12 (writing it from an open format) comes before that file, and before nothing else.

## 7. For others

- **balance-designer:** draws of keys, what monsters that come back with full drops and experience give, the chests of the bosses, and the smith's effect on the sinks of materials. The ceiling stays 1.25 times hunting in the same band.
- **quest-designer:** the final lines of each floor.
- **security-engineer:** the three roads of P2 and the mark in `IsHeld`; the going up of P12.
- **tech-lead:** P2 as items of the bag without a row (section P2 says what stops each danger); and when the quest language has been in `main` long enough for section 3.
