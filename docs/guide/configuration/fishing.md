# Fishing

Rules: [docs/design/items/fishing.md](https://github.com/1stc1t1z3n/pallasite/blob/main/docs/design/items/fishing.md). Two parts: the options (`Game:Fishing`) and the data file `fishing.json`.

## Options

Section: `Game:Fishing`. A value out of its bounds stops the start.

|Key|Type|Default|Required|Examples|Notes|
|---|---|---|---|---|---|
|`Enabled`|`bool`|`true`|`false`|`false`|false: a cast is answered with a line and nothing else|
|`MinLevel`|`int`|`30`|`false`|`30`|The level from which one fishes, 1 to 250|
|`BiteMinSeconds`|`int`|`10`|`false`|`10`|Least seconds from the cast to the bite (at least 1)|
|`BiteMaxSeconds`|`int`|`40`|`false`|`40`|Most seconds to the bite; not under `BiteMinSeconds`|
|`PullWindowSeconds`|`double`|`6`|`false`|`6`|Seconds after the bite in which the pull counts, 0 to 60; later it is a failure|
|`BestMomentJitterSteps`|`int`|`2`|`false`|`0`|How far, in steps of 0.2 s, a draw may move the best moment of a fish, 0 to 10; 0 moves nothing|
|`NearMeters`|`int`|`2`|`false`|`2`|The water is looked for from this far in front|
|`ReachMeters`|`int`|`8`|`false`|`8`|... to this far, at most 30|
|`MinSecondsBetweenCasts`|`double`|`2`|`false`|`2`|Pace: least seconds between two casts of one player|
|`MaxCastsPerWindow`|`int`|`120`|`false`|`120`|Most casts of a player in `CastsWindowMinutes`; 0 is no limit|
|`CastsWindowMinutes`|`int`|`60`|`false`|`60`|The window of the limit above|
|`Seed`|`int`|`0`|`false`|`7`|0: a secure random seed for each cast. A fixed one makes the draws repeat and is warned about at the start: for tests only|

## fishing.json

In the data folder, with the other data files. No file means nobody can fish (every cast is refused and nothing is lost). Read once at the start:

|Field|Notes|
|---|---|
|`fisherman`|The NPC that upgrades rods (0 for none)|
|`rods`|Item numbers of the rods, the first is +1, at most 20, each an item of the type rod|
|`baits`|`item` and `strength` (1 to 1000) of each bait|
|`fish`|`id`, `item`, `difficulty` (1 to 100000), `timing` (`normal`, `slow`, `quick`, `easy`, `always`) and, for a live fish, `length` with `min`, `max`, `record`|
|`places`|`id`, `maps` (a map is in one place only), `nothing` (weight of a bite of nothing) and `fish` with `fish` (an id) and `weight`|

The design page has a small example. A mistake in the file stops the start with the reason.

## Marble, Book and campfire

|Option|Type|Default|Description|
|---|---|---|---|
|`CampfireVnum`|`uint`|`0`|The NPC that is the campfire (its row must be of the NPC kind); 0 turns the campfire off|
|`CampfireSeconds`|`int`|`40`|How long it burns (1 to 3600)|

The Book is an item of a `Game:Special:Kinds` entry with the effect `FishingBook`. In `fishing.json`: `marbles` (`item`, `minutes`), `campfireItem`, `grill` (`from`, `to`), and on a place `fishWithBook` (a second list of fish, used by who has a Book).
