# Dynamic respawn

## Why

The server runs one channel for everybody. In the original game, with several channels the hunters spread out and a map keeps its monsters; with
one, a place that many hunters work runs dry: they kill faster than the points bring monsters back, and the ones who come late find nothing.
The fix is to bring the monsters back sooner exactly where they are few, and never faster than that.

## The rule

When the monster (or the group) of a spawn point dies, the time it takes to come back is the time of the point multiplied by the share of the
map's monsters that stand at that moment:

```
share = standing / full        time = time of the point x max(share, lowest factor)
```

- `standing`: the monsters of the map that count. A group counts whole, as many as it came with, until its last member dies (it comes back
  only then); then all of them leave the count together. So whoever kills all but one of many groups does not make the map look thin.
- `full`: the most that have stood at once on that map. A map that has never been full has none to compare with, and nothing changes for it.
- A full map has a share of 1: nothing changes, nobody hunts faster than the pace of today.
- The lowest factor is one third by default: a map with almost nothing standing brings each monster back in a third of its time. It cannot be set
  under 0.1 (for the whole server or for a map): a hundredth would be a hundred times the pace.
- The time is fixed when the respawn is set. A monster that is already waiting does not change when others die or come back.

What does not count, and is not sped up: metins (stones), bosses (by rank, not by what they are called), and everything that is not a monster
(NPCs, portals, players). They are not in `standing` nor in `full`, so a metin broken or a boss killed does not change anyone else's time.

A copy of a map (a dungeon) has its own counters and starts at nothing. The retries of a point that found no ground to stand on keep their own times
(the second after a failed entry, the time of the point for missing members): this rule is for the deaths.

The settings are in `docs/guide/configuration/game.md`, section `Game:Respawn`: on or off (off by default), the lowest factor, and a list by map
that switches it off or gives it another factor. They are checked at the start.

## The classic clock (Game:Respawn:Classic, on by default)

The respawn above (with `Classic` off) brings a group back when all of it is dead. The classic game does not: each place with a time has a clock of its own that fires
every `time` seconds of its data, counted from its own start, and at a turn fills what is missing.

- A group is missing once the body of the leader it came with is removed (not "the first one alive"): its followers may stand on. At a turn the old
  group joins the place's leaderless ones and a new group comes.
- The limit: a place does not fill while the monsters left there without a leader number `MaxLeaderlessGroups` times its largest group or more. It is off
  by default (`0`). What always holds is a technical ceiling of 10 largest groups, so a ground cannot grow without end. With the limit at 2 and only
  leaders killed for an hour, the ground stops near 2 to 2.5 times its normal count.
- The clocks start within 16 s of the start of the map, so the places fire in step. `SpreadClocks` makes the first turn of each place a random moment
  of its own time (the map's seeded random), so the map fills evenly.
- It ignores the dynamic respawn (`_dynamicMinFactor` is 0 and nothing is counted); with both on the start warns once.
- A place with no time keeps the old rule. A dungeon's copies are not touched: no clock, they keep their own rules (`ICopyRules`).
- The cost: one event for each place with a time (a turn that finds nothing missing returns at once), and a list for a place only when a leader died
  before its followers. `Game.Benchmarks` has `WorldUpdateClassicGroundBenchmark` (the ground at 100 and at 240 percent of its places), built and
  not run here.

## What it costs

Two integers on the map, changed when a monster that counts joins its group and when it leaves, and one multiplication when a group dies. Nothing
walks the monsters.

## What it meets

- The events that change rates (experience, drops, the daily event) do not touch the respawn time today. If one ever does, its rate is multiplied
  after this factor: the floor is on the share only, not on what an event does. Monsters that an event makes are not of a spawn point and never enter
  the count.
- A map nobody visits is full: nothing dies there, so nothing changes.
- A map that loses monsters with no hunter (a command that removes them) sees them come back sooner, as it should: they are missing.

## Where it lives in the code

`World/Map.cs`: `Join` (a monster joins a group and is counted), `Left`, `RespawnAfter` (the time), `DynamicFactor` (the options of a map);
`World/Entities/MonsterEntity.cs` (`CountsForRespawn`, `OnDespawn`); `Extensions/GameOptions.cs` (`RespawnOptions`). The tests are in
`Tests/Core.Tests/MapTests.cs`.
