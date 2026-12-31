# Mining (CG-07)

Status: built. Code in `src/Libraries/Game.Server/Mining/`, packet `DigMotion` (GC 134), the click on a vein is `ClickNpc`, the pickaxe and the ore given to an NPC are `ItemGive`.
The numbers are the public wiki page's ("Mining"); where a choice is ours it says so. The server decides everything from its own clock and one draw made when the dig starts; the client only shows.

## What a player does
1. Buys a pickaxe (+0 to +9, from level 30) and wears it as the weapon. With it in the hand the normal blow and the skills do nothing (as with a rod).
2. Clicks a **vein** on the map, on foot, within reach (`Game:Mining:ReachUnits`, 5 m). The dig lasts 5 to 15 strokes of 2 s (10 to 30 s); the client plays the strokes from `DigMotion`, for the digger and for the players near.
3. At the end, if nothing was broken (below), **one roll**: `20 % + the pickaxe + the skill`. The skill gives 1 % per 4 levels or part of it (1 to 4: 1, 37 to 39: 10, 40: 11), so the best is 81 %.
   On success one stack of the raw ore of the vein's kind falls on the ground within 2 m of the player; the pieces: 1-10 20 %, 11-20 30 %, 21-30 20 %, 31-40 15 %, 41-50 5 %, 51-60 4 %, 61-70 3 %, 71-80 2 %, 81-90 1 % (the pickaxe and the skill change only the chance, not the amount).
4. Every dig that reaches its end gives the pickaxe **1 point**, whether the roll won or not.
5. A full pickaxe is given to the pickaxe NPC to be upgraded (never while worn); the upgrade costs nothing but the chance.
6. Smelting: a stack of at least 100 raw ore given to a smelter, plus 1 spirit stone (the diamonds none) and the price in yang, gives 1 refined ore: 60 % at the smelter of that ore, 30 % at another; a failure loses all three.

| Pickaxe | +0 | +1 | +2 | +3 | +4 | +5 | +6 | +7 | +8 | +9 |
|---|---|---|---|---|---|---|---|---|---|---|
| Adds to the chance, % | 3 | 5 | 8 | 11 | 15 | 20 | 26 | 32 | 40 | 50 |
| Points to be full | 6,000 | 12,000 | 24,000 | 48,000 | 96,000 | 192,000 | 384,000 | 768,000 | 1,536,000 | - |
| Chance of the upgrade, % | 100 | 88 | 77 | 66 | 55 | 44 | 33 | 33 | 33 | - |

The points are in socket 0 of the pickaxe (as the rods of fishing: each tool has its own small table and its own rules, nothing is shared).

## Our choices
- **A failed upgrade takes 10 % of the points and the pickaxe stays** (the rule of today's public game). The classic game drops the pickaxe one grade with 0 points, which can cost a year of digging for a 33 % throw.
  `Game:Mining:FailedUpgrade` is `TakeTenPercent` (default) or `OneGradeDown`; the second is the classic rule.
- **One question for the tick and the end of the dig** (`MiningService.DigIsValid`): nothing busy (`WhyNot(Activity.Dig)`: dead, in a match, a window open, a request in flight, on a horse), he stands where he started, his life did not fall (a hit),
  the vein is still there and in reach, and the pickaxe is still the one in his hand, his own, not held, of the same grade. The reach is therefore looked at when the dig starts and at every tick up to its end. When it fails the dig ends with a line and no roll, no point.
  A second click while a dig goes also ends it.
- **The write is saved only for a pickaxe that is still there**: the point is written in one awaited unit (`GrantAsync`) after the check above, in the same step, and the ore is made only after the commit; the grant's `Undo` puts the saved points back when the unit is known not to be written (refused, the queue stopped, or a failure before the commit), and the same for the smelting (stone count, yang) and a failed upgrade. After a commit, or when the outcome is unknown, nothing is put back and the session ends. The dig also keeps the map it started on and ends if he or the vein is on another.
- **What comes out belongs to who dug:** the stack is on the ground with his name for the ownership time of the drops (`Game:Drops:OwnershipSeconds`), then anybody's; it vanishes after 5 minutes. It falls on the ground, so a full bag does not stop a dig. It counts in the economy (`MoveReason.Mined`, 39).
- **Smelting is one write unit** (`PlayerEntity.SmeltAsync`): every check first (the stack, the stone, the yang), then the ore, the stone and the yang leave and the refined ore is made in one write (`MoveReason.Smelted`, 40); a refused write puts the stone and the yang back. A bag with no room refuses with a line and changes nothing.
  There is no window to pick the spirit stone, so the first stone of the operator's list that the player has is taken.
- **Draws are secure** (`RandomNumberGenerator`); only a fixed `Game:Mining:Seed` (for tests, warned about at the start) makes them repeat. Refusal lines are told once a second at most, and a click is spaced by `MinSecondsBetweenClicks`.
- **No lookups in the hit path:** whether the weapon is a pickaxe (and which grade) is worked out when the weapon changes, not at every blow or skill.
- **The packet:** `TPacketGCDigMotion` (GC 134, 10 bytes, no padding): byte header, uint32 vid of who digs, uint32 vid of the vein, byte count of strokes. The client turns the player to the vein and plays the dig that many times (byte test in `DigMotionPacketTests`).
  Other packets: `ClickNpc` (`TPacketCGOnClick`) to click the vein, `ItemGive` (`TPacketCGGiveItem`) to give the pickaxe or the ore, `ChatOutcoming` (`TPacketGCChat`) for the lines, the usual item packets (`TPacketGCItemSet`, `TPacketGCItemDel`).
- The Mining Guide and the use of ores in jewellery: `ore-in-jewellery.md`.
- **The Guild's alchemist** smelts by the same rules and the same write, on the Guild's terms (`guild-land.md`). The chances are `ownChance` and `otherChance` of `mining.json` (60 and 30).
- **The kind of a vein is never changed:** no public page shows it. What is meant is the change of the ore of the alchemist on a guild's land, which is built (`guild-land.md`).

## Veins
A vein is a monster of an NPC race that the operator names (`vein`), with `Vein` set: **no blow hurts it** (`Damage` answers -1 before anything else), digging never uses it up, and it goes when its life is over (7 to 15 minutes), when a dig on it ends with no roll.
The operator's file `mining.json` (data folder, JSON, **none by default**: no file, no veins, and nothing to dig) lists **places**: a map, a point (meters from the corner of the map), a range (100 m), a clock of about an hour (59 to 62 minutes) and a life (7 to 15 minutes), and the **kinds**: the race of the vein, the raw ore it gives, a weight (10 to 35).
When the clock of a place turns and no vein lives there, one vein of a kind drawn by weight appears at a random point within the range, then the next turn is drawn.

**Cost when nobody is there:** a place is one timer in the event queue, not a visit of the tick; a vein has no work of its own. A dig is one small record on the digger, looked at once a tick while it goes.
A vein has no behaviour, as any person, so it is at rest (`AtRest`) from its first tick and the tick does not visit it again (`docs/design/world/idle-maps.md`, `IdleMapTests`).

A small invented example is in `docs/guide/configuration/mining.md`. The numbers of the pickaxes are the same for every server, so they are not in the file.

## What is tested
`MiningRulesTests`: the tables (the skill, the chance by pickaxe and skill, the bands of the amount and their shares, the upgrade outcomes with both rules, the smelting chance, the strokes), the ranges of a dig's draw, the file (a good one, nine bad ones) and the options.
`E2E/Mining/MiningTests` (23): a dig (strokes shown, a point, the ore on the ground for the digger, within 2 m), a bad roll, too far at the start, too far at the end (the vein moved), a step away, a hit, the pickaxe taken off, a full bag, a relog, the upgrade (the next one, not full, failed with 10 % fewer points, failed one grade down),
smelting (success, failure, a missing stone, a missing yang) and another pickaxe of the same grade put in the hand, the pace of the clicks, 60 % at the smelter of the ore and 30 % at another (a roll of 45 at each), and a vein that no blow hurts and that goes. `ItemDropPersistenceTests.Mining`: a refused smelting puts the ore, the stone and the yang back once, a refused point is put back. The start refuses an NPC (the pickaxe NPC or a smelter) that is not in the monster table and an item number that is two things (a pickaxe and an ore or a stone, an ore and a stone). The draws are fixed by the service's test roller (the bottom or the top of every range) and the strokes are shortened by `StrokeSeconds`.
