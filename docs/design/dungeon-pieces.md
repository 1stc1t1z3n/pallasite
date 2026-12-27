# Dungeon pieces for a tower of many floors

Author: `game-designer`, 27 Dec 2026. State: **proposal, waiting for the owner**. Nothing here is built.
It adds to [instances.md](instances.md), which stays the page of the engine. Numbers in the examples are invented; the numbers of a real dungeon belong to the realm's own file.

**For the player:** a party climbs a long tower. It always sees what to do now, finds the true stone among false ones, carries keys to a seal, is paid at the
middle and at the top, and nobody is stuck because somebody lost the connection.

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
| A chest as a prize | [item-boxes.md](item-boxes.md): the prize is the chest, and the chest opens from the bag |
| Dragging an item onto a figure | the give packet, already read by the server |

## 2. The pieces that are missing

| # | Piece | Size |
|---|---|---|
| P1 | The true one among false ones | S |
| P2 | Keys and seals: an item that falls inside, is a goal, and is used on an object | M |
| P3 | Waves that end by something else than kills | S, with P1 |
| P4 | Parts: a prize in the middle, a level asked at a floor, deaths for each part | M |
| P5 | Several prizes that wait | M |
| P6 | A floor of rest, where the party says when to go on | S |
| P7 | The goal on the screen | M |
| P8 | The time to come back, for each dungeon | S |
| P9 | Beginning at a later part | S |
| P10 | A smith inside, one try for each member | M |

### P1. The true one among false ones

```jsonc
"trueOne": { "monster": 101, "places": [{ "x": 10, "y": 10 }, { "x": 20, "y": 10 }, { "x": 30, "y": 10 }],
             "falseTakesAnother": true, "sayFalse": { "pt": "Era falsa.", "en": "It was a false one." } },
"until": { "killed": "true" }
```

- One is put at each place, all of the same vnum and life. When the phase begins the server draws which is the true one.
- A false one that falls says `sayFalse`. With `falseTakesAnother` **one more false one, drawn, goes away with it**. Of 7, the party then breaks 3 on average and 4 at most, instead of 4 and 7. Without it luck alone can double the length of a floor.
- When the true one falls the phase ends and the others go away.

| Rule | Why |
|---|---|
| Nothing that leaves the server tells them apart: same vnum, same life, same packets, and they are made in a drawn order, so that their numbers say nothing | the answer must not be readable |
| The draw is written to the log when the phase **ends**, never before | staff and players are told the same |
| Those that go away with a false one leave the sum of life of the phase | else the share of work asked for the prize counts life that nobody could hit |
| One that goes away calls nobody, drops nothing and is no kill | |
| All fall in the same tick: the true one was among them, so the phase is won | |

The start refuses: fewer than 2 or more than 12 places, a place with no free ground, `killed: true` without `trueOne`, and `trueOne` with a different end.

### P2. Keys and seals

A **key** is an item that only exists inside one copy. An **object** is an NPC of the copy that takes keys.

```jsonc
"objects": [{ "npc": 101, "x": 10, "y": 10 }, { "npc": 101, "x": 30, "y": 10 }],
"keys": [{ "item": 1, "from": [102, 103], "everyKills": [15, 25], "backAfterSeconds": 120 },
         { "item": 2, "from": [102], "everyKills": [8, 12], "false": true }],
"until": { "used": { "item": 1, "on": 101 } }
```

- **It falls** from the monsters of `from`. How many of them it takes is drawn between the two numbers of `everyKills`, again after each key. So there is luck, and a longest wait that everybody can read in the public table.
- **Any member may pick it up**: it has no owner on the ground.
- **It is used** by dragging it onto the object, or by a click on the object with the key in the bag. The object is then closed, the key is gone, and a line tells the party.
- **Two ends.** `used`: every object `on` has its key. `found`: the first key of that item was picked up.
- **A false key** (`"false": true`) is another item, with another name and description. The object refuses it with a line and it is gone. The player who reads the name first loses nothing.
- Objects stand from the beginning of the phase to its end. They cannot be hurt and are no monster of the phase: `killed: all` does not wait for them.

**The rule that has no dead end:** once a second the copy looks at the true keys that exist (on its ground and in the bags of who is inside). It does not keep a count of events.

| It finds | It does |
|---|---|
| as many true keys as open objects | no other falls; the next draw waits |
| a key picked up, and one that existed is now nowhere (its holder left, lost the connection, or was sent out) | puts one at the start of the floor and says so |
| a key held for `backAfterSeconds` and not used | takes it from the bag, puts it at the start of the floor and says who had it |
| its holder is dead with no deaths left | the same, at once |

**A key never leaves the copy.**

1. It is bound: no trade, shop, storage, market, selling, or dropping.
2. When a place ends, on any way out, the keys of that dungeon leave the bag in the same step.
3. **Every login takes every key out of the bag**, before the character is shown, also when he goes back to his copy. This covers a server that stopped at any moment; the rule above puts the key back on the floor.
4. When the phase ends, all keys of the phase go, from the ground and from the bags.
5. The win is read from the objects that were closed, each only once, never from how many keys somebody shows.

At each use the server asks again: alive, inside this copy, in the phase that runs, within reach of the object, the object still open, the key in that cell, in his bag, and not in a write already under way. Two members on one object in one tick: the first closes it, the second keeps his key.

A pick up or a removal still being written counts as a key that exists, and one that finishes after the phase or the place ended is taken at once.

Using a key counts as one cast on a member for [taking part](party-taking-part.md), so that who runs with the keys is paid.

The start refuses: a key item that a shop, a drop table, a box, a quest or a prize also gives (it would be taken from players at login); a `from` that the phase never puts; `used` with no object of that NPC; `used` or `found` with a key marked false; `everyKills` outside 1 to 500.
A full bag cannot pick a key up: it stays on the ground for another member.

### P3. Waves that end by something else

Today a phase with waves can only end by a number of kills. It may also end by `used` and `found`, because P2 puts something that can end it. The start checks that at least one kind of `from` comes in the waves, so that keys can go on falling. Everything else about waves stays: no drops unless the file says so, a lower share of experience, the most alive.

### P4. Parts

A long dungeon is cut in parts. **A part ends at a phase with a `prize`**; the last one is the `prize` of the file.

```jsonc
{ "at": { }, "until": { "killed": 104 },
  "prize": { "perDay": 1, "countsAs": "tower_low", "items": [{ "item": 5 }] } },
{ "at": { }, "minLevel": 60, "deaths": 3 }
```

- **The prize** of a part is counted when its last phase ends, with the rules of today, for the phases **of that part** only. Whoever leaves later has it already.
- **`minLevel`** is asked of each member when the part begins, by his level at that moment. Who has it goes up. Who does not is thanked, keeps his prize and is taken to the exit. If nobody has it, the run ends there as a win.
- **The question to the party says it before anybody enters:** who would stop, and where.
- **`deaths`** begins again with the part. Who had none left in the part before gets no prize of it, as today, and does not go up.
- **`experienceMostPercent`** of a prize: the experience of a win is never more than this share of what the character's level asks. One dungeon for a wide range of levels needs it, or the lowest gains whole levels.

The start refuses `minLevel` or `deaths` on a phase that does not begin a part (somebody would be sent away with nothing), and two prizes of one file that count under the same name.

### P5. Several prizes that wait

Today one prize can wait for room in the bag, and the state of the internal quest names it. With two in one run, a full bag at the middle would put the second win at risk: it is asked again only while the character is connected.

- Each prize that waits has its own flag, with its seed. At most one for each `countsAs`; a second win of the same name is refused as today.
- Giving goes through them one by one, each in its own write unit, the oldest first. The guard and the end of a run both try.
- A character saved in the old form is read and moved to the new one by the first change.
- The count of flags at the start (`MaxFlagsPerQuest`) knows the new number for each prize.

### P6. A floor of rest

```jsonc
{ "at": { }, "rest": { "npc": 101, "mostSeconds": 300 } }
```

A phase with no monster. It ends when the leader speaks to the NPC and says "go on", or at `mostSeconds`. If the leader is not inside, any member may say it.
It is **no phase** for the share of phases a prize asks for, and the close of a copy where nobody acts does not run in it. The clock of the whole run goes on, so a rest is no place to park.

### P7. The goal on the screen

Our client's notice of the dungeon says the dungeon and the floor. A new kind says the goal:

| Field | Meaning |
|---|---|
| kind of goal | break, kill all, kill the boss, find the true one, find the key, use the keys, rest |
| vnum | the monster, item or object |
| done, needed | for example keys used, 2 of 5; 0 needed: no count is shown |
| seconds left of the copy | sent when the goal changes and on coming in; the client counts down |
| restarts left | of this player |

- Sent when something in it changed, at most once a tick, to who is in the copy, and whole to who comes back.
- **It never says what the server keeps secret:** neither the true one, nor how many kills are missing for a key.
- A client that does not know the kind gets nothing new and reads the lines of `say`, as today.
- It is a packet of ours: a byte-for-byte test, as for the other kinds of the notice.

### P8. The time to come back

`"absentSeconds"` in the file, 30 to 1800; without it the server's `Game:Dungeons:AbsentSeconds`. A copy stays open while somebody has a place, so a player alone has it too.

- The clock of the copy, the waves and the bosses do not wait for anybody.
- He comes back at the start of the floor where the party is now, with the life he was saved with. A connection lost is no way to heal.
- Who died before he left is counted as today.
- If the win falls while he is away, his prize waits as long as his place would have (today a fixed `PrizeWaitSeconds`).

### P9. Beginning at a later part

`"laterStart": true` on the first phase of a part. The guard then offers it to a party in which **every** member already had the prize of the part before **today**, and names who had not.
It needs no new saved data: the day's count of that prize is the proof. It gives nothing by itself, and the prizes count as always. So a run that was cut by the clock, by a stop of the server or by dinner goes on the same day.

### P10. A smith inside

```jsonc
"rest": { "npc": 101, "mostSeconds": 300, "smiths": [102, 103, 104], "triesEach": 1, "chancePercent": 100 }
```

The upgrade of [item-upgrading.md](item-upgrading.md) with the materials left out of the offer. The same window, checks, yang, chance, risk and single write unit. `chancePercent` multiplies the chance of the table (100: as in town).

| Rule | Why |
|---|---|
| One try for each member who won the part of this run and was counted its prize **today** | who did not play, or comes for the third time, has no free try |
| The try is spent when the upgrade is confirmed, before anything waits, and comes back only if the write was refused | asking, reading the window or having too little yang costs nothing; confirming twice does nothing |
| It lives on the place, not on the connection | a relog gives no second try |
| Each smith takes his kind of item only | |
| Off unless the file has it | it takes materials out of the economy's sinks: the realm decides |

## 3. Words of the quest language?

**Not of quests.** The page of the quest language keeps waves, floors and keys of a dungeon in the engine, and that holds: a quest belongs to one player, a dungeon to a party. No new word for quests is needed: a quest asks for a kill inside a dungeon with the `kill` it has.

**Yes, of dungeon files, later, with the same reader.** A dungeon is content that people read and change, so it deserves the same form: braces, names at the top, both languages beside each other, faults with a line. The order proposed to the `tech-lead`:

1. The pieces are built as fields of today's file. That is where the rules, the checks and the tests live.
2. When the parser of the quest language is in `main`, `<id>.dungeon` uses its parser, names, texts, faults and formatter, and fills **the same model**. A JSON file and a script of one id is a fault. JSON goes when the last file has moved.

| Piece | Words |
|---|---|
| P1 | `true one of 7 stone at ... `, `on false { tell ... }` |
| P2 | `key`, `seal`, `drop key from ... every 15 to 25 kills`, `until every seal has key`, `until key found` |
| P3 | none: `waves` with those ends |
| P4 | `part`, `level 60`, `deaths 3`, `prize { }` |
| P5 | none: it is saving |
| P6, P10 | `rest up to 5 minutes`, `smith ... 1 try` |
| P7 | the line of a `goal`, as in quests |
| P8, P9 | `come back within 10 minutes`, `may start here` |

How a floor could read (invented numbers):

```
floor seals at 10, 10 {
    goal "Põe 1 Pedra em cada Selo" | "Put 1 Stone in each Seal"
    put seal at 12, 12 and 30, 12 and 30, 30
    waves of 6 imp, 2 shaman every 20 seconds up to 30
    drop keystone from imp, shaman every 15 to 25 kills
    until every seal has keystone
}
```

## 4. Not needed

| Not built | Why |
|---|---|
| Doors | floors are places apart |
| A clock for each floor | the clock of the run is one, and always on the screen. Many clocks are many ways to lose for a reason nobody saw |
| An entry ticket, a wait between runs | the prizes of the day are the limit |
| Going on after a stop of the server | P4 and P9 give the same: what was won is saved, and the next part opens |
| Targets that cannot be hurt, phases in a drawn order, class conditions, something to defend, a dungeon of a guild | no floor asks for them |
| Resetting a boss that nobody fights | deaths are limited and the clock runs |
| A special chest object | a prize that is a box already works |

## 5. Tests

All of them run on the test map with invented numbers and a fixed draw, **without the map of any real dungeon**.

| # | Piece | Case | Expected |
|---|---|---|---|
| 1 | P1 | 7 places, every draw, the false ones broken in every order | never more than 4 broken; the true one never goes away by itself |
| 2 | P1 | what each bot received since the phase began | nothing differs between the true one and the others but number and place; over 10,000 draws the true one is at each place and in each position of the making equally often |
| 3 | P1 | the true one and a false one in the same tick | won, once |
| 4 | P2 | a key at kill 15 with the draw at 15 | at 14 nothing, at 15 one key |
| 5 | P2 | as many keys as open objects | no other falls |
| 6 | P2 | the holder disconnects, leaves by the guard, is warped by staff, dies for the last time, or keeps it for 120 s | one key at the start of the floor each time; never two |
| 7 | P2 | he comes back, or the server stops with keys in three bags and starts | no key in any bag |
| 8 | P2 | two members on one object in one tick; a repeated packet; from too far; dead; from another copy; with the key of a phase that ended | one close; the others change nothing |
| 9 | P2 | trade, shop, storage, market, sell, drop, split and stack a key | refused |
| 10 | P2 | property: random pick up, use, leave, login, death, 100,000 steps | true keys never more than open objects; the floor can always end |
| 11 | P2 | a false key on the object | a line, the key gone, the object open |
| 12 | P3 | waves with `used`, the field full | the wave waits; the phase ends with the last object and the rest of the wave goes |
| 13 | P4 | a party of 60, 60 and 59, `minLevel` 60 | all three are paid the first part; the third is at the exit; the other two go up |
| 14 | P4 | nobody of 60; one who reaches 60 in the part before | the run ends as won; he goes up |
| 15 | P4 | works only in the first part; only in the second | paid for that one alone |
| 16 | P4 | experience of a prize above `experienceMostPercent` | the share |
| 17 | P5 | a full bag at both prizes, a relog, room made | both given, each with the items of its first draw |
| 18 | P5 | a character saved with a waiting prize in today's form | paid once |
| 19 | P5 | property: win, claim, full bag, refused write, relog, stop | prizes given = prizes counted, or waiting; never two |
| 20 | P6 | the leader goes on; the leader is away; nobody speaks | next phase; any member may; at `mostSeconds` |
| 21 | P6 | a rest among phases, prize asking for half of them | the rest is not counted |
| 22 | P7 | each kind, byte for byte; a client that never asked | the bytes; nothing sent |
| 23 | P7 | keys and true one | no field changes with the kills or with the draw |
| 24 | P8 | back 1 s before and 1 s after the time; alone and in a party; two floors later | the floor of now; the exit |
| 25 | P9 | all had the prize today; one had it yesterday; the day changes at the question | offered; refused with his name; refused |
| 26 | P10 | confirm twice; relog after the try; no yang; refused write; an item of another smith | one upgrade; no try; try kept; try back; refused |
| 27 | all | E2E: two bots climb a tower of nine small floors with every piece, one relogs with a key in the bag | both prizes, nothing left in the bags, copy gone |
| 28 | all | 30 copies in waves with keys, against `main` | no allocation in the tick; within 5 % |

## 6. The steps

Each is one PR, changes nothing for a file that does not use it, and adds its fields to `--check-dungeons` and to `instances.md`. Those marked * also go to the `security-engineer`.

| Order | PR | Pieces | Size | Owner | Needs |
|---|---|---|---|---|---|
| 1 | The true one | P1 | S | gameplay-engineer | - |
| 1 | The time to come back | P8 | S | gameplay-engineer | - |
| 1 | Several waiting prizes * | P5 | M | persistence-engineer | - |
| 2 | Keys and seals * | P2, P3 | M | gameplay-engineer | - |
| 2 | Parts and rest * | P4, P6 | M | gameplay-engineer | P5 |
| 3 | The goal on the screen | P7 | M | protocol-engineer, then the client | P1, P2 for their kinds |
| 3 | The whole climb with bots | test 27, 28 | S | qa-automation | 1 and 2 |
| 4 | Beginning at a later part | P9 | S | gameplay-engineer | P4 |
| 4 | The smith * | P10 | M | gameplay-engineer | P6 |

Those of one order can go side by side. A real dungeon can open after order 3; order 4 makes it better.
**What waits for a map:** only the realm's file (places, counts) and playing it. If the realm has no collision file for the map, CT-12 (writing it from an open format) comes before that file, and before nothing else.

## 7. For others

- **balance-designer:** draws of keys, life for each member, experience, prizes, the most a win gives of a level, and the smith's effect on the sinks of materials. The ceiling stays 1.25 times hunting in the same band.
- **quest-designer:** the final lines of each floor.
- **tech-lead:** section 3, and whether P2's items live in the bag (proposed: it is what players know, and binding exists) or only as a count of the copy (simpler, with no dragging).
