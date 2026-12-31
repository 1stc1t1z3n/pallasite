# Mining

Rules: [docs/design/items/mining.md](https://github.com/1stc1t1z3n/pallasite/blob/main/docs/design/items/mining.md). Two parts: the options (`Game:Mining`) and the data file `mining.json`.

## Options

Section: `Game:Mining`. A value out of its bounds stops the start.

|Key|Type|Default|Required|Examples|Notes|
|---|---|---|---|---|---|
|`Enabled`|`bool`|`true`|`false`|`false`|false: a click on a vein is answered with a line, and no vein grows|
|`MinLevel`|`int`|`30`|`false`|`30`|The level from which one digs, 1 to 250|
|`ReachUnits`|`int`|`500`|`false`|`500`|How near the vein he must stand, in game units (100 to the metre), 100 to 5000|
|`FailedUpgrade`|`string`|`TakeTenPercent`|`false`|`OneGradeDown`|`TakeTenPercent`: a failed upgrade takes 10 % of the points and the pickaxe stays. `OneGradeDown`: the classic rule, one grade down with no points|
|`MinSecondsBetweenClicks`|`double`|`1`|`false`|`1`|Pace: least seconds between two clicks of one player on veins|
|`StrokeSeconds`|`double`|`2`|`false`|`2`|Seconds of one stroke, 0.05 to 10. The client plays a stroke in 2: change it for tests only|
|`Seed`|`int`|`0`|`false`|`7`|0: secure draws. A fixed one makes the draws repeat and is warned about at the start: for tests only|

## mining.json

In the data folder, with the other data files. No file means nothing can be dug or smelted and no vein grows. Read once at the start; a mistake stops the start with the reason.

|Field|Notes|
|---|---|
|`pickaxes`|Item numbers of the ten pickaxes, +0 to +9, each an item of the type pickaxe; none or ten|
|`pickaxeNpc`|The NPC that upgrades pickaxes (0 for none)|
|`skill`|The skill whose level adds to the chance (0 for none)|
|`ownChance`, `otherChance`|Chance in percent of a smelting at the smelter of the ore and at any other, 0 to 100; left out: 60 and 30|
|`spiritStones`|Item numbers of the spirit stones a smelting takes (the first the player has)|
|`ores`|`ore`, `refined`, `price` (yang of one smelting), `smelter` (the NPC where the chance is `ownChance`; any other smelter has `otherChance`. A Guild's alchemist works the ore whose smelter is his NPC) and `needsStone` (`false` for the diamonds)|
|`places`|`id`, `map`, `x`, `y` (meters from the corner of the map), `range` (meters), `everyMinSeconds`, `everyMaxSeconds` (the clock, 3540 to 3720 by default), `livesMinSeconds`, `livesMaxSeconds` (420 to 900) and `kinds`: `vein` (a monster of the type NPC), `ore`, `weight`|

An invented example (the numbers are not the game's items):

```json
{
  "pickaxes": [ 29101, 29102, 29103, 29104, 29105, 29106, 29107, 29108, 29109, 29110 ],
  "pickaxeNpc": 20016,
  "skill": 0,
  "spiritStones": [ 28430 ],
  "ores": [ { "ore": 50601, "refined": 50621, "price": 3000, "smelter": 20017 } ],
  "places": [ { "id": "valley", "map": "metin2_map_a1", "x": 300, "y": 300, "range": 100,
                "kinds": [ { "vein": 20401, "ore": 50601, "weight": 20 } ] } ]
}
```
