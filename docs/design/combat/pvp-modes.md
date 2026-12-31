# PvP modes

The classic rule of who may hit whom outside a duel. Behind `Game:Pvp:Modes`, on in the shipped game configuration.
When it is off, the game stays as it was: within one kingdom only a duel or a war allows a hit, and every player is
sent `PEACEFUL`.

## The five modes (`EPvpMode`)

| Mode | Chosen by | May hit, in the same kingdom |
|---|---|---|
| `PEACEFUL` (0) | `/pkmode 0`; the mode at every login | only a duel partner or a marked player |
| `HOSTILE` (1, revenge) | `/pkmode 1` | outside its own guild: a player with alignment 0 or more may hit a player below 0. A player below 0 may hit one at 0 or more, and is marked for it |
| `FREE` (2) | `/pkmode 2` | anyone outside its party; marked for it unless it is at 0 or more and the victim is below 0 |
| `PROTECTED` (3) | the server only (below the level) | only a duel partner or a marked player |
| `GUILD` (4) | `/pkmode 4` | like `FREE`, but not its own guild. A player without a guild who asks for it gets `FREE`; one who leaves his guild (or whose guild ends) goes back to `PEACEFUL` |

The mode is not saved: each login (and each warp, which loads the character again) starts in `PEACEFUL`, or in
`PROTECTED` below the level.

## Who may hit whom, in this order

1. Either player stands in a safe zone (`NON_PVP`): no. This holds for wars too.
2. A match decides alone (as now).
3. Their guilds are at war: yes, whatever the modes, party or protection.
4. Either player is `PROTECTED` and stands in a map of its own kingdom: no, unless the two fight a duel. A duel is
   wanted by both and hurts nobody else.
5. They are of different kingdoms: yes.
6. They are in one party: no. A duel already being fought stays fightable, as our duels already have it.
7. The victim is marked: yes.
8. The attacker's mode, from the table above.
9. Otherwise, only a duel being fought.

**The mark** is our murderer state bit, `ESpawnStateFlags.HOSTILE_PV_P`, which the client shows as the purple name.
- It goes on with the first hit that earns it and lasts 30 s (option) from then. Further hits do not renew it; once it
  lapses, the next such hit sets it again.
- Its end is seen at the player's tick, with no timer of its own: one `CharacterUpdate` to the player and to all who
  see it. Death clears it the same way.
- A new viewer gets it in the state of `SpawnCharacter`, and the mode in `CharacterInfo.PvpMode`.
- It goes with the player through a warp, a portal and a relog: its end is kept with the saved affects (a row the
  client never sees) and the time left is worked out from it at the load. One that ended while he was away is gone. The
  mode itself starts again in `PEACEFUL`.
- Killing a marked player gains nothing by the mark; it only costs nothing. The items he may lose come from his rank, not from the mark (below).
- A marked player may be hit by anyone of the kingdom, and killing one costs nothing.

**Home maps:** `Game:Pvp:HomeMaps`, a kingdom per map; the defaults are the village maps and the maps beside them of
the three kingdoms. A map not listed is neutral. An entry for a map this server does not load is a warning at start.

## Changing the mode

- The client sends `/pkmode n` as a chat command, as the original client writes it.
- There is no wait and no cost; the original has neither.
- Refused:
  - `PROTECTED` (it cannot be asked for);
  - an unknown number;
  - any change while below the level.
- The original lets a protected player type `/pkmode 0` and lose the protection. We refuse it: a gap, not a feature.
- The new mode goes to the player and to everyone who sees it (`CharacterUpdate.PvpMode`). New viewers get it in `CharacterInfo.PvpMode`.

## Protection of the low levels

Below level 15 (`Game:Pvp:ProtectBelowLevel`; the international classic game, the Korean one has 30) a player is `PROTECTED`.
- On its own kingdom's maps nobody can hit it and it can hit nobody, a duel apart.
- On neutral or foreign maps a foreign kingdom may hit it. So may a `FREE`/`GUILD`/`HOSTILE` player of its own kingdom, as the modes allow.
- At level 15 it becomes `PEACEFUL` by itself, and the client gets the new mode at once (`CharacterUpdate`).

## What a kill costs

- **Alignment (exists in `AlignmentRules`):**
  - killing a player of one's own kingdom with alignment 0 or more, outside a duel, war or match, costs 20000 (2000 on screen);
  - one roll in three (one in five for a killer below 0) spares it;
  - a party near the killer shares the cost;
  - a marked victim costs nothing.
- **Items at death:** the next section.

## Items lost at death with a negative rank

`Game:Death:Items`, on by default. A player of level 50 or more whose rank is negative may leave items on the ground when he dies.
The rank is his real one (the points on screen, a tenth of the alignment), whatever title an item makes him show.

| Rank points | Bag: chance, up to n items | Worn: chance, up to n items |
|---|---|---|
| 0 or more | nothing | nothing |
| -1 to -3999 | 20 %, 5 | 5 %, 1 |
| -4000 to -7999 | 40 %, 10 | 10 %, 2 |
| -8000 to -11999 | 60 %, 20 | 30 %, 3 |
| -12000 and below | 80 %, 40 | 40 %, 4 |

The numbers are those of the public wiki (https://en-wiki.metin2.gameforge.com/index.php/Rank). An operator who wants others writes them
in `Bands`. What the page does not say (which killers count, the two separate rolls, the order of the write and the ground) is our choice.

**The draw.** The server draws everything, at the death. The bag and the worn items are two separate rolls, and both can happen. A roll that wins takes 1 to n items, evenly, from places
drawn at random without repeating. A stack counts as one item and falls whole. An item that may not fall is skipped when it is drawn, and no other is drawn in its place. Yang never falls.

**Which deaths count**

| Death | Items |
|---|---|
| By a monster (its poison and fire too), also in the copy of a dungeon | yes |
| By a player of any kingdom | yes |
| By the partner of a duel, by an enemy of a running guild war, in an arena match | no |
| By a monster, while a duel is being fought in sight or the guild is at war | no, as for the experience |
| With a trade open | yes, the items offered too: the trade closes first |
| With the player's own private shop open | yes, but nothing that is for sale in it |
| Of a member of the staff | no |
| With no killer (a command) | no |

The killer mark changes nothing here: only the rank counts. A marked player with a good rank loses nothing, and the mark protects nobody, or a murderer would hit first to be safe.

**What never falls**

- an item bound to its owner;
- an item whose table refuses it: not to be dropped, not to be given, or not to fall at a death (`EAntiFlags.DROP`, `GIVE`, `PK_DROP`);
- a quest item: by its type, or by the flags the server puts on what a quest drops;
- an item held at the moment of the death: for sale in his own shop, in the sash window, with a write not answered yet, or past its time;
- what is in the storage or on the market: it is not in the bag.

**The guard item.** `GuardItems` lists item numbers; empty, as it comes, is Lucy's Ring (70049): the public wiki says he loses the ring instead of the items. With one of them worn, a roll that wins takes only that item. If the item is one that never falls, it stays and still guards.

**In what order**

1. The death, on the tick: the draw. In the same step what was drawn leaves the bag and the body, and the client is told. From here no other flow finds the items: no trade, no save, no second death.
2. Their deletes are queued as one write unit, with one operation in the movement log (`MoveReason.DroppedAtDeath`).
3. Only when the database has it do the items lie on the ground, on the map and at the place of the death: the first there, the others up to 140 units around, never on blocked ground.
4. The player is told what he lost, by name.

- **The unit is refused:** nothing lies on the ground, the session ends as for any refused write, and the next login has every item.
- **The outcome is not known** (the connection to the database is lost at the commit): nothing lies on the ground and the session ends. The next login has what the database has.
- **The connection is lost, or the player warps, right after the death:** the unit is queued already, before the save of the logout. The items fall all the same, once.
- **The server stops between the write and the ground:** the items are gone, as for an item dropped by hand. Never twice.
- **The copy of a dungeon closes between the write and the ground:** the items are gone too, as at a stop of the server: a copy that is closing takes nothing new. The player is still told what he lost.

**Who picks them up.** Anyone, at once, for the 5 minutes of an item dropped by a player: they have no owner.

**What the player is told.** Once, when the rank becomes negative: from which level items can fall. After a loss: the names.

## What the places change

A player who stands on a map of another kingdom (one of `HomeMaps` that is not his own) causes 90 % of the damage, cut down (`Game:Pvp:ForeignMapDamagePercent`), against players and monsters alike. It is one of the last steps of a hit: after the critical, the piercing, the bonuses and the dark protection. A map that is not in the list never counts.

| Place | Effect |
|---|---|
| Safe zone | no hit between players, wars included |
| Match | its own rule only; modes, alignment and drops do not apply |
| Dungeon copy | the same rules as the open world (the original has nothing special); a party cannot hit itself anyway |
| Guild war | enemies hit each other always (outside safe zones); no alignment, no drops |
| Duel | always allowed between the two, the protection included; no alignment, no drops |

## One place decides

`PvpManager.CanAttack` answers for every way one player hurts another:
- a hit (`AttackHandler`, and `PlayerEntity.Damage` for every hit that lands);
- the targets of a skill and of an area (`PlayerEntity.CanHurt`), and the arrows of a bow;
- the knockback the client claims (`SyncPositionHandler`);
- damage over time already running: each of its ticks goes through `Damage`, so a mode changed to one that no longer
  allows the hit stops it.

Heals and blessings on another player are not hits: the classic game lets them land on a marked player too, and so do
we (`CanSupport` is unchanged). Monsters do not ask: their targets are not players' choices.

Joining a party in the middle of a fight is no escape, in the classic game as here: a party is joined only by an
invitation that the other side accepts, so the one hitting (or his own party's leader) would have to let the victim in.

A hit between players does not by itself stop anybody from mounting (the classic rule). A wait in seconds, 0 by
default, comes with the horse (`docs/design/characters/horse.md`).

## Cost on the hot path

- It reads fields of the two players: mode, mark, alignment, empire, party, guild. There is no allocation.
- What changes seldom is worked out when it changes, not at each hit:
  - the mode, at the login, a level, the choice and a change of guild;
  - whether a protected player is on a map of his kingdom, once for each map he is on;
  - the mark, as one flag.
- Two kingdoms are settled by the two modes. Only a protected player asks where he is.
- With nobody in a match the matches are not asked. With no duel at all the duel lock is not taken.
  It is taken only when the answer depends on a duel: two of one kingdom whose modes do not allow the hit.
- Measured by `PvpCheckBenchmark` (ten players of two kingdoms, each checking each other) and `PvpFightBenchmark` (a tick
  of three hits that land: two kingdoms, a duel, the free mode), modes off and on, before and after.
