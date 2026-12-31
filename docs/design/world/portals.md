# Portals (CT-09)

A player who walks into a portal is taken somewhere else. Portals are in the data already: rows of the monster table with the type `WARP` or `GOTO`,
placed on the maps by `npc.txt`.

## What the data says

| | `WARP` | `GOTO` |
|---|---|---|
| Goes to | a point of the world, usually on another map | a point of its own map |
| Counts from | the corner of the world | the corner of its map |
| How | the warp of the server: the client connects again | a move: the client is shown the character at the new place |

- **The destination is in the internal name** (`MonsterData.Name`): its last two whole numbers, x and y, in units of 100. The label before them
  is not looked at. The translated name is not read: it may have another destination.
- **The kingdom** is the `Empire` of the row; 0 is everybody.
- **The level of the row is not a limit.** It is the same on every `WARP`, also between the first maps. The limit is `Game:Portals:MinLevel`, by the
  map one goes to; empty by default.
- A destination that is not there, that is on no map, or on blocked ground, **closes the portal**. So does a `WARP` into a map that only exists to be copied (`IOnlyCopied`, which the dungeons register); an NPC takes nobody there either. Closed: one warning with its number, name, map and point, when it
  enters its map. The start goes on. The ground of a map that another process serves is not known here, so it is not checked.

## When it takes a player

1. **Who:** a player that **walks** from outside of every portal to 300 units or less of one.
2. **Where it is looked at:** in `Map.UpdateView`, for a player that moved, against the open portals **of his map** (a few). So the cost follows who
   moves, and not how many portals the realm has nor how many monsters are near. Nothing is allocated, and a player who stands still costs nothing.
3. **No circles:** who arrives on a portal, is put on one (a staff command, a `GOTO`), or is pushed into one by a hit, is not taken. He has to walk out of the
   radius first. The same holds for who was refused, so he reads the reason once.
4. The position is the one the server walks, not one that the client sends.

## When it refuses

The same questions for a portal and for an NPC, in `PlayerEntity.WhyNotTravel`:

| | The player reads |
|---|---|
| dead, leaving, already warping | nothing |
| trade, shop, own shop, storage, sash window or dialog open | close the window first |
| a trade, a reward, a market request, yang or the price of a journey being written | the previous request has not finished |
| less than 5 seconds in the world, to go to another map; less than 1 second after a `GOTO`, to take another | how many seconds to wait |
| in a duel | not during a duel |
| an enemy of a running guild war in sight | that he cannot travel with enemies of the war in sight |
| **an NPC only:** a hit given or taken in the last 10 seconds, of a player or a monster | how many seconds to wait |
| a portal of another kingdom | that it is of another kingdom |
| below the level of the map | the level |
| no process serves that map now | that he cannot travel there now. The log says it once a minute for the map |

**The wait of 5 seconds** counts from entering the world, because every warp makes the character enter it again, maybe on another process. Each warp is a save, a
session key and a connection, and an arrival is a step from the way back.

**A portal takes who was just in a fight, an NPC does not.** A portal has to be reached on foot, and running for it is part of the old game; a way home by a
click would be an escape from any fight. In a duel, or in a guild war, leaving is a result with its own rule, so both refuse.

A guild war has no map of its own (it is fought in the open world, for half an hour), so "in a war" means that a living enemy is **in sight**. If not,
the members of the two guilds could not travel at all until it ended.

A portal heals nobody: the life is kept between connections.

## Copies of maps

A `GOTO` inside a copy stays in the copy. A `WARP` is a way out like any other: the rules of [instances.md](../dungeons/instances.md) for a warp
decide what happens to the place. A copy has only the portals its dungeon puts there.

Mounts and pets do not exist yet. When they do, they go as in any warp, because a portal uses the same one.

## An NPC that takes people

The teleporter of a village, and any NPC who takes somebody for a level, an item or yang, **is a portal that asks first**. It uses `PlayerEntity.TryTravel(x, y, onlyFor,
minLevel, afterFight: true)`, which asks the questions above, tells the reason and begins the warp. What is of the NPC:

- **The dialog,** with the list of places. It ends before the call: an open dialog refuses the travel.
- **The distance** from the player to the NPC, asked again when he chooses.
- **The place he chooses** is a number in a list of the server. The client never sends a point.
- **The price.** The order matters, because taking yang or an item waits for the database and the world moves meanwhile:
  1. ask `WhyNotTravel`: who cannot go does not pay;
  2. take the price in one write unit inside `using (player.BeginPaying()) { ... }`, so that no portal takes him meanwhile;
  3. after that block, `TryTravel`; if it is false (he died, or was hit, in between), give the price back. **True only means that the warp began:** if
     its save fails the session ends, and the player is where the database has him, with the price paid.

  An item as a ticket is spent with `UseOneAsync`. A level is only `minLevel`; the higher of it and `Game:Portals:MinLevel` counts.
- **What it does not need:** a list of refusals or a warp of its own. If it needs another refusal, it goes in `WhyNotTravel` and the portals get it too.

## Tests

`Game.Tests.PortalTests`: the names, the closed portals, the walk in, two portals that point to each other, arriving, being put and being pushed, a copy, each refusal,
no allocation. `E2E.PortalTests`: a bot walks to another map and back, one that stops at 400 units stays, and a `GOTO`.

**To see with the real client:** that the screen follows the character after a `GOTO` far away on the same map (it is shown again with the packets of the
restart in town).
