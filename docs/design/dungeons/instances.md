# Dungeon copies: the engine (DG-01 to DG-07)

> **History.** Written before the build: its state line is the one it had then. What the server does now is in the code and in the
> [parity list](../../project/classic-parity.md).

Author: `game-designer`, 22 Dec 2026. State: **proposal for the tech-lead**. Accepting it closes DG-01.

A party gets its own copy of a map, does what a file says, and goes back out. This document says how that fits into the server as it is in
`main` (`3b6e686c4`). It answers the five points of the review of `levels-70-to-78.md` and replaces section 4.3 of
[creating-content.md](../creating-content.md). What a player sees in the first dungeon stays in [levels-70-to-78.md](../characters/levels-70-to-78.md).

**In short**
- A copy is **one more `Map`** with the coordinates and the terrain of the original, outside the grid of the world.
- Nothing of a copy is saved. **A player inside is always saved at the exit**, from before entering. So a crash needs no repair.
- Entering charges nothing. The day's prize is counted when it is won. So there is nothing to give back either.
- 30 idle copies with 60 monsters cost about 0.02 ms of a tick of 10 ms (measured).

## 1. What a copy is

| Piece | What it holds | Where it lives |
|---|---|---|
| **Definition** | the file of the dungeon, read and checked at start; never changes | `DungeonManager` |
| **Copy** (`DungeonCopy`) | number, `Map`, definition, current phase, clocks, the places | list in `DungeonManager` |
| **Place** (`DungeonPlace`) | character id, its copy, deaths, absent since when, prize won or not | `DungeonManager`, by character id |

Everything belongs to the tick (ADR-001): no lock and no `await` in any of the three. There is one manager per game process.

```
      created ──> running (phase 1..n) ──> ended (60 s) ──> closing ──> gone
                     └── time over, or nobody left ──────────^
```

### The map of a copy
`Map.CopyOf(original)`, a second constructor:

| Taken from the original | Its own | Not done |
|---|---|---|
| name, position, size, **terrain attributes** (the same object, only read) | entities, view tree, queues, number (`#12`, in the logs) | reading files, spawn points, writing `maps:{name}` in the cache, creating a metric |

- **The spawn points are not shared.** A `SpawnPoint` is not read-only: it keeps its `CurrentGroup`. And a copy does not need them: its monsters are
  the ones of the file. Groups made by the file have no spawn point, so they never respawn (`EnqueueGroupRespawn` already returns there). The one
  exception: the hall of a wedding and of the quiz takes the persons (no monsters, no stones) of the map's own spawn files.
- The **town** of a copy is empty. Who restarts in town goes to the exit.

### Where the server looks for a map
The copy has the same coordinates as the original, so **a position no longer says which map**. This is all that has to change:

| Today | Change |
|---|---|
| `World.SpawnEntity` uses `GetMapAt` for everything | a monster goes to **the map it was made with** (its constructor already receives it); a player with a place goes to the map of his place; `GetMapAt` for the rest |
| `StoneBehaviour`, `Map.TrySpawnMonster` | nothing: they already give the right map to the constructor |
| `/spawn`, `/group`, `/grrandom` ask `GetMapAt` | use `Player.Map`, as `/mob_ld` already does |
| `World.DespawnPlayerOnTheTickAsync` | nothing: it uses `Map`, then `SpawnedOn` |
| `GetMapHost`, `GetMapByName`, `FindMapsByName` | nothing: they see only the originals, which is right |
| `Map` constructor creates the gauge `Map:{name}:EntityCount` | goes to `InitializeAsync`, which only originals run. A gauge is never removed, so it would also keep every closed copy in memory |

Chat of the place, view, drops, attacks, party experience and duels use `player.Map` or the near list: they follow the copy without a change.

## 2. The life of a copy

### Made
The leader talks to the guard. In **one step of the tick**, with no `await`:

1. **Check everybody**: same party and all its members online; number and level inside the limits; on the guard's map and within 3000 units; alive; no trade,
   shop, storage or dialog open; not leaving; no place in another copy; no prize waiting; a free copy.
2. If anything fails, nothing happens, and the leader reads who and why.
3. Make the copy, make the places, and warp each one.

Nothing can change between the check and the copy, so nothing is checked twice. There is no reservation. With `minPlayers: 1`, a player without a party enters.

*No confirmation by each member.* It would need a dialog on up to eight screens and a clock for the answers. Who does not want to go steps away from the guard, or leaves inside: it costs
nothing.

### Entered
Changing map makes the client connect again, and the character is read from the database. The road is the one of every warp (`LeaveAndWarpAsync`), with two differences:

- the `Warp` packet carries the entry of the dungeon; **the row that is saved has the exit** (section 3);
- when the character is selected, `SelectGameCharacterHandler` asks the tick (`RunAsync`: it runs outside) if this character has a place. If so, the entity gets the position
  of the place **before `SendBasicData`**, which is where the client learns what to load.

`EnterGame` then spawns him in the copy. If the copy closed meanwhile, the existing refusal applies (`SpawnedOn` is null): the connection ends, and the next login is at the exit.

The first phase starts when everybody is inside, or 60 seconds after the copy was made. The time limit counts from the same moment as the copy.

### Moved between floors
The next floor is another place of the same map. The players inside are put there with what restarting in town on the same map uses today
(`Move`, then the character is shown again). No reconnection. Who is dead stands up there, unless he is out of deaths.

### Left

| How | What happens |
|---|---|
| Talking to the guard inside (he stands at the start of each floor) | place removed, warp to the exit |
| Dead, "restart in town" | the same |
| Dead, "restart here" | start of the floor (with `riseOnTheSpot`, where he fell), one death more. Out of deaths: refused, he lies there and can still leave. A guild war kill changes none of this: inside a copy, the copy's rule wins over the war's |
| Any other warp (a GM's, for example) | place removed |
| **Leaving the party, or being put out of it** | **stays.** The place is the character's, not the party's: nobody is thrown out right before the prize |
| Quit, character select, lost connection | place kept for 3 minutes |

In every copy, when the way to the exit is refused, the player goes to the start of his kingdom; the session ends only if that way is refused too.

### Ended
- **Won:** prize (section 4), a text, 60 seconds, then everybody still inside is warped to the exit.
- **Time over:** warp at once, without prize.
- **Nobody:** when the last place is removed, the copy closes.

**Closing:** every monster and item is despawned through `DespawnEntity`, which already cancels the timers of the items on the ground. The map runs once more to empty its queues. It leaves the list only with
**zero entities**. A player whose last save is slow holds it a little longer, and that is right.

### The tick
```
events  ->  packets and posted work  ->  maps  ->  copies  ->  DungeonManager.Update
```
- Copies are **added** in the packets step and **removed** in the last one: never while the loop over them runs.
- During `Map.Update` a death or a hit only **notes** it in the copy (a counter, the boss's life). The manager acts on it at the end of the same tick.
- Once a second the manager looks at the places: is the character in the world and on this map? If not, `absent since` starts to count. This needs no hook in the many ways out of the game.

## 3. What is saved, and what a player finds

**One rule:** while a character has a place, every save writes the **exit** as its position. All saves pass by `PlayerEntity.SyncPosition`, so it is one line there:

```csharp
(Player.PositionX, Player.PositionY) = Place?.Exit ?? WarpTo ?? (PositionX, PositionY);
```

The place is set before the warp in, so the database **never** has a position inside a copy, not even for a moment. No flag to correct at login.

| What happens | What he finds |
|---|---|
| Lost connection, back within 3 minutes | the same copy, at the **start of the current floor**, with the life he left with |
| Back later, or the copy closed meanwhile | the exit |
| The boss falls while he is out, and he comes back within 3 minutes | the exit or the copy, and **his prize**: the place remembers it was won and outlives the copy |
| **The server crashes, or stops** | the exit. What he picked up and the experience are as in any crash. No prize counted, nothing to give back |
| The database refuses the save when entering | the warp's own rule: the session ends, and the next login is where the database has him |

**What is not saved:** phase, monsters, clocks, places. Saving them would only serve to resume a dungeon after a crash.

**One core.** The dungeon's map and the exit have to be on the same process, because the places are in its memory. The start checks it. DG-13 stays for when one process is not enough.

## 4. The prize

An internal quest, `[Quest("dungeon")]`, uses the state that QM-03 already saves. No new table.

| Saved | Meaning |
|---|---|
| flags `day.<id>`, `n.<id>` | the day, and how many prizes in it |
| state `due.<id>` and flag `seed` | a prize waits, and which draw it is |

1. **At the end**, for each member with a place who took part (the acts of [party-taking-part.md](../social/party-taking-part.md), done at least once in this copy): the experience of the dungeon. If
   he still has prizes today, day, count, seed and state are written **in one unit**.
2. **At once**, and later at the guard if it did not fit, `CompleteAsync("due.<id>", "free", prize)` gives it: state, items, yang in one unit, or nothing.

- **The items are drawn from the seed.** With a full bag the prize is refused and the seed stays: trying again gives the same prize, so nobody keeps the bag full to draw until he likes it.
- A member with a prize waiting cannot enter. So there is never more than one, and one flag is enough.
- The day changes at 06:00 in Lisbon: a function of the clock, compared at the end and nowhere else. **It does not wait for QM-08**; it uses the same setting when that comes.
- **Decided by the team, the owner may change it:**
  - Who has no deaths left at the win gets no prize and no experience (and is told).
  - Who wins without the prize is told why, with numbers (the phases he took part in, the phases there were, and how many were needed). The prize says what it gave (the experience, the items and the yang). Each death says how many restarts are left; the last says it was the last, and that "Restart in the city" leads out; after it, "Restart here" is refused with a text that says why.
  - The others in the copy are told when a member leaves (and cannot come back), is taken somewhere else or loses the connection, and when he is back. The members stand one or two paces apart at the entry, on each floor and at the exit.
  - Who left the copy before the win (no place any more) gets nothing. Who only logged out, with the place still open, gets it if he is back within the time of a place of that dungeon (`absentSeconds`, else `Game:Dungeons:AbsentSeconds`, 180) of the win, or within `Game:Dungeons:PrizeWaitSeconds` (120) when that is longer.
  - "Took part" for the prize is stricter than the party rule: in a phase, a character took part when his work in it reaches `Game:Dungeons:PhaseWorkPercent` (1) percent of the life of the monsters put in that phase (the waves of the phase included). Work is counted in points of life, and all of these count: the damage he dealt to monsters (not a miss, a block or a 0), the damage monsters dealt to him (who holds the blows takes part without hitting), and the life or spirit he gave back to a member of his party. A strengthening or a cleansing cast on a member counts half of what the phase asks, so two casts are enough for a buffer who never hits. The share alone is not enough: he also needs `Game:Dungeons:PhaseActs` (5) acts in the phase, one for each blow that did damage, each blow taken from a monster and each healing that gave life back, so that one strong blow of a level 45 character does not earn the prize of a small phase. Two casts on members are enough without them. Nothing else counts: being healed, a potion, a blessing on himself, walking. One tap per phase is no longer enough; a real player passes the share without thinking of it, a low level as well as a high one, because the share is of the monsters' life and not of the damage of the others. He must have taken part in at least `Game:Dungeons:PrizeActPercent` (50) of the phases that ran since his first entry into the copy (also those he was away for), and in at least one. Who did not gets neither experience nor prize, and the day's count is not used. The rule for sharing a kill (S2-68) is unchanged. The copy still closes when nobody acts for `NoActCloseSeconds`; that clock counts any hit, heal or blessing.
  - One cave with a guard in each kingdom is one file for each guard (a file takes one guard map, and each party goes out where it came in: the exit of the file it entered by). The files name the same `prize.countsAs` (a name; without it the count is by the id of the file, as before), so the prizes of the day count together: a prize won at one guard counts at the others. The files that share a name must ask the same `prize.perDay`, or the later one is left out with an error. A file that begins to name `countsAs` begins a new count that day: the wins it counted under its id before do not carry over.
  - Live copies are limited per leader's account (`MaxLivePerAccount`) and per address (`Game:Dungeons:MaxLivePerAddress`, 10, 0 for no limit; staff are not counted). The address is read from the connection, kept in memory for as long as the copy lives, and written nowhere.
  - A prize that waits closes only the dungeon it belongs to; for the others the character is reminded. A win counted while another prize waits is kept (the waiting one is tried first), never dropped.
  - Known limit: who is owed lives in the memory of the core that won; a login on another core within the wait gets nothing (backlog row).
  - The win is counted once: the experience, the day, the count, the draw and the state `due.<id>` are one write unit; giving (items, yang, state `free`) is another, and is tried again at the guard while it does not fit. A stop between the win and the count counts nothing and uses nothing of the day (the win is lost, the day's chances are not); a stop after the count leaves `due.<id>` saved and the prize is given at the next try, never twice.
  - The seed is saved, the list is not: if the file of the prize changes between the count and the claim, the saved seed is drawn against the new list (the character gets what the new file says that seed gives).
  - A win that cannot be counted (dead, a reward waiting for the database) is asked again every second while the character is connected, and for the same time if he is away; after that it is dropped with a line in the log (information).
  - The day (`DayStart`, `TimeZone`) is read at the count. A character with a prize waiting cannot enter any dungeon, and the guard tries to give it.
- The limits of the state are far: 3 flags per dungeon of 64. The id is lower case, digits, `_` or `.`, up to 28 characters.

## 5. The file

`dungeons/<id>.json` in the data folder, read at start:

```jsonc
{
  "id": "upper_tower", "map": "metin2_map_deviltower1",
  "entry": { "npc": 0, "minLevel": 70, "maxLevel": 80, "minPlayers": 2, "maxPlayers": 8 },
  "exit": { "map": "metin2_map_milgyo", "x": 0, "y": 0 },
  "timeLimitSeconds": 2700, "deaths": 3, "experiencePercent": 300, "noDrops": [0],
  "phases": [
    { "at": { "x": 0, "y": 0 }, "spawn": [{ "monster": 0, "x": 0, "y": 0, "count": 4 }], "until": { "killed": "all" }, "restSeconds": 30 },
    { "at": { "x": 0, "y": 0 }, "waves": { "groups": [0, 0], "everySeconds": 40, "maxAlive": 60 }, "until": { "kills": [120, 180] }, "restSeconds": 30 },
    { "at": { "x": 0, "y": 0 }, "spawn": [{ "monster": 0, "x": 0, "y": 0 }], "until": { "killed": 0 },
      "thresholds": [{ "belowPercent": 75, "group": 0 }, { "belowPercent": 50, "group": 0 }, { "belowPercent": 25, "group": 0 }] }
  ],
  "prize": { "perDay": 2, "experience": 500000, "items": [{ "item": 0, "count": 1, "oneIn": 6 }], "yang": 60000 }
}
```

- **Names and lines:** `name` is `{ "pt": "...", "en": "..." }`, what the party reads when it is asked to go in (the id when the file has none). `say` of a phase (read when it begins) and of a threshold (when the boss calls), and `sayWon` and `sayLost` of the file (the win; the clock ending a dungeon that has phases) have the same shape and go to everybody in the copy as an announcement, each in his language. Both languages are required, up to 200 characters each (`ChatOutcoming.MaxMessageLength`, which a chat packet of the client takes whole; the name 40, as it stands in a question), all writable in Windows-1252 (the code page of the chat), and no braces or control characters. Anything else stops the start.
- **Metin stones in a copy:** what a stone calls appears on free ground and counts with the copy's monsters; with 60 alive already (the limit of a boss's call) it calls nothing. What a stone or a boss calls is **no kill** of a phase that ends by a number of kills (`kills`): only the monsters of the phase and its waves count. It still has to die for `killed` phases that name its vnum.
- **As built in DG-05:** `phases[].spawn` and `waves.spawn` are lists of `{monster, x, y, count}` (monster groups come later); `until` is `{"killed":"all"}` (what the phase put at the start),
  `{"killed":<vnum>}` or `{"kills":[min,max]}`; a phase with waves ends by kills; `deaths` is for each character, 0 meaning no limit; `at` is where the floor starts, and a phase whose
  `at` differs from the one before moves who is in the copy there (the dead stand up if they have deaths left; the places of who is absent remember it). The map only notes a kill or a
  death (`ICopyRules`, null on every normal map; `"deathLossPercent": 0..100` in the file says how much of the normal loss of experience at a death by a monster the place keeps, 0 none, absent the normal rule); the manager acts at the end of the tick, phases before the clock.
- **Rules added after the review of DG-05:** the monsters of `waves` and of what a boss calls give `waves.experiencePercent` of their experience (25 by default; the start warns above 100) and carry nothing, unless the waves have `"drops": true` (the start warns of those, and of an
  `experiencePercent` above 100); a floor change closes the dialog, the storage, the trade and the shops as a death does, and shows the player again; a character saved dead who has no deaths left
  does not come back to the copy: his place ends and he logs in at the exit, and one with deaths left stands at the entry alive (the death was counted when he died). What a boss calls, with the
  phase, stays inside 60 monsters (the groups counted), and a threshold never calls the boss's own kind, alone or inside a group.
- **The life of what a spawn puts grows with the party:** `lifePerMemberPercent` on a spawn entry (0 to 500, 0 by default): the monster has that many percent of its life more for each member after the first, by the places of the copy when the floor begins (offline, on the way or dead counts, one who left for good does not; the cave of three uses 60: 160 % for two, 220 % for three). It does not change when somebody leaves, and waves of the same floor use the same count. The life bar, the regeneration, the share of the damage for the experience and the drops, and the 1 % of the work of a phase take the real life. A file without it is as it was.
- **The true one among false ones:** `"trueOne": { "monster": 101, "places": [{ "x": 10, "y": 10 }, { "x": 20, "y": 10 }], "sayFalse": { "pt": "Era falsa.", "en": "It was a false one." } }` on a phase with `"until": { "killed": "true" }`. 2 to 12 places, no `spawn` or `waves` beside it (`sayFalse` may be left out). One monster is put at each place, **then** the server draws the true one among those that were put. The phase ends when the true one dies and the others go; a false one that falls says `sayFalse`, not in the tick that wins. Nothing sent to a client tells them apart, and the log names the true place only when the phase ends. The start checks the monster and the ground of every place (a monster that does not move needs free ground on the point itself).
  `"falseGoesAtPercent"` (1 to 99, off when absent): a false one that has lost that much of its life goes away with the `sayFalse` line; false ones then leave no loot, give no experience and count as no kill, also when one blow kills them. No `thresholds` beside `trueOne`.
- **The time to come back:** `"absentSeconds"` (30 to 1800), at the top of the file beside `timeLimitSeconds`: how long a place lasts for one who is not in the copy. Without it, `Game:Dungeons:AbsentSeconds` (180). A copy with nobody inside is not closed for want of acting while a place holds it.
- **A phase with a clock:** `"limitSeconds"` on a phase, 30 to 3600; without it there is none. The end of the phase is asked first, so a win in the last tick is a win. **At the limit the run is lost** (our choice): one line (`sayLost` of the file, else the server's), the copy closes and everybody goes to the exit. The time is said when the phase begins, and when 10, 5 and 1 minutes are left (those that fit in the limit). The clock of the copy (`timeLimitSeconds`) goes on.
- **Monsters that come back:** `"backAfterSeconds"` (1 to 3600) on a line of `spawn`: the line is put again, at its place, that long after the last monster it put has fallen (our choice; looked at once a second). It waits 5 s more when there is no free ground, when it does not fit in the limit at once, and, at most 3 times, when somebody stands within 5 paces of its point, so in the end it may appear on a player. What comes back is ordinary: drops, experience, quests, so the phase must have `limitSeconds` (the start refuses it without). Without the field a line is put once. Such a phase cannot end by `killed: all` or by the vnum of a returning line. Not for `waves`.
- **Monsters at once:** 60 by default, `Game:Dungeons:MaxMonstersAtOnce` up to 1500; `--check-dungeons` reads it from the settings. All the copies together are held to `Game:Dungeons:MaxMonstersOfCopies` (6000, soft): a new copy that would pass it is refused at the entry ([P3](dungeon-pieces.md)).
- **At the entry** ([P13, P14](dungeon-pieces.md)): `entry.takes` (`item`, `count`, `from`: `each` or `leader`) is taken when the party goes up, and `entry.everyHours` (1 to 168) is how long a character waits from one entry to the next. Neither is given back. `entry.waitMinutes` (1 to 1440, not with `everyHours`; [M5](catacomb-pieces.md)) is a wait counted again from the moment he leaves the copy, by any road. A line of `spawn` with `closes` is a gate, and `killed` also takes a list ([M2](catacomb-pieces.md)). `waves` also run on a phase that ends by a boss, with `around` and `experienceFor` ([M7](catacomb-pieces.md)); with `around`, `maxAlive` counts only the helpers. `entry.needsQuest` ([P16](dungeon-pieces.md)) is a quest every member has finished. `doors` on a phase are one-way doors with a layout drawn for each phase ([M6](catacomb-pieces.md)). `sharedFloor` with `at`, `npc` and `item` is an open floor on the dungeon's `map`, left by dragging the item onto the NPC ([M8](catacomb-pieces.md)). The clock of the copy says when 10 and 5 minutes are left.
- **A boss that others hold up** ([P15](dungeon-pieces.md)): `"bossAids"` on a phase that ends by `{"killed": vnum}`: for each monster of a vnum standing (or `"fallen": true`), `shields`, `lifeBackPercent`, `defencePercent`, `damagePercent`.
- **Monsters that get up again** ([M1](catacomb-pieces.md)): `"rises": {"101": 201}` on the dungeon. A player's kill of a left vnum makes the right one stand on the spot; the first death gives experience and no items, and counts once for `kills`.
- **A thing asked to go on** ([M4](catacomb-pieces.md)): `"takes": {"item": n, "count": n}` inside `goOn` is taken from each member who goes up, in one write. Who has none leaves; who is away loses his place and is told when back.
- **Keys and seals** ([P2](dungeon-pieces.md)): a phase has `"objects"` (NPCs that take keys), `"keys"` (`item`, `from`, `everyKills`, and `false`, `opensInto` with `everyOpened`), `"mostInBag"` (1 to 45, 5 by default; our choice) and `"until": { "used": { "item": 1, "on": npc } }`, without `on` for an item used with a right click. A phase with waves may end by `used`.
  A key is a cell of the bag in memory and never a row. It is picked up, dropped, used and dragged onto a seal; every other way out of the cell refuses it. It ends with its phase, and whoever leaves has it fall where he stood, before the save. The start refuses a key number that is not one cell, that the realm already gives or asks for, or whose monsters are never put or never come back. It does not see numbers inside C# quests or plugin options: a key number must be one that nothing else uses.
- **A rest floor** ([P6](dungeon-pieces.md)): a phase with `"goOn": { "npc": 101, "x": 10, "y": 10, "minLevel": 60 }` and `restSeconds` (1 to 600) and nothing else it could put or end by (`at` and `say` stay); not the last of the file. A member of `minLevel` or more (without it, anybody) clicks the NPC and says yes, and everybody goes up; the dead with deaths left stand up there. At `restSeconds` they go by themselves with such a member inside and alive, else the copy closes; the start of the rest says so. The distance to the NPC is checked at the click, not again at the yes (everybody in the copy is the party). It is no phase for the prize, and the close of a copy where nobody acts does not run in it.
- **A shared first floor** ([P12](dungeon-pieces.md)): `"sharedFloor": { "stone": 105, "x": 10, "y": 10, "everySeconds": 1000, "retrySeconds": 60, "afterSeconds": 6 }`. The guard's map is the floor, open to all; the dungeon puts the stone there on a clock of its own. The party of the last blow (those ready as at the guard, near the breaker, with no fresh fight with a player; alone, he alone) is told and goes up into a copy by the guard's own road, under the same limits of live copies; the stone is back early only when no copy was free, and the guard himself lets nobody in. Nothing is saved.
- **A smith on a rest floor** ([P10](dungeon-pieces.md)): `"smiths": { "drawnFrom": [{ "npc": 102, "takes": "weapon" }], "triesEach": 1, "chancePlus": 10 }` beside a `goOn` without `npc`; one of the list is drawn and stands there. `takes` is `weapon`, `armor` (body, helmet, shield) or `jewel` (every other piece that is worn). A piece dragged onto him opens the ordinary upgrade ([item-upgrading.md](../items/item-upgrading.md)) with `chancePlus` points on top of the table (never above 100); yang and materials are the table's unless `"yang": false` or `"materials": false`. A failure destroys the piece. `triesEach` tries (1 by default) for each character in the whole run (two smith floors share them), spent at the confirmation and given back only when the write is refused; a refusal spends none. A file with materials and yang both off is read with a warning: that smith raises for nothing. A click on him is the rest's own question, so he never blocks the way on.
- **Rising where one fell:** `"riseOnTheSpot": true` on the dungeon (off by default): "restart here" stands the dead where they fell instead of at the start of the floor. Everything else is the ordinary restart in a copy: the wait, the life, the short protection, the death that counts.
- **Horses:** a copy of a dungeon takes them, as the classic game does; `"noHorses": true` refuses them there ([horse.md](../characters/horse.md)).
- **As built in DG-06:** `thresholds: [{ "belowPercent": 75, "group": 0 }]` (or `"monster"` and `"count"`) on a phase that ends by `{"killed": vnum}`: when the boss is hurt and lives, below that
  `belowPercent` is compared with the life in whole percent, rounded down: at 50 % a threshold of 50 is not called, at 49 it is.
  percent of its life, once each (a heal and a new hurt do not call again), the group appears where it stands. The hit only notes it (`IHealthWatch`, null on every monster nobody watches);
  the help comes at the end of the tick. A hit that kills calls nothing.
- Words it knows: put monsters or groups, waves, texts, a clock for a phase, and four ends: **all dead, this one dead, between N and M dead** (drawn when the phase begins) and **the true one dead** among false ones.
- **The start checks** what would only be seen in the middle of a dungeon: unknown field, monster, group, item or map; place on blocked ground or outside the map; a phase whose end cannot come; more than 60
  monsters in one phase step; the exit on another process. An error **stops the start** with file and line (`FatalLoadException`).
- With no file, nothing of this exists for a player. So every step below can go to `main` alone.

### The calls of a stone whose life grew (S2-112: decided, not built)

**The rule: the steps are tenths of the life that the stone really has when whole** (`MonsterEntity.MaxHealth`), not of the prototype's. A stone calls at the same
points of its life bar whatever the size of the party: a bigger party has more life to take between two calls, and meets the same number of calls and of monsters.

**Today** `StoneBehaviour` takes the tenth from the prototype (`Proto.Hp`). With no growth the two are the same. With `lifePerMemberPercent` 60 and three members, a stone of
1000 has 2200: it calls nothing until it is below 1000 (45 % of its bar), and then calls every 100, so all the calls come together at the end.

*Why this one.* A call for each fixed amount of life would give more calls to a bigger party: the file would no longer say how many monsters a floor has, and the
calls would meet the limit of 60 sooner. Tenths of the real life need no new setting and change nothing for a stone that did not grow.

Example: a stone of 1000, `lifePerMemberPercent` 60. A step is reached when a hit leaves the stone alive with **less** life than the number.

| Step | Tenths of the life | 1 member (life 1000): below | 3 members (life 2200): below | Times the group is called |
|---|---|---|---|---|
| 1 | 10 | 1000 | 2200 | 1 |
| 2 | 9 | 900 | 1980 | 1 |
| 3 | 8 | 800 | 1760 | 2 |
| 4 | 7 | 700 | 1540 | 2 |
| 5 | 6 | 600 | 1320 | 2 |
| 6 | 5 | 500 | 1100 | 2 |
| 7 | 4 | 400 | 880 | 3 |
| 8 | 3 | 300 | 660 | 3 |
| 9 | 2 | 200 | 440 | 3 |
| 10 | 1 | 100 | 220 | 3 |
| All ten | | a step every 100 | a step every 220 | 22 |

What stays as it is:

- The tenth is rounded down to a whole number, and the first call comes with the first hit that takes the life below ten of them.
- A hit that passes several steps makes one call, that of the last step it reached. A hit that kills calls nothing, and what the stone called dies with it.
- A step is called once: life that comes back and is lost again does not call it again.
- One group is drawn for each step. In a copy the limit of 60 monsters is asked before each time, so a step may bring fewer.
- The growth is set when the floor begins, so the steps do not change when somebody leaves.
- Stones outside a copy do not grow, and nothing changes for them.

For who builds it: the life grows after the monster is made, so the tenth is read from `MaxHealth` at the hit, or the growth has to come before it is kept.

**The cases a test must cover** (what was called is killed between two steps, so the limit of 60 does not hide a call):

| # | Case | Expected |
|---|---|---|
| 1 | 60 %, 1 member, the life taken step by step | ten calls, at the numbers of the table, 22 groups |
| 2 | 60 %, 3 members, the same | ten calls, at the numbers of the table, 22 groups |
| 3 | 3 members, the edge of step 2 | at 1980 only step 1 was called; at 1979 step 2 is |
| 4 | 3 members, one hit from 2200 to 1000 | one call, that of step 6 (below 1100): the group twice |
| 5 | 3 members, a step called, the life goes back up and down again | no second call of that step |
| 6 | 3 members, one hit that kills | no call |
| 7 | 3 members, one leaves for good after the floor began | the steps stay at every 220 |
| 8 | 0 %, 3 members | as case 1 |
| 9 | 3 members, 58 monsters alive and a group of four | nothing is called, as today |

## 6. The cost

Measured on 22 Dec 2026 with a throwaway test on `TickWorld`, Release, one run of four rounds, on a machine in use: **indicative**. Maps of 3 by 3 squares, 60 monsters, no players.

| | Time | |
|---|---:|---|
| make the map of a copy | 0.04 to 0.09 ms | |
| make and place 60 monsters | 0.5 to 0.9 ms | once per wave at most |
| **a tick of 30 copies with 60 idle monsters** | **0.02 to 0.04 ms** | 0.2 to 0.4 % of a tick of 10 ms |
| memory of a copy | about 85 KB | terrain not counted: it is shared |

- **Monsters with nothing to do are not visited** ([idle maps](../world/idle-maps.md)). Nothing to build.
- **No spawning in small batches.** 60 at once cost less than a tenth of a tick. The limit of 60 per step holds it; batches come if DG-09 shows a need.
- What costs is what the parties do: fights and packets to those who see them. They cost the same outside. DG-09 measures it with bots.

| Limit | Value | Why |
|---|---:|---|
| copies at the same time (`Game:Dungeons:MaxCopies`, and `MaxArenaCopies` for the arena, each its own cap) | 30 | the target of DG-09; full: a text to the leader. A copy with nobody inside, held open by places, counts |
| monsters alive in a copy | 60, plus what stones and thresholds call | the target of DG-09 |
| copies per character | 1 | |
| time to come back | 3 min | |
| time to leave at the end | 60 s | |

Only the first is a setting.

## 7. The steps

Each is one PR, leaves `main` whole, and changes nothing for a player while no dungeon file exists.

### DG-01. Accept this design (S, tech-lead)

### DG-02. Copies of a map (M, server-core-engineer), two PRs
**a. A monster goes to its own map.** The changes of the table in section 1. No copy yet.

| Test | Expected |
|---|---|
| a monster made for a map that is not on the grid | enters that one, and the one at the same coordinates does not change |
| `/spawn` by a GM on a map outside the grid | next to him |
| a map that never ran `InitializeAsync` | adds no gauge |
| the tests that exist | green without changes |

**b. `Map.CopyOf` and the list in `World`.**

| Test | Expected |
|---|---|
| two copies and the original, a player and a monster at the same point of each | each player sees only his monster |
| making a copy | no call to the file, spawn or cache providers; blocked ground is blocked in it |
| a stone in a copy loses life | its monsters are in the copy |
| closing with monsters, items on the ground and a burning monster | zero entities, and the count of `EventSystem` as before |
| closing asked during the update of that same copy | no error; gone at the end of the tick |
| 500 copies made and closed | a `WeakReference` to the first is dead |
| benchmark: 30 copies of 60 idle monsters; and the existing ones | a new line in `reference-benchmarks.md`; the others within 5 % |

### DG-03a. The place (done in `pf/places`: no command, no packet, nobody can enter yet)
What the way in and out needs, written once for dungeons and arenas, which know nothing of each other:

| Piece | Where |
|---|---|
| `Place`: character, copy, entry, exit, since when absent | `World/Place.cs`. It knows nothing of dungeons |
| lookup by character, `World.PlaceOf` | the tick only |
| the entry, `World.Enter(characterId, copy, entry, exit)` | gives the place in the tick that made the copy; the copy counts the place as somebody, so it does not close while the character is on its way. The character comes in through `World.SpawnEntity`, which puts it on the map of its place and raises `PlayerEntered` |
| the line in `SyncPosition` | `CopyPlace?.Exit ?? WarpTo ?? position`: every save writes the exit, and `Enter` saves at once, so the database never has a position inside a copy |
| the look once a second | not in the world on its map for `Game:Dungeons:AbsentSeconds`: the place ends |
| a copy that closes | its places end, and who is in goes to the exit (a warp; if it cannot be made the session ends), before the copy is emptied. A character that arrives at a closing copy is not spawned |
| copies waiting for their first player | `MakeCopy(map, owner)`: an owner (the party) has at most `Game:Dungeons:MaxWaitingPerOwner` |
| the options | `IdleSeconds` and `AbsentSeconds` from 10 s, `MaxCopies` up to 500: the start refuses the rest |

### DG-03b. The file, the guard, in and out (done in `pf/dungeon-entry`)
**The guard has to come from the spawn data of the entry map** (`entry.map`, else `map`): the start refuses a file whose guard is put by no spawn point of that map, alone, in a group (leader or member) or in a collection of groups. A map with no spawn data at all is not judged (a test map). `--check-dungeons` cannot see it: it runs without the maps.

Off by default: with no `dungeons/*.json` nothing of this exists for a player. The file of this step (`docs/design/dungeons/instances.md` section 5 without the
phases, which come with DG-05):

```jsonc
{ "id": "test_cave", "map": "metin2_map_a1",
  "entry": { "npc": 101, "minLevel": 1, "maxLevel": 100, "minPlayers": 1, "maxPlayers": 8, "x": 800, "y": 800 },
  "exit":  { "map": "metin2_map_a1", "x": 654, "y": 701 },
  "timeLimitSeconds": 600 }
```
Coordinates are those of `/goto`: units of 100 from the corner of the map. `timeLimitSeconds` (10 to 21600) is the **longest life of a copy**: the players are
told 60 seconds before (half of it, for a short one), then everybody goes to the exit and the copy closes. An unknown field, a bad range, two files with the
same id or the same guard, a map that is not on this process, an entry or exit outside the map or on ground that cannot be walked: the start stops, with the file
and the line.

| Step | Where |
|---|---|
| the guard | a click on the NPC of `entry.npc` (before any quest) asks `DungeonManager`: a monster of the same vnum is no guard; only the NPC on the guard's map is (near `entry.guard`, when the file says where) or the one inside a copy of this dungeon, so the same vnum elsewhere has its own talk; and the player must be within 1000 units (as a shop; else "come closer"). Inside a copy the same click takes the player out, by the same rules |
| the checks, in one step of the tick | the leader of the party (or alone), from the map of the entrance, between `minPlayers` and `maxPlayers`, each one in the level range, alive, within 3000 units, not busy (trade, shop, window, travelling), without a place; one copy per account every `Game:Dungeons:EntryEverySeconds`; a free copy (`MaxCopies`, `MaxWaitingPerOwner`) |
| the owner of the copy | never 0: the id of the party, or minus the id of the character when it goes alone |
| the way in | a place for each member (`World.Enter`), then a `Warp` to the entry coordinates: the road of every warp, the client connects again |
| the selection of the character | `PutAtTheEntryAsync` gives the entry as the position before `SendBasicData`: the row has the exit |
| the way out | by will (the guard, `/leave_copy`): `LeaveByWill`, not within `FightSeconds` of a hit given or taken, unless dead. By the server: `LeaveToExit` for the end of the life of the copy and the close of the copy. Restarting in town needs the character dead, so it is never held |
| any other warp | ends the place (`Warp` that is not `EnterCopy`) and the saves write where the player goes |
| the text on entering | once: what is left on the ground is lost with the copy |
| the end of a copy nobody uses | a dungeon copy with no player and no place closes after `EmptySeconds` (15), not `IdleSeconds` (300): a party that left it frees it |
| copies of one account | at most `MaxLivePerAccount` open at once, counted by who opened them (a party leader or alone) |
| a place that ends before the spawn | `PutAtTheEntryAsync` leaves the place on the player; if it is gone when `SpawnEntity` runs, the player is put at the exit of that place, not on the shared map at the entry |
| `entry.map` | optional, the map where the guard stands and the party gathers (default: `map`, the map that is copied). A real dungeon has its guard on a map of the world and copies another |
| `entry.guard` | optional `{ "x", "y" }` on that map: only the NPC within 1000 units of it takes the guard's click (default: any of that vnum on the map) |

**Decided in DG-03b, for the next steps**
- A character that logs in with a place goes to the entry (the position of a place), as the table above says, and not where it was inside.
- The leader brings every member that is near him; one who cannot enter (level, dead, busy, market) stops the whole party, and the leader reads who and why.
- **Consent (done in DG-03c).** A member is not taken to another map without a yes. When the leader of a party with more than one member clicks, all the checks
  run once (the old entry), and if they pass the manager keeps a waiting record per leader (members, dungeon, deadline `Game:Dungeons:ConsentSeconds`, 20 by
  default, 5 to 60, 0 asks nobody). No copy, no place and no cooldown stamp exist before the end. Each member gets the existing quest dialogue (no new packet):
  who opens which dungeon, "Enter" and "Refuse"; the leader's click is his yes. When all said yes the whole entry is checked again (an answer takes time) and
  they go in. One "Refuse" cancels it for the party with the name, and the same leader waits `RefusalWaitSeconds` (30) to ask again; a silence past the deadline
  cancels it too ("X did not answer"), with no wait. Also cancelled by a hit, a death, a logout, a warp, leaving the party or a change of leader. A window opened or
  a walk away is only checked at the entry (range 3000 as before). Alone, or with the question off, it goes in at once, as in DG-03b. A closed dialogue window
  is not told to the server by the client for a question, so it ends as a silence.
- A fight rule exists only for leaving a copy; `/logout` of the server has no wait today, so there is nothing to copy from it.

### DG-03. In and out (M, gameplay-engineer). Needs DG-02 and S1-142
The file with entry, exit and time; guard; places; the line in `SyncPosition`; selection of the character; time over. A dungeon of this step is an empty map with a clock.

| Test (E2E, except where said) | Expected |
|---|---|
| two bots enter | both in the same copy; the client was told the inner position; **the database has the exit** |
| another party enters | another copy; no packet of one reaches the other |
| each refusal of section 2: level, number, far, dead, trade open, not online, no free copy | nobody moves, no copy made, the leader reads the reason |
| leaving by the guard; restarting in town; time over | at the exit, the copy gone |
| a member put out of the party | still inside |
| quitting inside, then login | at the exit (until DG-04) |
| the server stopped and started with players inside | at the exit |
| unit: each error of the file | the start stops, with the file and the reason |
| unit: every way of saving (snapshot, trade, gold, warp in, logout) with a place | the exit in all |

### DG-04. Coming back (S, persistence-engineer). Needs DG-03
The 3 minutes and the look once a second. Smaller than in the backlog: there is nothing to give back.

| Test, with a false clock | Expected |
|---|---|
| back after 2:59 | same copy, start of the floor |
| back after 3:01 | exit |
| the copy closed between selecting the character and entering | connection ended, next login at the exit |
| everybody gone for 3 minutes | copy gone |
| two logins of the same character at once | one entity, one place |

### DG-05. Phases (M, gameplay-engineer). Needs DG-03
Phases, waves, the three ends, moving between floors, deaths, percent of experience, `noDrops`. **No doors.**

| Test | Expected |
|---|---|
| each end, with a fixed draw: at one kill less, and at the kill | nothing; next phase |
| last kill and time over in the same tick | won: deaths are looked at before the clock |
| floor change with one far, one dead, one absent | the first two at the new start; the third when he comes back |
| the third death | restarting here refused, leaving allowed |
| `experiencePercent` 300 with a kill that passes a tenth of the level | the tenth |
| a monster of `noDrops` | nothing on the ground, experience as usual |
| waves with 60 alive | wait |

The percent is the same place in the code as `Game:Rates:Maps` of `levels-70-to-78.md`: whichever comes first builds it.

### DG-06. Boss (S, gameplay-engineer). Needs DG-05
The thresholds.

| Test | Expected |
|---|---|
| one hit from 80 to 20 % | the three groups, once each |
| a hit that kills from 60 % | no group |
| the boss healed above a threshold and hurt again | not again |

*Going back to his place with full life* leaves this step: in a copy nobody can pull him away for another party, and the deaths are limited.

### DG-07. Prize (M, gameplay-engineer with persistence-engineer). Needs DG-05 and S2-68
| Test | Expected |
|---|---|
| property, random order of: win, claim, full bag, database refusing, relog, crash | prizes given = prizes counted, or one waiting; never two |
| full bag, room made, claim | the same items the seed gave the first time |
| third win of the day | experience, no prize, a text |
| won at 05:59 and at 06:00, also on the days the clock changes | two different days |
| who did nothing | no experience and no prize, and the day's count is not used |
| absent at the end, back at 2 minutes | prize |
| waiting prize at the guard | entry refused, with the text |

Then **DG-08** (full scenario), **DG-09** (30 copies, 240 bots, with these numbers as the start) and **DG-10** (abuse) as they are.

```
DG-02a -> DG-02b -> DG-03 -> DG-04
                          -> DG-05 -> DG-06
                                   -> DG-07 (and S2-68)
S1-142 -> DG-03
```

## 8. What changes in the plan, for the producer

| In the backlog or in `creating-content.md` | Here | Why |
|---|---|---|
| doors in DG-05 | out | neither first dungeon needs them: floors, or rooms, are places apart. They come with the first dungeon that cannot do without |
| ticket and day's entry charged on entering, given back after a crash | nothing charged; the **prize** is counted | the approved tower has no ticket. It takes away the only repair after a crash |
| each member confirms | no | section 2 |
| who leaves the party leaves the dungeon | stays | nobody loses the prize to an unkind leader |
| spawning in batches | out | measured |
| boss goes back to his place | out | DG-06 |
| DG-05 waits for CT-03, DG-07 for QM-08 | no | the file checks itself; the day is one function |
| DG-04 M, DG-06 M | S, S | |

Not here, because nobody asked for it: branches between phases, conditions such as levers or items used, resuming after a crash, watching a copy, several cores, a GM entering a copy (`/tp` leaves him on the
original map).

## 9. To confirm

1. **The client:** being put on another floor of the same map far away, and entering twice in a row a map at the same coordinates. With the real client in DG-03, before DG-05.
2. A character who is warped out **dead**: how he arrives today. A test in DG-03.
3. **Found while reading, not of the dungeons:** `Map.TrySpawnMonster` tries 16 times to avoid blocked ground, but asks `monster.PositionIsAttr`, which looks at `monster.Map`, and that is only set when the monster enters.
   So the answer is always "free". Read, not executed. The fix is to ask the map itself; it moves where monsters are born, so it is an item of its own. The copies ask the map from the start.

### Experience after the day's prizes

After a character has had `perDay` prizes in a day, a win gives only a share of the experience of the prize: `prize.experienceOverLimitPercent` of it, **25 by default** (decided by the owner). A dungeon's file that names its own number keeps it (0 to 100). The player is told in one line how much he got, in digits (`dungeon.prize-capped`), or that the win gives none when the share is 0.
