# Idle maps: the tick visits only what is awake

A realm has some 40 maps and 120,000 monsters, and most of them stand where no player is. The tick used to look at each entity of each map, a hundred
times a second, to find that it had nothing to do. Now it does not look.

## How it works

| | |
|---|---|
| The visits | each map keeps a list of the entities its tick visits (`Map._visits`), in the order they entered: the players, the monsters that are awake or walking, a corpse, whoever was moved |
| At rest | an entity with nothing to do (`Entity.AtRest`) leaves the list at the end of the tick: a monster asleep until its next random step, a person, a portal, a metin, an item on the ground |
| Waking by the clock | a monster asleep is in a queue by time (`Map._toWake`). The tick looks only at the first of it |
| Waking by an event | a hit, a target, a goal, a death, a move by a command: all go through `Entity.NeedTick`, which puts it back in the list, in its place. A monster woken by one before it in the list still acts in the same tick, as before |
| No player on the map | a monster whose time comes only to take a random step round its place is not woken: it stays asleep, out of the queue |
| The first player arrives | those monsters get a new moment for their next step, anywhere in the next 15 s, so they do not all walk at once |

Life lost, poison, stuns, respawns, the clock of a place and the timers of the items never depended on the visits: they have lists and events of their own.

## What a player finds on arrival

- **Places:** each monster stands where it last stopped, inside the circle round its place (`Game:Battle:Aggro:WanderRadius`). One that was led away walks back by its random steps
  with nobody there, and only then rests. After a start of the server, the first player finds the groups as they were put, before any step.
- **Aggressive monsters** see him as he comes into their view: that was never on their own tick.
- **Life, corpses, respawns, waves, dungeons, quests:** the same times as with players on the map.

## Rule for new code

Whoever gives an entity at rest something to do on its tick must call `NeedTick` (`MonsterEntity.Wake`), and an `AtRest` of a new kind of entity must be true only when a visit
would do nothing until then. An entity that says nothing is visited on every tick, as before.

`Map.Visits` counts the visits. `IdleMapTests` holds the count at zero for a map without players, and `SleepingMonsterTests` compares, tick by tick, a world that sleeps with one that never does.
