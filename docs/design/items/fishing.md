# Fishing (CG-06)

Status: built. Code in `src/Libraries/Game.Server/Fishing/`, packet `FishingNotice` (GC 89), handler `FishingHandler` (CG 82).
Rule numbers are from the public wiki page ("Fishing"); where it gives no number the choice is ours and says so. The server decides everything
from its own clock and one draw made when the line goes out; the client only shows.

## 1. The flow

1. **The rod.** 20 rods, +1 to +20, level 30, worn as the weapon (item type `ROD`). With a rod in the hand the normal hit does nothing. Strength of rod n is 10 x n.
2. **The bait.** Used from the bag onto the worn rod (`ItemUseToItem`, the target is the rod), or with a double-click on the bait (`ItemUse`). One piece goes from the stack; the rod keeps its strength
   (socket 1, our choice; socket 0 holds the training points). A second bait replaces the first and the first is lost. Not while a line is out.
3. **The cast** (CG 82 with no line out; the byte is the rotation in steps of 5 degrees). Checked in this order: fishing on, level 30, nothing busy
   (`WhyNot(Activity.Fish)`: dead, in a match, a window open, a request in flight, on a horse), a rod worn with bait on it, the pace limit, water in front,
   a place with fish for this map. A refusal says why in one line and costs nothing: the bait stays. A cast sends GC 89 START to the angler and to everyone near.
4. **The bite.** After a whole number of seconds drawn between `BiteMinSeconds` and `BiteMaxSeconds` (10 to 40). The server sends GC 89 REACT **to the angler only**;
   the others see the cast pose and nothing of the timing. Pulling (CG 82 again) before the bite sends STOP: nothing is lost.
5. **The pull** within `PullWindowSeconds` (6) of the bite. Later the line ends on the tick: FAIL, the bait is gone, no training.
6. **The result.** Two rolls, both must pass; a bite of "nothing" always fails.
   - Moment: the time from bite to pull in steps of 0.2 s, rounded. Normal best 3.0 s: 80 % at the best step, 50 %, 30 %, 25 % one to three steps away, then
     22, 20, 16, 12, 8, 4 % and 0 from 10 steps (2 s) away. Slow best 5.0 s, quick 1.0 s, easy = normal + 20 (at most 100), always = 100. The public page gives the first
     four values and the two ends; the steps between are a straight fall of ours (`FishingRules.Falloff`).
   - Strength: (rod + bait) / difficulty of the fish, at most 100 %.
   A catch: GC 89 SUCCESS to everyone near, GC 89 FISH (the item number) to the angler, the fish into the bag. Live fish keep a length in socket 0 of the item
   (99 % between the usual min and max, five numbers averaged; 1 % between max and the record). A fail: GC 89 FAIL, the bait is gone. No experience, no daily limit.
7. **Rod points.** Each pull after a bite, whatever the result, rolls 1 in 5, 10, 20, 40, 60, then 10 more per rod (70 to 210) for 1 point; needed points
   10, 20, 40, 80, 120, then 20 more per rod (140 to 420). The client is told the count and when it is full.
8. **The upgrade.** The full rod, not worn, given to the Fisherman (`ItemGive`, the NPC of `fisherman` in the file): 100, 88, 77, 66, 55, 44, then 33 %.
   Success: the next rod. Failure: the rod below (rods 1 and 2 stay +1). Points reset. Nothing else is paid. +20 is the end.

The bait leaving the rod, the points and the fish arriving are **one write unit** (`GrantAsync` with a unit hook, `MoveReason.Fished`), all or nothing. With
no room in the bag the fish is lost with the bait (message). The Fisherman's swap is one unit too (`UpgradeSuccess`, or `UpgradeKept` when it fails).

## 2. What is caught: the operator's file

`fishing.json` in the data folder, read and checked at the start (a mistake stops the start with the line that has it; the maps and items are checked
once the world is loaded). **No file: every cast is refused** ("Fishing is not available") and nothing is lost. The numbers of the rods are fixed in the
server; the file says which items are the rods and which fish bite where.

```json
{ "fisherman": 9001,
  "rods": [ 27401, 27402 ],
  "baits": [ { "item": 27410, "strength": 10 }, { "item": 27411, "strength": 20 } ],
  "fish": [
    { "id": "perch", "item": 27420, "difficulty": 40, "timing": "normal", "length": { "min": 100, "max": 300, "record": 450 } },
    { "id": "carp",  "item": 27421, "difficulty": 120, "timing": "slow" } ],
  "places": [ { "id": "village-pond", "maps": [ "map_a1" ], "nothing": 30,
                "fish": [ { "fish": "perch", "weight": 60 }, { "fish": "carp", "weight": 10 } ] } ] }
```

`timing`: `normal`, `slow`, `quick`, `easy`, `always`. The draw of the cast picks the fish by weight among the place's fish and `nothing`; the time of day changes
nothing. Rules checked: rods at most 20, none twice, each of the type rod; baits a strength 1 to 1000; every fish listed in a place exists; no map in two places;
a place has weight; a length has 0 < min <= max <= record. A map with no place has no fish.

**What a fish becomes** goes through the item rules that exist, not a new system: an operator gives a live fish a group in `special_item_group.txt`
(`docs/design/items/item-boxes.md`): 60 % the dead fish of the same kind, 20 % fish bones, 20 % a belly. The belly is a box too: mostly nothing, sometimes a clam,
rarely a worm. **The clam: 5 % of the openings for the cheaper fish (zander to brook trout) and 10 % for the others; no public source; our choice.**
**The Marble, the Book and the campfire.** `fishing.json` names them (the numbers are the operator's):
`marbles` (`item`, `minutes`, 20 by default; one use gives an affect that tells the fish at the bite), a Book (a `Game:Special:Kinds` entry with the effect `FishingBook`; its time is the item's own; it tells the fish and
uses `fishWithBook`, an optional second list on a place, instead of its usual one), `campfireItem` with `Game:Fishing:CampfireVnum` (the NPC; 0 = not available) and
`CampfireSeconds` (40), and `grill` (fish item to grilled item). The bite tells the fish with the same `Fish` sub header, to the angler only. The campfire is put
1 m ahead on walkable ground that is not water, not within 2 m of a portal's edge, and not in the copy of a dungeon, a war field or an arena; one for each
player; it goes when its time ends or its owner leaves. A refused fire keeps the item. The NPC of `CampfireVnum` must be of the NPC kind in the monster data: it has no
behaviour, and nothing hurts it (a blow, a skill, an area, an arrow), it gives no experience, drops, quest count or map rule, belongs to no spawn group, and is never saved. A stack of fish given to it
within 3 m becomes the grilled item, the whole stack in one write unit; with no room nothing changes. What the grilled item does is the item's own data. The start refuses a `grill` entry whose grilled item stacks to less than its fish (a stack of fish would not become one stack). The Marble's affect goes on only after its write unit is done: a refused unit gives the item back and leaves no affect. A fire that anything takes from the map ends the owner's fire too.

## 3. What the server adds

- **Water.** No public page says that water is checked; the server checks it. There must be water (map attribute `WATER`) on the line of the cast between `NearMeters` and `ReachMeters` (2 to 8), checked on the map's data. The
  rotation is tried and the step to each side (the client rounds). A cast with no water is refused and the bait kept.
- **No fish here.** A map with no place, or a place whose fish all weigh 0, refuses the cast; the bait is kept.
- **One question for the tick and the pull:** the line is still valid when nothing is busy, the player stands where he cast, his life did not fall, and the rod is still the one in his hand, his own, not held, with bait on it. The write unit saves only a rod that is still in his hand. A unit the database refuses puts the rod back as it was.
- **A busy state ends the line:** moving, taking damage, mounting, a window or request opening, dying, entering a match, changing or unequipping the rod. STOP
  is sent and the bait stays. (No public page says that walking ends it: our choice, so that a line cannot be left out while the player does something else.)
- **Against bots, no punishments.** The bite is told only to the one who fishes. The time to the bite is a draw inside a range, and the best moment of the fish
  is moved by a draw of up to `BestMomentJitterSteps` (2 steps, 0.4 s) each way: a person following the float is inside it, a program that pulls at one fixed
  instant is not always at the best. `MinSecondsBetweenCasts` and `MaxCastsPerWindow` per `CastsWindowMinutes` limit the pace (a refusal with a line, nothing else).
  Every cast counts for the pace, refused or not, and the text of a refusal is told once a second at most. The seed of each cast is a secure random number; a fixed `Game:Fishing:Seed` (for tests) is warned about at the start. All draws of a cast come from that one seed, made once when the line goes out.

## 4. Packets (no layout changed)

| Direction | Packet | C++ struct |
|---|---|---|
| CG 82 (0x52) | `FishingAction`, 1 byte: rotation | no named struct (header + byte) |
| GC 89 (0x59) | `FishingNotice`, 7 bytes: sub header, info (u32), direction | `TPacketGCFishing` |

`FishingNotice` is new on the server (the client has always read it). Sub headers: 0 START (info = vid, direction = rotation), 1 STOP, 2 REACT, 3 SUCCESS,
4 FAIL (all with the vid), 5 FISH (info = item number). Byte test: `Core.Tests/OutgoingPacketTests.FishingNotice_IsSevenBytes_AsTheClientReadsIt`.

## 5. Tests

`Game.Tests/Fishing/FishingRulesTests` (tables with a fixed pull time and fixed draws, the file's checks), `E2E/Fishing/FishingTests` (a bot with rod and bait catches; a pull
before the bite and one after the window do not; no water, no fish place, no bait, and a step away each refuse or end it with the bait kept).
The Fisherman's upgrade (success, failure, not full, worn, one operation in the log) and the training of the rod, with its points kept after a relog, are E2E too.
